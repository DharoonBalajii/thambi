//
//  OnlineChatStore.swift
//  leanring-buddy
//
//  Online friends: text chat and who is online, through the Thambi server, end-to-end encrypted.
//  Off until the student turns it on. While on, one live connection stays open to the server; the
//  app says "still here" every 30 seconds so friends see the student go offline within about a
//  minute of closing the lid, even if the connection was not closed cleanly.
//
//  Saved on this Mac only, in sealed files (SealedFiles.swift): the conversation text, and which
//  friends' safety codes were checked. The private key stays in the Keychain.
//

import AppKit
import Combine
import CryptoKit
import Foundation

@MainActor
final class OnlineChatStore: ObservableObject {

    static let shared = OnlineChatStore()

    enum Connection: Equatable {
        case off, connecting, live
        case problem(String)
    }

    nonisolated struct Line: Codable, Identifiable, Equatable, Sendable {
        nonisolated enum State: String, Codable, Sendable { case sending, sent, delivered, failed, received, unreadable }
        var id: String
        var friendCode: String
        var isMine: Bool
        var text: String
        var at: Date
        var state: State
    }

    @Published private(set) var isEnabled: Bool
    @Published private(set) var connection: Connection = .off
    @Published private(set) var me: OnlineChat.Me?
    @Published private(set) var people: [OnlineChat.Person] = []
    @Published private(set) var lines: [Line] = []
    @Published private(set) var lastRead: [String: Date] = [:]
    /// Friends whose safety code was compared, with the key it was compared for.
    @Published private(set) var checkedKeys: [String: String] = [:]
    @Published var notice: String?

    private(set) var name: String
    private(set) var showOnline: Bool
    private var identity: Curve25519.KeyAgreement.PrivateKey?
    private var runTask: Task<Void, Never>?
    private var profileTask: Task<Void, Never>?
    /// Names this run of the app to the server when polling, so two Macs on one account each get news.
    private let pollClientID = UUID().uuidString.replacingOccurrences(of: "-", with: "")
    /// Every message already shown, as "code|id", kept apart from the history so a message the
    /// server sends again (after the history was trimmed, or a friend removed and added) is not
    /// shown twice. The newest 20,000.
    private var seen: [String] = []
    private var seenSet: Set<String> = []
    private var pulseTask: Task<Void, Never>?
    private var observers: [NSObjectProtocol] = []
    private let session = OnlineChatStore.makeSession()

    private static func makeSession(use: NetworkDoor.Use = .normal) -> NetworkSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.urlCache = nil
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.timeoutIntervalForResource = 7 * 24 * 3600
        configuration.waitsForConnectivity = false
        return NetworkSession(for: .friends, use: use, configuration: configuration)
    }

    private static let enabledKey = NetworkSettings.onlineFriendsKey
    private static let nameKey = "onlineFriendsName"
    private static let showOnlineKey = "onlineFriendsShowOnline"
    private static let maximumStoredLines = 5000

    init() {
        let defaults = UserDefaults.standard
        isEnabled = defaults.bool(forKey: Self.enabledKey)
        name = defaults.string(forKey: Self.nameKey) ?? StudySocial.cleanedName(NSFullUserName().components(separatedBy: " ").first ?? "")
        showOnline = defaults.object(forKey: Self.showOnlineKey) as? Bool ?? true
        loadSaved()

        let workspace = NSWorkspace.shared.notificationCenter
        observers.append(workspace.addObserver(forName: NSWorkspace.willSleepNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.stopConnection() }
        })
        observers.append(workspace.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { if self?.isEnabled == true { self?.startConnection() } }
        })
        observers.append(NotificationCenter.default.addObserver(forName: ThambiCloud.changedNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { if self?.isEnabled == true { self?.startConnection() } }
        })
        if isEnabled { startConnection() }
    }

    // MARK: - Where and who

    private struct Route { let server: String; let token: String }

    private func route() -> Route? {
        #if DEBUG
        if let server = UserDefaults.standard.string(forKey: "ThambiDebugCloudServer"),
           let token = ProcessInfo.processInfo.environment["THAMBI_DEBUG_CLOUD_TOKEN"] {
            return Route(server: server, token: token)
        }
        #endif
        guard ThambiCloud.messagesURL(server: ThambiCloud.serverAddress) != nil, let token = ThambiKeychain.read(.thambiCloud) else { return nil }
        return Route(server: ThambiCloud.serverAddress, token: token)
    }

    /// True when Thambi Cloud is set up, which online friends needs.
    var hasCloud: Bool { route() != nil }

    struct KeyUnavailable: Error {}

    /// This Mac's key: made once and kept in the Keychain. Test runs use a key of their own.
    /// A new key is made only when the Keychain says there is none. If it can't be asked (locked
    /// just after wake, say), this throws and the caller tries again later: making a new key then
    /// would show every friend a changed key and leave waiting messages unreadable.
    private func myKey() throws -> Curve25519.KeyAgreement.PrivateKey {
        if let identity { return identity }
        let key: Curve25519.KeyAgreement.PrivateKey
        if ThambiKeychain.isOffLimits {
            #if DEBUG
            key = OnlineChat.privateKey(ProcessInfo.processInfo.environment["THAMBI_DEBUG_CHAT_KEY"]) ?? Curve25519.KeyAgreement.PrivateKey()
            #else
            key = Curve25519.KeyAgreement.PrivateKey()
            #endif
        } else {
            switch ThambiKeychain.lookup(.chatIdentity) {
            case .found(let text):
                guard let saved = OnlineChat.privateKey(text) else { throw KeyUnavailable() }
                key = saved
            case .missing:
                key = Curve25519.KeyAgreement.PrivateKey()
                guard ThambiKeychain.save(key.rawRepresentation.base64EncodedString(), for: .chatIdentity) else { throw KeyUnavailable() }
            case .unavailable:
                throw KeyUnavailable()
            }
        }
        identity = key
        return key
    }

    func myPublicKey() throws -> String { OnlineChat.keyString(try myKey().publicKey) }

    // MARK: - Turning it on and off

    func turnOn(name rawName: String) {
        let cleaned = StudySocial.cleanedName(rawName)
        guard !cleaned.isEmpty else { return }
        PrivateModeControl.shared.opened(.onlineFriends)
        name = cleaned
        UserDefaults.standard.set(cleaned, forKey: Self.nameKey)
        isEnabled = true
        UserDefaults.standard.set(true, forKey: Self.enabledKey)
        startConnection()
    }

    func turnOff() {
        isEnabled = false
        UserDefaults.standard.set(false, forKey: Self.enabledKey)
        stopConnection()
        connection = .off
    }

    func setShowOnline(_ show: Bool) {
        showOnline = show
        UserDefaults.standard.set(show, forKey: Self.showOnlineKey)
        updateProfileSoon()
    }

    private func updateProfileSoon() {
        profileTask?.cancel()
        profileTask = Task { [weak self] in try? await self?.putProfile() }
    }

    func rename(_ rawName: String) {
        let cleaned = StudySocial.cleanedName(rawName)
        guard !cleaned.isEmpty, cleaned != name else { return }
        name = cleaned
        UserDefaults.standard.set(cleaned, forKey: Self.nameKey)
        updateProfileSoon()
    }

    /// True once this Mac has joined online friends (it may have a profile on the server).
    var hasJoined: Bool { isEnabled || me != nil || UserDefaults.standard.string(forKey: Self.nameKey) != nil }

    /// Removes this student from online friends on the server (profile, friendships, waiting
    /// messages) and forgets everything on this Mac, the key included. When the server can't be
    /// reached nothing is forgotten (so it can be tried again) unless `evenIfOffline`; returns
    /// whether the server confirmed.
    @discardableResult
    func leaveAndForget(evenIfOffline: Bool = false) async -> Bool {
        let wasEnabled = isEnabled
        // Stop everything that could put the profile back first, and wait for it to finish.
        let pending = [profileTask, runTask]
        profileTask = nil
        turnOff()
        for task in pending { task?.cancel() }
        for task in pending { await task?.value }

        var removed = !hasJoined
        if !removed, route() != nil {
            // Online friends is switched off by now, and the door opens for this one request only.
            let leaving = Self.makeSession(use: .leaving)
            defer { leaving.finishTasksAndInvalidate() }
            removed = (try? await request("profile", method: "DELETE", through: leaving)) != nil
        }
        if !removed && !evenIfOffline {
            if wasEnabled, !PrivateModeControl.shared.isOn {
                isEnabled = true
                UserDefaults.standard.set(true, forKey: Self.enabledKey)
                startConnection()
            }
            notice = "Couldn't reach the server, so you are still in online friends. Try again when you are online."
            return false
        }
        lines = []
        lastRead = [:]
        checkedKeys = [:]
        people = []
        me = nil
        seen = []
        seenSet = []
        for name in ["online-messages.json", "online-read.json", "online-checked.json", "online-seen.json"] { SealedFiles.app.delete(Self.file(name)) }
        hasLoaded = true   // nothing is left to load
        UserDefaults.standard.removeObject(forKey: Self.nameKey)
        ThambiKeychain.delete(.chatIdentity)
        identity = nil
        return removed
    }

    // MARK: - Friends

    var friends: [OnlineChat.Person] {
        people.filter { $0.state == "friend" }.sorted { a, b in
            if a.online != b.online { return a.online }
            let lastA = lines.last { $0.friendCode == a.code }?.at ?? .distantPast
            let lastB = lines.last { $0.friendCode == b.code }?.at ?? .distantPast
            if lastA != lastB { return lastA > lastB }
            return a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending
        }
    }
    var incoming: [OnlineChat.Person] { people.filter { $0.state == "incoming" } }
    var outgoing: [OnlineChat.Person] { people.filter { $0.state == "outgoing" } }
    func person(_ code: String) -> OnlineChat.Person? { people.first { $0.code == code } }

    /// Asks a friend by their code. Returns a problem to show, or nil.
    func addFriend(code raw: String) async -> String? {
        guard let code = OnlineChat.normalizedCode(raw) else { return "A friend code looks like K7QM-2XPA." }
        guard code != me?.code else { return "That is your own code." }
        do {
            _ = try await request("friends", method: "POST", body: ["code": code])
            await refreshFriends()
            return nil
        } catch {
            return Self.words(for: error)
        }
    }

    func answer(_ person: OnlineChat.Person, accept: Bool) async {
        _ = try? await request("friends/answer", method: "POST", body: ["code": person.code, "accept": accept])
        await refreshFriends()
    }

    func remove(_ person: OnlineChat.Person) async {
        loadSaved()
        _ = try? await request("friends/\(person.code)", method: "DELETE")
        lines.removeAll { $0.friendCode == person.code }
        checkedKeys[person.code] = nil
        saveLines()
        saveChecked()
        await refreshFriends()
    }

    // MARK: - Safety codes

    func safetyCode(for person: OnlineChat.Person) -> String? {
        guard let key = person.public_key, let mine = try? myPublicKey() else { return nil }
        return OnlineChat.safetyCode(mine, key)
    }

    func isChecked(_ person: OnlineChat.Person) -> Bool {
        guard let key = person.public_key else { return false }
        return checkedKeys[person.code] == key
    }

    /// The friend's key is not the one their code was checked with: they reinstalled, or someone
    /// is in the middle.
    func keyChanged(_ person: OnlineChat.Person) -> Bool {
        guard let checked = checkedKeys[person.code], let key = person.public_key else { return false }
        return checked != key
    }

    func markChecked(_ person: OnlineChat.Person) {
        guard let key = person.public_key else { return }
        checkedKeys[person.code] = key
        saveChecked()
    }

    // MARK: - Messages

    func conversation(with code: String) -> [Line] { lines.filter { $0.friendCode == code } }

    func unreadCount(from code: String) -> Int {
        let since = lastRead[code] ?? .distantPast
        return lines.reduce(0) { $0 + ($1.friendCode == code && !$1.isMine && $1.at > since ? 1 : 0) }
    }

    var totalUnread: Int { friends.reduce(0) { $0 + unreadCount(from: $1.code) } }

    func markRead(_ code: String) {
        guard let last = lines.last(where: { $0.friendCode == code && !$0.isMine }), (lastRead[code] ?? .distantPast) < last.at else { return }
        lastRead[code] = last.at
        save(lastRead, to: "online-read.json")
    }

    func send(_ rawText: String, to code: String) {
        guard let text = OnlineChat.cleanedText(rawText) else { return }
        let line = Line(id: UUID().uuidString, friendCode: code, isMine: true, text: text, at: Date(), state: .sending)
        lines.append(line)
        saveLines()
        Task { await deliver(line) }
    }

    func retry(_ line: Line) {
        guard line.isMine, line.state == .failed else { return }
        setState(.sending, for: line.id)
        Task { await deliver(line) }
    }

    private func deliver(_ line: Line) async {
        guard let me, let friend = person(line.friendCode), friend.state == "friend",
              let friendKey = OnlineChat.publicKey(friend.public_key) else {
            setState(.failed, for: line.id)
            return
        }
        do {
            let box = try OnlineChat.seal(text: line.text, id: line.id, at: line.at, from: myKey(), myCode: me.code, to: friendKey, friendCode: friend.code)
            let data = try await request("send", method: "POST", body: ["to": friend.code, "box": box])
            let result = try JSONDecoder().decode(OnlineChat.SendResult.self, from: data)
            setState(result.delivered ? .delivered : .sent, for: line.id)
        } catch {
            setState(.failed, for: line.id)
            notice = Self.words(for: error)
        }
    }

    private func setState(_ state: Line.State, for id: String) {
        guard let index = lines.firstIndex(where: { $0.id == id }) else { return }
        lines[index].state = state
        saveLines()
    }

    /// Opens one message. Returns true when the server may delete it: it was shown, or it can
    /// never be shown (not from a friend, or sealed with keys that don't fit). Returns false
    /// when it could not be checked right now (no friend list, Keychain locked), so it stays on
    /// the server and comes again on the next connection.
    private func receive(_ incoming: OnlineChat.Incoming) async -> Bool {
        var refreshed = false
        if person(incoming.from)?.public_key == nil {
            guard await refreshFriends() else { return false }
            refreshed = true
        }
        guard let me else { return false }
        guard let friend = person(incoming.from), friend.state == "friend" else { return true }   // not a friend: drop it
        guard let mine = try? myKey() else { return false }
        let serverAt = OnlineChat.serverDate(incoming.sent_at) ?? Date()

        func open(with friend: OnlineChat.Person) -> OnlineChat.Payload? {
            guard let key = OnlineChat.publicKey(friend.public_key) else { return nil }
            return try? OnlineChat.open(box: incoming.box, to: mine, myCode: me.code, from: key, friendCode: friend.code)
        }
        var payload = open(with: friend)
        // Their key may have changed since the list was fetched: fetch it once more and retry.
        if payload == nil, !refreshed {
            guard await refreshFriends() else { return false }
            if let fresh = person(incoming.from), fresh.state == "friend" { payload = open(with: fresh) }
        }
        guard let payload else {
            lines.append(Line(id: "unreadable-" + incoming.id, friendCode: friend.code, isMine: false, text: "", at: serverAt, state: .unreadable))
            saveLines()
            return true
        }
        let seenKey = friend.code + "|" + payload.id
        guard seenSet.insert(seenKey).inserted else { return true }   // already shown once: a repeat
        seen.append(seenKey)
        if seen.count > 20_000 {
            for old in seen.prefix(seen.count - 20_000) { seenSet.remove(old) }
            seen.removeFirst(seen.count - 20_000)
        }
        lines.append(Line(id: payload.id, friendCode: friend.code, isMine: false, text: payload.text,
                          at: OnlineChat.shownTime(sealed: payload.at, server: serverAt), state: .received))
        // The message first: one that is only noted as seen would not be shown again.
        saveLines()
        save(seen, to: "online-seen.json")
        return true
    }


    // MARK: - The live connection

    func startConnection() {
        stopConnection()
        guard isEnabled else { return }
        runTask = Task { [weak self] in await self?.run() }
    }

    private func stopConnection() {
        runTask?.cancel()
        runTask = nil
        pulseTask?.cancel()
        pulseTask = nil
        if isEnabled { connection = .connecting }
    }

    private func run() async {
        var wait: Double = 2
        while !Task.isCancelled && isEnabled {
            guard let route = route(), let eventsURL = OnlineChat.url(server: route.server, path: "events") else {
                connection = .problem("Set up Thambi Cloud first.")
                return
            }
            connection = .connecting
            do {
                guard loadSaved() else { throw SavedMessagesLocked() }
                try await putProfile()
                if OnlineChat.usesPolling(server: route.server) {
                    try await pollLoop()
                } else {
                    var request = URLRequest(url: eventsURL)
                    request.setValue("Bearer \(route.token)", forHTTPHeaderField: "Authorization")
                    request.setValue("text/event-stream", forHTTPHeaderField: "Accept")
                    // The server sends something every 25 s; silence for 70 s means the line is dead.
                    request.timeoutInterval = 70
                    let (bytes, response) = try await session.bytes(for: request)
                    guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
                        throw NSError(domain: "OnlineChat", code: (response as? HTTPURLResponse)?.statusCode ?? 0)
                    }
                    connection = .live
                    wait = 2
                    startPulse(route)
                    var reader = OnlineChat.EventReader()
                    for try await line in bytes.lines {
                        guard let event = reader.read(line: line) else { continue }
                        await process([event])
                    }
                }
            } catch is CancellationError {
                return
            } catch {
                if Task.isCancelled { return }
                if case .live = connection { wait = 2 }
                connection = .problem(Self.words(for: error))
            }
            pulseTask?.cancel()
            for index in people.indices { people[index].online = false }
            // Try again soon, then less often: 2, 4, 8 ... 60 seconds.
            try? await Task.sleep(for: .seconds(wait + Double.random(in: 0...1)))
            wait = min(60, wait * 2)
        }
    }

    /// For links that hold a stream back until it ends (a Cloudflare quick tunnel): ask the server
    /// for news again and again. Each ask waits up to 25 s and comes back as soon as there is news,
    /// so messages and online status still arrive within a moment.
    private func pollLoop() async throws {
        var hello = true
        while !Task.isCancelled && isEnabled {
            let data = try await request("poll?client=\(pollClientID)" + (hello ? "&hello=1" : ""), method: "GET", timeout: 50)
            guard let events = OnlineChat.pollEvents(data) else { throw ServerError(status: 0, message: "The server sent something Thambi can't read.") }
            if hello { connection = .live }
            hello = false
            await process(events)
        }
    }

    /// Handles news from the server, then acknowledges the messages it has dealt with (the server
    /// deletes those; anything not acknowledged comes again).
    private func process(_ events: [OnlineChat.Event]) async {
        var toAcknowledge: [String] = []
        for event in events {
            switch event {
            case .hello(let list): apply(list)
            case .friendsChanged: await refreshFriends()
            case .presence(let presence):
                if let index = people.firstIndex(where: { $0.code == presence.code }) {
                    people[index].online = presence.online
                    people[index].last_seen = presence.last_seen
                }
            case .message(let incoming):
                if await receive(incoming) { toAcknowledge.append(incoming.id) }
            }
        }
        // The server deletes what is acknowledged, so the messages have to be on the disk first.
        guard !toAcknowledge.isEmpty, await SealedFiles.app.isSaved(Self.file("online-messages.json")) else { return }
        _ = try? await request("ack", method: "POST", body: ["ids": toAcknowledge])
    }

    private func startPulse(_ route: Route) {
        pulseTask?.cancel()
        pulseTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                if Task.isCancelled { return }
                _ = try? await self?.request("pulse", method: "POST")
            }
        }
    }

    private func apply(_ list: OnlineChat.FriendList) {
        me = list.me
        people = list.people
    }

    @discardableResult
    func refreshFriends() async -> Bool {
        guard let data = try? await request("friends", method: "GET"),
              let list = try? JSONDecoder().decode(OnlineChat.FriendList.self, from: data) else { return false }
        apply(list)
        return true
    }

    private func putProfile() async throws {
        // Never after leaving: a rename still on its way must not join the server again.
        guard isEnabled, !Task.isCancelled else { throw CancellationError() }
        let publicKey = try myPublicKey()
        let data = try await request("profile", method: "PUT", body: ["name": name, "public_key": publicKey, "show_online": showOnline])
        if let saved = try? JSONDecoder().decode(OnlineChat.Me.self, from: data) { me = saved }
    }

    // MARK: - Requests

    private struct ServerError: Error { let status: Int; let message: String? }

    @discardableResult
    private func request(_ path: String, method: String, body: [String: Any]? = nil, timeout: TimeInterval = 20, through other: NetworkSession? = nil) async throws -> Data {
        guard let route = route(), let url = OnlineChat.url(server: route.server, path: path) else { throw ServerError(status: 0, message: "Set up Thambi Cloud first.") }
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.timeoutInterval = timeout
        request.setValue("Bearer \(route.token)", forHTTPHeaderField: "Authorization")
        if let body {
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = try JSONSerialization.data(withJSONObject: body)
        }
        let (data, response) = try await (other ?? session).data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard (200..<300).contains(status) else {
            let message = (try? JSONSerialization.jsonObject(with: data) as? [String: Any])
                .flatMap { $0["error"] as? [String: Any] }.flatMap { $0["message"] as? String }
            throw ServerError(status: status, message: message)
        }
        return data
    }

    static func words(for error: Error) -> String {
        if error is SavedMessagesLocked { return "Your saved messages can't be opened right now. Trying again." }
        if let server = error as? ServerError {
            if server.status == 401 { return "The access token was not accepted." }
            if let message = server.message, !message.isEmpty { return message }
            return "The server said no (\(server.status))."
        }
        if let refusal = error as? NetworkDoor.Refusal { return refusal.localizedDescription }
        if (error as NSError).domain == NSURLErrorDomain { return "Can't reach the server. Trying again." }
        return "Something went wrong. Trying again."
    }

    // MARK: - Saving (sealed files)

    private struct SavedMessagesLocked: Error {}

    /// False while the saved messages can't be opened (the Keychain is locked). Until then nothing
    /// is saved over them, and no message is fetched from the server.
    private var hasLoaded = false

    nonisolated private static func file(_ name: String) -> URL { SealedFiles.friendsFolder.appendingPathComponent(name) }

    @discardableResult
    private func loadSaved() -> Bool {
        if hasLoaded { return true }
        let messages = SealedFiles.app.load([Line].self, from: Self.file("online-messages.json"))
        guard let savedLines = messages.value(or: []),
              let savedRead = SealedFiles.app.load([String: Date].self, from: Self.file("online-read.json")).value(or: [:]),
              let savedChecked = SealedFiles.app.load([String: String].self, from: Self.file("online-checked.json")).value(or: [:]),
              let savedSeen = SealedFiles.app.load([String].self, from: Self.file("online-seen.json")).value(or: []) else { return false }
        if case .setAside = messages { notice = "Some saved messages could not be opened. They were kept in Thambi's folder." }
        // A message still "sending" when the app quit did not go.
        lines = savedLines.map { line in
            var line = line
            if line.state == .sending { line.state = .failed }
            return line
        } + lines
        lastRead = savedRead.merging(lastRead) { max($0, $1) }
        checkedKeys = savedChecked.merging(checkedKeys) { $1 }
        seen = savedSeen
        seenSet = Set(seen)
        // Messages from before the seen list existed count as seen.
        for line in lines where !line.isMine && seenSet.insert(line.friendCode + "|" + line.id).inserted { seen.append(line.friendCode + "|" + line.id) }
        hasLoaded = true
        return true
    }

    private func save<T: Encodable & Sendable>(_ value: T, to name: String) {
        guard hasLoaded else { return }
        #if DEBUG
        guard !ThambiTestRun.isActive else { return }
        #endif
        // In order on one queue, so an older snapshot can never land after a newer one.
        SealedFiles.app.save(value, to: Self.file(name))
    }

    private func saveLines() {
        if lines.count > Self.maximumStoredLines { lines.removeFirst(lines.count - Self.maximumStoredLines) }
        save(lines, to: "online-messages.json")
    }

    private func saveChecked() { save(checkedKeys, to: "online-checked.json") }
}
