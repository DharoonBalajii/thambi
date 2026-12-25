//
//  LocalSum.swift
//  leanring-buddy
//
//  Sums that are worked out on this Mac (LocalSum.cs on Windows): "what is 12 times 8", "20% of 150",
//  "square root of 144". Free, at once, and without the internet.
//
//  Never a guess: the whole text must be a sum. One letter too many ("solve 3x + 5 = 20"), a date, a
//  page range or a phone number, and the question goes to the AI as it always did. So does what can be
//  read in two ways, like "square root of 16 + 9".
//
//  Pure Foundation. Both apps are held to the same table, Tests/fixtures/local-answers.json.
//

import Foundation

nonisolated struct LocalSum: Equatable, Sendable {
    /// For the Ask page: "12 × 8 = 96".
    let page: String
    /// For the voice: "12 times 8 is 96."
    let voice: String

    static let dividesByZero = "You can't divide by zero."

    static let maximumCharacters = 200
    static let maximumNumbers = 12
    static let maximumBrackets = 6
    static let maximumExponent = 1_000
    /// Digits a typed number may have. Results are given to four decimals.
    static let maximumDigits = 15
    static let maximumDecimals = 10
    /// 10 to the power of 15: nothing on the way to the result may be larger.
    static let largest = Decimal(sign: .plus, exponent: 15, significand: 1)

    private static let openings = ["what is", "what's", "whats", "what does", "how much is", "calculate", "compute", "work out"]
    private static let closings = ["equals to", "equal to", "equals", "equal", "="]
    /// Looks like a sum and is a name.
    private static let names: Set<String> = ["24/7", "9/11", "26/11", "50/50", "80/20"]

    static func parse(_ text: String) -> LocalSum? {
        guard text.count <= maximumCharacters else { return nil }
        // "1 + 2 + 3 ..." goes on.
        guard !text.contains(".."), !text.contains("…") else { return nil }
        // An exclamation mark at the end may be a factorial: it stays in the text, where nothing knows it.
        var rest = LocalReply.withoutPoliteWords(text, punctuation: [",", ".", "?"])
        let opening = openings.first { rest.hasPrefix($0 + " ") }
        if let opening { rest = String(rest.dropFirst(opening.count + 1)) }
        if let closing = closings.first(where: { rest.hasSuffix($0) }) {
            rest = LocalReply.trimmed(String(rest.dropLast(closing.count)), punctuation: ["?"])
        }
        guard !names.contains(rest), let tokens = tokens(in: rest, hasOpening: opening != nil) else { return nil }
        var sum = Reader(tokens: tokens)
        guard let value = sum.wholeSum() else { return nil }
        if sum.dividesByZero { return LocalSum(page: dividesByZero, voice: dividesByZero) }
        return worded(tokens, value: sum.isExact ? value : rounded(value, 12))
    }

    // MARK: - The pieces of a sum

    private enum Token: Equatable {
        /// `written` as it was typed, with its commas. `isPlain`: digits only.
        case number(Decimal, written: String, isPlain: Bool)
        case plus, minus, times, divided, power, squared, cubed, percentOf, squareRoot, cubeRoot, open, close

        var isNumber: Bool { if case .number = self { return true } else { return false } }
        var isPlainNumber: Bool { if case .number(_, _, isPlain: true) = self { return true } else { return false } }
    }

    private enum Lexeme: Equatable {
        case word(String)
        case digits(String)
        /// `isTight`: it stands between two digits without spaces.
        case symbol(Character, isTight: Bool)
    }

    private static func isDigit(_ character: Character) -> Bool { ("0"..."9").contains(character) }
    private static func isLetter(_ character: Character) -> Bool { ("a"..."z").contains(character) }

    /// Nil when there is anything a sum does not have.
    private static func lexemes(in text: String) -> [Lexeme]? {
        let characters = Array(text)
        var found: [Lexeme] = []
        var index = 0
        func at(_ place: Int) -> Character { characters.indices.contains(place) ? characters[place] : " " }
        while index < characters.count {
            let character = characters[index]
            let start = index
            if character == " " {
                index += 1
            } else if isDigit(character) || (character == "." && isDigit(at(index + 1))) {
                while isDigit(at(index)) || ((at(index) == "." || at(index) == ",") && isDigit(at(index + 1))) { index += 1 }
                found.append(.digits(String(characters[start..<index])))
            } else if isLetter(character) {
                while isLetter(at(index)) { index += 1 }
                found.append(.word(String(characters[start..<index])))
                // "twenty-one"
                if at(index) == "-", isLetter(at(index + 1)) { index += 1 }
            } else {
                let plain: Character
                switch character {
                case "+", "*", "/", "^", "(", ")", "%", "-": plain = character
                case "×": plain = "*"
                case "÷": plain = "/"
                case "−", "–": plain = "-"
                default: return nil
                }
                // "5 - -3" is a sum. "5 -- 3" is something from a program.
                if plain == "-", case .symbol("-", _) = found.last, at(index - 1) != " " { return nil }
                found.append(.symbol(plain, isTight: isDigit(at(index - 1)) && isDigit(at(index + 1))))
                index += 1
            }
        }
        return found
    }

    private static func tokens(in text: String, hasOpening: Bool) -> [Token]? {
        guard let lexemes = lexemes(in: text), !looksLikeADate(lexemes) else { return nil }
        /// The words from here on, up to the next number or sign.
        func words(from start: Int) -> [String] {
            var words: [String] = []
            for lexeme in lexemes[start...] {
                guard case let .word(word) = lexeme else { break }
                words.append(word)
            }
            return words
        }
        var tokens: [Token] = []
        /// Where a slash or a dash stands between two numbers without spaces, and where an "x" stands.
        var tight: [Int] = [], crosses: [Int] = []
        var index = 0
        while index < lexemes.count {
            switch lexemes[index] {
            case .digits(let written):
                guard let number = number(written) else { return nil }
                tokens.append(number)
                index += 1
            case .symbol(let symbol, let isTight):
                if isTight, symbol == "/" || symbol == "-" { tight.append(tokens.count) }
                index += 1
                switch symbol {
                case "+": tokens.append(.plus)
                case "-": tokens.append(.minus)
                case "*": tokens.append(.times)
                case "/": tokens.append(.divided)
                case "^": tokens.append(.power)
                case "(": tokens.append(.open)
                case ")": tokens.append(.close)
                default:
                    guard index < lexemes.count, lexemes[index] == .word("of") else { return nil }
                    tokens.append(.percentOf)
                    index += 1
                }
            case .word:
                let said = words(from: index)
                if let number = LocalNumbers.take(said[...]) {
                    tokens.append(.number(Decimal(number.value), written: String(number.value), isPlain: true))
                    index += number.count
                } else if let sign = signs.first(where: { said.starts(with: $0.words) }) {
                    if sign.words == ["x"] { crosses.append(tokens.count) }
                    tokens.append(sign.token)
                    index += sign.words.count
                } else {
                    return nil
                }
            }
        }
        func isBetween(_ place: Int, _ fits: (Token) -> Bool) -> Bool {
            place > 0 && place + 1 < tokens.count && fits(tokens[place - 1]) && fits(tokens[place + 1])
        }
        guard crosses.allSatisfy({ isBetween($0, \.isNumber) }) else { return nil }
        // "12-15" are pages and "3/4" may be a date, unless the student asked what it is.
        guard hasOpening || !tight.contains(where: { isBetween($0, \.isPlainNumber) }) else { return nil }
        return tokens
    }

    /// Longer ones first.
    private static let signs: [(words: [String], token: Token)] = [
        (["to", "the", "power", "of"], .power), (["to", "the", "power"], .power),
        (["the", "square", "root", "of"], .squareRoot), (["square", "root", "of"], .squareRoot),
        (["the", "cube", "root", "of"], .cubeRoot), (["cube", "root", "of"], .cubeRoot),
        (["per", "cent", "of"], .percentOf), (["percent", "of"], .percentOf),
        (["multiplied", "by"], .times), (["divided", "by"], .divided),
        (["plus"], .plus), (["minus"], .minus), (["times"], .times), (["into"], .times), (["x"], .times), (["over"], .divided),
        (["squared"], .squared), (["cubed"], .cubed),
    ]

    /// 12/05/2026, 12-05-26 or 2026-05-12, also after "what is".
    private static func looksLikeADate(_ lexemes: [Lexeme]) -> Bool {
        guard lexemes.count >= 5 else { return false }
        return (0...(lexemes.count - 5)).contains { start in
            guard case let .digits(first) = lexemes[start], case let .symbol(one, isTight: true) = lexemes[start + 1],
                  case let .digits(second) = lexemes[start + 2], case let .symbol(two, isTight: true) = lexemes[start + 3],
                  case let .digits(third) = lexemes[start + 4], one == two, one == "/" || one == "-" else { return false }
            return second.count <= 2 && ((first.count <= 2 && (third.count == 2 || third.count == 4)) || (first.count == 4 && third.count <= 2))
        }
    }

    /// Digits with a decimal point, and commas the Western way (1,234,567) or the Indian way (12,34,567).
    /// Not "007" or "05": those are codes and dates.
    private static func number(_ written: String) -> Token? {
        let parts = written.split(separator: ".", omittingEmptySubsequences: false).map(String.init)
        guard parts.count <= 2, let whole = parts.first else { return nil }
        let decimals = parts.count == 2 ? parts[1] : ""
        guard !decimals.contains(","), decimals.count <= maximumDecimals, !whole.contains(",") || isWestern(whole) || isIndian(whole) else { return nil }
        let digits = whole.filter { $0 != "," }
        guard digits.count <= maximumDigits, !(digits.count > 1 && digits.hasPrefix("0")) else { return nil }
        let start = digits.isEmpty ? "0" : digits
        guard let value = Decimal(string: decimals.isEmpty ? start : "\(start).\(decimals)", locale: Locale(identifier: "en_US_POSIX")) else { return nil }
        return .number(value, written: whole.isEmpty ? "0" + written : written, isPlain: digits == written)
    }

    private static func commaGroups(_ whole: String) -> [Int] { whole.split(separator: ",", omittingEmptySubsequences: false).map(\.count) }

    private static func isWestern(_ whole: String) -> Bool {
        let groups = commaGroups(whole)
        return groups.count > 1 && (1...3).contains(groups[0]) && groups.dropFirst().allSatisfy { $0 == 3 }
    }

    private static func isIndian(_ whole: String) -> Bool {
        let groups = commaGroups(whole)
        return groups.count > 1 && (1...2).contains(groups[0]) && groups.last == 3 && groups.dropFirst().dropLast().allSatisfy { $0 == 2 }
    }

    // MARK: - Working it out

    /// Reads the pieces in the usual order: brackets, powers and roots, "% of", times and divided, plus
    /// and minus. Every step gives nil when this is not a sum, or not one to answer here.
    private struct Reader {
        let tokens: [Token]
        var dividesByZero = false
        /// Until something is divided or a root is taken.
        var isExact = true
        private var place = 0
        private var numbers = 0
        private var signs = 0
        private var brackets = 0

        init(tokens: [Token]) { self.tokens = tokens }

        private var next: Token? { place < tokens.count ? tokens[place] : nil }

        private mutating func take(_ token: Token) -> Bool {
            guard next == token else { return false }
            place += 1
            return true
        }

        private func fitting(_ value: Decimal) -> Decimal? { value.isNaN || value.magnitude > LocalSum.largest ? nil : value }

        mutating func wholeSum() -> Decimal? {
            guard let value = sum(), place == tokens.count, signs > 0, numbers <= LocalSum.maximumNumbers else { return nil }
            return value
        }

        private mutating func sum() -> Decimal? {
            guard var value = product() else { return nil }
            while next == .plus || next == .minus {
                let isPlus = next == .plus
                place += 1
                signs += 1
                guard let other = product(), let result = fitting(isPlus ? value + other : value - other) else { return nil }
                value = result
            }
            return value
        }

        private mutating func product() -> Decimal? {
            guard var value = signed() else { return nil }
            while next == .times || next == .divided {
                let isTimes = next == .times
                place += 1
                signs += 1
                guard let other = signed(), let result = isTimes ? fitting(value * other) : quotient(value, other) else { return nil }
                value = result
            }
            return value
        }

        private mutating func quotient(_ value: Decimal, _ other: Decimal) -> Decimal? {
            guard other != 0 else {
                dividesByZero = true
                return 0
            }
            isExact = false
            return fitting(value / other)
        }

        private mutating func signed() -> Decimal? {
            guard take(.minus) else { return share() }
            // One minus in front of a number, not two.
            guard next != .minus, let value = share() else { return nil }
            return -value
        }

        /// "20% of 150". It holds together: 100 ÷ 20% of 50 is 100 ÷ 10.
        private mutating func share() -> Decimal? {
            guard let value = raised() else { return nil }
            guard take(.percentOf) else { return value }
            signs += 1
            guard let whole = signed(), let product = fitting(value * whole) else { return nil }
            return product / 100
        }

        /// One power only: 2^3^2 is read in two ways.
        private mutating func raised() -> Decimal? {
            guard let value = single() else { return nil }
            if take(.squared) { signs += 1; return fitting(value * value) }
            if take(.cubed) { signs += 1; return fitting(value * value).flatMap { fitting($0 * value) } }
            guard take(.power) else { return value }
            signs += 1
            let isNegative = take(.minus)
            guard next?.isNumber == true || next == .open, let exponent = single() else { return nil }
            return power(value, isNegative ? -exponent : exponent)
        }

        private mutating func power(_ value: Decimal, _ exponent: Decimal) -> Decimal? {
            guard exponent.magnitude <= Decimal(LocalSum.maximumExponent), LocalSum.rounded(exponent, 0) == exponent, value != 0 || exponent > 0 else { return nil }
            var result = Decimal(1)
            for _ in 0..<NSDecimalNumber(decimal: exponent.magnitude).intValue {
                guard let larger = fitting(result * value), larger == 0 || larger.magnitude > Reader.smallest else { return nil }
                result = larger
            }
            return exponent < 0 ? quotient(1, result) : result
        }
        /// Below this a power keeps too few of its digits.
        private static let smallest = Decimal(sign: .plus, exponent: -15, significand: 1)

        private mutating func single() -> Decimal? {
            guard let token = next else { return nil }
            place += 1
            switch token {
            case .number(let value, _, _):
                numbers += 1
                return value
            case .open:
                brackets += 1
                guard brackets <= LocalSum.maximumBrackets, let value = sum(), take(.close) else { return nil }
                brackets -= 1
                return value
            case .squareRoot, .cubeRoot:
                signs += 1
                let hasBrackets = next == .open
                guard hasBrackets || next?.isNumber == true, let value = single(), value >= 0 else { return nil }
                // "Square root of 16 + 9" is 13 to one student and 5 to another.
                guard hasBrackets || next == nil || next == .close else { return nil }
                return root(value, isSquare: token == .squareRoot)
            default:
                return nil
            }
        }

        private mutating func root(_ value: Decimal, isSquare: Bool) -> Decimal? {
            guard value != 0 else { return 0 }
            isExact = false
            let near = NSDecimalNumber(decimal: value).doubleValue
            var root = Decimal(isSquare ? near.squareRoot() : cbrt(near))
            // Newton's steps: from the 15 digits of a Double to all of them.
            for _ in 0..<4 {
                guard root > 0 else { return nil }
                root = isSquare ? (root + value / root) / 2 : (root * 2 + value / (root * root)) / 3
            }
            return fitting(root)
        }
    }

    // MARK: - Saying it

    /// Half away from zero, on both computers.
    static func rounded(_ value: Decimal, _ places: Int) -> Decimal {
        var value = value, result = Decimal()
        NSDecimalRound(&result, &value, places, .plain)
        return result
    }

    /// Nil when four decimals would say nothing.
    private static func worded(_ tokens: [Token], value: Decimal) -> LocalSum? {
        let shown = rounded(value, 4)
        guard shown != 0 || value == 0 else { return nil }
        let about = shown == value ? "" : "about "
        let digits = "\(shown.magnitude)"
        let isNegative = shown < 0
        let page = written(tokens) + " = " + about + (isNegative ? "−" : "") + grouped(digits, like: tokens)
        let result = about + (isNegative ? "minus " : "") + digits + "."
        guard let said = spoken(tokens) else { return LocalSum(page: page, voice: "That is " + result) }
        return LocalSum(page: page, voice: said.prefix(1).uppercased() + said.dropFirst() + " is " + result)
    }

    /// A minus with nothing in front of it to take away from.
    private static func isSign(_ place: Int, in tokens: [Token]) -> Bool {
        guard place > 0 else { return true }
        switch tokens[place - 1] {
        case .number, .close, .squared, .cubed: return false
        default: return true
        }
    }

    private static func written(_ tokens: [Token]) -> String {
        tokens.enumerated().map { place, token in
            switch token {
            case .number(_, let written, _): return written
            case .plus: return " + "
            case .minus: return isSign(place, in: tokens) ? "−" : " − "
            case .times: return " × "
            case .divided: return " ÷ "
            case .power: return "^"
            case .squared: return "²"
            case .cubed: return "³"
            case .percentOf: return "% of "
            case .squareRoot: return "√"
            case .cubeRoot: return "∛"
            case .open: return "("
            case .close: return ")"
            }
        }.joined()
    }

    /// Nil with brackets: nobody hears where they are.
    private static func spoken(_ tokens: [Token]) -> String? {
        guard !tokens.contains(.open) else { return nil }
        return tokens.enumerated().map { place, token in
            switch token {
            case .number(_, let written, _): return written.filter { $0 != "," }
            case .plus: return " plus "
            case .minus: return isSign(place, in: tokens) ? "minus " : " minus "
            case .times: return " times "
            case .divided: return " divided by "
            case .power: return " to the power of "
            case .squared: return " squared"
            case .cubed: return " cubed"
            case .percentOf: return " percent of "
            case .squareRoot: return "the square root of "
            case .cubeRoot: return "the cube root of "
            case .open, .close: return ""
            }
        }.joined()
    }

    /// Commas in the result when the student wrote commas, in the same way. "50,000" is both, and then
    /// it is the Indian way.
    private static func grouped(_ digits: String, like tokens: [Token]) -> String {
        let wholes = tokens.compactMap { token -> String? in
            guard case let .number(_, written, _) = token, written.contains(",") else { return nil }
            return written.split(separator: ".").first.map(String.init)
        }
        guard !wholes.isEmpty else { return digits }
        let isWesternOnly = wholes.contains { !isIndian($0) } && !wholes.contains { !isWestern($0) }
        let parts = digits.split(separator: ".").map(String.init)
        var result = "", sinceComma = 0, size = 3
        for digit in parts[0].reversed() {
            if sinceComma == size {
                result.append(",")
                sinceComma = 0
                size = isWesternOnly ? 3 : 2
            }
            result.append(digit)
            sinceComma += 1
        }
        return String(result.reversed()) + (parts.count == 2 ? "." + parts[1] : "")
    }
}

/// Numbers written as words, up to nine hundred and ninety-nine thousand (and what comes after it).
nonisolated enum LocalNumbers {
    private static let units = [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ]
    private static let tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"]

    /// The number the first words say, and how many of the words it took. Nil when they say none.
    static func take(_ words: ArraySlice<String>) -> (value: Int, count: Int)? {
        guard let first = belowThousand(words) else { return nil }
        guard first.value > 0, words.dropFirst(first.count).first == "thousand" else { return first }
        return adding(belowThousand, to: (first.value * 1_000, first.count + 1), from: words)
    }

    private static func belowThousand(_ words: ArraySlice<String>) -> (value: Int, count: Int)? {
        guard let first = belowHundred(words) else { return nil }
        guard (1...9).contains(first.value), words.dropFirst().first == "hundred" else { return first }
        return adding(belowHundred, to: (first.value * 100, 2), from: words)
    }

    private static func belowHundred(_ words: ArraySlice<String>) -> (value: Int, count: Int)? {
        guard let word = words.first else { return nil }
        if let unit = units.firstIndex(of: word) { return (unit, 1) }
        guard let ten = tens.firstIndex(of: word) else { return nil }
        let value = 20 + ten * 10
        guard let next = words.dropFirst().first, let unit = units.firstIndex(of: next), (1...9).contains(unit) else { return (value, 1) }
        return (value + unit, 2)
    }

    /// "... and eighty", or only "... eighty".
    private static func adding(_ smaller: (ArraySlice<String>) -> (value: Int, count: Int)?, to number: (value: Int, count: Int),
                               from words: ArraySlice<String>) -> (value: Int, count: Int) {
        let rest = words.dropFirst(number.count)
        let and = rest.first == "and" ? 1 : 0
        guard let more = smaller(rest.dropFirst(and)), more.value > 0 else { return number }
        return (number.value + more.value, number.count + and + more.count)
    }
}
