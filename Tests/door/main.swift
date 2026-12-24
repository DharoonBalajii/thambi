// Tests for what may leave this Mac: the addresses each purpose may reach, redirects, the switches,
// private mode, the door itself, and a read of the source that fails when a file opens a connection
// of its own. The tables are in Tests/fixtures/door and the Windows app is tested with the same ones.
// The door is tried against a small web server on this Mac, so nothing here reaches the internet.
// Run with scripts/run-tests.sh.
import Foundation

var failures = 0, passes = 0
func check(_ ok: Bool, _ name: String) { if ok { passes += 1 } else { failures += 1; print("FAIL:", name) } }

typealias JSON = [String: Any]
func table(_ name: String) -> JSON {
    let file = URL(fileURLWithPath: "Tests/fixtures/door/\(name).json")
    guard let data = try? Data(contentsOf: file), let object = try? JSONSerialization.jsonObject(with: data) as? JSON else {
        print("FAIL: \(name).json can't be read"); exit(1)
    }
    return object
}
func rows(_ object: JSON, _ key: String) -> [JSON] {
    guard let found = object[key] as? [JSON], !found.isEmpty else { print("FAIL: no \(key) in the table"); exit(1) }
    return found
}

// MARK: The table shared with Windows

let addresses = table("addresses")
func builtAddress(_ key: String) -> NetworkDoor.Address {
    NetworkDoor.address(of: URL(string: (addresses["places"] as! JSON)[key] as! String)!)!
}
let places = NetworkDoor.Places(cloud: [builtAddress("cloud")], signIn: builtAddress("signIn"), crashReports: builtAddress("crashReports"))

func purpose(_ row: JSON) -> NetworkDoor.Purpose { NetworkDoor.Purpose(rawValue: row["purpose"] as! String)! }
func use(_ row: JSON) -> NetworkDoor.Use {
    switch row["use"] as? String {
    case nil: return .normal
    case "pairing": return .pairing
    case "sync": return .sync
    case "leaving": return .leaving
    case let other?: fatalError("no such use: \(other)")
    }
}
func switches(_ on: [String]) -> NetworkDoor.Switches {
    var switches = NetworkDoor.Switches()
    for name in on {
        switch name {
        case "hearsOnDevice": switches.hearsOnDevice = true
        case "onlineFriends": switches.onlineFriends = true
        case "wifiFriends": switches.wifiFriends = true
        case "crashReports": switches.crashReports = true
        case "phoneSync": switches.phoneSync = true
        case "privateMode": switches.privateMode = true
        default: fatalError("no such switch: \(name)")
        }
    }
    return switches
}
/// Every switch as the student would have it when everything may be used.
let allOpen = switches(["onlineFriends", "wifiFriends", "crashReports", "phoneSync"])

for row in rows(addresses, "addresses") {
    let text = row["url"] as! String, allowed = row["allowed"] as! Bool
    guard let url = URL(string: text) else { check(!allowed, "\(text) is not even an address"); continue }
    let refusal = NetworkDoor.refusal(purpose(row), use: use(row), url: url, switches: allOpen, places: places)
    check(refusal == (allowed ? nil : .wrongAddress), "\(purpose(row).rawValue) \(allowed ? "may" : "may not") reach \(text)")
    check(NetworkDoor.allows(purpose(row), use: use(row), url: url, switches: allOpen, places: places) == allowed, "both questions agree on \(text)")
}
for row in rows(addresses, "redirects") {
    let from = row["from"] as! String, to = row["to"] as! String, allowed = row["allowed"] as! Bool
    let refusal = NetworkDoor.redirectRefusal(purpose(row), use: use(row), from: URL(string: from)!, to: URL(string: to)!,
                                              carriesSignIn: row["carriesSignIn"] as! Bool, switches: allOpen, places: places)
    check((refusal == nil) == allowed, "\(purpose(row).rawValue) from \(from) \(allowed ? "may" : "may not") be sent on to \(to)")
}
for row in rows(addresses, "switches") {
    let on = row["on"] as! [String], open = row["open"] as! Bool
    check(NetworkDoor.isOpen(purpose(row), use: use(row), switches: switches(on)) == open,
          "\(purpose(row).rawValue) (\(use(row))) with \(on) is \(open ? "open" : "closed")")
}
// A switch closes the right address, and says so. A wrong address is a wrong address either way.
let cloudURL = URL(string: "https://cloud.example.test/v1/chat/stream")!, elsewhere = URL(string: "https://evil.example/")!
check(NetworkDoor.refusal(.friends, url: cloudURL, switches: switches([]), places: places) == .switchedOff, "friends is switched off")
check(NetworkDoor.refusal(.friends, url: elsewhere, switches: switches([]), places: places) == .wrongAddress, "a wrong address is named first")
check(NetworkDoor.redirectRefusal(.friends, from: cloudURL, to: cloudURL, carriesSignIn: true, switches: switches([]), places: places) == .switchedOff,
      "a redirect goes by the switches too")
check(NetworkDoor.addresses(for: .signIn, places: .init(cloud: [])).isEmpty && NetworkDoor.addresses(for: .crashReports, places: .init(cloud: [])).isEmpty,
      "an address that is not known is not guessed")

let now = Date(timeIntervalSince1970: 1_766_650_123)
for row in rows(addresses, "lastUsed") {
    let ago = row["secondsAgo"] as? Int
    check(NetworkDoor.lastUsedText(ago.map { now.addingTimeInterval(-Double($0)) }, now: now) == row["text"] as! String, "last used \(ago.map(String.init) ?? "never")")
}
for row in rows(addresses, "remembering") {
    let written = NetworkDoor.remembering(purpose(row), at: Date(timeIntervalSince1970: Double(row["at"] as! Int)), in: row["saved"] as? JSON)
    check(written == row["writes"] as? [String: Int], "last used: \(row["why"] as! String)")
}
check(NetworkDoor.lastUsed(.answers, in: ["answers": 1_766_650_080]) == Date(timeIntervalSince1970: 1_766_650_080), "last used is read back")
check(NetworkDoor.lastUsed(.answers, in: ["answers": "soon"]) == nil && NetworkDoor.lastUsed(.answers, in: nil) == nil, "a damaged time is no time")

// MARK: The words on the page

func isPlain(_ text: String) -> Bool {
    !text.isEmpty && !text.contains("!") && !text.contains("\u{2014}") && !text.contains("\u{2013}") && text.first!.isUppercase && !text.contains("  ")
}
check(isPlain(NetworkDoor.pageIntroduction), "the page starts with plain words")
for purpose in NetworkDoor.Purpose.allCases {
    check(isPlain(NetworkDoor.title(purpose)) && isPlain(NetworkDoor.sentence(purpose)) && NetworkDoor.sentence(purpose).hasSuffix("."), "\(purpose.rawValue) has its words")
    // A row has a switch or says why it has none.
    let hasSwitch = [.speech, .friends, .crashReports, .localNetwork].contains(purpose)
    check((NetworkDoor.withoutSwitch(purpose) == nil) == hasSwitch, "\(purpose.rawValue) has a switch or a reason")
}
check(NetworkDoor.sentence(.phone, sendsToPhone: true) != NetworkDoor.sentence(.phone), "the phone row says when notes are sent")
check(Set(NetworkDoor.Purpose.allCases.map(\.rawValue)).count == 9, "nine purposes, each with its own saved name")

// MARK: Private mode

let privateMode = table("private-mode")
func items(_ names: Any?) -> Set<PrivateMode.Item> { Set((names as! [String]).map { PrivateMode.Item(rawValue: $0)! }) }

for row in rows(privateMode, "texts") {
    let text = row["text"] as? String
    let (state, wasDamaged) = PrivateMode.read(text)
    let name = "private mode saved as \(text.map { "\"\($0)\"" } ?? "nothing")"
    check(state == (row["isOn"] as! Bool ? .on(before: items(row["before"])) : .off) && wasDamaged == row["damaged"] as! Bool, name)
    check(PrivateMode.read(PrivateMode.text(for: state)) == (state, false), "\(name) is written back readable")
}

/// The settings behind the switches, as the app has them.
@MainActor
final class Device {
    var open: Set<PrivateMode.Item>
    var saved: String?
    /// Something was switched on while the door still said no.
    var openedTooEarly = false
    private(set) var control: PrivateModeControl!

    init(open: Set<PrivateMode.Item>, saved: String?) {
        self.open = open
        self.saved = saved
    }

    /// A launch of Thambi with the settings as they are.
    func start() {
        control = PrivateModeControl(load: { [unowned self] in saved }, save: { [unowned self] in saved = $0 })
        control.start(Dictionary(uniqueKeysWithValues: PrivateMode.Item.allCases.map { item in
            (item, PrivateModeControl.Part(isOpen: { [unowned self] in open.contains(item) }, setOpen: { [unowned self] in set(item, $0) }))
        }))
    }

    /// What the stores do, whoever asks them: say so first, then switch.
    private func set(_ item: PrivateMode.Item, _ isOpen: Bool) {
        guard isOpen else { open.remove(item); return }
        control.opened(item)
        if PrivateMode.read(saved).state.isOn { openedTooEarly = true }
        open.insert(item)
    }

    func take(_ step: String) {
        switch step {
        case "start": start()
        case "switch on": control.setOn(true)
        case "switch off": control.setOn(false)
        default:
            let words = step.components(separatedBy: " ")
            control.set(PrivateMode.Item(rawValue: words[1])!, open: words[0] == "open")
        }
    }
}

for story in rows(privateMode, "stories") {
    let device = Device(open: items(story["open"]), saved: story["saved"] as? String)
    let steps = rows(story, "steps")
    if steps[0]["do"] as! String != "start" { device.start() }
    for (number, step) in steps.enumerated() {
        let name = "\(story["name"] as! String), step \(number + 1)"
        device.take(step["do"] as! String)
        check(device.control.isOn == step["isOn"] as! Bool && PrivateMode.read(device.saved).state.isOn == step["isOn"] as! Bool, "\(name): on or off")
        check(device.open == items(step["open"]), "\(name): what is open")
        if let saved = step["saved"] { check(device.saved == saved as? String, "\(name): what is saved") }
        check(device.control.notice == (step["notice"] as? String)?.replacingOccurrences(of: "{device}", with: "Mac"), "\(name): what is said")
        check(!device.openedTooEarly, "\(name): nothing starts before the door is open")
    }
}
for text in [PrivateMode.title, PrivateMode.explanation, PrivateMode.stillWorks, PrivateMode.couldNotRead] {
    check(isPlain(text), "private mode in plain words")
}

// MARK: The door, tried for real

/// A web server on this Mac. What it answers is decided by the first line of the request.
final class TestServer: @unchecked Sendable {
    enum Answer { case text(String), slowly([String], TimeInterval), sendOn(String), never }
    let port: Int
    private let listening: Int32
    private let lock = NSLock()
    private var heads: [String] = []
    private let answer: @Sendable (String) -> Answer
    var requests: [String] { lock.withLock { heads } }

    init(_ answer: @escaping @Sendable (String) -> Answer) {
        self.answer = answer
        let door = socket(AF_INET, SOCK_STREAM, 0)
        listening = door
        var address = sockaddr_in()
        address.sin_family = sa_family_t(AF_INET)
        address.sin_addr.s_addr = inet_addr("127.0.0.1")
        address.sin_port = 0
        var length = socklen_t(MemoryLayout<sockaddr_in>.size)
        let bound = withUnsafeMutablePointer(to: &address) { pointer in
            pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) { pointer in
                bind(door, pointer, length) == 0 && listen(door, 16) == 0 && getsockname(door, pointer, &length) == 0
            }
        }
        guard bound else { print("FAIL: no test server"); exit(1) }
        port = Int(UInt16(bigEndian: address.sin_port))
        Thread.detachNewThread { [self] in
            while true {
                let connection = accept(listening, nil, nil)
                guard connection >= 0 else { return }
                Thread.detachNewThread { [self] in serve(connection) }
            }
        }
    }

    private func serve(_ connection: Int32) {
        defer { close(connection) }
        var noSignal: Int32 = 1
        setsockopt(connection, SOL_SOCKET, SO_NOSIGPIPE, &noSignal, socklen_t(MemoryLayout<Int32>.size))
        var head = Data(), buffer = [UInt8](repeating: 0, count: 4_096)
        while head.range(of: Data("\r\n\r\n".utf8)) == nil {
            let count = read(connection, &buffer, buffer.count)
            guard count > 0 else { return }
            head.append(contentsOf: buffer[0..<count])
        }
        let text = String(decoding: head, as: UTF8.self)
        lock.withLock { heads.append(text) }
        func send(_ words: String) { let bytes = Array(words.utf8); _ = write(connection, bytes, bytes.count) }
        switch answer(text) {
        case .text(let body): send("HTTP/1.1 200 OK\r\nContent-Length: \(body.utf8.count)\r\nConnection: close\r\n\r\n\(body)")
        case .slowly(let pieces, let pause):
            send("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n")
            for piece in pieces { send(piece); Thread.sleep(forTimeInterval: pause) }
        case .sendOn(let place): send("HTTP/1.1 302 Found\r\nLocation: \(place)\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")
        case .never: Thread.sleep(forTimeInterval: 8)
        }
    }

    var address: NetworkDoor.Address { .init(scheme: "http", host: "127.0.0.1", port: port) }
    func url(_ path: String) -> URL { URL(string: "http://127.0.0.1:\(port)\(path)")! }
}

/// The settings of a door made for a test, which can change while it is used.
final class TestDoor: @unchecked Sendable {
    private let lock = NSLock()
    private var current: NetworkDoor.Switches
    private var marked: [NetworkDoor.Purpose] = []
    private let places: NetworkDoor.Places

    init(_ switches: NetworkDoor.Switches, cloud: [NetworkDoor.Address], signIn: NetworkDoor.Address? = nil) {
        current = switches
        places = .init(cloud: cloud, signIn: signIn)
    }
    func set(_ switches: NetworkDoor.Switches) { lock.withLock { current = switches } }
    var used: [NetworkDoor.Purpose] { lock.withLock { marked } }
    func session(_ purpose: NetworkDoor.Purpose, use: NetworkDoor.Use = .normal) -> NetworkSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 10
        return NetworkSession(for: purpose, use: use, configuration: configuration, gate: NetworkGate(
            switches: { [self] in lock.withLock { current } }, places: { [places] in places }, used: { [self] purpose in lock.withLock { marked.append(purpose) } }))
    }
}

func refusal(_ work: () async throws -> Void) async -> NetworkDoor.Refusal? {
    do { try await work(); return nil } catch { return error as? NetworkDoor.Refusal }
}

let other = TestServer { _ in .text("elsewhere") }
let server = TestServer { [otherPort = other.port] head in
    let path = head.split(separator: " ").dropFirst().first.map(String.init) ?? ""
    switch path {
    case "/slow": return .slowly(["data: one\n\n", "data: two\n\n"], 0.5)
    case "/moved-here": return .sendOn("/plain")
    case "/moved-away": return .sendOn("http://127.0.0.1:\(otherPort)/plain")
    case "/never": return .never
    default: return .text("hello")
    }
}
let signedIn = { (url: URL) in
    var request = URLRequest(url: url)
    request.setValue("Bearer made-up", forHTTPHeaderField: "Authorization")
    return request
}

do {
    let door = TestDoor(allOpen, cloud: [server.address])
    let (data, response) = try await door.session(.answers).data(for: signedIn(server.url("/plain")))
    check(String(decoding: data, as: UTF8.self) == "hello" && (response as? HTTPURLResponse)?.statusCode == 200, "an allowed request arrives")
    check(server.requests.last?.contains("Authorization: Bearer made-up") == true, "with its sign-in")
    check(door.used == [.answers], "and is remembered as used")
    _ = try await door.session(.answers).data(for: URLRequest(url: server.url("/healthz")), counts: false)
    check(door.used == [.answers], "a request with nothing of the student's is not")
} catch { check(false, "an allowed request arrives: \(error)") }

do {
    // Refused requests never leave: neither server hears of them.
    let before = (server.requests.count, other.requests.count)
    let door = TestDoor(switches([]), cloud: [server.address])
    check(await refusal { _ = try await door.session(.friends).data(for: signedIn(server.url("/plain"))) } == .switchedOff, "online friends is off")
    check(await refusal { _ = try await door.session(.answers).data(for: signedIn(other.url("/plain"))) } == .wrongAddress, "another port is another place")
    check(await refusal { _ = try await door.session(.answers).bytes(for: signedIn(other.url("/plain"))) } == .wrongAddress, "a stream is checked")
    check(await refusal { _ = try await door.session(.voiceModel).download(from: server.url("/plain")) } == .wrongAddress, "a download is checked")
    door.set(switches(["hearsOnDevice"]))
    let socket = URLRequest(url: URL(string: "wss://streaming.assemblyai.com/v3/ws")!)
    check(await refusal { _ = try door.session(.speech).openWebSocket(with: socket) } == .switchedOff, "no voice is sent while questions are heard on this Mac")
    door.set(switches(["onlineFriends", "privateMode"]))
    check(await refusal { _ = try await door.session(.friends).data(for: signedIn(server.url("/plain"))) } == .switchedOff, "private mode closes it whatever the switch says")
    check(await refusal { _ = try door.session(.speech).openWebSocket(with: socket) } == .switchedOff, "and the voice")
    check((server.requests.count, other.requests.count) == before && door.used.isEmpty, "a refused request is never sent and never counts as use")
    let friends = door.session(.friends)
    door.set(switches(["onlineFriends"]))
    _ = try await friends.data(for: signedIn(server.url("/plain")))
    check(server.requests.count == before.0 + 1, "a switch works from the next request on")
    door.set(switches([]))
    _ = try await door.session(.friends, use: .leaving).data(for: signedIn(server.url("/plain")))
    check(server.requests.count == before.0 + 2, "leaving online friends still reaches the server")
} catch { check(false, "refusals: \(error)") }

do {
    let door = TestDoor(allOpen, cloud: [server.address], signIn: other.address)
    let started = Date()
    let (bytes, _) = try await door.session(.answers).bytes(for: signedIn(server.url("/slow")))
    var lines: [(String, TimeInterval)] = []
    for try await line in bytes.lines { lines.append((line, Date().timeIntervalSince(started))) }
    check(lines.map(\.0) == ["data: one", "data: two"], "a stream arrives whole")
    check(lines.count == 2 && lines[1].1 - lines[0].1 > 0.25, "and piece by piece")

    let (here, _) = try await door.session(.answers).data(for: signedIn(server.url("/moved-here")))
    check(String(decoding: here, as: UTF8.self) == "hello", "a redirect to the same address is followed")
    let away = other.requests.count
    let (_, stopped) = try await door.session(.answers).data(for: signedIn(server.url("/moved-away")))
    check((stopped as? HTTPURLResponse)?.statusCode == 302 && other.requests.count == away, "a redirect to another address is not")
    let (_, carried) = try await door.session(.signIn).data(for: signedIn(server.url("/moved-away")))
    check((carried as? HTTPURLResponse)?.statusCode == 302 && other.requests.count == away, "the sign-in stays where it was sent, even when the other address is listed")
    let (followed, _) = try await door.session(.signIn).data(for: URLRequest(url: server.url("/moved-away")))
    check(String(decoding: followed, as: UTF8.self) == "elsewhere" && other.requests.count == away + 1, "without a sign-in a listed address is followed")
    let (_, local) = try await door.session(.localModel).data(for: URLRequest(url: server.url("/moved-here")))
    check((local as? HTTPURLResponse)?.statusCode == 302, "a model on this Mac sends Thambi nowhere")

    // Stopping an answer stops the request, as it always has.
    let session = door.session(.answers), begun = Date()
    let answer = Task { try await session.data(for: signedIn(server.url("/never"))) }
    try await Task.sleep(nanoseconds: 200_000_000)
    answer.cancel()
    let result = await answer.result
    if case .failure(let error) = result { check((error as? URLError)?.code == .cancelled || error is CancellationError, "a stopped request ends as cancelled") } else { check(false, "a stopped request ends") }
    check(Date().timeIntervalSince(begun) < 3, "and at once")
} catch { check(false, "streams, redirects and stopping: \(error)") }

// The app's own door, with this test's empty settings: nothing is written.
check(NetworkGate.app.isOpen(.answers) && !NetworkGate.app.isOpen(.friends) && !NetworkGate.app.isOpen(.localNetwork) && !NetworkGate.app.isOpen(.phone, use: .sync), "a new Mac has friends and the phone closed")
check((try? NetworkGate.app.check(.answers, use: .normal, url: ThambiCloud.messagesURL(server: ThambiCloud.builtInServer))) != nil, "the app's door knows its own server")
check((try? NetworkGate.app.check(.answers, use: .normal, url: elsewhere)) == nil && (try? NetworkGate.app.check(.answers, use: .normal, url: nil)) == nil, "and nothing else")
check((try? NetworkGate.app.check(.voiceModel, use: .normal, url: PocketVoiceModel.source)) != nil, "the voice download has an address on the list")

// MARK: Folders that a cloud service copies

let home = "/Users/student"
func copier(_ path: String, inICloud: Bool = false) -> String? { CloudFolder.service(copying: path, home: home, isKeptInICloud: inICloud) }
check(copier(home + "/Library/Application Support/Thambi") == nil, "the usual folder is copied by nobody")
check(copier(home + "/Library/Mobile Documents/com~apple~CloudDocs/Thambi") == "iCloud Drive", "iCloud Drive")
check(copier(home + "/Documents/Thambi", inICloud: true) == "iCloud Drive" && copier(home + "/Desktop", inICloud: true) == "iCloud Drive", "Desktop and Documents in iCloud Drive")
check(copier(home + "/Documents/Thambi") == nil, "Documents kept on this Mac")
check(copier(home + "/Library/CloudStorage/OneDrive-Personal/Thambi") == "OneDrive", "OneDrive")
check(copier(home + "/Library/CloudStorage/GoogleDrive-someone@example.test/My Drive/Thambi") == "Google Drive", "the account's address is not shown")
check(copier(home + "/Library/CloudStorage/pCloud/Thambi") == "a cloud service", "a service it has no name for")
check(copier(home + "/Library/CloudStorage") == nil, "the folder above them is not copied")
check(copier(home + "/Dropbox/study/Thambi") == "Dropbox" && copier(home + "/dropbox/Thambi") == "Dropbox", "a folder at home, whatever its capitals")
check(copier(home + "/Dropbox notes/Thambi") == nil && copier(home + "/My Dropbox/Thambi") == nil, "only the whole name counts")
check(copier("/Users/someone/Dropbox/Thambi") == nil, "another student's folder")
check(copier("") == nil && copier("/") == nil && CloudFolder.service(copying: "/a", places: [.init(service: "x", folder: "")]) == nil, "no path, no service")
check(isPlain(CloudFolder.warning(service: "OneDrive")), "the warning is plain")

// MARK: Hearing on this Mac

check(HearingOnDevice.note(macLanguageWorks: true, englishWorks: false, languageName: "Tamil") == nil, "nothing to say when this Mac hears its language")
check(HearingOnDevice.note(macLanguageWorks: false, englishWorks: true, languageName: "Tamil")?.contains("can't hear Tamil by itself yet, so it listens for English") == true, "English instead")
check(HearingOnDevice.note(macLanguageWorks: false, englishWorks: true, languageName: "")?.contains("your language") == true, "a language without a name")
check(HearingOnDevice.note(macLanguageWorks: false, englishWorks: false, languageName: "Tamil") == HearingOnDevice.notSetUp, "nothing can be heard yet")
for text in [HearingOnDevice.title, HearingOnDevice.explanation, HearingOnDevice.notSetUp] { check(isPlain(text), "hearing in plain words") }

// MARK: Reading the source: nobody else opens a connection

let folder = "leanring-buddy"
let files = ((try? FileManager.default.contentsOfDirectory(atPath: folder)) ?? []).filter { $0.hasSuffix(".swift") }.sorted()
check(files.count > 60 && files.contains("NetworkGate.swift"), "the source is there to be read")

/// The code of a file, without its comments: a comment may name anything.
func code(_ file: String) -> String {
    let text = (try? String(contentsOfFile: "\(folder)/\(file)", encoding: .utf8)) ?? ""
    return text.components(separatedBy: "\n").map { line in
        if line.trimmingCharacters(in: .whitespaces).hasPrefix("//") { return "" }
        // "https://" is not a comment.
        return line.range(of: #"(?<![:"])//(?!/)[^"]*$"#, options: .regularExpression).map { String(line[..<$0.lowerBound]) } ?? line
    }.joined(separator: "\n")
}
func finds(_ pattern: String, in text: String) -> Bool { text.range(of: pattern, options: .regularExpression) != nil }
func users(of pattern: String) -> [String] { files.filter { finds(pattern, in: code($0)) } }

let connections = [
    #"\bURLSession\b"#, #"\bNSURLConnection\b"#, #"\bNSURLSession"#, #"webSocketTask\("#, #"\bNW(Connection|Listener|Browser)\b"#, #"\bnw_\w+"#,
    #"\bCF(Stream|Socket|HTTP|Host|URL(Request|Connection))\w*\("#, #"getStreamsToHost"#, #"\bgetaddrinfo\b"#, #"(?<![\w.])socket\("#, #"\bNetService"#,
    #"\bWK\w+"#, #"\bWebView\b"#, #"\bAsyncImage\b"#, #"\bCK(Container|Database|Record)\b"#, #"\bNSUbiquitousKeyValueStore\b"#, #"\bLPMetadataProvider\b"#,
    // Reading "a file" from a web address, and the system's own readers that load what a file links to.
    #"contentsOf: *URL\(string:"#, #"(contentsOf|contentsOfFile): *"https?:"#, #"\.documentType: *\.html"#, #"NSAttributedString\(html"#, #"documentType: *NSAttributedString\.DocumentType\.html"#,
    #"\bAV(Queue)?Player(Item|Layer|Looper)?\("#,
    // Other programs that open connections.
    #""/usr/bin/(curl|nc|ssh|scp|rsync|osascript|python3?|ruby|perl|open)""#, #"/bin/(ba|z)?sh""#,
]
for pattern in connections {
    check(users(of: pattern).filter { $0 != "NetworkGate.swift" } == [], "only the door opens connections (\(pattern)): \(users(of: pattern))")
}
check(finds(connections[0], in: code("NetworkGate.swift")), "the pattern finds what it is for")
check(finds(#"\.documentType: *\.html"#, in: "[.documentType: .html]") && finds(connections[0], in: "let a = URLSession.shared"), "the patterns match what they are for")

// Libraries that open their own: only in the files the list of exceptions names, and each entry is still true.
let libraries = ["ClerkKit": "ClerkKit(UI)?", "Sentry": "Sentry", "MultipeerConnectivity": "MultipeerConnectivity"]
for exception in NetworkDoor.knownExceptions {
    let using = users(of: #"(?m)^\s*(@\w+ )*import (\w+ )?\#(libraries[exception.name] ?? exception.name)\b"#)
    check(using == exception.files.sorted(), "\(exception.name) is used only where the list says: \(using)")
    check(isPlain(exception.reason) && !exception.files.isEmpty, "\(exception.name) has a reason")
}
check(Set(NetworkDoor.knownExceptions.map(\.name)) == Set(libraries.keys), "every exception is looked for")
let otherLibraries = #"(?m)^\s*(@\w+ )*import (WebKit|CloudKit|CFNetwork|NetworkExtension|LinkPresentation|MapKit|GameKit|StoreKit|WeatherKit|MusicKit|Contacts|EventKit|Translation|ImagePlayground)\b"#
check(users(of: otherLibraries) == [], "no other library that goes online: \(users(of: otherLibraries))")
// It could play from the web. Only the recording the student picked is opened with it.
check(users(of: #"\bAVURLAsset\("#) == ["LectureRecorder.swift"], "who opens recordings")
// Watching whether there is a connection opens none.
check(users(of: #"(?m)^\s*import Network$"#) == ["LocalAnswers.swift"] && finds(#"NWPathMonitor"#, in: code("LocalAnswers.swift")), "Network is only used to see whether this Mac is online")

// Apple's speech recognition may work on Apple's servers unless every request says it must not.
let listeners = users(of: #"\bSFSpeech(AudioBuffer|URL)RecognitionRequest\("#)
check(listeners == ["AppleSpeechTranscriptionProvider.swift", "LectureRecorder.swift"], "who asks for speech recognition: \(listeners)")
for file in files {
    let text = code(file)
    let requests = text.components(separatedBy: "SFSpeechAudioBufferRecognitionRequest(").count + text.components(separatedBy: "SFSpeechURLRecognitionRequest(").count - 2
    let kept = text.components(separatedBy: "requiresOnDeviceRecognition = true").count - 1
    let set = text.components(separatedBy: "requiresOnDeviceRecognition =").count - 1
    check(requests == kept && set == kept, "\(file): speech is recognised on this Mac and nowhere else")
}

// The clipboard is read by other apps, and copied to the student's other devices. Each of these
// writes when Copy is pressed. A new one belongs here only if it does too.
let copying = users(of: #"NSPasteboard\.general\.(setString|setData|writeObjects|declareTypes|setPropertyList)"#)
check(copying == ["AskPage.swift", "DrawingPanelController.swift", "MathView.swift", "NotesPage.swift", "NotesPanelController.swift", "OnlineFriendsView.swift"],
      "who writes to the clipboard: \(copying)")

// The settings the door reads have one name each.
for key in ["onlineFriendsEnabled", "studyFriendsEnabled", "crashReportsEnabled", "phoneSyncEnabled", "networkLastUsed"] {
    check(users(of: "\"\(key)\"") == ["NetworkGate.swift"], "\(key) is named in one place: \(users(of: "\"\(key)\""))")
}

print(failures == 0 ? "ALL \(passes) PASSED" : "\(failures) FAILED, \(passes) passed")
exit(failures == 0 ? 0 : 1)
