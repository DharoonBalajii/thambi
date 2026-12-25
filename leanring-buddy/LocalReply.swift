//
//  LocalReply.swift
//  leanring-buddy
//
//  What a student says that needs no AI (LocalReply.cs on Windows): stop, clear the marks, open a page,
//  the focus timer, say that again, and sums. Known on this Mac, so it costs nothing, uses up none of
//  the day's questions, works offline and is done at once.
//
//  One rule keeps this safe: the whole sentence must match. Never "contains", never a guess. "Stop" is a
//  command; "stop the hydraulic press at step 3, what happens?" is a question, and goes to the AI.
//
//  Pure Foundation. Both apps are held to the same table, Tests/fixtures/local-answers.json.
//

import Foundation

/// A page of the study window, as students name it.
nonisolated enum LocalPage: String, CaseIterable, Sendable {
    case today, ask, library, notes, practice, plan, skills, friends, settings

    /// The Mac's settings are in the menu bar panel, so there is no such page to open here.
    static let onMac: Set<LocalPage> = Set(allCases).subtracting([.settings])

    fileprivate static let names: [String: LocalPage] = [
        "today": .today, "ask": .ask, "library": .library, "materials": .library, "notes": .notes,
        "practice": .practice, "flashcards": .practice, "cards": .practice, "plan": .plan, "study plan": .plan,
        "skills": .skills, "friends": .friends, "settings": .settings,
    ]
}

nonisolated enum LocalReply: Equatable, Sendable {
    case stop
    case clearMarks
    case open(LocalPage)
    case startFocus(minutes: Int)
    case stopFocus
    /// The last thing Thambi said: all of it, its last two sentences, or all of it slowly.
    case repeatLast, repeatEnd, repeatSlower
    case sum(LocalSum)

    static let focusMinutes = 5...180
    /// "Say that slower": of the chosen speed.
    static let slowerPace = 0.8

    /// Nil for everything that is not, from its first word to its last, one of these.
    /// - Parameters:
    ///   - pages: The pages this app has.
    ///   - usualMinutes: For a focus session without a number.
    static func match(_ text: String, pages: Set<LocalPage>, usualMinutes: Int) -> LocalReply? {
        guard text.count <= LocalSum.maximumCharacters else { return nil }
        let said = prepare(text)
        guard !said.isEmpty else { return nil }
        if let simple = simple[said] { return simple }
        let words = said.replacingOccurrences(of: "-", with: " ").split(separator: " ").map(String.init)
        if let page = page(in: words), pages.contains(page) { return .open(page) }
        if let focus = focus(in: words, usualMinutes: usualMinutes) { return focus }
        return LocalSum.parse(text).map { .sum($0) }
    }

    private static let simple: [String: LocalReply] = {
        let sentences: [(LocalReply, [String])] = [
            (.stop, ["stop", "stop it", "stop talking", "be quiet", "quiet", "enough", "that's enough", "that is enough", "never mind", "cancel"]),
            (.clearMarks, ["clear", "clear marks", "clear the marks", "clear the screen", "clear it", "remove the marks", "erase the marks", "wipe the screen"]),
            (.repeatLast, ["say that again", "say it again", "repeat that", "repeat it", "repeat", "what did you say", "come again", "once more", "one more time", "again"]),
            (.repeatEnd, ["repeat the last part", "say the last part again", "what was the last part", "the last part again"]),
            (.repeatSlower, ["slower", "say that slower", "say it slower", "say that slowly", "repeat that slowly", "repeat that slower", "a bit slower"]),
        ]
        return Dictionary(uniqueKeysWithValues: sentences.flatMap { reply, all in all.map { ($0, reply) } })
    }()

    // MARK: - Preparing what was said

    private static let endPunctuation: Set<Character> = [".", ",", "!", "?", ";", ":", "…", "\"", "'"]
    private static let politeStarts = ["hey", "hi", "ok", "okay", "so", "um", "thambi", "please", "can you", "could you", "will you", "i want to", "i want you to"]
    private static let politeEnds = ["please", "thambi", "thanks", "thank you", "now", "for me"]

    /// Small letters, straight quotes, single spaces, and without the polite words around it. Empty when
    /// polite words were all there was.
    static func prepare(_ text: String) -> String { withoutPoliteWords(text, punctuation: endPunctuation) }

    static func plain(_ text: String) -> String {
        text.lowercased()
            .replacingOccurrences(of: "[\u{2018}\u{2019}\u{02BC}]", with: "'", options: .regularExpression)
            .replacingOccurrences(of: "[\u{201C}\u{201D}]", with: "\"", options: .regularExpression)
            .split(whereSeparator: \.isWhitespace).joined(separator: " ")
    }

    /// - Parameter punctuation: What may be dropped at both ends, and may follow a polite word.
    static func withoutPoliteWords(_ text: String, punctuation: Set<Character>) -> String {
        func ends(_ character: Character?) -> Bool { character.map { $0 == " " || punctuation.contains($0) } ?? true }
        var rest = trimmed(plain(text), punctuation: punctuation)
        while !rest.isEmpty {
            if let start = politeStarts.first(where: { rest.hasPrefix($0) && ends(rest.dropFirst($0.count).first) }) {
                rest = trimmed(String(rest.dropFirst(start.count)), punctuation: punctuation)
            } else if let end = politeEnds.first(where: { rest.hasSuffix($0) && ends(rest.dropLast($0.count).last) }) {
                rest = trimmed(String(rest.dropLast(end.count)), punctuation: punctuation)
            } else {
                break
            }
        }
        return rest
    }

    /// Without spaces and punctuation at the ends. The point of ".5" belongs to the number.
    static func trimmed(_ text: String, punctuation: Set<Character>) -> String {
        var rest = Substring(text)
        while let last = rest.last, last == " " || punctuation.contains(last) { rest.removeLast() }
        while let first = rest.first, first == " " || punctuation.contains(first) {
            if first == ".", let digit = rest.dropFirst().first, ("0"..."9").contains(digit) { break }
            rest.removeFirst()
        }
        return String(rest)
    }

    // MARK: - Longer commands

    /// "open my notes", "take me to the library page", "show me my cards".
    private static func page(in words: [String]) -> LocalPage? {
        var rest = words[...]
        func take(_ expected: String...) -> Bool {
            guard rest.starts(with: expected) else { return false }
            rest = rest.dropFirst(expected.count)
            return true
        }
        if take("open") || take("go", "to") || take("take", "me", "to") {
            _ = take("my") || take("the")
        } else if take("show") {
            _ = take("me")
            // "Show me friends" may be about anything.
            guard take("my") else { return nil }
        } else {
            return nil
        }
        if rest.last == "page" { rest = rest.dropLast() }
        return LocalPage.names[rest.joined(separator: " ")]
    }

    private static func focus(in words: [String], usualMinutes: Int) -> LocalReply? {
        var rest = words[...]
        func take(oneOf expected: Set<String>) -> Bool {
            guard let first = rest.first, expected.contains(first) else { return false }
            rest = rest.dropFirst()
            return true
        }
        func takeNumber() -> Int? {
            if let first = rest.first, first.count <= 3, first.allSatisfy({ ("0"..."9").contains($0) }), let digits = Int(first) {
                rest = rest.dropFirst()
                return digits
            }
            guard let number = LocalNumbers.take(rest) else { return nil }
            rest = rest.dropFirst(number.count)
            return number.value
        }
        func session(of minutes: Int?) -> LocalReply? {
            let minutes = minutes ?? usualMinutes
            return focusMinutes.contains(minutes) ? .startFocus(minutes: minutes) : nil
        }
        let units: Set<String> = ["minute", "minutes", "min", "mins"], kinds: Set<String> = ["focus", "study", "pomodoro"], timers: Set<String> = ["timer", "session"]
        /// "for 25 minutes", and nothing after it.
        func takeLength() -> Int? {
            guard take(oneOf: ["for"]), let minutes = takeNumber(), take(oneOf: units), rest.isEmpty else { return nil }
            return minutes
        }

        if take(oneOf: ["focus"]) { return takeLength().flatMap(session) }
        if take(oneOf: ["start", "begin", "set"]) {
            if words == ["start", "focus"] { return session(of: nil) }
            _ = take(oneOf: ["a", "an", "the", "my"])
            let minutes = takeNumber()
            if minutes != nil { _ = take(oneOf: units) }
            let isNamed = take(oneOf: kinds)
            guard take(oneOf: timers) else { return nil }
            if rest.isEmpty { return minutes != nil || isNamed ? session(of: minutes) : nil }
            // "Set a timer for 25 minutes."
            return minutes == nil ? takeLength().flatMap(session) : nil
        }
        if take(oneOf: ["stop", "end", "cancel"]) {
            if rest == ["focus"] { return .stopFocus }
            _ = take(oneOf: ["the", "my"])
            _ = take(oneOf: kinds)
            return take(oneOf: timers) && rest.isEmpty ? .stopFocus : nil
        }
        return nil
    }

    // MARK: - What is said back

    static func started(minutes: Int) -> String { "\(minutes) minutes, starting now." }
    static func stopped(minutes: Int) -> String { minutes == 1 ? "Stopped. 1 minute counted." : "Stopped. \(minutes) minutes counted." }
    static let noTimer = "No timer is running."
}
