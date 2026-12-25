//
//  CompanionPanelView.swift
//  leanring-buddy
//
//  The menu bar panel. One job first: ask Thambi something. Everything else is a setting,
//  grouped into three sections that fold away.
//
//  Colour has meaning here. Amber is you: the one primary button, the choice you made, the thing
//  waiting for your go-ahead. Cool blue is Thambi: its face and what it is doing right now.
//  Numbers and keys that are read off the machine are set in the monospaced face.
//

import AVFoundation
import SwiftUI

extension Notification.Name {
    /// The panel's content changed height (a section opened, a row appeared): resize the window.
    static let thambiPanelContentHeightChanged = Notification.Name("thambiPanelContentHeightChanged")
}

struct CompanionPanelView: View {
    @ObservedObject var companionManager: CompanionManager
    @ObservedObject private var screenEye = ScreenEyeControl.shared
    @ObservedObject private var privateMode = PrivateModeControl.shared

    @State private var typedQuestion = ""
    @FocusState private var isQuestionFieldFocused: Bool
    @AppStorage("panelSectionAnswersExpanded") private var isAnswersSectionExpanded = true
    @AppStorage("panelSectionVoiceExpanded") private var isVoiceSectionExpanded = false
    @AppStorage("panelSectionHighlightingExpanded") private var isHighlightingSectionExpanded = false
    @AppStorage("panelSectionControlExpanded") private var isControlSectionExpanded = false
    @AppStorage("panelSectionPrivacyExpanded") private var isPrivacySectionExpanded = false
    @State private var neverCaptureApps = ScreenPrivacy.neverCapture
    @State private var leaveOutPrivateWindows = ScreenPrivacy.leaveOutPrivateWindows
    /// What to say about this Mac's language beside "Hear questions on this Mac".
    @State private var hearingNote: String?
    @State private var dictationLocaleIdentifiers: [String] = []
    @State private var appearance = ThambiSettings.appearance
    @State private var studyMode: StudyMode = ThambiSettings.studyMode
    // Thambi Cloud, the only way Thambi answers. The token is typed here and goes straight to
    // the Keychain; this view never shows a saved one.
    private let isCloudEnabled = ThambiCloud.isEnabled
    @State private var isCloudSetupOpen = false
    @State private var cloudServerText = ThambiCloud.serverAddress
    @State private var cloudTokenText = ""
    @State private var hasCloudToken = ThambiKeychain.read(.thambiCloud) != nil
    @State private var cloudProblem: String?
    @State private var isInviteMode = false
    @State private var inviteText = ""
    @State private var usernameText = ""
    @State private var isSigningUp = false
    @State private var cloudAllowance = ThambiCloud.allowanceToday()
    @State private var drawWhileTalking = ThambiSettings.drawWhileTalking
    /// Changed in `HighlightingSettings.swift`.
    @State var markOptions = ThambiSettings.markOptions
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var isReadyForEverydayUse: Bool {
        companionManager.hasCompletedOnboarding && companionManager.allPermissionsGranted
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            panelHeader

            permissionsCopySection
                .padding(.horizontal, 16)
                .padding(.bottom, 12)

            if isReadyForEverydayUse {
                VStack(alignment: .leading, spacing: 6) {
                    askQuestionRow
                    if let answerProblem = companionManager.answerProblem { noteText(answerProblem) }
                }
                .padding(.horizontal, 16)
                .padding(.bottom, 14)
            }

            // Always within reach when there is something to switch, also while a permission is missing.
            if companionManager.hasScreenRecordingPermission || screenEye.isClosed {
                screenEyeRow
                    .padding(.horizontal, 16)
                    .padding(.bottom, 10)
            }

            if isReadyForEverydayUse {
                // Above the sections, because the switch that ended private mode can be in any of them.
                if let notice = privateMode.notice {
                    HStack(alignment: .top, spacing: 8) {
                        noteText(notice)
                        outlinedButton("OK", help: "Close this note") { privateMode.notice = nil }
                    }
                    .padding(.horizontal, 16)
                    .padding(.bottom, 10)
                }

                MarksOnScreenRow(marks: companionManager.marks)

                PanelSection(title: "Answers", summary: answersSummary, isExpanded: $isAnswersSectionExpanded) {
                    answersFromRow
                    phoneRow
                    studyModeRow
                    appearanceRow
                    voiceSpeedRow
                    captionsRow
                    drawWhileTalkingRow
                    bargeInRow
                    memoryRow
                }
                PanelSection(title: "Highlighting", summary: highlightingSummary, isExpanded: $isHighlightingSectionExpanded) {
                    highlightingRows
                }
                PanelSection(title: "Voice", summary: companionManager.pushToTalkShortcut.menuTitle, isExpanded: $isVoiceSectionExpanded) {
                    shortcutPickerRow
                    questionSpeechRow
                    dictationShortcutRow
                    dictationLanguageRow
                    dictationCleanupRow
                    microphoneRow
                    dictionaryRow
                }
                PanelSection(title: "Privacy", summary: privacySummary, isExpanded: $isPrivacySectionExpanded) {
                    privateModeRow
                    whatLeavesRow
                    privateWindowsRow
                    crashReportsRow
                    neverCaptureRows
                    eraseRow
                }
                if ThambiFeatures.computerControl {
                    PanelSection(
                        title: "Do it for me",
                        summary: controlSummary,
                        isExpanded: $isControlSectionExpanded
                    ) {
                        computerControlRows
                    }
                }
            }

            if !companionManager.allPermissionsGranted {
                settingsSection
                    .padding(.horizontal, 16)
                    .padding(.bottom, 12)
            }

            if !companionManager.hasCompletedOnboarding && companionManager.allPermissionsGranted {
                startButton
                    .padding(.horizontal, 16)
                    .padding(.bottom, 14)
            }

            hairline

            footerSection
                .padding(.horizontal, 10)
                .padding(.vertical, 10)
        }
        .frame(width: 320)
        .followsScreenEye()
        .background(panelBackground)
        .background(
            GeometryReader { proxy in
                Color.clear.onChange(of: proxy.size.height) { _, _ in
                    NotificationCenter.default.post(name: .thambiPanelContentHeightChanged, object: nil)
                }
            }
        )
        .onAppear {
            if companionManager.typeQuestionFocusRequestCount > 0 { focusQuestionField() }
            if dictationLocaleIdentifiers.isEmpty {
                dictationLocaleIdentifiers = AppleSpeechTranscriptionProvider.selectableDictationLocaleIdentifiers()
            }
            hearingNote = AppleSpeechTranscriptionProvider.hearingNote()
        }
        .onChange(of: companionManager.typeQuestionFocusRequestCount) { _, _ in
            focusQuestionField()
        }
        // The token may have been saved in the welcome window.
        .onReceive(NotificationCenter.default.publisher(for: ThambiCloud.changedNotification)) { _ in
            hasCloudToken = ThambiKeychain.read(.thambiCloud) != nil
            cloudServerText = ThambiCloud.serverAddress
        }
        .onReceive(NotificationCenter.default.publisher(for: ThambiCloud.allowanceChangedNotification)) { _ in
            cloudAllowance = ThambiCloud.allowanceToday()
        }
        // The panel is kept, not made again: what was left yesterday must not stand there today.
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didBecomeKeyNotification)) { _ in
            cloudAllowance = ThambiCloud.allowanceToday()
        }
    }

    private var hairline: some View {
        Rectangle()
            .fill(DS.Colors.borderSubtle)
            .frame(height: 1)
    }

    /// Puts the keyboard in the typing box (after the panel has had a moment to become key).
    private func focusQuestionField() {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) {
            isQuestionFieldFocused = true
        }
    }

    // MARK: - Header

    private var panelHeader: some View {
        HStack(spacing: 10) {
            ThambiMascot(mood: mascotMood, size: 28, audioLevel: companionManager.currentAudioPowerLevel)

            VStack(alignment: .leading, spacing: 1) {
                Text("Thambi")
                    .font(DS.font(14, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Text(statusText)
                    .font(DS.font(11, .medium))
                    .foregroundColor(isThambiBusy ? DS.Colors.cool : DS.Colors.textTertiary)
            }

            Spacer()

            Button(action: {
                NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)
                NotificationCenter.default.post(name: .thambiShowMainWindow, object: nil)
            }) {
                Label("Study window", systemImage: "macwindow")
                    .labelStyle(.titleAndIcon)
                    .font(DS.font(12, .medium))
            }
            .buttonStyle(WindowButtonStyle(prominence: .secondary, height: 24))
            .pointerCursor()
            .help("Open the Thambi window: ask from your materials, library and notes (⌘0)")

            Button(action: {
                NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)
            }) {
                Image(systemName: "xmark")
                    .font(DS.font(10, .semibold))
                    .frame(width: 12)
            }
            .buttonStyle(WindowButtonStyle(prominence: .plain, height: 24))
            .pointerCursor()
            .help("Close")
            .accessibilityLabel("Close panel")
        }
        .padding(.horizontal, 16)
        .padding(.top, 14)
        .padding(.bottom, 12)
    }

    private var isThambiBusy: Bool {
        guard isReadyForEverydayUse else { return false }
        return companionManager.isAnswerInProgress || companionManager.isControlTaskRunning
            || companionManager.isTypingByVoice || companionManager.voiceState != .idle
    }

    private var mascotMood: ThambiMascot.Mood {
        guard isReadyForEverydayUse else { return .idle }
        if companionManager.isControlTaskRunning { return .acting }
        if companionManager.isTypingByVoice { return .listening }
        switch companionManager.voiceState {
        case .listening: return .listening
        case .processing: return .thinking
        case .responding: return .speaking
        case .idle: return companionManager.isAnswerInProgress ? .thinking : .idle
        }
    }

    private var statusText: String {
        if !companionManager.hasCompletedOnboarding || !companionManager.allPermissionsGranted {
            return "Setup"
        }
        if companionManager.isControlTaskRunning {
            return "Working on your Mac"
        }
        if companionManager.isTypingByVoice {
            return "Typing what you say"
        }
        if companionManager.isAnswerInProgress {
            return "Answering"
        }
        if !companionManager.isOverlayVisible {
            return "Ready"
        }
        switch companionManager.voiceState {
        case .idle:
            return "Active"
        case .listening:
            return "Listening"
        case .processing:
            return "Processing"
        case .responding:
            return "Responding"
        }
    }

    // MARK: - Intro copy

    @ViewBuilder
    private var permissionsCopySection: some View {
        if isReadyForEverydayUse {
            Text("Hold \(companionManager.pushToTalkShortcut.menuTitle) to talk, or type below (\(BuddyPushToTalkShortcut.typeQuestionShortcutDisplayText)).")
                .fixedSize(horizontal: false, vertical: true)
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textSecondary)
                .frame(maxWidth: .infinity, alignment: .leading)
        } else if companionManager.allPermissionsGranted {
            Text("You're all set. Hit Start to meet Thambi.")
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textSecondary)
                .frame(maxWidth: .infinity, alignment: .leading)
        } else if companionManager.hasCompletedOnboarding {
            // Permissions were revoked after onboarding — tell user to re-grant
            VStack(alignment: .leading, spacing: 4) {
                Text("Permissions needed")
                    .font(DS.font(13, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Text("Some permissions were revoked. Grant the missing ones below to keep using Thambi.")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        } else {
            VStack(alignment: .leading, spacing: 6) {
                Text("Hi, this is Thambi.")
                    .font(DS.font(13, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Text("An AI study buddy that lives next to your cursor and helps you learn as you use your computer.")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
                Text("Nothing runs in the background. Thambi only takes a screenshot when you press the hotkey.")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    // MARK: - Ask by typing, and Stop

    private var askQuestionRow: some View {
        HStack(spacing: 8) {
            TextField("", text: $typedQuestion, prompt: Text("Type a question").foregroundColor(DS.Colors.textTertiary))
                .textFieldStyle(.plain)
                .font(DS.font(13))
                .foregroundColor(DS.Colors.textPrimary)
                .focused($isQuestionFieldFocused)
                .onSubmit { submitTypedQuestion() }
                .onChange(of: typedQuestion) { _, newValue in
                    if newValue.count > ThambiSettings.maximumTypedQuestionLength {
                        typedQuestion = String(newValue.prefix(ThambiSettings.maximumTypedQuestionLength))
                    }
                }

            if companionManager.isAnswerInProgress {
                Button(action: { companionManager.stopAnswer() }) {
                    HStack(spacing: 5) {
                        Image(systemName: "stop.fill").font(DS.font(9, .bold))
                        Text("Stop").font(DS.font(12, .semibold))
                    }
                    .foregroundColor(DS.Colors.destructiveText)
                    .padding(.horizontal, 10)
                    .frame(height: 28)
                    .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.destructiveSubtle))
                }
                .buttonStyle(.plain)
                .pointerCursor()
                .help("Stop the answer (or press Escape)")
            } else {
                let canSend = ThambiSettings.preparedTypedQuestion(typedQuestion) != nil
                Button(action: { submitTypedQuestion() }) {
                    Image(systemName: "arrow.up")
                        .font(DS.font(12, .bold))
                        .foregroundColor(canSend ? DS.Colors.textOnAccent : DS.Colors.textTertiary)
                        .frame(width: 28, height: 28)
                        .background(
                            RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                                .fill(canSend ? DS.Colors.accent : DS.Colors.surface2)
                        )
                }
                .buttonStyle(.plain)
                .disabled(!canSend)
                .pointerCursor(isEnabled: canSend)
                .help("Ask (Return)")
                .accessibilityLabel("Ask")
            }
        }
        .padding(.leading, 12)
        .padding(.trailing, 6)
        .frame(height: 40)
        .background(
            RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous)
                .fill(DS.Colors.well)
        )
        .overlay(
            RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous)
                .strokeBorder(isQuestionFieldFocused ? DS.Colors.accent : DS.Colors.borderStrong, lineWidth: 1)
        )
    }

    private func submitTypedQuestion() {
        if companionManager.askTypedQuestion(typedQuestion) {
            typedQuestion = ""
        }
    }

    // MARK: - The screen switch

    /// "Thambi can see my screen". Switching it off works at once and stays until the student turns
    /// it on; an hour is one more click. The only place on the Mac that changes the switch.
    private var screenEyeRow: some View {
        VStack(alignment: .leading, spacing: 0) {
            settingRow(ScreenEye.title, help: "Off: Thambi takes no pictures of your screen, doesn't read the PDF in front and doesn't point. It still answers from what you say. Only you can turn it back on.") {
                smallToggle(Binding(
                    get: { !screenEye.isClosed },
                    set: { isOn in
                        // Through private mode, which ends when the student opens something by hand.
                        privateMode.set(.screenEye, open: isOn)
                    }
                ), label: ScreenEye.title)
            }
            if screenEye.isClosed {
                segmentedChoice(
                    [(ScreenEye.offForAnHourTitle, true), (ScreenEye.offUntilTurnedOnTitle, false)],
                    selection: screenEyeEnd != nil,
                    onSelect: { isForAnHour in
                        // The chosen one is already in force: clicking it again changes nothing.
                        if isForAnHour != (screenEyeEnd != nil) { screenEye.studentTurnedOff(forAnHour: isForAnHour) }
                    }
                )
                .padding(.vertical, 5)
                noteText("\(ScreenEye.statusText(until: screenEyeEnd)). You can still ask it questions.")
            }
        }
    }

    /// "4:35 pm" while it is off for an hour, written the way this Mac writes times.
    private var screenEyeEnd: String? {
        guard case .offUntil(let end) = screenEye.shownState else { return nil }
        return Date(timeIntervalSince1970: TimeInterval(end)).formatted(date: .omitted, time: .shortened)
    }

    // MARK: - Shared row pieces

    func settingRow<Control: View>(_ title: String, help: String? = nil, @ViewBuilder control: () -> Control) -> some View {
        HStack(spacing: 10) {
            Text(title)
                .font(DS.font(13))
                .foregroundColor(DS.Colors.textPrimary)
            Spacer(minLength: 8)
            control()
        }
        .frame(minHeight: 32)
        .help(help ?? "")
    }

    func noteText(_ text: String) -> some View {
        Text(text)
            .font(DS.font(11))
            .foregroundColor(DS.Colors.textTertiary)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.bottom, 4)
    }

    func menuLabel(_ title: String) -> some View {
        HStack(spacing: 5) {
            Text(title)
                .font(DS.font(12, .medium))
                .lineLimit(1)
            Image(systemName: "chevron.up.chevron.down")
                .font(DS.font(8, .semibold))
                .foregroundColor(DS.Colors.textTertiary)
        }
        .foregroundColor(DS.Colors.textPrimary)
    }

    func smallToggle(_ isOn: Binding<Bool>, label: String) -> some View {
        Toggle(label, isOn: isOn)
            .labelsHidden()
            .toggleStyle(.switch)
            .controlSize(.mini)
            .tint(DS.Colors.accent)
    }

    private func outlinedButton(_ title: String, help: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title).font(DS.font(12, .medium))
        }
        .buttonStyle(WindowButtonStyle(prominence: .secondary, height: 24))
        .pointerCursor()
        .help(help)
    }

    private func measuredValue(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 11, design: .monospaced))
            .foregroundColor(DS.Colors.textSecondary)
    }

    /// A row of choices where exactly one is current. Drawn like the system segmented control
    /// (a raised thumb on a grey track); the chosen label is amber because it is your choice.
    func segmentedChoice<Value: Equatable>(_ options: [(label: String, value: Value)], selection: Value, onSelect: @escaping (Value) -> Void) -> some View {
        HStack(spacing: 2) {
            ForEach(Array(options.enumerated()), id: \.offset) { _, option in
                let isSelected = option.value == selection
                Button(action: { onSelect(option.value) }) {
                    Text(option.label)
                        .font(DS.font(12, isSelected ? .semibold : .regular))
                        .lineLimit(1)
                        .foregroundColor(isSelected ? DS.Colors.accentText : DS.Colors.textSecondary)
                        .padding(.horizontal, 9)
                        .frame(height: 20)
                        .background(
                            RoundedRectangle(cornerRadius: 4, style: .continuous)
                                .fill(isSelected ? DS.Colors.controlThumb : Color.clear)
                                .shadow(color: .black.opacity(isSelected ? 0.10 : 0), radius: 1, y: 0.5)
                        )
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .pointerCursor()
                .accessibilityAddTraits(isSelected ? .isSelected : [])
            }
        }
        .padding(2)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.textPrimary.opacity(0.06)))
    }

    // MARK: - Answers

    private var answersSummary: String {
        let source = isCloudReady ? "Thambi Cloud" : "Not signed in"
        // Write is the everyday mode; only the limiting modes are worth showing when folded.
        return studyMode == .write ? source : "\(source), \(studyMode.title)"
    }

    // MARK: - Thambi Cloud

    /// Every answer comes through Thambi Cloud with the access token the student was given.
    private var isCloudReady: Bool {
        hasCloudToken && ThambiCloud.messagesURL(server: ThambiCloud.serverAddress) != nil
    }

    @ViewBuilder
    private var answersFromRow: some View {
        settingRow("Thambi Cloud", help: "Answers come from the Thambi server once you sign in to your Thambi account.") {
            if isCloudReady {
                Text("Connected")
                    .font(DS.font(12, .medium))
                    .foregroundColor(DS.Colors.textSecondary)
            } else {
                outlinedButton("Sign in", help: "Sign in or create your Thambi account") {
                    NotificationCenter.default.post(name: ThambiAccount.openSignInNotification, object: nil)
                }
            }
        }
        // What is left of today's questions and pictures, as the last answer reported it.
        if isCloudReady, let allowanceText = cloudAllowance.flatMap(ThambiCloud.allowanceText) {
            Text(allowanceText)
                .font(DS.font(11))
                .monospacedDigit()
                .foregroundColor(cloudAllowance?.questionsLeft == 0 || cloudAllowance?.uploadsLeft == 0 ? DS.Colors.accentText : DS.Colors.textTertiary)
                .contentTransition(.numericText())
                .animation(reduceMotion ? DS.Motion.fade : DS.Motion.settle, value: cloudAllowance)
                .accessibilityLabel(allowanceText)
        }
        if isCloudSetupOpen {
            cloudSetupFields
        } else if isCloudReady {
            HStack(alignment: .firstTextBaseline, spacing: 8) {
                noteText("Questions, screenshots and passages go to \(cloudHostName), which passes them to the AI and keeps only counts and cost.")
                outlinedButton("Change", help: "Use an access token instead") { isCloudSetupOpen = true }
            }
        } else {
            noteText("Sign in to your Thambi account to ask questions. Your notes stay on this Mac.")
            Button("I have an access token") { isCloudSetupOpen = true }
                .buttonStyle(.plain)
                .font(DS.font(11, .medium))
                .foregroundColor(DS.Colors.accentText)
                .pointerCursor()
        }
    }

    /// The Thambi Phone app: exams, reminders and notes on the phone (ConnectPhoneWindow.swift).
    @ViewBuilder
    private var phoneRow: some View {
        if isCloudReady {
            settingRow("Phone", help: "Show a code to connect the Thambi app on your phone") {
                outlinedButton("Connect phone", help: "Show a code to scan with the Thambi app on your phone") {
                    NotificationCenter.default.post(name: ConnectPhoneWindowController.openNotification, object: nil)
                }
            }
        }
    }

    private var cloudSetupFields: some View {
        VStack(alignment: .leading, spacing: 6) {
            if ThambiCloud.builtInServer.isEmpty {
                panelField { TextField("Server, for example api.yoursite.com", text: $cloudServerText).accessibilityLabel("Thambi Cloud server") }
            }
            if isInviteMode {
                panelField { TextField("Invite code, INV-...", text: $inviteText).accessibilityLabel("Invite code") }
                panelField { TextField("Pick a username", text: $usernameText).accessibilityLabel("Username") }
            } else {
                panelField {
                    SecureField(hasCloudToken ? "Access token (saved, paste to replace)" : "Access token, starts with thb_", text: $cloudTokenText)
                        .accessibilityLabel("Thambi Cloud access token")
                }
            }
            Button(isInviteMode ? "I have an access token" : "I have an invite code") {
                isInviteMode.toggle()
                cloudProblem = nil
            }
            .buttonStyle(.plain)
            .font(DS.font(11, .medium))
            .foregroundColor(DS.Colors.accentText)
            .pointerCursor()
            noteText(isInviteMode
                     ? "The invite makes your own access token, kept in this Mac's Keychain. You never need to see it."
                     : "The token is kept in this Mac's Keychain. Questions, screenshots and passages go to the Thambi server, which keeps only counts and cost.")
            if let cloudProblem {
                Text(cloudProblem).font(DS.font(11)).foregroundColor(DS.Colors.destructiveText)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack(spacing: 8) {
                if hasCloudToken {
                    outlinedButton("Forget token", help: "Delete the access token from this Mac. Thambi can't answer until you add one again.") {
                        ThambiKeychain.delete(.thambiCloud)
                        hasCloudToken = false
                        cloudTokenText = ""
                        isCloudSetupOpen = false
                    }
                }
                Spacer()
                if isCloudReady {
                    outlinedButton("Cancel", help: "Keep the current token") {
                        cloudTokenText = ""
                        cloudProblem = nil
                        cloudServerText = ThambiCloud.serverAddress
                        isCloudSetupOpen = false
                    }
                }
                if isInviteMode {
                    outlinedButton(isSigningUp ? "Signing up" : "Sign up", help: "Use the invite code to get your own access token") { signUpWithInvite() }
                        .disabled(isSigningUp)
                } else {
                    outlinedButton("Save", help: "Save the access token in the Keychain") { saveCloudSetup() }
                }
            }
        }
        .padding(.bottom, 6)
    }

    private var cloudHostName: String {
        ThambiCloud.messagesURL(server: ThambiCloud.serverAddress)?.host ?? "the Thambi server"
    }

    private func signUpWithInvite() {
        isSigningUp = true
        Task {
            if let problem = await ThambiCloud.signUp(server: cloudServerText, invite: inviteText, username: usernameText) {
                cloudProblem = problem
            } else {
                hasCloudToken = ThambiKeychain.read(.thambiCloud) != nil
                inviteText = ""
                usernameText = ""
                cloudProblem = nil
                isInviteMode = false
                isCloudSetupOpen = false
            }
            isSigningUp = false
        }
    }

    private func saveCloudSetup() {
        if let problem = ThambiCloud.saveSetup(server: cloudServerText, token: cloudTokenText, hasSavedToken: hasCloudToken) {
            cloudProblem = problem
            return
        }
        hasCloudToken = ThambiKeychain.read(.thambiCloud) != nil
        cloudTokenText = ""
        cloudProblem = nil
        isCloudSetupOpen = false
    }

    private func panelField<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        content()
            .textFieldStyle(.plain).font(DS.font(12)).foregroundColor(DS.Colors.textPrimary)
            .padding(.horizontal, 8).frame(height: 26)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well)
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1)))
    }

    /// The same study mode as the window's sidebar: it decides what voice answers may do too.
    private var studyModeRow: some View {
        settingRow("Study mode", help: studyMode.explanation) {
            segmentedChoice(
                StudyMode.allCases.map { ($0.title, $0) },
                selection: studyMode,
                onSelect: { ThambiSettings.studyMode = $0 }
            )
        }
        .onReceive(NotificationCenter.default.publisher(for: ThambiSettings.studyModeChangedNotification)) { _ in
            studyMode = ThambiSettings.studyMode
        }
    }

    private var appearanceRow: some View {
        settingRow("Appearance", help: "Auto follows your Mac. What Thambi draws over your screen stays dark.") {
            segmentedChoice(
                ThambiSettings.Appearance.allCases.map { ($0.title, $0) },
                selection: appearance,
                onSelect: {
                    ThambiSettings.appearance = $0
                    appearance = $0
                    ThambiSettings.applyAppearance()
                }
            )
        }
    }

    private var voiceSpeedRow: some View {
        settingRow("Voice speed") {
            Slider(
                value: Binding(
                    get: { companionManager.voiceSpeed },
                    set: { companionManager.setVoiceSpeed($0) }
                ),
                in: ThambiSettings.minimumVoiceSpeed...ThambiSettings.maximumVoiceSpeed,
                step: ThambiSettings.voiceSpeedStep
            )
            .controlSize(.small)
            .tint(DS.Colors.accent)
            .frame(width: 120)
            .accessibilityLabel("Voice speed")
            measuredValue(ThambiSettings.voiceSpeedLabel(companionManager.voiceSpeed))
                .frame(width: 32, alignment: .trailing)
        }
    }

    private var captionsRow: some View {
        settingRow("Captions", help: "Show what Thambi is saying at the bottom of the screen") {
            smallToggle(Binding(
                get: { companionManager.areCaptionsEnabled },
                set: { companionManager.setCaptionsEnabled($0) }
            ), label: "Captions")
        }
    }

    private var drawWhileTalkingRow: some View {
        settingRow("Draw while talking", help: "While you hold the talk keys, drag the mouse to circle or underline what you mean. Hold Shift for a straight line, and press Escape to take the last one back. Your marks go with the screenshot, and nothing is clicked underneath.") {
            smallToggle(Binding(
                get: { drawWhileTalking },
                set: { drawWhileTalking = $0; ThambiSettings.drawWhileTalking = $0 }
            ), label: "Draw while talking")
        }
    }

    private var bargeInRow: some View {
        settingRow("Interrupt by talking", help: "Thambi stops speaking when you start. The microphone opens only while it speaks, and the sound is measured on this Mac and thrown away.") {
            smallToggle(Binding(
                get: { companionManager.isBargeInEnabled },
                set: { companionManager.setBargeInEnabled($0) }
            ), label: "Interrupt by talking")
        }
    }

    private var memoryRow: some View {
        settingRow("Memory") {
            measuredValue(companionManager.memoryEntryCount == 0 ? "Nothing saved" : "\(companionManager.memoryEntryCount) saved")
            outlinedButton("Edit", help: "Say \"remember...\" to save a preference. This opens the file so you can read, change or empty it.") {
                companionManager.openMemoryFile()
            }
        }
    }

    // MARK: - Privacy

    private var privacySummary: String {
        if privateMode.isOn { return "Private mode is on" }
        return neverCaptureApps.isEmpty ? "Password apps hidden" : "\(neverCaptureApps.count + 1) kinds hidden"
    }

    private var privateModeRow: some View {
        VStack(spacing: 0) {
            settingRow(PrivateMode.title, help: PrivateMode.explanation) {
                smallToggle(Binding(get: { privateMode.isOn }, set: { privateMode.setOn($0) }), label: PrivateMode.title)
            }
            if privateMode.isOn {
                noteText(PrivateMode.explanation)
            }
        }
    }

    private var whatLeavesRow: some View {
        settingRow("What leaves this Mac", help: "Everything Thambi sends, to whom, and when it last did") {
            outlinedButton("Show", help: "Open the page in the study window") {
                NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)
                NotificationCenter.default.post(name: .thambiShowWhatLeaves, object: nil)
            }
        }
    }

    private var privateWindowsRow: some View {
        settingRow("Hide private windows", help: "Leave private and incognito browser windows out of screenshots: Firefox, Chrome, Edge, Brave, and Safari windows that Safari itself names as private, which Thambi can only read with the Accessibility permission. Password apps, and the app in front while you type a password, are always left out.") {
            smallToggle(Binding(
                get: { leaveOutPrivateWindows },
                set: { leaveOutPrivateWindows = $0; ScreenPrivacy.leaveOutPrivateWindows = $0 }
            ), label: "Hide private windows")
        }
    }

    private var crashReportsRow: some View {
        settingRow("Send crash reports", help: "When Thambi crashes, it sends Sentry the kind of error and where in Thambi's code it happened. Never your screen, questions, answers, files, name or address.") {
            smallToggle(Binding(
                get: { privateMode.isOpen(.crashReports) },
                set: { privateMode.set(.crashReports, open: $0) }
            ), label: "Send crash reports")
        }
    }

    @ViewBuilder private var neverCaptureRows: some View {
        settingRow("Never capture", help: "Apps whose windows are never in a screenshot, for example a banking app or your messages") {
            outlinedButton("Add app", help: "Choose an app to leave out of every screenshot") { addNeverCaptureApp() }
        }
        ForEach(neverCaptureApps, id: \.self) { bundleID in
            HStack(spacing: 8) {
                Text(Self.appName(for: bundleID))
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textSecondary)
                    .lineLimit(1)
                Spacer()
                Button {
                    neverCaptureApps.removeAll { $0 == bundleID }
                    ScreenPrivacy.neverCapture = neverCaptureApps
                } label: {
                    Image(systemName: "xmark.circle.fill").foregroundColor(DS.Colors.textTertiary)
                }
                .buttonStyle(.plain)
                .pointerCursor()
                .accessibilityLabel("Stop hiding \(Self.appName(for: bundleID))")
            }
            .padding(.leading, 12)
            .frame(height: 22)
        }
    }

    private var eraseRow: some View {
        settingRow("Erase everything", help: "Delete everything Thambi keeps on this Mac and leave online friends. Your own files are not touched.") {
            Button(action: { ThambiErase.confirmAndErase() }) {
                Text("Erase")
                    .font(DS.font(12, .medium))
                    .foregroundColor(DS.Colors.destructiveText)
            }
            .buttonStyle(WindowButtonStyle(prominence: .secondary, height: 24))
            .pointerCursor()
        }
    }

    private func addNeverCaptureApp() {
        let panel = NSOpenPanel()
        panel.title = "Choose an app to leave out of screenshots"
        panel.allowedContentTypes = [.application]
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = true
        NSApp.activate(ignoringOtherApps: true)
        guard panel.runModal() == .OK else { return }
        let added = panel.urls.compactMap { Bundle(url: $0)?.bundleIdentifier }
        neverCaptureApps = Array(Set(neverCaptureApps + added)).sorted()
        ScreenPrivacy.neverCapture = neverCaptureApps
    }

    private static func appName(for bundleID: String) -> String {
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return bundleID }
        return FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: "")
    }

    // MARK: - Voice

    private var shortcutPickerRow: some View {
        settingRow("Talk to Thambi", help: "The keys you hold to talk") {
            Menu {
                ForEach(BuddyPushToTalkShortcut.ShortcutOption.menuOrder) { shortcutOption in
                    Button(action: { companionManager.setPushToTalkShortcut(shortcutOption) }) {
                        if shortcutOption == companionManager.pushToTalkShortcut {
                            Label(shortcutOption.menuTitle, systemImage: "checkmark")
                        } else {
                            Text(shortcutOption.menuTitle)
                        }
                    }
                }
            } label: {
                menuLabel(companionManager.pushToTalkShortcut.menuTitle)
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
        }
    }

    private var questionSpeechRow: some View {
        VStack(spacing: 0) {
            settingRow(HearingOnDevice.title, help: "\(HearingOnDevice.explanation) Off: AssemblyAI turns it into text, billed by the minute.") {
                smallToggle(Binding(
                    get: { companionManager.isQuestionSpeechOnDevice },
                    set: { privateMode.set(.cloudHearing, open: !$0) }
                ), label: HearingOnDevice.title)
            }
            if companionManager.isQuestionSpeechOnDevice, let hearingNote { noteText(hearingNote) }
        }
    }

    private var dictationShortcutRow: some View {
        VStack(spacing: 0) {
            settingRow("Type by voice", help: "Hold these keys in any app and speak: the words are typed where your cursor is. Speech is turned into text on this Mac.") {
                Menu {
                    ForEach(Array(BuddyPushToTalkShortcut.DictationShortcutOption.allCases), id: \.self) { shortcutOption in
                        Button(action: { companionManager.setDictationShortcut(shortcutOption) }) {
                            if shortcutOption == companionManager.dictationShortcut {
                                Label(shortcutOption.menuTitle, systemImage: "checkmark")
                            } else {
                                Text(shortcutOption.menuTitle)
                            }
                        }
                    }
                } label: {
                    menuLabel(companionManager.dictationShortcut.menuTitle)
                }
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .fixedSize()
            }
            if let dictationStatusText = companionManager.dictationStatusText {
                noteText(dictationStatusText)
            }
        }
    }

    private var dictationLanguageRow: some View {
        settingRow("Language", help: "The language you speak when typing by voice") {
            Menu {
                Button(action: { companionManager.setDictationLanguageIdentifier("") }) {
                    if companionManager.dictationLanguageIdentifier.isEmpty {
                        Label("Same as this Mac", systemImage: "checkmark")
                    } else {
                        Text("Same as this Mac")
                    }
                }
                ForEach(dictationLocaleIdentifiers, id: \.self) { localeIdentifier in
                    Button(action: { companionManager.setDictationLanguageIdentifier(localeIdentifier) }) {
                        if localeIdentifier == companionManager.dictationLanguageIdentifier {
                            Label(AppleSpeechTranscriptionProvider.dictationLanguageName(for: localeIdentifier), systemImage: "checkmark")
                        } else {
                            Text(AppleSpeechTranscriptionProvider.dictationLanguageName(for: localeIdentifier))
                        }
                    }
                }
            } label: {
                menuLabel(companionManager.dictationLanguageIdentifier.isEmpty
                          ? "Same as this Mac"
                          : AppleSpeechTranscriptionProvider.dictationLanguageName(for: companionManager.dictationLanguageIdentifier))
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
        }
    }

    private var dictationCleanupRow: some View {
        settingRow("Tidy up", help: "Simple removes um, uh and doubled words on this Mac, free. AI also fixes punctuation and false starts: the text is sent to the AI, about ₹0.01 a paragraph.") {
            segmentedChoice(
                DictationCleanupMode.allCases.map { ($0.menuTitle, $0) },
                selection: companionManager.dictationCleanup,
                onSelect: { companionManager.setDictationCleanup($0) }
            )
        }
    }

    private var microphoneRow: some View {
        VStack(spacing: 0) {
            settingRow("Microphone", help: "Automatic uses the Mac's own microphone when the system one is a Bluetooth headset, so music keeps its quality") {
                segmentedChoice(
                    MicrophoneChoice.allCases.map { ($0.menuTitle, $0) },
                    selection: companionManager.microphoneChoice,
                    onSelect: { companionManager.setMicrophoneChoice($0) }
                )
            }
            if let microphoneNotice = companionManager.buddyDictationManager.microphoneNotice {
                noteText(microphoneNotice)
            }
        }
    }

    private var dictionaryRow: some View {
        settingRow("Dictionary") {
            measuredValue(companionManager.dictionaryEntryCount == 0 ? "No words yet" : "\(companionManager.dictionaryEntryCount) words")
            outlinedButton("Edit", help: "Names and terms Thambi should spell right. It learns them as you talk; this opens the file so you can change it.") {
                companionManager.openDictionaryFile()
            }
        }
    }

    // MARK: - Do it for me (computer control)

    private var controlSummary: String {
        guard companionManager.isComputerControlEnabled else { return "Off" }
        switch companionManager.controlApprovalMode {
        case .everyStep: return "On, asks every step"
        case .oncePerTask: return "On, asks once"
        case .never: return "On, never asks"
        }
    }

    @ViewBuilder
    private var computerControlRows: some View {
        settingRow("Let Thambi click and type", help: "Ask for something like \"open TextEdit and type my name\" and Thambi does it one step at a time") {
            smallToggle(Binding(
                get: { companionManager.isComputerControlEnabled },
                set: { companionManager.setComputerControlEnabled($0) }
            ), label: "Let Thambi click and type")
        }
        if companionManager.isComputerControlEnabled {
            settingRow("Ask me", help: "Risky steps such as Send or Delete always ask, whichever you choose") {
                segmentedChoice(
                    ControlApprovalMode.allCases.map { ($0.menuTitle, $0) },
                    selection: companionManager.controlApprovalMode,
                    onSelect: { companionManager.setControlApprovalMode($0) }
                )
            }
            settingRow("Show each step", help: "A card at the top of the screen says what Thambi is doing. Turn it off to let it work quietly: the card then appears only when a step needs your go-ahead.") {
                smallToggle(Binding(
                    get: { companionManager.areControlStepsVisible },
                    set: { companionManager.setControlStepsVisible($0) }
                ), label: "Show each step")
            }
            settingRow("Web pages and long tasks", help: "Up to \(ComputerControl.maximumLongSteps) steps, and the stronger model inside browsers, about ₹0.50 a step. A task stops at ₹\(Int(ComputerControl.maximumLongTaskRupees)). Banks, payments and sign-in pages are never touched, and each web site asks once.") {
                smallToggle(Binding(
                    get: { companionManager.areLongControlTasksOn },
                    set: { companionManager.setLongControlTasks($0) }
                ), label: "Web pages and long tasks")
            }
            if companionManager.controlApprovalMode == .never {
                noteText("Thambi acts without asking. Send, Delete, Pay and similar steps still wait for you.")
            }
            HStack(spacing: 6) {
                keyCap("return")
                Text("allows a step")
                keyCap("esc")
                Text("stops everything")
                Spacer(minLength: 0)
            }
            .font(DS.font(11))
            .foregroundColor(DS.Colors.textTertiary)
            .padding(.top, 2)
            .padding(.bottom, 4)
        } else {
            noteText("Off. Thambi only looks and explains.")
        }
    }

    private func keyCap(_ key: String) -> some View {
        Text(key)
            .font(.system(size: 10, weight: .medium, design: .monospaced))
            .foregroundColor(DS.Colors.textSecondary)
            .padding(.horizontal, 5)
            .padding(.vertical, 2)
            .background(RoundedRectangle(cornerRadius: 4, style: .continuous).fill(DS.Colors.surface2))
            .overlay(RoundedRectangle(cornerRadius: 4, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
    }

    // MARK: - Start Button

    @ViewBuilder
    private var startButton: some View {
        if !companionManager.hasCompletedOnboarding && companionManager.allPermissionsGranted {
            Button(action: {
                companionManager.triggerOnboarding()
            }) {
                Text("Start")
                    .font(DS.font(13, .semibold))
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(WindowButtonStyle(prominence: .primary, height: 32))
            .pointerCursor()
        }
    }

    // MARK: - Permissions

    /// The permission still to grant that comes first in the list. Only its button is amber,
    /// so there is one clear next step.
    private var nextPermissionStep: ThambiPermission? { ThambiPermission.next(in: companionManager) }

    private var settingsSection: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Permissions")
                .font(DS.Text.label)
                .foregroundColor(DS.Colors.textTertiary)

            VStack(spacing: 0) {
                microphonePermissionRow
                hairline
                accessibilityPermissionRow
                hairline
                screenRecordingPermissionRow

                if ThambiPermission.shown(in: companionManager).contains(.screenContent) {
                    hairline
                    screenContentPermissionRow
                }
            }
            .padding(.horizontal, 10)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.surface1))
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
        }
    }

    private func grantButton(_ title: String = "Grant", isPrimary: Bool = true, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title).font(DS.font(12, isPrimary ? .semibold : .medium))
        }
        .buttonStyle(WindowButtonStyle(prominence: isPrimary ? .primary : .secondary, height: 24))
        .pointerCursor()
    }

    private func permissionRow<Actions: View>(
        iconName: String, title: String, subtitle: String? = nil, isGranted: Bool, @ViewBuilder actions: () -> Actions
    ) -> some View {
        HStack(spacing: 10) {
            Image(systemName: iconName)
                .font(DS.font(12, .medium))
                .foregroundColor(DS.Colors.textSecondary)
                .frame(width: 16)

            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(DS.font(13))
                    .foregroundColor(DS.Colors.textPrimary)
                if let subtitle {
                    Text(subtitle)
                        .font(DS.font(11))
                        .foregroundColor(DS.Colors.textTertiary)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }

            Spacer(minLength: 6)

            if isGranted {
                Label("Granted", systemImage: "checkmark.circle.fill")
                    .font(DS.font(11, .medium))
                    .foregroundColor(DS.Colors.success)
            } else {
                actions()
            }
        }
        .padding(.vertical, 6)
        .frame(minHeight: 40)
    }

    private var accessibilityPermissionRow: some View {
        permissionRow(iconName: "hand.raised", title: "Accessibility", isGranted: companionManager.hasAccessibilityPermission) {
            HStack(spacing: 6) {
                grantButton("Find App", isPrimary: false) {
                    // Reveals the app in Finder so the user can drag it into
                    // the Accessibility list if it doesn't appear automatically
                    // (common with unsigned dev builds).
                    WindowPositionManager.revealAppInFinder()
                    WindowPositionManager.openAccessibilitySettings()
                }
                grantButton(isPrimary: nextPermissionStep == .accessibility) {
                    ThambiPermission.accessibility.request(in: companionManager)
                }
            }
        }
    }

    private var screenRecordingPermissionRow: some View {
        let isGranted = companionManager.hasScreenRecordingPermission
        return permissionRow(
            iconName: "rectangle.dashed.badge.record",
            title: "Screen Recording",
            subtitle: isGranted ? "Only takes a screenshot when you use the hotkey" : "Quit and reopen after granting",
            isGranted: isGranted
        ) {
            grantButton(isPrimary: nextPermissionStep == .screenRecording) {
                ThambiPermission.screenRecording.request(in: companionManager)
            }
        }
    }

    private var screenContentPermissionRow: some View {
        permissionRow(iconName: "eye", title: "Screen Content", isGranted: companionManager.hasScreenContentPermission) {
            grantButton(isPrimary: nextPermissionStep == .screenContent) {
                ThambiPermission.screenContent.request(in: companionManager)
            }
        }
    }

    private var microphonePermissionRow: some View {
        permissionRow(iconName: "mic", title: "Microphone", isGranted: companionManager.hasMicrophonePermission) {
            grantButton(isPrimary: nextPermissionStep == .microphone) {
                ThambiPermission.microphone.request(in: companionManager)
            }
        }
    }

    // MARK: - Footer

    private var footerSection: some View {
        HStack {
            Button(action: {
                NSApp.terminate(nil)
            }) {
                Text("Quit Thambi")
                    .font(DS.font(12))
            }
            .buttonStyle(WindowButtonStyle(prominence: .plain, height: 24))
            .pointerCursor()

            Spacer()

            // LOCAL ADDITION: one click to stop everything and remove Thambi's permissions.
            Button(action: {
                confirmAndShutDownCompletely()
            }) {
                Text("Shut down and remove access")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.destructiveText)
                    .padding(.horizontal, 6)
                    .frame(height: 24)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .pointerCursor()
        }
    }

    /// Asks for confirmation, then stops Thambi's helpers, removes its permissions and quits.
    private func confirmAndShutDownCompletely() {
        let confirmation = NSAlert()
        confirmation.alertStyle = .warning
        confirmation.messageText = "Shut down Thambi completely?"
        confirmation.informativeText = "This will:\n• remove Thambi's Screen Recording, Accessibility, Microphone and Input Monitoring permissions\n• quit Thambi\n\nNothing of Thambi will be running or able to see or hear anything. Next time you open it, you'll grant the permissions again."
        confirmation.addButton(withTitle: "Shut down")
        confirmation.addButton(withTitle: "Cancel")
        NSApp.activate(ignoringOtherApps: true)
        if confirmation.runModal() == .alertFirstButtonReturn {
            companionManager.shutDownCompletelyAndRemovePermissions()
        }
    }

    // MARK: - Visual Helpers

    private var panelBackground: some View {
        RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous)
            .fill(DS.Colors.background)
            .overlay(
                RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous)
                    .strokeBorder(DS.Colors.borderStrong, lineWidth: 1)
            )
    }
}

// MARK: - A section that folds away

/// A titled group of settings. Closed, it shows its current value on the right so you can read
/// the state without opening it.
private struct PanelSection<Content: View>: View {
    let title: String
    let summary: String
    @Binding var isExpanded: Bool
    @ViewBuilder let content: () -> Content

    @State private var isHovered = false

    var body: some View {
        VStack(spacing: 0) {
            Rectangle()
                .fill(DS.Colors.borderSubtle)
                .frame(height: 1)

            Button(action: { isExpanded.toggle() }) {
                HStack(spacing: 8) {
                    Text(title)
                        .font(DS.font(12, .semibold))
                        .foregroundColor(DS.Colors.textPrimary)
                    Spacer(minLength: 8)
                    if !isExpanded {
                        Text(summary)
                            .font(DS.font(12))
                            .foregroundColor(DS.Colors.textTertiary)
                            .lineLimit(1)
                    }
                    Image(systemName: "chevron.right")
                        .font(DS.font(9, .semibold))
                        .foregroundColor(DS.Colors.textTertiary)
                        .rotationEffect(.degrees(isExpanded ? 90 : 0))
                }
                .padding(.horizontal, 16)
                .frame(height: 36)
                .background(isHovered ? DS.Colors.surface1 : Color.clear)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .onHover { isHovered = $0 }
            .pointerCursor()
            .accessibilityLabel("\(title), \(isExpanded ? "expanded" : "collapsed, \(summary)")")

            if isExpanded {
                VStack(spacing: 0) {
                    content()
                }
                .padding(.horizontal, 16)
                .padding(.bottom, 8)
            }
        }
    }
}
