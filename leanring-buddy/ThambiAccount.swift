//
//  ThambiAccount.swift
//  leanring-buddy
//
//  Thambi accounts: students sign in or sign up (email, or Google) with Clerk, the account
//  service behind Thambi Cloud. The account is how the server knows who is asking, so the daily
//  allowance (questions and pictures) follows the student to any Mac, and the owner can see each
//  student's usage.
//
//  How it fits with Thambi Cloud: after sign-in the app sends the short-lived Clerk session token
//  once to the Thambi server (`POST /v1/account/token`), which checks it with Clerk's public keys
//  and hands back the usual `thb_` access token. That token goes to the Keychain and is what every
//  question uses, exactly as before. The first time, the account needs an invite code (once).
//
//  Privacy: Clerk starts only when the student opens sign-in, or at launch when they have signed in
//  before, so nobody else's Thambi talks to Clerk. Clerk's own telemetry is off. The Thambi server
//  keeps only the account id, never the email.
//

import ClerkKit
import ClerkKitUI
import Foundation
import SwiftUI

@MainActor
enum ThambiAccount {
    /// Names Thambi's Clerk instance. A publishable key is public by design (it is the address of
    /// the sign-in service, base64), not a secret.
    static let publishableKey = "pk_test_Z2l2aW5nLWtpdGUtNzg1Ni5jbGVyay5hY2NvdW50cy5kZXYk"

    /// The Keychain service for Clerk's session, kept apart from Thambi's own items.
    static let keychainService = "com.dharoon.thambi.account"

    private static let usedKey = "thambiAccountUsed"
    private static let usernameKey = "thambiAccountUsername"
    static let changedNotification = Notification.Name("ThambiAccountChanged")
    /// Asks the app to open setup at the sign-in step (from the menu bar panel).
    static let openSignInNotification = Notification.Name("ThambiAccountOpenSignIn")

    private(set) static var isStarted = false

    /// Starts Clerk (it talks to Clerk's servers from here on). Safe to call more than once.
    @discardableResult
    static func start() -> Clerk {
        if !isStarted {
            Clerk.configure(
                publishableKey: publishableKey,
                options: .init(
                    telemetryEnabled: false,
                    keychainConfig: .init(service: keychainService),
                    updateRequiredViewEnabled: false
                )
            )
            isStarted = true
        }
        // Clerk makes its own connections, not the network door.
        NetworkUseLog.mark(.signIn)
        return Clerk.shared
    }

    /// At launch: only for students who signed in before, so their account stays signed in.
    static func startIfUsedBefore() {
        if UserDefaults.standard.bool(forKey: usedKey) { start() }
    }

    static var isSignedIn: Bool { isStarted && Clerk.shared.session != nil }

    /// Shown in the app only (never sent to the Thambi server).
    static var email: String? {
        guard isStarted else { return nil }
        return Clerk.shared.user?.primaryEmailAddress?.emailAddress
    }

    /// The Thambi Cloud username tied to the account, once connected.
    static var username: String? { UserDefaults.standard.string(forKey: usernameKey) }

    enum ConnectResult: Equatable {
        case connected(name: String)
        case needsInvite
        case signInAgain
        case problem(String)
    }

    /// Trades the account sign-in for a Thambi Cloud access token, saved in the Keychain.
    /// `invite` and `username` are needed only the first time for an account.
    static func connect(server: String, invite: String? = nil, username: String? = nil) async -> ConnectResult {
        let builtIn = ThambiCloud.builtInServer
        if builtIn.isEmpty, let problem = ThambiCloud.addressProblem(server) { return .problem(problem) }
        let address = builtIn.isEmpty ? server : builtIn
        guard let url = ThambiCloud.accountTokenURL(server: address) else { return .problem("That server address can't be used.") }

        var body: [String: String] = [:]
        if let invite, !invite.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            guard let normalized = ThambiCloud.normalizedInvite(invite) else { return .problem("An invite code looks like INV-ABCD-EFGH-JKLM.") }
            let name = (username ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            guard ThambiCloud.isPlausibleUsername(name) else { return .problem("Pick a username of 2 to 30 letters, numbers, dots, dashes or underscores.") }
            body = ["invite": normalized, "name": name]
        } else if let oldToken = ThambiKeychain.read(.thambiCloud), ThambiCloud.isPlausibleToken(oldToken), !UserDefaults.standard.bool(forKey: usedKey) {
            // A student who joined with an invite before accounts existed keeps their history.
            body = ["token": oldToken]
        }

        let sessionToken: String?
        do { sessionToken = try await Clerk.shared.auth.getToken() } catch { sessionToken = nil }
        guard let sessionToken else { return .signInAgain }

        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.timeoutInterval = 20
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("Bearer \(sessionToken)", forHTTPHeaderField: "Authorization")
        request.httpBody = try? JSONSerialization.data(withJSONObject: body)
        let session = NetworkSession(for: .signIn, configuration: .ephemeral, gate: .settingUp(server))
        defer { session.finishTasksAndInvalidate() }
        let data: Data, status: Int
        do {
            let (received, response) = try await session.data(for: request)
            data = received
            status = (response as? HTTPURLResponse)?.statusCode ?? 0
        } catch {
            return .problem("Can't reach the server. Check the address and your internet.")
        }

        switch ThambiCloud.accountReply(status: status, body: data) {
        case let .connected(name, token, _):
            if let problem = ThambiCloud.saveSetup(server: server, token: token, hasSavedToken: false) { return .problem(problem) }
            UserDefaults.standard.set(true, forKey: usedKey)
            UserDefaults.standard.set(name, forKey: usernameKey)
            NotificationCenter.default.post(name: changedNotification, object: nil)
            return .connected(name: name)
        case .needsInvite: return .needsInvite
        case .signInAgain: return .signInAgain
        case let .problem(message): return .problem(message)
        }
    }

    /// Today's limits, from the server (no AI call, nothing counted). Also updates the panel.
    static func dailyLimits(server: String) async -> ThambiCloud.DailyLimits? {
        let address = ThambiCloud.builtInServer.isEmpty ? server : ThambiCloud.builtInServer
        guard let url = ThambiCloud.meURL(server: address), let token = ThambiKeychain.read(.thambiCloud) else { return nil }
        var request = URLRequest(url: url)
        request.timeoutInterval = 15
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        // Asked beside the answers it is about, and nothing of the student's is in it.
        let session = NetworkSession(for: .answers, configuration: .ephemeral, gate: .settingUp(server))
        defer { session.finishTasksAndInvalidate() }
        guard let (data, response) = try? await session.data(for: request, counts: false),
              (response as? HTTPURLResponse)?.statusCode == 200,
              let limits = ThambiCloud.dailyLimits(fromMe: data) else { return nil }
        ThambiCloud.recordAllowance(questionsLeft: limits.questionsLeft, uploadsLeft: limits.picturesLeft)
        return limits
    }

    /// Signs out of the account on this Mac and forgets its Thambi Cloud access token.
    static func signOut() async {
        if isStarted { try? await Clerk.shared.auth.signOut() }
        ThambiKeychain.delete(.thambiCloud)
        UserDefaults.standard.removeObject(forKey: usedKey)
        UserDefaults.standard.removeObject(forKey: usernameKey)
        NotificationCenter.default.post(name: changedNotification, object: nil)
        NotificationCenter.default.post(name: ThambiCloud.changedNotification, object: nil)
    }
}

/// Clerk's own sign-in / sign-up screens (email with a code or password, Google), in a sheet.
struct ThambiAccountSheet: View {
    let onSignedIn: () -> Void
    let onCancel: () -> Void

    @State private var clerk = ThambiAccount.start()

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text("Thambi account")
                    .font(DS.font(13, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Spacer()
                WindowButton(title: "Cancel", prominence: .plain) { onCancel() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 12)
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            Group {
                if clerk.isLoaded {
                    AuthView(isDismissible: false) { onSignedIn() }
                } else {
                    VStack(spacing: 10) {
                        ProgressView().controlSize(.small)
                        Text("Connecting to the sign-in service…")
                            .font(DS.Text.callout)
                            .foregroundColor(DS.Colors.textSecondary)
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
            .environment(clerk)
        }
        .frame(width: 440, height: 600)
        .background(DS.Colors.background)
    }
}
