//
//  SendToPhoneView.swift
//  leanring-buddy
//
//  "Send to my phone" in Connect phone: the main switch, one switch for each kind, how the last run
//  went, how much space is used, and the two ways to delete. It only shows and asks: PhoneSync.swift
//  does the work, and every sentence is in PhoneSyncRules.swift.
//

import SwiftUI

struct SendToPhoneView: View {
    @ObservedObject var sync: PhoneSync
    let isSignedIn: Bool

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var showsExplanation = false
    @State private var kindToStop: SyncGroup?
    @State private var asksToDeleteData = false
    @State private var asksToDeleteAccount = false
    @State private var result: Result?

    /// What came of deleting.
    private struct Result: Equatable {
        var text: String
        var isDone: Bool
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            if isSignedIn || sync.isOn {
                header
                if let problem = sync.problem { line(for: problem).padding(.top, 10) }
                if sync.isOn {
                    kinds.padding(.top, 14)
                    status.padding(.top, 14)
                }
            }
            if let result {
                Text(result.text)
                    .font(DS.Text.callout)
                    .foregroundColor(result.isDone ? DS.Colors.textPrimary : DS.Colors.destructiveText)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.top, 12)
                    .transition(.opacity)
            }
            if isSignedIn { deleting.padding(.top, 14) }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .animation(reduceMotion ? nil : DS.Motion.fade, value: sync.isOn)
        .animation(reduceMotion ? nil : DS.Motion.fade, value: result)
        .sheet(isPresented: $showsExplanation) {
            SendToPhoneExplanation(endsPrivateMode: PrivateModeControl.shared.isOn) { isAccepted in
                showsExplanation = false
                guard isAccepted else { return }
                sync.explained()
                turn(on: true)
            }
        }
        .sheet(isPresented: $asksToDeleteAccount) {
            DeleteAccountQuestion { isConfirmed in
                asksToDeleteAccount = false
                if isConfirmed { Task { await deleteAccount() } }
            }
        }
        .confirmationDialog(
            kindToStop.map(PhoneSyncRules.stopTitle) ?? "",
            isPresented: Binding(get: { kindToStop != nil }, set: { if !$0 { kindToStop = nil } }),
            titleVisibility: .visible,
            presenting: kindToStop
        ) { kind in
            Button(PhoneSyncRules.stopOnly) { sync.set(kind, on: false) }
            Button(PhoneSyncRules.stopAndDelete, role: .destructive) { sync.set(kind, on: false, deleting: true) }
            Button(PhoneSyncRules.cancel, role: .cancel) {}
        } message: { kind in
            Text(PhoneSyncRules.stopText(kind))
        }
        .confirmationDialog(PhoneSyncRules.deleteDataTitle, isPresented: $asksToDeleteData, titleVisibility: .visible) {
            Button(PhoneSyncRules.deleteData, role: .destructive) { Task { await deleteData() } }
            Button(PhoneSyncRules.cancel, role: .cancel) {}
        } message: {
            Text(PhoneSyncRules.deleteDataText)
        }
    }

    // MARK: Switches

    private var header: some View {
        HStack(alignment: .top, spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Text(PhoneSyncRules.title).font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary)
                if !sync.isOn {
                    Text(sync.hasSent ? PhoneSyncRules.offAgain : PhoneSyncRules.offBefore)
                        .font(DS.Text.callout).foregroundColor(DS.Colors.textSecondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 0)
            toggle(PhoneSyncRules.title, isOn: sync.isOn) { on in
                if on, !sync.wasExplained { showsExplanation = true } else { turn(on: on) }
            }
            .disabled(sync.isDeleting)
        }
    }

    /// Through private mode, so that its switches show the same.
    private func turn(on: Bool) {
        result = nil
        PrivateModeControl.shared.set(.phoneSync, open: on)
    }

    private var kinds: some View {
        VStack(alignment: .leading, spacing: 0) {
            ForEach(PhoneSyncRules.kinds, id: \.self) { kind in
                HStack(alignment: .center, spacing: 16) {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(PhoneSyncRules.title(of: kind)).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary)
                        Text(sync.leaving.contains(kind) ? PhoneSyncRules.leaving : PhoneSyncRules.detail(of: kind))
                            .font(DS.Text.caption).foregroundColor(DS.Colors.textTertiary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    Spacer(minLength: 0)
                    toggle(PhoneSyncRules.title(of: kind), isOn: sync.kinds.contains(kind)) { on in
                        if on { sync.set(kind, on: true) } else { kindToStop = kind }
                    }
                }
                .padding(.vertical, 7)
                if kind != PhoneSyncRules.kinds.last { rule }
            }
        }
    }

    private var rule: some View { Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1) }

    private func toggle(_ label: String, isOn: Bool, set: @escaping (Bool) -> Void) -> some View {
        Toggle(label, isOn: Binding(get: { isOn }, set: set))
            .labelsHidden()
            .toggleStyle(.switch)
            .controlSize(.small)
            .tint(DS.Colors.accent)
    }

    // MARK: How it is going

    private var status: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                TimelineView(.periodic(from: .now, by: 30)) { context in
                    Text(sync.isRunning ? PhoneSyncRules.syncing : PhoneSyncRules.lastSynced(sync.lastDone, now: SyncTime.milliseconds(context.date)))
                        .font(DS.Text.callout).monospacedDigit().foregroundColor(DS.Colors.textSecondary)
                }
                Spacer(minLength: 0)
                WindowButton(title: PhoneSyncRules.syncNow, isEnabled: !sync.isRunning && !sync.isDeleting) { sync.sync(.button) }
            }
            if let space = sync.space {
                HStack(spacing: 10) {
                    Text(PhoneSyncRules.spaceTitle).font(DS.Text.callout).foregroundColor(DS.Colors.textSecondary)
                    Spacer(minLength: 0)
                    Text(PhoneSyncRules.space(used: space.used, limit: space.limit)).font(DS.Text.callout).monospacedDigit().foregroundColor(DS.Colors.textPrimary)
                }
                .accessibilityElement(children: .combine)
            }
            ForEach(PhoneSyncRules.notSent(sync.notSent), id: \.self) { quiet($0) }
            if sync.hasUnreadableScan { quiet(PhoneSyncRules.scanUnreadable) }
        }
    }

    private func quiet(_ text: String) -> some View {
        Text(text).font(DS.Text.callout).monospacedDigit().foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
    }

    private func line(for problem: PhoneSyncRules.Problem) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text(PhoneSyncRules.text(of: problem))
                .font(DS.Text.callout)
                .foregroundColor([.offline, .busy].contains(problem) ? DS.Colors.textSecondary : DS.Colors.textPrimary)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            if problem == .signInAgain, isSignedIn {
                WindowButton(title: "Sign in") { NotificationCenter.default.post(name: ThambiAccount.openSignInNotification, object: nil) }
            }
        }
    }

    // MARK: Deleting

    private var deleting: some View {
        HStack(spacing: 4) {
            WindowButton(title: PhoneSyncRules.deleteData, prominence: .plain, isEnabled: !sync.isDeleting) { asksToDeleteData = true }
            WindowButton(title: PhoneSyncRules.deleteAccount, prominence: .plain, isEnabled: !sync.isDeleting) { asksToDeleteAccount = true }
            if sync.isDeleting { ProgressView().controlSize(.small).padding(.leading, 6) }
            Spacer(minLength: 0)
        }
        // The words stand under the other words, not their buttons.
        .padding(.leading, -6)
    }

    private func deleteData() async {
        result = nil
        let problem = await sync.deleteSyncedData()
        result = .init(text: problem.map(PhoneSyncRules.deletingFailed) ?? PhoneSyncRules.deleteDataDone, isDone: problem == nil)
    }

    private func deleteAccount() async {
        result = nil
        switch await sync.deleteAccount() {
        case .failed(let problem):
            result = .init(text: PhoneSyncRules.deletingFailed(problem), isDone: false)
        case .deleted(let isSignInKept):
            // The server has forgotten the friends already; this forgets them here.
            await OnlineChatStore.shared.leaveAndForget(evenIfOffline: true)
            await ThambiAccount.signOut()
            result = .init(text: PhoneSyncRules.deleteAccountDone + (isSignInKept ? " " + PhoneSyncRules.signInKept : ""), isDone: true)
        }
    }
}

// MARK: - Before it is turned on for the first time

/// What is sent, before anything is.
struct SendToPhoneExplanation: View {
    let endsPrivateMode: Bool
    let onAnswer: (Bool) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(PhoneSyncRules.sheetTitle).font(DS.Text.pageTitle).foregroundColor(DS.Colors.textPrimary)
            ForEach(PhoneSyncRules.sheetPoints, id: \.self) { paragraph($0) }
            if endsPrivateMode { paragraph(PhoneSyncRules.sheetEndsPrivateMode) }
            Text(PhoneSyncRules.sheetEnd).font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary)
            HStack(spacing: 8) {
                Spacer()
                WindowButton(title: PhoneSyncRules.sheetCancel) { onAnswer(false) }.keyboardShortcut(.cancelAction)
                WindowButton(title: PhoneSyncRules.sheetTurnOn, prominence: .primary) { onAnswer(true) }
            }
            .padding(.top, 6)
        }
        .padding(22)
        .frame(width: 400)
        .background(DS.Colors.background)
    }

    private func paragraph(_ text: String) -> some View {
        Text(text).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
    }
}

// MARK: - Deleting the account

/// Says what goes and what stays, and asks for a typed word: this can't be undone.
struct DeleteAccountQuestion: View {
    let onAnswer: (Bool) -> Void
    @State private var typed = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(PhoneSyncRules.deleteAccountTitle).font(DS.Text.pageTitle).foregroundColor(DS.Colors.textPrimary)
            ForEach([PhoneSyncRules.deleteAccountGoes, PhoneSyncRules.deleteAccountStays, PhoneSyncRules.deleteAccountEnd], id: \.self) { text in
                Text(text).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
            }
            VStack(alignment: .leading, spacing: 5) {
                Text(PhoneSyncRules.deleteAccountPrompt).font(DS.Text.label).foregroundColor(DS.Colors.textSecondary)
                TextField("", text: $typed)
                    .textFieldStyle(.roundedBorder)
                    .font(DS.Text.body)
                    .accessibilityLabel(PhoneSyncRules.deleteAccountPrompt)
            }
            HStack(spacing: 8) {
                Spacer()
                WindowButton(title: PhoneSyncRules.cancel) { onAnswer(false) }.keyboardShortcut(.cancelAction)
                WindowButton(title: PhoneSyncRules.deleteAccount, prominence: .primary, isEnabled: PhoneSyncRules.isConfirmed(typed)) { onAnswer(true) }
            }
            .padding(.top, 6)
        }
        .padding(22)
        .frame(width: 400)
        .background(DS.Colors.background)
    }
}
