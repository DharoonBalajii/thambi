//
//  StudyPalette.swift
//  leanring-buddy
//
//  How ⌘K ranks what it finds. Pure Foundation, no UI, so it can be unit-tested on its own.
//

import Foundation

nonisolated enum StudyPalette {
    /// How well a title answers a query: 0 is no match. The start of the title beats the start of
    /// a word, which beats the middle; letters in order ("opsy" for "Operating systems") come last.
    static func score(_ query: String, title: String) -> Double {
        let wanted = fold(query), text = fold(title)
        guard !wanted.isEmpty, !text.isEmpty else { return 0 }
        // A shorter title is a closer match.
        let closeness = Double(min(wanted.count, text.count)) / Double(text.count)
        if text == wanted { return 100 }
        if text.hasPrefix(wanted) { return 80 + closeness * 10 }
        let words = text.split(whereSeparator: { !$0.isLetter && !$0.isNumber })
        if words.contains(where: { $0.hasPrefix(wanted) }) { return 60 + closeness * 10 }
        let parts = wanted.split(separator: " ")
        if parts.count > 1, parts.allSatisfy({ part in words.contains { $0.hasPrefix(part) } }) { return 55 + closeness * 10 }
        if text.contains(wanted) { return 40 + closeness * 10 }
        if parts.count > 1, parts.allSatisfy({ text.contains($0) }) { return 35 }
        // Letters in order, only worth it when they start words.
        guard wanted.count >= 2, wanted.count <= 12, !wanted.contains(" ") else { return 0 }
        var remaining = Substring(wanted), hits = 0, previous: Character = " "
        for character in text {
            if let next = remaining.first, character == next {
                if previous == " " { hits += 1 }
                remaining = remaining.dropFirst()
            }
            previous = character
            if remaining.isEmpty { break }
        }
        return remaining.isEmpty && hits >= 2 ? 15 + Double(hits) : 0
    }

    /// The part of a passage around the first word it shares with the query.
    static func snippet(_ query: String, in passage: String, length: Int = 110) -> String {
        let text = passage.replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression).trimmingCharacters(in: .whitespaces)
        let words: [String] = query.components(separatedBy: CharacterSet.alphanumerics.inverted).filter { $0.count >= 3 }
        let matches: [Range<String.Index>] = words.compactMap { text.range(of: $0, options: [.caseInsensitive, .diacriticInsensitive]) }
        guard let found = matches.min(by: { $0.lowerBound < $1.lowerBound }) else { return String(text.prefix(length)) }
        var start = text.index(found.lowerBound, offsetBy: -24, limitedBy: text.startIndex) ?? text.startIndex
        // Begin at a whole word.
        if start > text.startIndex, let space = text[start..<found.lowerBound].firstIndex(of: " ") { start = text.index(after: space) }
        return (start > text.startIndex ? "…" : "") + String(text[start...].prefix(length))
    }

    /// Case, accents and marks don't matter.
    private static func fold(_ text: String) -> String {
        text.folding(options: [.caseInsensitive, .diacriticInsensitive, .widthInsensitive], locale: Locale(identifier: "en")).trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
