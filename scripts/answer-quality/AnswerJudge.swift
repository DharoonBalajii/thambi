//  Judging the fifty answers (scripts/answer-quality.sh): what a right answer contains, how far a
//  pointed place is from where it should be, what a run may cost, and the table at the end. Pure, and
//  tested with the other rules (Tests/measure/answers.swift).

import Foundation

struct AnswerQuestion: Codable, Equatable {
    var id: Int
    var picture: String
    var ask: String
    /// Every one of these facts must be there, each in any of its wordings.
    var must: [[String]]
    var mustNot: [String]?
    /// Where Thambi should point: any of these places of the picture.
    var point: [String]?
}

enum AnswerJudge {

    // MARK: - Words

    private static let units = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen",
                                "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"]
    private static let tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"]

    /// Lower-case words without punctuation. A spoken answer spells its numbers, so "sixty-four point
    /// four" and "64.4" come out the same, as do "isn't" and "is not".
    static func words(_ text: String) -> [String] {
        var text = text.lowercased().replacingOccurrences(of: "\u{2019}", with: "'")
        for (from, to) in [("can't", "can not"), ("won't", "will not"), ("n't", " not"), ("'s", ""), ("%", " percent "), ("ω", " ohm "), ("₹", " "), ("²", " squared "),
                           ("+", " plus "), ("×", " times ")] {
            text = text.replacingOccurrences(of: from, with: to)
        }
        // 1,050 and 64.4 are one number each.
        text = text.replacingOccurrences(of: #"(?<=\d),(?=\d{3}\b)"#, with: "", options: .regularExpression)
        text = text.replacingOccurrences(of: #"\.(?!\d)|(?<!\d)\."#, with: " ", options: .regularExpression)
        let tokens = text.components(separatedBy: CharacterSet.alphanumerics.union(CharacterSet(charactersIn: ".")).inverted).filter { !$0.isEmpty }
        return numbersInDigits(tokens)
    }

    private static func numbersInDigits(_ tokens: [String]) -> [String] {
        var result: [String] = [], position = 0
        while position < tokens.count {
            guard let (number, next) = number(in: tokens, from: position) else {
                result.append(tokens[position])
                position += 1
                continue
            }
            position = next
            var written = String(number)
            // "point four", digit by digit.
            if position + 1 < tokens.count, tokens[position] == "point", units.prefix(10).contains(tokens[position + 1]) {
                written += "."
                position += 1
                while position < tokens.count, let digit = units.prefix(10).firstIndex(of: tokens[position]) {
                    written += String(digit)
                    position += 1
                }
            }
            result.append(written)
        }
        return result
    }

    /// The number that starts at this word, up to the thousands, and where the words go on.
    private static func number(in tokens: [String], from start: Int) -> (Int, Int)? {
        var thousands = 0, value: Int?, position = start
        /// What may follow: a unit after a ten, anything smaller after a hundred or a thousand.
        var room = Int.max
        while position < tokens.count {
            let word = tokens[position]
            if let unit = units.firstIndex(of: word), room > unit, unit > 0 || value == nil {
                value = (value ?? 0) + unit
                room = 0
            } else if let ten = tens.firstIndex(of: word), room > 99 || value == nil {
                value = (value ?? 0) + (ten + 2) * 10
                room = 10
            } else if word == "hundred", let sofar = value, (1..<10).contains(sofar) {
                value = sofar * 100
                room = 100
            } else if word == "thousand", thousands == 0, let sofar = value, sofar > 0 {
                thousands = sofar * 1000
                value = 0
                room = 1000
            } else if word == "and", room == 100 || room == 1000, position + 1 < tokens.count, units.contains(tokens[position + 1]) || tens.contains(tokens[position + 1]) {
                // "one hundred and twenty"
            } else {
                break
            }
            position += 1
        }
        guard let value, position > start else { return nil }
        return (thousands + value, position)
    }

    /// Whether the words come one after the other in the answer. "multipl*" stands for any ending.
    static func contains(_ wording: String, in answer: [String]) -> Bool {
        let parts = wording.split(separator: " ").map(String.init)
        // Numbers in the wordings are written in digits already, and each part is one word.
        guard !parts.isEmpty, answer.count >= parts.count else { return false }
        return (0...(answer.count - parts.count)).contains { start in
            parts.indices.allSatisfy { index in
                let word = answer[start + index], part = parts[index]
                return part.hasSuffix("*") ? word.hasPrefix(part.dropLast()) : word == part
            }
        }
    }

    struct Verdict: Equatable {
        /// The first wording of each fact that is missing.
        var missing: [String]
        var wrong: [String]
        var isRight: Bool { missing.isEmpty && wrong.isEmpty }
    }

    static func verdict(_ question: AnswerQuestion, answer: String) -> Verdict {
        let words = words(answer)
        return Verdict(missing: question.must.filter { !$0.contains { contains($0, in: words) } }.map { $0.first ?? "" },
                       wrong: (question.mustNot ?? []).filter { contains($0, in: words) })
    }

    // MARK: - Pointing

    struct Spot: Codable, Equatable { var x: Double, y: Double }

    /// How many pixels the nearest spot is away from the nearest of these rectangles (x, y, width,
    /// height); 0 inside. Nil when nothing was pointed at.
    static func distance(_ spots: [Spot], to rectangles: [[Int]]) -> Int? {
        spots.flatMap { spot in
            rectangles.filter { $0.count == 4 }.map { rectangle in
                let left = Double(rectangle[0]), top = Double(rectangle[1]), right = left + Double(rectangle[2]), bottom = top + Double(rectangle[3])
                let across = max(0, left - spot.x, spot.x - right), down = max(0, top - spot.y, spot.y - bottom)
                return Int((across * across + down * down).squareRoot().rounded(.up))
            }
        }.min()
    }

    // MARK: - What it may cost

    /// What one question can cost, from the size of what is sent. Estimates on the high side: the real
    /// numbers come back with each answer.
    struct Cost {
        /// Tokens of the instructions, of a picture, of the longest answer the app allows and of a usual one.
        var instructions: Int, picture: Int, longestAnswer = 3000, usualAnswer = 160

        init(instructionCharacters: Int, pictureWidth: Int, pictureHeight: Int) {
            instructions = instructionCharacters / 4 + 1
            picture = Int((Double(pictureWidth) / 28).rounded(.up) * (Double(pictureHeight) / 28).rounded(.up))
        }

        /// Everything is new to the server and the answer is as long as it can be, at the dearest price
        /// of the models the server may choose, with a quarter on top because tokens are only estimated.
        var worstRupees: Double {
            let prompt = (instructions + picture + 200) * 5 / 4
            return [nil, "deepseek/"].map { StudyCost.rupees(input: 0, cached: 0, cacheWrite: prompt, output: longestAnswer, model: $0) }.max() ?? 0
        }

        /// The first question pays for keeping the instructions, the others read them.
        func usualRupees(questions: Int) -> Double {
            guard questions > 0 else { return 0 }
            let each = StudyCost.rupees(input: picture + 40, cached: instructions, cacheWrite: 0, output: usualAnswer)
            return each * Double(questions) + StudyCost.rupees(input: 0, cached: 0, cacheWrite: instructions, output: 0)
        }
    }

    /// The next question goes only when even its dearest answer stays inside the limit.
    static func mayAsk(spent: Double, worst: Double, limit: Double) -> Bool { spent + worst <= limit }

    // MARK: - What came back

    struct Answer: Codable, Equatable {
        var id: Int
        /// Everything that came back, with its tags.
        var text: String
        /// Without the tags: what the voice says.
        var spoken: String
        var spots: [Spot]
        var fresh: Int, cached: Int, written: Int, output: Int
        var rupees: Double
        var firstTextSeconds: Double?
        var seconds: Double
        var model: String?
    }

    struct Sums: Equatable {
        var asked = 0, right = 0, toPoint = 0, inside = 0
        var fresh = 0, cached = 0, written = 0, output = 0
        var rupees = 0.0, seconds = 0.0

        /// "Right: 44 of 50. Pointed right: 21 of 25. ₹1.31, ₹0.026 a question, ₹0.030 for each right answer."
        var line: String {
            guard asked > 0 else { return "Nothing asked yet." }
            let forRight = right > 0 ? ", \(AnswerJudge.money(rupees / Double(right))) for each right answer" : ""
            return "Right: \(right) of \(asked). Pointed right: \(inside) of \(toPoint). \(AnswerJudge.money(rupees)) in all, \(AnswerJudge.money(rupees / Double(asked))) a question\(forRight)."
        }
    }

    static func money(_ rupees: Double) -> String { String(format: rupees < 1 ? "₹%.3f" : "₹%.2f", rupees) }

    /// `byHand`: what a person decided about an answer, which counts more than the key facts.
    static func isRight(_ question: AnswerQuestion, _ answer: Answer, byHand: [Int: Bool]) -> Bool {
        byHand[question.id] ?? verdict(question, answer: answer.spoken).isRight
    }

    static func sums(_ questions: [AnswerQuestion], _ answers: [Int: Answer], places: [String: [String: [Int]]], byHand: [Int: Bool] = [:]) -> Sums {
        var sums = Sums()
        for question in questions {
            guard let answer = answers[question.id] else { continue }
            sums.asked += 1
            if isRight(question, answer, byHand: byHand) { sums.right += 1 }
            if let distance = pointed(question, answer, places: places) {
                sums.toPoint += 1
                if distance == .some(0) { sums.inside += 1 }
            }
            sums.fresh += answer.fresh
            sums.cached += answer.cached
            sums.written += answer.written
            sums.output += answer.output
            sums.rupees += answer.rupees
            sums.seconds += answer.seconds
        }
        return sums
    }

    /// Nil when the question has no place to point at; otherwise the distance, nil when nothing was pointed at.
    private static func pointed(_ question: AnswerQuestion, _ answer: Answer, places: [String: [String: [Int]]]) -> Int?? {
        guard let names = question.point else { return nil }
        return .some(distance(answer.spots, to: names.compactMap { places[question.picture]?[$0] }))
    }

    /// The table, in Markdown, with the sums first so that two runs are easy to compare.
    static func table(_ questions: [AnswerQuestion], _ answers: [Int: Answer], places: [String: [String: [Int]]], byHand: [Int: Bool] = [:]) -> String {
        let sums = sums(questions, answers, places: places, byHand: byHand)
        var lines = [sums.line, "", "| No. | Question | Right | Pointing | Fresh | Cached | Written | Out | Cost | First text | All |",
                     "|---:|---|---|---|---:|---:|---:|---:|---:|---:|---:|"]
        for question in questions {
            guard let answer = answers[question.id] else { continue }
            let right = (isRight(question, answer, byHand: byHand) ? "yes" : "no") + (byHand[question.id] == nil ? "" : " (by hand)")
            let pointing: String
            switch pointed(question, answer, places: places) {
            case .none: pointing = ""
            case .some(.none): pointing = "nothing"
            case .some(.some(0)): pointing = answer.spots.count == 1 ? "inside" : "inside, 1 of \(answer.spots.count)"
            case .some(.some(let distance)): pointing = "\(distance) px off"
            }
            lines.append("| \(question.id) | \(question.ask) | \(right) | \(pointing) | \(answer.fresh) | \(answer.cached) | \(answer.written) | \(answer.output) | \(money(answer.rupees)) | "
                + "\(answer.firstTextSeconds.map { String(format: "%.1f s", $0) } ?? "") | \(String(format: "%.1f s", answer.seconds)) |")
        }
        lines.append("| | **Sum** | \(sums.right) of \(sums.asked) | \(sums.inside) of \(sums.toPoint) | \(sums.fresh) | \(sums.cached) | \(sums.written) | \(sums.output) | \(money(sums.rupees)) | | \(String(format: "%.1f s", sums.seconds)) |")
        return lines.joined(separator: "\n") + "\n"
    }

    /// The answers that count as wrong, in full, so that a person can overrule the key facts.
    static func wrongOnes(_ questions: [AnswerQuestion], _ answers: [Int: Answer], byHand: [Int: Bool] = [:]) -> String {
        questions.compactMap { question -> String? in
            guard let answer = answers[question.id], !isRight(question, answer, byHand: byHand) else { return nil }
            let verdict = verdict(question, answer: answer.spoken)
            let why = [verdict.missing.isEmpty ? nil : "Missing: \(verdict.missing.joined(separator: "; ")).", verdict.wrong.isEmpty ? nil : "Says: \(verdict.wrong.joined(separator: "; "))."]
                .compactMap { $0 }.joined(separator: " ")
            return "\(question.id). \(question.ask) (\(question.picture))\n   \(why)\n   Answer: \(answer.spoken)"
        }.joined(separator: "\n")
    }
}
