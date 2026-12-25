import AppKit
import CoreGraphics
import Foundation
import ImageIO
import PDFKit

// "Send to my phone" on the Mac: the rules and words (Tests/fixtures/sync/desktop.json, the same cases
// as Windows), the notes folder, scans, and the whole engine against a stand-in for Thambi Cloud. All
// files go to a folder that is deleted at the end; nothing connects anywhere.

let testFolder = FileManager.default.temporaryDirectory.appendingPathComponent("thambi-sync-\(UUID().uuidString)", isDirectory: true)

// MARK: - Rules and words

@MainActor func testDesktopRules() {
    let desktop = fixture("desktop")
    func number(_ value: Any?) -> Int64? { (value as? NSNumber)?.int64Value }
    func here(_ text: String) -> String { text.replacingOccurrences(of: "{computer}", with: "Mac").replacingOccurrences(of: "{trash}", with: "Trash") }

    for row in rows(desktop["due"]) {
        let reason = PhoneSyncRules.Reason(rawValue: row["reason"] as! String)!
        check(PhoneSyncRules.isDue(reason, last: number(row["last"]), now: number(row["now"])!) == row["due"] as! Bool, "due: \(row)")
    }
    for row in rows(desktop["answers"]) {
        check(PhoneSyncRules.problem(status: row["status"] as! Int, type: row["type"] as? String)?.rawValue == row["problem"] as? String, "answer \(row)")
    }
    check(PhoneSyncRules.Problem.allCases.filter(\.turnsOff).map(\.rawValue) == desktop["turns_off"] as! [String], "what switches sending off")
    for row in rows(desktop["accounts"]) { check(PhoneSyncRules.isSameAccount(saved: row["saved"] as? String, now: row["now"] as! String) == row["same"] as! Bool, "account \(row)") }
    var seen = SyncState(device: "k3v9x2ab", epoch: 1)
    seen.rev = 9
    for row in rows(desktop["behind"]) {
        check(PhoneSyncRules.serverIsBehind(SyncPullReply(rev: row["rev"] as! Int, more: row["more"] as! Bool, epoch: 1, items: []), seen) == row["behind"] as! Bool, "behind \(row)")
    }
    for row in rows(desktop["lost"]) {
        var state = SyncState(device: "k3v9x2ab", epoch: 1)
        for key in row["items"] as! [String] { state.items[key] = .init(hash: "a") }
        state.notes = ["5f2504e0-4f89-41d3-9a0c-0305e82c3302": "Cells"]
        state.groups = [.cards: .met, .notes: .met, .plans: .met]
        let lost = PhoneSyncRules.lostKinds(state, cardsWereRead: row["cards_read"] as! Bool, plansWereRead: row["plans_read"] as! Bool, hasNotesFolder: row["notes_folder"] as! Bool)
        check(lost == Set((row["lost"] as! [String]).compactMap { SyncGroup(rawValue: $0) }), "lost \(row)")
        let after = PhoneSyncRules.forgetting(lost, in: state)
        check(after.items.keys.allSatisfy { SyncGroup(ofKey: $0).map { !lost.contains($0) } ?? true } && lost.allSatisfy { after.groups[$0] == nil }, "what was lost has no marks left")
        let rest = state.items.keys.filter { SyncGroup(ofKey: $0).map { !lost.contains($0) } ?? true }
        check(Set(after.items.keys) == Set(rest) && after.notes.isEmpty == lost.contains(.notes), "and the rest keeps them")
    }
    for row in rows(desktop["has_work"]) {
        let state = SyncState.decode(row["state"] as! String)!, edited = Set(row["edited"] as! [String])
        check(PhoneSyncRules.hasWork(state) { id in state.notes[id].map(edited.contains) ?? false } == row["work"] as! Bool, "work: \(row["about"]!)")
    }
    for row in rows(desktop["last_synced"]) { check(PhoneSyncRules.lastSynced(number(row["last"]), now: number(row["now"])!) == row["text"] as! String, "\(row["text"]!)") }
    for row in rows(desktop["space"]) { check(PhoneSyncRules.space(used: row["used"] as! Int, limit: row["limit"] as! Int) == row["text"] as! String, "\(row["text"]!)") }
    for row in rows(desktop["not_sent"]) {
        let counts = Dictionary(uniqueKeysWithValues: (row["counts"] as! [String: Int]).map { (SyncRefusal(rawValue: $0)!, $1) })
        check(PhoneSyncRules.notSent(counts) == (row["lines"] as! [String]).map(here), "not sent \(counts)")
    }
    for row in rows(desktop["confirm"]) { check(PhoneSyncRules.isConfirmed(row["typed"] as! String) == row["ok"] as! Bool, "typed \(row)") }

    let own: [String: String] = [
        "title": PhoneSyncRules.title, "off_before": PhoneSyncRules.offBefore, "off_again": PhoneSyncRules.offAgain,
        "notes": PhoneSyncRules.title(of: .notes), "cards": PhoneSyncRules.title(of: .cards), "plans": PhoneSyncRules.title(of: .plans),
        "notes_detail": PhoneSyncRules.detail(of: .notes), "cards_detail": PhoneSyncRules.detail(of: .cards), "plans_detail": PhoneSyncRules.detail(of: .plans),
        "leaving": PhoneSyncRules.leaving, "sheet_title": PhoneSyncRules.sheetTitle, "sheet_ends_private_mode": PhoneSyncRules.sheetEndsPrivateMode,
        "sheet_end": PhoneSyncRules.sheetEnd, "sheet_turn_on": PhoneSyncRules.sheetTurnOn, "sheet_cancel": PhoneSyncRules.sheetCancel,
        "syncing": PhoneSyncRules.syncing, "sync_now": PhoneSyncRules.syncNow, "space_title": PhoneSyncRules.spaceTitle,
        "offline": PhoneSyncRules.text(of: .offline), "busy": PhoneSyncRules.text(of: .busy), "sign_in_again": PhoneSyncRules.text(of: .signInAgain),
        "not_saved": PhoneSyncRules.text(of: .notSaved), "deleted_elsewhere": PhoneSyncRules.text(of: .deletedElsewhere), "other_account": PhoneSyncRules.text(of: .otherAccount),
        "scan_unreadable": PhoneSyncRules.scanUnreadable,
        "stop_notes_title": PhoneSyncRules.stopTitle(.notes), "stop_cards_title": PhoneSyncRules.stopTitle(.cards), "stop_plans_title": PhoneSyncRules.stopTitle(.plans),
        "stop_notes": PhoneSyncRules.stopText(.notes), "stop_cards": PhoneSyncRules.stopText(.cards), "stop_plans": PhoneSyncRules.stopText(.plans),
        "stop_only": PhoneSyncRules.stopOnly, "stop_and_delete": PhoneSyncRules.stopAndDelete, "cancel": PhoneSyncRules.cancel,
        "delete_data": PhoneSyncRules.deleteData, "delete_data_title": PhoneSyncRules.deleteDataTitle, "delete_data_text": PhoneSyncRules.deleteDataText, "delete_data_done": PhoneSyncRules.deleteDataDone,
        "delete_account": PhoneSyncRules.deleteAccount, "delete_account_title": PhoneSyncRules.deleteAccountTitle, "delete_account_goes": PhoneSyncRules.deleteAccountGoes,
        "delete_account_stays": PhoneSyncRules.deleteAccountStays, "delete_account_end": PhoneSyncRules.deleteAccountEnd, "delete_account_prompt": PhoneSyncRules.deleteAccountPrompt,
        "delete_account_done": PhoneSyncRules.deleteAccountDone, "sign_in_kept": PhoneSyncRules.signInKept,
        "deleting_failed": PhoneSyncRules.deletingFailed(.offline), "deleting_failed_sign_in": PhoneSyncRules.deletingFailed(.signInAgain), "deleting_failed_not_saved": PhoneSyncRules.deletingFailed(.notSaved),
        "note_deletion": PhoneSyncRules.noteDeletion(isSent: false), "note_deletion_sent": PhoneSyncRules.noteDeletion(isSent: true), "erasing_keeps": PhoneSyncRules.erasingKeeps,
    ]
    var words = desktop["words"] as! [String: Any]
    check(PhoneSyncRules.sheetPoints == (words.removeValue(forKey: "sheet_points") as! [String]).map(here), "the points of the sheet")
    check(Set(words.keys) == Set(own.keys), "every sentence is in the list: \(Set(words.keys).symmetricDifference(own.keys))")
    for (name, text) in words { check(own[name] == here(text as! String), "the words of \(name)") }
    for text in Array(own.values) + PhoneSyncRules.sheetPoints { check(!text.contains("—") && !text.contains("!") && !text.contains("  "), "plain words: \(text)") }
}

// MARK: - The notes folder

@MainActor func newFolder(_ name: String) -> URL {
    let folder = testFolder.appendingPathComponent(name + "-" + UUID().uuidString.prefix(8), isDirectory: true)
    try! FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    return folder
}

@MainActor func testNotesFolder() {
    let folder = newFolder("notes"), trash = newFolder("trash"), files = FileManager.default
    func write(_ name: String, _ text: String) { try! Data(text.utf8).write(to: folder.appendingPathComponent(name)) }
    func text(_ name: String) -> String? { try? String(contentsOf: folder.appendingPathComponent(name), encoding: .utf8) }
    func names() -> [String] { try! files.contentsOfDirectory(atPath: folder.path).sorted() }
    let notes = PhoneSyncNotes(folder: folder) { try files.moveItem(at: $0, to: trash.appendingPathComponent($0.lastPathComponent)) }

    check(notes.notes(known: []) == [], "an empty folder has no notes")
    write("Cells.md", "one"); write("picture.png", "x"); write(".hidden.md", "x"); write("other.txt", "x")
    let outside = newFolder("outside").appendingPathComponent("secret.md")
    try! Data("secret".utf8).write(to: outside)
    try! files.createSymbolicLink(at: folder.appendingPathComponent("Link.md"), withDestinationURL: outside)
    try! files.createDirectory(at: folder.appendingPathComponent("Folder.md"), withIntermediateDirectories: true)
    check(notes.notes(known: [])?.map(\.title) == ["Cells"], "only real Markdown files are notes, and no link is followed")
    check(notes.notes(known: ["Link"]) == nil, "a known note that can't be read any more is not a deleted one")
    try! files.removeItem(at: folder.appendingPathComponent("Link.md")); try! files.removeItem(at: folder.appendingPathComponent("Folder.md"))
    try! Data([0xFF, 0xFE, 0x00]).write(to: folder.appendingPathComponent("Broken.md"))
    check(notes.notes(known: ["Cells"])?.map(\.title) == ["Cells"] && notes.notes(known: ["Broken"]) == nil, "nor one that is not text")
    try! files.removeItem(at: folder.appendingPathComponent("Broken.md"))
    check(notes.notes(known: [], beingEdited: "Cells.md")?.first?.isBeingEdited == true && notes.notes(known: [], beingEdited: "Heaps.md")?.first?.isBeingEdited == false, "the note with unsaved edits")

    // macOS may write an accent as a letter of its own.
    write("Re\u{301}sume\u{301}.md", "accents")
    let accents = notes.notes(known: ["R\u{e9}sum\u{e9}"])!.first { $0.text == "accents" }!
    check(Array(accents.title.utf8) == Array("R\u{e9}sum\u{e9}".utf8), "the name in the letters both sides know")
    check(Array(notes.notes(known: ["Re\u{301}sume\u{301}"])!.first { $0.text == "accents" }!.title.utf8) == Array("Re\u{301}sume\u{301}".utf8), "whichever they are")

    // Writing, renaming, copies and the Trash.
    write("Cells.md", "one")
    _ = notes.notes(known: [])
    let names1 = try! notes.perform([.writeNote(title: "Heaps", text: "new", replacing: nil), .writeNote(title: "Cell walls", text: "two", replacing: "Cells"), .keepCopy(title: "Cells (copy)", text: "one")])
    check(names1.isEmpty && text("Heaps.md") == "new" && text("Cell walls.md") == "two" && text("Cells.md") == nil && text("Cells (copy).md") == "one", "a new note, a renamed one and a copy")
    check(notes.changes.written.map(\.file.lastPathComponent) == ["Heaps.md", "Cell walls.md", "Cells (copy).md"] && notes.changes.written[1].before?.lastPathComponent == "Cells.md", "and the library hears of them")
    check((try! files.attributesOfItem(atPath: folder.appendingPathComponent("Heaps.md").path))[.posixPermissions] as? Int == 0o600, "only this macOS user can read a note")
    _ = notes.notes(known: [])
    _ = try! notes.perform([.writeNote(title: "heaps", text: "small", replacing: "Heaps"), .trashNote(title: "Cells (copy)"), .writeNote(title: "Blank", text: "", replacing: nil)])
    check(names().contains("heaps.md") && !names().contains("Heaps.md") && text("heaps.md") == "small", "only the capitals of a name can change")
    check(!names().contains("Cells (copy).md") && files.fileExists(atPath: trash.appendingPathComponent("Cells (copy).md").path), "a deleted note is in the Trash")
    check(text("Blank.md") == "# Blank\n\n", "a note with nothing in it keeps its heading")
    check(SyncNotes.hash(SyncNotes.document(title: "Blank", file: text("Blank.md")!)) == SyncNotes.hash(SyncNotes.document(title: "Blank", file: "")), "and says the same to the phone")

    // Never over something else.
    _ = notes.notes(known: [])
    write("Trees.md", "of another app")
    let names2 = try! notes.perform([.writeNote(title: "Trees", text: "phone", replacing: nil)])
    check(names2 == ["Trees": "Trees 2"] && text("Trees.md") == "of another app" && text("Trees 2.md") == "phone", "a name that was taken meanwhile")
    _ = notes.notes(known: [])
    write("Graphs.md", "of another app")
    let names3 = try! notes.perform([.writeNote(title: "Graphs", text: "phone 2", replacing: "Trees 2")])
    check(names3 == ["Graphs": "Trees 2"] && text("Graphs.md") == "of another app" && text("Trees 2.md") == "phone 2", "also when renaming")
    _ = notes.notes(known: [])
    write("heaps.md", "written just now")
    var refused = false
    do { _ = try notes.perform([.writeNote(title: "New", text: "x", replacing: nil), .writeNote(title: "heaps", text: "phone", replacing: "heaps")]) } catch { refused = error is PhoneSyncNotes.ChangedMeanwhile }
    check(refused && text("heaps.md") == "written just now" && text("New.md") == nil, "a note that was written since it was read stays, and nothing else is done")
    refused = false
    _ = notes.notes(known: [])
    write("heaps.md", "written once more")
    do { _ = try notes.perform([.trashNote(title: "heaps")]) } catch { refused = true }
    check(refused && text("heaps.md") == "written once more", "nor is it moved to the Trash")

    // A folder that can't be written in.
    _ = notes.notes(known: [])
    let before = names()
    try! files.setAttributes([.posixPermissions: 0o500], ofItemAtPath: folder.path)
    refused = false
    do { _ = try notes.perform([.writeNote(title: "heaps", text: "phone", replacing: "heaps")]) } catch { refused = true }
    try! files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
    check(refused && names() == before && text("heaps.md") == "written once more", "when the disk refuses, the note that was there is still there")

    write(".thambi-sync-old", "left behind")
    _ = PhoneSyncNotes(folder: folder)
    check(!files.fileExists(atPath: folder.appendingPathComponent(".thambi-sync-old").path), "what a stopped run left behind is cleared away")
    let gone = PhoneSyncNotes(folder: testFolder.appendingPathComponent("nowhere"))
    check(!gone.exists && gone.notes(known: []) == [] && gone.notes(known: ["Cells"]) == nil, "a folder that is gone does not say that its notes were deleted")
}

// MARK: - Scans

func jpeg(_ width: Int, _ height: Int, turn: Int = 1, type: String = "public.jpeg") -> Data {
    let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
    context.setFillColor(CGColor(red: 1, green: 1, blue: 1, alpha: 1))
    context.fill(CGRect(x: 0, y: 0, width: width, height: height))
    context.setFillColor(CGColor(red: 1, green: 0, blue: 0, alpha: 1))
    context.fill(CGRect(x: 0, y: 0, width: width / 2, height: height / 2))
    let data = NSMutableData(), end = CGImageDestinationCreateWithData(data, type as CFString, 1, nil)!
    CGImageDestinationAddImage(end, context.makeImage()!, [kCGImagePropertyOrientation: turn] as CFDictionary)
    CGImageDestinationFinalize(end)
    return data as Data
}

@MainActor func testScans() {
    let one = jpeg(600, 800), two = jpeg(800, 600)
    let pdf = PDFDocument(data: PhoneSyncScan.pdf([one, two]) ?? Data())
    check(pdf?.pageCount == 2, "one page for each picture")
    let first = pdf?.page(at: 0)?.bounds(for: .mediaBox) ?? .zero, second = pdf?.page(at: 1)?.bounds(for: .mediaBox) ?? .zero
    check(first.height == 842 && abs(first.width - 631.5) < 1 && second.width == 842 && abs(second.height - 631.5) < 1, "as large as a sheet of paper, upright or on its side")
    check(PhoneSyncScan.pdf([one])!.range(of: one.suffix(200)) != nil, "the phone's own JPEG is in it, not a second copy")
    let turned = PDFDocument(data: PhoneSyncScan.pdf([jpeg(800, 600, turn: 6)]) ?? Data())?.page(at: 0)?.bounds(for: .mediaBox) ?? .zero
    check(turned.height == 842 && turned.width < 700, "a page that lies on its side is turned upright")
    check(PhoneSyncScan.pdf([]) == nil && PhoneSyncScan.pdf([one, Data([0xFF, 0xD8, 0xFF, 0xE0])]) == nil, "one bad page is no scan")
    check(PhoneSyncScan.picture(jpeg(600, 800, type: "public.png")) == nil, "another kind of picture")
    check(PhoneSyncScan.picture(one.prefix(one.count / 2)) == nil, "a picture that was cut off")
    check(PhoneSyncScan.picture(jpeg(8, 8)) == nil, "a picture with nothing on it")
    var huge = one
    // The size a JPEG says it has is in its frame header: FF C0, length, 8 bits, height, width.
    let frame = huge.range(of: Data([0xFF, 0xC0]))!.lowerBound
    huge.replaceSubrange(frame + 5..<frame + 9, with: [0xFF, 0xFF, 0xFF, 0xFF])
    check(PhoneSyncScan.picture(huge) == nil, "a small file that says it is an enormous picture")
    let scan = SyncScan(id: "0123456789abcdef0123456789abcdef", title: "Unit 3: heaps/../x", subject: nil, pages: [one])
    let folder = newFolder("scans"), file = PhoneSyncScan.file(for: scan, in: folder)
    check(file.path == folder.path + "/0123456789abcdef0123456789abcdef/Unit 3- heaps-..-x.pdf", "its title can't lead out of its folder: \(file.path)")
    check(PhoneSyncScan.write(scan, to: file) == .kept && PhoneSyncScan.write(scan, to: file) == .kept && FileManager.default.fileExists(atPath: file.path), "written, also twice")
    check(PhoneSyncScan.write(SyncScan(id: scan.id, title: "x", subject: nil, pages: [Data()]), to: file) == .unreadable, "not a picture")
    try! FileManager.default.setAttributes([.posixPermissions: 0o500], ofItemAtPath: folder.path)
    check(PhoneSyncScan.write(scan, to: folder.appendingPathComponent("new/x.pdf")) == .notSaved, "a disk that refuses is not a bad scan")
    try! FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
}

// MARK: - A stand-in for Thambi Cloud

@MainActor final class CloudInMemory {
    var name = "asha", rev = 0, epoch = 1, limit = 20_000_000
    var items: [String: SyncItem] = [:]
    /// What to answer instead, for one kind of call.
    var fails: ((PhoneSyncCall) -> (any Error)?)?
    var status: ((PhoneSyncCall) -> (Int, String)?)?
    /// Called before an answer is given.
    var meanwhile: ((PhoneSyncCall) -> Void)?
    var calls: [PhoneSyncCall] = []
    var pageSize = 100

    var used: Int { items.values.reduce(0) { $0 + ($1.body?.utf8.count ?? 0) } }
    var pushed: [String] { calls.compactMap { if case .push(let text) = $0 { text } else { nil } } }

    func answer(_ call: PhoneSyncCall) throws -> PhoneSyncAnswer {
        calls.append(call)
        if let error = fails?(call) { throw error }
        meanwhile?(call)
        if let (status, body) = status?(call) { return PhoneSyncAnswer(status: status, body: Data(body.utf8)) }
        func ok(_ text: String) -> PhoneSyncAnswer { PhoneSyncAnswer(status: 200, body: Data(text.utf8)) }
        switch call {
        case .account: return ok("{\"name\":\"\(name)\",\"questions_left\":5}")
        case .fetch(let since):
            let new = items.values.filter { $0.rev > since }.sorted { $0.rev < $1.rev }, page = Array(new.prefix(pageSize)), more = new.count > page.count
            return ok("{\"rev\":\(more ? page.last!.rev : rev),\"more\":\(more),\"epoch\":\(epoch),\"used_bytes\":\(used),\"limit_bytes\":\(limit),\"items\":[\(page.map(text).joined(separator: ","))]}")
        case .push(let body):
            let fields = SyncFields(text: body)!
            guard fields.whole("epoch", 0...100) == epoch else { return PhoneSyncAnswer(status: 409, body: Data("{\"type\":\"error\",\"error\":{\"type\":\"sync_epoch\"},\"epoch\":\(epoch)}".utf8)) }
            let results = (fields.values["items"] as! [Any]).map { put(SyncItem.decode($0)!) }
            return ok("{\"rev\":\(rev),\"epoch\":\(epoch),\"results\":[\(results.joined(separator: ","))]}")
        case .deleteData:
            clear()
            return ok("{\"rev\":\(rev),\"epoch\":\(epoch)}")
        case .deleteAccount:
            clear()
            return ok("{\"deleted\":true,\"sign_in\":\"kept\"}")
        }
    }

    func clear() { (items, rev, epoch) = ([:], rev + 1, epoch + 1) }

    private func text(_ item: SyncItem) -> String { item.pushed.dropLast() + ",\"rev\":\(item.rev)}" }

    /// Takes one item in and says what became of it.
    @discardableResult func put(_ item: SyncItem) -> String {
        func result(_ status: String, _ more: String = "") -> String { "{\"kind\":\"\(item.kind.rawValue)\",\"id\":\"\(item.id)\",\"status\":\"\(status)\"\(more)}" }
        if let current = items[item.key], !item.wins(over: current) { return result("stale", ",\"current\":\(text(current))") }
        if used + (item.body?.utf8.count ?? 0) > limit { return result("quota") }
        rev += 1
        var item = item
        item.rev = rev
        items[item.key] = item
        return result("ok", ",\"rev\":\(rev)")
    }

    /// The student's phone, which is always in step.
    func phone(_ kind: SyncKind, _ id: String, _ body: String?, at: Int64) { put(SyncItem(kind: kind, id: id, updatedAt: at, body: body)) }

    func documents() -> [String: String] { Dictionary(uniqueKeysWithValues: items.values.filter { $0.kind == .document && $0.body != nil }.map { ($0.id, $0.body!) }) }
    func there(_ kind: SyncKind) -> Int { items.values.count { $0.kind == kind && $0.body != nil } }
}

struct Wire: PhoneSyncTransport {
    let cloud: CloudInMemory
    let passes: @MainActor @Sendable () -> String?
    @MainActor var pass: String? { passes() }
    func send(_ call: PhoneSyncCall, pass: String) async throws -> PhoneSyncAnswer { try await answer(call) }
    @MainActor private func answer(_ call: PhoneSyncCall) throws -> PhoneSyncAnswer { try cloud.answer(call) }
}

/// A computer with cards in memory and a notes folder on the disk.
@MainActor final class Desk: PhoneSyncPlace {
    var onChange: () -> Void = {}
    var cards: [StudyCard] = []
    var folder = newFolder("desk"), trash = newFolder("desk-trash")
    var beingEdited: String?
    var cardsWereRead = true, plansWereRead = true
    var saves = true, scanResult = PhoneSyncScanResult.kept
    var scans: [SyncScan] = [], days: [SyncDay] = []
    /// Kinds that can't be read the next time, and can again after that.
    var unreadableOnce: Set<SyncGroup> = []
    var reviews: [String: Int] = ["2026-12-24": 4]
    lazy var notes = PhoneSyncNotes(folder: folder) { [trash] in try FileManager.default.moveItem(at: $0, to: trash.appendingPathComponent($0.lastPathComponent)) }
    var hasNotesFolder: Bool { notes.exists }

    func prepare() async {}
    func snapshot(_ kinds: Set<SyncGroup>, state: SyncState) -> SyncSnapshot {
        var here = SyncSnapshot()
        if kinds.contains(.cards) { here.cards = cards.map { SyncCard($0) } }
        if kinds.contains(.notes) { here.notes = notes.notes(known: Set(state.notes.values), beingEdited: beingEdited) }
        if kinds.contains(.plans) { (here.plans, here.days) = ([], SyncDay.own(device: state.device, reviews: reviews, minutes: [:])) }
        if unreadableOnce.contains(.notes) { here.notes = nil }
        if unreadableOnce.contains(.plans) { (here.plans, here.days) = (nil, []) }
        unreadableOnce = []
        return here
    }
    func perform(_ actions: [SyncAction]) throws -> [String: String] {
        let names = try notes.perform(actions)
        cards = SyncCard.applying(actions, to: cards)
        return names
    }
    func isSaved() -> Bool { saves }
    func keep(_ scan: SyncScan) async -> PhoneSyncScanResult {
        scans.append(scan)
        return scanResult
    }
    func show(_ days: [SyncDay]) { self.days = days }

    func write(_ title: String, _ text: String, at: Int64? = nil) {
        let file = folder.appendingPathComponent(title + ".md")
        try! Data(text.utf8).write(to: file)
        if let at { try! FileManager.default.setAttributes([.modificationDate: SyncTime.date(at)], ofItemAtPath: file.path) }
    }
    /// As it is sent: a file may go without the heading that is its name.
    func text(_ title: String) -> String? {
        (try? String(contentsOf: folder.appendingPathComponent(title + ".md"), encoding: .utf8)).map { SyncNotes.document(title: title, file: $0) }
    }
    func titles() -> [String] { ((try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? []).filter { $0.hasSuffix(".md") }.map { String($0.dropLast(3)) }.sorted() }
    func trashed() -> [String] { try! FileManager.default.contentsOfDirectory(atPath: trash.path).sorted() }
}

/// Settings that are never written to this Mac.
final class SettingsInMemory: UserDefaults {
    private var values: [String: Any] = [:]
    override func object(forKey name: String) -> Any? { values[name] }
    override func set(_ value: Any?, forKey name: String) { values[name] = value }
    override func set(_ value: Bool, forKey name: String) { values[name] = value }
    override func set(_ value: Int, forKey name: String) { values[name] = value }
    override func removeObject(forKey name: String) { values[name] = nil }
    override func bool(forKey name: String) -> Bool { values[name] as? Bool ?? false }
    override func integer(forKey name: String) -> Int { values[name] as? Int ?? 0 }
    override func string(forKey name: String) -> String? { values[name] as? String }
}

@MainActor final class Computer {
    let desk = Desk(), cloud: CloudInMemory, defaults = SettingsInMemory(suiteName: "thambi-sync-test")!, file: URL
    var token: String? = "thb_one"
    var clock: Int64 = 1_798_200_000_000
    var stops: [PhoneSyncRules.Problem] = []
    private(set) var sync: PhoneSync!

    init(_ cloud: CloudInMemory) {
        self.cloud = cloud
        file = newFolder("state").appendingPathComponent("Sync/state.json")
        start()
    }

    /// Thambi is opened (again).
    func start() {
        sync = PhoneSync(place: desk, transport: Wire(cloud: cloud, passes: { [unowned self] in token }), file: file, defaults: defaults, now: { [unowned self] in clock })
        sync.onStopped = { [unowned self] in stops.append($0) }
    }

    func turnOn() async {
        sync.explained()
        sync.setOn(true)
        await sync.finish()
    }

    func run(_ reason: PhoneSyncRules.Reason = .button) async {
        clock += 200_000
        sync.sync(reason)
        await sync.finish()
    }

    var state: SyncState? { (try? String(contentsOf: file, encoding: .utf8)).flatMap(SyncState.decode) }
}

// MARK: - The engine

@MainActor func testEngine() async {
    let card = StudyCard(front: "What is a heap?", back: "A tree in an array", subject: "DSA", createdAt: SyncTime.date(1_798_000_000_000), due: SyncTime.date(1_798_000_000_000))

    // Nothing before the student has seen what is sent.
    var cloud = CloudInMemory()
    var mac = Computer(cloud)
    mac.desk.cards = [card]
    mac.desk.write("Cells", "# Cells\n\nSmall rooms")
    mac.sync.start()
    mac.sync.setOn(true)
    mac.sync.sync(.button)
    await mac.sync.finish()
    check(cloud.calls.isEmpty && !mac.sync.isOn && !mac.defaults.bool(forKey: "phoneSyncEnabled") && !FileManager.default.fileExists(atPath: mac.file.path), "nothing is sent before the sheet was read, whoever turns the switch")
    mac.defaults.set(true, forKey: "phoneSyncEnabled")
    mac.start()
    mac.sync.start()
    await mac.sync.finish()
    check(cloud.calls.isEmpty && !mac.sync.isOn, "nor when only the setting says on")
    check(mac.sync.kinds == [.cards, .notes, .plans], "the three switches start on")

    await mac.turnOn()
    check(cloud.calls.first == .account && cloud.calls.dropFirst().first == .fetch(since: 0) && cloud.pushed.count == 1, "the first run asks whose sign-in it is, fetches everything and only then sends")
    check(cloud.there(.card) == 1 && cloud.documents().values.sorted() == ["# Cells\n\nSmall rooms"] && cloud.there(.day) == 1, "cards, notes and days are there")
    check(mac.sync.problem == nil && mac.sync.lastDone == mac.clock && mac.sync.space?.limit == 20_000_000 && mac.sync.hasSent, "and the page can say so")
    check(((try? FileManager.default.attributesOfItem(atPath: mac.file.path))?[.posixPermissions] as? Int) == 0o600, "only this macOS user can read the state file")
    check(mac.defaults.string(forKey: "phoneSyncAccount") == "asha" && mac.defaults.integer(forKey: "phoneSyncEpoch") == 1 && mac.defaults.string(forKey: "phoneSyncDevice") == mac.state?.device, "the account, the epoch and the device are kept apart from it")

    // When it runs.
    cloud.calls = []
    mac.sync.sync(.window)
    await mac.sync.finish()
    check(cloud.calls.isEmpty, "the window comes to the front again at once")
    await mac.run(.change)
    check(cloud.calls.isEmpty, "a change that changes nothing is no reason to connect")
    await mac.run(.window)
    check(cloud.calls == [.fetch(since: 0)], "after two minutes the window asks once, and the account is known")
    cloud.calls = []
    await mac.run(.window)
    check(cloud.calls == [.fetch(since: cloud.rev)], "and then only for what is new")

    // The phone writes, adds and deletes.
    let cells = cloud.documents().keys.first!, heaps = SyncID.new()
    cloud.phone(.document, cells, "# Cells\n\nSmall rooms with walls", at: mac.clock + 1)
    cloud.phone(.document, heaps, "# Heaps\n\nTrees", at: mac.clock + 1)
    cloud.phone(.day, SyncID.day("2026-12-24", device: "phone001"), SyncDay(day: "2026-12-24", device: "phone001", reviews: 3, minutes: 0).encode(), at: mac.clock + 1)
    var reviewed = SyncCard(card)
    (reviewed.state, reviewed.reviews, reviewed.lastReview, reviewed.stability) = (.review, 1, mac.clock, 3)
    cloud.phone(.card, reviewed.id, reviewed.encode(), at: mac.clock + 1)
    await mac.run()
    check(mac.desk.text("Cells") == "# Cells\n\nSmall rooms with walls" && mac.desk.text("Heaps") == "# Heaps\n\nTrees", "what the phone wrote is here")
    check(mac.desk.cards.count == 1 && mac.desk.cards[0].reviewCount == 1 && mac.desk.cards[0].front == card.front, "and what was reviewed there")
    check(mac.desk.days.map(\.device) == ["phone001"], "and its study days, for the streak")
    cloud.phone(.document, heaps, nil, at: mac.clock + 1)
    await mac.run()
    check(mac.desk.titles() == ["Cells"] && mac.desk.trashed() == ["Heaps.md"], "a note deleted on the phone goes to the Trash")

    // The note under the student's hands.
    mac.desk.beingEdited = "Cells.md"
    cloud.phone(.document, cells, "# Cells\n\nFrom the phone", at: mac.clock + 1)
    await mac.run()
    check(mac.desk.text("Cells") == "# Cells\n\nSmall rooms with walls" && mac.sync.problem == nil, "a note with unsaved edits is not touched")
    cloud.calls = []
    await mac.run(.change)
    check(cloud.calls.isEmpty, "and nothing asks for it again while they are not saved")
    mac.desk.write("Cells", "# Cells\n\nFrom this Mac", at: mac.clock + 150_000)
    mac.desk.beingEdited = nil
    await mac.run(.change)
    let texts = Set(mac.desk.titles().compactMap(mac.desk.text))
    check(texts.contains("# Cells\n\nFrom this Mac") && texts.contains { $0.contains("From the phone") } && mac.desk.titles().count == 2, "once saved, both versions are kept: \(texts)")
    check(Set(cloud.documents().values) == texts, "on both sides")

    // A kind can't be read for a moment while the phone's changes come in: they must not pass by.
    let written = cloud.documents().first { $0.value.contains("From this Mac") }!.key, passing = SyncID.new()
    for kind in [SyncGroup.notes, .plans] {
        let title = "Passing by \(kind.rawValue)"
        cloud.phone(.document, passing, "# \(title)\n\nWritten on the bus", at: mac.clock + 1)
        cloud.phone(.document, written, "# Cells\n\nEdited on the bus, \(kind.rawValue)", at: mac.clock + 250_000)
        cloud.meanwhile = { call in
            guard case .fetch = call else { return }
            cloud.meanwhile = nil
            mac.desk.unreadableOnce = [kind]
        }
        let since = mac.state!.rev
        await mac.run()
        check(mac.state?.rev == since && mac.sync.isOn && mac.sync.problem == nil, "\(kind): the run ends there, and nothing counts as seen")
        await mac.run()
        check(mac.desk.text(title) != nil && mac.desk.text("Cells") == "# Cells\n\nEdited on the bus, \(kind.rawValue)", "\(kind): the next one brings it: \(mac.desk.titles())")
    }
    cloud.phone(.document, passing, nil, at: mac.clock + 1)
    cloud.phone(.document, written, "# Cells\n\nFrom this Mac", at: mac.clock + 250_000)
    await mac.run()

    // Offline, busy, signed out.
    for (error, problem) in [(URLError(.notConnectedToInternet), PhoneSyncRules.Problem.offline), (URLError(.timedOut), .busy)] as [(any Error, PhoneSyncRules.Problem)] {
        cloud.fails = { _ in error }
        mac.desk.write("Offline", "Written on a train")
        await mac.run(.change)
        check(mac.sync.problem == problem && mac.sync.isOn && cloud.there(.document) == 2, "\(problem): said quietly, and it stays on")
    }
    let writtenAt = mac.state?.items.first { SyncGroup(ofKey: $0.key) == .notes && $0.value.change != nil }?.value.change?.at
    cloud.fails = nil
    cloud.status = { _ in (503, "") }
    await mac.run()
    check(mac.sync.problem == .busy, "the server is there but can't")
    cloud.status = { _ in (200, "<html>") }
    await mac.run()
    check(mac.sync.problem == .busy, "an answer from something else, a login page of a café say")
    cloud.status = nil
    await mac.run()
    check(mac.sync.problem == nil && cloud.items.values.contains { $0.updatedAt == writtenAt && $0.body?.contains("train") == true }, "later it goes, with the time it was written")
    mac.token = nil
    await mac.run()
    check(mac.sync.problem == .signInAgain && mac.sync.isOn, "signed out")
    mac.token = "thb_one"
    cloud.status = { _ in (401, "{}") }
    await mac.run()
    check(mac.sync.problem == .signInAgain && mac.sync.isOn && mac.desk.titles().count == 3, "or refused")
    cloud.status = nil
    await mac.run()
    check(mac.sync.problem == nil, "and well again")

    // The state file is lost or damaged.
    for damage in ["", "{\"v\":1,\"device\":"] {
        let titles = mac.desk.titles(), there = cloud.documents(), device = mac.state!.device
        if damage.isEmpty { try! FileManager.default.removeItem(at: mac.file) } else { try! Data(damage.utf8).write(to: mac.file) }
        mac.desk.write("Meanwhile \(damage.count)", "New")
        mac.start()
        mac.sync.start()
        try? await Task.sleep(nanoseconds: 20_000_000)
        await mac.sync.finish()
        check(mac.desk.titles() == (titles + ["Meanwhile \(damage.count)"]).sorted() && mac.desk.cards.count == 1, "without a state file nothing is deleted here")
        check(there.allSatisfy { cloud.documents()[$0.key] == $0.value } && cloud.there(.document) == there.count + 1 && cloud.there(.card) == 1 && cloud.there(.day) == 2, "nor there, and nothing is there twice")
        check(mac.state?.device == device, "the device stays the same, so no day counts twice")
    }
    check((try! FileManager.default.contentsOfDirectory(atPath: mac.file.deletingLastPathComponent().path)).contains { $0.hasPrefix("state.json.corrupt") }, "the damaged file is kept aside")

    // The cards' file or the notes folder is gone.
    mac.desk.cards = []
    mac.desk.cardsWereRead = false
    mac.start()
    await mac.run()
    check(cloud.there(.card) == 1 && mac.desk.cards.count == 1, "cards whose file was lost come back, and are not deleted there")
    mac.desk.cardsWereRead = true
    let notesThere = cloud.documents()
    try! FileManager.default.removeItem(at: mac.desk.folder)
    await mac.run()
    check(cloud.documents() == notesThere && mac.desk.titles().count == notesThere.count, "so do notes whose folder was lost")
    try! FileManager.default.removeItem(at: mac.desk.folder.appendingPathComponent("Offline.md"))
    mac.desk.cards = []
    await mac.run(.change)
    check(cloud.there(.document) == notesThere.count - 1 && cloud.there(.card) == 0, "what the student deletes here goes there too")

    // The library's list is not asked: a note counts as deleted only when its file is gone.
    let odd = mac.desk.folder.appendingPathComponent("Cells.md")
    try! FileManager.default.setAttributes([.posixPermissions: 0o000], ofItemAtPath: odd.path)
    mac.start()
    await mac.run()
    check(cloud.there(.document) == notesThere.count - 1, "a note that can't be opened just now is not deleted there")
    try! FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: odd.path)
    await mac.run()

    // Something can't be saved here.
    mac.desk.saves = false
    mac.desk.write("Full disk", "x")
    cloud.calls = []
    await mac.run()
    check(mac.sync.problem == .notSaved && cloud.calls.isEmpty, "while the stores are not on the disk nothing is sent")
    mac.desk.saves = true
    await mac.run()
    let full = cloud.documents().first { $0.value.contains("Full disk") }!.key
    cloud.phone(.document, full, "# Full disk\n\nFrom the phone", at: mac.clock + 1)
    try! FileManager.default.setAttributes([.posixPermissions: 0o500], ofItemAtPath: mac.desk.folder.path)
    await mac.run()
    check(mac.sync.problem == .notSaved && mac.desk.text("Full disk") == "# Full disk\n\nx", "a note that can't be written stays as it was")
    try! FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: mac.desk.folder.path)
    await mac.run()
    check(mac.sync.problem == nil && mac.desk.text("Full disk") == "# Full disk\n\nFrom the phone", "and comes again")

    // Two computers, and one kind switched off.
    let other = Computer(cloud)
    await other.turnOn()
    check(other.desk.titles() == mac.desk.titles(), "a second computer gets the notes")
    let mine = mac.desk.titles()
    mac.sync.set(.notes, on: false)
    await mac.sync.finish()
    mac.desk.write("Private", "Only here")
    await mac.run()
    check(cloud.there(.document) == mine.count && mac.defaults.object(forKey: "phoneSyncNotes") as? Bool == false && !cloud.documents().values.contains { $0.contains("Only here") }, "a kind that is off is not sent, and what is there stays")
    mac.sync.set(.notes, on: true)
    await mac.sync.finish()
    mac.sync.set(.notes, on: false, deleting: true)
    check(mac.sync.leaving == [.notes], "the page says that it is being deleted")
    await mac.sync.finish()
    check(cloud.there(.document) == 0 && mac.sync.leaving.isEmpty && mac.desk.titles().count == mine.count + 1, "with deleting it goes from Thambi Cloud, and stays here")
    await other.run()
    check(other.desk.titles().isEmpty && other.desk.trashed().count == mine.count, "on the other computer the notes go to the Trash, as the switch says")
    mac.sync.set(.notes, on: true)
    await mac.sync.finish()
    check(cloud.there(.document) == mine.count + 1 && mac.desk.titles().count == mine.count + 1, "switched on again they are all there")

    // Deleting what is synced.
    let onlyThere = SyncID.new()
    cloud.phone(.document, onlyThere, "# Only on the phone\n\nLast night", at: mac.clock + 1)
    cloud.fails = { _ in URLError(.notConnectedToInternet) }
    var failed = await mac.sync.deleteSyncedData()
    check(failed == .offline && mac.sync.isOn && cloud.there(.document) > 0 && !mac.sync.isDeleting, "deleting while offline changes nothing")
    cloud.fails = nil
    // A note can't be read while the last of the phone's is fetched: that is tried again, not passed by.
    cloud.meanwhile = { call in
        guard case .fetch = call else { return }
        cloud.meanwhile = nil
        mac.desk.unreadableOnce = [.notes]
        mac.desk.saves = false
    }
    failed = await mac.sync.deleteSyncedData()
    check(failed == .notSaved && cloud.there(.document) > 0 && mac.desk.text("Only on the phone") == nil, "nor when a note can't be read just then")
    mac.desk.saves = false
    failed = await mac.sync.deleteSyncedData()
    check(failed == .notSaved && cloud.there(.document) > 0, "nor when what the phone wrote can't be saved here")
    mac.desk.saves = true
    failed = await mac.sync.deleteSyncedData()
    check(failed == nil && cloud.items.isEmpty && !mac.sync.isOn && mac.sync.lastDone == nil && !mac.sync.hasSent, "deleted, and sending is off")
    mac.sync.setOn(true)
    check(!mac.sync.isOn && !mac.sync.wasExplained, "and the end of private mode does not turn it on again: the sheet comes first")
    check(mac.desk.text("Only on the phone") == "# Only on the phone\n\nLast night" && mac.desk.titles().count == mine.count + 2, "what was only on the phone came here first, and all notes stay")
    check(mac.state?.epoch == cloud.epoch && mac.defaults.integer(forKey: "phoneSyncEpoch") == cloud.epoch, "the new number is known")
    cloud.calls = []
    await mac.run()
    check(cloud.calls.isEmpty, "nothing goes out after that")

    // Another device finds out.
    let kept = other.desk.titles()
    other.desk.write("Mine", "x")
    await other.run(.change)
    check(other.stops == [.deletedElsewhere] && !other.sync.isOn && other.sync.problem == .deletedElsewhere && cloud.items.isEmpty && other.desk.titles() == (kept + ["Mine"]).sorted(), "the other computer stops, sends nothing and deletes nothing")
    other.start()
    check(other.sync.problem == .deletedElsewhere && !other.sync.isOn, "and still says why after the next launch")
    other.sync.setOn(true)
    await other.sync.finish()
    check(other.sync.isOn && other.sync.problem == nil && cloud.there(.document) == kept.count + 1, "turned on again it sends what it has")

    // Another account on this computer.
    let stranger = CloudInMemory()
    stranger.name = "ravi"
    let borrowed = Computer(stranger)
    borrowed.defaults.set("asha", forKey: "phoneSyncAccount")
    borrowed.desk.write("Asha's", "Private")
    await borrowed.turnOn()
    check(stranger.calls == [.account] && !borrowed.sync.isOn && borrowed.sync.problem == .otherAccount && !borrowed.sync.wasExplained, "one student's notes never go to another student's account")
    await borrowed.turnOn()
    check(borrowed.sync.isOn && stranger.there(.document) == 1 && borrowed.defaults.string(forKey: "phoneSyncAccount") == "ravi", "until the sheet was read again")

    // Deleting the account.
    cloud = CloudInMemory()
    mac = Computer(cloud)
    mac.desk.write("Cells", "x")
    await mac.turnOn()
    cloud.status = { $0 == .deleteAccount ? (500, "") : nil }
    var deletion = await mac.sync.deleteAccount()
    check(deletion == .failed(.busy) && mac.sync.isOn, "an account that could not be deleted")
    cloud.status = nil
    deletion = await mac.sync.deleteAccount()
    check(deletion == .deleted(isSignInKept: true) && !mac.sync.isOn && !mac.sync.wasExplained && mac.defaults.string(forKey: "phoneSyncAccount") == nil, "the account is gone, and the sheet comes again")
    check(!FileManager.default.fileExists(atPath: mac.file.path) && mac.desk.titles() == ["Cells"], "the state file with it, the notes stay")
    mac.token = nil
    let signedOut = await mac.sync.deleteSyncedData()
    check(signedOut == .signInAgain, "nothing can be deleted while signed out")

    // Scans.
    cloud = CloudInMemory()
    mac = Computer(cloud)
    let scan = "0123456789abcdef0123456789abcdef"
    func sendPages(_ pages: [Int]) {
        for page in pages {
            let page = SyncScanPage(scan: scan, page: page, pages: 2, title: "Board", subject: "DSA", jpeg: jpeg(60, 80))
            cloud.phone(.scanPage, page.id, page.encode(), at: mac.clock)
        }
    }
    sendPages([1])
    await mac.turnOn()
    check(mac.desk.scans.isEmpty && cloud.there(.scanPage) == 1, "half a scan waits")
    sendPages([2])
    mac.desk.scanResult = .notSaved
    await mac.run()
    check(mac.desk.scans.count == 1 && cloud.there(.scanPage) == 2 && mac.sync.problem == .notSaved, "a scan that can't be saved stays on the server")
    mac.desk.scanResult = .kept
    await mac.run()
    check(mac.desk.scans.count == 2 && mac.desk.scans[1].pages.count == 2 && mac.desk.scans[1].title == "Board" && cloud.there(.scanPage) == 0 && mac.sync.problem == nil, "once it is in the library its pages go")
    await mac.run()
    check(mac.desk.scans.count == 2, "and it does not come again")
    let bad = "fedcba9876543210fedcba9876543210"
    cloud.phone(.scanPage, bad + "-01", SyncScanPage(scan: bad, page: 1, pages: 1, title: "Bad", subject: nil, jpeg: Data([0xFF, 0xD8, 0xFF, 0xE0])).encode(), at: mac.clock)
    mac.desk.scanResult = .unreadable
    await mac.run()
    check(mac.sync.hasUnreadableScan && cloud.there(.scanPage) == 1, "a scan that can't be read is said, and not deleted")

    // No space.
    cloud = CloudInMemory()
    cloud.limit = 3000
    mac = Computer(cloud)
    mac.desk.write("Short", "x")
    mac.desk.write("Long", String(repeating: "y", count: 5000))
    await mac.turnOn()
    check(mac.sync.notSent == [.space: 1] && mac.sync.problem == nil && cloud.there(.document) == 1, "what has no space is counted")
    cloud.calls = []
    mac.sync.sync(.turnedOn)
    await mac.sync.finish()
    check(cloud.pushed.isEmpty, "and not sent again and again")
    cloud.limit = 20_000
    await mac.run()
    check(mac.sync.notSent.isEmpty && cloud.there(.document) == 2, "Sync now tries it once more")

    // The server's data was put back from an older copy.
    let old = (cloud.items, cloud.rev)
    mac.desk.write("Later", "z")
    cloud.phone(.document, SyncID.new(), "# Phone\n\nz", at: mac.clock + 1)
    await mac.run()
    (cloud.items, cloud.rev) = old
    await mac.run()
    check(mac.desk.titles() == ["Later", "Long", "Phone", "Short"] && mac.desk.trashed().isEmpty && cloud.there(.document) == 4, "a server that went back gets everything again: \(mac.desk.titles()) \(cloud.there(.document))")

    // Switches turned in the middle of a run.
    cloud.meanwhile = { call in
        cloud.meanwhile = nil
        mac.sync.setOn(false)
    }
    mac.desk.write("Later", "not sent")
    await mac.run()
    check(!cloud.documents().values.contains { $0.contains("not sent") } && !mac.sync.isOn && mac.sync.problem == nil, "turned off in the middle, nothing more goes out")
    cloud.fails = { _ in NetworkDoor.Refusal.switchedOff }
    mac.sync.setOn(true)
    await mac.sync.finish()
    check(mac.sync.problem == nil && !mac.sync.isRunning, "a shut door is not an error")
    cloud.fails = nil
    cloud.meanwhile = { call in
        guard case .push = call else { return }
        cloud.meanwhile = nil
        mac.sync.sync(.button)
        mac.sync.sync(.change)
        mac.desk.write("During", "typed during the push")
    }
    cloud.calls = []
    await mac.run()
    check(cloud.documents().values.contains { $0.contains("typed during") } && cloud.calls.count { $0 == .account } == 0, "a change during a run gets a run of its own")

    // Many pages, and a server that always says there is more.
    for number in 0..<250 { cloud.phone(.document, SyncID.new(), "# Page \(number)\n\ntext", at: mac.clock) }
    await mac.run()
    check(mac.desk.titles().count { $0.hasPrefix("Page ") } == 250, "a fetch of several pages")
    cloud.status = { call in if case .fetch(let since) = call { (200, "{\"rev\":\(since + 1),\"more\":true,\"epoch\":1,\"items\":[]}") } else { nil } }
    cloud.calls = []
    await mac.run()
    check(mac.sync.problem == .busy && cloud.calls.count == 500, "a fetch that never ends is ended")
    cloud.status = nil

    // Erasing.
    let last = mac.state
    cloud.meanwhile = { call in
        guard case .fetch = call else { return }
        cloud.meanwhile = nil
        mac.sync.close()
        try? FileManager.default.removeItem(at: mac.file)
    }
    mac.desk.write("Erased", "x")
    await mac.run()
    mac.sync.sync(.button)
    mac.sync.setOn(true)
    await mac.sync.finish()
    check(last != nil && !FileManager.default.fileExists(atPath: mac.file.path) && !cloud.documents().values.contains { $0.contains("Erased") }, "after Erase everything nothing is written or sent any more")
}

// MARK: - The requests

@MainActor func testRequests() async {
    check(PhoneSyncCall.fetch(since: -5).path == "/v1/sync?since=0" && PhoneSyncCall.fetch(since: 12).path == "/v1/sync?since=12", "fetching")
    check(PhoneSyncCall.push("{}").method == "POST" && PhoneSyncCall.push("{}").body == "{}" && PhoneSyncCall.deleteData.method == "DELETE" && PhoneSyncCall.deleteData.body == nil, "sending and deleting")
    check(PhoneSyncCall.deleteAccount.path == "/v1/account" && PhoneSyncCall.deleteAccount.body == #"{"confirm":"delete my account"}"#, "the account")
    let server = "https://cloud.example.test"
    var switches = NetworkDoor.Switches()
    func open(_ call: PhoneSyncCall) -> Bool { NetworkDoor.isOpen(call.door.purpose, use: call.door.use, switches: switches) }
    check(!open(.account) && !open(.fetch(since: 0)) && !open(.push("")) && open(.deleteData) && open(.deleteAccount), "with the switch off only deleting goes through the door")
    switches.phoneSync = true
    check(open(.account) && open(.fetch(since: 0)) && open(.push("")), "with the switch on the rest does too")
    switches.privateMode = true
    check(!open(.account) && !open(.fetch(since: 0)) && !open(.push("")) && open(.deleteData), "and private mode shuts it")
    let shut = NetworkGate(switches: { NetworkDoor.Switches() }, places: { NetworkDoor.Places(cloud: [NetworkDoor.address(of: URL(string: server)!)!]) }, used: { _ in })
    let real = PhoneSyncCloud(server: { server }, token: { "nonsense" }, gate: shut)
    var refused = false
    do { _ = try await real.send(.push("{}"), pass: "thb_x") } catch { refused = error as? NetworkDoor.Refusal == .switchedOff }
    check(refused && real.pass == nil, "the real transport asks the door, and takes no token that isn't one")
}

// MARK: - Files

@MainActor func testFiles() {
    let folder = newFolder("files"), file = folder.appendingPathComponent("list.json"), files = FileManager.default
    ThambiFiles.write([1, 2], to: file)
    check(ThambiFiles.finishWrites() && ThambiFiles.load([Int].self, from: file) == [1, 2], "written")
    try! files.setAttributes([.posixPermissions: 0o500], ofItemAtPath: folder.path)
    ThambiFiles.write([3], to: file)
    check(!ThambiFiles.finishWrites() && ThambiFiles.read([Int].self, from: file) == [1, 2], "a failed save is known, and the old file is still there")
    try! files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
    check(ThambiFiles.finishWrites() && ThambiFiles.read([Int].self, from: file) == [3], "and tried again")
    // A list that is there but can't be opened must not be saved over.
    try! files.setAttributes([.posixPermissions: 0o000], ofItemAtPath: file.path)
    check(ThambiFiles.load([Int].self, from: file) == nil && !files.fileExists(atPath: file.path), "a file that can't be opened is moved aside")
    ThambiFiles.write([4], to: file)
    ThambiFiles.waitForWrites()
    let aside = try! files.contentsOfDirectory(atPath: folder.path).first { $0.hasPrefix("list.json.corrupt") }!
    try! files.setAttributes([.posixPermissions: 0o600], ofItemAtPath: folder.appendingPathComponent(aside).path)
    check(ThambiFiles.read([Int].self, from: folder.appendingPathComponent(aside)) == [3], "with all that was in it")
    check(ThambiFiles.contents(of: folder.appendingPathComponent("none")) == nil && !files.fileExists(atPath: folder.appendingPathComponent("none").path), "no file is no file")
}

@MainActor func testPhoneSync() async {
    defer { try? FileManager.default.removeItem(at: testFolder) }
    testDesktopRules()
    testNotesFolder()
    testScans()
    testFiles()
    await testRequests()
    await testEngine()
}
