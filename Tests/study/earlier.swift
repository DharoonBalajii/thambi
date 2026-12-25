// The same typed question again: when the answer the student already has is shown. The table is
// Tests/fixtures/local-answers.json, and the Windows app is tested with the same one.
import Foundation

func checkEarlierAnswers() {
    guard let data = FileManager.default.contents(atPath: "Tests/fixtures/local-answers.json"),
          let table = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
          let usual = table["earlierUsual"] as? [String: Any], let rows = table["earlier"] as? [[String: Any]], rows.count >= 15,
          let fingerprints = table["fingerprints"] as? [[String: Any]], fingerprints.count >= 5,
          let lines = table["earlierLines"] as? [[String: Any]], !lines.isEmpty else {
        check(false, "the table of earlier answers can be read")
        return
    }
    let now = Date(timeIntervalSinceReferenceDate: 800_000_000)

    struct Asked {
        var question: String, subject: String?, format: StudyAnswerFormat, with: EarlierAnswer.AskedWith
    }
    func asked(_ changes: Any?) -> Asked {
        let row = usual.merging(changes as? [String: Any] ?? [:]) { _, new in new }
        let at = now.addingTimeInterval(-(row["daysAgo"] as! Double) * 86_400)
        return Asked(question: row["question"] as! String, subject: row["subject"] as? String, format: StudyAnswerFormat(rawValue: row["marks"] as! Int)!,
                     with: .init(at: at, mode: row["mode"] as! String, language: row["language"] as! String, materials: row["materials"] as! String))
    }
    func conversation(_ kept: Asked, answer: String, isMarked: Bool = true) -> SavedConversation {
        SavedConversation(messages: [
            .init(isStudent: true, text: kept.question, subject: kept.subject),
            .init(isStudent: false, text: answer, subject: kept.subject, format: kept.format, askedWith: isMarked ? kept.with : nil),
        ])
    }
    func find(_ asked: Asked, in conversations: [SavedConversation]) -> SavedConversation.Message? {
        EarlierAnswer.find(asked.question, subject: asked.subject, format: asked.format, asked: asked.with, in: conversations)
    }

    for row in rows {
        let changes = row["kept"] as? [String: Any]
        let kept = conversation(asked(changes), answer: "It waits.", isMarked: changes?["isMarked"] as? Bool ?? true)
        let found = find(asked(row["now"]), in: [kept])
        check((found?.text == "It waits.") == (row["found"] as! Bool), "the same question again: \(row["why"] ?? "?")")
    }

    // The newest one, wherever it stands.
    let old = conversation(asked(["daysAgo": 5.0]), answer: "Older."), new = conversation(asked(["daysAgo": 2.0]), answer: "Newer.")
    check(find(asked(nil), in: [old, new])?.text == "Newer." && find(asked(nil), in: [new, old])?.text == "Newer.", "the newest answer is shown")
    check(find(asked(nil), in: []) == nil, "nothing kept, nothing found")

    // Kept and read back, and conversations from before this still open.
    let copy = try? JSONDecoder().decode(SavedConversation.self, from: JSONEncoder().encode(new))
    check(copy == new && find(asked(nil), in: [copy].compactMap { $0 })?.text == "Newer.", "what an answer was asked with is kept with it")
    let before = #"{"id":"0B0E2B0C-1111-4222-8333-444455556666","createdAt":1,"updatedAt":2,"messages":[{"isStudent":false,"text":"a","sources":[],"citedNumbers":[]}]}"#
    let opened = try? JSONDecoder().decode(SavedConversation.self, from: Data(before.utf8))
    check(opened?.messages.first?.text == "a" && opened?.messages.first?.askedWith == nil && opened?.messages.first?.isSum == nil, "a conversation from before this still opens")

    for row in fingerprints {
        let materials = (row["materials"] as! [[Any]]).map { (id: UUID(uuidString: $0[0] as! String)!, passages: $0[1] as! Int) }
        check(EarlierAnswer.fingerprint(materials) == row["is"] as? String, "fingerprint of \(materials.count), got \(EarlierAnswer.fingerprint(materials))")
    }
    for row in lines {
        let date = ISO8601DateFormatter().date(from: row["at"] as! String)!
        check(EarlierAnswer.line(for: date, in: TimeZone(identifier: "UTC")!) == row["is"] as? String, "the line under an earlier answer")
    }
}
