//
//  The rules for what goes along with a question (AskCost.swift, AnthropicRequest.swift). The
//  tables are in Tests/fixtures/ask-cost.json, which the Windows tests read too.
//

import CoreGraphics
import Foundation

typealias Example = [String: Any]

let askExamples: Example = {
    guard let data = FileManager.default.contents(atPath: "Tests/fixtures/ask-cost.json"),
          let read = try? JSONSerialization.jsonObject(with: data) as? Example else { return [:] }
    return read
}()

/// One table of the shared file. An empty or missing one counts as a failure.
func examples(_ name: String) -> [Example] {
    let table = askExamples[name] as? [Example] ?? []
    check(!table.isEmpty, "the shared table \(name) is there")
    return table
}

extension Dictionary where Key == String, Value == Any {
    func text(_ name: String) -> String { self[name] as? String ?? "" }
    func texts(_ name: String) -> [String] { self[name] as? [String] ?? [] }
    func number(_ name: String) -> Double { (self[name] as? NSNumber)?.doubleValue ?? .nan }
    func count(_ name: String) -> Int { (self[name] as? NSNumber)?.intValue ?? -1 }
    func counts(_ name: String) -> [Int] { (self[name] as? [NSNumber])?.map(\.intValue) ?? [] }
    func flag(_ name: String) -> Bool { (self[name] as? NSNumber)?.boolValue ?? false }
    func records(_ name: String) -> [Example] { self[name] as? [Example] ?? [] }
}

// MARK: - The request

/// "5m", "1h", or nil for a block that is not kept.
private func keptFor(_ block: Example) -> String? {
    guard let mark = block["cache_control"] as? Example, mark.text("type") == "ephemeral" else { return nil }
    return mark["ttl"] == nil ? "5m" : mark.text("ttl")
}

/// Every mark in a request, in the order the AI service reads them.
private func marks(in body: Example) -> [String] {
    let inMessages = body.records("messages").flatMap { $0.records("content") }
    return (body.records("system") + inMessages).compactMap(keptFor)
}

func checkAnthropicRequest() {
    for example in examples("cacheMarks") {
        let wanted = Set(example.texts("wanted").compactMap(CacheMarks.Place.init(rawValue:)))
        check(CacheMarks.kept(of: wanted) == Set(example.texts("kept").compactMap(CacheMarks.Place.init(rawValue:))), "marks kept of \(example.texts("wanted"))")
    }
    // Every combination, not only the usual ones.
    let places = CacheMarks.Place.allCases
    for bits in 0..<(1 << places.count) {
        let wanted = Set(places.enumerated().filter { bits & (1 << $0.offset) != 0 }.map(\.element))
        let kept = CacheMarks.kept(of: wanted)
        check(kept.count == min(wanted.count, 4) && kept.isSubset(of: wanted), "never a fifth mark, none lost for nothing: \(wanted.map(\.rawValue).sorted())")
    }

    for example in examples("requestBlocks") {
        let has = Set(example.texts("has"))
        func text(_ name: String) -> String? { has.contains(name) ? "text of \(name)" : nil }
        let body = AnthropicRequest(
            model: AnthropicRequest.defaultModel, systemPrompt: text("common") ?? "", personalInstructions: text("personal"), subjectMemoryText: text("subject"),
            documentText: text("document"), extraInstructions: text("extra"), passagesText: text("passages"),
            history: has.contains("history") ? [.init(question: "one", answer: "first"), .init(question: "two", answer: "second")] : [],
            marksEndOfHistory: true, userPrompt: "three"
        ).makeRequestBody()
        let blocks = body.records("system").map { block in block.text("text").replacingOccurrences(of: "text of ", with: "") + (keptFor(block).map { " " + $0 } ?? "") }
        check(blocks == example.texts("blocks"), "blocks with \(example.texts("has")): \(blocks)")
        let messages = body.records("messages")
        let answers = messages.filter { $0.text("role") == "assistant" }
        let end = answers.isEmpty ? "none" : answers.last?.records("content").first.flatMap(keptFor) ?? "plain"
        check(end == example.text("history"), "end of the history with \(example.texts("has")): \(end)")
        check(answers.dropLast().allSatisfy { $0["content"] is String }, "only the last answer can carry a mark")
        let found = marks(in: body)
        check(found.count <= 4 && found == found.sorted(), "at most four marks, the hours first: \(found)")
    }

    // Two students who asked the same thing share the first block, letter for letter.
    func body(remembering memory: String) -> Example {
        AnthropicRequest(model: AnthropicRequest.defaultModel, systemPrompt: "the same for everyone", personalInstructions: ThambiMemory.promptSection(for: memory), userPrompt: "hello").makeRequestBody()
    }
    let one = body(remembering: ThambiMemory.adding(["keep answers short"], to: "")), other = body(remembering: ThambiMemory.adding(["I study DBMS"], to: ""))
    check(NSDictionary(dictionary: one.records("system")[0]).isEqual(to: other.records("system")[0]), "the first block is the same for two students")
    check(one.records("system")[1].text("text") != other.records("system")[1].text("text"), "what they told Thambi stands apart from it")
    check(!one.records("system")[0].text("text").contains("short"), "and is not in the shared block")

    // The rest of a request.
    var request = AnthropicRequest(model: "someone/else", systemPrompt: "rules", maximumOutputTokens: 9_000, images: [
        .init(data: Data([0x89, 0x50, 0x4E, 0x47, 1]), label: "a pasted picture"), .init(data: Data([0xFF, 0xD8, 0xFF]), label: "a screen")
    ], history: [.init(question: "one", answer: "first"), .init(question: "two", answer: " \n"), .init(question: "", answer: "third")], marksEndOfHistory: true, userPrompt: "what is this")
    let whole = request.makeRequestBody()
    check(whole.text("model") == AnthropicRequest.defaultModel && whole["thinking"] != nil, "a model that isn't allowed becomes the usual one")
    check(whole.count("max_tokens") == AnthropicRequest.hardMaximumOutputTokens && whole.flag("stream"), "the answer has a longest length")
    let messages = whole.records("messages")
    check(messages.map { $0.text("role") } == ["user", "assistant", "user"], "an exchange with nothing in it is left out")
    check(messages[1].records("content").first.flatMap(keptFor) == "5m", "the mark then sits on the last one that is sent")
    let content = messages[2].records("content")
    check(content.map { $0.text("type") } == ["image", "text", "image", "text", "text"], "each picture is followed by its label, the question comes last")
    check(content.compactMap { ($0["source"] as? Example)?.text("media_type") } == ["image/png", "image/jpeg"], "the kind of picture comes from its first bytes")
    check(content.last?.text("text") == "what is this" && (content[0]["source"] as? Example)?.text("data") == "iVBORwE=", "the words and the picture arrive whole")
    request.model = "anthropic/claude-sonnet-5.5"
    check(request.makeRequestBody()["thinking"] == nil, "sonnet gets no thinking switch")
    check(((try? request.makeRequestData()).flatMap { try? JSONSerialization.jsonObject(with: $0) } as? Example)?.records("messages").count == 3, "the request can be written down")
}

// MARK: - The conversation

func checkAskHistory() {
    for example in examples("historyWindow") {
        check(HistoryWindow.trimmed(example.count("count")) == example.count("drop"), "drop from \(example.count("count")) exchanges")
    }
    // The start of the conversation stays the same for four questions in a row.
    var kept = Array(0..<10), starts: [Int] = []
    for next in 10..<22 {
        kept.append(next)
        kept.removeFirst(HistoryWindow.trimmed(kept.count))
        starts.append(kept[0])
        check(kept.count <= HistoryWindow.most, "never more than ten")
    }
    check(starts == [4, 4, 4, 4, 8, 8, 8, 8, 12, 12, 12, 12], "four at once: \(starts)")

    for example in examples("historyPlan") {
        let exchanges = example.records("exchanges").map { HistoryPlan.Exchange(question: $0.text("question"), answer: $0.text("answer"), age: $0.number("age")) }
        let plan = HistoryPlan.plan(question: example.text("question"), exchanges: exchanges, sendsPassages: example.flag("sendsPassages"))
        check(plan == HistoryPlan(send: example.count("send"), forget: example.count("forget"), marksTheEnd: example.flag("marksTheEnd"), keepsTheEndOfTheLastAnswer: example.flag("keepsTheEnd")),
              "\(example.text("why")): \(plan)")
        check(plan.send + plan.forget <= exchanges.count, "nothing forgotten goes along: \(example.text("why"))")
    }
    for example in examples("goOn") { check(GoOn.isAsked(example.text("question")) == example.flag("is"), "go on? \(example.text("question"))") }
    check(GoOn.isAsked(GoOn.question), "the button asks to go on")
    for example in examples("goOnSearch") {
        check(GoOn.searchQuestion(example.text("question"), earlier: example.texts("earlier")) == example.text("search"), "search for \(example.text("question")) after \(example.texts("earlier"))")
    }

    let long = (0..<2_000).map { String($0 % 10) }.joined() + "the middle" + (0..<2_000).map { String($0 % 7) }.joined() + "the end"
    check(HistoryPlan.shortened("short", keepsTheEnd: true) == "short" && HistoryPlan.shortened("short", keepsTheEnd: false) == "short", "a short answer goes along whole")
    check(HistoryPlan.shortened(long, keepsTheEnd: false) == long.prefix(600) + " ... (shortened)", "a long one with its beginning")
    check(HistoryPlan.shortened(long, keepsTheEnd: true) == "(shortened) ... " + long.suffix(3_000), "or with its end")
    check(HistoryPlan.shortened(String(long.prefix(3_000)), keepsTheEnd: true).count == 3_000, "which may be the whole answer")
}

// MARK: - The screens

func checkAskScreens() {
    func screens(_ example: Example) -> [ScreenChoice.Screen] {
        example.records("screens").map { ScreenChoice.Screen(hasPointer: $0.flag("pointer"), hasFrontWindow: $0.flag("front"), hasStudentMark: $0.flag("drawn")) }
    }
    for example in examples("screenChoice") {
        let choice = ScreenChoice.choose(question: example.text("question"), screens: screens(example))
        check(choice == ScreenChoice(indexes: example.counts("indexes"), leavesSomeOut: example.flag("leavesSomeOut")), "\(example.text("why")): \(choice)")
    }
    let two = [ScreenChoice.Screen(hasPointer: true), ScreenChoice.Screen()]
    for name in ScreenChoice.namesOtherScreens {
        check(ScreenChoice.choose(question: "what is on the \(name) now", screens: two).indexes == [0, 1], "\(name) means all of them")
    }
    for example in examples("secondLook") {
        let chosen = ScreenChoice.forSecondLook(screens: screens(example), shown: example.counts("shown"), allowed: example.count("allowed"))
        check(chosen == example.counts("indexes"), "second look, \(example.count("allowed")) allowed, shown \(example.counts("shown")): \(chosen)")
    }
    for example in examples("screenLabels") {
        let label = ScreenChoice.label(position: example.count("position"), of: example.count("count"), hasPointer: example.flag("pointer"))
        check(label == example.text("label"), "label: \(label)")
    }
    for example in examples("otherScreensTag") {
        check(ScreenChoice.asksForOtherScreens(example.text("reply")) == example.flag("asks"), "asks for the others? \(example.text("reply"))")
        check(ScreenChoice.withoutTag(example.text("reply")) == example.text("rest"), "without the tag: \(example.text("reply"))")
    }
    check(ScreenChoice.leftOutNote(screenCount: 3) == "\n\n(the student has 3 screens; only the ones that seem to matter are shown. if what they ask about is clearly on another one, reply with exactly [OTHER SCREENS] and nothing else.)", "the note about screens left out")
    for example in examples("noPicture") {
        check(ScreenChoice.isPlainlyNotAboutTheScreen(example.text("question"), somethingWasDrawn: example.flag("drawn")) == example.flag("noPicture"), "no picture? \(example.text("question"))")
    }
    for example in examples("frontScreen") {
        func rect(_ numbers: [Int]) -> CGRect { CGRect(x: numbers[0], y: numbers[1], width: numbers[2], height: numbers[3]) }
        let displays = (example["displays"] as? [[NSNumber]] ?? []).map { rect($0.map(\.intValue)) }
        check(ScreenChoice.screen(holding: rect(example.counts("window")), among: displays) == (example["index"] as? NSNumber)?.intValue, "the screen of the window at \(example.counts("window"))")
    }
}

// MARK: - The passages

func checkAskPassages() {
    for example in examples("weakMatches") {
        let matches = (example["scores"] as? [NSNumber] ?? []).enumerated().map { StudyLibrary.Match(passageIndex: $0.offset, score: $0.element.doubleValue, wordScore: 0, meaningScore: 0) }
        let kept = StudyLibrary.withoutWeakMatches(matches)
        check(kept == Array(matches.prefix(example.count("keep"))), "strong enough of \(matches.map(\.score)): \(kept.count)")
    }
    for example in examples("repeatedEdges") {
        let pages = example.texts("pages"), cleaned = StudyLibrary.withoutRepeatedEdges(pages)
        check(cleaned == example.texts("cleaned"), "\(example.text("why")): \(cleaned)")
        check(cleaned.count == pages.count, "every page keeps its number: \(example.text("why"))")
    }

    // The same text twice counts once, however it is written.
    let one = UUID(), two = UUID()
    let index = StudyLibrary.SearchIndex(passages: [
        StudyPassage(materialID: one, page: 1, text: "Deadlock needs four conditions: mutual exclusion, hold and wait."),
        StudyPassage(materialID: two, page: 7, text: "DEADLOCK needs four conditions,\nmutual exclusion - hold and wait"),
        StudyPassage(materialID: two, page: 9, text: "Deadlock avoidance uses the banker's algorithm."),
        StudyPassage(materialID: one, page: 3, text: "Paging divides memory into frames.")
    ])
    let found = StudyLibrary.search("deadlock conditions", questionMeaning: [], in: index)
    check(found.count == 2 && Set(found.map { index.passages[$0.passageIndex].page }).contains(9), "the same words in two files count once: \(found.map(\.passageIndex))")
}

// MARK: - An answer that was cut off

func checkCutOffAnswers() {
    for example in examples("cutOff") {
        let kept = CutOffAnswer.toLastSentence(example.text("reply"))
        check(kept == example.text("kept"), "\(example.text("why")): \(kept)")
        check(CutOffAnswer.toLastSentence(kept) == kept, "cutting again changes nothing: \(example.text("why"))")
    }
    for example in examples("cutOffInside") {
        check(CutOffAnswer.endsInsideNotesOrDrawing(example.text("reply")) == example.flag("inside"), "inside notes or a drawing? \(example.text("reply"))")
    }
    func event(_ text: String) -> Example { (try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? Example) ?? [:] }
    check(CutOffAnswer.isTold(by: event(#"{"type":"message_delta","delta":{"stop_reason":"max_tokens","stop_sequence":null},"usage":{"output_tokens":1500}}"#)), "the stream says it was cut off")
    for other in [#"{"type":"message_delta","delta":{"stop_reason":"end_turn"}}"#, #"{"type":"message_delta","delta":{"stop_reason":null}}"#, #"{"type":"content_block_delta","delta":{"type":"text_delta","text":"max_tokens"}}"#, "{}"] {
        check(!CutOffAnswer.isTold(by: event(other)), "not cut off: \(other)")
    }
    // What the button and the voice offer is understood when the student says it.
    check(GoOn.isAsked(CutOffAnswer.buttonTitle) && CutOffAnswer.spokenNote.contains("say \(GoOn.question) "), "the words offered are the ones understood")
}

// MARK: - Sooner to the first word

func checkAheadOfTime() {
    for example in examples("aheadOfTime") {
        let age = (example["age"] as? NSNumber)?.doubleValue, name = age.map { "\($0) seconds" } ?? "nothing yet"
        if let age { check(AheadOfTime.arePicturesFresh(age: age) == example.flag("picturesFresh"), "pictures after \(name)") }
        check(AheadOfTime.isConnectionDue(age: age) == example.flag("connectionDue"), "connection after \(name)")
        check(AheadOfTime.isSpeechPassDue(age: age) == example.flag("speechPassDue"), "speech pass after \(name)")
    }
    for example in examples("namesAPlace") {
        check(AheadOfTime.namesAPlace(example.text("reply")) == example.flag("does"), "names a place? \(example.text("reply"))")
    }
}

// MARK: - The first sentence while the rest arrives

func checkAnswerOpening() {
    for example in examples("answerOpening") {
        let expected: AnswerOpening.Look = switch example.text("look") {
        case "wait": .wait
        case "opening": .opening(example.text("opening"))
        default: .none
        }
        let look = AnswerOpening.look(at: example.text("text"))
        check(look == expected, "\(example.text("why")): \(look)")
        guard case .opening(let opening) = expected else { continue }
        check(example.text("text").hasPrefix(opening), "the opening is how the answer begins: \(example.text("why"))")
        // However the pieces arrive, it is found once and is the same.
        var found: AnswerOpening.Look = .wait
        for length in 0...example.text("text").count where found == .wait { found = AnswerOpening.look(at: String(example.text("text").prefix(length))) }
        check(found == expected, "found letter by letter: \(example.text("why")): \(found)")
    }

    // A character that is not seen must not keep it looking for ever.
    for hidden in ["\u{200B}", "\u{200B}[POINT:1,2:x]", "yes. \u{200B}", "yes. \u{200B} it is a deadlock"] { check(AnswerOpening.look(at: hidden) == .none, "a hidden character ends the wait") }

    typealias Piece = AnswerOpening.Piece<String>
    check(AnswerOpening.withWords([Piece(text: "a.", shows: ["point"]), Piece(text: "", shows: ["one"]), Piece(text: "", shows: ["two"])]) == [Piece(text: "a.", shows: ["point", "one", "two"])],
          "what comes after the last words appears with them")
    let early = [Piece(text: "", shows: ["one"]), Piece(text: "a.")], silent = [Piece(text: "", shows: ["one"])]
    check(AnswerOpening.withWords(early) == early && AnswerOpening.withWords(silent) == silent && AnswerOpening.withWords([Piece]()).isEmpty, "nothing else is moved")
    for example in examples("answerRest") {
        func pieces(_ name: String) -> [Piece] { example.records(name).map { Piece(text: $0.text("text"), shows: $0.texts("shows")) } }
        let rest = AnswerOpening.remaining(after: pieces("heard"), in: pieces("pieces"))
        check(rest == pieces("rest"), "\(example.text("why")): \(rest)")
    }

    func isAllowed(_ exception: Int? = nil) -> Bool {
        AnswerOpening.isAllowed(asksForDrawing: exception == 0, asksForWriting: exception == 1, asksForDoing: exception == 2,
                                mayHandOver: exception == 3, leavesScreensOut: exception == 4, hasSomethingToSayFirst: exception == 5)
    }
    check(isAllowed() == AnswerOpening.isEnabled, "a plain question may begin early")
    for exception in 0..<6 { check(!isAllowed(exception), "not early in case \(exception)") }
}
