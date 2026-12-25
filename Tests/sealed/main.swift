// Sealed files on the Mac: the format against files made with CryptoKit alone (Windows is tested with
// the same ones), and what happens to saved files when a file, the key, the Keychain or the disk
// is not as it should be. The key store and the folder are stand-ins, never the real ones.
import CryptoKit
import Foundation

var failures = 0, checks = 0
func check(_ condition: Bool, _ name: String) {
    checks += 1
    if !condition { failures += 1; print("FAIL \(name)") }
}

// MARK: - The format

struct Vectors: Decodable {
    struct Opens: Decodable { let name, key, nonce, text, file: String }
    struct Refused: Decodable { let why, name, key, file: String }
    let opens: [Opens], refused: [Refused], notSealed: [String]
}
let vectors = try! JSONDecoder().decode(Vectors.self, from: Data(contentsOf: URL(fileURLWithPath: "Tests/fixtures/sealed/files.json")))
func bytes(_ base64: String) -> Data { Data(base64Encoded: base64)! }
check(vectors.opens.count == 5 && vectors.refused.count == 11 && vectors.notSealed.count == 5, "all vectors are there")
for one in vectors.opens {
    let key = SymmetricKey(data: bytes(one.key)), plain = Data(one.text.utf8), file = bytes(one.file)
    check((try? SealedFile.open(file, key: key, name: one.name)) == plain, "opens \(one.name)")
    check((try? SealedFile.seal(plain, key: key, name: one.name, nonce: AES.GCM.Nonce(data: bytes(one.nonce)))) == file, "seals \(one.name) byte for byte")
    check(SealedFile.isSealed(file), "is seen as sealed: \(one.name)")
}
for one in vectors.refused {
    check((try? SealedFile.open(bytes(one.file), key: SymmetricKey(data: bytes(one.key)), name: one.name)) == nil, "refuses: \(one.why)")
}
for one in vectors.notSealed { check(!SealedFile.isSealed(bytes(one)), "an open file is not seen as sealed") }
do {
    let key = SymmetricKey(size: .bits256)
    let one = try! SealedFile.seal(Data("a".utf8), key: key, name: "a"), two = try! SealedFile.seal(Data("a".utf8), key: key, name: "a")
    check(one != two && one.count == 8 + 12 + 1 + 16, "every sealing has a nonce of its own")
}

// MARK: - Stand-ins

final class Keys: SealingKeyStore, @unchecked Sendable {
    private let lock = NSLock()
    private var answer: SealingKeyAnswer
    private(set) var added = 0, asked = 0
    /// Runs when a key is added, before it is kept.
    var onAdd: (() -> Void)?
    var refusesNewKeys = false
    init(_ answer: SealingKeyAnswer) { self.answer = answer }
    func look() -> SealingKeyAnswer { lock.withLock { asked += 1; return answer } }
    func add(_ key: Data) {
        onAdd?()
        lock.withLock { added += 1; if answer == .missing, !refusesNewKeys { answer = .found(key) } }
    }
    func set(_ new: SealingKeyAnswer) { lock.withLock { answer = new } }
}

final class Switch: @unchecked Sendable {
    private let lock = NSLock()
    private var value: Bool
    init(_ value: Bool) { self.value = value }
    var isOn: Bool { get { lock.withLock { value } } set { lock.withLock { value = newValue } } }
}

let keyA = Data(repeating: 1, count: 32), keyB = Data(repeating: 2, count: 32)
let fileManager = FileManager.default
let everything = fileManager.temporaryDirectory.appendingPathComponent("thambi-sealed-\(UUID().uuidString)", isDirectory: true)
defer { try? fileManager.removeItem(at: everything) }

/// Two folders of one test, like the real ones.
struct Place {
    let conversations: URL, friends: URL
    let messages: URL
    init(_ name: String) {
        let root = everything.appendingPathComponent(name, isDirectory: true)
        conversations = root.appendingPathComponent("Conversations", isDirectory: true)
        friends = root.appendingPathComponent("Friends", isDirectory: true)
        messages = friends.appendingPathComponent("messages.json")
        for folder in [conversations, friends] { try! fileManager.createDirectory(at: folder, withIntermediateDirectories: true) }
    }
    func files(_ keys: Keys, pause: TimeInterval = 0, disk: Switch? = nil) -> SealedFiles {
        let places = [
            SealedFiles.Place(folder: conversations) { name in name.hasSuffix(".json") ? UUID(uuidString: String(name.dropLast(5))).map { "\($0.uuidString).json" } : nil },
            SealedFiles.Place(folder: friends) { ["messages.json", "friends.json"].contains($0) ? $0 : nil },
        ]
        return SealedFiles(places: places, keys: keys, pause: pause) { file, data in disk?.isOn == false ? false : SealedFiles.replaceOnDisk(file, with: data) }
    }
    func conversation(_ id: UUID = UUID()) -> URL { conversations.appendingPathComponent("\(id.uuidString).json") }
    func names(_ folder: URL) -> [String] { ((try? fileManager.contentsOfDirectory(atPath: folder.path)) ?? []).sorted() }
}
func put(_ value: [String], at file: URL, sealedWith key: Data? = nil, name: String? = nil) {
    var data = try! JSONEncoder().encode(value)
    if let key { data = try! SealedFile.seal(data, key: SymmetricKey(data: key), name: name ?? file.lastPathComponent) }
    try! data.write(to: file)
}
func onDisk(_ file: URL) -> Data? { try? Data(contentsOf: file) }
func holds(_ file: URL, _ value: [String], key: Data) -> Bool {
    guard let data = onDisk(file), let plain = try? SealedFile.open(data, key: SymmetricKey(data: key), name: file.lastPathComponent) else { return false }
    return (try? JSONDecoder().decode([String].self, from: plain)) == value
}
func said(_ loaded: SealedFiles.Loaded<[String]>) -> String {
    switch loaded {
    case .value(let value): return value.joined(separator: ",")
    case .missing: return "missing"
    case .setAside: return "set aside"
    case .notNow: return "not now"
    }
}
func load(_ files: SealedFiles, _ file: URL) -> String { said(files.load([String].self, from: file)) }

// MARK: - Everyday

do {
    let place = Place("everyday"), keys = Keys(.missing), files = place.files(keys)
    check(load(files, place.messages) == "missing" && keys.asked == 0, "no file: the key is not even asked for")
    let heard = Switch(false)
    files.save(["வணக்கம்", "secret words"], to: place.messages) { heard.isOn = $0 }
    files.finish()
    check(heard.isOn && keys.added == 1, "the first save makes a key and says it is saved")
    let data = onDisk(place.messages)!
    check(SealedFile.isSealed(data) && data.range(of: Data("secret words".utf8)) == nil, "no word can be read on the disk")
    let mode = (try? fileManager.attributesOfItem(atPath: place.messages.path)[.posixPermissions]) as? Int
    check(mode == 0o600, "only this macOS user can read the file")
    check(place.names(place.friends) == ["messages.json"], "nothing else is left in the folder")
    check(load(place.files(keys), place.messages) == "வணக்கம்,secret words", "the next launch opens it")
    files.save(["1"], to: place.messages); files.save(["2"], to: place.messages); files.save(["3"], to: place.messages)
    check(load(files, place.messages) == "3" && keys.added == 1, "saves keep their order, with one key")
}

// MARK: - Old, open files

do {
    let place = Place("old"), keys = Keys(.missing), files = place.files(keys)
    put(["old"], at: place.messages)
    check(load(files, place.messages) == "old" && !SealedFile.isSealed(onDisk(place.messages)!) && keys.asked == 0, "an open file is read as it is")
    files.save(["old", "new"], to: place.messages)
    files.finish()
    check(!SealedFile.isSealed(Data()) && SealedFile.isSealed(onDisk(place.messages)!) && load(files, place.messages) == "old,new", "its next save seals it")
}
/// Waits until the queue has done everything the launch queued, one file after another.
func waitForSealing(_ files: SealedFiles) { for _ in 0..<50 { files.finish() } }
do {
    let place = Place("launch"), keys = Keys(.missing), files = place.files(keys)
    let conversations = (0..<20).map { _ in place.conversation() }
    for (index, file) in conversations.enumerated() { put(["\(index)"], at: file) }
    put(["friend"], at: place.messages)
    put(["me"], at: place.friends.appendingPathComponent("profile.json"))
    put(["copy"], at: place.conversations.appendingPathComponent("\(UUID().uuidString) copy.json"))
    let broken = place.conversation(), brokenData = Data(#"["half"#.utf8)
    try! brokenData.write(to: broken)
    let leftover = place.conversations.appendingPathComponent("x.json.tmp"), justNow = place.conversations.appendingPathComponent("y.json.tmp")
    try! Data("half".utf8).write(to: leftover); try! Data("half".utf8).write(to: justNow)
    try! fileManager.setAttributes([.modificationDate: Date().addingTimeInterval(-7200)], ofItemAtPath: leftover.path)
    files.sealOldFiles()
    waitForSealing(files)
    check(conversations.enumerated().allSatisfy { holds($1, ["\($0)"], key: { if case .found(let key) = keys.look() { return key }; return keyA }()) }, "launch seals every old conversation")
    check(SealedFile.isSealed(onDisk(place.messages)!), "and the friends' messages")
    check(!SealedFile.isSealed(onDisk(place.friends.appendingPathComponent("profile.json"))!), "a file that is not on the list stays as it is")
    check(place.names(place.conversations).contains { $0.hasSuffix(" copy.json") }, "a file Thambi did not write stays")
    check(onDisk(broken) == brokenData, "a damaged open file is left for the page that loads it")
    check(!fileManager.fileExists(atPath: leftover.path) && fileManager.fileExists(atPath: justNow.path), "half a file from an earlier crash is cleared away, a fresh one is not")
    let first = onDisk(conversations[0])
    files.sealOldFiles(); waitForSealing(files)
    check(onDisk(conversations[0]) == first, "a second launch changes nothing")
    check(files.loadAll([String].self, in: place.conversations).values.count == 20, "all of them open again")
    check(place.names(place.conversations).contains { $0.hasPrefix(broken.lastPathComponent + ".corrupt-") } && files.setAsideNames(in: place.conversations).count == 1, "loading moves the damaged one aside")
}
do {
    // The disk is full, or the Keychain locked, in the middle.
    let place = Place("launch-full"), disk = Switch(false), files = place.files(Keys(.found(keyA)), disk: disk)
    let file = place.conversation()
    put(["still here"], at: file)
    let before = onDisk(file)
    files.sealOldFiles(); waitForSealing(files)
    check(onDisk(file) == before, "a full disk leaves the old file as it was")
    disk.isOn = true
    files.sealOldFiles(); waitForSealing(files)
    check(holds(file, ["still here"], key: keyA), "and the next launch seals it")
    let locked = Place("launch-locked"), lockedFile = locked.conversation()
    put(["open"], at: lockedFile)
    let lockedFiles = locked.files(Keys(.unavailable))
    lockedFiles.sealOldFiles(); waitForSealing(lockedFiles)
    check(load(lockedFiles, lockedFile) == "open" && locked.names(locked.conversations) == [lockedFile.lastPathComponent], "a locked Keychain leaves it open and readable")
}

// MARK: - Files that can't be opened

do {
    let place = Place("damaged"), files = place.files(Keys(.found(keyA)))
    put(["words"], at: place.messages, sealedWith: keyA)
    var data = onDisk(place.messages)!
    data[25] ^= 1
    try! data.write(to: place.messages)
    check(load(files, place.messages) == "set aside", "a damaged file is moved aside")
    let names = place.names(place.friends)
    check(names.count == 1 && names[0].hasPrefix("messages.json.corrupt-") && onDisk(place.friends.appendingPathComponent(names[0])) == data, "and kept as it was")
    files.save(["new"], to: place.messages); files.finish()
    check(load(files, place.messages) == "new" && place.names(place.friends).count == 2, "the next save goes next to it")
}
do {
    let place = Place("swapped"), files = place.files(Keys(.found(keyA)))
    let one = place.conversation(), two = place.conversation()
    put(["one"], at: one, sealedWith: keyA); put(["two"], at: two, sealedWith: keyA)
    try! fileManager.removeItem(at: one); try! fileManager.copyItem(at: two, to: one)
    let found = files.loadAll([String].self, in: place.conversations)
    check(found.values == [["two"]] && found.isWhole && files.setAsideNames(in: place.conversations).count == 1, "a file under another file's name is moved aside")
}
do {
    let place = Place("unread"), files = place.files(Keys(.found(keyA)))
    put(["words"], at: place.messages, sealedWith: keyB)
    files.save(["new"], to: place.messages); files.finish()
    check(holds(place.messages, ["new"], key: keyA) && place.names(place.friends).count == 2, "also a save that never read the file first moves it aside, never over it")
}

// MARK: - The key

do {
    let place = Place("key-gone"), keys = Keys(.missing), files = place.files(keys)
    let one = place.conversation(), two = place.conversation(), open = place.conversation()
    put(["one"], at: one, sealedWith: keyA); put(["two"], at: two, sealedWith: keyA); put(["open"], at: open)
    put(["friend"], at: place.messages, sealedWith: keyA)
    var sealedLeft = -1
    keys.onAdd = { sealedLeft = [one, two, place.messages].filter { fileManager.fileExists(atPath: $0.path) }.count }
    check(load(files, one) == "set aside" && keys.added == 0, "the key is gone: a sealed file is moved aside, and reading makes no key")
    files.save(["new"], to: place.conversation()); files.finish()
    check(keys.added == 1 && sealedLeft == 0, "a new key is made only when no sealed file is left in any folder")
    check(files.setAsideNames(in: place.conversations).count == 2 && files.setAsideNames(in: place.friends).count == 1, "all of them are kept")
    check(load(files, open) == "open", "an open file needs no key and stays")
}
do {
    let place = Place("locked"), keys = Keys(.unavailable), files = place.files(keys)
    let old = place.conversation(), new = place.conversation()
    put(["old"], at: old, sealedWith: keyA)
    let before = onDisk(old)
    check(load(files, old) == "not now" && !files.loadAll([String].self, in: place.conversations).isWhole, "the Keychain can't be asked: not now")
    let heard = Switch(true)
    files.save(["new"], to: new) { heard.isOn = $0 }
    files.save(["over it"], to: old)
    files.finish()
    check(!heard.isOn && keys.added == 0 && onDisk(old) == before && place.names(place.conversations) == [old.lastPathComponent], "nothing is written, nothing is moved, no key is made")
    check(load(files, new) == "new", "the new one is kept in memory")
    keys.set(.found(keyA))
    files.save(["other"], to: place.messages)
    files.finish()
    check(holds(new, ["new"], key: keyA) && holds(place.messages, ["other"], key: keyA), "the next save, of any file, takes it along")
}
do {
    let place = Place("asks-seldom"), keys = Keys(.unavailable), files = place.files(keys, pause: 60)
    for _ in 0..<30 { put(["old"], at: place.conversation(), sealedWith: keyA) }
    _ = files.loadAll([String].self, in: place.conversations)
    check(keys.asked == 1, "thirty files are one question to a Keychain that says no")
    files.save(["new"], to: place.messages)
    keys.set(.found(keyA))
    files.finish()
    check(holds(place.messages, ["new"], key: keyA), "quitting asks once more, whatever the pause")
}
do {
    let place = Place("two-copies"), keys = Keys(.missing), files = place.files(keys)
    // Another copy of Thambi makes its key between the question and the answer.
    keys.onAdd = { keys.set(.found(keyB)) }
    files.save(["mine"], to: place.messages); files.finish()
    check(holds(place.messages, ["mine"], key: keyB), "the key that is in the Keychain is used, not the one that was not kept")
    let refusing = Keys(.missing), other = Place("refuses"), otherFiles = other.files(refusing)
    refusing.refusesNewKeys = true
    otherFiles.save(["mine"], to: other.messages); otherFiles.finish()
    check(other.names(other.friends).isEmpty && load(otherFiles, other.messages) == "mine", "a key the Keychain did not keep seals nothing")
}
do {
    let place = Place("removed"), keys = Keys(.found(keyA)), files = place.files(keys)
    files.save(["1"], to: place.messages); files.finish()
    keys.set(.missing)   // someone deleted it by hand while Thambi runs
    files.save(["2"], to: place.messages); files.finish()
    check(keys.look() == .found(keyA) && holds(place.messages, ["2"], key: keyA), "a key that vanished is put back before anything is sealed with it")
    keys.set(.unavailable)
    files.save(["3"], to: place.messages); files.finish()
    check(holds(place.messages, ["3"], key: keyA), "a Keychain that locks later doesn't stop saving")
    let broken = Keys(.found(Data([1, 2, 3]))), brokenPlace = Place("short-key"), brokenFiles = brokenPlace.files(broken)
    put(["old"], at: brokenPlace.messages, sealedWith: keyA)
    check(load(brokenFiles, brokenPlace.messages) == "not now", "an answer that is not a key moves nothing")
}

// MARK: - The disk

do {
    let place = Place("full"), disk = Switch(true), files = place.files(Keys(.found(keyA)), disk: disk)
    files.save(["1"], to: place.messages); files.finish()
    disk.isOn = false
    let heard = Switch(true)
    files.save(["2"], to: place.messages) { heard.isOn = $0 }; files.finish()
    check(!heard.isOn && holds(place.messages, ["1"], key: keyA) && load(files, place.messages) == "2", "a full disk keeps the old file, and the new words in memory")
    disk.isOn = true
    files.finish()
    check(holds(place.messages, ["2"], key: keyA), "they are written when there is room")
}
do {
    let place = Place("cut-off"), files = place.files(Keys(.found(keyA)))
    put(["whole"], at: place.messages, sealedWith: keyA)
    // The power went out while the replacement was being written.
    try! Data("THAMBI1\nhalf".utf8).write(to: place.messages.appendingPathExtension("tmp"))
    check(load(files, place.messages) == "whole", "half a replacement changes nothing")
    files.save(["next"], to: place.messages); files.finish()
    check(load(files, place.messages) == "next" && place.names(place.friends) == ["messages.json"], "and is gone after the next save")
    // The folder can't be written to.
    try! fileManager.setAttributes([.posixPermissions: 0o500], ofItemAtPath: place.friends.path)
    check(!SealedFiles.replaceOnDisk(place.messages, with: Data("x".utf8)), "a refused write says so")
    try! fileManager.setAttributes([.posixPermissions: 0o700], ofItemAtPath: place.friends.path)
    check(holds(place.messages, ["next"], key: keyA), "and leaves the file")
}
do {
    let place = Place("unreadable"), files = place.files(Keys(.found(keyA)))
    put(["words"], at: place.messages, sealedWith: keyA)
    try! fileManager.setAttributes([.posixPermissions: 0], ofItemAtPath: place.messages.path)
    check(load(files, place.messages) == "set aside" && place.names(place.friends).count == 1, "a file the disk won't give is moved aside too")
}
let isSavedChecked = DispatchSemaphore(value: 0)
Task.detached {
    let place = Place("is-saved"), disk = Switch(false), files = place.files(Keys(.found(keyA)), disk: disk)
    files.save(["1"], to: place.messages)
    let before = await files.isSaved(place.messages)
    disk.isOn = true
    let after = await files.isSaved(place.messages)
    DispatchQueue.main.async { check(!before && after, "a message counts as saved only when it is on the disk"); isSavedChecked.signal() }
}
while isSavedChecked.wait(timeout: .now()) == .timedOut { RunLoop.main.run(until: Date().addingTimeInterval(0.01)) }

// MARK: - Deleting and erasing

do {
    let place = Place("delete"), files = place.files(Keys(.found(keyA)))
    let one = place.conversation(), two = place.conversation(), damaged = place.conversation()
    for file in [one, two] { files.save(["x"], to: file) }
    put(["x"], at: damaged, sealedWith: keyB)
    put(["not Thambi's"], at: place.conversations.appendingPathComponent("mine.json"))
    _ = load(files, damaged)
    files.delete(one); files.finish()
    check(place.names(place.conversations).count == 3 && !fileManager.fileExists(atPath: one.path), "deletes one")
    files.deleteAll(in: place.conversations); files.finish()
    check(place.names(place.conversations) == ["mine.json"], "deletes all of Thambi's, also what could not be opened, and nothing else")
    let locked = Place("delete-locked"), keys = Keys(.unavailable), lockedFiles = locked.files(keys)
    lockedFiles.save(["x"], to: locked.messages); lockedFiles.delete(locked.messages)
    keys.set(.found(keyA)); lockedFiles.finish()
    check(locked.names(locked.friends).isEmpty, "what was deleted while it waited is not written later")
}
do {
    let place = Place("erase"), keys = Keys(.missing), files = place.files(keys)
    files.save(["1"], to: place.messages); files.finish()
    files.close()
    keys.set(.missing)
    for folder in [place.conversations, place.friends] { try! fileManager.removeItem(at: folder) }
    files.save(["late"], to: place.conversation()); files.save(["late"], to: place.messages)
    files.sealOldFiles(); waitForSealing(files)
    check(keys.look() == .missing && keys.added == 1, "after Erase a late save makes no key")
    check(!fileManager.fileExists(atPath: place.conversations.path) && !fileManager.fileExists(atPath: place.friends.path), "and writes no file")
    let unwritten = Place("erase-waiting"), lockedKeys = Keys(.unavailable), waiting = unwritten.files(lockedKeys)
    waiting.save(["waits"], to: unwritten.messages)
    waiting.close(); lockedKeys.set(.found(keyA)); waiting.finish()
    check(unwritten.names(unwritten.friends).isEmpty, "nor does a save that was still waiting")
}

// MARK: - What the Ask page says

func notice(_ canSave: Bool, _ canOpen: Bool, _ setAside: [String], _ dismissed: [String]) -> KeptConversationsNotice? { .choose(canSave: canSave, canOpen: canOpen, setAside: setAside, dismissed: dismissed) }
check(notice(true, true, [], []) == nil && notice(true, true, ["a"], ["a", "b"]) == nil, "nothing to say, or said before")
check(notice(true, true, ["a", "b"], ["a"]) == .setAside && KeptConversationsNotice.setAside.words == "Some saved conversations could not be opened. They were kept in Thambi's folder.", "a new one is said once")
check(notice(false, false, ["a"], []) == .notSaved && notice(true, false, ["a"], []) == .notOpenNow, "the most pressing first")
check(KeptConversationsNotice.setAside.canBeDismissed && !KeptConversationsNotice.notSaved.canBeDismissed && !KeptConversationsNotice.notOpenNow.canBeDismissed, "only the finished one can be put away")

// MARK: - The rest of the app keeps to it

func source(_ name: String) -> String { (try? String(contentsOfFile: "leanring-buddy/\(name).swift", encoding: .utf8)) ?? "" }
let erase = source("ScreenPrivacy")
if let leaves = erase.range(of: "leaveAndForget()"), let closes = erase.range(of: "SealedFiles.app.close()"), let deletes = erase.range(of: "ThambiKeychain.delete(key)"), let removes = erase.range(of: "removeItem(at: folder)") {
    check(leaves.lowerBound < closes.lowerBound && closes.lowerBound < deletes.lowerBound && deletes.lowerBound < removes.lowerBound, "Erase closes the sealed files before the key and the folders go")
} else { check(false, "Erase closes the sealed files") }
for (store, names) in [("StudyConversations", [String]()), ("OnlineChatStore", ["online-messages.json", "online-read.json", "online-checked.json", "online-seen.json"]), ("StudySocialStore", ["friends.json", "messages.json"])] {
    let text = source(store), key = source("ConversationKey")
    check(text.contains("SealedFiles.app.save(") && !text.contains("ThambiFiles.load([") && !text.contains("ThambiFiles.write(value"), "\(store) saves sealed")
    for name in names { check(text.contains("\"\(name)\"") && key.contains("\"\(name)\""), "\(name) is on the list that launch seals") }
}
for name in (try? fileManager.contentsOfDirectory(atPath: "leanring-buddy")) ?? [] where name.hasSuffix(".swift") {
    let text = (try? String(contentsOfFile: "leanring-buddy/\(name)", encoding: .utf8)) ?? ""
    if text.contains("addConversationKey") { check(["ThambiKeychain.swift", "ConversationKey.swift"].contains(name), "only one place makes the conversation key") }
}

print(failures == 0 ? "All \(checks) sealed file checks passed." : "\(failures) of \(checks) failed.")
exit(failures == 0 ? 0 : 1)
