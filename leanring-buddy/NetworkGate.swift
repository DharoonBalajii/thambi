//
//  NetworkGate.swift
//  leanring-buddy
//
//  The one door every connection goes through (NetworkGate.cs on Windows). It is the only file
//  that makes a URLSession or a web socket: each caller asks for a session for one purpose and
//  keeps its own time-outs, streaming and cancelling, and the door checks every request and every
//  redirect against NetworkDoor.swift first. A refused request is never sent.
//
//  It remembers one thing per purpose, for the "What leaves this Mac" page: the minute it was last
//  used. No addresses, no counts, nothing about what was sent.
//

import Foundation

/// The settings the door reads. The stores that own them use these names too, so there is one copy
/// of each.
nonisolated enum NetworkSettings {
    static let onlineFriendsKey = "onlineFriendsEnabled"
    static let wifiFriendsKey = "studyFriendsEnabled"
    static let crashReportsKey = "crashReportsEnabled"
    static let phoneSyncKey = "phoneSyncEnabled"
    static let privateModeKey = "privateMode"
    static let lastUsedKey = "networkLastUsed"

    static var crashReportsEnabled: Bool { UserDefaults.standard.object(forKey: crashReportsKey) as? Bool ?? true }

    /// The saved text of private mode. Something that is not text comes back as text that can't be
    /// read, which counts as private mode on.
    static var privateModeText: String? {
        UserDefaults.standard.object(forKey: privateModeKey).map { $0 as? String ?? "" }
    }
}

/// What the door goes by. The app has one; the tests make their own.
nonisolated struct NetworkGate: Sendable {
    /// Asked before every request, so a switch works from the next request on.
    let switches: @Sendable () -> NetworkDoor.Switches
    let places: @Sendable () -> NetworkDoor.Places
    let used: @Sendable (NetworkDoor.Purpose) -> Void

    static let app = makeApp(settingUp: nil)

    /// While a student connects to a server that has not been saved yet. The address counts only
    /// where a typed one does: a build with no server built in, or one made for testing.
    static func settingUp(_ server: String) -> NetworkGate { makeApp(settingUp: server) }

    private static func makeApp(settingUp server: String?) -> NetworkGate {
        NetworkGate(
            switches: {
                NetworkDoor.Switches(
                    hearsOnDevice: ThambiSettings.questionSpeechOnDevice,
                    onlineFriends: UserDefaults.standard.bool(forKey: NetworkSettings.onlineFriendsKey),
                    wifiFriends: UserDefaults.standard.bool(forKey: NetworkSettings.wifiFriendsKey),
                    crashReports: NetworkSettings.crashReportsEnabled,
                    phoneSync: UserDefaults.standard.bool(forKey: NetworkSettings.phoneSyncKey),
                    privateMode: PrivateMode.read(NetworkSettings.privateModeText).state.isOn
                )
            },
            places: { currentPlaces(settingUp: server) },
            used: { NetworkUseLog.mark($0) }
        )
    }

    /// Thambi Cloud's address, from the one place that knows it. Clerk's and Sentry's are left out:
    /// only their own libraries go there, never this door.
    private static func currentPlaces(settingUp server: String?) -> NetworkDoor.Places {
        var servers = [ThambiCloud.builtInServer, ThambiCloud.serverAddress]
        if let server {
            servers.append(ThambiCloud.resolvedServer(saved: server, builtIn: ThambiCloud.builtInServer, allowsOverride: ThambiCloud.allowsServerOverride))
        }
        #if DEBUG
        if let testServer = UserDefaults.standard.string(forKey: "ThambiDebugCloudServer") { servers.append(testServer) }
        #endif
        return NetworkDoor.Places(cloud: servers.compactMap { ThambiCloud.messagesURL(server: $0).flatMap(NetworkDoor.address(of:)) })
    }

    /// For what the door does not carry itself (NetworkDoor.knownExceptions): whether it may start.
    func isOpen(_ purpose: NetworkDoor.Purpose, use: NetworkDoor.Use = .normal) -> Bool {
        NetworkDoor.isOpen(purpose, use: use, switches: switches())
    }

    func check(_ purpose: NetworkDoor.Purpose, use: NetworkDoor.Use, url: URL?) throws {
        guard let url else { throw NetworkDoor.Refusal.wrongAddress }
        if let refusal = NetworkDoor.refusal(purpose, use: use, url: url, switches: switches(), places: places()) { throw refusal }
    }
}

/// A URLSession for one purpose. Every request is checked before it is sent, and every redirect
/// before it is followed.
nonisolated final class NetworkSession: Sendable {
    private let purpose: NetworkDoor.Purpose
    private let use: NetworkDoor.Use
    private let gate: NetworkGate
    private let session: URLSession

    init(for purpose: NetworkDoor.Purpose, use: NetworkDoor.Use = .normal, configuration: URLSessionConfiguration, gate: NetworkGate = .app) {
        self.purpose = purpose
        self.use = use
        self.gate = gate
        session = URLSession(configuration: configuration, delegate: RedirectCheck(purpose: purpose, use: use, gate: gate), delegateQueue: nil)
    }

    /// `counts` is false for a request that carries nothing of the student's, such as fetching a
    /// speech pass ahead of time: "Last used" would name a moment when nothing was said.
    func data(for request: URLRequest, counts: Bool = true) async throws -> (Data, URLResponse) {
        try open(request.url, counts: counts)
        return try await session.data(for: request)
    }

    /// The answer as it arrives.
    func bytes(for request: URLRequest) async throws -> (URLSession.AsyncBytes, URLResponse) {
        try open(request.url)
        return try await session.bytes(for: request)
    }

    func download(from url: URL) async throws -> (URL, URLResponse) {
        try open(url)
        return try await session.download(from: url)
    }

    func openWebSocket(with request: URLRequest) throws -> URLSessionWebSocketTask {
        try open(request.url)
        return session.webSocketTask(with: request)
    }

    /// For a session made for one call. Requests that are running finish first.
    func finishTasksAndInvalidate() { session.finishTasksAndInvalidate() }

    private func open(_ url: URL?, counts: Bool = true) throws {
        try gate.check(purpose, use: use, url: url)
        if counts { gate.used(purpose) }
    }
}

/// Follows a redirect only when the rule allows it. A refused one is not followed, and the caller
/// gets the server's "moved" answer, which every caller already treats as a failure.
private nonisolated final class RedirectCheck: NSObject, URLSessionTaskDelegate {
    private let purpose: NetworkDoor.Purpose
    private let use: NetworkDoor.Use
    private let gate: NetworkGate

    init(purpose: NetworkDoor.Purpose, use: NetworkDoor.Use, gate: NetworkGate) {
        self.purpose = purpose
        self.use = use
        self.gate = gate
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                    completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        guard let from = response.url ?? task.currentRequest?.url, let to = request.url,
              NetworkDoor.redirectRefusal(purpose, use: use, from: from, to: to,
                                          carriesSignIn: task.originalRequest?.value(forHTTPHeaderField: "Authorization") != nil,
                                          switches: gate.switches(), places: gate.places()) == nil else {
            completionHandler(nil)
            return
        }
        completionHandler(request)
    }
}

/// When each purpose was last used, to the minute, in Thambi's settings.
nonisolated enum NetworkUseLog {
    private static let lock = NSLock()
    private nonisolated(unsafe) static var isClosed = false

    static func mark(_ purpose: NetworkDoor.Purpose) {
        lock.withLock {
            guard !isClosed, let changed = NetworkDoor.remembering(purpose, at: Date(), in: UserDefaults.standard.dictionary(forKey: NetworkSettings.lastUsedKey)) else { return }
            UserDefaults.standard.set(changed, forKey: NetworkSettings.lastUsedKey)
        }
    }

    static func lastUsed(_ purpose: NetworkDoor.Purpose) -> Date? {
        NetworkDoor.lastUsed(purpose, in: UserDefaults.standard.dictionary(forKey: NetworkSettings.lastUsedKey))
    }

    /// "Erase everything" is running: a request that is still finishing must not write settings
    /// again after they are deleted.
    static func close() { lock.withLock { isClosed = true } }
}
