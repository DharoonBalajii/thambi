//
//  PhoneSyncCloud.swift
//  leanring-buddy
//
//  How PhoneSync.swift talks to Thambi Cloud: the five requests it makes, and the real way to send
//  them, through the network door. The tests use a stand-in instead, so they never connect.
//

import Foundation

/// One request about what is synced.
nonisolated enum PhoneSyncCall: Equatable, Sendable {
    /// Whose sign-in this is, so that one student's notes never go to another student's phone.
    case account
    /// What changed after this number of the server.
    case fetch(since: Int)
    /// The text of `SyncItem.push`.
    case push(String)
    case deleteData
    case deleteAccount

    var method: String {
        switch self {
        case .account, .fetch: return "GET"
        case .push: return "POST"
        case .deleteData, .deleteAccount: return "DELETE"
        }
    }

    var path: String {
        switch self {
        case .account: return "/v1/me"
        case .fetch(let since): return "/v1/sync?since=\(max(0, since))"
        case .push, .deleteData: return "/v1/sync"
        case .deleteAccount: return "/v1/account"
        }
    }

    var body: String? {
        switch self {
        case .push(let items): return items
        case .deleteAccount: return #"{"confirm":"delete my account"}"#
        case .account, .fetch, .deleteData: return nil
        }
    }

    /// Which part of the door it goes through. The two deletions work while sending is switched off:
    /// the student starts them by hand in Connect phone.
    var door: (purpose: NetworkDoor.Purpose, use: NetworkDoor.Use) {
        switch self {
        case .account, .fetch, .push: return (.phone, .sync)
        case .deleteData: return (.phone, .pairing)
        case .deleteAccount: return (.signIn, .normal)
        }
    }
}

nonisolated struct PhoneSyncAnswer: Sendable {
    var status: Int
    var body: Data
}

nonisolated protocol PhoneSyncTransport: Sendable {
    /// The student's access token, or nil when nobody is signed in on this Mac.
    @MainActor var pass: String? { get }
    /// `pass` is handed in, so that one run stays with the account it began with.
    func send(_ call: PhoneSyncCall, pass: String) async throws -> PhoneSyncAnswer
}

/// The real one.
nonisolated struct PhoneSyncCloud: PhoneSyncTransport {
    /// A pull is at most 2 MB of bodies. Quoted as JSON that can grow, but never to this.
    static let mostBytes = 16_000_000

    var server: @Sendable () -> String = { ThambiCloud.serverAddress }
    var token: @MainActor @Sendable () -> String?
    var gate: NetworkGate = .app

    @MainActor var pass: String? { token().flatMap { ThambiCloud.isPlausibleToken($0) ? $0 : nil } }

    func send(_ call: PhoneSyncCall, pass: String) async throws -> PhoneSyncAnswer {
        guard let url = ThambiCloud.endpointURL(server: server(), path: call.path) else { throw URLError(.badURL) }
        var request = URLRequest(url: url)
        request.httpMethod = call.method
        request.timeoutInterval = 60
        request.setValue("Bearer \(pass)", forHTTPHeaderField: "Authorization")
        if let body = call.body {
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = Data(body.utf8)
        }
        // Ephemeral and uncached, like every request that carries the token.
        let configuration = URLSessionConfiguration.ephemeral
        configuration.urlCache = nil
        configuration.httpCookieStorage = nil
        configuration.timeoutIntervalForResource = 300
        let session = NetworkSession(for: call.door.purpose, use: call.door.use, configuration: configuration, gate: gate)
        defer { session.finishTasksAndInvalidate() }
        // Asking whose sign-in this is carries nothing of the student's.
        let (data, response) = try await session.data(for: request, counts: call != .account)
        guard data.count <= Self.mostBytes else { throw URLError(.dataLengthExceedsMaximum) }
        return PhoneSyncAnswer(status: (response as? HTTPURLResponse)?.statusCode ?? 0, body: data)
    }
}
