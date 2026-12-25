//
//  BuddyDictationManager.swift
//  leanring-buddy
//
//  Shared push-to-talk dictation manager for the help chat and brainstorm buddy.
//  Captures microphone audio with AVAudioEngine, routes it into the active
//  transcription provider, and hands the final draft back to the active input bar.
//

import AppKit
import AVFoundation
import Combine
import Foundation
import Speech

enum BuddyPushToTalkShortcut {
    enum ShortcutOption: String, CaseIterable, Identifiable {
        case shiftFunction
        case controlOption
        case shiftControl
        case controlOptionSpace
        case shiftControlSpace

        var id: String { rawValue }

        /// How the shortcut is written in the panel: "Control + Option".
        var menuTitle: String {
            switch self {
            case .shiftFunction:
                return "Shift + Fn"
            case .controlOption:
                return "Control + Option"
            case .shiftControl:
                return "Shift + Control"
            case .controlOptionSpace:
                return "Control + Option + Space"
            case .shiftControlSpace:
                return "Shift + Control + Space"
            }
        }

        /// The order shown in the panel's shortcut menu (the default first).
        static let menuOrder: [ShortcutOption] = [.controlOption, .shiftControl, .shiftFunction, .controlOptionSpace, .shiftControlSpace]

        var displayText: String {
            switch self {
            case .shiftFunction:
                return "shift + fn"
            case .controlOption:
                return "ctrl + option"
            case .shiftControl:
                return "shift + control"
            case .controlOptionSpace:
                return "ctrl + option + space"
            case .shiftControlSpace:
                return "shift + control + space"
            }
        }

        var keyCapsuleLabels: [String] {
            switch self {
            case .shiftFunction:
                return ["shift", "fn"]
            case .controlOption:
                return ["ctrl", "option"]
            case .shiftControl:
                return ["shift", "control"]
            case .controlOptionSpace:
                return ["ctrl", "option", "space"]
            case .shiftControlSpace:
                return ["shift", "control", "space"]
            }
        }

        fileprivate var modifierOnlyFlags: NSEvent.ModifierFlags? {
            switch self {
            case .shiftFunction:
                return [.shift, .function]
            case .controlOption:
                return [.control, .option]
            case .shiftControl:
                return [.shift, .control]
            case .controlOptionSpace, .shiftControlSpace:
                return nil
            }
        }

        fileprivate var spaceShortcutModifierFlags: NSEvent.ModifierFlags? {
            switch self {
            case .shiftFunction:
                return nil
            case .controlOption:
                return nil
            case .shiftControl:
                return nil
            case .controlOptionSpace:
                return [.control, .option]
            case .shiftControlSpace:
                return [.shift, .control]
            }
        }
    }

    enum ShortcutTransition {
        case none
        case pressed
        case released
    }

    private enum ShortcutEventType {
        case flagsChanged
        case keyDown
        case keyUp
    }

    static let defaultShortcutOption: ShortcutOption = .controlOption
    private static let shortcutOptionDefaultsKey = "pushToTalkShortcutOption"

    /// The saved shortcut for a stored value; anything unknown falls back to Control + Option.
    static func shortcutOption(forStoredValue storedValue: String?) -> ShortcutOption {
        storedValue.flatMap(ShortcutOption.init(rawValue:)) ?? defaultShortcutOption
    }

    /// The push-to-talk shortcut, chosen in the panel and remembered on this Mac.
    static var currentShortcutOption: ShortcutOption = shortcutOption(
        forStoredValue: UserDefaults.standard.string(forKey: shortcutOptionDefaultsKey)
    ) {
        didSet { UserDefaults.standard.set(currentShortcutOption.rawValue, forKey: shortcutOptionDefaultsKey) }
    }
    static let pushToTalkKeyCode: UInt16 = 49 // Space
    static var pushToTalkDisplayText: String { currentShortcutOption.displayText }
    static var pushToTalkTooltipText: String { "push to talk (\(pushToTalkDisplayText))" }

    /// Whether the ask keys are down, from what the keyboard says now rather than from an event.
    static func isShortcutHeld(modifierFlagsRawValue: UInt64, isSpaceDown: Bool, option: ShortcutOption = currentShortcutOption) -> Bool {
        let heldFlags = NSEvent.ModifierFlags(rawValue: UInt(modifierFlagsRawValue))
        if let wantedFlags = option.modifierOnlyFlags { return heldFlags.contains(wantedFlags) }
        // With Space in it, a recording goes on until Space comes up, whatever the other keys do.
        return isSpaceDown
    }

    // MARK: - Type anywhere by voice

    /// The keys you hold to dictate into the app in front. Always includes Command, which the
    /// ask shortcut never does, so the two can't be confused.
    enum DictationShortcutOption: String, CaseIterable, Identifiable {
        case optionCommand
        case controlCommand
        case shiftCommandOption
        case off

        var id: String { rawValue }

        var menuTitle: String {
            switch self {
            case .optionCommand: return "Option + Command"
            case .controlCommand: return "Control + Command"
            case .shiftCommandOption: return "Shift + Option + Command"
            case .off: return "Off"
            }
        }

        var modifierFlags: NSEvent.ModifierFlags? {
            switch self {
            case .optionCommand: return [.option, .command]
            case .controlCommand: return [.control, .command]
            case .shiftCommandOption: return [.shift, .option, .command]
            case .off: return nil
            }
        }
    }

    private static let dictationShortcutDefaultsKey = "dictationShortcutOption"

    static func dictationShortcutOption(forStoredValue storedValue: String?) -> DictationShortcutOption {
        storedValue.flatMap(DictationShortcutOption.init(rawValue:)) ?? .optionCommand
    }

    static var currentDictationShortcutOption: DictationShortcutOption = dictationShortcutOption(
        forStoredValue: UserDefaults.standard.string(forKey: dictationShortcutDefaultsKey)
    ) {
        didSet { UserDefaults.standard.set(currentDictationShortcutOption.rawValue, forKey: dictationShortcutDefaultsKey) }
    }

    /// True only when exactly the dictation keys are down: holding one more modifier means some other shortcut.
    static func isDictationShortcutHeld(modifierFlagsRawValue: UInt64, option: DictationShortcutOption = currentDictationShortcutOption) -> Bool {
        guard let wantedFlags = option.modifierFlags else { return false }
        let heldFlags = NSEvent.ModifierFlags(rawValue: UInt(modifierFlagsRawValue))
            .intersection([.control, .option, .shift, .command, .function])
        return heldFlags == wantedFlags
    }

    // MARK: - Other global keys

    static let escapeKeyCode: UInt16 = 53
    static let typeQuestionKeyCode: UInt16 = 17 // T
    static let typeQuestionShortcutDisplayText = "Control + Option + T"

    /// Control + Option + T opens the box for typing a question.
    static func isTypeQuestionShortcut(keyCode: UInt16, modifierFlagsRawValue: UInt64) -> Bool {
        let modifierFlags = NSEvent.ModifierFlags(rawValue: UInt(modifierFlagsRawValue)).intersection(.deviceIndependentFlagsMask)
        return keyCode == typeQuestionKeyCode
            && modifierFlags.isSuperset(of: [.control, .option])
            && !modifierFlags.contains(.command)
    }

    static let clearMarksKeyCode: UInt16 = 7 // X
    static let clearMarksShortcutDisplayText = "Control + Option + X"

    /// Control + Option + X takes Thambi's marks off the screen.
    static func isClearMarksShortcut(keyCode: UInt16, modifierFlagsRawValue: UInt64) -> Bool {
        let modifierFlags = NSEvent.ModifierFlags(rawValue: UInt(modifierFlagsRawValue)).intersection(.deviceIndependentFlagsMask)
        return keyCode == clearMarksKeyCode
            && modifierFlags.isSuperset(of: [.control, .option])
            && !modifierFlags.contains(.command)
    }

    /// A key that would turn the page of a slideshow: pressed alone, not as part of a shortcut.
    static func isPageTurnKey(keyCode: UInt16, modifierFlagsRawValue: UInt64) -> Bool {
        MarkPersistence.turnsThePage(keyCode: keyCode)
            && NSEvent.ModifierFlags(rawValue: UInt(modifierFlagsRawValue)).isDisjoint(with: [.command, .control, .option])
    }

    static func shortcutTransition(
        for event: NSEvent,
        wasShortcutPreviouslyPressed: Bool
    ) -> ShortcutTransition {
        guard let shortcutEventType = shortcutEventType(for: event.type) else { return .none }

        return shortcutTransition(
            for: shortcutEventType,
            keyCode: event.keyCode,
            modifierFlags: event.modifierFlags.intersection(.deviceIndependentFlagsMask),
            wasShortcutPreviouslyPressed: wasShortcutPreviouslyPressed
        )
    }

    static func shortcutTransition(
        for eventType: CGEventType,
        keyCode: UInt16,
        modifierFlagsRawValue: UInt64,
        wasShortcutPreviouslyPressed: Bool
    ) -> ShortcutTransition {
        guard let shortcutEventType = shortcutEventType(for: eventType) else { return .none }

        return shortcutTransition(
            for: shortcutEventType,
            keyCode: keyCode,
            modifierFlags: NSEvent.ModifierFlags(rawValue: UInt(modifierFlagsRawValue))
                .intersection(.deviceIndependentFlagsMask),
            wasShortcutPreviouslyPressed: wasShortcutPreviouslyPressed
        )
    }

    private static func shortcutEventType(for eventType: NSEvent.EventType) -> ShortcutEventType? {
        switch eventType {
        case .flagsChanged:
            return .flagsChanged
        case .keyDown:
            return .keyDown
        case .keyUp:
            return .keyUp
        default:
            return nil
        }
    }

    private static func shortcutEventType(for eventType: CGEventType) -> ShortcutEventType? {
        switch eventType {
        case .flagsChanged:
            return .flagsChanged
        case .keyDown:
            return .keyDown
        case .keyUp:
            return .keyUp
        default:
            return nil
        }
    }

    private static func shortcutTransition(
        for shortcutEventType: ShortcutEventType,
        keyCode: UInt16,
        modifierFlags: NSEvent.ModifierFlags,
        wasShortcutPreviouslyPressed: Bool
    ) -> ShortcutTransition {
        if let modifierOnlyFlags = currentShortcutOption.modifierOnlyFlags {
            guard shortcutEventType == .flagsChanged else { return .none }

            let isShortcutCurrentlyPressed = modifierFlags.contains(modifierOnlyFlags)

            if isShortcutCurrentlyPressed && !wasShortcutPreviouslyPressed {
                return .pressed
            }

            if !isShortcutCurrentlyPressed && wasShortcutPreviouslyPressed {
                return .released
            }

            return .none
        }

        guard let pushToTalkModifierFlags = currentShortcutOption.spaceShortcutModifierFlags else {
            return .none
        }

        let matchesModifierFlags = modifierFlags.isSuperset(of: pushToTalkModifierFlags)

        if shortcutEventType == .keyDown
            && keyCode == pushToTalkKeyCode
            && matchesModifierFlags
            && !wasShortcutPreviouslyPressed {
            return .pressed
        }

        if shortcutEventType == .keyUp
            && keyCode == pushToTalkKeyCode
            && wasShortcutPreviouslyPressed {
            return .released
        }

        return .none
    }
}

enum BuddyDictationPermissionProblem {
    case microphoneAccessDenied
    case speechRecognitionDenied
}

private enum BuddyDictationStartSource {
    case microphoneButton
    case keyboardShortcut
}

private struct BuddyDictationDraftCallbacks {
    let updateDraftText: (String) -> Void
    let submitDraftText: (String) -> Void
}

/// LOCAL FIX: thread-safe handoff between the microphone tap (audio thread) and the
/// transcription session (which needs ~1-2s to fetch a token and open its websocket).
/// Audio captured before the session is ready is held here, then flushed in order, so
/// the first words of a push-to-talk utterance are no longer lost.
final class MicrophoneAudioHandoff: @unchecked Sendable {
    private let lock = NSLock()
    private var bufferedAudio: [AVAudioPCMBuffer] = []
    private var readySession: (any BuddyStreamingTranscriptionSession)?
    /// ~20s of audio at 1024-frame buffers; a safety cap so a stuck connection can't grow memory forever.
    private let maximumBufferedAudioBuffers = 1_000

    private var receivedBuffers = 0

    /// How many microphone buffers have arrived since the last reset (0 means the microphone is silent or stuck).
    var receivedBufferCount: Int {
        lock.lock()
        defer { lock.unlock() }
        return receivedBuffers
    }

    func reset() {
        lock.lock()
        bufferedAudio.removeAll()
        readySession = nil
        receivedBuffers = 0
        lock.unlock()
    }

    /// Called on the audio thread for every microphone buffer.
    func handle(_ audioBuffer: AVAudioPCMBuffer) {
        lock.lock()
        receivedBuffers += 1
        if let readySession {
            lock.unlock()
            readySession.appendAudioBuffer(audioBuffer)
            return
        }
        if bufferedAudio.count < maximumBufferedAudioBuffers, let copiedBuffer = Self.copy(of: audioBuffer) {
            bufferedAudio.append(copiedBuffer)
        }
        lock.unlock()
    }

    /// Sends everything captured so far to the session in order, then switches to live pass-through.
    /// Returns how many buffered chunks were flushed.
    @discardableResult
    func activate(session: any BuddyStreamingTranscriptionSession) -> Int {
        lock.lock()
        let flushedBufferCount = bufferedAudio.count
        for bufferedBuffer in bufferedAudio {
            session.appendAudioBuffer(bufferedBuffer)
        }
        bufferedAudio.removeAll()
        readySession = session
        lock.unlock()
        return flushedBufferCount
    }

    /// The engine reuses tap buffers after the callback returns, so held audio must be copied.
    private static func copy(of sourceBuffer: AVAudioPCMBuffer) -> AVAudioPCMBuffer? {
        guard let copiedBuffer = AVAudioPCMBuffer(pcmFormat: sourceBuffer.format, frameCapacity: sourceBuffer.frameLength) else {
            return nil
        }
        copiedBuffer.frameLength = sourceBuffer.frameLength
        let channelCount = Int(sourceBuffer.format.channelCount)
        let frameCount = Int(sourceBuffer.frameLength)
        if let sourceFloatChannels = sourceBuffer.floatChannelData, let copiedFloatChannels = copiedBuffer.floatChannelData {
            for channelIndex in 0..<channelCount {
                copiedFloatChannels[channelIndex].update(from: sourceFloatChannels[channelIndex], count: frameCount)
            }
        } else if let sourceInt16Channels = sourceBuffer.int16ChannelData, let copiedInt16Channels = copiedBuffer.int16ChannelData {
            for channelIndex in 0..<channelCount {
                copiedInt16Channels[channelIndex].update(from: sourceInt16Channels[channelIndex], count: frameCount)
            }
        } else {
            return nil
        }
        return copiedBuffer
    }
}

@MainActor
final class BuddyDictationManager: NSObject, ObservableObject {
    private static let defaultFinalTranscriptFallbackDelaySeconds: TimeInterval = 2.4
    private static let recordedAudioPowerHistoryLength = 44
    private static let recordedAudioPowerHistoryBaselineLevel: CGFloat = 0.02
    private static let recordedAudioPowerHistorySampleIntervalSeconds: TimeInterval = 0.07

    @Published private(set) var isRecordingFromMicrophoneButton = false
    @Published private(set) var isRecordingFromKeyboardShortcut = false
    @Published private(set) var isKeyboardShortcutSessionActiveOrFinalizing = false
    @Published private(set) var isFinalizingTranscript = false
    @Published private(set) var isPreparingToRecord = false
    @Published private(set) var currentAudioPowerLevel: CGFloat = 0
    @Published private(set) var recordedAudioPowerHistory = Array(
        repeating: BuddyDictationManager.recordedAudioPowerHistoryBaselineLevel,
        count: BuddyDictationManager.recordedAudioPowerHistoryLength
    )
    @Published private(set) var microphoneButtonRecordingStartedAt: Date?
    @Published private(set) var transcriptionProviderDisplayName = ""
    @Published var lastErrorMessage: String?
    @Published private(set) var currentPermissionProblem: BuddyDictationPermissionProblem?

    var isDictationInProgress: Bool {
        isPreparingToRecord || isRecordingFromMicrophoneButton || isRecordingFromKeyboardShortcut || isFinalizingTranscript
    }

    var isActivelyRecordingAudio: Bool {
        isRecordingFromMicrophoneButton || isRecordingFromKeyboardShortcut
    }

    var isMicrophoneButtonActivelyRecordingAudio: Bool {
        isRecordingFromMicrophoneButton
    }

    var isMicrophoneButtonSessionBusy: Bool {
        activeStartSource == .microphoneButton
            && (isPreparingToRecord || isRecordingFromMicrophoneButton || isFinalizingTranscript)
    }

    var needsInitialPermissionPrompt: Bool {
        if activeTranscriptionProvider.requiresSpeechRecognitionPermission {
            return AVCaptureDevice.authorizationStatus(for: .audio) == .notDetermined
                || SFSpeechRecognizer.authorizationStatus() == .notDetermined
        }

        return AVCaptureDevice.authorizationStatus(for: .audio) == .notDetermined
    }

    private var transcriptionProvider: any BuddyTranscriptionProvider

    /// Picks the recogniser again after the "speech for questions" setting changed, or after
    /// signing in or out (AssemblyAI needs a Thambi Cloud token; without one it is Apple Speech).
    /// During a recording the change waits until that recording ends.
    func reloadTranscriptionProvider() {
        guard !isDictationInProgress else {
            needsTranscriptionProviderReload = true
            return
        }
        needsTranscriptionProviderReload = false
        transcriptionProvider = BuddyTranscriptionProviderFactory.makeDefaultProvider()
        transcriptionProviderDisplayName = transcriptionProvider.displayName
    }
    private var needsTranscriptionProviderReload = false
    private var accountObservers: [NSObjectProtocol] = []
    /// Set for one recording when it must use a different recogniser (typing by voice is always on-device).
    private var transcriptionProviderForCurrentSession: (any BuddyTranscriptionProvider)?
    private var activeTranscriptionProvider: any BuddyTranscriptionProvider {
        transcriptionProviderForCurrentSession ?? transcriptionProvider
    }
    private let audioEngine = AVAudioEngine()
    /// Mic failover: true once this recording has already been moved to the Mac's own microphone.
    private var hasFailedOverToBuiltInMicrophone = false
    private var microphoneWatchdogWorkItem: DispatchWorkItem?
    private var audioEngineConfigurationObserver: NSObjectProtocol?
    /// Shown in the panel after a failover ("Using the Mac's microphone").
    @Published private(set) var microphoneNotice: String?
    private let microphoneAudioHandoff = MicrophoneAudioHandoff()
    private var captureStartedAt: Date?
    private var captureStoppedAt: Date?
    /// If the user releases the shortcut before the transcription session has connected,
    /// give the connection this long to finish and deliver a transcript.
    private static let sessionStillConnectingFallbackDelaySeconds: TimeInterval = 10
    private var activeTranscriptionSession: (any BuddyStreamingTranscriptionSession)?
    private var activeStartSource: BuddyDictationStartSource?
    /// Which recording is going on. What an older one still reports is not taken for this one's.
    private var currentRecording: UUID?
    private var draftCallbacks: BuddyDictationDraftCallbacks?
    private var draftTextBeforeCurrentDictation = ""
    private var latestRecognizedText = ""
    /// What the live transcript has of the question being spoken. The final words may still differ.
    var wordsHeardSoFar: String { latestRecognizedText.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var shouldAutomaticallySubmitFinalDraft = false
    private var hasFinishedCurrentDictationSession = false
    private var finalizeFallbackWorkItem: DispatchWorkItem?
    private var pendingStartRequestIdentifier = UUID()
    private var contextualKeyterms: [String] = []
    private var lastRecordedAudioPowerSampleDate = Date.distantPast
    private var activePermissionRequestTask: Task<Bool, Never>?
    /// Timestamp of the last completed permission request, used to debounce
    /// rapid follow-up requests that arrive before macOS updates its cache.
    private var lastPermissionRequestCompletedAt: Date?

    override init() {
        let transcriptionProvider = BuddyTranscriptionProviderFactory.makeDefaultProvider()
        self.transcriptionProvider = transcriptionProvider
        self.transcriptionProviderDisplayName = transcriptionProvider.displayName
        super.init()
        // Headphones connected or removed mid-sentence: carry on with the microphone that is there now.
        audioEngineConfigurationObserver = NotificationCenter.default.addObserver(
            forName: .AVAudioEngineConfigurationChange, object: audioEngine, queue: .main
        ) { [weak self] _ in
            Task { @MainActor in self?.handleAudioDeviceChange() }
        }
        // The recogniser was picked at launch; a student who signs in during onboarding (or signs
        // out) would otherwise keep the wrong one until Thambi is relaunched.
        for name in [ThambiCloud.changedNotification, ThambiAccount.changedNotification] {
            accountObservers.append(NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                Task { @MainActor in self?.reloadTranscriptionProvider() }
            })
        }
    }

    deinit {
        if let audioEngineConfigurationObserver {
            NotificationCenter.default.removeObserver(audioEngineConfigurationObserver)
        }
        for observer in accountObservers { NotificationCenter.default.removeObserver(observer) }
    }

    func updateContextualKeyterms(_ contextualKeyterms: [String]) {
        self.contextualKeyterms = contextualKeyterms
    }

    func startPersistentDictationFromMicrophoneButton(
        currentDraftText: String,
        updateDraftText: @escaping (String) -> Void,
        submitDraftText: @escaping (String) -> Void
    ) async {
        await startPushToTalk(
            startSource: .microphoneButton,
            currentDraftText: currentDraftText,
            updateDraftText: updateDraftText,
            submitDraftText: submitDraftText,
            shouldAutomaticallySubmitFinalDraftOnStop: false
        )
    }

    func startPushToTalkFromKeyboardShortcut(
        currentDraftText: String,
        transcriptionProviderOverride: (any BuddyTranscriptionProvider)? = nil,
        updateDraftText: @escaping (String) -> Void,
        submitDraftText: @escaping (String) -> Void
    ) async {
        guard !isDictationInProgress else { return }
        transcriptionProviderForCurrentSession = transcriptionProviderOverride
        await startPushToTalk(
            startSource: .keyboardShortcut,
            currentDraftText: currentDraftText,
            updateDraftText: updateDraftText,
            submitDraftText: submitDraftText,
            shouldAutomaticallySubmitFinalDraftOnStop: currentDraftText
                .trimmingCharacters(in: .whitespacesAndNewlines)
                .isEmpty
        )
    }

    func stopPersistentDictationFromMicrophoneButton() {
        stopPushToTalk(expectedStartSource: .microphoneButton)
    }

    func stopPushToTalkFromKeyboardShortcut() {
        stopPushToTalk(expectedStartSource: .keyboardShortcut)
    }

    func cancelCurrentDictation(preserveDraftText: Bool = true) {
        pendingStartRequestIdentifier = UUID()

        guard isDictationInProgress else { return }

        finalizeFallbackWorkItem?.cancel()
        finalizeFallbackWorkItem = nil

        if preserveDraftText {
            let currentDraftText = composeDraftText(withTranscribedText: latestRecognizedText)
            draftCallbacks?.updateDraftText(currentDraftText)
        }

        audioEngine.stop()
        audioEngine.inputNode.removeTap(onBus: 0)
        activeTranscriptionSession?.cancel()

        resetSessionState()
    }

    func requestInitialPushToTalkPermissionsIfNeeded() async {
        guard needsInitialPermissionPrompt else { return }
        guard !isDictationInProgress else { return }

        lastErrorMessage = nil
        currentPermissionProblem = nil
        isPreparingToRecord = true

        NSApplication.shared.activate(ignoringOtherApps: true)

        do {
            try await Task.sleep(for: .milliseconds(200))
        } catch {
            // If the task is cancelled while we are waiting for macOS to bring
            // the app forward, we can safely continue into the permission check.
        }

        let hasPermissions = await requestMicrophoneAndSpeechPermissionsWithoutDuplicatePrompts()
        isPreparingToRecord = false

        if hasPermissions {
            lastErrorMessage = nil
        }
    }

    private func startPushToTalk(
        startSource: BuddyDictationStartSource,
        currentDraftText: String,
        updateDraftText: @escaping (String) -> Void,
        submitDraftText: @escaping (String) -> Void,
        shouldAutomaticallySubmitFinalDraftOnStop: Bool
    ) async {
        guard !isDictationInProgress else { return }

        print("🎙️ BuddyDictationManager: start requested (\(startSource))")

        if needsInitialPermissionPrompt {
            print("🎙️ BuddyDictationManager: requesting initial permissions")
            NSApplication.shared.activate(ignoringOtherApps: true)

            do {
                try await Task.sleep(for: .milliseconds(200))
            } catch {
                // If the task is cancelled while the app is being activated,
                // we can safely continue into the permission request.
            }
        }

        let startRequestIdentifier = UUID()
        pendingStartRequestIdentifier = startRequestIdentifier

        lastErrorMessage = nil
        currentPermissionProblem = nil
        isPreparingToRecord = true

        guard await requestMicrophoneAndSpeechPermissionsWithoutDuplicatePrompts() else {
            print("🎙️ BuddyDictationManager: permissions missing or denied")
            isPreparingToRecord = false
            return
        }
        guard !Task.isCancelled else {
            print("🎙️ BuddyDictationManager: start cancelled (shortcut released during permission check)")
            isPreparingToRecord = false
            return
        }
        guard pendingStartRequestIdentifier == startRequestIdentifier else {
            print("🎙️ BuddyDictationManager: start request superseded")
            isPreparingToRecord = false
            return
        }

        draftTextBeforeCurrentDictation = currentDraftText
        latestRecognizedText = ""
        draftCallbacks = BuddyDictationDraftCallbacks(
            updateDraftText: updateDraftText,
            submitDraftText: submitDraftText
        )
        activeStartSource = startSource
        let recording = UUID()
        currentRecording = recording
        shouldAutomaticallySubmitFinalDraft = shouldAutomaticallySubmitFinalDraftOnStop
        hasFinishedCurrentDictationSession = false
        isFinalizingTranscript = false
        isRecordingFromMicrophoneButton = startSource == .microphoneButton
        isRecordingFromKeyboardShortcut = startSource == .keyboardShortcut
        isKeyboardShortcutSessionActiveOrFinalizing = startSource == .keyboardShortcut
        currentAudioPowerLevel = 0
        recordedAudioPowerHistory = Array(
            repeating: Self.recordedAudioPowerHistoryBaselineLevel,
            count: Self.recordedAudioPowerHistoryLength
        )
        microphoneButtonRecordingStartedAt = nil
        lastRecordedAudioPowerSampleDate = .distantPast

        guard !Task.isCancelled else {
            print("🎙️ BuddyDictationManager: start cancelled (shortcut released before recording began)")
            resetSessionState()
            return
        }

        do {
            try await startRecognitionSession(for: recording)
            // The session was reset while it was still connecting (e.g. fallback timer fired); nothing more to do.
            guard currentRecording == recording else { return }
            // LOCAL FIX: releasing the shortcut cancels this task. That used to throw away the
            // recording; now only a genuine accidental tap (< 0.3s of audio) is discarded.
            let recordedSecondsBeforeRelease = (captureStoppedAt ?? Date()).timeIntervalSince(captureStartedAt ?? Date())
            guard !(Task.isCancelled && recordedSecondsBeforeRelease < 0.3) else {
                print("🎙️ BuddyDictationManager: start cancelled (shortcut released during session start)")
                audioEngine.stop()
                audioEngine.inputNode.removeTap(onBus: 0)
                activeTranscriptionSession?.cancel()
                resetSessionState()
                return
            }
            if startSource == .microphoneButton {
                microphoneButtonRecordingStartedAt = Date()
            }
            isPreparingToRecord = false
            print("🎙️ BuddyDictationManager: recognition session started")
        } catch {
            // This recording was given up while it was connecting: a newer one is not its business.
            guard currentRecording == recording else { return }
            isPreparingToRecord = false
            lastErrorMessage = userFacingErrorMessage(
                from: error,
                fallback: "couldn't start voice input. try again."
            )
            print("❌ BuddyDictationManager: failed to start recognition session (\(activeTranscriptionProvider.displayName)): \(error)")
            resetSessionState()
        }
    }

    private func stopPushToTalk(expectedStartSource: BuddyDictationStartSource) {
        pendingStartRequestIdentifier = UUID()

        guard activeStartSource == expectedStartSource else {
            isPreparingToRecord = false
            return
        }
        guard !isFinalizingTranscript else { return }

        print("🎙️ BuddyDictationManager: stop requested (\(expectedStartSource))")

        isRecordingFromMicrophoneButton = false
        isRecordingFromKeyboardShortcut = false
        isFinalizingTranscript = true

        captureStoppedAt = Date()
        let finalTranscriptFallbackDelaySeconds = activeTranscriptionSession?.finalTranscriptFallbackDelaySeconds
            ?? Self.sessionStillConnectingFallbackDelaySeconds

        audioEngine.stop()
        audioEngine.inputNode.removeTap(onBus: 0)
        activeTranscriptionSession?.requestFinalTranscript()

        finalizeFallbackWorkItem?.cancel()
        let shouldSubmitFinalDraftWhenFallbackTriggers = shouldAutomaticallySubmitFinalDraft
        let fallbackWorkItem = DispatchWorkItem { [weak self] in
            Task { @MainActor in
                self?.finishCurrentDictationSessionIfNeeded(
                    shouldSubmitFinalDraft: shouldSubmitFinalDraftWhenFallbackTriggers
                )
            }
        }
        finalizeFallbackWorkItem = fallbackWorkItem
        DispatchQueue.main.asyncAfter(
            deadline: .now() + finalTranscriptFallbackDelaySeconds,
            execute: fallbackWorkItem
        )
    }

    private func startRecognitionSession(for recording: UUID) async throws {
        activeTranscriptionSession?.cancel()
        activeTranscriptionSession = nil

        // LOCAL FIX: start recording the instant the shortcut is pressed. Fetching a token and
        // opening the websocket takes 1-2s, and the old code only started the microphone after
        // that, so short utterances were over before any audio was captured (empty transcript).
        // Audio is held in `microphoneAudioHandoff` until the session is ready, then flushed.
        let microphoneAudioHandoff = self.microphoneAudioHandoff
        microphoneAudioHandoff.reset()

        hasFailedOverToBuiltInMicrophone = false
        microphoneNotice = nil
        do {
            try startMicrophoneCapture(avoidingSystemDefault: false)
        } catch {
            // The chosen microphone would not start (common just after Bluetooth headphones connect).
            guard MicrophoneRouter.hasFallbackMicrophone else { throw error }
            print("🎙️ BuddyDictationManager: microphone failed to start (\(error.localizedDescription)); trying the Mac's own microphone")
            try startMicrophoneCapture(avoidingSystemDefault: true)
            hasFailedOverToBuiltInMicrophone = true
            microphoneNotice = "Using the Mac's microphone"
        }
        captureStartedAt = Date()
        captureStoppedAt = nil
        scheduleMicrophoneWatchdog()

        print("🎙️ BuddyDictationManager: opening transcription provider \(activeTranscriptionProvider.displayName)")

        let transcriptionProvider = self.activeTranscriptionProvider
        let transcriptionKeyterms = buildTranscriptionKeyterms()

        // Unstructured Task on purpose: releasing the shortcut cancels the calling task, and that
        // cancellation must not abort the token fetch / websocket connect while audio is buffered.
        func open(_ provider: any BuddyTranscriptionProvider) async throws -> any BuddyStreamingTranscriptionSession {
            try await Task {
                try await provider.startStreamingSession(
                    keyterms: transcriptionKeyterms,
                    onTranscriptUpdate: { [weak self] transcriptText in
                        Task { @MainActor in
                            // An older recording that is still closing must not put its words here.
                            guard let self, self.currentRecording == recording else { return }
                            self.latestRecognizedText = transcriptText
                        }
                    },
                    onFinalTranscriptReady: { [weak self] transcriptText in
                        Task { @MainActor in
                            guard let self, self.currentRecording == recording else { return }
                            self.latestRecognizedText = transcriptText

                            if self.isFinalizingTranscript {
                                self.finishCurrentDictationSessionIfNeeded(
                                    shouldSubmitFinalDraft: self.shouldAutomaticallySubmitFinalDraft
                                )
                            }
                        }
                    },
                    onError: { [weak self] error in
                        Task { @MainActor in
                            guard let self, self.currentRecording == recording else { return }
                            self.handleRecognitionError(error)
                        }
                    }
                )
            }.value
        }

        let openedTranscriptionSession: any BuddyStreamingTranscriptionSession
        do {
            openedTranscriptionSession = try await open(transcriptionProvider)
        } catch {
            // No speech pass from Thambi Cloud (its keys not set up, paused, or the server unreachable):
            // hear this question on this Mac instead, when it is allowed and can, rather than fail.
            if transcriptionProvider is AssemblyAIStreamingTranscriptionProvider,
               SFSpeechRecognizer.authorizationStatus() == .authorized,
               let fallbackSession = try? await open(AppleSpeechTranscriptionProvider()) {
                print("🎙️ AssemblyAI unavailable (\(error.localizedDescription)); Apple speech hears this question")
                openedTranscriptionSession = fallbackSession
            } else {
                if currentRecording == recording {
                    audioEngine.stop()
                    audioEngine.inputNode.removeTap(onBus: 0)
                    microphoneAudioHandoff.reset()
                }
                throw error
            }
        }

        // The session may have been reset (fallback timer / cancel) while it was connecting, and the
        // next one begun: the sound being held is then for that one.
        guard currentRecording == recording else {
            openedTranscriptionSession.cancel()
            return
        }

        self.activeTranscriptionSession = openedTranscriptionSession
        let flushedBufferCount = microphoneAudioHandoff.activate(session: openedTranscriptionSession)
        print("🎙️ BuddyDictationManager: provider ready, flushed \(flushedBufferCount) buffered audio chunks")

        // User already let go while we were connecting: now that all audio is sent, ask for the transcript.
        if isFinalizingTranscript {
            openedTranscriptionSession.requestFinalTranscript()
        }
    }

    // MARK: - Microphone capture and failover

    private struct MicrophoneUnavailableError: LocalizedError {
        var errorDescription: String? { "no working microphone was found. check System Settings > Sound > Input." }
    }

    /// Starts the microphone. Throws if the device gives no usable audio format or will not start.
    private func startMicrophoneCapture(avoidingSystemDefault: Bool) throws {
        audioEngine.stop()
        audioEngine.inputNode.removeTap(onBus: 0)
        let microphoneDescription = MicrophoneRouter.route(audioEngine, avoidingSystemDefault: avoidingSystemDefault)

        let inputNode = audioEngine.inputNode
        let inputFormat = inputNode.outputFormat(forBus: 0)
        // A Bluetooth headset that is still switching modes reports an empty format.
        guard inputFormat.sampleRate > 0, inputFormat.channelCount > 0 else { throw MicrophoneUnavailableError() }

        let microphoneAudioHandoff = self.microphoneAudioHandoff
        inputNode.installTap(onBus: 0, bufferSize: 1024, format: inputFormat) { [weak self] buffer, _ in
            microphoneAudioHandoff.handle(buffer)
            self?.updateAudioPowerLevel(from: buffer)
        }
        audioEngine.prepare()
        do {
            try audioEngine.start()
        } catch {
            inputNode.removeTap(onBus: 0)
            throw error
        }
        print("🎙️ BuddyDictationManager: listening with \(microphoneDescription) (\(Int(inputFormat.sampleRate)) Hz)")
    }

    /// If the microphone has delivered no sound at all shortly after starting, it is stuck
    /// (a Bluetooth headset that never switched on): move to the Mac's own microphone.
    private func scheduleMicrophoneWatchdog() {
        microphoneWatchdogWorkItem?.cancel()
        let watchdogWorkItem = DispatchWorkItem { [weak self] in
            Task { @MainActor in
                guard let self, self.isActivelyRecordingAudio, !self.hasFailedOverToBuiltInMicrophone else { return }
                guard self.microphoneAudioHandoff.receivedBufferCount == 0, MicrophoneRouter.hasFallbackMicrophone else { return }
                print("🎙️ BuddyDictationManager: no audio from the microphone; switching to the Mac's own microphone")
                self.hasFailedOverToBuiltInMicrophone = true
                if (try? self.startMicrophoneCapture(avoidingSystemDefault: true)) != nil {
                    self.microphoneNotice = "Using the Mac's microphone"
                }
            }
        }
        microphoneWatchdogWorkItem = watchdogWorkItem
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.2, execute: watchdogWorkItem)
    }

    /// The audio hardware changed while recording (headphones connected, removed, or switched mode).
    /// The engine has stopped itself; start it again on whatever microphone is right now.
    private func handleAudioDeviceChange() {
        guard isActivelyRecordingAudio, !audioEngine.isRunning else { return }
        print("🎙️ BuddyDictationManager: audio device changed while recording; restarting the microphone")
        do {
            try startMicrophoneCapture(avoidingSystemDefault: hasFailedOverToBuiltInMicrophone)
        } catch {
            guard MicrophoneRouter.hasFallbackMicrophone, !hasFailedOverToBuiltInMicrophone,
                  (try? startMicrophoneCapture(avoidingSystemDefault: true)) != nil else {
                handleRecognitionError(error)
                return
            }
            hasFailedOverToBuiltInMicrophone = true
            microphoneNotice = "Using the Mac's microphone"
        }
    }

    private func handleRecognitionError(_ error: Error) {
        if hasFinishedCurrentDictationSession {
            return
        }

        if isFinalizingTranscript && !latestRecognizedText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            finishCurrentDictationSessionIfNeeded(
                shouldSubmitFinalDraft: shouldAutomaticallySubmitFinalDraft
            )
        } else {
            print("❌ Buddy dictation error (\(activeTranscriptionProvider.displayName)): \(error)")
            lastErrorMessage = userFacingErrorMessage(
                from: error,
                fallback: "couldn't transcribe that. try again."
            )
            cancelCurrentDictation(preserveDraftText: false)
        }
    }

    private func finishCurrentDictationSessionIfNeeded(shouldSubmitFinalDraft: Bool) {
        guard !hasFinishedCurrentDictationSession else { return }
        hasFinishedCurrentDictationSession = true

        finalizeFallbackWorkItem?.cancel()
        finalizeFallbackWorkItem = nil

        let finalDraftText = composeDraftText(withTranscribedText: latestRecognizedText)
        let finalTranscriptText = latestRecognizedText.trimmingCharacters(in: .whitespacesAndNewlines)
        let currentDraftCallbacks = draftCallbacks

        if !shouldSubmitFinalDraft && !finalDraftText.isEmpty {
            currentDraftCallbacks?.updateDraftText(finalDraftText)
        }

        audioEngine.stop()
        audioEngine.inputNode.removeTap(onBus: 0)
        activeTranscriptionSession?.cancel()

        resetSessionState()

        guard shouldSubmitFinalDraft else { return }
        guard !finalTranscriptText.isEmpty else { return }

        currentDraftCallbacks?.submitDraftText(finalDraftText)
    }

    private func composeDraftText(withTranscribedText transcribedText: String) -> String {
        let trimmedTranscriptText = transcribedText.trimmingCharacters(in: .whitespacesAndNewlines)

        guard !trimmedTranscriptText.isEmpty else {
            return draftTextBeforeCurrentDictation
        }

        let trimmedExistingDraftText = draftTextBeforeCurrentDictation
            .trimmingCharacters(in: .whitespacesAndNewlines)

        guard !trimmedExistingDraftText.isEmpty else {
            return trimmedTranscriptText
        }

        if draftTextBeforeCurrentDictation.hasSuffix(" ") || draftTextBeforeCurrentDictation.hasSuffix("\n") {
            return draftTextBeforeCurrentDictation + trimmedTranscriptText
        }

        return draftTextBeforeCurrentDictation + " " + trimmedTranscriptText
    }

    private func resetSessionState() {
        pendingStartRequestIdentifier = UUID()
        currentRecording = nil
        // Left running, it would end the next recording early.
        finalizeFallbackWorkItem?.cancel()
        finalizeFallbackWorkItem = nil
        microphoneWatchdogWorkItem?.cancel()
        microphoneWatchdogWorkItem = nil
        transcriptionProviderForCurrentSession = nil
        microphoneAudioHandoff.reset()
        captureStartedAt = nil
        captureStoppedAt = nil
        activeTranscriptionSession = nil
        draftCallbacks = nil
        activeStartSource = nil
        if needsTranscriptionProviderReload {
            // isDictationInProgress may still be true for a moment; reload once this turn ends.
            Task { @MainActor [weak self] in self?.reloadTranscriptionProvider() }
        }
        draftTextBeforeCurrentDictation = ""
        latestRecognizedText = ""
        shouldAutomaticallySubmitFinalDraft = false
        hasFinishedCurrentDictationSession = false
        isPreparingToRecord = false
        isRecordingFromMicrophoneButton = false
        isRecordingFromKeyboardShortcut = false
        isKeyboardShortcutSessionActiveOrFinalizing = false
        isFinalizingTranscript = false
        currentAudioPowerLevel = 0
        recordedAudioPowerHistory = Array(
            repeating: Self.recordedAudioPowerHistoryBaselineLevel,
            count: Self.recordedAudioPowerHistoryLength
        )
        microphoneButtonRecordingStartedAt = nil
        lastRecordedAudioPowerSampleDate = .distantPast
    }

    private func buildTranscriptionKeyterms() -> [String] {
        // The learned dictionary (course terms and names) comes first: it is what this user actually says.
        let dictionaryKeyterms = ThambiDictionary.keyterms(in: ThambiDictionary.load())
        let baseKeyterms = ["Thambi", "Claude", "SwiftUI", "Xcode", "localhost"]

        let combinedKeyterms = dictionaryKeyterms + baseKeyterms + contextualKeyterms
        var uniqueNormalizedKeyterms = Set<String>()
        var orderedKeyterms: [String] = []

        for keyterm in combinedKeyterms {
            let trimmedKeyterm = keyterm.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmedKeyterm.isEmpty else { continue }

            let normalizedKeyterm = trimmedKeyterm.lowercased()
            if uniqueNormalizedKeyterms.contains(normalizedKeyterm) {
                continue
            }

            uniqueNormalizedKeyterms.insert(normalizedKeyterm)
            orderedKeyterms.append(trimmedKeyterm)
        }

        return orderedKeyterms
    }

    private func updateAudioPowerLevel(from audioBuffer: AVAudioPCMBuffer) {
        guard let channelData = audioBuffer.floatChannelData else { return }

        let channelSamples = channelData[0]
        let frameCount = Int(audioBuffer.frameLength)
        guard frameCount > 0 else { return }

        var summedSquares: Float = 0
        for sampleIndex in 0..<frameCount {
            let sample = channelSamples[sampleIndex]
            summedSquares += sample * sample
        }

        let rootMeanSquare = sqrt(summedSquares / Float(frameCount))
        let boostedLevel = min(max(rootMeanSquare * 10.2, 0), 1)

        DispatchQueue.main.async { [weak self] in
            guard let self else { return }

            let smoothedAudioPowerLevel = max(
                CGFloat(boostedLevel),
                self.currentAudioPowerLevel * 0.72
            )
            self.currentAudioPowerLevel = smoothedAudioPowerLevel

            let now = Date()
            if now.timeIntervalSince(self.lastRecordedAudioPowerSampleDate)
                >= Self.recordedAudioPowerHistorySampleIntervalSeconds {
                self.lastRecordedAudioPowerSampleDate = now
                self.appendRecordedAudioPowerSample(
                    max(CGFloat(boostedLevel), Self.recordedAudioPowerHistoryBaselineLevel)
                )
            }
        }
    }

    private func appendRecordedAudioPowerSample(_ audioPowerSample: CGFloat) {
        var updatedRecordedAudioPowerHistory = recordedAudioPowerHistory
        updatedRecordedAudioPowerHistory.append(audioPowerSample)

        if updatedRecordedAudioPowerHistory.count > Self.recordedAudioPowerHistoryLength {
            updatedRecordedAudioPowerHistory.removeFirst(
                updatedRecordedAudioPowerHistory.count - Self.recordedAudioPowerHistoryLength
            )
        }

        recordedAudioPowerHistory = updatedRecordedAudioPowerHistory
    }

    private func requestMicrophoneAndSpeechPermissionsIfNeeded() async -> Bool {
        let hasMicrophonePermission = await requestMicrophonePermissionIfNeeded()
        guard hasMicrophonePermission else {
            lastErrorMessage = "microphone permission is required for push to talk."
            return false
        }

        guard activeTranscriptionProvider.requiresSpeechRecognitionPermission else {
            return true
        }

        let hasSpeechRecognitionPermission = await requestSpeechRecognitionPermissionIfNeeded()
        guard hasSpeechRecognitionPermission else {
            lastErrorMessage = "speech recognition permission is required for push to talk."
            return false
        }

        return true
    }

    /// macOS can show the microphone/speech sheet again if we accidentally fan out
    /// multiple permission requests before the first one finishes. We keep exactly
    /// one in-flight request task so rapid repeat presses all await the same result.
    ///
    /// After the task completes, we skip re-requesting for a short cooldown period
    /// so macOS has time to update its authorization cache. This prevents the
    /// permission dialog from popping up again on rapid follow-up presses.
    private func requestMicrophoneAndSpeechPermissionsWithoutDuplicatePrompts() async -> Bool {
        // If a permission request is already in-flight, reuse it.
        if let activePermissionRequestTask {
            return await activePermissionRequestTask.value
        }

        // If we just finished a permission request very recently, skip re-requesting.
        // macOS can briefly report .notDetermined even after the user tapped Allow,
        // so we trust the cached result for a short window.
        if let lastPermissionRequestCompletedAt,
           Date().timeIntervalSince(lastPermissionRequestCompletedAt) < 1.0 {
            return AVCaptureDevice.authorizationStatus(for: .audio) != .denied
                && AVCaptureDevice.authorizationStatus(for: .audio) != .restricted
        }

        let permissionRequestTask = Task { @MainActor in
            await self.requestMicrophoneAndSpeechPermissionsIfNeeded()
        }

        activePermissionRequestTask = permissionRequestTask

        let hasPermissions = await permissionRequestTask.value
        activePermissionRequestTask = nil
        lastPermissionRequestCompletedAt = Date()
        return hasPermissions
    }

    private func requestMicrophonePermissionIfNeeded() async -> Bool {
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized:
            currentPermissionProblem = nil
            return true
        case .notDetermined:
            let isGranted = await withCheckedContinuation { continuation in
                AVCaptureDevice.requestAccess(for: .audio) { isGranted in
                    continuation.resume(returning: isGranted)
                }
            }
            currentPermissionProblem = isGranted ? nil : .microphoneAccessDenied
            return isGranted
        case .denied, .restricted:
            currentPermissionProblem = .microphoneAccessDenied
            return false
        @unknown default:
            currentPermissionProblem = .microphoneAccessDenied
            return false
        }
    }

    private func requestSpeechRecognitionPermissionIfNeeded() async -> Bool {
        switch SFSpeechRecognizer.authorizationStatus() {
        case .authorized:
            currentPermissionProblem = nil
            return true
        case .notDetermined:
            let isGranted = await withCheckedContinuation { continuation in
                SFSpeechRecognizer.requestAuthorization { authorizationStatus in
                    continuation.resume(returning: authorizationStatus == .authorized)
                }
            }
            currentPermissionProblem = isGranted ? nil : .speechRecognitionDenied
            return isGranted
        case .denied, .restricted:
            currentPermissionProblem = .speechRecognitionDenied
            return false
        @unknown default:
            currentPermissionProblem = .speechRecognitionDenied
            return false
        }
    }

    func openRelevantPrivacySettings() {
        let settingsURLString: String

        switch currentPermissionProblem {
        case .microphoneAccessDenied:
            settingsURLString = "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone"
        case .speechRecognitionDenied:
            settingsURLString = "x-apple.systempreferences:com.apple.preference.security?Privacy_SpeechRecognition"
        case nil:
            settingsURLString = "x-apple.systempreferences:com.apple.preference.security"
        }

        guard let settingsURL = URL(string: settingsURLString) else { return }
        NSWorkspace.shared.open(settingsURL)
    }

    private func userFacingErrorMessage(from error: Error, fallback: String) -> String {
        if let localizedError = error as? LocalizedError,
           let errorDescription = localizedError.errorDescription?
            .trimmingCharacters(in: .whitespacesAndNewlines),
           !errorDescription.isEmpty {
            return errorDescription
        }

        let errorDescription = error.localizedDescription.trimmingCharacters(in: .whitespacesAndNewlines)
        if !errorDescription.isEmpty,
           errorDescription != "The operation couldn’t be completed." {
            return errorDescription
        }

        return fallback
    }
}
