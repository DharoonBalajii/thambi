//
//  SpeechTimedTags.swift
//  leanring-buddy
//
//  Things that happen at a moment in the spoken answer, besides pointing:
//
//    [STEP]                          the next part of the drawing appears
//    [MARK:box:x1,y1,x2,y2:label]    a box is drawn around a region of the screen; the same for
//                                    underline, highlight, bracket, spotlight and arrow
//    [MARK:circle:x,y,r:label]
//    [MARK:number:x,y:label]         a numbered badge (the app counts), a tick or a cross
//
//  A tag is written right after the sentence it belongs to, and takes effect when the voice
//  starts that sentence, exactly like [POINT]. This file finds the tags and cuts the text at
//  them. Pure Foundation, unit-tested. The same rules for Windows are in Core/Tags/TimedTags.cs.
//

import Foundation

nonisolated enum SpeechTimedTags {

    /// What can be drawn over the screen. The order is part of a hand-drawn shape's pattern, so new
    /// kinds go at the end, on both platforms.
    enum MarkKind: String, CaseIterable, Equatable, Sendable {
        case box, underline, circle, highlight, arrow, number, bracket, spotlight, tick, cross

        /// How many numbers its tag has.
        var numberCount: Int {
            switch self {
            case .box, .underline, .highlight, .arrow, .bracket, .spotlight: return 4
            case .circle: return 3
            case .number, .tick, .cross: return 2
            }
        }
    }

    /// A mark as the model wrote it, in screenshot pixels (top-left origin).
    struct MarkTag: Equatable, Sendable {
        var kind: MarkKind
        /// A region: x1, y1, x2, y2. An arrow: from x, y, to x, y. A circle: centre x, y, radius.
        /// A number, a tick and a cross: x, y.
        var numbers: [Double]
        var label: String
        /// Which screen (1-based), or nil for the screen the cursor is on.
        var screenNumber: Int?
    }

    enum Event: Equatable, Sendable {
        case revealStep
        case mark(MarkTag)
    }

    static let maximumMarksPerAnswer = 12
    static let maximumStepsPerAnswer = 12
    /// Labels are the model's own words. Longer ones are cut.
    static let maximumLabelCharacters = 40

    /// Stand-ins left in the text where a tag was, so the tag's place survives the other parsing
    /// (pointing tags, sentence splitting). Never spoken: `split` and `stripped` remove them.
    private static let open: Character = "\u{27E6}"   // ⟦
    private static let close: Character = "\u{27E7}"  // ⟧

    /// Replaces every [STEP] and [MARK:...] tag with a numbered stand-in and returns what each one means.
    static func extract(from text: String) -> (text: String, events: [Event]) {
        // The last part catches every mark tag that is no good (an unknown kind, words for numbers),
        // so a mistake is never read out. One that was never closed goes only as far as it looks
        // like a tag: the sentence after it is still spoken.
        let kinds = MarkKind.allCases.map(\.rawValue).joined(separator: "|")
        let pattern = #"\[STEP(?::?\s*\d*)?\]|\[MARK:("# + kinds + #"):([0-9.,\s-]+?)(?::(?!screen\d+\])([^\]:]*?))?(?::screen(\d+))?\]"#
            + #"|\[MARK\b(?:[^\[\]\r\n]{0,160}\]|[\w:.,-]*(?:\s+[0-9.,:-]+\w*)*)"#
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return (text, []) }
        var events: [Event] = []
        var result = ""
        var position = text.startIndex
        var markCount = 0, stepCount = 0
        for match in regex.matches(in: text, range: NSRange(text.startIndex..., in: text)) {
            guard let range = Range(match.range, in: text) else { continue }
            result += text[position..<range.lowerBound]
            position = range.upperBound

            var event: Event?
            if let kindRange = Range(match.range(at: 1), in: text), let kind = MarkKind(rawValue: text[kindRange].lowercased()) {
                let numbers = Range(match.range(at: 2), in: text).map { text[$0].components(separatedBy: ",").compactMap { Double($0.trimmingCharacters(in: .whitespaces)) } } ?? []
                var label = Range(match.range(at: 3), in: text).map { String(text[$0]).trimmingCharacters(in: .whitespaces) } ?? ""
                // The app counts the badges: a number the model wrote all the same would only disagree.
                if kind == .number, label.allSatisfy("0123456789#.) ".contains) { label = "" }
                let screenNumber = Range(match.range(at: 4), in: text).flatMap { Int(text[$0]) }
                let isWellFormed = numbers.count == kind.numberCount && numbers.allSatisfy { $0.isFinite && $0 >= 0 && $0 <= 20000 }
                if isWellFormed, markCount < maximumMarksPerAnswer {
                    markCount += 1
                    event = .mark(MarkTag(kind: kind, numbers: numbers, label: String(label.prefix(maximumLabelCharacters)), screenNumber: screenNumber))
                }
            } else if stepCount < maximumStepsPerAnswer, text[range].lowercased().hasPrefix("[step") {
                stepCount += 1
                event = .revealStep
            }
            // A tag that is dropped (malformed, or over the limit) simply disappears from the text.
            if let event {
                result += " \(open)\(events.count)\(close) "
                events.append(event)
            }
        }
        result += text[position...]
        return (result, events)
    }

    /// The text with all stand-ins removed.
    static func stripped(_ text: String) -> String {
        text.replacingOccurrences(of: "\\s*\(open)\\d+\(close)\\s*", with: " ", options: .regularExpression)
            .replacingOccurrences(of: #"[ \t]{2,}"#, with: " ", options: .regularExpression)
            .replacingOccurrences(of: #" ([.,!?])"#, with: "$1", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Cuts text at its stand-ins. Each piece carries the events whose tags followed it, to fire
    /// when the voice starts that piece. Events with no sentence before them ride on the next piece.
    static func split(_ text: String) -> [(text: String, eventIndexes: [Int])] {
        var pieces: [(text: String, eventIndexes: [Int])] = []
        var current = ""
        var carriedForward: [Int] = []
        var characters = text.makeIterator()
        while let character = characters.next() {
            guard character == open else {
                current.append(character)
                continue
            }
            var digits = ""
            while let next = characters.next(), next != close { digits.append(next) }
            guard let index = Int(digits) else { continue }
            let pieceText = current.trimmingCharacters(in: .whitespacesAndNewlines)
            if pieceText.isEmpty {
                // Stacked tags, or a tag before any words.
                if pieces.isEmpty || !carriedForward.isEmpty {
                    carriedForward.append(index)
                } else {
                    pieces[pieces.count - 1].eventIndexes.append(index)
                }
            } else {
                pieces.append((pieceText, carriedForward + [index]))
                carriedForward = []
            }
            current = ""
        }
        let trailing = current.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trailing.isEmpty || !carriedForward.isEmpty {
            pieces.append((trailing, carriedForward))
        }
        return pieces
    }

    /// Removes reasoning the model was meant to keep to itself ("<reasoning>...", "<thinking>...").
    /// An unclosed block runs to the end of the text. Never spoken, never shown.
    static func withoutLeakedReasoning(_ text: String) -> String {
        text.replacingOccurrences(
            of: #"<(reasoning|thinking|scratchpad)>[\s\S]*?(</\1>|$)"#, with: " ", options: [.regularExpression, .caseInsensitive]
        ).trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// True when the user's own words ask for something on the screen to be marked. Words that also
    /// name things on a page count only as something to do: "put an arrow there" does, "what does
    /// this arrow mean" and "the atomic number" do not.
    static func userAskedToMark(_ transcript: String) -> Bool {
        let patterns = [
            #"\b(?:mark|highlight|circle|underline|outline|annotate|box|put a box|point\s+out|show\s+me\s+where)\b"#,
            #"(?<!\b(?:the|this|that|these|those|what|which|each|every|curly|square|closing|opening)\s)\b(?:arrows?|brackets?|spotlight)\b"#,
            #"(?<!\b(?:the|a|an|this|that|what|which|same|right|page|phone)\s)\b(?:number|tick)\s+(?:the|these|those|them|each|every|all|my)\b"#,
            #"\b(?:put|add|place)\s+(?:(?:a|an|some)\s+)?(?:\w+\s+)?(?:ticks?|cross(?:es)?|numbers)\s+(?:on|over|by|beside|next\s+to|against)\b"#
        ]
        return patterns.contains { transcript.range(of: $0, options: [.regularExpression, .caseInsensitive]) != nil } || userAskedToDrawOnScreen(transcript)
    }

    /// "Draw a circle around the mistake" asks for a mark on what is already on the screen, not for
    /// a new drawing in its own window, although it says "draw".
    static func userAskedToDrawOnScreen(_ transcript: String) -> Bool {
        let pattern = #"\bdraw(?:ing)?\s+(?:me\s+)?(?:(?:a|an|the|some|two|three)\s+)?(?:\w+\s+)?(?:box(?:es)?|circles?|rings?|rectangles?|arrows?|lines?|brackets?|ticks?|cross(?:es)?)\s+(?:(?:a?round|under(?:neath)?|over|beside|next\s+to|pointing\s+(?:to|at))\s+(?:the|this|that|these|those|my|it|them|each|every|all|what|where|line|word|step|question|paragraph|row|column)|on\s+(?:the|this|my)\s+(?:screen|slide|page|picture|photo|image))\b"#
        return transcript.range(of: pattern, options: [.regularExpression, .caseInsensitive]) != nil
    }

    // The two texts below are part of the cached instructions. Windows sends the same bytes
    // (Core/Tags/TimedTags.cs) and both sides' tests compare them: change them together.

    /// Sent only when the user asked for marks, so the model uses them instead of the pointer.
    static let markRequestSection = """
    marking request:
    the user asked you to mark things on their screen. for every region you mention, use the [MARK:...] tag that fits it best, right after its sentence, and do not use [POINT] in this answer. a box or band must cover the whole region you mean.
    """

    /// Instructions for marking, added to the long instructions.
    static let markPromptSection = """


    marking the screen:
    when a whole region matters rather than one spot (a paragraph, a line of code, a row of a table, one part of a diagram), mark it on the screen instead of pointing. put the tag right after the sentence about that region. coordinates work as in [POINT], and a region goes from its top-left to its bottom-right corner:
    [MARK:highlight:x1,y1,x2,y2:label] a see-through band over text.
    [MARK:underline:x1,y1,x2,y2:label] a line under text, from its left end to its right end.
    [MARK:box:x1,y1,x2,y2:label] a box around a region.
    [MARK:circle:x,y,r:label] a circle around something small, centre and radius.
    [MARK:bracket:x1,y1,x2,y2:label] a bracket beside several lines.
    [MARK:arrow:x1,y1,x2,y2:label] an arrow from the first point to the second, to connect two things.
    [MARK:number:x,y:label] a numbered badge beside something, for steps in order. the app counts by itself, so never write the number.
    [MARK:spotlight:x1,y1,x2,y2:label] dims everything else. only when asked to look at one place.
    [MARK:tick:x,y] and [MARK:cross:x,y] beside what is right or wrong, only when checking the user's own work.
    the label is one to three words and may be left out. at most eight marks in an answer. mark only what is visible in the screenshot, and never mark and point at the same thing. append :screenN as with [POINT] for another screen.
    """

    /// Goes with the question when the student chose "Prefer marks to the pointer" in Settings. It is
    /// part of the user's message, so the cached instructions stay the same for everyone.
    static let preferMarksNote = """


    (when you show something on the screen in this answer, mark its region with a [MARK:...] tag instead of pointing at it.)
    """
}
