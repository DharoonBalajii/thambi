//
//  OnboardingWindow.swift
//  leanring-buddy
//
//  The first-run window: six short steps from hello to the first question.
//
//  1. Welcome     what Thambi is, in one line
//  2. How it works   hold the keys, ask, Thambi looks and points; the study window
//  3. Privacy     what stays on this Mac and what leaves, then agree (skipped once agreed)
//  4. Permissions   the four macOS permissions, each with why, ticking off live
//  5. Thambi Cloud   the access token (can be left for later)
//  6. Ready       start the buddy
//
//  Text sits on the left; on the right a quiet stage shows what the step means. Steps slide in
//  the direction you are going, the stage cross-fades, rows arrive one after another. With
//  Reduce Motion everything fades instead and the stage holds still.
//
//  Nothing here costs anything or sends anything: the token is only saved, never tried.
//

import AppKit
import AVFoundation
import ClerkKit
import SwiftUI

// MARK: - Window

@MainActor
final class OnboardingWindowController: NSObject, NSWindowDelegate {

    private var window: NSWindow?
    private var onClose: (() -> Void)?

    var isShowing: Bool { window?.isVisible == true }

    /// Shows the window. `onClose` runs once, when it closes for any reason (finished or not).
    func show(companionManager: CompanionManager, startAt: OnboardingStep? = nil, onClose: @escaping () -> Void) {
        self.onClose = onClose
        // Asked for again from the menu while open: start over from the step asked for.
        if let window, let startAt {
            window.contentView = NSHostingView(rootView: OnboardingView(companionManager: companionManager, startAt: startAt) { [weak self] in
                self?.window?.close()
            })
        }
        if window == nil {
            let newWindow = NSWindow(
                contentRect: NSRect(x: 0, y: 0, width: OnboardingView.windowSize.width, height: OnboardingView.windowSize.height),
                styleMask: [.titled, .closable, .fullSizeContentView],
                backing: .buffered, defer: false
            )
            newWindow.title = "Welcome to Thambi"
            newWindow.titlebarAppearsTransparent = true
            newWindow.titleVisibility = .hidden
            newWindow.isMovableByWindowBackground = true
            newWindow.isReleasedWhenClosed = false
            newWindow.backgroundColor = NSColor(DS.Colors.background)
            newWindow.standardWindowButton(.miniaturizeButton)?.isHidden = true
            newWindow.standardWindowButton(.zoomButton)?.isHidden = true
            newWindow.contentView = NSHostingView(rootView: OnboardingView(companionManager: companionManager, startAt: startAt) { [weak self] in
                self?.window?.close()
            })
            newWindow.center()
            newWindow.delegate = self
            window = newWindow
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) {
        let callback = onClose
        onClose = nil
        window = nil
        callback?()
    }
}

// MARK: - Steps

enum OnboardingStep: Int, CaseIterable, Comparable {
    case welcome, howItWorks, privacy, permissions, cloud, ready

    static func < (lhs: Self, rhs: Self) -> Bool { lhs.rawValue < rhs.rawValue }

    /// The steps this person will see: the privacy step only while the current policy is not yet agreed.
    static func visible(needsConsent: Bool) -> [OnboardingStep] {
        allCases.filter { $0 != .privacy || needsConsent }
    }
}

// MARK: - Permissions

/// The four macOS permissions the buddy needs, in the order they are asked for.
/// Shared by the onboarding window and the menu bar panel.
enum ThambiPermission: CaseIterable, Identifiable {
    case microphone, accessibility, screenRecording, screenContent
    var id: Self { self }

    var title: String {
        switch self {
        case .microphone: return "Microphone"
        case .accessibility: return "Accessibility"
        case .screenRecording: return "Screen Recording"
        case .screenContent: return "Screen Content"
        }
    }

    var systemImage: String {
        switch self {
        case .microphone: return "mic"
        case .accessibility: return "hand.raised"
        case .screenRecording: return "rectangle.dashed.badge.record"
        case .screenContent: return "eye"
        }
    }

    /// Why Thambi asks, in one short line.
    var reason: String {
        switch self {
        case .microphone: return "To hear your question while you hold the keys."
        case .accessibility: return "To point at things and type what you dictate."
        case .screenRecording: return "To see what a spoken question is about. Only when you ask."
        case .screenContent: return "macOS asks once more before the first picture."
        }
    }

    @MainActor func isGranted(in manager: CompanionManager) -> Bool {
        switch self {
        case .microphone: return manager.hasMicrophonePermission
        case .accessibility: return manager.hasAccessibilityPermission
        case .screenRecording: return manager.hasScreenRecordingPermission
        case .screenContent: return manager.hasScreenContentPermission
        }
    }

    /// The first time, the system prompt; after that, the right page of System Settings.
    @MainActor func request(in manager: CompanionManager) {
        switch self {
        case .microphone:
            if AVCaptureDevice.authorizationStatus(for: .audio) == .notDetermined {
                AVCaptureDevice.requestAccess(for: .audio) { _ in }
            } else if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone") {
                NSWorkspace.shared.open(url)
            }
        case .accessibility:
            WindowPositionManager.requestAccessibilityPermission()
        case .screenRecording:
            WindowPositionManager.requestScreenRecordingPermission()
        case .screenContent:
            manager.requestScreenContentPermission()
        }
    }

    /// The ones setup is not finished without. Asking for Screen Content takes a small picture, so
    /// it is not asked for, and not missed, while "Thambi can see my screen" is off.
    @MainActor static func needed(in manager: CompanionManager) -> [ThambiPermission] {
        allCases.filter { $0 != .screenContent || manager.hasScreenContentPermission || !ScreenEyeControl.shared.isClosed }
    }

    /// Screen Content can only be asked for once Screen Recording is on.
    @MainActor static func shown(in manager: CompanionManager) -> [ThambiPermission] {
        needed(in: manager).filter { $0 != .screenContent || manager.hasScreenRecordingPermission }
    }

    /// The first one still to grant: the only one with an amber button.
    @MainActor static func next(in manager: CompanionManager) -> ThambiPermission? {
        needed(in: manager).first { !$0.isGranted(in: manager) }
    }
}

// MARK: - Thambi Cloud setup

extension ThambiCloud {
    /// Checks and saves what the student typed: the server (when the app has none built in) and
    /// the token, which goes straight to the Keychain. Returns what is wrong, or nil once saved.
    /// Nothing is sent to the server here.
    @MainActor static func saveSetup(server: String, token rawToken: String, hasSavedToken: Bool) -> String? {
        if builtInServer.isEmpty, let problem = addressProblem(server) { return problem }
        let token = rawToken.trimmingCharacters(in: .whitespacesAndNewlines)
        if !token.isEmpty {
            guard isPlausibleToken(token) else { return "That isn't a Thambi Cloud token. It starts with thb_." }
            guard ThambiKeychain.save(token, for: .thambiCloud) else { return "Couldn't save the token in the Keychain." }
        } else if !hasSavedToken {
            return "Paste the access token you were given."
        }
        if builtInServer.isEmpty {
            serverAddress = server.trimmingCharacters(in: .whitespacesAndNewlines)
        } else {
            NotificationCenter.default.post(name: changedNotification, object: nil)
        }
        return nil
    }

    /// Signs up with an invite code: the server makes an access token, which goes straight to the
    /// Keychain and is never shown. Returns what is wrong, or nil once set up.
    @MainActor static func signUp(server: String, invite: String, username: String) async -> String? {
        if builtInServer.isEmpty, let problem = addressProblem(server) { return problem }
        guard let url = signupURL(server: builtInServer.isEmpty ? server : builtInServer) else { return "That server address can't be used." }
        guard let invite = normalizedInvite(invite) else { return "An invite code looks like INV-ABCD-EFGH-JKLM." }
        let name = username.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard isPlausibleUsername(name) else { return "Pick a username of 2 to 30 letters, numbers, dots, dashes or underscores." }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.timeoutInterval = 20
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try? JSONSerialization.data(withJSONObject: ["invite": invite, "name": name])
        let session = NetworkSession(for: .signIn, configuration: .ephemeral, gate: .settingUp(server))
        defer { session.finishTasksAndInvalidate() }
        do {
            let (data, response) = try await session.data(for: request)
            let status = (response as? HTTPURLResponse)?.statusCode ?? 0
            let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
            guard status == 200, let token = json?["token"] as? String, isPlausibleToken(token) else {
                return serverMessage(in: String(decoding: data, as: UTF8.self)) ?? "The server said no (\(status))."
            }
            return saveSetup(server: server, token: token, hasSavedToken: false)
        } catch {
            return "Can't reach the server. Check the address and your internet."
        }
    }

    @MainActor static var isReady: Bool {
        ThambiKeychain.read(.thambiCloud) != nil && messagesURL(server: serverAddress) != nil
    }
}

// MARK: - The view

struct OnboardingView: View {
    static let windowSize = CGSize(width: 880, height: 580)

    @ObservedObject var companionManager: CompanionManager
    /// The list of permissions is shorter while the screen is switched off.
    @ObservedObject private var screenEye = ScreenEyeControl.shared
    let onDone: () -> Void

    @State private var step: OnboardingStep
    @State private var isGoingForward = true
    @State private var needsConsent: Bool
    @State private var openDocument: ThambiPrivacy.Document?

    @State private var cloudServerText = ThambiCloud.serverAddress
    @State private var cloudTokenText = ""
    @State private var hasCloudToken = ThambiKeychain.read(.thambiCloud) != nil
    @State private var cloudProblem: String?

    // Thambi account (Clerk): sign in, an invite code once per account, then today's limits.
    @State private var accountEmail: String?
    @State private var accountName = ThambiAccount.username
    @State private var showsAccountSheet = false
    @State private var needsInvite = false
    @State private var inviteText = ""
    @State private var usernameText = ""
    @State private var isConnecting = false
    @State private var dailyLimits: ThambiCloud.DailyLimits?
    @State private var showsTokenField = false

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    /// `showsPrivacy` overrides whether the privacy step is in the list (for pictures).
    init(companionManager: CompanionManager, startAt: OnboardingStep? = nil, showsPrivacy: Bool? = nil, onDone: @escaping () -> Void) {
        self.companionManager = companionManager
        self.onDone = onDone
        let needsConsent = showsPrivacy ?? !ThambiPrivacy.hasAcceptedCurrentVersion
        _needsConsent = State(initialValue: needsConsent)
        // Coming back after quitting for Screen Recording: carry on at the permissions.
        let resume: OnboardingStep = needsConsent ? .welcome : .permissions
        _step = State(initialValue: startAt ?? resume)
    }

    private var steps: [OnboardingStep] { OnboardingStep.visible(needsConsent: needsConsent) }
    private var stepIndex: Int { steps.firstIndex(of: step) ?? 0 }

    var body: some View {
        HStack(spacing: 0) {
            leftColumn
                .frame(width: 430)
            stage
                .padding(12)
        }
        .frame(width: Self.windowSize.width, height: Self.windowSize.height)
        .background(DS.Colors.background)
        .ignoresSafeArea()
        .sheet(item: $openDocument) { document in
            LegalDocumentSheet(document: document) { openDocument = nil }
        }
        .sheet(isPresented: $showsAccountSheet) {
            ThambiAccountSheet(onSignedIn: {
                showsAccountSheet = false
                accountEmail = ThambiAccount.email
                Task { await connectAccount() }
            }, onCancel: { showsAccountSheet = false })
        }
        .onReceive(NotificationCenter.default.publisher(for: ThambiCloud.changedNotification)) { _ in
            hasCloudToken = ThambiKeychain.read(.thambiCloud) != nil
        }
        .task {
            // Only a student who signed in before: show who is signed in, and their limits.
            ThambiAccount.startIfUsedBefore()
            guard ThambiAccount.isStarted else { return }
            for _ in 0..<40 where !Clerk.shared.isLoaded { try? await Task.sleep(for: .milliseconds(250)) }
            accountEmail = ThambiAccount.email
            if hasCloudToken, accountName != nil { dailyLimits = await ThambiAccount.dailyLimits(server: cloudServerText) }
        }
    }

    // MARK: Left column

    private var leftColumn: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                ThambiMascot(mood: .idle, size: 20)
                Text("Thambi")
                    .font(DS.font(13, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Spacer()
                progressBar
            }
            .padding(.top, 44)

            ZStack(alignment: .topLeading) {
                stepContent
                    .id(step)
                    .transition(stepTransition)
                    // The first and last steps are moments, not forms: they sit in the middle.
                    .frame(maxHeight: .infinity, alignment: isMoment ? .center : .top)
                    .padding(.bottom, isMoment ? 40 : 0)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .padding(.top, 56)
            .clipped()

            footer
                .padding(.bottom, 28)
        }
        .padding(.horizontal, 40)
    }

    private var isMoment: Bool { step == .welcome || step == .ready }

    private var stepTransition: AnyTransition {
        if reduceMotion { return .opacity }
        let distance = isGoingForward ? DS.Motion.slide : -DS.Motion.slide
        return .asymmetric(
            insertion: .offset(x: distance).combined(with: .opacity),
            removal: .offset(x: -distance).combined(with: .opacity)
        )
    }

    /// One segment per step: done ones quiet, the current one long and amber.
    private var progressBar: some View {
        HStack(spacing: 4) {
            ForEach(Array(steps.enumerated()), id: \.offset) { index, _ in
                Capsule()
                    .fill(index == stepIndex ? DS.Colors.accent : (index < stepIndex ? DS.Colors.textTertiary.opacity(0.55) : DS.Colors.surface3))
                    .frame(width: index == stepIndex ? 22 : 8, height: 4)
            }
        }
        .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: stepIndex)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Step \(stepIndex + 1) of \(steps.count)")
    }

    @ViewBuilder
    private var stepContent: some View {
        switch step {
        case .welcome:
            stepText("Meet Thambi.", "A study buddy that sits next to your cursor and answers from your own notes.")
        case .howItWorks:
            VStack(alignment: .leading, spacing: 0) {
                stepText("Ask without switching apps.", "Thambi works where you are already studying.")
                VStack(alignment: .leading, spacing: 18) {
                    featureRow(0, "keyboard", "Hold \(companionManager.pushToTalkShortcut.menuTitle) and ask", "Let go and Thambi answers out loud.")
                    featureRow(1, "cursorarrow.rays", "It looks and points", "It sees the screen you ask about and shows you where.")
                    featureRow(2, "books.vertical", "The study window", "Add your notes and PDFs. Answers cite the page they came from.")
                }
                .padding(.top, 28)
            }
        case .privacy:
            VStack(alignment: .leading, spacing: 0) {
                stepText("Your notes stay yours.", "Read what leaves this Mac before you start.")
                VStack(alignment: .leading, spacing: 14) {
                    featureRow(0, "internaldrive", "Stored on this Mac", "Materials, notes, cards and messages, unless you turn on \"Send to my phone\". No analytics, no ads.")
                    featureRow(1, "text.bubble", "Sent only when you ask", "Your question and a few passages go through Thambi Cloud, which keeps only counts and cost. Speaking a question also sends its audio and a picture of the screens it seems to be about.")
                    featureRow(2, "exclamationmark.triangle", "AI can be wrong", "Check what matters and follow your college's rules.")
                }
                .padding(.top, 24)
                HStack(spacing: 14) {
                    linkButton("Privacy Policy") { openDocument = .privacy }
                    linkButton("Terms of Use") { openDocument = .terms }
                }
                .padding(.top, 20)
                .dsArrival(order: 3)
            }
        case .permissions:
            VStack(alignment: .leading, spacing: 0) {
                stepText("Four switches in macOS.", "Thambi uses each one only while you are asking.")
                permissionList
                    .padding(.top, 24)
                if companionManager.hasScreenRecordingPermission == false && ThambiPermission.next(in: companionManager) == .screenRecording {
                    Text("After Screen Recording, macOS asks you to quit and reopen Thambi. Setup carries on from here.")
                        .font(DS.Text.caption)
                        .foregroundColor(DS.Colors.textTertiary)
                        .fixedSize(horizontal: false, vertical: true)
                        .padding(.top, 12)
                        .dsArrival(order: 4)
                }
            }
        case .cloud:
            VStack(alignment: .leading, spacing: 0) {
                stepText("Sign in to Thambi.", "Your account carries your daily questions and pictures to any Mac. Your notes stay on this one.")
                cloudFields
                    .padding(.top, 24)
            }
        case .ready:
            VStack(alignment: .leading, spacing: 0) {
                stepText("You're all set.", "Hold the keys anywhere and ask your first question.")
                HStack(spacing: 6) {
                    ForEach(shortcutKeys, id: \.self) { OnboardingKeyCap(label: $0, isPressed: false) }
                }
                .padding(.top, 24)
                .dsArrival(order: 1)
                if !(hasCloudToken && ThambiCloud.messagesURL(server: ThambiCloud.serverAddress) != nil) {
                    Label("You're not signed in yet. Open setup again from the menu bar to sign in.", systemImage: "info.circle")
                        .font(DS.Text.callout)
                        .foregroundColor(DS.Colors.textSecondary)
                        .padding(.top, 20)
                        .dsArrival(order: 2)
                }
            }
        }
    }

    private func stepText(_ title: String, _ message: String) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(title)
                .font(DS.font(28, .bold))
                .foregroundColor(DS.Colors.textPrimary)
                .fixedSize(horizontal: false, vertical: true)
                .accessibilityAddTraits(.isHeader)
                .dsArrival(order: 0)
            Text(message)
                .font(DS.font(15))
                .foregroundColor(DS.Colors.textSecondary)
                .lineSpacing(2)
                .fixedSize(horizontal: false, vertical: true)
                .dsArrival(order: 1)
        }
    }

    private func featureRow(_ order: Int, _ systemImage: String, _ title: String, _ detail: String) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: systemImage)
                .font(DS.font(13, .medium))
                .foregroundColor(DS.Colors.cool)
                .frame(width: 30, height: 30)
                .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.coolSubtle))
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(DS.Text.headline)
                    .foregroundColor(DS.Colors.textPrimary)
                Text(detail)
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .accessibilityElement(children: .combine)
        .dsArrival(order: order + 2)
    }

    private func linkButton(_ title: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 3) {
                Text(title)
                Image(systemName: "arrow.up.right").imageScale(.small)
            }
            .font(DS.font(12, .medium))
            .foregroundColor(DS.Colors.accentText)
        }
        .buttonStyle(.plain)
        .pointerCursor()
    }

    // MARK: Permissions

    private var permissionList: some View {
        let shown = ThambiPermission.shown(in: companionManager)
        let next = ThambiPermission.next(in: companionManager)
        return VStack(spacing: 0) {
            ForEach(Array(shown.enumerated()), id: \.element) { index, permission in
                if index > 0 { Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1) }
                OnboardingPermissionRow(
                    permission: permission,
                    isGranted: permission.isGranted(in: companionManager),
                    isNext: permission == next
                ) { permission.request(in: companionManager) }
                .transition(.opacity)
            }
        }
        .padding(.horizontal, 12)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(DS.Colors.surface1))
        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
        .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: shown)
        .dsArrival(order: 2)
    }

    // MARK: Thambi Cloud

    private var isAccountConnected: Bool { hasCloudToken && accountName != nil && accountEmail != nil }

    private var cloudFields: some View {
        VStack(alignment: .leading, spacing: 12) {
            if ThambiCloud.builtInServer.isEmpty {
                onboardingField("Server") {
                    TextField("", text: $cloudServerText, prompt: Text("For example api.yoursite.com").foregroundColor(DS.Colors.textTertiary))
                        .accessibilityLabel("Thambi Cloud server")
                }
            }

            accountRow

            if needsInvite {
                VStack(alignment: .leading, spacing: 10) {
                    Text("First time with this account: enter your invite code once.")
                        .font(DS.Text.callout)
                        .foregroundColor(DS.Colors.textSecondary)
                        .fixedSize(horizontal: false, vertical: true)
                    HStack(spacing: 10) {
                        onboardingField("Invite code") {
                            TextField("", text: $inviteText, prompt: Text("INV-ABCD-EFGH-JKLM").foregroundColor(DS.Colors.textTertiary))
                                .accessibilityLabel("Invite code")
                        }
                        onboardingField("Username") {
                            TextField("", text: $usernameText, prompt: Text("e.g. asha.k").foregroundColor(DS.Colors.textTertiary))
                                .accessibilityLabel("Username")
                        }
                    }
                    WindowButton(title: isConnecting ? "Turning on…" : "Turn on Thambi Cloud", prominence: .secondary,
                                 isEnabled: !isConnecting && !inviteText.isEmpty && !usernameText.isEmpty) {
                        Task { await connectAccount() }
                    }
                }
                .transition(.opacity)
            }

            if showsTokenField {
                onboardingField("Access token") {
                    SecureField("", text: $cloudTokenText, prompt: Text(hasCloudToken ? "Saved. Paste to replace." : "Starts with thb_").foregroundColor(DS.Colors.textTertiary))
                        .accessibilityLabel("Thambi Cloud access token")
                }
                .transition(.opacity)
            }

            if let cloudProblem {
                Label(cloudProblem, systemImage: "exclamationmark.circle")
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.destructiveText)
                    .fixedSize(horizontal: false, vertical: true)
                    .transition(.opacity)
            } else if isAccountConnected, let dailyLimits {
                Label(ThambiCloud.dailyLimitsText(dailyLimits), systemImage: "gauge.with.dots.needle.33percent")
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .transition(.opacity)
            } else if hasCloudToken && !isAccountConnected {
                Label("Access token saved in the Keychain", systemImage: "checkmark.circle.fill")
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.success)
                    .transition(.opacity)
            } else if !isAccountConnected {
                Text("Sign-in is handled by Clerk. Thambi's server keeps only your account number and how many questions you asked, never your email or what you ask.")
                    .font(DS.Text.caption)
                    .foregroundColor(DS.Colors.textTertiary)
                    .fixedSize(horizontal: false, vertical: true)
            }

            if !showsTokenField && !isAccountConnected {
                Button("Use an access token instead") { showsTokenField = true }
                    .buttonStyle(.plain)
                    .font(DS.font(12, .medium))
                    .foregroundColor(DS.Colors.accentText)
                    .pointerCursor()
            }
        }
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: cloudProblem)
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: hasCloudToken)
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: needsInvite)
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: showsTokenField)
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: dailyLimits)
        .dsArrival(order: 2)
    }

    /// "Sign in or create an account", or who is signed in.
    @ViewBuilder
    private var accountRow: some View {
        if let accountEmail {
            HStack(spacing: 10) {
                Image(systemName: isAccountConnected ? "checkmark.circle.fill" : "person.crop.circle")
                    .foregroundColor(isAccountConnected ? DS.Colors.success : DS.Colors.cool)
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 1) {
                    Text(isAccountConnected ? "Signed in as \(accountName ?? "")" : "Signed in")
                        .font(DS.Text.headline)
                        .foregroundColor(DS.Colors.textPrimary)
                    Text(accountEmail)
                        .font(DS.Text.caption)
                        .foregroundColor(DS.Colors.textTertiary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
                Spacer()
                if isConnecting { ProgressView().controlSize(.small) }
                Button("Sign out") { Task { await signOutAccount() } }
                    .buttonStyle(.plain)
                    .font(DS.font(12, .medium))
                    .foregroundColor(DS.Colors.accentText)
                    .pointerCursor()
            }
            .padding(12)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(DS.Colors.surface1))
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
            .accessibilityElement(children: .combine)
        } else {
            WindowButton(title: "Sign in or create an account", systemImage: "person.crop.circle", prominence: .secondary, isEnabled: !isConnecting) {
                if ThambiCloud.builtInServer.isEmpty, let problem = ThambiCloud.addressProblem(cloudServerText) {
                    cloudProblem = problem
                    return
                }
                cloudProblem = nil
                showsAccountSheet = true
            }
        }
    }

    private func connectAccount() async {
        isConnecting = true
        defer { isConnecting = false }
        cloudProblem = nil
        let result = await ThambiAccount.connect(server: cloudServerText,
                                                 invite: needsInvite ? inviteText : nil,
                                                 username: needsInvite ? usernameText : nil)
        switch result {
        case let .connected(name):
            needsInvite = false
            inviteText = ""
            accountName = name
            hasCloudToken = true
            if ThambiCloud.builtInServer.isEmpty { cloudServerText = ThambiCloud.serverAddress }
            dailyLimits = await ThambiAccount.dailyLimits(server: cloudServerText)
        case .needsInvite:
            needsInvite = true
        case .signInAgain:
            accountEmail = nil
            cloudProblem = "Your sign-in ended. Sign in again."
        case let .problem(message):
            cloudProblem = message
        }
    }

    private func signOutAccount() async {
        await ThambiAccount.signOut()
        accountEmail = nil
        accountName = nil
        dailyLimits = nil
        needsInvite = false
        hasCloudToken = ThambiKeychain.read(.thambiCloud) != nil
    }

    private func onboardingField<Field: View>(_ label: String, @ViewBuilder field: () -> Field) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(label)
                .font(DS.Text.label)
                .foregroundColor(DS.Colors.textTertiary)
            field()
                .textFieldStyle(.plain)
                .font(DS.font(13))
                .foregroundColor(DS.Colors.textPrimary)
                .padding(.horizontal, 10)
                .frame(height: 32)
                .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.well))
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
        }
    }

    private func continueFromCloud() {
        let typedSomething = !cloudTokenText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        if typedSomething || !hasCloudToken {
            if let problem = ThambiCloud.saveSetup(server: cloudServerText, token: cloudTokenText, hasSavedToken: hasCloudToken) {
                cloudProblem = problem
                return
            }
            hasCloudToken = true
        }
        cloudTokenText = ""
        cloudProblem = nil
        go(to: .ready)
    }

    // MARK: Footer

    private var footer: some View {
        HStack(spacing: 8) {
            if stepIndex > 0 {
                WindowButton(title: "Back", systemImage: "chevron.left", prominence: .plain) { goBack() }
                    .transition(.opacity)
            }
            Spacer()
            switch step {
            case .privacy:
                WindowButton(title: "Quit", prominence: .plain) { NSApp.terminate(nil) }
            case .permissions:
                WindowButton(title: "Finish later", prominence: .plain) { onDone() }
                    .help("Close setup. It carries on next time, and the menu bar panel has the same switches.")
            case .cloud:
                WindowButton(title: "Set up later", prominence: .plain) {
                    cloudProblem = nil
                    go(to: .ready)
                }
            default:
                EmptyView()
            }
            primaryButton
        }
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: step)
    }

    @ViewBuilder
    private var primaryButton: some View {
        switch step {
        case .welcome:
            primary("Get started") { goForward() }
        case .howItWorks:
            primary("Continue") { goForward() }
        case .privacy:
            primary("Agree and continue", isDefault: false) {
                ThambiPrivacy.acceptCurrentVersion()
                ThambiCrashReports.start()   // only now: the policy that describes them was agreed to
                goForward()
            }
        case .permissions:
            primary("Continue", isEnabled: companionManager.allPermissionsGranted) { goForward() }
        case .cloud:
            let hasTyped = !cloudTokenText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            primary(hasTyped ? "Save and continue" : "Continue", isEnabled: !isConnecting && (hasTyped || hasCloudToken)) { continueFromCloud() }
        case .ready:
            primary("Start Thambi", isDefault: false) {
                // Opened again from the menu: the buddy is already running.
                if !companionManager.hasCompletedOnboarding { companionManager.triggerOnboarding() }
                onDone()
            }
        }
    }

    /// Return presses it, except where it agrees to something or starts the buddy: those need a click.
    @ViewBuilder
    private func primary(_ title: String, isEnabled: Bool = true, isDefault: Bool = true, action: @escaping () -> Void) -> some View {
        let button = WindowButton(title: title, prominence: .primary, isEnabled: isEnabled, action: action)
        if isDefault { button.keyboardShortcut(.defaultAction) } else { button }
    }

    // MARK: Moving between steps

    private func goForward() {
        guard stepIndex + 1 < steps.count else { return }
        go(to: steps[stepIndex + 1])
    }

    private func goBack() {
        guard stepIndex > 0 else { return }
        go(to: steps[stepIndex - 1])
    }

    private func go(to target: OnboardingStep) {
        // The direction is set first and the step changes on the next turn of the run loop, so
        // the leaving step is drawn once with the new direction and slides out the right way.
        isGoingForward = target > step
        DispatchQueue.main.async {
            withAnimation(DS.Motion.choose(DS.Motion.page, reduceMotion: reduceMotion)) {
                step = target
            }
        }
    }

    private var shortcutKeys: [String] {
        companionManager.pushToTalkShortcut.menuTitle.components(separatedBy: " + ")
    }

    // MARK: Stage

    private var stage: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 16, style: .continuous)
                .fill(DS.Colors.surface1)
            OnboardingDotGrid()
                .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
            ZStack {
                stageScene
                    .id(step)
                    .transition(reduceMotion ? .opacity : .opacity.combined(with: .scale(scale: 0.96)))
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
        .accessibilityHidden(true)
    }

    @ViewBuilder
    private var stageScene: some View {
        switch step {
        case .welcome:
            OnboardingHaloScene(mood: .idle)
        case .howItWorks:
            OnboardingAskScene(keys: shortcutKeys)
        case .privacy:
            OnboardingPrivacyScene()
        case .permissions:
            OnboardingPermissionScene(granted: ThambiPermission.allCases.filter { $0.isGranted(in: companionManager) }.count,
                                      total: ThambiPermission.needed(in: companionManager).count)
        case .cloud:
            OnboardingAnswerScene()
        case .ready:
            OnboardingHaloScene(mood: .happy, ripples: true)
        }
    }
}

// MARK: - Pieces

private struct OnboardingPermissionRow: View {
    let permission: ThambiPermission
    let isGranted: Bool
    let isNext: Bool
    let onGrant: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: permission.systemImage)
                .font(DS.font(13, .medium))
                .foregroundColor(isGranted ? DS.Colors.success : DS.Colors.textSecondary)
                .frame(width: 18)
            VStack(alignment: .leading, spacing: 1) {
                Text(permission.title)
                    .font(DS.Text.headline)
                    .foregroundColor(DS.Colors.textPrimary)
                Text(permission.reason)
                    .font(DS.Text.caption)
                    .foregroundColor(DS.Colors.textTertiary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 8)
            ZStack(alignment: .trailing) {
                if isGranted {
                    Image(systemName: "checkmark.circle.fill")
                        .font(DS.font(17))
                        .foregroundColor(DS.Colors.success)
                        .transition(reduceMotion ? .opacity : .scale(scale: 0.4).combined(with: .opacity))
                        .accessibilityLabel("Granted")
                } else {
                    WindowButton(title: "Allow", prominence: isNext ? .primary : .secondary, action: onGrant)
                        .transition(.opacity)
                }
            }
            .frame(minWidth: 64, alignment: .trailing)
        }
        .padding(.vertical, 10)
        .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: isGranted)
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: isNext)
    }
}

struct OnboardingKeyCap: View {
    let label: String
    var isPressed: Bool

    var body: some View {
        Text(label.lowercased())
            .font(DS.font(12, .medium))
            .foregroundColor(isPressed ? DS.Colors.accentText : DS.Colors.textSecondary)
            .padding(.horizontal, 12)
            .frame(minWidth: 64, minHeight: 40)
            .background(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(isPressed ? DS.Colors.accentSubtle : DS.Colors.well)
                    .shadow(color: Color.black.opacity(isPressed ? 0.03 : 0.1), radius: isPressed ? 0.5 : 1.5, x: 0, y: isPressed ? 0.5 : 2)
            )
            .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(isPressed ? DS.Colors.accent.opacity(0.6) : DS.Colors.borderStrong, lineWidth: 1))
            .offset(y: isPressed ? 2 : 0)
    }
}

/// A faint dot grid behind the stage, so it reads as a surface rather than a blank box.
private struct OnboardingDotGrid: View {
    var body: some View {
        Canvas { context, size in
            let spacing: CGFloat = 18
            var path = Path()
            var y: CGFloat = spacing / 2
            while y < size.height {
                var x: CGFloat = spacing / 2
                while x < size.width {
                    path.addEllipse(in: CGRect(x: x - 0.75, y: y - 0.75, width: 1.5, height: 1.5))
                    x += spacing
                }
                y += spacing
            }
            context.fill(path, with: .color(DS.Colors.borderStrong.opacity(0.45)))
        }
    }
}

/// The mascot on a soft blue glow. Two rings breathe slowly; on the last step they ripple out once.
private struct OnboardingHaloScene: View {
    let mood: ThambiMascot.Mood
    var ripples = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var isBreathing = false
    @State private var hasRippled = false

    var body: some View {
        ZStack {
            Circle()
                .fill(RadialGradient(colors: [DS.Colors.cool.opacity(0.18), DS.Colors.cool.opacity(0)], center: .center, startRadius: 10, endRadius: 190))
                .frame(width: 380, height: 380)
            ForEach(0..<2, id: \.self) { ring in
                Circle()
                    .strokeBorder(DS.Colors.cool.opacity(ring == 0 ? 0.22 : 0.12), lineWidth: 1)
                    .frame(width: CGFloat(200 + ring * 90), height: CGFloat(200 + ring * 90))
                    .scaleEffect(isBreathing ? 1.04 : 1)
            }
            if ripples {
                Circle()
                    .strokeBorder(DS.Colors.cool.opacity(0.5), lineWidth: 2)
                    .frame(width: 150, height: 150)
                    .scaleEffect(hasRippled ? 2.6 : 1)
                    .opacity(hasRippled || DS.Motion.picturesAreStill || reduceMotion ? 0 : 1)
            }
            ThambiMascot(mood: mood, size: 112)
                .shadow(color: DS.Colors.cool.opacity(0.25), radius: 24, y: 8)
                .dsArrival()
        }
        .onAppear {
            guard !reduceMotion, !DS.Motion.picturesAreStill else { return }
            withAnimation(.easeInOut(duration: 3.2).repeatForever(autoreverses: true)) { isBreathing = true }
            if ripples { withAnimation(.easeOut(duration: 1.4).delay(0.2)) { hasRippled = true } }
        }
    }
}

/// The keys go down, Thambi listens, then it thinks and answers. Loops while the step is shown.
private struct OnboardingAskScene: View {
    let keys: [String]
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private enum Phase { case resting, holding, thinking, answering }
    @State private var phase: Phase = .holding
    @State private var level: CGFloat = 0.5

    var body: some View {
        VStack(spacing: 34) {
            ThambiMascot(mood: mood, size: 84, audioLevel: level)
                .shadow(color: DS.Colors.cool.opacity(0.22), radius: 18, y: 6)
                .overlay(alignment: .topLeading) {
                    if phase == .answering {
                        Text("That's the ready queue.")
                            .font(DS.font(13, .medium))
                            .foregroundColor(.white)
                            .padding(.horizontal, 12)
                            .padding(.vertical, 8)
                            .background(Capsule().fill(DS.Colors.overlayCursorBlue))
                            .fixedSize()
                            .offset(x: 92, y: -14)
                            .transition(.opacity.combined(with: .scale(scale: 0.85, anchor: .leading)))
                    }
                }
                .offset(x: -50)
                .frame(height: 110)
            HStack(spacing: 8) {
                ForEach(keys, id: \.self) { OnboardingKeyCap(label: $0, isPressed: phase == .holding) }
            }
            ZStack {
                Text(caption)
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.textTertiary)
                    .id(caption)
                    .transition(.opacity)
            }
        }
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: phase)
        .task(id: reduceMotion) {
            guard !reduceMotion, !DS.Motion.picturesAreStill else { phase = .holding; return }
            while !Task.isCancelled {
                phase = .resting
                try? await Task.sleep(nanoseconds: 900_000_000)
                phase = .holding
                for _ in 0..<12 {
                    level = CGFloat.random(in: 0.25...0.9)
                    try? await Task.sleep(nanoseconds: 140_000_000)
                }
                phase = .thinking
                try? await Task.sleep(nanoseconds: 1_100_000_000)
                phase = .answering
                try? await Task.sleep(nanoseconds: 2_400_000_000)
            }
        }
    }

    private var mood: ThambiMascot.Mood {
        switch phase {
        case .resting: return .idle
        case .holding: return .listening
        case .thinking: return .thinking
        case .answering: return .speaking
        }
    }

    private var caption: String {
        switch phase {
        case .resting: return "Hold the keys"
        case .holding: return "Listening"
        case .thinking: return "Looking at your screen"
        case .answering: return "Answering"
        }
    }
}

/// This Mac on one side, Thambi Cloud on the other, and only a question travelling between them.
private struct OnboardingPrivacyScene: View {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        if reduceMotion || DS.Motion.picturesAreStill {
            scene(travel: 0.5)
        } else {
            TimelineView(.animation(minimumInterval: 1.0 / 30.0)) { timeline in
                // One trip every 2.4 seconds, eased, fading in and out at the ends.
                let cycle = timeline.date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 2.4) / 2.4
                scene(travel: CGFloat(cycle))
            }
        }
    }

    private func scene(travel: CGFloat) -> some View {
        let eased = travel * travel * (3 - 2 * travel)
        let fade = Double(min(1, min(travel, 1 - travel) * 6))
        return HStack(spacing: 0) {
            sceneCard(icon: "laptopcomputer", title: "This Mac", rows: ["Materials", "Notes", "Cards", "Messages"], isLocal: true)
            ZStack {
                Path { path in
                    path.move(to: CGPoint(x: 0, y: 40))
                    path.addLine(to: CGPoint(x: 84, y: 40))
                }
                .stroke(DS.Colors.borderStrong, style: StrokeStyle(lineWidth: 1.5, dash: [4, 4]))
                Text("question")
                    .font(DS.font(10, .medium))
                    .foregroundColor(DS.Colors.accentText)
                    .padding(.horizontal, 7)
                    .padding(.vertical, 3)
                    .background(Capsule().fill(DS.Colors.accentSubtle))
                    .overlay(Capsule().strokeBorder(DS.Colors.accent.opacity(0.35), lineWidth: 1))
                    .fixedSize()
                    .position(x: 24 + eased * 36, y: 40)
                    .opacity(fade)
            }
            .frame(width: 84, height: 80)
            sceneCard(icon: "cloud", title: "Thambi Cloud", rows: ["Counts", "Cost"], isLocal: false)
        }
    }

    private func sceneCard(icon: String, title: String, rows: [String], isLocal: Bool) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 6) {
                Image(systemName: icon).font(DS.font(13, .medium)).foregroundColor(isLocal ? DS.Colors.textPrimary : DS.Colors.cool)
                Text(title).font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary).lineLimit(1).fixedSize()
            }
            ForEach(rows, id: \.self) { row in
                HStack(spacing: 6) {
                    Image(systemName: isLocal ? "lock.fill" : "number")
                        .font(DS.font(9, .semibold))
                        .foregroundColor(DS.Colors.textTertiary)
                        .frame(width: 12)
                    Text(row).font(DS.Text.callout).foregroundColor(DS.Colors.textSecondary)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(14)
        .frame(width: 150, height: 160, alignment: .topLeading)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(DS.Colors.background))
        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
        .shadow(color: Color.black.opacity(0.06), radius: 12, y: 4)
    }
}

/// A ring that fills as permissions are granted, with the mascot inside.
private struct OnboardingPermissionScene: View {
    let granted: Int
    let total: Int
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        VStack(spacing: 22) {
            ZStack {
                Circle().stroke(DS.Colors.surface3, lineWidth: 6)
                Circle()
                    .trim(from: 0, to: total == 0 ? 0 : CGFloat(granted) / CGFloat(total))
                    .stroke(granted == total ? DS.Colors.success : DS.Colors.cool, style: StrokeStyle(lineWidth: 6, lineCap: .round))
                    .rotationEffect(.degrees(-90))
                ThambiMascot(mood: granted == total ? .happy : .asking, size: 76)
            }
            .frame(width: 190, height: 190)
            HStack(spacing: 4) {
                Text("\(granted)").font(DS.mono(13, .semibold)).foregroundColor(DS.Colors.textPrimary)
                    .contentTransition(.numericText())
                Text("of \(total) allowed").font(DS.Text.callout).foregroundColor(DS.Colors.textTertiary)
            }
        }
        .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: granted)
    }
}

/// What an answer looks like: a question, an answer that cites the page, and its source.
private struct OnboardingAnswerScene: View {
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Spacer()
                Text("What does ageing do in scheduling?")
                    .font(DS.Text.body)
                    .foregroundColor(DS.Colors.textPrimary)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                    .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(DS.Colors.accentSubtle))
            }
            .dsArrival(order: 0)
            HStack(alignment: .top, spacing: 10) {
                ThambiMascot(mood: .idle, size: 22)
                VStack(alignment: .leading, spacing: 10) {
                    Text("It slowly raises the priority of a process the longer it waits, so a low priority job is never starved.")
                        .font(DS.Text.body)
                        .foregroundColor(DS.Colors.textPrimary)
                        .lineSpacing(2)
                        .fixedSize(horizontal: false, vertical: true)
                    HStack(spacing: 6) {
                        Text("1").font(DS.mono(10, .semibold)).foregroundColor(DS.Colors.cool)
                            .frame(width: 16, height: 16)
                            .background(Circle().fill(DS.Colors.coolSubtle))
                        Text("OS notes, page 4").font(DS.Text.caption).foregroundColor(DS.Colors.textSecondary)
                    }
                    .padding(.horizontal, 8)
                    .padding(.vertical, 5)
                    .background(Capsule().fill(DS.Colors.background))
                    .overlay(Capsule().strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
                }
            }
            .dsArrival(order: 3)
        }
        .padding(18)
        .frame(width: 330)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous).fill(DS.Colors.background))
        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
        .shadow(color: Color.black.opacity(0.07), radius: 18, y: 6)
    }
}
