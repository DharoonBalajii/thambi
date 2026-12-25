import Foundation
import CryptoKit
import PDFKit
var failures = 0, passes = 0
func check(_ ok: Bool, _ name: String) { if ok { passes += 1 } else { failures += 1; print("FAIL:", name) } }

enum ThambiDrawingCheck { static let modelSource = StudySocial.modelDrawingSource("heart") }

// MARK: Marks format
check(StudyAnswerFormat.detected(in: "Explain deadlock for 5 marks") == .fiveMarks, "for 5 marks")
check(StudyAnswerFormat.detected(in: "write a 10-mark answer on paging") == .tenMarks, "10-mark")
check(StudyAnswerFormat.detected(in: "2 marks: define entropy") == .twoMarks, "2 marks")
check(StudyAnswerFormat.detected(in: "16m answer on transformers") == .sixteenMarks, "16m answer")
check(StudyAnswerFormat.detected(in: "a 16m tall tower") == nil, "16m without answer is metres")
check(StudyAnswerFormat.detected(in: "13 marks question on BJT") == .tenMarks, "13 marks closest")
check(StudyAnswerFormat.detected(in: "explain paging in 5 minutes") == nil, "minutes are not marks")
check(StudyAnswerFormat.detected(in: "what is a primary key") == nil, "no marks")
check(StudyAnswerFormat.detected(in: "100 marks exam tips") == nil, "100 marks not an answer length")
check(StudyAnswerFormat.normal.instruction == nil && StudyAnswerFormat.tenMarks.instruction!.contains("10-mark"), "instructions")
check(StudyAnswerFormat.twoMarks.maximumOutputTokens < StudyAnswerFormat.sixteenMarks.maximumOutputTokens, "longer answers get more room")
let marksEdges: [(String, Int?)] = [("FOR 13 MARKS", 10), ("10 - marks", 10), ("3 marks and 16 marks", 2), ("0 marks", nil), ("25 marks", 16), ("26 marks", nil), ("Q5 marks", nil), ("_5 marks", nil), ("5 marks விடை", 5), ("விடை5 marks", nil), ("5 marksவிடை", nil), ("௫ marks", nil), ("", nil)]
for (question, marks) in marksEdges { check(StudyAnswerFormat.detected(in: question)?.rawValue == marks, "marks in \(question)") }

// MARK: Cost
let cost = StudyCost.rupees(input: 2_000, cached: 1_000, cacheWrite: 0, output: 300)
check(abs(cost - (2_000 * 0.10 + 1_000 * 0.01 + 300 * 0.50) / 1_000_000 * 94) < 1e-9, "cost formula")
check(StudyCost.label(rupees: 0.004) == "under ₹0.01" && StudyCost.label(rupees: 0.034) == "₹0.03", "cost label")

// MARK: Passage on its page
let page = "Unit 3\nTransactions\n\nA transaction is a unit\nof work that is atomic, consistent,\n  isolated and durable. Logs make recovery possible."
let passage = "A transaction is a unit of work that is atomic, consistent, isolated and durable."
if let range = StudyLibrary.passageRange(of: passage, inPageText: page) {
    let found = (page as NSString).substring(with: range)
    check(found.hasPrefix("A transaction") && found.hasSuffix("durable."), "passage found across line breaks (\(found))")
} else { check(false, "passage found across line breaks") }
let joined = "Earlier text joined on. " + passage
check(StudyLibrary.passageRange(of: joined, inPageText: page) != nil, "passage with an unseen start still found")
check(StudyLibrary.passageRange(of: passage, inPageText: "") == nil, "page with no text layer")
check(StudyLibrary.passageRange(of: "short", inPageText: page) == nil, "too short to place")
check(StudyLibrary.passageRange(of: "Kirchhoff current law says the currents into a node add to zero.", inPageText: page) == nil, "other passage not found")
let upper = StudyLibrary.passageRange(of: passage.uppercased(), inPageText: page)
check(upper != nil, "case does not matter")

// MARK: FSRS
let start = Date(timeIntervalSince1970: 1_800_000_000)
let fresh = StudyCard(front: "What is 3NF?", back: "No transitive dependency.", subject: "DBMS")
let good1 = FSRS.review(fresh, rating: .good, at: start)
check(abs(good1.stability - 3.7145) < 1e-6 && good1.state == .review, "new card good stability")
check(Int((good1.due.timeIntervalSince(start) / 86_400).rounded()) == 4, "new card good due in 4 days")
check(FSRS.scheduledDays(for: fresh, rating: .easy, at: start) == 14, "new card easy 14 days")
check(FSRS.scheduledDays(for: fresh, rating: .hard, at: start) == 1, "new card hard 1 day")
let again1 = FSRS.review(fresh, rating: .again, at: start)
check(again1.state == .learning && abs(again1.due.timeIntervalSince(start) - 600) < 1, "again comes back in 10 minutes")
check(abs(FSRS.intervalDays(stability: 7) - 7) < 1e-9, "interval at 90% equals stability")
check(abs(FSRS.retrievability(elapsedDays: 7, stability: 7) - 0.9) < 1e-9, "retrievability 90% at stability")
let later = start.addingTimeInterval(4 * 86_400)
let good2 = FSRS.review(good1, rating: .good, at: later)
check(good2.stability > 14 && good2.stability < 16, "second good review grows stability (\(good2.stability))")
check(abs(good2.difficulty - good1.difficulty) < 1e-9, "good keeps difficulty")
let lapse = FSRS.review(good2, rating: .again, at: later.addingTimeInterval(20 * 86_400))
check(lapse.state == .relearning && lapse.lapseCount == 1 && lapse.stability < good2.stability, "forgetting a review card")
check(lapse.difficulty > good2.difficulty, "forgetting raises difficulty")
let relearned = FSRS.review(lapse, rating: .good, at: later.addingTimeInterval(20 * 86_400 + 600))
check(relearned.state == .review && relearned.due > later.addingTimeInterval(21 * 86_400 - 1), "relearned card goes back to review")
for card in [fresh, good1, good2, lapse] {
    let h = FSRS.scheduledDays(for: card, rating: .hard, at: later), g = FSRS.scheduledDays(for: card, rating: .good, at: later), e = FSRS.scheduledDays(for: card, rating: .easy, at: later)
    check(h <= g && g < e, "hard <= good < easy (\(h) \(g) \(e))")
}
check(FSRS.label(for: fresh, rating: .again, at: start) == "10 min" && FSRS.label(for: fresh, rating: .good, at: start) == "4 days", "labels")
var veteran = good2; veteran.stability = 400
check(FSRS.scheduledDays(for: veteran, rating: .easy, at: later) <= 3 * 365, "interval capped")

// MARK: Quiz and card parsing
let quizText = """
Q: What is a transaction?
A: A unit of work that is atomic, consistent,
isolated and durable.
S: 2

**Q:** Why are logs kept?
**A:** So the database can recover after a crash.
**S:** 9

Q: A question with no answer
"""
let quiz = StudyPractice.parseQuiz(quizText, sourceCount: 4)
check(quiz.count == 2, "two complete questions (\(quiz.count))")
check(quiz.first?.answer == "A unit of work that is atomic, consistent, isolated and durable.", "wrapped answer joined")
check(quiz.first?.sourceNumber == 2 && quiz.last?.sourceNumber == nil, "source numbers checked against the list")
check(quiz.last?.question == "Why are logs kept?", "bold keys read")
let cards = StudyPractice.parseCards("FRONT: Ohm's law\nBACK: V = IR\nS: 1\n\nFRONT: KCL\nBACK: currents into a node sum to zero\nS: [3]", sourceCount: 3)
check(cards.count == 2 && cards[1].sourceNumber == 3 && cards[0].back == "V = IR", "cards parsed")
let verdict = StudyPractice.parseVerdict("VERDICT: Partly\nFEEDBACK: You named atomicity but missed durability.")
check(verdict?.verdict == .partly && verdict?.feedback.hasPrefix("You named") == true, "verdict parsed")
check(StudyPractice.parseVerdict("I think this is fine") == nil, "unreadable verdict")
check(StudyPractice.parseVerdict("VERDICT: incorrect\nFEEDBACK: x")?.verdict == .wrong, "incorrect means wrong")

// MARK: Sampling
let items = Array(0..<100)
let sample = StudyPractice.spreadSample(items, count: 5, seed: 7)
check(sample.count == 5 && sample == StudyPractice.spreadSample(items, count: 5, seed: 7), "same seed same sample")
check(zip(sample, sample.dropFirst()).allSatisfy { $0 < $1 } && sample.last! >= 80, "sample spread across the material")
check(StudyPractice.spreadSample([1, 2], count: 5, seed: 1) == [1, 2], "small list returned whole")
check(StudyPractice.isQuizWorthy(String(repeating: "Normalisation removes redundancy from tables in a database. ", count: 5)), "real text worth a quiz")
check(!StudyPractice.isQuizWorthy("1.1 Intro ........ 3\n1.2 Keys ....... 7\n1.3 Joins ...... 9"), "contents page not worth a quiz")

// MARK: Cards as a file (the same table as CardExportTests.cs)
func fileCard(_ front: String, _ back: String, _ subject: String = "OS") -> StudyCard {
    var card = StudyCard(front: front, back: back, subject: subject)
    card.due = Date(timeIntervalSince1970: 1_800_000_000)
    return card
}
let cardFields: [(name: String, text: String, anki: String, csv: String)] = [
    ("plain", "Define work", "Define work", "Define work"),
    ("comma", "a, b", "a, b", "\"a, b\""),
    ("quotes", "say \"hi\"", "\"say \"\"hi\"\"\"", "\"say \"\"hi\"\"\""),
    ("accent on a quote", "\"\u{301}", "\"\"\"\u{301}\"", "\"\"\"\u{301}\""),
    ("tab", "a\tb", "\"a\tb\"", "a\tb"),
    ("line breaks", "one\r\ntwo\rthree\nfour", "\"one\ntwo\nthree\nfour\"", "\"one\ntwo\nthree\nfour\""),
    ("comment", "#include <stdio.h>", "\"#include <stdio.h>\"", "#include <stdio.h>"),
    ("html", "<b> & <br>", "<b> & <br>", "<b> & <br>"),
    ("formula in a cell", "=HYPERLINK(\"x\",\"y\")", "\"=HYPERLINK(\"\"x\"\",\"\"y\"\")\"", "\"'=HYPERLINK(\"\"x\"\",\"\"y\"\")\""),
    ("plus", "+1", "+1", "'+1"),
    ("minus", "-1", "-1", "'-1"),
    ("at", "@SUM(A1)", "@SUM(A1)", "'@SUM(A1)"),
    ("tab first", "\t=1", "\"\t=1\"", "'\t=1"),
    ("return first", "\r=1", "\"\n=1\"", "\"'\n=1\""),
    ("not a formula", "a=b", "a=b", "a=b"),
    ("letters", "ஒளிச்சேர்க்கை é", "ஒளிச்சேர்க்கை é", "ஒளிச்சேர்க்கை é"),
    ("mathematics", "$x^2$ costs $5", "x² costs $5", "x² costs $5"),
    ("empty", "", "", ""),
]
let india = TimeZone(identifier: "Asia/Kolkata")!
for field in cardFields {
    check(CardExport.anki([fileCard(field.text, "b")], deck: "OS") == "#separator:tab\n#html:false\n#deck:OS\n#columns:Front\tBack\n\(field.anki)\tb\n", "Anki, \(field.name)")
    check(CardExport.anki([fileCard("a", field.text)], deck: "OS").hasSuffix("\na\t\(field.anki)\n"), "Anki back, \(field.name)")
    check(CardExport.csv([fileCard(field.text, "b")], timeZone: india) == "\u{FEFF}Front,Back,Subject,Due\r\n\(field.csv),b,OS,2027-01-15\r\n", "spreadsheet, \(field.name)")
}
check(CardExport.anki([], deck: " My\n Sub ") == "#separator:tab\n#html:false\n#deck:My Sub\n#columns:Front\tBack\n", "a deck name is one line")
check(CardExport.anki([], deck: " ").contains("#deck:Thambi\n"), "a deck has a name")
check(CardExport.anki([fileCard("a", "b", "OS"), fileCard("c", "d", "My\tSub")], deck: nil)
    == "#separator:tab\n#html:false\n#deck column:3\n#columns:Front\tBack\tDeck\na\tb\tOS\nc\td\tMy Sub\n", "all subjects, each in its own deck")
check(CardExport.csv([fileCard("a", "b", "-OS")], timeZone: india).hasSuffix("a,b,'-OS,2027-01-15\r\n"), "a subject is not a formula either")
var lateCard = fileCard("a", "b"); lateCard.due = Date(timeIntervalSince1970: 1_800_045_000)
check(CardExport.csv([lateCard], timeZone: india).contains("2027-01-16") && CardExport.csv([lateCard], timeZone: TimeZone(identifier: "UTC")!).contains("2027-01-15"), "due on the student's day, not on London's")
check(Array(CardExport.csv([]).utf8.prefix(3)) == [0xEF, 0xBB, 0xBF], "Excel is told that it is UTF-8")

// MARK: A note as a PDF (the rules and the note are also in NotePdfTests.cs)
check(NotePDF.withReadableFormulas("so $x^2$ is\n```\necho $a_1$ $b\n```\n$y_1$") == "so x² is\n```\necho $a_1$ $b\n```\ny₁", "formulas are readable, code is left alone")
let widthTable: [([Double], Double, [Double])] = [([50, 60], 480, [50, 60]), ([500, 60], 480, [420, 60]), ([500, 600], 480, [240, 240]), ([100, 900, 200], 600, [100, 300, 200]), ([], 480, [])]
for (needed, available, widths) in widthTable { check(NotePDF.columnWidths(needed: needed, available: available) == widths, "column widths \(needed)") }
check(NotePDF.readsFromTheRight("سلام world") && NotePDF.readsFromTheRight("1. سلام") && !NotePDF.readsFromTheRight("world سلام") && !NotePDF.readsFromTheRight("12") && !NotePDF.readsFromTheRight("ஒளி"), "where a line starts")

let pdfNote = """
# Photosynthesis
Plants make food with **light**, *water* and `CO2`, see [the page](https://example.com/leaf). The rate is $v = k_1$.
## Steps
1. Light reactions
- in the grana
2. Calvin cycle
> Learn both.

| Stage | Where it happens |
|---|---|
| Light | Thylakoid |
| Calvin | Stroma |

```python
def leaf():
\treturn "sugar"
```
$$E = mc^2$$
---
ஒளிச்சேர்க்கை தாவரங்களில் நடக்கிறது. प्रकाश संश्लेषण पौधों में होता है। یہ روشنی ہے
"""
/// Every /ActualText in the PDF's structure: what searching, copying and screen readers go by.
func lettersKept(in data: Data) -> String {
    guard let provider = CGDataProvider(data: data as CFData), let file = CGPDFDocument(provider), let catalog = file.catalog else { return "" }
    var found = "", root: CGPDFDictionaryRef?
    func read(_ element: CGPDFDictionaryRef, depth: Int) {
        var string: CGPDFStringRef?, child: CGPDFDictionaryRef?, children: CGPDFArrayRef?
        if CGPDFDictionaryGetString(element, "ActualText", &string), let string, let text = CGPDFStringCopyTextString(string) { found += (text as String) + "\n" }
        guard depth < 8 else { return }
        if CGPDFDictionaryGetDictionary(element, "K", &child), let child { read(child, depth: depth + 1) }
        if CGPDFDictionaryGetArray(element, "K", &children), let children {
            for index in 0..<CGPDFArrayGetCount(children) where CGPDFArrayGetDictionary(children, index, &child) { if let child { read(child, depth: depth + 1) } }
        }
    }
    withExtendedLifetime(file) { if CGPDFDictionaryGetDictionary(catalog, "StructTreeRoot", &root), let root { read(root, depth: 0) } }
    return found
}
if let made = NotePDF.data(markdown: pdfNote, title: "Photosynthesis"), let file = PDFDocument(data: made), let first = file.page(at: 0) {
    let text = first.string ?? ""
    check(file.pageCount == 1 && first.bounds(for: .mediaBox).size == CGSize(width: 595, height: 842), "a short note is one A4 page")
    check(file.documentAttributes?[PDFDocumentAttribute.titleAttribute] as? String == "Photosynthesis", "the PDF has the note's title")
    for words in ["Photosynthesis", "Plants make food with light, water and CO2", "v = k₁", "1. Light reactions", "• in the grana", "2. Calvin cycle", "Learn both.", "Stage", "Where it happens", "Thylakoid", "def leaf():", "return \"sugar\"", "E = mc²"] {
        check(text.contains(words), "the PDF keeps \"\(words)\"")
    }
    // PDFKit gives the drawn signs back one by one; the letters they stand for are kept beside them.
    let letters = lettersKept(in: made)
    for words in ["ஒளிச்சேர்க்கை", "தாவரங்களில்", "प्रकाश", "पौधों", "روشنی", "है।"] { check(letters.contains(words), "the PDF keeps the letters of \(words)") }
    check(!text.contains("**") && !text.contains("|") && !text.contains("```") && !text.contains("$"), "no Markdown signs in the PDF")
    check(first.annotations.contains { $0.url?.absoluteString == "https://example.com/leaf" }, "a link stays a link")
    if let folder = ProcessInfo.processInfo.environment["THAMBI_RENDER_DIR"] { try? made.write(to: URL(fileURLWithPath: folder).appendingPathComponent("note.pdf")) }
} else { check(false, "a note becomes a PDF") }
let longNote = "# Long\n\n" + (1...400).map { "Sentence number \($0) of a long note that goes on over several pages.\n" }.joined(separator: "\n") + "\n| a | b |\n|---|---|\n" + (1...120).map { "| row \($0) | \(String(repeating: "word ", count: 30)) |\n" }.joined()
if let made = NotePDF.data(markdown: longNote, title: "Long"), let file = PDFDocument(data: made) {
    let pages = (0..<file.pageCount).map { file.page(at: $0)?.string ?? "" }
    check(file.pageCount > 10 && pages.enumerated().allSatisfy { $0.element.contains("\($0.offset + 1)") }, "a long note goes on over numbered pages")
    let whole = pages.joined(separator: " ")
    check((1...400).allSatisfy { whole.contains("Sentence number \($0) of") } && (1...120).allSatisfy { whole.contains("row \($0)") }, "nothing is lost at the end of a page")
} else { check(false, "a long note becomes a PDF") }
for odd in ["", "|" + String(repeating: "a|", count: 40), "# " + String(repeating: "Donaudampfschiff", count: 60), "| a |\n|---|\n| " + String(repeating: "many words ", count: 2_000) + " |", "```\n" + String(repeating: "x", count: 3_000)] {
    check(NotePDF.data(markdown: odd, title: "").flatMap(PDFDocument.init(data:)).map { $0.pageCount >= 1 } == true, "an odd note is still a PDF")
}

// MARK: Friends
let me = StudyProfile(name: "Dharoon"), asha = UUID()
let focusStart = Date(timeIntervalSince1970: 1_800_000_000)
var focus = StudyStatus(activity: .focusing, subject: "DBMS", startedAt: focusStart, endsAt: focusStart.addingTimeInterval(1_500), sentAt: focusStart)
check(focus.line(at: focusStart.addingTimeInterval(780)) == "Focusing on DBMS, 12 min left", "focus status line (\(focus.line(at: focusStart.addingTimeInterval(780))))")
check(StudyStatus(activity: .practising, subject: "Physics", startedAt: focusStart).line(at: focusStart.addingTimeInterval(480)) == "Practising Physics for 8 min", "practising line")
check(StudyStatus().line() == "Online" && !StudyStatus().isStudying && focus.isStudying, "online line")
var ashaFriend = StudyFriend(id: asha, name: "Asha", token: "t", status: focus)
check(ashaFriend.isOnline(at: focusStart.addingTimeInterval(60), connected: true), "fresh status is online")
check(!ashaFriend.isOnline(at: focusStart.addingTimeInterval(600), connected: true), "stale status is offline")
check(!ashaFriend.isOnline(at: focusStart.addingTimeInterval(60), connected: false), "not connected is offline")
let wire = StudyWire.message(StudyMessage(from: me.id, to: asha, text: "hi", attachment: .cards(subject: "DBMS", cards: [.init(front: "f", back: "b")])))
check(StudyWire.decoded(wire.encoded()!) == wire, "message survives the wire")
check((0..<500).allSatisfy { _ in let w = StudyWire.message(StudyMessage(from: me.id, to: asha, text: "x")); return StudyWire.decoded(w.encoded()!) == w }, "message time survives the wire every time")
check(StudyWire.decoded(StudyWire.hello(profile: me, token: "abc").encoded()!) == .hello(profile: me, token: "abc"), "hello survives the wire")
check(StudyWire.decoded(Data("not json".utf8)) == nil && StudyWire.decoded(Data(count: 700_000)) == nil, "bad and oversized packets dropped")
check(StudyWire.message(StudyMessage(from: me.id, to: asha, text: String(repeating: "x", count: 700_000))).encoded() == nil, "oversized message not sent")
var hostile = StudyMessage(from: asha, to: me.id, text: String(repeating: "a", count: 9_000), attachment: .cards(subject: "  Big   deck ", cards: Array(repeating: .init(front: "f", back: "b"), count: 500)))
hostile.isDelivered = true; hostile.isRead = true
let cleanMessage = StudySocial.sanitized(hostile)
check(cleanMessage.text.count == 4_000 && !cleanMessage.isRead && !cleanMessage.isDelivered, "incoming text capped and flags reset")
if case .cards(let subject, let kept)? = cleanMessage.attachment { check(subject == "Big deck" && kept.count == 200, "incoming cards capped") } else { check(false, "incoming cards capped") }
check(StudySocial.cleanedName("  Asha \n  R  ") == "Asha R" && StudySocial.cleanedName(String(repeating: "n", count: 90)).count == 40, "names cleaned")
let thread = [StudyMessage(from: asha, to: me.id, sentAt: focusStart.addingTimeInterval(5), text: "2"), StudyMessage(from: me.id, to: asha, sentAt: focusStart, text: "1"), StudyMessage(from: UUID(), to: me.id, text: "other")]
check(StudySocial.conversation(with: asha, in: thread).map(\.text) == ["1", "2"], "conversation in order, one friend only")
check(StudySocial.unreadCount(from: asha, in: thread) == 1, "unread count")
let idle = StudyFriend(id: UUID(), name: "Bala", token: "t", status: StudyStatus(sentAt: focusStart)), away = StudyFriend(id: UUID(), name: "Arun", token: "t")
check(StudySocial.sorted([away, idle, ashaFriend], connected: [asha, idle.id], at: focusStart.addingTimeInterval(30)).map(\.name) == ["Asha", "Bala", "Arun"], "studying friends first")
check(ThambiDrawingCheck.modelSource == "type: model\nmodel: heart", "model share source")
check(StudySocial.agoLabel(focusStart, now: focusStart.addingTimeInterval(400)) == "6 min ago", "ago label")

// MARK: Planner
let cal = Calendar(identifier: .gregorian)
let day0 = cal.date(from: DateComponents(year: 2026, month: 11, day: 17))!
func dayKey(_ offset: Int) -> String { StudyDay.key(for: cal.date(byAdding: .day, value: offset, to: day0)!, calendar: cal) }
check(dayKey(0) == "2026-11-17" && StudyDay.date(fromKey: "2026-11-17", calendar: cal) == day0, "day keys")
check(StudyStreak.compute(activeDays: [dayKey(0), dayKey(-1), dayKey(-2), dayKey(-5)], today: day0, calendar: cal) == (3, 3), "streak counts back from today")
check(StudyStreak.compute(activeDays: [dayKey(-1), dayKey(-2)], today: day0, calendar: cal).current == 2, "streak survives until today is studied")
check(StudyStreak.compute(activeDays: [dayKey(-3), dayKey(-4), dayKey(-5), dayKey(-6)], today: day0, calendar: cal) == (0, 4), "broken streak, longest kept")
check(StudyTimerRules.clockLabel(seconds: 1_499) == "24:59" && StudyTimerRules.durationLabel(minutes: 80) == "1 h 20 min", "timer labels")
// Minutes of a focus session. Before, all of them went to the day it ended on, asleep or not.
func at(_ hour: Int, _ minute: Int, _ second: Int = 0, day: Int = 0) -> Date {
    cal.date(byAdding: DateComponents(day: day, hour: hour, minute: minute, second: second), to: day0)!
}
func credit(_ from: Date, _ to: Date, awake: Double? = nil, planned: Int = 25) -> [String] {
    StudyTimerRules.credit(from: from, to: to, awakeSeconds: awake ?? to.timeIntervalSince(from), plannedMinutes: planned, calendar: cal).map { "\($0.day) \($0.minutes)" }
}
check(credit(at(20, 0), at(20, 25)) == ["2026-11-17 25"], "a whole session counts for its day")
check(credit(at(20, 0), at(20, 25), awake: 1_498.6) == ["2026-11-17 25"], "clocks a second apart cost no minute")
check(credit(at(20, 0), at(20, 7, 50)) == ["2026-11-17 7"], "stopping early counts whole minutes")
check(credit(at(20, 0), at(20, 0, 40)).isEmpty, "less than a minute counts nothing")
check(credit(at(23, 50), at(0, 15, day: 1)) == ["2026-11-17 10", "2026-11-18 15"], "a session over midnight counts for both days")
check(credit(at(23, 59, 50), at(0, 24, 50, day: 1)) == ["2026-11-18 25"], "a few seconds before midnight are not a study day")
check(credit(at(20, 0), at(20, 25), awake: 300) == ["2026-11-17 5"], "time asleep is not study")
check(credit(at(23, 50), at(0, 15, day: 1), awake: 420) == ["2026-11-17 7"], "asleep before midnight: nothing for the next day")
check(credit(at(20, 0), at(20, 25), awake: 90_000) == ["2026-11-17 25"], "never more than was planned")
check(credit(at(20, 0), at(19, 0), awake: 600) == ["2026-11-17 10"], "a clock set back does no harm")
check((0...25).allSatisfy { StudyTimerRules.remainingSeconds(until: at(20, 25), at: at(20, 0).addingTimeInterval(Double($0) + ($0 % 2 == 0 ? 0.0004 : -0.0004))) == 1_500 - $0 }, "the clock shows every second once")
check(StudyTimerRules.remainingSeconds(until: at(20, 0), at: at(20, 1)) == 0, "never below zero")

// Ticking a plan task counts once, as on the phone. Before, every tick counted.
var ticked: Set<String> = ["old"], everTicked: Set<String>?
func tick(_ task: String, _ isDone: Bool) -> Bool { StudyPlanProgress.tick(task, isDone: isDone, done: &ticked, everTicked: &everTicked) }
check(tick("a", true) && ticked == ["old", "a"], "the first tick counts")
check(!tick("a", true) && !tick("a", false) && ticked == ["old"], "ticking twice and taking it back count nothing")
check(!tick("a", true) && ticked == ["old", "a"], "ticking it again counts nothing")
check(!tick("old", false) && !tick("old", true), "a task ticked before this was kept was counted then")
check(tick("b", true), "another task counts")
let paper = """
ANNA UNIVERSITY Nov/Dec 2023
PART A
1. Define normalisation. (2)
2. What is a transaction? [2 marks]
PART B
11. (a) Explain the ACID properties of a transaction with examples. (16)
Or
(b) Discuss deadlock handling in databases with a neat diagram. (16)
"""
let paperQuestions = StudyPapers.questions(inPaperText: paper, paperTitle: "DBMS 2023")
check(paperQuestions.count == 4, "four questions found (\(paperQuestions.count))")
check(paperQuestions.first?.marks == 2 && paperQuestions.first?.text == "Define normalisation." && paperQuestions.first?.year == "2023", "marks, text and year read")
check(paperQuestions.last?.marks == 16 && paperQuestions.last?.text.hasPrefix("Discuss deadlock") == true, "sub-part read")
let older = StudyPapers.questions(inPaperText: "1. Explain ACID properties of transactions. (16)\n2. Explain B+ tree indexing with an example. (10)", paperTitle: "DBMS 2022")
let repeated = StudyPapers.repeatedQuestions(paperQuestions + older)
check(repeated.first?.askedCount == 2 && repeated.first?.years == ["2022", "2023"] && repeated.first?.text.contains("ACID") == true, "repeat found across years")
let mapped = StudyPapers.applyUnitMapping("1 | Unit 3 Transactions | ACID properties\n2 | other | x", to: repeated, units: ["Unit 1 Design", "Unit 3 Transactions"])
check(mapped[0].unit == "Unit 3 Transactions" && mapped[0].topic == "ACID properties" && mapped[1].unit == nil, "units mapped")
check(StudyPapers.unitWeights(mapped, units: ["Unit 1 Design", "Unit 3 Transactions"]).first?.unit == "Unit 3 Transactions", "heaviest unit first")
let exam = cal.date(byAdding: .day, value: 12, to: day0)!
let plan = StudyPlanBuilder.plan(units: [("U1", 0), ("U2", 32), ("U3", 10)], today: day0, examDate: exam, calendar: cal)
check(plan.count == 12, "one entry per day to the exam")
check(plan.last?.tasks.contains(StudyPlanTask(kind: .fullRevision)) == true, "last day is full revision")
check(["U1", "U2", "U3"].allSatisfy { unit in plan.contains { $0.tasks.contains(StudyPlanTask(kind: .learn, unit: unit)) } }, "every unit is learned")
check(plan.filter { $0.tasks.contains(StudyPlanTask(kind: .learn, unit: "U2")) }.count > plan.filter { $0.tasks.contains(StudyPlanTask(kind: .learn, unit: "U1")) }.count, "heavier unit gets more days")
check(plan.contains { $0.tasks.contains(StudyPlanTask(kind: .revise, unit: "U1")) }, "units are revised")
check(StudyPlanBuilder.plan(units: [("U1", 1)], today: day0, examDate: day0, calendar: cal).isEmpty, "no plan for an exam today")
check(StudyPlanBuilder.plan(units: [("U1", 1), ("U2", 1)], today: day0, examDate: cal.date(byAdding: .day, value: 1, to: day0)!, calendar: cal).count == 1, "one day left still plans")

// MARK: Language
check(StudyLanguage.isMostlyIndianScript("டெட்லாக் என்றால் என்ன?") && StudyLanguage.isMostlyIndianScript("डेडलॉक क्या है"), "tamil and hindi script seen")
check(!StudyLanguage.isMostlyIndianScript("deadlock na enna?") && !StudyLanguage.isMostlyIndianScript("What is paging (பக்கம்)?"), "latin and mostly-latin text not")
check(StudyLanguage.english.instruction(answeringStudent: true).contains("english") && StudyLanguage.sameAsQuestion.instruction(answeringStudent: false).isEmpty, "language instructions")
check(StudyLanguage.tamil.instruction(answeringStudent: false).contains("tamil script"), "tamil instruction")

// MARK: Units, catching up, calendar
check(StudyUnits.parse("UNIT I - Relational Model\nkeys, joins\nUnit 2: Transactions\nACID\nunit 2: transactions") == ["UNIT I - Relational Model", "Unit 2: Transactions"], "units in a syllabus")
check(StudyUnits.parse("1. Sets\n- Graphs\n\nTrees") == ["Sets", "Graphs", "Trees"], "one unit per line")
check(StudyUnits.parse("United nations history").count == 1 && StudyUnits.parse("").isEmpty, "a word starting with unit is not a unit number")
let toPlace = [RepeatedQuestion(text: "Explain transactions and recovery", askedCount: 2, years: [], marks: 10), RepeatedQuestion(text: "Draw a cat", askedCount: 1, years: [], marks: 2)]
let placedQuestions = StudyUnits.matchByWords(toPlace, units: ["Unit 1 Joins", "Unit 2 Transactions"])
check(placedQuestions[0].unit == "Unit 2 Transactions" && placedQuestions[1].unit == nil, "questions placed by words")
let d0 = cal.date(from: DateComponents(year: 2026, month: 11, day: 1))!
let dExam = cal.date(byAdding: .day, value: 12, to: d0)!
let basePlan = StudyPlanBuilder.plan(units: [("A", 1), ("B", 1), ("C", 1)], today: d0, examDate: dExam, calendar: cal)
let ticksForA = Set(basePlan.flatMap { day in day.tasks.filter { $0.kind == .learn && $0.unit == "A" }.map { $0.id(on: day.dayKey) } })
check(StudyPlanProgress.learnedUnits(in: basePlan, done: ticksForA) == ["A"], "learned units")
let d3 = cal.date(byAdding: .day, value: 4, to: d0)!
check(!StudyPlanProgress.missed(in: basePlan, done: ticksForA, todayKey: StudyDay.key(for: d3, calendar: cal)).isEmpty, "missed tasks")
let caught = StudyPlanProgress.catchUp(units: [("A", 1), ("B", 1), ("C", 1)], learned: ["A"], today: d3, examDate: dExam, calendar: cal)
check(caught.first?.dayKey == StudyDay.key(for: d3, calendar: cal) && caught.count == 8, "catch up starts today")
check(!caught.contains { $0.tasks.contains(StudyPlanTask(kind: .learn, unit: "A")) } && caught.contains { $0.tasks.contains(StudyPlanTask(kind: .revise, unit: "A")) }, "learned units only revised")
check(caught.contains { $0.tasks.contains(StudyPlanTask(kind: .learn, unit: "C")) }, "unlearned units kept")
let allKnown = StudyPlanProgress.catchUp(units: [("A", 1)], learned: ["A"], today: d3, examDate: dExam, calendar: cal)
check(allKnown.contains { $0.tasks.contains(StudyPlanTask(kind: .fullRevision)) } && allKnown.contains { $0.tasks.contains(StudyPlanTask(kind: .revise, unit: "A")) }, "everything learned still plans revision")
check(StudyPlanProgress.catchUp(units: [("A", 1)], learned: [], today: dExam, examDate: dExam, calendar: cal).isEmpty, "no plan on exam day")
let ics = StudyPlanProgress.calendarFile(subject: "OS, DBMS; லினக்ஸ்", days: basePlan, examDate: dExam, calendar: cal, stamp: d0)
check(ics.hasPrefix("BEGIN:VCALENDAR\r\n") && ics.hasSuffix("END:VCALENDAR\r\n") && ics.contains("OS\\, DBMS\\;"), "calendar file escaped")
check(ics.components(separatedBy: "\r\n").allSatisfy { $0.utf8.count <= 75 }, "calendar lines folded")
check(ics.components(separatedBy: "BEGIN:VEVENT").count - 1 == basePlan.filter { !$0.tasks.isEmpty }.count + 1, "one event per day plus the exam")

// MARK: Weak topics, mistakes, suggestions
let nowI = Date(timeIntervalSince1970: 1_800_000_000)
func attempt(_ topic: String, _ verdict: StudyAttempt.Verdict, daysAgo: Double = 0, q: String = UUID().uuidString, sure: Bool = false) -> StudyAttempt {
    StudyAttempt(at: nowI.addingTimeInterval(-daysAgo * 86_400), subject: "OS", topic: topic, question: q, expected: "e", studentAnswer: "s", verdict: verdict, wasSure: sure)
}
let mixed = [attempt("Paging", .wrong), attempt("Paging", .wrong), attempt("Paging", .partly), attempt("Threads", .correct), attempt("Threads", .wrong), attempt("Threads", .correct), attempt("Files", .wrong)]
let weakest = StudyInsights.weakTopics(mixed, now: nowI)
check(weakest.map(\.topic) == ["Paging", "Threads"], "weakest first, one answer is not enough")
check(weakest[0].percentRight == 17 && weakest[1].percentRight == 67, "percent right")
let oldMisses = StudyInsights.weakTopics([attempt("Old", .wrong, daysAgo: 90), attempt("Old", .wrong, daysAgo: 90), attempt("Old", .correct), attempt("Old", .correct)], now: nowI)
check(oldMisses.first!.weakness < 0.35, "old misses fade")
check(StudyInsights.weakTopics([], lapses: [("OS", "Cards", 3)], now: nowI).first?.topic == "Cards", "forgotten cards count")
check(StudyInsights.weakTopics([attempt("A", .wrong, sure: true), attempt("A", .correct), attempt("B", .wrong), attempt("B", .correct)], now: nowI).first?.topic == "A", "sure but wrong ranks higher")
check(StudyInsights.weakTopics(mixed, now: nowI, subject: "DBMS").isEmpty, "weak topics by subject")
let book = [attempt("T", .wrong, daysAgo: 2, q: "Q1"), attempt("T", .correct, daysAgo: 1, q: "q1"), attempt("T", .wrong, daysAgo: 1, q: "Q2"), attempt("T", .wrong, daysAgo: 0, q: "Q2")]
check(StudyInsights.mistakes(book).map(\.question) == ["Q2"], "answered right since is not a mistake, same question once")
check(StudyInsights.topic(of: "what is paging", units: ["Unit 1 Files", "Unit 2 Paging"], fallback: "Book") == "Unit 2 Paging" && StudyInsights.topic(of: "what is x", units: ["Unit 1 Files"], fallback: "Book") == "Book", "topic by unit else material")
check(StudyInsights.suggestions(dueCards: 0, weak: [], subjects: [], lastPractised: [:]) == [.addMaterials], "nothing yet")
let sugg = StudyInsights.suggestions(dueCards: 3, weak: weakest, subjects: ["OS", "DBMS"], lastPractised: ["OS": nowI])
check(sugg == [.review(count: 3), .weakTopic(subject: "OS", topic: "Paging"), .quiz(subject: "DBMS")], "suggestions in order")
check(StudyInsights.suggestions(dueCards: 0, weak: [], subjects: ["OS", "DBMS"], lastPractised: ["OS": nowI]) == [.quiz(subject: "DBMS")], "quiz the subject left longest")
check(StudyInsights.accuracy(mixed, days: 7, now: nowI) == (2, 7), "accuracy")
// The files a Windows PC writes and reads too: StudyStoresTests.cs has the same text.
func sameJSON<T: Codable>(_ type: T.Type, _ text: String) -> (value: T, isSame: Bool)? {
    guard let value = try? JSONDecoder().decode(type, from: Data(text.utf8)), let written = try? JSONEncoder().encode(value),
          let before = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? NSObject, let after = try? JSONSerialization.jsonObject(with: written) as? NSObject else { return nil }
    return (value, before == after)
}
let sharedAttempts = sameJSON([StudyAttempt].self, """
[
  {"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","at":785000000.5,"subject":"OS","topic":"Unit 2 Paging","question":"What is a page fault?","expected":"The page is not in memory.","studentAnswer":"பக்கம் இல்லை","verdict":"partly","sourceLabel":"Book, page 4","wasSure":true,"isResolved":false},
  {"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3302","at":785000060,"subject":"OS","topic":"Book","question":"What is a frame?","expected":"A block of memory.","studentAnswer":"","verdict":"wrong","wasSure":false,"isResolved":true}
]
""")
check(sharedAttempts?.isSame == true && sharedAttempts?.value[0].at == Date(timeIntervalSince1970: 1_763_307_200.5) && sharedAttempts.map { StudyInsights.mistakes($0.value).map(\.question) } == ["What is a page fault?"], "answers from a Windows PC")

// MARK: Teach-back
let teach = TeachBack.parse("""
RIGHT: You said a deadlock is a set of processes waiting on each other.
- **MISSING:** Hold and wait, one of the four
conditions.
WRONG: none
ASK: Why does ordering resources help? || It breaks circular wait.
ASK: broken question
ASK: What if one process releases? || The cycle breaks.
ASK: third? || ignored
""")
check(teach?.gotRight.count == 1 && teach?.missing == ["Hold and wait, one of the four conditions."] && teach?.wrong.isEmpty == true, "teach-back points")
check(teach?.followUps.map(\.answer) == ["It breaks circular wait.", "The cycle breaks."] && teach?.verdict == .partly, "teach-back follow-ups")
check(TeachBack.parse("I think it is fine.") == nil, "unreadable teach-back")
check(TeachBackReview(gotRight: ["a"]).verdict == .correct && TeachBackReview(wrong: ["a"]).verdict == .wrong, "teach-back verdict")
check(TeachBack.prompt(topic: "t", explanation: String(repeating: "x", count: 9_000)).count < 4_200, "explanation capped")

// MARK: Reminders
let remindNow = cal.date(from: DateComponents(year: 2026, month: 11, day: 25, hour: 20))!
let reminders = StudyReminderPlan.upcoming(dueDates: [remindNow, cal.date(byAdding: .day, value: 2, to: remindNow)!], planTasks: ["2026-11-27": 2], hour: 19, minute: 0, now: remindNow, calendar: cal)
check(reminders.count == 6 && reminders[0].body == "1 card to review." && reminders[1].body == "1 card to review and 2 tasks on today's plan.", "reminders say what is due")
check(StudyReminderPlan.upcoming(dueDates: [], planTasks: [:], hour: 19, minute: 0, now: remindNow, calendar: cal).isEmpty, "quiet when nothing is due")
var berlin = Calendar(identifier: .gregorian); berlin.timeZone = TimeZone(identifier: "Europe/Berlin")!
for (month, day, expected) in [(3, 28, "2026-03-29T03:00:00+02:00"), (10, 24, "2026-10-25T02:30:00+02:00")] {
    let noon = berlin.date(from: DateComponents(year: 2026, month: month, day: day, hour: 12))!
    let format = ISO8601DateFormatter(); format.timeZone = berlin.timeZone
    check(StudyReminderPlan.upcoming(dueDates: [noon], planTasks: [:], hour: 2, minute: 30, days: 2, now: noon, calendar: berlin).map { format.string(from: $0.date) } == [expected], "a reminder on the night the clocks change")
}

// MARK: Reading pages with AI
check(StudyPageReading.text(fromReply: "NOTHING.") == nil && StudyPageReading.text(fromReply: "  ") == nil, "nothing readable")
check(StudyPageReading.text(fromReply: "```\n# இயக்க முறைமை\nசெயல்முறை\n```") == "# இயக்க முறைமை\nசெயல்முறை", "code fence removed")
check(StudyPageReading.text(fromReply: "செயல்முறை என்பது\n\nENGLISH: process, scheduling") == "செயல்முறை என்பது\n(process, scheduling)", "english words kept for search")
check(StudyPageReading.text(fromReply: "plain english page") == "plain english page", "plain page")
check(StudyPageReading.estimatedRupees(pages: 10) < 1.5 && StudyPageReading.estimatedRupees(pages: 10) > 0.3, "page cost estimate")
let english = String(repeating: "A process is a program being run by the operating system today ", count: 5)
let garbled = String(repeating: "jkpo; ehL; kf;fs; ,e;jpa m[r; jpl;lk; nghJ kw;Wk; gw;wp njhlh; ", count: 5)
let tamil = String(repeating: "செயல்முறை என்பது இயங்கும் நிரல் ஆகும் இயக்க முறைமை அதை நிர்வகிக்கிறது ", count: 5)
check(!StudyPageReading.looksGarbled(english) && StudyPageReading.looksGarbled(garbled) && !StudyPageReading.looksGarbled(tamil), "old Tamil fonts spotted, real text not")
check(!StudyPageReading.looksGarbled(String(repeating: "def merge(a, b): return sorted(a + b) # O(n log n) for xs in list ", count: 5)), "code is not garbled")
check(StudyLibrary.passages(fromPageText: tamil).count >= 1, "tamil text makes passages")

// MARK: Lecture to notes
var chunker = LectureChunker()
var cutAt = 0.0
for step in 1...700 where cutAt == 0 { if chunker.add(seconds: 0.1, level: step == 450 ? 0.001 : 0.1) { cutAt = Double(step) / 10 } }
check(cutAt == 45, "cut at a pause after forty seconds")
chunker = LectureChunker(); cutAt = 0
for step in 1...700 where cutAt == 0 { if chunker.add(seconds: 0.1, level: 0.1) { cutAt = Double(step) / 10 } }
check(abs(cutAt - 58) < 0.2, "cut by 58 seconds without a pause")
chunker.startNextPiece()
check(!chunker.add(seconds: 1, level: 0.001) && chunker.seconds == 1, "next piece starts fresh")
check(LectureText.startedOver(previous: "today we will look at deadlock and its four conditions", next: "mutual exclusion"), "recogniser started over")
check(!LectureText.startedOver(previous: "today we will look at deadlock", next: "today we will look at deadlock and") && !LectureText.startedOver(previous: "today", next: "so"), "carried on")
check(!LectureText.startedOver(previous: "today we will look at deadlock now", next: "today we"), "shortened is not started over")
check(LectureText.clock(65) == "1:05" && LectureText.clock(3750) == "1:02:30", "lecture clock")
let lecture = (0..<60).map { LectureSegment(start: Double($0) * 50, text: String(repeating: "word ", count: 200)) }
let lectureParts = LectureText.parts(lecture)
check(lectureParts.count == 2 && lectureParts.allSatisfy { $0.count <= 41_000 } && lectureParts[1].hasPrefix("["), "long lecture in parts")
check(LectureText.estimatedRupees(lecture) > 0.2 && LectureText.estimatedRupees(lecture) < 1, "lecture notes cost")
let lectureDoc = LectureText.document(title: "OS 4", notes: "## Deadlock (0:00)", segments: [LectureSegment(start: 0, text: "hello")])
check(lectureDoc.hasPrefix("# OS 4\n\n## Deadlock (0:00)\n\n## Transcript\n\n[0:00] hello"), "lecture note")

// MARK: Equations
func lin(_ latex: String) -> String { StudyMath.linear(StudyMath.parse(latex)) }
check(lin("E = mc^2") == "E = mc²", "inline power, got \(lin("E = mc^2"))")
check(lin("\\frac{-b \\pm \\sqrt{b^2-4ac}}{2a}") == "(−b ± √(b² − 4ac))/2a", "quadratic, got \(lin("\\frac{-b \\pm \\sqrt{b^2-4ac}}{2a}"))")
check(lin("x_{i+1}^{2}") == "xᵢ₊₁²", "sub and sup, got \(lin("x_{i+1}^{2}"))")
check(lin("\\sum_{i=1}^{n} i") == "∑ᵢ₌₁ⁿi", "sum, got \(lin("\\sum_{i=1}^{n} i"))")
check(lin("\\sin\\theta \\leq 1") == "sin θ ≤ 1", "function names, got \(lin("\\sin\\theta \\leq 1"))")
check(lin("\\begin{pmatrix} a & b \\\\ c & d \\end{pmatrix}") == "(a, b; c, d)", "matrix, got \(lin("\\begin{pmatrix} a & b \\\\ c & d \\end{pmatrix}"))")
check(lin("\\vec{F} = m\\vec{a}") == "F\u{20D7} = ma\u{20D7}", "vectors")
check(lin("\\left( \\frac{1}{2} \\right)^n") == "(1/2)ⁿ", "brackets, got \(lin("\\left( \\frac{1}{2} \\right)^n"))")
check(lin("O(n \\log n)") == "O(nlog n)" || lin("O(n \\log n)") == "O(n log n)", "big O, got \(lin("O(n \\log n)"))")
check(lin("90^\\circ") == "90°", "degrees, got \(lin("90^\\circ"))")
check(StudyMath.parse("\\sum_{i=1}^n") == .script(.text("∑", .symbol), sub: .row([.text("i", .variable), .text("=", .symbol), .text("1", .upright)]), sup: .text("n", .variable), stacked: true), "sum limits stack")
if case .matrix(let rows, let l, _) = StudyMath.parse("f(x) = \\begin{cases} x & x > 0 \\\\ -x & x \\le 0 \\end{cases}").lastMatrix { check(rows.count == 2 && rows[0].count == 2 && l == "{", "cases") } else { check(false, "cases") }
check(lin("\\unknownthing{x}") == "unknownthingx", "unknown commands stay readable")
for broken in ["\\frac{1", "x^", "\\left(", "\\begin{matrix} a &", "}}}{{{", "\\", "\\right)", "\\end{x}", "_^_^", "\\sqrt[", String(repeating: "{", count: 500), String(repeating: "\\frac{", count: 300)] { _ = lin(broken) }
check(true, "broken formulas don't hang")
check(StudyMath.pieces(of: "So\n$$a+b$$\nand \\[c\\] end") == [.text("So\n"), .formula("a+b"), .text("\nand "), .formula("c"), .text(" end")], "formulas on their own")
check(StudyMath.withInlineFormulas("The value $x^2$ and \\(y_1\\).") == "The value x² and y₁.", "inline formulas, got \(StudyMath.withInlineFormulas("The value $x^2$ and \\(y_1\\)."))")
check(StudyMath.withInlineFormulas("It costs $5 to $10 a month, or $20.") == "It costs $5 to $10 a month, or $20.", "money stays")
check(StudyMath.withInlineFormulas("Run `echo $HOME and $PATH` now") == "Run `echo $HOME and $PATH` now", "code stays")
check(StudyMath.withInlineFormulas("time is $O(n)$ and $n$") == "time is O(n) and n", "short formulas")
check(StudyMath.readable("a $$\\frac{1}{2}$$ b") == "a \n1/2\n b", "readable, got \(StudyMath.readable("a $$\\frac{1}{2}$$ b"))")
check(lin("A \\rightarrow B") == "A → B" && lin("N_2 + 3H_2 \\rightleftharpoons 2NH_3") == "N₂ + 3H₂⇌2NH₃", "arrows are not the end of a bracket, got \(lin("A \\rightarrow B"))")
check(lin("a \\not= b") == "a ≠ b" && lin("x \\not\\in A") == "x∉A" && lin("\\not p") == "¬p", "not, got \(lin("a \\not= b"))")
check(lin(String(repeating: "\\hat ", count: 100) + "x") == "hatx" + String(repeating: "\u{0302}", count: 39), "commands inside commands stop at sixty")
check(lin(String(repeating: "\\sqrt[", count: 100)).count < 1_000, "a root inside the index of a root is worked out once")
// The Windows tests (StudyMathTests.cs) read the same examples, so a formula looks the same on both.
struct FormulaExamples: Decodable {
    struct Formula: Decodable { var latex: String; var linear: String }
    struct Inline: Decodable { var text: String; var shown: String }
    struct Answer: Decodable { var text: String; var readable: String; var pieces: [[String: String]] }
    var formulas: [Formula]
    var inline: [Inline]
    var answers: [Answer]
}
if let data = FileManager.default.contents(atPath: "Tests/fixtures/study/formulas.json"), let examples = try? JSONDecoder().decode(FormulaExamples.self, from: data) {
    // Compared byte by byte: "é" as one letter and as two are the same to ==, but not to C#.
    func same(_ a: String, _ b: String) -> Bool { a.utf8.elementsEqual(b.utf8) }
    check(examples.formulas.count >= 90 && examples.inline.count >= 20 && examples.answers.count >= 9, "formula examples are all there")
    for example in examples.formulas { check(same(lin(example.latex), example.linear), "\(example.latex), got \(lin(example.latex))") }
    for example in examples.inline { check(same(StudyMath.withInlineFormulas(example.text), example.shown), "\(example.text), got \(StudyMath.withInlineFormulas(example.text))") }
    for example in examples.answers {
        let pieces = StudyMath.pieces(of: example.text).map { piece -> [String: String] in
            switch piece { case .text(let text): return ["text": text]; case .formula(let latex): return ["formula": latex] }
        }
        check(pieces == example.pieces && same(StudyMath.readable(example.text), example.readable), "\(example.text), got \(pieces)")
    }
} else { check(false, "formula examples read") }
extension MathNode { var lastMatrix: MathNode { if case .row(let nodes) = self, let last = nodes.last { return last }; return self } }

// MARK: ⌘K and conversations
check(StudyPalette.score("plan", title: "Plan") == 100 && StudyPalette.score("pla", title: "Plan") > StudyPalette.score("pla", title: "Explain a topic"), "exact and start first")
check(StudyPalette.score("sys", title: "Operating systems") > StudyPalette.score("tems", title: "Operating systems") && StudyPalette.score("tems", title: "Operating systems") > 0, "word start beats middle")
check(StudyPalette.score("os", title: "Operating Systems") > 0 && StudyPalette.score("zq", title: "Operating Systems") == 0, "initials")
check(StudyPalette.score("unit process", title: "Processes unit 2") > 0 && StudyPalette.score("", title: "x") == 0, "words in any order")
check(StudyPalette.score("செயல்", title: "செயல்முறை குறிப்புகள்") > 80, "tamil titles")
let paletteScores: [(String, String, Double)] = [("resume", "Résumé tips", 85.4545), ("strasse", "Straße", 100), ("abc", "ＡＢＣ", 100), ("fi", "ﬁle", 85), ("கா", "காலம்", 83.3333), ("ல", "காலம்", 43.3333), ("க", "கா", 0), ("ह", "हिन्दी", 0), ("opsy", "Operating systems", 17), ("os", "Pros and cons", 41.5385), ("process", "Unit 2: Processes", 64.1176), ("cess uni", "Unit 2: Processes", 35), ("b s", "banana split", 57.5), ("  plan ", "Plan", 100), ("plan", "", 0), ("😀", "😀 party", 81.4286)]
for (query, title, expected) in paletteScores { check(abs(StudyPalette.score(query, title: title) - expected) < 0.001, "score of \(query) in \(title)") }
func convo(_ q: String, daysAgo: Int = 0, subject: String? = nil) -> SavedConversation {
    SavedConversation(subject: subject, updatedAt: cal.date(byAdding: .day, value: -daysAgo, to: remindNow)!, messages: [.init(isStudent: true, text: q), .init(isStudent: false, text: "An answer about semaphores",
        sources: [StudySource(number: 1, materialID: UUID(), materialTitle: "Book", subject: "OS", page: 2, text: String(repeating: "x", count: 5_000), score: 1), StudySource(number: 2, materialID: UUID(), materialTitle: "B", subject: "OS", page: 1, text: "y", score: 1)], citedNumbers: [1])])
}
let keptConvo = StudyConversationRules.prepared(convo("What is a semaphore?"))
check(keptConvo.messages[1].sources.map(\.number) == [1] && keptConvo.messages[1].sources[0].text.count == 1_200 && keptConvo.title == "What is a semaphore?", "only cited passages kept")
check(SavedConversation(messages: [.init(isStudent: false, text: "hello"), .init(isStudent: true, text: "What\n\n is  this?\t" + String(repeating: "மி", count: 100))]).title == "What is this? " + String(repeating: "மி", count: 66) && SavedConversation(messages: []).title == "Conversation", "a title is 80 characters on one line")
check((try? JSONDecoder().decode(SavedConversation.self, from: JSONEncoder().encode(keptConvo))) == keptConvo, "conversation round trip")
let sharedConvo = sameJSON(SavedConversation.self, """
{"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","subject":"OS","createdAt":785000000,"updatedAt":785000060.25,"messages":[
  {"isStudent":true,"text":"What is a semaphore?","sources":[],"citedNumbers":[],"subject":"OS","format":5},
  {"isStudent":false,"text":"A counter [1].","sources":[{"number":1,"materialID":"3F2504E0-4F89-41D3-9A0C-0305E82C3302","materialTitle":"Book","subject":"OS","page":2,"text":"A semaphore is a counter.","score":0.5}],"citedNumbers":[1],"costRupees":0.03125,"savedNotePath":"/Users/asha/Notes/Semaphore.md","localModel":"apple"}
]}
""")
check(sharedConvo?.isSame == true && sharedConvo?.value.messages[0].format == .fiveMarks && sharedConvo?.value.messages[1].sources[0].placeLabel == "Book, page 2", "a conversation from a Windows PC")
let convos = [convo("old", daysAgo: 20), convo("paging", daysAgo: 1), convo("threads", subject: "OS"), convo("locks", daysAgo: 3)]
check(StudyConversationRules.grouped(StudyConversationRules.search("", in: convos), now: remindNow, calendar: cal).map(\.title) == ["Today", "Yesterday", "This week", "Earlier"], "conversations by day")
check(StudyConversationRules.search("SEMAPHORES paging", in: convos).map(\.title) == ["paging"] && StudyConversationRules.search("os threads", in: convos).count == 1, "conversation search")
check(StudyConversationRules.overflow((0..<305).map { convo("q\($0)", daysAgo: $0) }).count == 5, "oldest conversations go")

check(StudyPalette.snippet("deadlock", in: "Some long words come before this. A deadlock is a set of processes.").hasPrefix("…before this. A deadlock is") || StudyPalette.snippet("deadlock", in: "Some long words come before this. A deadlock is a set of processes.").contains("A deadlock is a set"), "snippet around the match")
check(StudyPalette.snippet("zzz", in: "Short text") == "Short text", "snippet without a match")
check(StudyPalette.snippet("quantum", in: "abcdefghijklmnopqrstuvwxyzabcdefquantum", length: 20) == "…ijklmnopqrstuvwxyzab" && StudyPalette.snippet("காலம்", in: "இது ஒரு நீண்ட வாக்கியம் ஆகும் அதன் பிறகு காலம் வருகிறது", length: 20) == "…நீண்ட வாக்கியம் ஆகும் அதன் பிற", "snippet begins at a word when there is one")

// MARK: Answers on this Mac
check(AnswerEngine.automatic.place(isOnline: true, hasLocalModel: true) == .cloud && AnswerEngine.automatic.place(isOnline: false, hasLocalModel: true) == .thisMac && AnswerEngine.automatic.place(isOnline: false, hasLocalModel: false) == nil, "automatic")
check(AnswerEngine.cloud.place(isOnline: false, hasLocalModel: true) == nil && AnswerEngine.onThisMac.place(isOnline: true, hasLocalModel: true) == .thisMac, "never the other place when one was chosen")
check(ThambiFeatures.answersOnThisMac || AnswerEngine.current == .cloud, "answers only from the cloud while on-device answers are not shipped")
let installed = [("nomic-embed-text:latest", 270_000_000), ("llama3.2:latest", 2_000_000_000), ("qwen2.5-coder:7b", 4_700_000_000), ("llama3:70b", 40_000_000_000)]
check(LocalAnswerRules.bestModel(installed, chosen: nil, memoryBytes: 16_000_000_000) == "llama3.2:latest", "a general model that fits")
check(LocalAnswerRules.bestModel(installed, chosen: "qwen2.5-coder:7b", memoryBytes: 16_000_000_000) == "qwen2.5-coder:7b" && LocalAnswerRules.bestModel([("nomic-embed-text", 1)], chosen: nil, memoryBytes: 16_000_000_000) == nil, "chosen model, embeddings can't answer")
check(LocalAnswerRules.bestModel([("llama3.2:latest", 2_000_000_000), ("someone/model:9b", 6_000_000_000)], chosen: nil, memoryBytes: 16_000_000_000) == "llama3.2:latest", "ollama's own library first")
check(LocalAnswerRules.models(fromTags: Data(#"{"models":[{"name":"llama3.2:latest","size":2019393189}]}"#.utf8)).first?.name == "llama3.2:latest" && LocalAnswerRules.models(fromTags: Data("x".utf8)).isEmpty, "ollama tags")
check(LocalAnswerRules.chunk(fromLine: #"{"message":{"role":"assistant","content":"Hi"},"done":false}"#)?.text == "Hi" && LocalAnswerRules.chunk(fromLine: #"{"error":"no model"}"#)?.error == "no model" && LocalAnswerRules.chunk(fromLine: "junk") == nil, "ollama chunks")
check(LocalAnswerRules.withoutThinking("<think>hmm</think>Answer") == "Answer" && LocalAnswerRules.withoutThinking("<think>still") == "", "thinking hidden")
let longSources = (1...6).map { StudySource(number: $0, materialID: UUID(), materialTitle: "B", subject: "S", page: 1, text: String(repeating: "x", count: 2_000), score: 1) }
let fitted = LocalAnswerRules.fitting(longSources, characters: 4_200)
check(fitted.count == 3 && fitted.reduce(0) { $0 + $1.text.count } <= 4_200, "passages fit a small model")

// MARK: Dictation cleanup
check(DictationCleanup.simple("Um, so the the plan is, uh, ready") == "So the plan is, ready", "fillers: \(DictationCleanup.simple("Um, so the the plan is, uh, ready"))")
check(DictationCleanup.simple("he had had that that umbrella") == "he had had that that umbrella", "meant repeats and umbrella stay")
check(DictationCleanup.simple("umm uh") == "", "only fillers")
check(DictationCleanup.simple("प्रकाश संश्लेषण") == "प्रकाश संश्लेषण", "hindi untouched")
let dictated = "so um we will meet on monday no tuesday at 4 to discuss the photosintesis chapter"
check(DictationCleanup.accepted("So we will meet on Tuesday at 4 to discuss the photosynthesis chapter.", for: dictated) != nil, "tidied accepted")
check(DictationCleanup.accepted("So we will meet on Tuesday at 5 to discuss the photosynthesis chapter.", for: dictated) == nil, "changed number refused")
check(DictationCleanup.accepted("Photosynthesis is the process by which green plants convert light energy into chemical energy.", for: dictated) == nil, "answer refused")
check(DictationCleanup.accepted("what is osmosis and how does it work", for: "what is osmosis and how does it work") != nil, "question kept")
check(DictationCleanup.accepted("Osmosis is the movement of water through a membrane", for: "what is osmosis and how does it work") == nil, "answered question refused")
check(DictationCleanup.accepted("It costs 250 rupees for the whole set.", for: "it costs two hundred fifty rupees for the whole set") != nil, "number words may become digits")
check(DictationCleanup.accepted("", for: dictated) == nil && DictationCleanup.accepted("Meet.", for: dictated) == nil, "lost text refused")
check(DictationCleanup.prompt("a</dictated>b").components(separatedBy: "</dictated>").count == 2, "tag cannot be closed early")
check(!DictationCleanup.wantsAI("hello there"), "short text needs no AI")

// MARK: Skills, routines and jobs
check(StudySkill.starters.count == 7 && Set(StudySkill.starters.map(\.id)).count == 7, "starter skills are distinct")
check(StudySkill.starters[0].filled(topic: " osmosis ", subject: nil).contains("osmosis from my materials"), "gaps filled")
check(StudySkill.starters[0].filled(topic: nil, subject: "Bio").contains("the main ideas from Bio"), "empty topic")
check(StudySkill.make(name: " a\nb ", prompt: " x ")?.name == "a b" && StudySkill.make(name: " ", prompt: "x") == nil, "skill checked")
check(StudySkill.matches(typed: "/qui", in: StudySkill.starters)?.map(\.name) == ["Quiz me"], "slash start")
check(StudySkill.matches(typed: "/Quiz me osmosis", in: StudySkill.starters)?.map(\.name) == ["Quiz me"], "slash with topic")
check(StudySkill.matches(typed: "what is a/b", in: StudySkill.starters) == nil, "not a slash command")
check(StudySkill.starters[0].topic(inTyped: "/quiz me the Krebs cycle") == "the Krebs cycle", "topic after name")
check(StudySkill.importing(StudySkill.exporting(StudySkill.starters)).map(\.name) == StudySkill.starters.map(\.name), "skills round trip")
check(StudySkill.importing(Data("[{\"name\":5}]".utf8)).isEmpty, "bad skill file refused")

var utcCalendar = Calendar(identifier: .gregorian); utcCalendar.timeZone = TimeZone(identifier: "UTC")!
func when(_ text: String) -> Date { let f = ISO8601DateFormatter(); return f.date(from: text)! }
let monday = when("2026-11-23T10:00:00Z")
func routine(_ text: String) -> StudyRoutine? { StudyRoutineParser.parse(text, now: monday) }
check(routine("every evening at 7, summarise today's notes").map { [$0.request, $0.repeats.rawValue, "\($0.minutesOfDay)"] } == ["Summarise today's notes", "daily", "1140"], "evening at 7: \(String(describing: routine("every evening at 7, summarise today's notes")))")
check(routine("summarise my DBMS notes every Sunday at 10:30 am").map { [$0.request, "\($0.weekday)", "\($0.minutesOfDay)"] } == ["Summarise my DBMS notes", "1", "630"], "sunday")
check(routine("every weekday at 6 quiz me on physics").map { [$0.request, $0.repeats.rawValue, "\($0.minutesOfDay)"] } == ["Quiz me on physics", "weekdays", "1080"], "weekdays at 6")
check(routine("every morning give me one formula to remember")?.minutesOfDay == 480, "morning without a time")
check(routine("daily at 21:15 list what is due tomorrow")?.minutesOfDay == 21 * 60 + 15, "24 hour time")
check(routine("every night at 12 make a summary")?.minutesOfDay == 0, "midnight")
check(routine("summarise my notes") == nil && routine("every day") == nil, "no schedule or no request")
var daily = StudyRoutine(request: "x y", repeats: .daily, minutesOfDay: 19 * 60, createdAt: when("2026-11-23T10:00:00Z"))
check(!daily.isDue(at: when("2026-11-23T18:59:00Z"), calendar: utcCalendar), "not before its time")
check(daily.isDue(at: when("2026-11-23T19:00:00Z"), calendar: utcCalendar), "due at its time")
check(daily.isDue(at: when("2026-11-24T06:59:00Z"), calendar: utcCalendar) && !daily.isDue(at: when("2026-11-24T07:30:00Z"), calendar: utcCalendar), "late runs end after 12 hours")
daily.finished(at: when("2026-11-23T19:01:00Z"), rupees: 0.02)
check(!daily.isDue(at: when("2026-11-23T20:00:00Z"), calendar: utcCalendar) && daily.isDue(at: when("2026-11-24T19:00:00Z"), calendar: utcCalendar), "once per slot")
check(daily.nextRun(after: when("2026-11-23T20:00:00Z"), calendar: utcCalendar) == when("2026-11-24T19:00:00Z"), "next run")
for _ in 0..<3 { daily.failed(at: when("2026-11-24T19:00:00Z"), reason: "Offline.") }
check(!daily.isOn && daily.pausedBecause?.hasPrefix("Paused after 3") == true, "pauses after three failures")
daily.turn(on: true, now: when("2026-11-24T20:00:00Z"))
check(daily.isOn && daily.failuresInARow == 0 && !daily.isDue(at: when("2026-11-24T20:01:00Z"), calendar: utcCalendar), "turning on does not run an old slot")
let early = StudyRoutine(request: "x y", repeats: .daily, minutesOfDay: 9 * 60, createdAt: when("2026-11-23T10:00:00Z"))
check(!early.isDue(at: when("2026-11-23T10:01:00Z"), calendar: utcCalendar), "a slot before it was made does not run")
let weekdayRoutine = StudyRoutine(request: "x y", repeats: .weekdays, minutesOfDay: 9 * 60, createdAt: when("2026-11-20T10:00:00Z"))
check(!weekdayRoutine.isDue(at: when("2026-11-21T09:30:00Z"), calendar: utcCalendar) && weekdayRoutine.nextRun(after: when("2026-11-21T09:30:00Z"), calendar: utcCalendar) == when("2026-11-23T09:00:00Z"), "not on Saturday")

let bank = "1. Define normalisation and explain\nits types with examples\n2) What is a B+ tree?\n\nQ3. Explain ACID properties\n- Explain deadlock\n2) What is a B+ tree?\nUnit\n"
check(StudyJob.questions(in: bank) == ["Define normalisation and explain its types with examples", "What is a B+ tree?", "Explain ACID properties", "Explain deadlock"], "questions: \(StudyJob.questions(in: bank))")
check(StudyJob.questions(in: "1. Define normalisation and explain\r\nits types with examples\r\n2) What is a B+ tree?") == ["Define normalisation and explain its types with examples", "What is a B+ tree?"], "a bank copied from Windows")
let longText = String(repeating: "word ", count: 800)
let packPassages: [(material: String, page: Int?, text: String)] = (1...6).map { ("Unit 1.pdf", $0, longText) } + [("Unit 2.pdf", 1, longText), ("Tiny", nil, "short")]
var pack = StudyJob.revisionPack(subject: "DBMS", passages: packPassages, now: monday)!
check(pack.parts.count == 4 && pack.parts[0].title == "Unit 1.pdf, pages 1 to 2" && pack.parts[3].title == "Unit 2.pdf, page 1", "pack parts: \(pack.parts.map(\.title))")
check(pack.parts.allSatisfy { ($0.document?.count ?? 0) <= StudyJob.maximumPartCharacters + 60 }, "parts stay small")
check(StudyJob.revisionPack(subject: "x", passages: [], now: monday) == nil, "nothing to pack")
let packCost = StudyJob.estimatedRupees(parts: pack.parts)
check(packCost > 0.05 && packCost < 1 && pack.limitRupees >= packCost, "estimate \(packCost)")
pack.parts[0].result = "notes"; pack.parts[0].rupees = 0.6
check(pack.nextPart == 1 && pack.doneCount == 1 && pack.wouldPassLimit, "limit stops before passing it")
pack.parts[1].failures = 2
check(pack.nextPart == 2, "a part that keeps failing is skipped")
check(pack.markdown.contains("## Not done") && pack.markdown.contains("Unit 2.pdf, page 1"), "missing parts are named")
check(StudyJob.answerBank(subject: nil, questions: (1...60).map { "Question number \($0)" }, marks: nil, now: monday)?.parts.count == StudyJob.maximumParts, "bank capped")

// MARK: Prices
let haikuCost = StudyCost.rupees(input: 1_000, cached: 0, cacheWrite: 0, output: 500)
check(abs(haikuCost - 0.0329) < 0.0001, "haiku price \(haikuCost)")
check(abs(StudyCost.rupees(input: 1_000, cached: 0, cacheWrite: 0, output: 500, model: "anthropic/claude-sonnet-5.5") / haikuCost - 20) < 0.01, "sonnet is twenty times haiku")
check(abs(StudyCost.dollars(input: 120_000, cached: 0, cacheWrite: 0, output: 0) - 0.06) < 0.0001, "long haiku requests cost more")
check(abs(StudyCost.dollars(input: 2_000, cached: 1_000, cacheWrite: 0, output: 200, model: "deepseek/deepseek-v4-flash-0731") - 0.000355) < 1e-9, "deepseek priced like the server")
check(StudyCost.dollars(input: 0, cached: 0, cacheWrite: 1_000, output: 0, isHourCache: true) > StudyCost.dollars(input: 0, cached: 0, cacheWrite: 1_000, output: 0), "an hour's cache costs more")

// MARK: Notes going elsewhere
let noteText = "# Title\n\nFirst **bold** line\ncarries on.\n\n- one\n- two `code`\n1. first\n\n> quoted\n\n```py\nprint(1)\n```\n$$\nx^2\n$$\n\n| a | b |\n|---|---|\n| 1 |\n\n---"
let noteBlocks = NoteBlocks.blocks(from: noteText)
check(noteBlocks.count == 10, "note blocks: \(noteBlocks.count)")
check(noteBlocks[1] == .paragraph([.init(text: "First "), .init(text: "bold", isBold: true), .init(text: " line carries on.")]), "wrapped paragraph and bold")
check(noteBlocks[6] == .code("print(1)", language: "py") && noteBlocks[7] == .formula("x^2"), "code and formula")
check(noteBlocks[8] == .table([["a", "b"], ["1", ""]]) && noteBlocks[9] == .divider, "table filled out")
check(NoteBlocks.runs("2 * 3 * 4 and snake_case_name") == [.init(text: "2 * 3 * 4 and snake_case_name")], "stars and underscores that mean nothing")
check(NoteBlocks.runs("see [this](https://a.com/x) and [bad](javascript:x)").filter { $0.link != nil }.count == 1, "only web links")
let noteHTML = NoteBlocks.html(NoteBlocks.blocks(from: "a <script> & **b**\n\n- x\n- y\n\np"))
check(noteHTML.contains("a &lt;script&gt; &amp; <b>b</b>") && noteHTML.contains("<ul><li>x</li><li>y</li></ul><p>p</p>"), "html: \(noteHTML)")
check(NoteBlocks.blocks(from: "```\nnever closed").count == 1 && NoteBlocks.blocks(from: "$$ x").count == 1 && NoteBlocks.blocks(from: "").isEmpty, "unclosed blocks end")
check(NoteBlocks.runs("**பக்கம்** _சொல்_ வரிசை_எண்_பட்டியல்") == [.init(text: "பக்கம்", isBold: true), .init(text: " "), .init(text: "சொல்", isItalic: true), .init(text: " வரிசை_எண்_பட்டியல்")], "tamil words with marks in them")
check(NoteBlocks.blocks(from: "$$a\nb$$ rest\nword") == [.formula("a\nb"), .paragraph([.init(text: "word")])] && NoteBlocks.blocks(from: "| a |\n|---|\n| b | c |\nx") == [.table([["a", ""], ["b", "c"]]), .paragraph([.init(text: "x")])], "formula over lines, table filled out")
check(NoteBlocks.html(NoteBlocks.blocks(from: "###### h\n1. x\n> q\n|a|\n|*b*|\n[l](https://x.y/?a=1&b=2)")) == "<meta charset=\"utf-8\"><h4>h</h4><ol><li>x</li></ol><blockquote>q</blockquote><table><tr><th>a</th></tr><tr><td><i>b</i></td></tr></table><p><a href=\"https://x.y/?a=1&amp;b=2\">l</a></p>", "every block as html")

// MARK: Online friends chat
check(OnlineChat.normalizedCode("k7qm 2xpa") == "K7QM-2XPA" && OnlineChat.normalizedCode("K7QM2XPA") == "K7QM-2XPA", "codes normalised")
check(OnlineChat.normalizedCode("K7QM-2XP0") == nil && OnlineChat.normalizedCode("short") == nil && OnlineChat.normalizedCode("K7QM-2XPAB") == nil, "bad codes refused")
check(OnlineChat.avatarID(for: "AAAA-BBBB") == OnlineChat.avatarID(for: "AAAA-BBBB") && OnlineChat.avatarID(for: "AAAA-BBBB") != OnlineChat.avatarID(for: "AAAA-BBBC"), "avatar colour steady")
do {
    let asha = Curve25519.KeyAgreement.PrivateKey(), bala = Curve25519.KeyAgreement.PrivateKey(), eve = Curve25519.KeyAgreement.PrivateKey()
    let at = Date(timeIntervalSince1970: 1_800_000_000)
    let box = try OnlineChat.seal(text: "  meet at the library at 5?  ", id: "m1", at: at, from: asha, myCode: "AAAA-AAAA", to: bala.publicKey, friendCode: "BBBB-BBBB")
    let opened = try OnlineChat.open(box: box, to: bala, myCode: "BBBB-BBBB", from: asha.publicKey, friendCode: "AAAA-AAAA")
    check(opened.text == "meet at the library at 5?" && opened.id == "m1" && opened.at == at.timeIntervalSince1970, "sealed text opens for the friend")
    check(!box.contains("library") && Data(base64Encoded: box) != nil, "box hides the text")
    let again = try OnlineChat.seal(text: "  meet at the library at 5?  ", id: "m1", at: at, from: asha, myCode: "AAAA-AAAA", to: bala.publicKey, friendCode: "BBBB-BBBB")
    check(again != box, "every box is different")
    check((try? OnlineChat.open(box: box, to: eve, myCode: "BBBB-BBBB", from: asha.publicKey, friendCode: "AAAA-AAAA")) == nil, "someone else cannot open it")
    check((try? OnlineChat.open(box: box, to: bala, myCode: "BBBB-BBBB", from: eve.publicKey, friendCode: "AAAA-AAAA")) == nil, "a box claiming the wrong sender fails")
    check((try? OnlineChat.open(box: box, to: bala, myCode: "BBBB-BBBB", from: asha.publicKey, friendCode: "CCCC-CCCC")) == nil, "codes are bound to the box")
    var bytes = [UInt8](Data(base64Encoded: box)!)
    bytes[bytes.count - 3] ^= 1
    check((try? OnlineChat.open(box: Data(bytes).base64EncodedString(), to: bala, myCode: "BBBB-BBBB", from: asha.publicKey, friendCode: "AAAA-AAAA")) == nil, "a changed box fails")
    let short = try OnlineChat.seal(text: "hi", id: "a", at: at, from: asha, myCode: "AAAA-AAAA", to: bala.publicKey, friendCode: "BBBB-BBBB")
    let longer = try OnlineChat.seal(text: String(repeating: "x", count: 40), id: "a", at: at, from: asha, myCode: "AAAA-AAAA", to: bala.publicKey, friendCode: "BBBB-BBBB")
    check(short.count == longer.count, "padding hides short lengths")
    check((try? OnlineChat.seal(text: "   ", id: "a", at: at, from: asha, myCode: "A", to: bala.publicKey, friendCode: "B")) == nil, "empty refused")
    check((try? OnlineChat.seal(text: String(repeating: "y", count: 2001), id: "a", at: at, from: asha, myCode: "A", to: bala.publicKey, friendCode: "B")) == nil, "too long refused")
    let longest = try OnlineChat.seal(text: String(repeating: "é", count: 2000), id: UUID().uuidString, at: at, from: asha, myCode: "AAAA-AAAA", to: bala.publicKey, friendCode: "BBBB-BBBB")
    check(longest.count < 12_000, "the longest message fits the server's limit")
    // Something that is not text, sealed properly, is still refused.
    func sealRaw(_ json: String) throws -> String {
        let oneTime = Curve25519.KeyAgreement.PrivateKey()
        let s1 = try oneTime.sharedSecretFromKeyAgreement(with: bala.publicKey).withUnsafeBytes { Data($0) }
        let s2 = try asha.sharedSecretFromKeyAgreement(with: bala.publicKey).withUnsafeBytes { Data($0) }
        let key = HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: s1 + s2), salt: oneTime.publicKey.rawRepresentation + asha.publicKey.rawRepresentation + bala.publicKey.rawRepresentation, info: Data("thambi-chat-v1".utf8), outputByteCount: 32)
        let sealed = try ChaChaPoly.seal(Data(json.utf8), using: key, authenticating: Data("AAAA-AAAA>BBBB-BBBB".utf8))
        return (Data([1]) + oneTime.publicKey.rawRepresentation + sealed.combined).base64EncodedString()
    }
    let image = try sealRaw(#"{"v":1,"type":"image","id":"x","text":"iVBORw0KGgo","at":0}"#)
    check((try? OnlineChat.open(box: image, to: bala, myCode: "BBBB-BBBB", from: asha.publicKey, friendCode: "AAAA-AAAA")) == nil, "pictures and voice are refused")
    let ok = try sealRaw(#"{"v":1,"type":"text","id":"x","text":"made by hand","at":0}"#)
    check((try? OnlineChat.open(box: ok, to: bala, myCode: "BBBB-BBBB", from: asha.publicKey, friendCode: "AAAA-AAAA"))?.text == "made by hand", "the format is what the test thinks")
    let a = OnlineChat.keyString(asha.publicKey), b = OnlineChat.keyString(bala.publicKey)
    let code = OnlineChat.safetyCode(a, b)
    check(code == OnlineChat.safetyCode(b, a) && code.count == 14 && code.filter(\.isNumber).count == 12, "safety code same on both Macs")
    check(code != OnlineChat.safetyCode(a, OnlineChat.keyString(eve.publicKey)), "a different key changes the safety code")
    do {
        let server = Date(timeIntervalSince1970: 1_800_000_000)
        check(OnlineChat.shownTime(sealed: server.timeIntervalSince1970 - 120, server: server) == server.addingTimeInterval(-120), "sealed time shows when it is just before the server's")
        check(OnlineChat.shownTime(sealed: server.timeIntervalSince1970 + 30, server: server) == server, "a sealed time a little ahead is held to the server's")
        check(OnlineChat.shownTime(sealed: server.timeIntervalSince1970 + 86_400, server: server) == server, "a sealed time in the future is not believed")
        check(OnlineChat.shownTime(sealed: server.timeIntervalSince1970 - 30 * 86_400, server: server) == server, "a sealed time a month old is not believed")
        check(OnlineChat.shownTime(sealed: .nan, server: server) == server, "a broken sealed time falls back to the server's")
    }
    do {
        check(OnlineChat.usesPolling(server: "https://quiet-river-1234.trycloudflare.com"), "quick tunnel addresses poll")
        check(OnlineChat.usesPolling(server: "quiet-river-1234.trycloudflare.com/v1/messages"), "a pasted quick tunnel endpoint polls")
        check(!OnlineChat.usesPolling(server: "https://api.example.com"), "other servers keep the live stream")
        check(!OnlineChat.usesPolling(server: "https://trycloudflare.com.evil.example"), "a look-alike host is not a quick tunnel")
        let answer = Data("""
        {"events":[{"event":"hello","data":{"me":{"code":"K7QM-2XPA","name":"Asha","show_online":true},"people":[]}},
         {"event":"presence","data":{"code":"AAAA-BBBB","online":true,"last_seen":null}},
         {"event":"friends","data":{}},
         {"event":"message","data":{"id":"m1","from":"AAAA-BBBB","box":"abc","sent_at":"2026-12-07T10:00:00.000Z"}},
         {"event":"image","data":{"url":"x"}}]}
        """.utf8)
        let events = OnlineChat.pollEvents(answer) ?? []
        check(events.count == 4, "poll answer gives the four known events and drops anything else")
        if case .hello(let list)? = events.first { check(list.me.code == "K7QM-2XPA", "poll hello read") } else { check(false, "poll hello read") }
        check(events.contains(.friendsChanged), "poll friends change read")
        check(events.contains(.message(OnlineChat.Incoming(id: "m1", from: "AAAA-BBBB", box: "abc", sent_at: "2026-12-07T10:00:00.000Z"))), "poll message read")
        check(OnlineChat.pollEvents(Data("{\"events\":[]}".utf8)) == [], "an empty poll is fine")
        check(OnlineChat.pollEvents(Data("<html>".utf8)) == nil, "a page that is not an answer is refused")
    }
    check(OnlineChat.publicKey(a)?.rawRepresentation == asha.publicKey.rawRepresentation && OnlineChat.publicKey("nope") == nil, "keys read back")
} catch { check(false, "chat crypto threw \(error)") }
var reader = OnlineChat.EventReader()
let lines = ["retry: 3000", "", "event: hello", #"data: {"me":{"code":"AAAA-AAAA","name":"Asha","show_online":true},"people":[{"code":"BBBB-BBBB","name":"Bala","state":"friend","public_key":"x","online":true,"last_seen":null}]}"#,
             ": still here", "event: presence\r", #"data: {"code":"BBBB-BBBB","online":false,"last_seen":"2026-12-06T10:00:00.000Z"}"#,
             "event: message", #"data: {"id":"1","from":"BBBB-BBBB","box":"abc","sent_at":"2026-12-06T10:00:00.000Z"}"#, "event: friends", "data: {}", "data: {\"stray\":1}", "event: unknown", "data: {}"]
let events = lines.compactMap { reader.read(line: $0) }
check(events.count == 4, "four events read")
if case .hello(let list)? = events.first { check(list.me.code == "AAAA-AAAA" && list.people.first?.online == true, "hello read") } else { check(false, "hello read") }
if events.count > 1, case .presence(let p) = events[1] { check(p.online == false && OnlineChat.serverDate(p.last_seen) != nil, "presence read") } else { check(false, "presence read") }
check(events.count > 3 && events[3] == .friendsChanged, "friends change read")
check(OnlineChat.url(server: "https://thambi.example", path: "events")?.absoluteString == "https://thambi.example/v1/chat/events", "chat address")
check(OnlineChat.url(server: "http://127.0.0.1:8790/v1/messages", path: "send")?.absoluteString == "http://127.0.0.1:8790/v1/chat/send", "chat address from a pasted endpoint")
check(OnlineChat.url(server: "http://example.com", path: "send") == nil, "no plain http to other machines")
let seen = OnlineChat.Person(code: "B", name: "B", state: "friend", public_key: nil, online: false, last_seen: "2026-12-06T10:00:00.000Z")
check(OnlineChat.statusLine(seen, now: OnlineChat.serverDate("2026-12-06T10:05:00.000Z")!) == "Seen 5 min ago", "last seen")
check(OnlineChat.statusLine(OnlineChat.Person(code: "B", name: "B", state: "friend", public_key: nil, online: true, last_seen: nil)) == "Online", "online")

// MARK: An answer while it is being written
/// Feeds pieces that arrive at `times` through the gathering, with the wake-ups it asks for, and
/// returns what is shown and when.
func gathered(_ times: [Double]) -> [(text: String, at: Double)] {
    var pieces = StreamGathering(), shown: [(text: String, at: Double)] = [], turnAt: Double?
    for (index, now) in times.enumerated() {
        if let due = turnAt, due <= now {
            if let text = pieces.turn(at: due) { shown.append((text, due)) }
            turnAt = nil
        }
        switch pieces.add("\(index)", at: now) {
        case .show(let text): shown.append((text, now))
        case .wait(let seconds): turnAt = now + seconds
        case .keep: break
        }
    }
    // The answer has ended.
    if let text = pieces.turn(at: times.last ?? 0) { shown.append((text, times.last ?? 0)) }
    return shown
}
let fast = gathered((0..<500).map { Double($0) * 0.01 })
check(fast.count <= 62 && fast.count >= 55, "five seconds of fast text are drawn at most twelve times a second (\(fast.count))")
check(fast.first?.text == "0" && fast.last?.text == "499", "the first piece shows at once and the last one always arrives")
check(zip(fast, fast.dropFirst()).dropLast().allSatisfy { $1.at - $0.at > 1 / 12.0 - 0.000001 }, "never closer together than that")
check(zip(fast, fast.dropFirst()).allSatisfy { Int($0.text)! < Int($1.text)! }, "never an older text after a newer one")
check(gathered((0..<20).map { Double($0) * 0.2 }).map(\.text) == (0..<20).map(String.init), "slow text is shown as it comes")
var ended = StreamGathering()
check(ended.add("a", at: 0) == .show("a") && ended.turn(at: 1) == nil, "nothing waits, nothing is shown twice")

let answer = "# Heat\n\nIt **flows**:\n- from hot\n- to cold\n\n$$Q = mc\\Delta T$$\n\n```swift\nlet q = 1\n\nlet r = 2\n```\n   \nDone."
let parts = AnswerParts.read(answer)
check(parts.count == 4, "an answer is cut into text, a formula, code and text")
if parts.count == 4, case .lines(let lines) = parts[0], case .formula(let latex) = parts[1], case .code(let code) = parts[2], case .lines(let end) = parts[3] {
    check(lines.map(\.kind) == [.heading, .spacer, .paragraph, .bullet(level: 0), .bullet(level: 0)] && lines[2].plainText == "It flows:", "its lines")
    check(latex == "Q = mc\\Delta T" && code == "let q = 1\n\nlet r = 2" && end.map(\.plainText) == ["Done."], "its formula, code and end")
} else { check(false, "the parts of an answer") }
check(AnswerParts.of(answer) == parts && AnswerParts.of(answer) == parts, "kept parts are the same parts")
check(AnswerParts.read("a\n```\nb").count == 2 && AnswerParts.read(" \n").isEmpty, "code that is still open, and nothing at all")
check((0...answer.count).allSatisfy { AnswerParts.of(String(answer.prefix($0)), isGrowing: true) == AnswerParts.read(String(answer.prefix($0))) }, "an answer that grows reads the same at every length")

checkEarlierAnswers()

// MARK: Concept map (the same tables as ConceptMapTests.cs)

let mapReply = """
[DRAW]
type: flow
title: Cells
box cell "Cell"
box nucleus "Nucleus"
arrow cell -> nucleus "has a"
step
box dna "DNA"
arrow nucleus -> dna "holds"
[/DRAW]
"""
func boxes(_ count: Int, arrows: Bool = true) -> String {
    (1...count).map { "box b\($0) \"Idea \($0)\"" + (arrows && $0 > 1 ? "\narrow b1 -> b\($0) \"needs\"" : "") }.joined(separator: "\n")
}
check(ConceptMap.read(mapReply)?.drawing.stepCount == 2 && ConceptMap.read(mapReply)?.drawing.title == "Cells", "a map with two parts is read")
check(ConceptMap.read(mapReply).map { !$0.source.contains("[") && ConceptMap.drawing(of: $0.source) != nil } == true, "what is kept is the drawing alone, and is read again")
check(ConceptMap.read("Here it is.\n" + mapReply) != nil, "words around a map don't matter")
check(ConceptMap.read("type: flow\n" + boxes(3)) != nil, "a map without the marks around it is read")
check(ConceptMap.read("[DRAW]\ntype: flow\n" + boxes(20) + "\n[/DRAW]") != nil, "a few boxes too many are still a map")
for (reply, name) in [("I can't draw that.", "words alone"), ("", "nothing"), ("[DRAW]\ntype: flow\n" + boxes(3, arrows: false) + "\n[/DRAW]", "boxes without an arrow"),
                      ("[DRAW]\ntype: flow\nbox a \"Alone\"\n[/DRAW]", "one box"), ("[DRAW]\ntype: plot\nplot x from 0 to 1 \"x\"\n[/DRAW]", "a graph"),
                      ("[DRAW]\ntype: model\nmodel: heart\n[/DRAW]", "a ready-made model")] {
    check(ConceptMap.read(reply) == nil, "no map: \(name)")
}
check(ConceptMap.drawing(of: "type: flow\n" + boxes(3) + String(repeating: " ", count: ConceptMap.maximumSourceCharacters)) == nil, "a kept map that has grown too long is not read")
check(ConceptMap.fileName(subject: "Physics") == "349096910d3c474b61ec0cc7.json", "file of a subject: \(ConceptMap.fileName(subject: "Physics"))")
check(ConceptMap.fileName(subject: "../a/b") != ConceptMap.fileName(subject: "a/b") && !ConceptMap.fileName(subject: "../a/b").contains("/"), "a subject's name never becomes a path")
check(ConceptMap.systemPrompt.hasPrefix("you draw a concept map") && ConceptMap.systemPrompt.contains("\n\ndrawing:\n"), "the drawing language follows the rules of a map")

// MARK: Revision (the same tables as StudyRevisionTests.cs)

let threeParts = "Osmosis is water moving through a membrane. It needs no energy.\n\nDiffusion is particles spreading out.\n\nWhy do cells swell? What stops it?"
check(StudyRevision.script(from: threeParts) == threeParts, "a good reply is kept as it is")
check(StudyRevision.script(from: "# Osmosis\n\n**Osmosis** is water moving.\n- It needs no energy.") == "Osmosis is water moving.\n\nIt needs no energy.", "headings and marks of Markdown go")
check(StudyRevision.script(from: "One is first. Two is second.\n\nThree is third. And then the fo") == "One is first. Two is second.\n\nThree is third.", "a sentence cut off at the limit goes")
check(StudyRevision.script(from: "One is first.\n\nTwo is second.\n\nand the") == "One is first.\n\nTwo is second.", "a part that is only cut off goes")
check(StudyRevision.script(from: "A is a. B is b. C is c. D is d.") == "A is a. B is b. C is c.\n\nD is d.", "a reply in one piece becomes parts of three sentences")
for reply in ["", "   \n", "Only one sentence.", "no end of a sentence anywhere", "# Heading"] { check(StudyRevision.script(from: reply) == nil, "too little to listen to: \(reply)") }
check(StudyRevision.title(of: "# Revision: Unit 1\n\nText.") == "Revision: Unit 1" && StudyRevision.title(of: "Text.") == nil && StudyRevision.title(of: "") == nil, "title of a note")
check(StudyRevision.noteTitle(for: "Unit 1") == "Revision: Unit 1", "title of a revision")
let noteParts = StudyRevision.parts(of: "# Title\n\nOne   here. Two\nthere.\n\n## Next\n\n$$\\frac{a}{b}$$\n\n---\n\n| x | y |\n|---|---|\n| 1 | |\n")
check(noteParts.map(\.text) == ["One here. Two there.", "Next", "a/b", "x, y. 1"], "everything in a note can be read: \(noteParts.map(\.text))")
check(noteParts.first?.sentences == ["One here.", "Two there."], "sentences of a part")

var reading = RevisionReading(parts: StudyRevision.parts(of: threeParts))!
check(RevisionReading(parts: []) == nil, "nothing to read")
check(reading.label == "Part 1 of 3" && reading.left.count == 5 && !reading.isAtLastPart, "a reading begins at the start")
reading.reached(part: 0, sentence: 1)
reading.pause()
check(reading.isPaused && reading.left.map(\.text) == ["It needs no energy.", "Diffusion is particles spreading out.", "Why do cells swell?", "What stops it?"], "it goes on with the sentence it was in")
reading.next()
check(reading.isPaused && reading.label == "Part 2 of 3", "skipping while paused stays paused")
reading.goOn()
reading.back()
check(!reading.isPaused && reading.part == 0 && reading.sentence == 0, "back one part begins at its start")
reading.reached(part: 0, sentence: 1)
reading.back()
check(reading.part == 0 && reading.sentence == 0, "back in the first part goes to its start")
reading.next(); reading.next(); reading.reached(part: 2, sentence: 1); reading.next()
check(reading.isAtLastPart && reading.sentence == 1, "there is nothing after the last part")
reading.reached(part: 3, sentence: 0); reading.reached(part: 1, sentence: 9); reading.reached(part: -1, sentence: 0)
check(reading.part == 2 && reading.sentence == 1, "a place that does not exist is ignored")

func savedRevision(_ material: UUID, _ note: UUID, _ file: String) -> SavedRevision {
    SavedRevision(materialID: material, noteID: note, noteFile: file, pages: 12, passages: 30, characters: 9_000, madeAt: Date(timeIntervalSince1970: 0))
}
let (fileA, fileB, noteA, noteB) = (UUID(), UUID(), UUID(), UUID())
let first = savedRevision(fileA, noteA, "Revision- Unit 1.md")
check(first.isCurrent(pages: 12, passages: 30, characters: 9_000), "a file that is as it was")
check(!first.isCurrent(pages: 13, passages: 30, characters: 9_000) && !first.isCurrent(pages: 12, passages: 31, characters: 9_000) && !first.isCurrent(pages: 12, passages: 30, characters: 9_001), "a file that has changed")
check(SavedRevision.list([first], adding: savedRevision(fileA, noteB, "Revision- Unit 1 2.md"), notes: [noteA, noteB]).map(\.noteID) == [noteB], "a new revision takes the place of the old one")
let sameName = savedRevision(fileB, noteB, "Revision- Unit 1.md")
check(SavedRevision.list([first], adding: sameName, notes: [noteB]) == [sameName], "the name of a deleted note belongs to the new one")
check(SavedRevision.list([first], adding: sameName, notes: [noteA, noteB]) == [first, sameName], "a renamed note keeps its revision")

print(failures == 0 ? "ALL \(passes) PASSED" : "\(failures) FAILED, \(passes) passed")
exit(failures == 0 ? 0 : 1)
