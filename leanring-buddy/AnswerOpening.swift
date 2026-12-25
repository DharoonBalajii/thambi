//
//  AnswerOpening.swift
//  leanring-buddy
//
//  The first sentence of a spoken answer, said while the rest is still arriving. This file decides
//  when that may be done, how far the opening goes, and what is left to say once the whole answer
//  is there. The whole answer is read exactly as an answer without an opening; only what the student
//  has already heard is taken off the front.
//
//  Pure Foundation, unit-tested. The examples are in Tests/fixtures/ask-cost.json, for Windows too.
//

import Foundation

nonisolated enum AnswerOpening {
    /// Off: every answer is spoken once all of it is there.
    static let isEnabled = true
    /// Shorter than this the voice would be done before anything else has arrived.
    static let shortest = 40
    /// A tag that is still open after this many characters is not one.
    static let longestTag = 200

    /// Only a plain spoken answer to a plain question may begin early. In the other cases what comes
    /// later can change what should have been said first.
    static func isAllowed(asksForDrawing: Bool, asksForWriting: Bool, asksForDoing: Bool, mayHandOver: Bool,
                          leavesScreensOut: Bool, hasSomethingToSayFirst: Bool) -> Bool {
        isEnabled && !asksForDrawing && !asksForWriting && !asksForDoing && !mayHandOver && !leavesScreensOut && !hasSomethingToSayFirst
    }

    enum Look: Equatable, Sendable {
        /// Not enough has arrived to tell.
        case wait
        /// The beginning of the answer as it was written, with the tags that belong to it.
        case opening(String)
        /// This answer has no opening: it is spoken once all of it is there.
        case none
    }

    /// Looks at the answer so far. Asked again with every piece that arrives, until it says
    /// something else than `wait`.
    static func look(at text: String) -> Look {
        // Reasoning that leaked out, or code: neither is for the voice.
        guard !text.contains("<"), !text.contains("```") else { return .none }
        var rest = text[...], heard = 0

        func skipSpaces() { rest = rest.drop(while: \.isWhitespace) }
        /// Something else has begun after what was read so far, and that is long enough.
        func isOpening() -> Bool {
            guard heard >= shortest, let next = rest.first, next != "[" else { return false }
            // It may turn out to be code.
            return !rest.allSatisfy { $0 == "`" }
        }

        skipSpaces()
        while !rest.isEmpty {
            for sentence in SpeechSentenceSplitter.sentences(in: String(rest.prefix { $0 != "[" })) {
                rest = rest.dropFirst(sentence.count)
                heard += sentence.count
                let isFinished = SpeechSentenceSplitter.isFinished(sentence)
                skipSpaces()
                // The last one is still being written, unless a tag closes it.
                guard !rest.isEmpty else { return .wait }
                guard isFinished else { return .none }
                if isOpening() { return .opening(String(text[..<rest.startIndex])) }
            }
            // Only a character that is not seen, like a zero width space, is left: no use waiting for it.
            guard rest.first == "[" else { return .none }
            // Only a place on the screen belongs to the sentence before it.
            guard heard > 0 else { return .none }
            let isPlace = ["[POINT:", "[MARK:"].contains { rest.hasPrefix($0) || $0.hasPrefix(rest) }
            guard isPlace else { return .none }
            guard let end = rest.firstIndex(of: "]") else { return rest.count > longestTag ? .none : .wait }
            rest = rest[rest.index(after: end)...]
            skipSpaces()
            if isOpening() { return .opening(String(text[..<rest.startIndex])) }
        }
        return .wait
    }

    // MARK: - What is left to say

    /// A piece of the spoken answer, with what appears on the screen as the voice begins it.
    struct Piece<Thing: Equatable>: Equatable {
        var text: String
        var shows: [Thing] = []
    }

    /// What is still to be said of the whole answer, `pieces`, after `heard`. Something to show that
    /// belonged to words already heard comes with the next words; a last piece may have only that.
    static func remaining<Thing>(after heard: [Piece<Thing>], in pieces: [Piece<Thing>]) -> [Piece<Thing>] {
        var shown = heard.flatMap(\.shows), left: [Piece<Thing>] = [], waiting: [Thing] = []

        /// `text` is what is left of the piece.
        func keep(_ text: String, of piece: Piece<Thing>) {
            for thing in piece.shows {
                if let index = shown.firstIndex(of: thing) { shown.remove(at: index) } else { waiting.append(thing) }
            }
            guard !text.isEmpty else { return }
            left.append(Piece(text: text, shows: waiting))
            waiting = []
        }

        let said = letters(heard), all = letters(pieces)
        if all.starts(with: said) {
            var toSkip = said.count
            for piece in pieces {
                var text = piece.text[...]
                while toSkip > 0, let character = text.popFirst() { if !character.isWhitespace { toSkip -= 1 } }
                keep(text.trimmingCharacters(in: .whitespacesAndNewlines), of: piece)
            }
        } else {
            // The answer turned out to begin differently. Sentences that were heard are left out
            // wherever they stand now.
            var saidSentences = heard.flatMap { SpeechSentenceSplitter.sentences(in: $0.text) }
            for piece in pieces {
                let unheard = SpeechSentenceSplitter.sentences(in: piece.text).filter { sentence in
                    guard let index = saidSentences.firstIndex(where: { letters($0) == letters(sentence) }) else { return true }
                    saidSentences.remove(at: index)
                    return false
                }
                keep(unheard.joined(separator: " "), of: piece)
            }
        }
        if !waiting.isEmpty { left.append(Piece(text: "", shows: waiting)) }
        return left
    }

    /// What appears after the last words has no words of its own to come with ("... the queue. [POINT:...]
    /// [MARK:...]"): it comes with the words before it.
    static func withWords<Thing>(_ pieces: [Piece<Thing>]) -> [Piece<Thing>] {
        guard let last = pieces.lastIndex(where: { !$0.text.isEmpty }), last < pieces.count - 1 else { return pieces }
        var result = Array(pieces[...last])
        result[last].shows += pieces[(last + 1)...].flatMap(\.shows)
        return result
    }

    /// Spaces and line breaks are set differently once tags are taken out.
    private static func letters(_ text: String) -> [Character] { text.filter { !$0.isWhitespace } }
    private static func letters<Thing>(_ pieces: [Piece<Thing>]) -> [Character] { pieces.flatMap { letters($0.text) } }
}
