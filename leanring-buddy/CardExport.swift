//
//  CardExport.swift
//  leanring-buddy
//
//  Flashcards as a file for Anki or for a spreadsheet. Pure rules, the same as CardExport.cs on
//  Windows, with the same tests. A formula in a card is written the way the card shows it: x², not $x^2$.
//
//  Anki's rules: https://docs.ankiweb.net/importing/text-files.html
//

import Foundation

nonisolated enum CardExport {

    // MARK: Anki

    /// Tab-separated text that Anki imports as front and back. `deck` is the subject; without one,
    /// every card goes to the deck of its own subject, which Anki makes when it isn't there.
    static func anki(_ cards: [StudyCard], deck: String?) -> String {
        let deck = deck.map(deckName)
        var lines = ["#separator:tab", "#html:false"]
        lines += deck.map { ["#deck:\($0)", "#columns:Front\tBack"] } ?? ["#deck column:3", "#columns:Front\tBack\tDeck"]
        lines += cards.map { card in
            var fields = [shown(card.front), shown(card.back)]
            if deck == nil { fields.append(deckName(card.subject)) }
            return fields.map(ankiField).joined(separator: "\t")
        }
        return lines.joined(separator: "\n") + "\n"
    }

    /// One line, and never empty: Anki would take the next best deck.
    private static func deckName(_ subject: String) -> String {
        let name = subject.split(whereSeparator: \.isWhitespace).joined(separator: " ")
        return name.isEmpty ? "Thambi" : name
    }

    private static func ankiField(_ text: String) -> String {
        // A line that begins with "#" is a comment for Anki, and "#include" is a good front.
        let needsQuotes = text.unicodeScalars.first == "#" || text.unicodeScalars.contains { "\t\"\n".unicodeScalars.contains($0) }
        return needsQuotes ? quoted(text) : text
    }

    // MARK: Spreadsheet

    /// A CSV file for Excel, Numbers and Google Sheets. It starts with the mark that tells Excel the
    /// text is UTF-8; without it Tamil and "é" come out as other letters.
    static func csv(_ cards: [StudyCard], timeZone: TimeZone = .current) -> String {
        // The student's own calendar can count the years differently.
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        var rows = [["Front", "Back", "Subject", "Due"]]
        rows += cards.map { [shown($0.front), shown($0.back), $0.subject, StudyDay.key(for: $0.due, calendar: calendar)].map(csvCell) }
        return "\u{FEFF}" + rows.map { $0.joined(separator: ",") + "\r\n" }.joined()
    }

    /// A spreadsheet runs a cell that begins like a formula. Cards can come from a friend or a
    /// textbook, so an apostrophe in front makes it plain text.
    private static func csvCell(_ text: String) -> String {
        let text = withPlainLineEnds(text)
        let first = text.unicodeScalars.first
        let safe = first.map { "=+-@\t\n".unicodeScalars.contains($0) } == true ? "'" + text : text
        return safe.unicodeScalars.contains { ",\"\n".unicodeScalars.contains($0) } ? quoted(safe) : safe
    }

    // MARK: Both

    private static func shown(_ text: String) -> String { withPlainLineEnds(StudyMath.withInlineFormulas(text)) }

    private static func withPlainLineEnds(_ text: String) -> String {
        text.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
    }

    /// Letter by letter: Swift counts a quote with an accent on it as another character.
    private static func quoted(_ text: String) -> String {
        var result = String.UnicodeScalarView("\"".unicodeScalars)
        for scalar in text.unicodeScalars {
            if scalar == "\"" { result.append(scalar) }
            result.append(scalar)
        }
        result.append("\"")
        return String(result)
    }
}
