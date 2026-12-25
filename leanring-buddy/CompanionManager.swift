//
//  CompanionManager.swift
//  leanring-buddy
//
//  Central state manager for the companion voice mode. Owns the push-to-talk
//  pipeline (dictation manager + global shortcut monitor + overlay) and
//  exposes observable voice state for the panel UI.
//

import AVFoundation
import Combine
import Foundation
import ScreenCaptureKit
import SwiftUI

enum CompanionVoiceState {
    case idle
    case listening
    case processing
    case responding
}

@MainActor
final class CompanionManager: ObservableObject {
    @Published var voiceState: CompanionVoiceState = .idle
    @Published private(set) var lastTranscript: String?
    @Published private(set) var currentAudioPowerLevel: CGFloat = 0
    @Published var hasAccessibilityPermission = false
    @Published var hasScreenRecordingPermission = false
    @Published var hasMicrophonePermission = false
    @Published var hasScreenContentPermission = false

    /// Screen location (global AppKit coords) of a detected UI element the
    /// buddy should fly to and point at. Parsed from Claude's response;
    /// observed by BlueCursorView to trigger the flight animation.
    @Published var detectedElementScreenLocation: CGPoint?
    /// The display frame (global AppKit coords) of the screen the detected
    /// element is on, so BlueCursorView knows which screen overlay should animate.
    @Published var detectedElementDisplayFrame: CGRect?
    /// LOCAL: busy-area map of the screen being pointed at, used to place the arrow and label where they hide the least.
    var detectedElementLayoutMap: ScreenBusynessMap?
    /// Custom speech bubble text for the pointing animation. When set,
    /// BlueCursorView uses this instead of a random pointer phrase.
    @Published var detectedElementBubbleText: String?

    // MARK: - Onboarding Prompt Bubble

    /// Text streamed character-by-character on the cursor after the welcome message.
    @Published var onboardingPromptText: String = ""
    @Published var onboardingPromptOpacity: Double = 0.0
    @Published var showOnboardingPrompt: Bool = false

    let buddyDictationManager = BuddyDictationManager()
    let globalPushToTalkShortcutMonitor = GlobalPushToTalkShortcutMonitor()
    let overlayWindowManager = OverlayWindowManager()
    /// The movable notes box for summaries / key points the user asks to write down.
    let notesPanelController = NotesPanelController()
    /// The box that shows a drawing Thambi described ("draw...", "plot...", "show me in 3D").
    let drawingPanelController = DrawingPanelController()

    /// What Thambi draws over the screen while he explains: circles, arrows, numbers and the rest.
    let marks = MarkController()
    /// "Show Thambi" is off and marks are staying: the overlay stays for them, without the buddy.
    @Published var isOverlayOnlyForMarks = false

    /// Takes every mark off the screen, and forgets the picture they were drawn on.
    func clearScreenMarks() {
        marks.clear()
        marks.forgetPictures()
    }

    /// Circles and lines the student drew while holding the talk keys (Draw while talking).
    @Published var studentSketches: [StudentSketch] = []
    let studentSketchController = StudentSketchController()
    /// Pictures taken as the talk keys were let go, for the answer that follows.
    var earlyLook: EarlyLook?
    var studentSketchesClearTask: Task<Void, Never>?

    func clearStudentSketches() {
        studentSketchesClearTask?.cancel()
        studentSketchesClearTask = nil
        if !studentSketches.isEmpty { studentSketches = [] }
    }

    /// Escape while drawing: the stroke being drawn goes, or else the last finished one.
    func undoStudentSketch() {
        guard !studentSketchController.cancelStroke(), !studentSketches.isEmpty else { return }
        studentSketches.removeLast()
    }

    /// The student's marks stay a few seconds after the answer.
    func clearStudentSketchesSoon() {
        guard !studentSketches.isEmpty else { return }
        studentSketchesClearTask?.cancel()
        studentSketchesClearTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 5_000_000_000)
            guard !Task.isCancelled else { return }
            self?.studentSketches = []
        }
    }

    /// The screens as the rules for marks and pointing see them (`MarkPlacing`, `MarkBoard`).
    /// `layoutMaps` are the busyness maps of the same pictures, in the same order.
    static func markScreens(_ screenCaptures: [CompanionScreenCapture], layoutMaps: [ScreenBusynessMap?] = []) -> [MarkScreen] {
        screenCaptures.enumerated().map { index, capture in
            MarkScreen(
                displayFrame: capture.displayFrame,
                pixelSize: CGSize(width: capture.screenshotWidthInPixels, height: capture.screenshotHeightInPixels),
                isCursorScreen: capture.isCursorScreen,
                layoutMap: index < layoutMaps.count ? layoutMaps[index] : nil
            )
        }
    }

    // Response text is now displayed inline on the cursor overlay via
    // streamingResponseText, so no separate response overlay manager is needed.

    lazy var claudeAPI: ClaudeAPI = {
        return ClaudeAPI(model: ThambiModelRouter.haikuModelID)
    }()

    lazy var systemSpeechTTSClient: SystemSpeechTTSClient = {
        let client = SystemSpeechTTSClient()
        client.onCaptionChanged = { [weak self] captionText in
            if captionText != nil { TimingStore.reached(.firstSound) }
            self?.showCaption(captionText)
        }
        return client
    }()

    /// Captions: the sentence being spoken, shown at the bottom of the screen (off by default).
    let captionsPanelController = CaptionsPanelController()
    /// Speaks the short "sorry, try again" line when an answer fails.
    let errorSpeechSynthesizer = NSSpeechSynthesizer()

    // MARK: - Everyday settings (chosen in the panel)

    /// True from the moment a question is sent until its answer has been fully spoken (or stopped).
    /// The panel shows a Stop button while this is true, and Escape stops the answer.
    @Published var isAnswerInProgress = false
    /// Why the last answer stopped after its first sentence. Shown in the panel until the next question.
    @Published var answerProblem: String?

    /// How fast the voice talks, 0.5x to 1.5x.
    @Published private(set) var voiceSpeed: Double = ThambiSettings.voiceSpeed

    func setVoiceSpeed(_ speed: Double) {
        let clampedSpeed = ThambiSettings.clampedVoiceSpeed(speed)
        guard clampedSpeed != voiceSpeed else { return }
        ThambiSettings.voiceSpeed = clampedSpeed
        voiceSpeed = clampedSpeed
    }

    @Published private(set) var areCaptionsEnabled: Bool = ThambiSettings.captionsEnabled

    func setCaptionsEnabled(_ isEnabled: Bool) {
        ThambiSettings.captionsEnabled = isEnabled
        areCaptionsEnabled = isEnabled
        if !isEnabled { captionsPanelController.hide() }
    }

    func showCaption(_ captionText: String?) {
        guard areCaptionsEnabled, let captionText, !captionText.isEmpty else {
            captionsPanelController.hide()
            return
        }
        captionsPanelController.show(text: NotesMarkdown.withoutDashes(captionText))
    }

    /// The keys you hold to talk.
    @Published private(set) var pushToTalkShortcut: BuddyPushToTalkShortcut.ShortcutOption = BuddyPushToTalkShortcut.currentShortcutOption

    func setPushToTalkShortcut(_ shortcutOption: BuddyPushToTalkShortcut.ShortcutOption) {
        guard shortcutOption != pushToTalkShortcut else { return }
        // Nothing may be left half-recording under the old shortcut.
        pendingKeyboardShortcutStartTask?.cancel()
        pendingKeyboardShortcutStartTask = nil
        buddyDictationManager.cancelCurrentDictation(preserveDraftText: false)
        BuddyPushToTalkShortcut.currentShortcutOption = shortcutOption
        globalPushToTalkShortcutMonitor.resetPressedState()
        pushToTalkShortcut = shortcutOption
    }

    /// Bumped each time the typing box should take the keyboard (Control + Option + T).
    @Published private(set) var typeQuestionFocusRequestCount = 0

    /// How many lines are saved in the memory file (shown in the panel).
    @Published private(set) var memoryEntryCount = 0

    func refreshMemoryEntryCount() {
        memoryEntryCount = ThambiMemory.entries(in: ThambiMemory.load()).count
    }

    /// Opens the memory file in the default text editor so it can be read, edited or emptied.
    func openMemoryFile() {
        ThambiMemory.createFileIfMissing()
        NSWorkspace.shared.open(ThambiMemory.defaultFileURL)
    }

    // MARK: - Dictation and reliability settings (chosen in the panel)

    /// The keys you hold to type by voice into the app in front.
    @Published private(set) var dictationShortcut: BuddyPushToTalkShortcut.DictationShortcutOption = BuddyPushToTalkShortcut.currentDictationShortcutOption

    func setDictationShortcut(_ shortcutOption: BuddyPushToTalkShortcut.DictationShortcutOption) {
        guard shortcutOption != dictationShortcut else { return }
        cancelTypeAnywhereDictation()
        BuddyPushToTalkShortcut.currentDictationShortcutOption = shortcutOption
        globalPushToTalkShortcutMonitor.resetPressedState()
        dictationShortcut = shortcutOption
    }

    /// Language for typing by voice ("en-IN"); empty follows the Mac's language.
    @Published private(set) var dictationCleanup: DictationCleanupMode = ThambiSettings.dictationCleanup

    func setDictationCleanup(_ mode: DictationCleanupMode) {
        if mode == .ai { PrivateModeControl.shared.opened(.cloudTidying) }
        ThambiSettings.dictationCleanup = mode
        dictationCleanup = mode
    }

    @Published private(set) var dictationLanguageIdentifier: String = ThambiSettings.dictationLanguageIdentifier

    func setDictationLanguageIdentifier(_ localeIdentifier: String) {
        ThambiSettings.dictationLanguageIdentifier = localeIdentifier
        dictationLanguageIdentifier = localeIdentifier
    }

    /// Which microphone Thambi listens with (Automatic avoids Bluetooth headset microphones).
    @Published private(set) var microphoneChoice: MicrophoneChoice = MicrophoneChoice.current

    func setMicrophoneChoice(_ choice: MicrophoneChoice) {
        MicrophoneChoice.current = choice
        microphoneChoice = choice
    }

    /// Stop the voice when you start talking over it (off by default).
    @Published private(set) var isBargeInEnabled: Bool = ThambiSettings.bargeInEnabled

    func setBargeInEnabled(_ isEnabled: Bool) {
        ThambiSettings.bargeInEnabled = isEnabled
        isBargeInEnabled = isEnabled
        if !isEnabled { bargeInMonitor.stop() }
    }

    let bargeInMonitor = BargeInMonitor()

    /// How many words and corrections are in the learned dictionary (shown in the panel).
    @Published private(set) var dictionaryEntryCount = 0

    func refreshDictionaryEntryCount() {
        dictionaryEntryCount = ThambiDictionary.entries(in: ThambiDictionary.load()).count
    }

    /// Opens the dictionary file in the default text editor.
    func openDictionaryFile() {
        ThambiDictionary.createFileIfMissing()
        NSWorkspace.shared.open(ThambiDictionary.defaultFileURL)
    }

    /// True while the keys for typing by voice are held and Thambi is listening.
    @Published var isTypingByVoice = false
    /// A short line for the panel about the last dictation ("Typed 12 words", or why it couldn't).
    @Published var dictationStatusText: String?

    /// The PDF whose text is riding along with the conversation (set when you ask about "this PDF").
    @Published var openDocumentContext: OpenDocumentText?

    // MARK: - Computer control (chosen in the panel, off by default)

    /// Runs one "do this for me" task: look, choose one action, ask, act. See ComputerControl.swift.
    let computerControlAgent = ComputerControlAgent()
    /// The small card at the top of the screen that shows each step and waits for Return.
    lazy var controlCardController = ControlCardPanelController(
        agent: computerControlAgent,
        onStop: { [weak self] in self?.stopComputerControl() }
    )

    /// Let Thambi click and type when you ask it to do something on the Mac.
    @Published var isComputerControlEnabled: Bool = ThambiSettings.computerControlEnabled

    /// Ask before every step (default), or once per task.
    @Published var controlApprovalMode: ControlApprovalMode = ThambiSettings.controlApprovalMode

    /// Web pages and tasks of many steps. Off by default.
    @Published var areLongControlTasksOn: Bool = ThambiSettings.controlLongTasks

    /// Turn spoken questions into text on this Mac (free) instead of the cloud service.
    @Published var isQuestionSpeechOnDevice: Bool = ThambiSettings.questionSpeechOnDevice

    /// Show the step card while a task runs. Off: the card appears only when a step needs you.
    @Published var areControlStepsVisible: Bool = ThambiSettings.controlStepsVisible

    /// True while a computer-control task is looking, waiting for you, or acting.
    @Published var isControlTaskRunning = false

    /// Conversation history so Claude remembers prior exchanges within a session.
    /// Each entry is the user's transcript, Claude's response and when it was answered (on a clock
    /// that runs on while the Mac sleeps). Added to only by `rememberExchange`.
    var conversationHistory: [(userTranscript: String, assistantResponse: String, answeredAt: ContinuousClock.Instant)] = []

    /// The currently running AI response task, if any. Cancelled when the user
    /// speaks again so a new response can begin immediately.
    var currentResponseTask: Task<Void, Never>?

    var shortcutTransitionCancellable: AnyCancellable?
    var controlPhaseCancellable: AnyCancellable?
    var escapeKeyCancellable: AnyCancellable?
    var markKeysCancellables: Set<AnyCancellable> = []
    private var revisionCancellables: Set<AnyCancellable> = []
    var typeQuestionShortcutCancellable: AnyCancellable?
    var dictationShortcutCancellable: AnyCancellable?
    var pendingTypeAnywhereStartTask: Task<Void, Never>?
    var voiceStateCancellable: AnyCancellable?
    var audioPowerCancellable: AnyCancellable?
    var accessibilityCheckTimer: Timer?
    private var becameActiveCancellable: AnyCancellable?
    var screenEyeCancellable: AnyCancellable?
    var pendingKeyboardShortcutStartTask: Task<Void, Never>?
    /// Scheduled hide for transient cursor mode — cancelled if the user
    /// speaks again before the delay elapses.
    var transientHideTask: Task<Void, Never>?

    /// True when all three required permissions (accessibility, screen recording,
    /// microphone) are granted. Used by the panel to show a single "all good" state.
    var allPermissionsGranted: Bool {
        // The last one is found out by taking a small picture. While the student has switched the
        // screen off that is not done, so it can't be called missing either.
        hasAccessibilityPermission && hasScreenRecordingPermission && hasMicrophonePermission
            && (hasScreenContentPermission || ScreenEyeControl.shared.isClosed)
    }

    /// Whether the blue cursor overlay is currently visible on screen.
    /// Used by the panel to show accurate status text ("Active" vs "Ready").
    @Published var isOverlayVisible: Bool = false

    /// LOCAL: model mode for voice responses. "auto" (default) uses Haiku for everyday
    /// questions and escalates to Sonnet only when needed (see ThambiModelRouter);
    /// or the user pins Haiku / Sonnet in the panel. Persisted to UserDefaults
    /// (new key, so any old pinned choice from before auto mode is ignored).
    @Published var selectedModel: String = UserDefaults.standard.string(forKey: "selectedModelMode") ?? ThambiModelRouter.autoModeIdentifier

    func setSelectedModel(_ model: String) {
        selectedModel = model
        UserDefaults.standard.set(model, forKey: "selectedModelMode")
    }

    /// User preference for whether the Thambi cursor should be shown.
    /// When toggled off, the overlay is hidden and push-to-talk is disabled.
    /// Persisted to UserDefaults so the choice survives app restarts.
    @Published var isThambiCursorEnabled: Bool = UserDefaults.standard.object(forKey: "isThambiCursorEnabled") == nil
        ? true
        : UserDefaults.standard.bool(forKey: "isThambiCursorEnabled")

    /// Whether the user has completed onboarding at least once. Persisted
    /// to UserDefaults so the Start button only appears on first launch.
    var hasCompletedOnboarding: Bool {
        get { UserDefaults.standard.bool(forKey: "hasCompletedOnboarding") }
        set { UserDefaults.standard.set(newValue, forKey: "hasCompletedOnboarding") }
    }

    func start() {
        #if DEBUG
        if runDebugHook() { return }
        #endif
        refreshAllPermissions()
        print("🔑 Thambi start — accessibility: \(hasAccessibilityPermission), screen: \(hasScreenRecordingPermission), mic: \(hasMicrophonePermission), screenContent: \(hasScreenContentPermission), onboarded: \(hasCompletedOnboarding)")
        startPermissionPolling()
        bindVoiceStateObservation()
        // The buddy's face and the panel follow the control task's phase.
        controlPhaseCancellable = computerControlAgent.objectWillChange
            .sink { [weak self] _ in self?.objectWillChange.send() }
        bindAudioPowerLevel()
        bindShortcutTransitions()
        marks.onAllGone = { [weak self] in
            guard let self, self.isOverlayOnlyForMarks else { return }
            self.hideTransientOverlay()
        }
        bindScreenEye()
        bindRevision()
        refreshMemoryEntryCount()
        refreshDictionaryEntryCount()
        // Eagerly touch the Claude API so its TLS warmup handshake completes
        // well before the onboarding demo fires at ~40s into the video.
        _ = claudeAPI

        // If the user already completed onboarding AND all permissions are
        // still granted, show the cursor overlay immediately. If permissions
        // were revoked (e.g. signing change), don't show the cursor — the
        // panel will show the permissions UI instead.
        if hasCompletedOnboarding && allPermissionsGranted && isThambiCursorEnabled {
            overlayWindowManager.hasShownOverlayBefore = true
            overlayWindowManager.showOverlay(onScreens: NSScreen.screens, companionManager: self)
            isOverlayVisible = true
        }
    }

    /// Called by BlueCursorView after the buddy finishes its pointing
    /// animation and returns to cursor-following mode.
    /// Triggers the onboarding sequence — dismisses the panel and restarts
    /// the overlay so the welcome animation plays.
    func triggerOnboarding() {
        // Post notification so the panel manager can dismiss the panel
        NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)

        // Mark onboarding as completed so the Start button won't appear
        // again on future launches — the cursor will auto-show instead
        hasCompletedOnboarding = true


        // Show the overlay for the first time — isFirstAppearance triggers
        // the welcome animation and the onboarding hint
        overlayWindowManager.showOverlay(onScreens: NSScreen.screens, companionManager: self)
        isOverlayVisible = true
    }

    func clearDetectedElementLocation() {
        detectedElementScreenLocation = nil
        detectedElementDisplayFrame = nil
        detectedElementBubbleText = nil
        detectedElementLayoutMap = nil
    }

    func stop() {
        globalPushToTalkShortcutMonitor.stop()
        buddyDictationManager.cancelCurrentDictation()
        overlayWindowManager.hideOverlay()
        transientHideTask?.cancel()

        currentResponseTask?.cancel()
        currentResponseTask = nil
        systemSpeechTTSClient.stopPlayback()
        shortcutTransitionCancellable?.cancel()
        escapeKeyCancellable?.cancel()
        markKeysCancellables = []
        marks.answerStopped()
        clearScreenMarks()
        typeQuestionShortcutCancellable?.cancel()
        dictationShortcutCancellable?.cancel()
        pendingTypeAnywhereStartTask?.cancel()
        bargeInMonitor.stop()
        stopComputerControl()
        captionsPanelController.hide()
        isAnswerInProgress = false
        voiceStateCancellable?.cancel()
        audioPowerCancellable?.cancel()
        screenEyeCancellable?.cancel()
        accessibilityCheckTimer?.invalidate()
        accessibilityCheckTimer = nil
        becameActiveCancellable = nil
    }

    /// Looks at the permissions. Only what changed is published: every view that watches the manager
    /// draws itself again for each thing that is.
    func refreshAllPermissions() {
        let hasAccessibility = WindowPositionManager.hasAccessibilityPermission()
        if hasAccessibility {
            globalPushToTalkShortcutMonitor.start()
        } else {
            globalPushToTalkShortcutMonitor.stop()
        }
        let hasScreenRecording = WindowPositionManager.hasScreenRecordingPermission()
        let hasMicrophone = AVCaptureDevice.authorizationStatus(for: .audio) == .authorized

        if hasAccessibility != hasAccessibilityPermission || hasScreenRecording != hasScreenRecordingPermission || hasMicrophone != hasMicrophonePermission {
            if hasAccessibility != hasAccessibilityPermission { hasAccessibilityPermission = hasAccessibility }
            if hasScreenRecording != hasScreenRecordingPermission { hasScreenRecordingPermission = hasScreenRecording }
            if hasMicrophone != hasMicrophonePermission { hasMicrophonePermission = hasMicrophone }
            print("🔑 Permissions — accessibility: \(hasAccessibilityPermission), screen: \(hasScreenRecordingPermission), mic: \(hasMicrophonePermission), screenContent: \(hasScreenContentPermission)")
        }
        // Screen content permission is persisted — once the user has approved the
        // macOS picker, we don't need to re-check it.
        if !hasScreenContentPermission, UserDefaults.standard.bool(forKey: "hasScreenContentPermission") {
            hasScreenContentPermission = true
        }
        if accessibilityCheckTimer != nil { schedulePermissionCheck() }
    }

    /// Triggers the macOS screen content picker by performing a dummy
    /// screenshot capture. Once the user approves, we persist the grant
    /// so they're never asked again during onboarding.
    /// While "Thambi can see my screen" is off nothing is captured, and `allPermissionsGranted`
    /// does not wait for it.
    @Published private(set) var isRequestingScreenContent = false

    func requestScreenContentPermission() {
        guard !isRequestingScreenContent, !ScreenEyeControl.shared.isClosed else { return }
        isRequestingScreenContent = true
        Task {
            do {
                let didCapture = try await CompanionScreenCaptureUtility.checkScreenContentPermission()
                await MainActor.run {
                    isRequestingScreenContent = false
                    guard didCapture else { return }
                    hasScreenContentPermission = true
                    UserDefaults.standard.set(true, forKey: "hasScreenContentPermission")
                    showOverlayIfReady()
                }
            } catch {
                print("⚠️ Screen content permission request failed: \(error)")
                await MainActor.run { isRequestingScreenContent = false }
            }
        }
    }

    // MARK: - Private

    /// Triggers the system microphone prompt if the user has never been asked.
    /// Once granted/denied the status sticks and polling picks it up.
    func promptForMicrophoneIfNotDetermined() {
        guard AVCaptureDevice.authorizationStatus(for: .audio) == .notDetermined else { return }
        AVCaptureDevice.requestAccess(for: .audio) { [weak self] granted in
            Task { @MainActor [weak self] in
                self?.hasMicrophonePermission = granted
            }
        }
    }

    /// Polls all permissions frequently so the UI updates live after the
    /// user grants them in System Settings. Screen Recording is the exception —
    /// macOS requires an app restart for that one to take effect.
    func startPermissionPolling() {
        schedulePermissionCheck()
        // Coming back from System Settings.
        becameActiveCancellable = NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)
            .sink { [weak self] _ in self?.refreshAllPermissions() }
    }

    /// Often while something is missing, or the talk keys can't be heard yet. Once all is there it only
    /// has to notice that something was taken away.
    private func schedulePermissionCheck() {
        let seconds: TimeInterval = allPermissionsGranted && globalPushToTalkShortcutMonitor.isListening ? 10 : 1.5
        guard accessibilityCheckTimer?.timeInterval != seconds else { return }
        accessibilityCheckTimer?.invalidate()
        accessibilityCheckTimer = Timer.scheduledTimer(withTimeInterval: seconds, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.refreshAllPermissions()
            }
        }
        accessibilityCheckTimer?.tolerance = seconds / 10
    }

    func bindAudioPowerLevel() {
        audioPowerCancellable = buddyDictationManager.$currentAudioPowerLevel
            .receive(on: DispatchQueue.main)
            .sink { [weak self] powerLevel in
                self?.currentAudioPowerLevel = powerLevel
            }
    }

    func bindVoiceStateObservation() {
        voiceStateCancellable = buddyDictationManager.$isRecordingFromKeyboardShortcut
            .combineLatest(
                buddyDictationManager.$isFinalizingTranscript,
                buddyDictationManager.$isPreparingToRecord
            )
            .receive(on: DispatchQueue.main)
            .sink { [weak self] isRecording, isFinalizing, isPreparing in
                guard let self else { return }
                // Don't override .responding — the AI response pipeline
                // manages that state directly until streaming finishes.
                guard self.voiceState != .responding else { return }

                if isFinalizing {
                    self.voiceState = .processing
                } else if isRecording {
                    self.voiceState = .listening
                } else if isPreparing {
                    self.voiceState = .processing
                } else {
                    self.voiceState = .idle
                    // If the user pressed and released the hotkey without
                    // saying anything, no response task runs — schedule the
                    // transient hide here so the overlay doesn't get stuck.
                    // Only do this when no response is in flight, otherwise
                    // the brief idle gap between recording and processing
                    // would prematurely hide the overlay.
                    if !self.isAnswerInProgress {
                        self.scheduleTransientHideIfNeeded()
                    }
                }
            }
    }

    func bindShortcutTransitions() {
        shortcutTransitionCancellable = globalPushToTalkShortcutMonitor
            .shortcutTransitionPublisher
            .receive(on: DispatchQueue.main)
            .sink { [weak self] transition in
                self?.handleShortcutTransition(transition)
            }

        // Escape takes back the last stroke while the student draws, stops the answer while there is
        // one, and otherwise clears the marks. Thambi only listens for the key; the app in front
        // still gets it.
        escapeKeyCancellable = globalPushToTalkShortcutMonitor
            .escapeKeyPublisher
            .receive(on: DispatchQueue.main)
            .sink { [weak self] in
                guard let self else { return }
                if self.studentSketchController.isActive {
                    self.undoStudentSketch()
                } else if self.isAnswerInProgress {
                    self.stopAnswer()
                } else if self.marks.isShowing {
                    self.marks.clear()
                }
            }
        bindMarkKeys()

        typeQuestionShortcutCancellable = globalPushToTalkShortcutMonitor
            .typeQuestionShortcutPublisher
            .receive(on: DispatchQueue.main)
            .sink { [weak self] in
                self?.openTypeQuestionBox()
            }

        dictationShortcutCancellable = globalPushToTalkShortcutMonitor
            .dictationShortcutTransitionPublisher
            .receive(on: DispatchQueue.main)
            .sink { [weak self] transition in
                self?.handleDictationShortcutTransition(transition)
            }
    }

    /// Control + Option + X, and the keys that turn a slideshow's page. Both only act while there are
    /// marks for them.
    private func bindMarkKeys() {
        markKeysCancellables = []
        globalPushToTalkShortcutMonitor.isPageFollowed = { [weak self] in self?.marks.isFollowingPage == true }
        globalPushToTalkShortcutMonitor.pageTurnKeyPublisher
            .receive(on: DispatchQueue.main)
            .sink { [weak self] in self?.marks.pageTurnKeyPressed() }
            .store(in: &markKeysCancellables)
        globalPushToTalkShortcutMonitor.clearMarksShortcutPublisher
            .receive(on: DispatchQueue.main)
            .sink { [weak self] in
                guard let self, self.marks.isShowing else { return }
                self.dropHalfStartedRecording()
                self.marks.clear()
            }
            .store(in: &markKeysCancellables)
    }

    /// One voice at a time, and none while the microphone listens: a revision waits, and an answer
    /// ends when the student goes on with a revision.
    private func bindRevision() {
        let revisions = RevisionStore.shared
        revisions.beforeReading = { [weak self] in if self?.isAnswerInProgress == true { self?.stopAnswer() } }
        revisions.isBusy = { [weak self] in self?.isAnswerInProgress == true || self?.buddyDictationManager.isDictationInProgress == true }
        $isAnswerInProgress
            .merge(with: buddyDictationManager.$isPreparingToRecord, LectureRecorder.shared.$phase.map { $0 == .recording || $0 == .finishing })
            .filter { $0 }
            .sink { _ in revisions.pause() }
            .store(in: &revisionCancellables)
    }

    // MARK: - Stop, and typed questions

    /// Stops the answer right away: the request, the voice, the pointing and the captions.
    func stopErrorSpeech() {
        if errorSpeechSynthesizer.isSpeaking { errorSpeechSynthesizer.stopSpeaking() }
    }

    func stopAnswer() {
        stopComputerControl()
        TimingStore.forget()
        currentResponseTask?.cancel()
        currentResponseTask = nil
        systemSpeechTTSClient.stopPlayback()
        bargeInMonitor.stop()
        stopErrorSpeech()
        clearDetectedElementLocation()
        marks.answerStopped()
        clearStudentSketches()
        drawingPanelController.revealAll()
        pendingSpeechSyncedPointTargetCount = 0
        isAnswerInProgress = false
        if !buddyDictationManager.isDictationInProgress {
            voiceState = .idle
        }
        scheduleTransientHideIfNeeded()
        print("⏹️ Answer stopped")
    }

    /// For a shortcut that shares its keys with push-to-talk: holding them began a recording and
    /// opened the drawing surfaces. Both go, because letting go of the keys is not told any more.
    private func dropHalfStartedRecording() {
        pendingKeyboardShortcutStartTask?.cancel()
        pendingKeyboardShortcutStartTask = nil
        studentSketchController.end()
        dropEarlyLook()
        clearStudentSketches()
        buddyDictationManager.cancelCurrentDictation(preserveDraftText: false)
        globalPushToTalkShortcutMonitor.resetPressedState()
    }

    /// Control + Option + T: opens the panel with the typing box ready.
    func openTypeQuestionBox() {
        dropHalfStartedRecording()
        claudeAPI.warmUpConnection()

        NotificationCenter.default.post(name: .thambiShowTypeQuestion, object: nil)
        typeQuestionFocusRequestCount += 1
    }

    /// Asks a typed question exactly as if it had been spoken: Thambi looks at the screen and
    /// answers out loud. Returns false when there was nothing to ask.
    @discardableResult
    func askTypedQuestion(_ typedText: String) -> Bool {
        guard let question = ThambiSettings.preparedTypedQuestion(typedText) else { return false }

        transientHideTask?.cancel()
        transientHideTask = nil
        isOverlayOnlyForMarks = false
        if !isThambiCursorEnabled && !isOverlayVisible {
            overlayWindowManager.hasShownOverlayBefore = true
            overlayWindowManager.showOverlay(onScreens: NSScreen.screens, companionManager: self)
            isOverlayVisible = true
        }
        // Close the panel so it isn't covering the screen while Thambi points.
        NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)

        buddyDictationManager.cancelCurrentDictation(preserveDraftText: false)
        dropEarlyLook()
        clearDetectedElementLocation()
        SystemSpeechTTSClient.warmUpNeuralVoice()

        TimingStore.began(.typed)
        lastTranscript = question
        print("⌨️ Companion received typed question (\(question.count) chars)")
        if answerLocallyIfPossible(question) { return true }
        if !startComputerControlIfAsked(transcript: question) {
            sendTranscriptToClaudeWithScreenshot(transcript: question)
        }
        return true
    }

    func handleShortcutTransition(_ transition: BuddyPushToTalkShortcut.ShortcutTransition) {
        switch transition {
        case .pressed:
            guard !buddyDictationManager.isDictationInProgress else { return }
            pendingTypeAnywhereStartTask?.cancel()
            pendingTypeAnywhereStartTask = nil
            isTypingByVoice = false
            bargeInMonitor.stop()
            // An apology still being spoken would be picked up by the microphone as the question.
            stopErrorSpeech()
            RevisionStore.shared.pause()
            // Talking to Thambi again always stops whatever it was doing on the Mac.
            stopComputerControl()

            // Cancel any pending transient hide so the overlay stays visible
            transientHideTask?.cancel()
            transientHideTask = nil
            isOverlayOnlyForMarks = false

            // If the cursor is hidden, bring it back transiently for this interaction
            if !isThambiCursorEnabled && !isOverlayVisible {
                overlayWindowManager.hasShownOverlayBefore = true
                overlayWindowManager.showOverlay(onScreens: NSScreen.screens, companionManager: self)
                isOverlayVisible = true
            }

            // Dismiss the menu bar panel so it doesn't cover the screen
            NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)

            // Draw while talking: while the keys are held, a drag marks part of the screen.
            clearStudentSketches()
            if ThambiSettings.drawWhileTalking {
                studentSketchController.begin { [weak self] sketch in
                    self?.studentSketches.append(sketch)
                    print("✏️ You marked part of the screen (\(sketch.points.count) points)")
                }
            }

            // Cancel any in-progress response and TTS from a previous utterance
            currentResponseTask?.cancel()
            systemSpeechTTSClient.stopPlayback()
            clearDetectedElementLocation()
            marks.answerInterrupted()
            // Before the recording starts, or its "listening" would be held back by the old answer.
            voiceDidFinish()
            isAnswerInProgress = false
            // If the voice model was unloaded while idle, start loading it now, while the user talks.
            SystemSpeechTTSClient.warmUpNeuralVoice()
            claudeAPI.warmUpConnection()
            dropEarlyLook()

            // Dismiss the onboarding prompt if it's showing
            if showOnboardingPrompt {
                withAnimation(.easeOut(duration: 0.3)) {
                    onboardingPromptOpacity = 0.0
                }
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) {
                    self.showOnboardingPrompt = false
                    self.onboardingPromptText = ""
                }
            }
    


            pendingKeyboardShortcutStartTask?.cancel()
            pendingKeyboardShortcutStartTask = Task {
                await buddyDictationManager.startPushToTalkFromKeyboardShortcut(
                    currentDraftText: "",
                    updateDraftText: { _ in
                        // Partial transcripts are hidden (waveform-only UI)
                    },
                    submitDraftText: { [weak self] heardTranscript in
                        TimingStore.reached(.transcript)
                        // The learned dictionary fixes names and course terms the recogniser got wrong.
                        let finalTranscript = ThambiDictionary.applying(ThambiDictionary.load(), to: heardTranscript)
                        self?.lastTranscript = finalTranscript
                        // The words themselves are never logged.
                        print("🗣️ Question heard (\(finalTranscript.count) chars)")
                        guard let self, !self.answerLocallyIfPossible(finalTranscript) else { return }
                        if !self.startComputerControlIfAsked(transcript: finalTranscript) {
                            self.sendTranscriptToClaudeWithScreenshot(transcript: finalTranscript)
                        }
                    }
                )
                // Questions are heard on this Mac, and this Mac can't yet (its language, or the
                // permission): say why, or holding the keys would just do nothing.
                if !NetworkGate.app.isOpen(.speech), !Task.isCancelled, !buddyDictationManager.isDictationInProgress,
                   let problem = buddyDictationManager.lastErrorMessage {
                    sayWithTheMacsVoice(problem)
                }
            }
        case .released:
            // Cancel the pending start task in case the user released the shortcut
            // before the async startPushToTalk had a chance to begin recording.
            // Without this, a quick press-and-release drops the release event and
            // leaves the waveform overlay stuck on screen indefinitely.
            pendingKeyboardShortcutStartTask?.cancel()
            pendingKeyboardShortcutStartTask = nil
            studentSketchController.end()
            TimingStore.began(.spoken)
            // Before the recording ends: what was heard so far decides whether to look at all.
            lookBeforeTheLastWords()
            buddyDictationManager.stopPushToTalkFromKeyboardShortcut()
        case .none:
            break
        }
    }

    // MARK: - Shut down completely (LOCAL ADDITION)

    /// The "Shut down & remove access" button: stops any old Thambi voice server,
    /// removes Thambi's Screen Recording, Accessibility, Microphone and Input Monitoring permissions,
    /// and quits. Afterwards nothing of Thambi is running or allowed to see or hear anything; the next
    /// launch asks for the permissions again.
    func shutDownCompletelyAndRemovePermissions() {
        guard !isShuttingDown else { return }
        isShuttingDown = true
        NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)
        notesPanelController.close()
        drawingPanelController.close()
        systemSpeechTTSClient.stopPlayback()
        // Nothing listens, looks or asks for a permission again while they are taken away.
        stop()
        Task {
            let commands = ThambiShutdown.helperCommands() + ThambiShutdown.permissionCommands(forBundleIdentifier: Bundle.main.bundleIdentifier ?? "com.dharoon.thambi")
            for result in await ThambiShutdown.run(commands) {
                print("🔒 Shutdown: \(result.description) — \(result.outcome.rawValue)")
            }
            NSApp.terminate(nil)
        }
    }

    private var isShuttingDown = false

    /// How many targets of the answer being spoken have not been pointed at yet. While this is above
    /// zero the overlay stays on the current target (instead of flying back) until the voice reaches the next one.
    var pendingSpeechSyncedPointTargetCount = 0

    // MARK: - Onboarding Hint

    /// LOCAL: shown right after the welcome message (this replaces the intro video):
    /// "press ctrl + option and introduce yourself" (with whichever shortcut is chosen).
    func showOnboardingHint() {
        startOnboardingPromptStream()
    }

    func startOnboardingPromptStream() {
        let message = "press \(BuddyPushToTalkShortcut.pushToTalkDisplayText) and introduce yourself"
        onboardingPromptText = ""
        showOnboardingPrompt = true
        onboardingPromptOpacity = 0.0

        withAnimation(.easeIn(duration: 0.4)) {
            onboardingPromptOpacity = 1.0
        }

        var currentIndex = 0
        Timer.scheduledTimer(withTimeInterval: 0.03, repeats: true) { timer in
            guard currentIndex < message.count else {
                timer.invalidate()
                // Auto-dismiss after 10 seconds
                DispatchQueue.main.asyncAfter(deadline: .now() + 10.0) {
                    guard self.showOnboardingPrompt else { return }
                    withAnimation(.easeOut(duration: 0.3)) {
                        self.onboardingPromptOpacity = 0.0
                    }
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) {
                        self.showOnboardingPrompt = false
                        self.onboardingPromptText = ""
                    }
                }
                return
            }
            let index = message.index(message.startIndex, offsetBy: currentIndex)
            self.onboardingPromptText.append(message[index])
            currentIndex += 1
        }
    }
}
