// What Thambi answers without the AI: commands, sums, and "say that again". The table is
// Tests/fixtures/local-answers.json, and the Windows app is tested with the same one.
import Foundation

func localAnswersTable() -> [String: Any] {
    guard let data = FileManager.default.contents(atPath: "Tests/fixtures/local-answers.json"),
          let table = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { return [:] }
    return table
}

func checkLocalAnswers() {
    let table = localAnswersTable()
    let usualMinutes = table["usualMinutes"] as? Int ?? 0
    /// A part that is missing or empty would prove nothing.
    func rows(_ part: String, atLeast fewest: Int) -> [[String: Any]] {
        let rows = table[part] as? [[String: Any]] ?? []
        check(rows.count >= fewest, "local answers: the table has its \(part), \(rows.count) rows")
        return rows
    }
    func match(_ text: String, pages: Set<LocalPage> = LocalPage.onMac) -> LocalReply? { LocalReply.match(text, pages: pages, usualMinutes: usualMinutes) }

    for row in rows("prepared", atLeast: 10) {
        let say = row["say"] as? String ?? "?", prepared = LocalReply.prepare(say)
        check(prepared == row["is"] as? String, "prepared \"\(say)\", got \"\(prepared)\"")
    }

    func command(_ row: [String: Any]) -> LocalReply? {
        switch row["is"] as? String {
        case "stop": return .stop
        case "clearMarks": return .clearMarks
        case "open": return (row["page"] as? String).flatMap(LocalPage.init(rawValue:)).map { .open($0) }
        case "startFocus": return (row["minutes"] as? Int).map { .startFocus(minutes: $0) }
        case "stopFocus": return .stopFocus
        case "repeatLast": return .repeatLast
        case "repeatEnd": return .repeatEnd
        case "repeatSlower": return .repeatSlower
        default: return nil
        }
    }
    for row in rows("commands", atLeast: 60) {
        let say = row["say"] as? String ?? "?", expected = command(row)
        check(expected != nil, "the row \"\(say)\" can be read")
        check(match(say, pages: Set(LocalPage.allCases)) == expected, "\"\(say)\" is a command, got \(String(describing: match(say, pages: Set(LocalPage.allCases))))")
        check(match(say) == (row["only"] as? String == "windows" ? nil : expected), "\"\(say)\" on a Mac")
    }

    for row in rows("sums", atLeast: 40) {
        let ask = row["ask"] as? String ?? "?", sum = LocalSum.parse(ask)
        check(sum?.page == row["page"] as? String && sum != nil, "\"\(ask)\" on the page, got \(sum?.page ?? "nothing")")
        check(sum?.voice == row["voice"] as? String && sum != nil, "\"\(ask)\" said, got \(sum?.voice ?? "nothing")")
        check(match(ask) == sum.map { .sum($0) }, "\"\(ask)\" is found among everything else")
    }

    let forTheAI = table["forTheAI"] as? [String] ?? []
    check(forTheAI.count >= 100, "local answers: the table has its questions for the AI")
    for question in forTheAI {
        let reply = match(question, pages: Set(LocalPage.allCases))
        check(reply == nil, "\"\(question)\" goes to the AI, got \(String(describing: reply))")
        check(LocalSum.parse(question) == nil, "\"\(question)\" is no sum")
    }
    check(match(String(repeating: "1 + ", count: 60) + "1") == nil && match(String(repeating: "stop ", count: 60)) == nil, "a very long text is not looked at")
    check(match("start focus") == .startFocus(minutes: usualMinutes) && LocalReply.match("start focus", pages: [], usualMinutes: 50) == .startFocus(minutes: 50), "without a number, the usual minutes")

    let start = Date(timeIntervalSinceReferenceDate: 800_000_000)
    for row in rows("spoken", atLeast: 5) {
        var memory = SpokenAnswerMemory()
        memory.said(row["said"] as? String ?? "", at: start)
        let now = start.addingTimeInterval(row["after"] as? Double ?? 0), why = row["why"] as? String ?? "?"
        check(memory.whole(at: now) == row["whole"] as? String, "said again, \(why)")
        check(memory.end(at: now) == row["end"] as? String, "the last part again, \(why)")
    }
    var memory = SpokenAnswerMemory()
    memory.saidAgain(at: start)
    check(memory.whole(at: start) == nil, "nothing to say again before the first answer")
    memory.said("One.", at: start)
    memory.said("Two.", at: start.addingTimeInterval(10))
    check(memory.whole(at: start.addingTimeInterval(20)) == "Two.", "only the last answer")
    memory.saidAgain(at: start.addingTimeInterval(500))
    check(memory.whole(at: start.addingTimeInterval(1_000)) == "Two.", "said again, the ten minutes begin again")
    memory.said("It is a queue.", at: start)
    memory.wentOn("First in, first out.", at: start.addingTimeInterval(30))
    check(memory.whole(at: start.addingTimeInterval(620)) == "It is a queue. First in, first out.", "an answer that is said in parts is kept whole")
    memory.wentOn("", at: start.addingTimeInterval(40))
    check(memory.whole(at: start.addingTimeInterval(630)) == "It is a queue. First in, first out.", "an answer whose rest never came")
    memory.forget()
    check(memory.whole(at: start.addingTimeInterval(501)) == nil, "forgotten")

    check(LocalReply.started(minutes: 25) == "25 minutes, starting now." && LocalReply.stopped(minutes: 12) == "Stopped. 12 minutes counted."
          && LocalReply.stopped(minutes: 1) == "Stopped. 1 minute counted." && LocalReply.stopped(minutes: 0) == "Stopped. 0 minutes counted.", "what is said about the timer")
}
