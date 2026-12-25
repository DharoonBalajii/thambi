//
//  NetworkDoor.swift
//  leanring-buddy
//
//  What may leave this Mac, as a rule (NetworkDoor.cs on Windows): why Thambi opens a connection,
//  the exact addresses that purpose may reach, and the switch that closes it. Pure, so both apps
//  are held to the same table of tests. The door itself is NetworkGate.swift: it asks this rule
//  before every request and every redirect.
//
//  A few connections are opened by a library that ships in the app or by macOS, not by Thambi's
//  own code, so they can't be checked request by request. `knownExceptions` is the whole list,
//  with the reason for each. The door tests read the source and fail when any other file opens a
//  connection of its own.
//

import Foundation

nonisolated enum NetworkDoor {

    // MARK: - Why a connection is opened

    /// The raw value is the name kept in settings, so it never changes. The order is the order of
    /// the rows on the "What leaves this Mac" page.
    nonisolated enum Purpose: String, CaseIterable, Sendable {
        /// Questions, screenshots, passages, quizzes, cards, page reading and today's limits.
        case answers
        /// The student's voice while the talk keys are held.
        case speech
        case signIn
        case friends
        case phone
        case voiceModel
        case crashReports
        /// A model running on this Mac. Switched off in shipped builds (ThambiFeatures).
        case localModel
        /// Friends on the same Wi-Fi. The system finds them, not a web address, so no address ever
        /// passes for this one. It is here for its switch and its row on the page.
        case localNetwork
    }

    /// Two purposes have parts that open at different times.
    nonisolated enum Use: Sendable {
        case normal
        /// Phone: the pairing code, the list of phones and "Delete synced data", when the student opens
        /// "Connect phone". Deleting works while sending is switched off.
        case pairing
        /// Phone: notes and cards. Needs its own switch, off until the student turns it on.
        case sync
        /// Friends: taking the student's profile off the server. It must work after online friends
        /// has been switched off, or the profile could never be removed.
        case leaving
    }

    // MARK: - Where it may go

    nonisolated struct Address: Hashable, Sendable {
        var scheme: String
        var host: String
        /// Nil means any port, which only a model on this Mac has.
        var port: Int?

        static func https(_ host: String) -> Address { Address(scheme: "https", host: host, port: 443) }
    }

    /// The addresses that are not fixed here: the app knows them from its own settings.
    nonisolated struct Places: Equatable, Sendable {
        /// Thambi Cloud. More than one only in a build made for testing.
        var cloud: [Address]
        /// The account service (Clerk).
        var signIn: Address?
        /// Sentry's address, built into the app.
        var crashReports: Address?

        init(cloud: [Address], signIn: Address? = nil, crashReports: Address? = nil) {
            self.cloud = cloud
            self.signIn = signIn
            self.crashReports = crashReports
        }
    }

    static let speechHost = "streaming.assemblyai.com"
    /// GitHub, and the two hosts it sends a release download on to.
    static let downloadHosts = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"]
    static let thisComputer = ["127.0.0.1", "localhost", "::1"]

    /// Every address a purpose may reach.
    static func addresses(for purpose: Purpose, places: Places) -> [Address] {
        switch purpose {
        case .answers, .friends, .phone:
            return places.cloud
        case .speech:
            return places.cloud + [.https(speechHost), Address(scheme: "wss", host: speechHost, port: 443)]
        case .signIn:
            return places.cloud + (places.signIn.map { [$0] } ?? [])
        case .voiceModel:
            return downloadHosts.map { .https($0) }
        case .crashReports:
            return places.crashReports.map { [$0] } ?? []
        case .localModel:
            return thisComputer.flatMap { host in ["http", "https"].map { Address(scheme: $0, host: host, port: nil) } }
        case .localNetwork:
            return []
        }
    }

    /// The scheme, host and port a URL really goes to, or nil when it has none. A URL that carries
    /// a user name ("https://api.example@evil.example/") has none on purpose: that is how a link is
    /// made to look like it goes somewhere else.
    static func address(of url: URL) -> Address? {
        guard let parts = URLComponents(url: url, resolvingAgainstBaseURL: true),
              parts.user == nil, parts.password == nil,
              let scheme = parts.scheme?.lowercased(),
              let host = parts.encodedHost.map(plainHost), !host.isEmpty else { return nil }
        guard let port = parts.port ?? usualPort(scheme) else { return nil }
        return Address(scheme: scheme, host: host, port: port)
    }

    /// Lower case, without the brackets an IPv6 address has in a URL. Nothing else is tidied: a
    /// trailing dot or an escaped letter must not turn into an address that is allowed.
    private static func plainHost(_ host: String) -> String {
        let lower = host.lowercased()
        return lower.hasPrefix("[") && lower.hasSuffix("]") ? String(lower.dropFirst().dropLast()) : lower
    }

    private static func usualPort(_ scheme: String) -> Int? {
        switch scheme {
        case "https", "wss": return 443
        case "http", "ws": return 80
        default: return nil
        }
    }

    // MARK: - The switches

    /// The settings that open and close a purpose. All closed is the starting point, so a switch
    /// that could not be read closes its purpose.
    nonisolated struct Switches: Equatable, Sendable {
        /// "Hear questions on this Mac": no voice is sent.
        var hearsOnDevice = false
        var onlineFriends = false
        var wifiFriends = false
        var crashReports = false
        var phoneSync = false
        var privateMode = false
    }

    /// Whether a purpose is open, whatever the address.
    static func isOpen(_ purpose: Purpose, use: Use = .normal, switches: Switches) -> Bool {
        switch (purpose, use) {
        case (.answers, .normal), (.signIn, .normal), (.voiceModel, .normal), (.localModel, .normal): return true
        case (.phone, .pairing), (.friends, .leaving): return true
        case (.speech, .normal): return !switches.hearsOnDevice && !switches.privateMode
        case (.friends, .normal): return switches.onlineFriends && !switches.privateMode
        case (.phone, .sync): return switches.phoneSync && !switches.privateMode
        case (.crashReports, .normal): return switches.crashReports && !switches.privateMode
        case (.localNetwork, .normal): return switches.wifiFriends && !switches.privateMode
        // A part the purpose does not have.
        default: return false
        }
    }

    // MARK: - The answer

    nonisolated enum Refusal: LocalizedError, Equatable, Sendable {
        /// The purpose may not reach this address.
        case wrongAddress
        /// The student has it switched off, or private mode is on.
        case switchedOff

        var errorDescription: String? {
            switch self {
            case .wrongAddress: return "Thambi stopped a connection to an address it doesn't use."
            case .switchedOff: return "This is switched off. You can change it in What leaves this Mac."
            }
        }
    }

    /// Nil when the request may go.
    static func refusal(_ purpose: Purpose, use: Use = .normal, url: URL, switches: Switches, places: Places) -> Refusal? {
        guard let target = address(of: url),
              addresses(for: purpose, places: places).contains(where: { matches($0, target) }) else { return .wrongAddress }
        return isOpen(purpose, use: use, switches: switches) ? nil : .switchedOff
    }

    static func allows(_ purpose: Purpose, use: Use = .normal, url: URL, switches: Switches, places: Places) -> Bool {
        refusal(purpose, use: use, url: url, switches: switches, places: places) == nil
    }

    private static func matches(_ allowed: Address, _ target: Address) -> Bool {
        allowed.scheme == target.scheme && allowed.host == target.host && (allowed.port == nil || allowed.port == target.port)
    }

    /// Whether a redirect may be followed. The new address must be one the purpose lists. A request
    /// that carries the student's sign-in stays on the address it was sent to, and a model on this
    /// Mac has no reason to send Thambi anywhere else.
    static func redirectRefusal(_ purpose: Purpose, use: Use = .normal, from: URL, to: URL, carriesSignIn: Bool,
                                switches: Switches, places: Places) -> Refusal? {
        guard purpose != .localModel else { return .wrongAddress }
        if carriesSignIn, address(of: from) == nil || address(of: from) != address(of: to) { return .wrongAddress }
        return refusal(purpose, use: use, url: to, switches: switches, places: places)
    }

    // MARK: - Connections the door does not make

    nonisolated struct KnownException: Sendable {
        let name: String
        let purpose: Purpose
        /// The only source files that may use it.
        let files: [String]
        let reason: String
    }

    static let knownExceptions = [
        KnownException(name: "ClerkKit", purpose: .signIn, files: ["ThambiAccount.swift", "OnboardingWindow.swift"],
                       reason: "Clerk's own library shows the sign-in screens and talks to Clerk. It starts only for signing in."),
        KnownException(name: "Sentry", purpose: .crashReports, files: ["ThambiCrashReports.swift"],
                       reason: "Sentry's own library has to be running inside the app to catch a crash. It starts only while crash reports are on."),
        KnownException(name: "MultipeerConnectivity", purpose: .localNetwork, files: ["StudySocialTransport.swift"],
                       reason: "The system finds friends on the same Wi-Fi and links the Macs. There is no web address to check."),
    ]

    // MARK: - Last used

    /// The saved times with this purpose used now, or nil when nothing has to be written. Only the
    /// minute is kept (whole seconds since 1970), never what was sent or how often. Whatever else
    /// was in the saved value and can't be right is dropped.
    static func remembering(_ purpose: Purpose, at now: Date, in saved: [String: Any]?) -> [String: Int]? {
        let minute = Int((now.timeIntervalSince1970 / 60).rounded(.down)) * 60
        guard savedSeconds(purpose, in: saved) != minute else { return nil }
        var times: [String: Int] = [:]
        for known in Purpose.allCases { times[known.rawValue] = savedSeconds(known, in: saved) }
        times[purpose.rawValue] = minute
        return times
    }

    static func lastUsed(_ purpose: Purpose, in saved: [String: Any]?) -> Date? {
        savedSeconds(purpose, in: saved).map { Date(timeIntervalSince1970: Double($0)) }
    }

    /// A whole number of seconds, after 1970 and before 2100. Anything else was not written by Thambi.
    private static func savedSeconds(_ purpose: Purpose, in saved: [String: Any]?) -> Int? {
        guard let seconds = saved?[purpose.rawValue] as? Int, (1...4_102_444_800).contains(seconds) else { return nil }
        return seconds
    }

    static func lastUsedText(_ last: Date?, now: Date) -> String {
        guard let last else { return "Not used yet" }
        let seconds = now.timeIntervalSince(last)
        // A minute ahead can be rounding; more means the clock was set back since.
        if seconds < -60 { return "Used before the clock was changed" }
        let minutes = Int(max(0, seconds) / 60)
        if minutes < 1 { return "Last used just now" }
        if minutes < 60 { return "Last used \(count(minutes, "minute")) ago" }
        if minutes < 24 * 60 { return "Last used \(count(minutes / 60, "hour")) ago" }
        return "Last used \(count(minutes / (24 * 60), "day")) ago"
    }

    private static func count(_ number: Int, _ word: String) -> String { "\(number) \(word)\(number == 1 ? "" : "s")" }
}

// MARK: - The words on the page

nonisolated extension NetworkDoor {
    /// The two sentences at the top of "What leaves this Mac".
    static let pageIntroduction = "Your questions, and the screenshot or passages that go with them, are sent to Thambi Cloud and then to the AI provider. Nothing else leaves this Mac unless it is listed here."

    static func title(_ purpose: Purpose) -> String {
        switch purpose {
        case .answers: return "Answers"
        case .speech: return "Spoken questions"
        case .signIn: return "Signing in"
        case .friends: return "Online friends"
        case .phone: return "Your phone"
        case .voiceModel: return "Thambi's voice"
        case .crashReports: return "Crash reports"
        case .localModel: return "Answers made on this Mac"
        case .localNetwork: return "Friends on the same Wi-Fi"
        }
    }

    /// What is sent, and to whom.
    static func sentence(_ purpose: Purpose, sendsToPhone: Bool = false) -> String {
        switch purpose {
        case .answers:
            return "What you ask, and the screenshot, passages or pages that go with it, go to Thambi Cloud, which passes them to the AI provider."
        case .speech:
            return "What you say while you hold the talk keys goes to AssemblyAI, which turns it into text."
        case .signIn:
            return "Your email and password, or your Google sign-in, go to Clerk, which keeps Thambi accounts. Thambi Cloud gets your account number and username."
        case .friends:
            return "Your name, who your friends are, when you are online and your sealed messages go through Thambi Cloud. Only your friend can open a message."
        case .phone:
            return sendsToPhone
                ? "The notes, flashcards and dates you chose go to Thambi Cloud, where your phone fetches them."
                : "Thambi Cloud makes the code that connects your phone and keeps the list of your phones."
        case .voiceModel:
            return "Thambi downloads its voice from GitHub once. After that it speaks on this Mac."
        case .crashReports:
            return "When Thambi crashes, the kind of error and where in its code it happened go to Sentry. Never your screen, questions or files."
        case .localModel:
            return "Questions go to a model running on this Mac and stay here."
        case .localNetwork:
            return "People nearby who turned this on see your name. Your study status and messages go straight to friends you accepted, not over the internet."
        }
    }

    /// Why a row has no switch. Nil when it has one.
    static func withoutSwitch(_ purpose: Purpose) -> String? {
        switch purpose {
        case .answers: return "Needed to answer"
        case .signIn: return "Only when you sign in"
        case .phone: return "Only when you connect a phone"
        case .voiceModel: return "Nothing of yours is sent"
        case .localModel: return "Stays on this Mac"
        case .speech, .friends, .crashReports, .localNetwork: return nil
        }
    }
}
