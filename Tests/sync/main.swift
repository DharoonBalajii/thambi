import Foundation

// What goes between the computer and the phone: SyncFormat.swift and SyncPlanner.swift against the
// files in Tests/fixtures/sync. The same files are used by the C#, Dart and server tests.

var failures = 0, passes = 0
func check(_ ok: Bool, _ name: String) { if ok { passes += 1 } else { failures += 1; print("FAIL:", name) } }

func fixture(_ name: String) -> [String: Any] {
    guard let data = FileManager.default.contents(atPath: "Tests/fixtures/sync/\(name).json"),
          let object = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { fatalError("cannot read \(name).json") }
    return object
}
func rows(_ value: Any?) -> [[String: Any]] { value as! [[String: Any]] }
func time(_ value: Any?) -> Int64 { SyncTime.milliseconds(value as! String)! }

// MARK: Times and days
let stamps = fixture("stamps")
for row in rows(stamps["write"]) {
    let text = row["text"] as! String, time = (row["unix_ms"] as! NSNumber).int64Value
    check(SyncTime.text(time) == text, "written time \(text)")
    check(SyncTime.milliseconds(text) == time, "read back \(text)")
}
for row in rows(stamps["read"]) {
    check(SyncTime.milliseconds(row["text"] as! String) == (row["unix_ms"] as? NSNumber)?.int64Value, "read time \(row["text"]!)")
}
for text in ["2026-02-30T10:00:00Z", "2026-12-24T24:00:00Z", "2026-12-24T10:60:00Z", "2026-12-24T10:00:00", "2026-12-24T10:00:00.Z", "2026-12-24 10:00:00Z",
             "2026-12-24T10:00:00+0530", "2026-12-24T10:00:00Zz", "0000-01-01T00:00:00Z", "２０２６-12-24T10:00:00Z"] {
    check(SyncTime.milliseconds(text) == nil, "not a time: \(text)")
}
check(SyncTime.milliseconds("1969-12-31T23:59:59.999Z") == -1 && SyncTime.text(-1) == "1969-12-31T23:59:59.999Z", "before 1970")
check(SyncTime.milliseconds("2028-02-29T00:00:00.5Z") == SyncTime.milliseconds("2028-02-29T00:00:00.500Z"), "one decimal")
check(SyncTime.text(Int64.max) == "9999-12-31T23:59:59.999Z", "a time beyond every calendar is held at the last one")
check(SyncTime.milliseconds(SyncTime.date(1_798_106_671_123)) == 1_798_106_671_123, "through a Date and back")
check(SyncDate.isReal("2028-02-29") && !SyncDate.isReal("2027-02-29") && !SyncDate.isReal("1999-12-31") && !SyncDate.isReal("2101-01-01") && !SyncDate.isReal("2026-1-1"), "days that exist")
check(SyncDate.number(of: "2027-01-01")! - SyncDate.number(of: "2026-12-31")! == 1 && SyncDate.number(of: "2028-03-01")! - SyncDate.number(of: "2028-02-28")! == 2, "days in a row")

// MARK: Ids
for row in rows(fixture("ticks")["ticks"]) {
    let task = StudyPlanTask(kind: StudyPlanTask.Kind(rawValue: row["kind"] as! String)!, unit: row["unit"] as? String).id(on: row["day"] as! String)
    let tick = SyncTick(plan: row["plan"] as! String, task: task, done: true)
    check(task == row["task"] as! String && tick.id == row["id"] as! String, "tick id of \(task)")
    check(SyncTick.decode(id: tick.id, body: tick.encode()) == tick, "tick reads back: \(task)")
}
check(SyncID.isValid("a") && SyncID.isValid("plan-_9") && !SyncID.isValid("") && !SyncID.isValid("a b") && !SyncID.isValid("é") && !SyncID.isValid(String(repeating: "a", count: 65)), "ids")
check(SyncID.isUUID("3f2504e0-4f89-41d3-9a0c-0305e82c3301") && !SyncID.isUUID("3F2504E0-4F89-41D3-9A0C-0305E82C3301") && !SyncID.isUUID("3f2504e0"), "UUIDs are lower case")
check(SyncID.isUUID(SyncID.new()) && SyncID.isDevice(SyncID.newDevice()) && !SyncID.isDevice("K3V9X2AB") && !SyncID.isDevice("k3v9x2a"), "new ids and devices")
check(SyncID.page(3, ofScan: "ab") == "ab-03" && SyncID.page(12, ofScan: "ab") == "ab-12" && SyncID.day("2026-12-24", device: "k3v9x2ab") == "d-20261224-k3v9x2ab", "ids of pages and days")
check(SyncItem.parts(ofKey: "scan_page/ab-01")! == (.scanPage, "ab-01") && SyncItem.parts(ofKey: "card") == nil && SyncItem.parts(ofKey: "sheet/a") == nil && SyncItem.parts(ofKey: "card/a/b") == nil, "keys")

// MARK: Text
check(SyncText.quoted("a\"b\\c\n\t\r\u{8}\u{c}\u{1}/é😀") == #""a\"b\\c\n\t\r\b\f\u0001/é😀""#, "escapes")
for text in ["", "a\"b\\c\n", "\u{1}\u{1f}", "கணினி 😀"] { check(SyncText.quotedBytes(text) == SyncText.quoted(text).utf8.count, "quoted length of \(text.debugDescription)") }
for (value, text) in [(3.7145, "3.7145"), (0, "0"), (14.808100506, "14.808101"), (40_000, "40000"), (0.0000004, "0"), (-0.0000004, "0"), (-1.5, "-1.5"), (0.1 + 0.2, "0.3"), (.nan, "0"), (.infinity, "0")] as [(Double, String)] {
    check(SyncText.number(value) == text, "number \(text)")
}
check(SyncText.cut("ab😀c", to: 3) == "ab" && SyncText.cut("ab😀c", to: 4) == "ab😀" && SyncText.cut("ab", to: 2) == "ab", "never half an emoji")

// MARK: Bodies
/// Reads a body of any kind and writes it again. Nil when it does not fit.
func rewritten(_ kind: String, _ id: String, _ body: String) -> String? {
    switch SyncKind(rawValue: kind)! {
    case .card: return SyncCard.decode(id: id, body: body)?.encode()
    case .plan: return SyncPlan.decode(id: id, body: body)?.encode()
    case .tick: return SyncTick.decode(id: id, body: body)?.encode()
    case .day: return SyncDay.decode(id: id, body: body)?.encode()
    case .scanPage: return SyncScanPage.decode(id: id, body: body)?.encode()
    case .exam: return SyncExam.decode(id: id, body: body)?.encode()
    case .document, .readingPlace: return nil
    }
}
var bodies: [String: String] = [:]
for row in rows(fixture("items")["items"]) {
    let name = row["name"] as! String, kind = row["kind"] as! String, id = row["id"] as! String, body = row["body"] as! String
    bodies[name] = body
    let again = rewritten(kind, id, body)
    check((again != nil) == (row["ok"] as! Bool), "accepted or not: \(name)")
    if let again { check(rewritten(kind, id, again) == again, "always the same text: \(name)") }
    if let topics = row["topics"] {
        let expected = rows(topics).map { SyncExam.Topic(text: $0["text"] as! String, done: $0["done"] as! Bool) }
        let exam = SyncExam.decode(id: id, body: body)!
        check(exam.topics == expected, "topics kept: \(name)")
        check(SyncExam.decode(id: id, body: exam.encode()) == exam, "topics written: \(name)")
    }
}
// The field order of the fixtures is the one that is written.
for name in ["a reviewed card", "a new card in Tamil, no source, no last review", "a plan", "a plan with no questions", "a tick", "a tick taken back", "a study day", "a scanned page", "a scanned page with no subject"] {
    let row = rows(fixture("items")["items"]).first { $0["name"] as! String == name }!
    check(rewritten(row["kind"] as! String, row["id"] as! String, bodies[name]!) == bodies[name]!, "written like the fixture: \(name)")
}
check(rewritten("card", "3F2504E0-4F89-41D3-9A0C-0305E82C3301", bodies["a reviewed card"]!) == nil, "an id in capitals would be another card")
check(rewritten("card", "3f2504e0-4f89-41d3-9a0c-0305e82c3301", bodies["a reviewed card"]!.replacingOccurrences(of: "\"v\":1", with: "\"v\":2")) == nil, "a later version is left alone")

let exam = SyncExam.decode(id: "e", body: bodies["an exam with its syllabus"]!)!
check(exam.others.keys.sorted() == ["end", "reminders", "start", "venue"] && exam.others["reminders"] == "[\"d7\",\"d1\"]" && exam.hasMore, "the time and the hall are passed on")
check(SyncExam.decode(id: "e", body: "{\"subject\":\"DBMS\",\"date\":\"2027-01-10\",\"x\":" + String(repeating: "[", count: 600) + String(repeating: "]", count: 600) + "}") == nil, "lists inside lists without an end")
check(!SyncExam(id: "e", subject: "DBMS", date: "2027-01-10").hasMore, "an exam as the computer writes it")
let long = SyncExam(id: "e", subject: "DBMS", date: "2027-01-10", topics: (1...70).map { .init(text: $0 == 1 ? " " : " \($0) " + String(repeating: "x", count: 130), done: $0 == 2) })
check(SyncExam.decode(id: "e", body: long.encode()).map { $0.topics.count == 60 && $0.topics[0].done && $0.topics.allSatisfy { $0.text.utf16.count == 120 } } == true, "topics are cut on the way out too")

// MARK: Cards of this computer
var own = StudyCard(front: "What is 3NF?", back: "2NF and more.", subject: String(repeating: "s", count: 100), materialID: UUID(), sourceLabel: "Unit 2", page: 4,
                    createdAt: SyncTime.date(1_798_106_671_123), due: SyncTime.date(1_798_106_671_123))
let sent = SyncCard(own)
check(sent.subject.count == 80 && sent.id == own.id.uuidString.lowercased(), "a card as it is sent")
var back = SyncCard.decode(id: sent.id, body: sent.encode())!
check(back == sent && back.hash == sent.hash, "a card reads back")
check(back.studyCard(replacing: own) == own, "nothing is lost on the way: material, page and the long subject stay")
(back.state, back.stability, back.reviews, back.lastReview) = (.review, 3.7145, 1, back.created + 1000)
check(back.hash.prefix(20) == sent.hash.prefix(20) && back.hash != sent.hash, "a review changes only the second half")
check(back.studyCard(replacing: own).map { $0.materialID == own.materialID && $0.reviewCount == 1 && $0.lastReview == SyncTime.date(back.created + 1000) } == true, "a review from the phone")
back.source = "Another book"
check(back.studyCard(replacing: own).map { $0.materialID == nil && $0.page == nil && $0.sourceLabel == "Another book" } == true, "another source is not on that page")
check(back.studyCard(replacing: nil)?.createdAt == own.createdAt, "a card made on the phone")
own.front = "  "
check(!SyncCard(own).fits && sent.fits, "an empty card stays here")
own.front = String(repeating: "க", count: 2001)
check(!SyncCard(own).fits, "a card that is too long stays here")

// MARK: The schedule
for sequence in rows(fixture("card-schedule")["sequences"]) {
    var card = StudyCard(front: "f", back: "b", subject: "s")
    for (index, review) in rows(sequence["reviews"]).enumerated() {
        let name = "\(sequence["name"]!), review \(index + 1)", at = SyncTime.date(time(review["at"])), rating = StudyRating(rawValue: review["rating"] as! Int)!
        check(StudyRating.allCases.map { FSRS.scheduledDays(for: card, rating: $0, at: at) } == review["days_before"] as! [Int], "days: \(name)")
        check(StudyRating.allCases.map { FSRS.label(for: card, rating: $0, at: at) } == review["labels_before"] as! [String], "labels: \(name)")
        card = FSRS.review(card, rating: rating, at: at)
        check(abs(card.stability - (review["stability"] as! Double)) < 1e-6 && abs(card.difficulty - (review["difficulty"] as! Double)) < 1e-6, "numbers: \(name)")
        check(SyncTime.milliseconds(card.due) == time(review["due"]) && card.state.rawValue == review["state"] as! String
            && card.reviewCount == review["reviews"] as! Int && card.lapseCount == review["lapses"] as! Int, "state: \(name)")
    }
}

// MARK: Plans of this computer
func localPlan(units: [String], tasks: [StudyPlanTask], done: Set<String> = [], questions: [RepeatedQuestion] = [], days: Int = 1) -> SyncLocalPlan? {
    SyncLocalPlan(id: UUID(uuidString: "7B1E2C34-5D6F-4A80-9B1C-2D3E4F506172")!, subject: "DBMS", examDate: "2027-01-10", units: units,
                  days: (0..<days).map { (day: String(format: "2026-%02d-%02d", $0 / 28 % 12 + 1, $0 % 28 + 1), tasks: tasks) }, questions: questions, doneTaskIDs: done, createdAt: SyncTime.date(1000))
}
let longUnit = String(repeating: "u", count: 90), longTask = StudyPlanTask(kind: .learn, unit: longUnit)
let shortened = localPlan(units: [longUnit, " "], tasks: [longTask], done: [longTask.id(on: "2026-01-01")])!
check(shortened.plan.units == [String(repeating: "u", count: 80)] && shortened.done == ["2026-01-01|learn|" + String(repeating: "u", count: 80)], "a long unit is shortened everywhere")
check(shortened.taskIDs[shortened.done.first!] == longTask.id(on: "2026-01-01"), "and its own task is still found")
let tamil = RepeatedQuestion(text: String(repeating: "க", count: 900), askedCount: 3, years: ["2022"])
let large = localPlan(units: ["U"], tasks: [StudyPlanTask(kind: .papers)], questions: Array(repeating: tamil, count: 80), days: 336)!
check(large.plan.encode().utf8.count <= SyncLimits.planBytes && large.plan.questions.count < 60 && large.plan.days.count == 336, "questions go before days when a plan is too large")
check(SyncPlan.decode(id: large.plan.id, body: large.plan.encode()) == large.plan, "a large plan reads back")
check(SyncPlan(id: UUID(), subject: " ", examDate: "2027-01-10", units: [], days: [], questions: []) == nil
    && SyncPlan(id: UUID(), subject: "DBMS", examDate: "someday", units: [], days: [], questions: []) == nil, "no subject or no date, no plan")
check(SyncTick.task("2026-12-24|learn|A|B") == "2026-12-24|learn|A|B" && SyncTick.task("2026-12-24|sleep|A") == nil && SyncTick.task("2026-12-24|learn") == nil && SyncTick.task("24|learn|A") == nil, "task names")

// MARK: Study days
for row in rows(fixture("days")["cases"]) {
    let days = rows(row["rows"]).map { SyncDay(day: $0["day"] as! String, device: $0["device"] as! String, reviews: $0["reviews"] as! Int, minutes: $0["minutes"] as! Int) }
    let expected = SyncDay.Totals(reviewsToday: row["reviewsToday"] as! Int, minutesToday: row["minutesToday"] as! Int, streak: row["streak"] as! Int, longest: row["longest"] as! Int)
    check(SyncDay.totals(days, today: row["today"] as! String) == expected, "study days: \(row["name"]!)")
}
check(SyncDay.own(device: "k3v9x2ab", reviews: ["2026-12-24": 3, "2026-12-23": 0, "rubbish": 4], minutes: ["2026-12-24": 2000, "2026-12-22": 5])
    == [SyncDay(day: "2026-12-22", device: "k3v9x2ab", reviews: 0, minutes: 5), SyncDay(day: "2026-12-24", device: "k3v9x2ab", reviews: 3, minutes: 1440)], "own days")

// MARK: Notes
for row in rows(fixture("notes")["cases"]) {
    let title = row["title"] as! String, file = row["file"] as! String, document = row["document"] as! String
    check(SyncNotes.document(title: title, file: file) == document, "note out: \(file.debugDescription)")
    check(SyncNotes.file(title: title, document: document) == file, "note back: \(file.debugDescription)")
}
check(SyncNotes.file(title: "A", document: "# A\n\n# B\n") == "# A\n\n# B\n", "a heading that `document` would not put back stays")
check(SyncNotes.heading(of: "\n #tag\nx") == nil && SyncNotes.heading(of: "  ### Cells  \nx") == "Cells" && SyncNotes.heading(of: "####### x") == nil && SyncNotes.heading(of: "# \nx") == nil, "headings")
check(SyncNotes.heading(of: "# \u{0301}x") == "\u{0301}x" && SyncNotes.heading(of: "\u{A0}# Cells") == "Cells", "a letter's own mark at the start of the heading does not swallow the space before it")
for (text, title) in [("# Cells: part 1/2\n", "Cells- part 1-2"), ("- first point\nmore", "first point"), ("", "Note"), ("# ..hidden.", "hidden"), ("# con", "Note con"), ("# COM1.txt", "Note COM1.txt"),
                      ("# **Bold** `code`", "Bold code"), ("# " + String(repeating: "x", count: 80), String(repeating: "x", count: 60)), ("# a\u{202E}b", "ab")] {
    check(SyncNotes.title(of: text) == title, "file name of \(text.debugDescription)")
}
check(SyncNotes.freeTitle("Cells", taken: ["cells", "cells 2"]) == "Cells 3" && SyncNotes.freeTitle("Cells", taken: []) == "Cells", "free names")
check(SyncNotes.copied("\n# Cells \ntext") == "\n# Cells (copy)\ntext" && SyncNotes.copied("") == "", "the heading of a copy")
check(SyncNotes.hash("# A\n\ntext").suffix(20) == SyncNotes.hash("# B\ntext\n").suffix(20) && SyncNotes.hash("# A\n\ntext") != SyncNotes.hash("# B\n\ntext"), "another name, the same text")
check(SyncNotes.hash("# A\n\n").suffix(20) == SyncNotes.noText, "nothing under the heading")

// MARK: Items on their way
for row in rows(fixture("merge")["cases"]) {
    func item(_ value: Any?) -> SyncItem {
        let fields = value as! [String: Any]
        return SyncItem(kind: .document, id: "a", updatedAt: time(fields["updated_at"]), body: fields["body"] as? String)
    }
    check(item(row["incoming"]).wins(over: item(row["server"])) == (row["status"] as! String == "ok"), "which copy stays: \(row["name"]!)")
}
let pushed = SyncItem.push([SyncItem(kind: .document, id: "n", updatedAt: 0, body: "# \"A\"\n"), SyncItem(kind: .card, id: "c", updatedAt: 1)], epoch: 2)
check(pushed == ##"{"epoch":2,"items":[{"kind":"document","id":"n","updated_at":"1970-01-01T00:00:00.000Z","body":"# \"A\"\n"},{"kind":"card","id":"c","updated_at":"1970-01-01T00:00:00.001Z","deleted":true}]}"##, "a push")
let pull = SyncPullReply.decode(#"{"rev":7,"more":true,"epoch":2,"used_bytes":10,"limit_bytes":20,"items":[{"kind":"document","id":"n","rev":6,"updated_at":"1970-01-01T00:00:00Z","deleted":false,"body":"x"},{"kind":"hologram","id":"h","rev":7,"updated_at":"1970-01-01T00:00:00Z","body":"x"},{"kind":"card","id":"c","rev":7,"updated_at":"1970-01-01T00:00:00Z","deleted":true,"body":null},{"kind":"card","id":"d"},5]}"#)
check(pull == SyncPullReply(rev: 7, more: true, epoch: 2, usedBytes: 10, limitBytes: 20, items: [SyncItem(kind: .document, id: "n", updatedAt: 0, rev: 6, body: "x"), SyncItem(kind: .card, id: "c", updatedAt: 0, rev: 7)]), "a fetch, without what this version does not know")
check(SyncPullReply.decode(#"{"rev":3,"more":false,"items":[]}"#)?.epoch == 0 && SyncPullReply.decode("<html>") == nil && SyncPullReply.decode(#"{"rev":-1,"items":[]}"#) == nil, "an older server, and something else")
let answer = SyncPushReply.decode(#"{"rev":9,"epoch":2,"results":[{"kind":"card","id":"c","status":"ok","rev":9},{"kind":"document","id":"n","status":"stale","current":{"kind":"document","id":"n","rev":8,"updated_at":"1970-01-01T00:00:00Z","deleted":false,"body":"y"}},{"kind":"card","id":"e","status":"exploded"}]}"#)
check(answer?.results.count == 2 && answer?.results[1].current?.body == "y" && answer?.results[0].rev == 9, "an answer to a push")

// MARK: The planner
// Each case of planner.json is played step by step; "@name" stands for a text in its "texts".
let planner = fixture("planner")
let texts = planner["texts"] as! [String: String]
func text(_ value: Any?) -> String? { (value as? String).map { $0.hasPrefix("@") ? texts[String($0.dropFirst())]! : $0 } }

func snapshot(_ value: Any?, device: String) -> SyncSnapshot {
    let fields = value as! [String: Any]
    var snapshot = SyncSnapshot()
    snapshot.cards = (fields["cards"] as? [[String: Any]])?.map { SyncCard.decode(id: $0["id"] as! String, body: text($0["body"])!)! }
    snapshot.notes = (fields["notes"] as? [[String: Any]])?.map { SyncNote(title: $0["title"] as! String, text: text($0["text"])!, modified: time($0["modified"]), isBeingEdited: $0["editing"] as? Bool ?? false) }
    snapshot.plans = (fields["plans"] as? [[String: Any]])?.map { plan in
        SyncLocalPlan(id: UUID(uuidString: plan["id"] as! String)!, subject: plan["subject"] as! String, examDate: plan["exam_date"] as! String, units: plan["units"] as! [String],
                      days: rows(plan["days"]).map { day in (day: day["day"] as! String, tasks: (day["tasks"] as! [String]).map { task in
                          let parts = task.split(separator: "|", omittingEmptySubsequences: false).map(String.init)
                          return StudyPlanTask(kind: StudyPlanTask.Kind(rawValue: parts[0])!, unit: parts.count > 1 ? parts[1] : nil)
                      }) }, questions: [], doneTaskIDs: Set(plan["done"] as! [String]), createdAt: SyncTime.date(time(plan["created"])))!
    }
    snapshot.days = (fields["days"] as? [[String: Any]] ?? []).map { SyncDay(day: $0["day"] as! String, device: device, reviews: $0["reviews"] as! Int, minutes: $0["minutes"] as! Int) }
    return snapshot
}
func item(_ value: [String: Any]) -> SyncItem {
    let (kind, id) = SyncItem.parts(ofKey: value["key"] as! String)!
    return SyncItem(kind: kind, id: id, updatedAt: time(value["at"]), rev: value["rev"] as? Int ?? 0, body: text(value["body"]))
}
func written(_ item: SyncItem) -> [String] { [item.key, SyncTime.text(item.updatedAt), item.body ?? "deleted"] }
func written(_ action: SyncAction) -> [String] {
    switch action {
    case .putCard(let card): return ["put_card", card.id, card.encode()]
    case .removeCard(let id): return ["remove_card", id]
    case .tick(let plan, let task, let done): return ["tick", plan, task, "\(done)"]
    case .writeNote(let title, let text, let replacing): return ["write_note", title, text, replacing ?? ""]
    case .keepCopy(let title, let text): return ["keep_copy", title, text]
    case .trashNote(let title): return ["trash_note", title]
    case .takeScan(let scan): return ["take_scan", scan.id, scan.title, scan.subject ?? "", scan.pages.map { "\($0.count)" }.joined(separator: ",")]
    }
}
let recording = CommandLine.arguments.contains("--states")
for scenario in rows(planner["cases"]) {
    let name = scenario["name"] as! String
    var state = SyncState(device: "k3v9x2ab"), local = SyncSnapshot(), sending: SyncSending?, ids = 0
    func newID() -> String { ids += 1; return "note-\(ids)" }
    func same(_ found: [[String]], _ expected: Any?, _ what: String) {
        let expected = (expected as! [[String]]).map { $0.map { text($0)! } }
        check(found == expected, "\(name): \(what)")
        if found != expected { print("   expected \(expected)\n   found    \(found)") }
    }
    for (index, step) in rows(scenario["steps"]).enumerated() {
        let what = "step \(index + 1), \(step["do"]!)", now = step["now"].map(time) ?? 0
        if let value = step["local"] { local = snapshot(value, device: state.device) }
        switch step["do"] as! String {
        case "changes":
            sending = SyncPlanner.changes(in: local, state: state, now: now, afterFetch: step["after_fetch"] as! Bool, newID: newID)
            state = sending!.state
            same(sending!.left.map(written), step["send"], what)
        case "answer":
            let results = rows(step["results"]).map { SyncResult(key: $0["key"] as! String, status: SyncResult.Status(rawValue: $0["status"] as! String)!, rev: $0["rev"] as? Int ?? 0, current: ($0["current"] as? [String: Any]).map(item)) }
            let (next, actions) = SyncPlanner.sent(sending!.nextBatch, answer: SyncPushReply(rev: 0, epoch: 1, results: results), sending: sending!, snapshot: local, now: now, newID: newID)
            (sending, state) = (next, next.state)
            same(actions.map(written), step["actions"], what)
            check(next.left.map(\.key) == step["left"] as? [String] ?? [], "\(name): \(what), what is left")
        case "fetch":
            let since = step["since"] as? Int ?? state.fetchFrom
            check(since == state.fetchFrom || step["is_next"] != nil, "\(name): \(what) starts at \(state.fetchFrom)")
            let reply = SyncPullReply(rev: step["rev"] as! Int, more: step["more"] as? Bool ?? false, epoch: step["epoch"] as? Int ?? 1, usedBytes: step["used"] as? Int, limitBytes: nil, items: rows(step["items"]).map(item))
            let result = SyncPlanner.apply(reply, since: since, state: state, snapshot: local, now: now, newID: newID)
            state = result.state
            same(result.actions.map(written), step["actions"], what)
            check(result.next == step["next"] as? Int, "\(name): \(what), next is \(String(describing: result.next))")
            check(result.wasDeletedElsewhere == (step["deleted_elsewhere"] as? Bool ?? false), "\(name): \(what), deleted elsewhere")
        case "scan_done": state = SyncPlanner.scanDone(step["scan"] as! String, state: state, now: now)
        case "withdraw": state = SyncPlanner.withdraw(SyncGroup(rawValue: step["group"] as! String)!, state: state, now: now)
        case "try_again": state = SyncPlanner.tryAgain(state)
        case "lose_state": state = SyncState(device: state.device)
        default: check(false, "\(name): \(what) is not a step")
        }
        if let expected = step["not_sent"] as? [String: Int] {
            check(Dictionary(uniqueKeysWithValues: state.notSent.map { ($0.key.rawValue, $0.value) }) == expected, "\(name): \(what), not sent \(state.notSent)")
        }
        // Between two steps the app may be closed: what was saved is all there is.
        if step["more"] == nil, step["next"] == nil {
            let read = SyncState.decode(state.encode())
            check(read?.encode() == state.encode(), "\(name): \(what), the state file reads back")
            if let read { state = read }
        }
    }
    if recording { print("STATE\t\(name)\t\(state.encode())") } else { check(state.encode() == scenario["state"] as? String, "\(name): the state at the end") }
}

// MARK: The state file and pushes
for damaged in ["", "{", "[]", #"{"v":2}"#, #"{"v":1,"device":"k3v9x2ab"}"#, SyncState(device: "k3v9x2ab").encode().replacingOccurrences(of: "\"items\":{}", with: "\"items\":{\"card/a\":{\"hash\":5}}")] {
    check(SyncState.decode(damaged) == nil, "a damaged state file: \(damaged)")
}
check(SyncState.decode(SyncState(device: "k3v9x2ab", epoch: 3).encode()) == SyncState(device: "k3v9x2ab", epoch: 3), "a new state file")

var many = SyncSnapshot()
many.cards = (0..<450).map { number in
    let body = SyncCard(StudyCard(front: "Front \(number)", back: String(repeating: "b", count: 4000), subject: "S", createdAt: SyncTime.date(0), due: SyncTime.date(0)))
    return body
}
var full = SyncPlanner.changes(in: many, state: SyncState(device: "k3v9x2ab"), now: 5000, afterFetch: false)
check(full.left.isEmpty, "nothing is sent before everything was fetched once")
full = SyncPlanner.changes(in: many, state: full.state, now: 5000, afterFetch: true)
check(full.left.count == 450 && full.nextBatch.count == 200, "at most 200 items in one push")
let first = full.nextBatch
let half = SyncPlanner.sent(first, answer: SyncPushReply(rev: 100, epoch: 1, results: first.prefix(100).map { SyncResult(key: $0.key, status: .ok, rev: 1) }), sending: full, snapshot: many, now: 5000).sending
check(half.left.count == 350 && half.nextBatch.first == first[100], "what got no answer goes again")
let silent = SyncPlanner.sent(first, answer: SyncPushReply(rev: 100, epoch: 1, results: []), sending: full, snapshot: many, now: 5000).sending
check(silent.left.count == 250 && silent.state.items.values.allSatisfy { $0.change != nil }, "an empty answer does not go round in circles, and nothing counts as sent")
many.notes = (0..<8).map { SyncNote(title: "Note \($0)", text: String(repeating: "x", count: 250_000 + $0), modified: 1000) }
many.notes!.append(SyncNote(title: "Too long", text: String(repeating: "x", count: 300_000), modified: 1000))
var notesOnly = SyncState(device: "k3v9x2ab")
notesOnly = SyncPlanner.changes(in: SyncSnapshot(notes: many.notes), state: notesOnly, now: 5000, afterFetch: false).state
let heavy = SyncPlanner.changes(in: SyncSnapshot(notes: many.notes), state: notesOnly, now: 5000, afterFetch: true)
check(heavy.left.count == 8 && heavy.nextBatch.count == 4 && heavy.state.notSent == [.size: 1], "at most 1.2 MB in one push, and a note that is too long is counted")
check(SyncItem.push(heavy.nextBatch, epoch: 1).utf8.count <= SyncLimits.bytesPerPush + 100, "the size of a push")

// MARK: Send to my phone (PhoneSyncTests.swift)
await testPhoneSync()

print("\(passes) passed, \(failures) failed")
exit(failures == 0 ? 0 : 1)
