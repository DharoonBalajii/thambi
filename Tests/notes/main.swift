import AppKit
import SwiftUI

// The note list of StudyLibraryStore.swift, with the real store and real files in a folder that is
// deleted at the end. A note must be in the list as soon as its file is written, once, also when
// Thambi quits the next moment: the phone is told about notes, and the student looks for them there.
// Each "launch" is a new store on the same folder.

var failures = 0, passes = 0
func check(_ ok: Bool, _ name: String) { if ok { passes += 1 } else { failures += 1; print("FAIL:", name) } }

/// Stands in for the AI, which reads pages only when the student asks.
@MainActor enum StudyAI {
    struct NotHere: Error {}
    static func complete(system: String, document: String?, prompt: String, images: [(data: Data, label: String)] = [], maximumOutputTokens: Int = 0) async throws -> (text: String, rupees: Double) { throw NotHere() }
    static func friendlyError(_ error: Error) -> String { "" }
}

let files = FileManager.default
// By its real path, which is how the files of a folder are listed.
let temporary = files.temporaryDirectory.path.hasPrefix("/var/") ? "/private" + files.temporaryDirectory.path : files.temporaryDirectory.path
let base = URL(fileURLWithPath: temporary).appendingPathComponent("thambi-notes-\(UUID().uuidString)", isDirectory: true)
// Only for this process: registered defaults are never written.
UserDefaults.standard.register(defaults: ["ThambiDebugLibraryDirectory": base.path])
let folder = StudyLibraryStore.notesDirectory, trash = base.appendingPathComponent("Trash", isDirectory: true)
precondition(folder.path.hasPrefix(temporary), "never the student's own notes")
try! files.createDirectory(at: trash, withIntermediateDirectories: true)

@MainActor func launch() -> StudyLibraryStore {
    let store = StudyLibraryStore()
    store.moveToTrash = { try files.moveItem(at: $0, to: trash.appendingPathComponent($0.lastPathComponent)) }
    return store
}
@MainActor func settle(_ store: StudyLibraryStore) async {
    await store.waitUntilLoaded()
    // Apple's text recognition can take most of a minute the first time a program asks for it.
    let end = Date().addingTimeInterval(120)
    while store.importItems.contains(where: { $0.status == .reading }), Date() < end { try? await Task.sleep(nanoseconds: 10_000_000) }
}
func onDisk() -> [StudyMaterial] {
    ThambiFiles.waitForWrites()
    return ThambiFiles.read([StudyMaterial].self, from: StudyLibraryStore.libraryDirectory.appendingPathComponent("materials.json")) ?? []
}
func names() -> [String] { ((try? files.contentsOfDirectory(atPath: folder.path)) ?? []).filter { $0.hasSuffix(".md") }.sorted() }
func text(_ url: URL?) -> String? { url.flatMap { try? String(contentsOf: $0, encoding: .utf8) } }

// MARK: Listed at once

var store = launch()
await store.waitUntilLoaded()
let cells = store.saveNote(title: "Cells", markdown: "# Cells\n\nSmall rooms")!
check(store.notes.map(\.title) == ["Cells"] && onDisk().map(\.title) == ["Cells"], "a new note is listed and saved before anything has read it")
store = launch()
await settle(store)
check(store.notes.map(\.title) == ["Cells"], "it is there after quitting the next moment")
let id = store.notes[0].id

let walls = store.saveNote(title: "Cell walls", markdown: "# Cell walls\n\nSmall rooms", replacing: cells.path, seen: "# Cells\n\nSmall rooms")!
check(names() == ["Cell walls.md"] && store.notes.map(\.id) == [id] && onDisk().map(\.sourcePath) == [walls.path], "a renamed note keeps its entry, with the new name on the disk")
store = launch()
await settle(store)
check(store.notes.map(\.title) == ["Cell walls"] && store.notes[0].id == id && store.notes[0].passageCount == 1, "also after quitting the next moment, and its text is found")
_ = store.saveNote(title: "Untitled note", markdown: "# Untitled note\n\n")
await settle(store)
check(store.notes.count == 2 && store.importItems.isEmpty, "a note with nothing in it yet is a note")

// A file without an entry, as an older Thambi left them.
try! Data("# Lost\n\nFound again".utf8).write(to: folder.appendingPathComponent("Lost.md"))
try! Data("x".utf8).write(to: folder.appendingPathComponent("picture.png"))
try! files.createSymbolicLink(at: folder.appendingPathComponent("Link.md"), withDestinationURL: base.appendingPathComponent("Library/materials.json"))
store = launch()
await settle(store)
check(Set(store.notes.map(\.title)) == ["Cell walls", "Untitled note", "Lost"], "a note without an entry gets one, a picture and a link do not")
check(Set(onDisk().map(\.title)) == ["Cell walls", "Untitled note", "Lost"], "and it is saved")
try! files.removeItem(at: folder.appendingPathComponent("Link.md"))

_ = store.saveNote(title: "Cell walls", markdown: "# Cell walls\n\nSmall rooms with cellulose", replacing: walls.path)
store = launch()
await settle(store)
check(store.passages(materialID: id).map(\.passage.text).joined().contains("cellulose"), "a note changed just before quitting is read at the next launch")
_ = store.saveNote(title: "Cell walls", markdown: "# Cell walls\n\nSmall rooms", replacing: walls.path)

// MARK: One entry for one file

let imports = base.appendingPathComponent("Books", isDirectory: true)
try! files.createDirectory(at: imports, withIntermediateDirectories: true)
for number in 0..<12 { try! Data(String(repeating: "Chapter \(number) of the book. ", count: 400).utf8).write(to: imports.appendingPathComponent("Book \(number).txt")) }
store.add([imports], subject: "DSA")
var path: String?
for round in 1...4 { path = store.saveNote(title: "During", markdown: "# During\n\nround \(round)", replacing: path)!.path }
check(store.notes.count { $0.title == "During" } == 1, "saved four times during an import, listed once")
store.add([imports.appendingPathComponent("Book 3.txt")], subject: "DSA")
await settle(store)
check(store.materials.count == 16 && Set(store.materials.map(\.sourcePath)).count == 16, "after the import too, and a book added twice is one book")
check(store.passages(materialID: store.notes.first { $0.title == "During" }!.id).map(\.passage.text).joined().contains("round 4"), "and what counts is the last text")

// An older list with two entries for one file.
var doubled = onDisk()
var twin = doubled.first { $0.title == "Lost" }!
twin.id = UUID()
doubled.append(twin)
ThambiFiles.write(doubled, to: StudyLibraryStore.libraryDirectory.appendingPathComponent("materials.json"))
store = launch()
await settle(store)
check(store.materials.count == 16 && onDisk().count == 16, "a file that was listed twice is listed once")

// MARK: Deleting

let lost = store.notes.first { $0.title == "Lost" }!
check(store.remove(lost) && !names().contains("Lost.md") && files.fileExists(atPath: trash.appendingPathComponent("Lost.md").path), "a deleted note goes to the Trash")
store.moveToTrash = { _ in throw CocoaError(.fileWriteNoPermission) }
let during = store.notes.first { $0.title == "During" }!
check(!store.remove(during) && names().contains("During.md") && store.notes.contains { $0.id == during.id }, "one that can't be moved there is still there, and still listed")
store.moveToTrash = { try files.moveItem(at: $0, to: trash.appendingPathComponent($0.lastPathComponent)) }
let book = store.materials.first { $0.title == "Book 1" }!
check(store.remove(book) && files.fileExists(atPath: book.sourcePath), "a book leaves the list, and its file is not touched")
_ = store.saveNote(title: "Short life", markdown: "# Short life\n\nx")
store.remove(store.notes.first { $0.title == "Short life" }!)
await settle(store)
check(!store.notes.contains { $0.title == "Short life" } && !onDisk().contains { $0.title == "Short life" }, "a note deleted while it is read does not come back")

// MARK: A disk that refuses

let wallsNote = store.notes.first { $0.title == "Cell walls" }!, before = names()
try! files.setAttributes([.posixPermissions: 0o500], ofItemAtPath: folder.path)
check(store.saveNote(title: "Cell walls", markdown: "# Cell walls\n\nnew", replacing: wallsNote.sourcePath) == nil, "a note that can't be written says so")
check(store.saveNote(title: "Another name", markdown: "# Another name\n\nnew", replacing: wallsNote.sourcePath) == nil, "also under a new name")
try! files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
check(names() == before && text(URL(fileURLWithPath: wallsNote.sourcePath)) == "# Cell walls\n\nSmall rooms" && store.notes.contains(wallsNote), "and the note that was there is still there, in the list too")

// The page was left, or the window closed, while the note could not be written.
store.unsavedNote = .init(path: wallsNote.sourcePath, title: "Cell walls", text: "kept", seen: "# Cell walls\n\nSmall rooms")
try! files.setAttributes([.posixPermissions: 0o500], ofItemAtPath: folder.path)
store.saveUnsavedNote()
check(store.unsavedNote != nil, "what could not be written is still held")
try! files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
store.saveUnsavedNote()
check(store.unsavedNote == nil && text(URL(fileURLWithPath: wallsNote.sourcePath)) == "# Cell walls\n\nkept" && names() == before, "and written before quitting, in its own file")
_ = store.saveNote(title: "Cell walls", markdown: "# Cell walls\n\nSmall rooms", replacing: wallsNote.sourcePath)

// MARK: A window that closes with something typed in it

@MainActor func holdsTyping(_ view: some View) -> Bool {
    let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 400, height: 300), styleMask: [.titled], backing: .buffered, defer: true)
    window.isReleasedWhenClosed = false
    window.contentView = NSHostingView(rootView: ScrollView { view })
    window.contentView?.layoutSubtreeIfNeeded()
    RunLoop.main.run(until: Date().addingTimeInterval(0.05))
    return WindowTyping.isIn(window.contentView)
}
check(holdsTyping(TextField("Subject", text: .constant("DBMS")).textFieldStyle(.plain)) && holdsTyping(TextField("Message", text: .constant("Hi"), axis: .vertical)) && holdsTyping(TextEditor(text: .constant("Unit 1")).frame(height: 90)), "a filled field keeps the window")
check(!holdsTyping(VStack { TextField("Subject", text: .constant("")); TextEditor(text: .constant("")).frame(height: 90); Text("Words").textSelection(.enabled); Button("Save") {} }), "empty fields and plain text do not")

// MARK: Names

var renamed = store.saveNote(title: "cell walls", markdown: "# cell walls\n\nSmall rooms", replacing: wallsNote.sourcePath)!
check(names().contains("cell walls.md") && !names().contains { $0.hasPrefix("Cell walls") } && text(renamed) == "# cell walls\n\nSmall rooms", "only the capitals change")
_ = store.saveNote(title: "Heaps", markdown: "# Heaps\n\nother")
renamed = store.saveNote(title: "Heaps", markdown: "# Heaps\n\nmine", replacing: renamed.path)!
let again = store.saveNote(title: "Heaps", markdown: "# Heaps\n\nmine too", replacing: renamed.path)!
check(renamed.lastPathComponent == "Heaps 2.md" && again == renamed && text(folder.appendingPathComponent("Heaps.md")) == "# Heaps\n\nother", "a name that is taken gets a number, and keeps it")
await settle(store)
check(store.notes.first { $0.sourcePath == again.path }?.id == wallsNote.id, "it is still the same note")

// MARK: Changed by the phone while the student was writing

try! Data("mine from the phone".utf8).write(to: again)
_ = store.saveNote(title: "Heaps", markdown: "# Heaps\n\nmine from here", replacing: again.path, seen: "# Heaps\n\nmine too")
check(text(again) == "# Heaps\n\nmine from here" && names().contains("Heaps 2 (copy).md") && text(folder.appendingPathComponent("Heaps 2 (copy).md"))?.contains("mine from the phone") == true, "both versions are kept")
check(store.notes.contains { $0.title == "Heaps 2 (copy)" }, "and listed")
let count = names().count
_ = store.saveNote(title: "Heaps", markdown: "# Heaps\n\nlater", replacing: again.path, seen: "# Heaps\n\nmine from here")
check(names().count == count, "no copy when nobody else wrote in it")

// Another app saved the note in another encoding: the page can't show all its letters.
let latin = Data("# R\u{e9}sum\u{e9}\n\nCaf\u{e9}".unicodeScalars.map { UInt8($0.value) })
let odd = store.saveNote(title: "Odd", markdown: "# Odd\n\nx")!
try! latin.write(to: odd)
let oddNote = store.notes.first { $0.sourcePath == odd.path }!
_ = store.saveNote(title: "Odd", markdown: "# Odd\n\nedited", replacing: odd.path, seen: store.noteText(for: oddNote))
let oddCopy = folder.appendingPathComponent("Odd (copy).md")
check(text(odd) == "# Odd\n\nedited" && (try? Data(contentsOf: oddCopy)) == latin && store.notes.contains { $0.sourcePath == oddCopy.path }, "a note in another encoding is kept as it was beside the edited one")
try! files.setAttributes([.posixPermissions: 0o000], ofItemAtPath: odd.path)
check(store.saveNote(title: "Odd", markdown: "# Odd\n\nover", replacing: odd.path, seen: "") == nil, "a note that can't be opened is not written over")
try! files.setAttributes([.posixPermissions: 0o600], ofItemAtPath: odd.path)
check(text(odd) == "# Odd\n\nedited", "and is still there")
await settle(store)
for title in ["Odd", "Odd (copy)"] { store.remove(store.notes.first { $0.title == title }!) }

let edited = store.notes.first { $0.sourcePath == again.path }!
store.move(edited, toSubject: "DSA")
let phone = folder.appendingPathComponent("Heaps from the phone.md")
try! files.moveItem(at: again, to: phone)
try! files.removeItem(at: folder.appendingPathComponent("Heaps.md"))
let changes = store.noteChangesBySync
store.notesChangedBySync(written: [(phone, again)], removed: [folder.appendingPathComponent("Heaps.md")])
await settle(store)
let moved = store.notes.first { $0.id == edited.id }
check(moved?.title == "Heaps from the phone" && moved?.subject == "DSA" && moved?.sourcePath == phone.path && !store.notes.contains { $0.title == "Heaps" }, "a note renamed by the phone keeps its entry and its subject, a deleted one leaves the list")
check(store.noteChangesBySync == changes + 1 && Set(onDisk().map(\.sourcePath)) == Set(store.materials.map(\.sourcePath)), "the page hears of it, and the list is saved")

// MARK: A saved marked screen

let drawing = CGContext(data: nil, width: 300, height: 200, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
let picture = store.savePicture(NSBitmapImageRep(cgImage: drawing.makeImage()!).representation(using: .png, properties: [:])!, title: "Marked screen")!
await settle(store)
let saved = store.materials.first { $0.sourcePath == picture.path }
check(saved?.kind == .image && !store.notes.contains { $0.sourcePath == picture.path }, "a saved marked screen is a picture, not a note, so it is not sent to the phone")
if let saved {
    check(store.remove(saved) && files.fileExists(atPath: trash.appendingPathComponent("Marked screen.png").path) && !files.fileExists(atPath: picture.path), "and goes to the Trash like a note")
}

// MARK: Before the list was read

let all = onDisk().count
store = launch()
store.loadIfNeeded()
_ = store.saveNote(title: "Early", markdown: "# Early\n\nx")
check(onDisk().count == all, "a note saved in the first moment does not replace the list")
await settle(store)
check(store.materials.count == all + 1 && onDisk().count == all + 1 && store.notes.contains { $0.title == "Early" }, "it is added to it")

// A file that is taken in and waited for.
let scan = base.appendingPathComponent("scan.txt")
try! Data("A scanned page about trees and heaps in memory.".utf8).write(to: scan)
let taken = await store.take(scan, subject: "DSA"), refused = await store.take(base.appendingPathComponent("nothing.pdf"), subject: "DSA")
check(taken && store.materials.contains { $0.sourcePath == scan.path } && !refused, "a file is in the library once it is said to be")

// MARK: What a reading leaves on the disk

func passageFiles() -> Set<String> {
    ThambiFiles.waitForWrites()
    return Set((try? files.contentsOfDirectory(atPath: StudyLibraryStore.libraryDirectory.appendingPathComponent("passages").path)) ?? [])
}
await settle(store)
check(passageFiles() == Set(store.materials.map { "\($0.id.uuidString).json" }), "one file of text for each entry, also for what was removed or saved again while it was read")
// Removed while it is being read. The reading ends later.
let long = base.appendingPathComponent("Long.txt")
try! Data(String(repeating: "Heaps and trees in memory. ", count: 40_000).utf8).write(to: long)
store.add([long], subject: "DSA")
try? await Task.sleep(nanoseconds: 60_000_000)
let longNote = store.saveNote(title: "Long note", markdown: "# Long note\n\n" + String(repeating: "Heaps and trees in memory. ", count: 40_000))!
try? await Task.sleep(nanoseconds: 60_000_000)
store.remove(store.notes.first { $0.sourcePath == longNote.path }!)
await settle(store)
check(passageFiles() == Set(store.materials.map { "\($0.id.uuidString).json" }) && store.materials.contains { $0.sourcePath == long.path }, "the text of a note deleted while it was read does not stay")

// "Erase everything" while a file is being read.
let later = store.saveNote(title: "Later", markdown: "# Later\n\n" + String(repeating: "Heaps and trees in memory. ", count: 40_000))
try? await Task.sleep(nanoseconds: 60_000_000)
ThambiFiles.close()
try? files.removeItem(at: base)
await settle(store)
check(later != nil && ThambiFiles.finishWrites() && !files.fileExists(atPath: base.path), "after erasing, a reading that ends brings nothing back")
check(store.saveNote(title: "Never", markdown: "# Never\n\nx") == nil && !files.fileExists(atPath: base.path), "and nothing new is written")

try? files.removeItem(at: base)
print("\(passes) passed, \(failures) failed")
exit(failures == 0 ? 0 : 1)
