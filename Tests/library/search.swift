import Foundation

/// How often the word search brings up the right passage: 60 questions as students ask them, about
/// made-up notes in three subjects (Tests/fixtures/search/library.json, read by the Windows tests
/// too). All subjects are searched together, as for a spoken question.
struct SearchQuality {
    struct Table: Decodable {
        struct Counts: Decodable, Equatable { var first: Int, firstThree: Int, leftAlone: Int }
        struct Subject: Decodable { var name: String, passages: [Passage] }
        struct Passage: Decodable { var id: String, text: String }
        struct Question: Decodable { var ask: String, expect: [String] }
        var measured: Counts, floor: Counts, subjects: [Subject], questions: [Question]
    }

    let table: Table
    let ids: [String]
    private let index: StudyLibrary.SearchIndex

    /// `meaning` turns texts into vectors (the Mac's language model); without it words alone count.
    init?(path: String = "Tests/fixtures/search/library.json", meaning: (([String]) -> [[Float]])? = nil) {
        guard let data = FileManager.default.contents(atPath: path), let table = try? JSONDecoder().decode(Table.self, from: data) else { return nil }
        self.table = table
        ids = table.subjects.flatMap { $0.passages.map(\.id) }
        let texts = table.subjects.flatMap { $0.passages.map(\.text) }
        let vectors = meaning?(texts) ?? texts.map { _ in [] }
        let materials = table.subjects.flatMap { subject in repeatElement(UUID(), count: subject.passages.count) }
        index = StudyLibrary.SearchIndex(passages: texts.indices.map {
            StudyPassage(materialID: materials[$0], page: $0 + 1, text: texts[$0], meaning: vectors[$0])
        })
    }

    struct Result {
        var question: Table.Question
        /// Best first. The app sends up to four with a spoken question.
        var found: [String]
        /// Good enough to be sent with a spoken question.
        var isSent: Bool
        /// Where the first right passage stands, from 0.
        var place: Int? { found.firstIndex(where: question.expect.contains) }
    }

    func results(questionMeaning: ((String) -> [Float])? = nil) -> [Result] {
        table.questions.map { question in
            let matches = StudyLibrary.search(question.ask, questionMeaning: questionMeaning?(question.ask) ?? [], in: index, limit: 4)
            return Result(question: question, found: matches.map { ids[$0.passageIndex] }, isSent: StudyLibrary.matchesAreRelevant(matches))
        }
    }

    /// Right passage first; right passage among the first three; and, of the questions the notes don't
    /// answer, how many are left without passages.
    static func counts(_ results: [Result]) -> Table.Counts {
        Table.Counts(first: results.filter { $0.place == 0 }.count, firstThree: results.filter { ($0.place ?? 9) < 3 }.count,
                     leftAlone: results.filter { $0.question.expect.isEmpty && !$0.isSent }.count)
    }

    static func summary(_ results: [Result]) -> String {
        let counts = counts(results), answerable = results.filter { !$0.question.expect.isEmpty }.count
        return "right passage first: \(counts.first) of \(answerable), among the first three: \(counts.firstThree) of \(answerable), "
            + "left alone when the notes don't answer: \(counts.leftAlone) of \(results.count - answerable)"
    }
}

func checkSearchQuality() {
    guard let quality = SearchQuality() else { return check(false, "the search questions can be read") }
    let table = quality.table
    check(table.questions.count == 60 && table.subjects.count == 3 && table.subjects.allSatisfy { (12...20).contains($0.passages.count) }, "60 questions on three subjects")
    check(Set(quality.ids).count == quality.ids.count && table.questions.allSatisfy { Set($0.expect).isSubset(of: quality.ids) }, "every expected passage is there")
    check(table.subjects.allSatisfy { $0.passages.allSatisfy { $0.text.count <= StudyLibrary.passageTargetCharacters } }, "each passage is one passage in the app too")

    // Tamil and Hindi vowel signs belong to their word (Windows once cut words at them).
    check(StudyLibrary.searchWords(in: "கா மின்னோட்டம், node-க்குள் बिजली 5") == ["மின்னோட்டம்", "node", "க்குள்", "बिजली", "5"], "Tamil and Hindi words are whole")

    let results = quality.results(), counts = SearchQuality.counts(results), floor = table.floor
    print("Search by words, " + SearchQuality.summary(results))
    check(counts.first >= floor.first, "right passage first: \(counts.first), at least \(floor.first)")
    check(counts.firstThree >= floor.firstThree, "right passage in the first three: \(counts.firstThree), at least \(floor.firstThree)")
    check(counts.leftAlone >= floor.leftAlone, "no passages for what the notes don't answer: \(counts.leftAlone), at least \(floor.leftAlone)")
}
