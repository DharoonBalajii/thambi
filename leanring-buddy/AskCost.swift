//
//  AskCost.swift
//  leanring-buddy
//
//  What goes along with a question, and what does not: the rules that keep one answer cheap and
//  quick. Pure rules, no screen, no clock and no network, unit-tested with the examples in
//  Tests/fixtures/ask-cost.json. Core/Ask/AskCost.cs is the same for Windows, held to the same
//  examples.
//

import CoreGraphics
import Foundation

// MARK: - What the AI service keeps between questions

/// The marks (`cache_control`) that let the AI service keep the text up to that place. A request
/// with more than four is refused, so a fifth never gets out of here.
nonisolated enum CacheMarks {
    static let most = 4

    /// In the order the places stand in a request.
    enum Place: String, CaseIterable, Sendable { case common, subject, document, extra, history }

    /// The first of these loses its mark first: it saves the least.
    static let droppedFirst: [Place] = [.history, .extra, .document]

    static func kept(of wanted: Set<Place>) -> Set<Place> {
        var kept = wanted
        for place in droppedFirst where kept.count > most { kept.remove(place) }
        return kept
    }
}

// MARK: - Words of a question

/// Compares questions word by word, so "more" is never found inside "Baltimore". A word is a run of
/// letters and digits: "it's" is the two words "it" and "s".
nonisolated enum AskWords {

    static func words(in text: String) -> [String] {
        text.lowercased().split { !$0.isLetter && !$0.isNumber }.map(String.init)
    }

    /// Where a phrase stands in the words, or nil.
    static func position(of phrase: String, in words: [String]) -> Range<Int>? {
        let wanted = self.words(in: phrase)
        guard !wanted.isEmpty, words.count >= wanted.count else { return nil }
        return (0...(words.count - wanted.count)).first { Array(words[$0..<($0 + wanted.count)]) == wanted }.map { $0..<($0 + wanted.count) }
    }

    static func contains(_ phrase: String, in words: [String]) -> Bool { position(of: phrase, in: words) != nil }
    static func starts(with phrase: String, _ words: [String]) -> Bool { words.starts(with: self.words(in: phrase)) }
}

// MARK: - The conversation

/// How many exchanges of the spoken conversation are kept.
nonisolated enum HistoryWindow {
    static let most = 10
    /// Dropped together. Dropping one at a time would change the start of the conversation with
    /// every question, and what the AI service had kept of it would be lost each time.
    static let droppedAtOnce = 4

    /// How many of the oldest to drop now.
    static func trimmed(_ count: Int) -> Int {
        guard count > most else { return 0 }
        return min(count, (count - most + droppedAtOnce - 1) / droppedAtOnce * droppedAtOnce)
    }
}

/// Which part of the conversation goes along with a question.
nonisolated struct HistoryPlan: Equatable, Sendable {

    struct Exchange: Sendable {
        var question: String
        var answer: String
        /// Seconds since it was answered.
        var age: Double
    }

    /// How many of the last exchanges go along.
    var send: Int
    /// How many of the oldest are forgotten for good.
    var forget: Int
    /// The AI service may keep the conversation up to its end.
    var marksTheEnd: Bool
    /// The student asked to go on, so the last answer goes along with its end, not its beginning.
    var keepsTheEndOfTheLastAnswer: Bool

    /// After this pause only the last few exchanges matter, and the rest is forgotten.
    static let longPause = 600.0
    static let keptAfterALongPause = 3
    /// After this pause a question about something else starts afresh.
    static let newTopicPause = 120.0
    static let newTopicWords = 3
    /// The AI service keeps a marked part this long.
    static let keptFor = 300.0

    static let followUpStarts = [
        "and", "but", "so", "why", "how come", "what about", "how about", "also", "then", "that", "this", "it",
        "again", "more", "go on", "continue", "explain that", "tell me more"
    ]

    /// `exchanges` oldest first.
    static func plan(question: String, exchanges: [Exchange], sendsPassages: Bool) -> HistoryPlan {
        let goesOn = GoOn.isAsked(question)
        guard let last = exchanges.last else { return HistoryPlan(send: 0, forget: 0, marksTheEnd: false, keepsTheEndOfTheLastAnswer: goesOn) }
        // A clock that was set back must not make an exchange younger than now.
        let pause = max(0, last.age)
        var send = exchanges.count, forget = 0
        if pause > longPause, exchanges.count > keptAfterALongPause {
            send = keptAfterALongPause
            forget = exchanges.count - keptAfterALongPause
        }
        if pause > newTopicPause, isNewTopic(question, after: exchanges.suffix(keptAfterALongPause)) { send = 1 }
        return HistoryPlan(send: send, forget: forget, marksTheEnd: send >= 2 && pause <= keptFor && !sendsPassages, keepsTheEndOfTheLastAnswer: goesOn)
    }

    /// The question says enough to stand alone, and has nothing in common with what came before.
    private static func isNewTopic(_ question: String, after exchanges: ArraySlice<Exchange>) -> Bool {
        let words = AskWords.words(in: question)
        guard !followUpStarts.contains(where: { AskWords.starts(with: $0, words) }) else { return false }
        let topic = Set(StudyLibrary.searchWords(in: question))
        guard topic.count >= newTopicWords else { return false }
        return exchanges.allSatisfy { topic.isDisjoint(with: StudyLibrary.searchWords(in: $0.question + " " + $0.answer)) }
    }

    /// An earlier answer as it goes along: whole when short, otherwise its beginning, or its end
    /// when the student wants it continued.
    static func shortened(_ answer: String, keepsTheEnd: Bool) -> String {
        guard keepsTheEnd else { return ThambiSettings.shortenedForHistory(answer) }
        guard answer.count > ThambiSettings.maximumContinuedAnswerCharacters else { return answer }
        return "(shortened) ... " + answer.suffix(ThambiSettings.maximumContinuedAnswerCharacters)
    }
}

/// "Go on", "tell me more please": the question asks for nothing but the rest of the last answer.
nonisolated enum GoOn {
    /// What the button under an answer that was cut off asks.
    static let question = "go on"

    private static let phrases = ["go on", "continue", "carry on", "keep going", "tell me more", "more", "finish it", "what else"]
    private static let ignored: Set<String> = ["please", "thambi", "and"]
    private static let mostWords = 5
    /// May stand beside the phrase, together with the library's own words that name no topic.
    private static let fillers: Set<String> = ["ok", "okay", "yes", "yeah", "yep", "sure", "alright", "right", "now", "hey", "were", "left", "stopped"]
    private static let refusals: Set<String> = ["no", "not"]

    static func isAsked(_ question: String) -> Bool {
        let words = AskWords.words(in: question).filter { !ignored.contains($0) }
        guard !words.isEmpty, words.count <= mostWords, refusals.isDisjoint(with: words) else { return false }
        return phrases.contains { phrase in
            guard let place = AskWords.position(of: phrase, in: words) else { return false }
            // "More about TCP" names a topic of its own.
            return (words[..<place.lowerBound] + words[place.upperBound...]).allSatisfy { fillers.contains($0) || StudyLibrary.stopWords.contains($0) }
        }
    }

    /// What to look for in the library: "go on" has no words to search with, so the question it
    /// continues is used. `earlier` holds the questions before this one, oldest first.
    static func searchQuestion(_ question: String, earlier: [String]) -> String {
        guard isAsked(question) else { return question }
        return earlier.last { !isAsked($0) } ?? question
    }
}

// MARK: - The screens

/// Which screens go along with a question. Every picture costs, so with more than one screen only
/// those that matter are taken, and the AI may ask for the others (`tag`).
///
/// The AI counts screens in the order their pictures are sent. Everything that names a screen
/// (labels, pointing, marks) uses its place in the list that was sent, never its place on the desk.
nonisolated struct ScreenChoice: Equatable, Sendable {

    struct Screen: Equatable, Sendable {
        var hasPointer = false
        var hasFrontWindow = false
        /// The student drew on it while asking.
        var hasStudentMark = false
    }

    /// In the order they are sent: the one with the pointer first.
    var indexes: [Int]
    var leavesSomeOut: Bool

    /// The AI's answer when what the student means must be on a screen it was not shown.
    static let tag = "[OTHER SCREENS]"
    /// The most screens sent when it asks for the others.
    static let most = 4

    static let namesOtherScreens = [
        "other screen", "second screen", "both screens", "all screens", "all my screens", "every screen",
        "other monitor", "second monitor", "both monitors", "left screen", "right screen", "left monitor", "right monitor",
        "external display", "other display"
    ]

    static func choose(question: String, screens: [Screen]) -> ScreenChoice {
        let order = pointerFirst(screens)
        let words = AskWords.words(in: question)
        guard !namesOtherScreens.contains(where: { AskWords.contains($0, in: words) }) else { return ScreenChoice(indexes: order, leavesSomeOut: false) }
        let matter = order.filter { screens[$0].hasPointer || screens[$0].hasFrontWindow || screens[$0].hasStudentMark }
        // Nothing is known about any of them, so none can be left out.
        guard !matter.isEmpty else { return ScreenChoice(indexes: order, leavesSomeOut: false) }
        return ScreenChoice(indexes: matter, leavesSomeOut: matter.count < screens.count)
    }

    private static func pointerFirst(_ screens: [Screen]) -> [Int] {
        screens.indices.filter { screens[$0].hasPointer } + screens.indices.filter { !screens[$0].hasPointer }
    }

    /// The screens for the second look. When not all may go, those it has not seen come before
    /// those it has: what the student means is not on the ones it saw.
    static func forSecondLook(screens: [Screen], shown: [Int], allowed: Int) -> [Int] {
        let order = pointerFirst(screens)
        let wanted = order.filter { !shown.contains($0) } + order.filter { shown.contains($0) }
        let chosen = Set(wanted.prefix(max(0, min(allowed, most))))
        return order.filter(chosen.contains)
    }

    /// Goes at the end of the student's words when some screens were left out.
    static func leftOutNote(screenCount: Int) -> String {
        "\n\n(the student has \(screenCount) screens; only the ones that seem to matter are shown. if what they ask about is clearly on another one, reply with exactly \(tag) and nothing else.)"
    }

    /// The reply is the tag and nothing else. A "nowhere to point" tag beside it says nothing.
    static func asksForOtherScreens(_ reply: String) -> Bool {
        let rest = withoutTag(reply)
        return rest != reply && !rest.replacingOccurrences(of: "[POINT:none]", with: "", options: .caseInsensitive).contains { $0.isLetter || $0.isNumber }
    }

    /// The tag is never spoken, wherever it turns up.
    static func withoutTag(_ reply: String) -> String {
        reply.replacingOccurrences(of: #"\[\s*OTHER\s+SCREENS?\s*\]"#, with: "", options: [.regularExpression, .caseInsensitive])
    }

    /// What the AI is told about one picture. `position` counts from 0 in the list that is sent.
    static func label(position: Int, of count: Int, hasPointer: Bool) -> String {
        if count == 1 && hasPointer { return "user's screen (cursor is here)" }
        return "screen \(position + 1) of \(count) — " + (hasPointer ? "cursor is on this screen (primary focus)" : "secondary screen")
    }

    /// The screen a window is on: the one that shows the most of it. Nil when none does.
    static func screen(holding window: CGRect, among displays: [CGRect]) -> Int? {
        let shown = displays.map { display -> CGFloat in
            let part = display.intersection(window)
            return part.isNull ? 0 : part.width * part.height
        }
        guard let most = shown.max(), most > 0 else { return nil }
        return shown.firstIndex(of: most)
    }

    // MARK: No picture at all

    private static let pointingWords: Set<String> = [
        "this", "that", "here", "there", "these", "those", "it", "screen", "slide", "page", "window", "picture", "diagram", "graph",
        "figure", "image", "code", "error", "above", "below", "left", "right"
    ]
    private static let greetings = [
        "hi", "hello", "hey", "thanks", "thank you", "good morning", "good evening", "good night", "bye", "see you"
    ]
    private static let longestGreeting = 4
    private static let memoryStarts = ["remember that", "remember i", "remember my", "from now on", "forget that", "forget my"]
    private static let dictionaryWords = ["my dictionary", "it's spelled", "it is spelled"]

    /// The question plainly has nothing to do with the screen, so no picture is taken. Kept narrow
    /// on purpose: "what is TCP" gets its picture, because Thambi points at the slide while he explains.
    static func isPlainlyNotAboutTheScreen(_ question: String, somethingWasDrawn: Bool) -> Bool {
        guard !somethingWasDrawn else { return false }
        let words = AskWords.words(in: question)
        // The "that" of "remember that" and the "it" of "it's spelled" point at nothing.
        func pointsAtNothing(_ rest: [String]) -> Bool { pointingWords.isDisjoint(with: rest) }

        if isGreeting(words) { return true }
        if let start = memoryStarts.first(where: { AskWords.starts(with: $0, words) }) {
            return pointsAtNothing(Array(words.dropFirst(AskWords.words(in: start).count)))
        }
        if let place = dictionaryWords.lazy.compactMap({ AskWords.position(of: $0, in: words) }).first {
            return pointsAtNothing(Array(words[..<place.lowerBound] + words[place.upperBound...]))
        }
        return false
    }

    /// Made of greetings and "thambi", and of nothing else.
    private static func isGreeting(_ words: [String]) -> Bool {
        guard !words.isEmpty, words.count <= longestGreeting else { return false }
        var rest = words[...], greeted = false
        while !rest.isEmpty {
            if rest.first == "thambi" { rest.removeFirst(); continue }
            guard let greeting = greetings.first(where: { rest.starts(with: AskWords.words(in: $0)) }) else { return false }
            rest.removeFirst(AskWords.words(in: greeting).count)
            greeted = true
        }
        return greeted
    }
}

// MARK: - An answer that reached its longest length

/// The AI stops in the middle of a sentence when an answer reaches the most it may write. The voice
/// must not break off there, and the student should know there is more.
nonisolated enum CutOffAnswer {
    /// Said after the last whole sentence.
    static let spokenNote = "there's more. say go on and i'll continue."
    /// Under a written answer, beside a button that asks to go on.
    static let line = "This answer reached the length limit."
    static let buttonTitle = "Go on"

    /// Whether one event of the answer's stream says that it was cut off.
    static func isTold(by event: [String: Any]) -> Bool {
        event["type"] as? String == "message_delta" && (event["delta"] as? [String: Any])?["stop_reason"] as? String == "max_tokens"
    }

    /// Cut in the middle of notes or of a drawing: those are shown as far as they go.
    static func endsInsideNotesOrDrawing(_ reply: String) -> Bool {
        ["NOTES", "DRAW"].contains { name in
            guard let opened = reply.range(of: "[\(name)]", options: [.caseInsensitive, .backwards]) else { return false }
            return reply.range(of: "[/\(name)]", options: .caseInsensitive, range: opened.upperBound..<reply.endIndex) == nil
        }
    }

    /// The reply up to its last finished sentence, with the tags that belong to it. Notes and
    /// drawings before that stay whole. A reply without one finished sentence stays as it is.
    static func toLastSentence(_ reply: String) -> String {
        var letters = Array(reply)
        // A tag that was being written.
        if let open = letters.lastIndex(of: "["), !letters[open...].contains("]") { letters.removeSubrange(open...) }
        // Only what comes after the last notes or drawing is cut.
        let block = String(letters).range(of: #"\[/(NOTES|DRAW)\]"#, options: [.regularExpression, .caseInsensitive, .backwards])
        let start = block.map { String(letters).distance(from: String(letters).startIndex, to: $0.upperBound) } ?? 0

        // A full stop inside a tag ("fig. 2") ends no sentence.
        var masked = letters, isInsideTag = false
        for index in start..<letters.count {
            if letters[index] == "[" { isInsideTag = true }
            if isInsideTag { masked[index] = "x" }
            if letters[index] == "]" { isInsideTag = false }
        }
        let text = String(masked[start...])
        guard let last = SpeechSentenceSplitter.sentences(in: text).last, !SpeechSentenceSplitter.isFinished(last),
              let place = text.range(of: last, options: .backwards) else { return String(letters).trimmingCharacters(in: .whitespacesAndNewlines) }
        let cut = start + text.distance(from: text.startIndex, to: place.lowerBound)
        guard cut > 0 else { return String(letters).trimmingCharacters(in: .whitespacesAndNewlines) }
        // Tags stand right after the sentence they belong to.
        let tags = String(letters[cut...]).range(of: #"^(\s*\[[^\[\]]*\])+"#, options: .regularExpression).map { String(letters[cut...])[$0] } ?? ""
        return (String(letters[..<cut]) + tags).trimmingCharacters(in: .whitespacesAndNewlines)
    }
}

// MARK: - Sooner to the first word

/// What is done before it is needed, and how long it is good for. Ages are in seconds, nil when
/// there is nothing yet.
nonisolated enum AheadOfTime {
    /// Pictures taken as the keys were let go show what the student asked about for this long.
    static let picturesLast = 3.0
    /// The connection to the server is opened on a key press, at most this often.
    static let connectionLasts = 60.0
    /// A speech pass kept ready longer than this is replaced.
    static let speechPassLasts = 150.0

    static func arePicturesFresh(age: Double) -> Bool { age >= 0 && age < picturesLast }
    static func isConnectionDue(age: Double?) -> Bool { isOld(age, after: connectionLasts) }
    static func isSpeechPassDue(age: Double?) -> Bool { isOld(age, after: speechPassLasts) }

    /// A clock that was set back makes an age below zero: then nothing is known, so it counts as old.
    private static func isOld(_ age: Double?, after limit: Double) -> Bool {
        guard let age, age >= 0 else { return true }
        return age > limit
    }

    /// The answer so far gives a place on the screen, so it is worth finding out where the screen is
    /// busy. Most answers name none.
    static func namesAPlace(_ reply: String) -> Bool {
        reply.range(of: #"\[(POINT:\s*\d|MARK:)"#, options: [.regularExpression, .caseInsensitive]) != nil
    }
}
