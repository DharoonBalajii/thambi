//
//  StudyMath.swift
//  leanring-buddy
//
//  Reads the part of LaTeX that college answers use, so formulas are drawn as formulas instead of
//  shown as code. Anything it doesn't know is left readable rather than lost.
//
//  Pure Foundation, no UI, so it can be unit-tested on its own.
//

import Foundation

nonisolated indirect enum MathNode: Equatable, Sendable {
    enum Style: Equatable, Sendable { case variable, upright, bold, symbol }
    case text(String, Style)
    case row([MathNode])
    case fraction(MathNode, MathNode)
    case binomial(MathNode, MathNode)
    case root(MathNode, index: MathNode?)
    /// `stacked`: sub and sup go under and over (sums, limits) instead of beside.
    case script(MathNode, sub: MathNode?, sup: MathNode?, stacked: Bool)
    case accent(MathNode, String)
    case delimited(String, MathNode, String)
    case matrix([[MathNode]], left: String, right: String)
    /// Width in ems.
    case space(Double)
}

nonisolated enum StudyMath {

    // MARK: Finding formulas in an answer

    enum Piece: Equatable, Sendable {
        case text(String)
        case formula(String)
    }

    // Compiled once: every answer goes through them, many times while it is being written.
    private static let formulaOnItsOwn = try? NSRegularExpression(pattern: #"\$\$([\s\S]+?)\$\$|\\\[([\s\S]+?)\\\]"#)
    private static let formulaInLine = try? NSRegularExpression(pattern: #"`[^`\n]*`|\\\(([^\n]+?)\\\)|(?<![\\$\w])\$(?![\s$])([^$\n]{1,300}?)(?<![\s\\])\$(?![\d$])"#)

    /// Splits an answer at formulas on their own ($$…$$ or \[…\]); formulas inside a line become
    /// readable Unicode in the text.
    static func pieces(of answer: String) -> [Piece] {
        guard answer.contains("$") || answer.contains("\\(") || answer.contains("\\[") else { return [.text(answer)] }
        guard let regex = formulaOnItsOwn else { return [.text(answer)] }
        var result: [Piece] = []
        var position = answer.startIndex
        func addText(_ text: Substring) {
            if !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { result.append(.text(withInlineFormulas(String(text)))) }
        }
        for match in regex.matches(in: answer, range: NSRange(answer.startIndex..., in: answer)) {
            guard let whole = Range(match.range, in: answer),
                  let body = Range(match.range(at: 1), in: answer) ?? Range(match.range(at: 2), in: answer) else { continue }
            addText(answer[position..<whole.lowerBound])
            result.append(.formula(answer[body].trimmingCharacters(in: .whitespacesAndNewlines)))
            position = whole.upperBound
        }
        addText(answer[position...])
        return result
    }

    /// The whole answer with every formula in readable Unicode, for copying and for voices.
    static func readable(_ answer: String) -> String {
        pieces(of: answer).map { piece in
            switch piece {
            case .text(let text): return text
            case .formula(let latex): return "\n" + linear(parse(latex)) + "\n"
            }
        }.joined()
    }

    /// "$x^2$ and \(y_1\)" → "x² and y₁". Money ("$5 to $10") and code stay as they are.
    static func withInlineFormulas(_ text: String) -> String {
        guard text.contains("$") || text.contains("\\("),
              let regex = formulaInLine else { return text }
        var result = "", position = text.startIndex
        for match in regex.matches(in: text, range: NSRange(text.startIndex..., in: text)) {
            guard let whole = Range(match.range, in: text) else { continue }
            result += text[position..<whole.lowerBound]
            if let body = Range(match.range(at: 1), in: text) {
                result += linear(parse(String(text[body])))
            } else if let body = Range(match.range(at: 2), in: text), looksLikeMath(text[body]) {
                result += linear(parse(String(text[body])))
            } else {
                result += text[whole]
            }
            position = whole.upperBound
        }
        return result + text[position...]
    }

    private static func looksLikeMath(_ body: Substring) -> Bool {
        if body.contains(where: { "\\^_=<>+".contains($0) }) { return true }
        // "$n$", "$O(n)$", "$2x$", but not "$5-", "$10 per month" or a sentence between two prices.
        return body.contains(where: \.isLetter) && !body.contains(" ") && body.count <= 24
    }

    // MARK: Reading LaTeX

    static func parse(_ latex: String) -> MathNode {
        // An answer is at most a few thousand characters; anything longer is not a formula.
        var parser = Parser(latex: Array(latex.prefix(4_000)))
        return parser.row(until: nil)
    }

    /// Commands inside commands go no deeper than this. A real formula has five or six levels; without
    /// a limit a damaged one could use up the stack.
    static let maximumNesting = 60

    private struct Parser {
        let latex: [Character]
        var position = 0
        var depth = 0
        var nesting = 0

        init(latex: [Character]) { self.latex = latex }

        private var current: Character? { position < latex.count ? latex[position] : nil }

        mutating func skipSpaces() { while let character = current, character.isWhitespace { position += 1 } }

        private func startsWith(_ text: String) -> Bool {
            let wanted = Array(text)
            return position + wanted.count <= latex.count && Array(latex[position..<position + wanted.count]) == wanted
        }

        /// The whole command: \right, but not \rightarrow.
        private func startsCommand(_ name: String) -> Bool {
            guard startsWith("\\" + name) else { return false }
            let next = position + 1 + name.count
            return next == latex.count || !(latex[next].isLetter && latex[next].isASCII)
        }

        /// Reads until `stop` (which it consumes), the end, or something that belongs to whoever called.
        mutating func row(until stop: String?) -> MathNode {
            depth += 1
            defer { depth -= 1 }
            var nodes: [MathNode] = []
            while position < latex.count {
                skipSpaces()
                guard position < latex.count else { break }
                if let stop, startsWith(stop) { position += stop.count; break }
                if stop != "}", startsWith("}") { position += 1; continue }
                if startsCommand("right") || startsCommand("end") || startsWith("&") || startsWith("\\\\") {
                    if stop == nil && depth == 1 {
                        // Stray at the top level: an aligned formula without its wrapper.
                        if startsWith("&") { position += 1 } else if startsWith("\\\\") { position += 2; nodes.append(.space(1)) } else { _ = command(); _ = group() }
                        continue
                    }
                    break
                }
                guard let node = atom() else { continue }
                nodes.append(scripts(on: node))
            }
            return nodes.count == 1 ? nodes[0] : .row(nodes)
        }

        /// Attaches _ and ^ to what came before.
        private mutating func scripts(on base: MathNode) -> MathNode {
            var sub: MathNode?, sup: MathNode?
            var stacked = StudyMath.stacksLimits(base)
            while true {
                skipSpaces()
                if startsWith("\\limits") { position += 7; stacked = true; continue }
                if startsWith("\\nolimits") { position += 9; stacked = false; continue }
                if current == "_", sub == nil { position += 1; sub = argument(); continue }
                if current == "^", sup == nil { position += 1; sup = argument(); continue }
                if current == "'" {
                    var primes = ""
                    while current == "'" { primes += "′"; position += 1 }
                    let mark = MathNode.text(primes, .symbol)
                    sup = sup.map { .row([mark, $0]) } ?? mark
                    continue
                }
                break
            }
            return sub == nil && sup == nil ? base : .script(base, sub: sub, sup: sup, stacked: stacked)
        }

        /// One thing: a group, a command, or a single character.
        private mutating func argument() -> MathNode {
            skipSpaces()
            guard let character = current else { return .row([]) }
            if character == "{" { return group() }
            if character == "\\" { return atom() ?? .row([]) }
            position += 1
            return StudyMath.character(character)
        }

        private mutating func group() -> MathNode {
            skipSpaces()
            guard current == "{" else { return .row([]) }
            position += 1
            // Nested deeper than any real formula: skip the brace, keep going.
            return depth < 40 ? row(until: "}") : .row([])
        }

        /// The raw text inside braces, for \text{…} and environment names.
        private mutating func rawGroup() -> String {
            skipSpaces()
            guard current == "{" else { return "" }
            position += 1
            var level = 1, text = ""
            while let character = current {
                position += 1
                if character == "{" { level += 1 } else if character == "}" { level -= 1; if level == 0 { break } }
                text.append(character)
            }
            return text
        }

        private mutating func command() -> String {
            position += 1
            guard let first = current else { return "" }
            if !first.isLetter { position += 1; return String(first) }
            var name = ""
            while let character = current, character.isLetter, character.isASCII { name.append(character); position += 1 }
            return name
        }

        private mutating func delimiter() -> String {
            skipSpaces()
            guard let character = current else { return "" }
            if character == "\\" {
                let name = command()
                return ["{": "{", "}": "}", "|": "‖", "langle": "⟨", "rangle": "⟩", "lfloor": "⌊", "rfloor": "⌋", "lceil": "⌈", "rceil": "⌉", "vert": "|", "Vert": "‖", "lbrace": "{", "rbrace": "}"][name] ?? ""
            }
            position += 1
            return character == "." ? "" : String(character)
        }

        private mutating func atom() -> MathNode? {
            guard let character = current else { return nil }
            nesting += 1
            defer { nesting -= 1 }
            if nesting > StudyMath.maximumNesting {
                // Too deep to be a formula: the name or the sign as it is, with nothing inside it.
                if character == "\\" { return .text(command(), .upright) }
                position += 1
                return StudyMath.character(character)
            }
            if character == "{" { return group() }
            if character != "\\" {
                // A number stays together, so a superscript goes on all of it.
                if character.isNumber {
                    var number = ""
                    while let next = current, next.isNumber || (next == "." && position + 1 < latex.count && latex[position + 1].isNumber) { number.append(next); position += 1 }
                    return .text(number, .upright)
                }
                position += 1
                return character == "~" ? .space(0.33) : StudyMath.character(character)
            }
            let name = command()
            switch name {
            case "": return nil
            case "frac", "dfrac", "tfrac", "cfrac":
                let top = argument()
                return .fraction(top, argument())
            case "binom", "dbinom", "tbinom":
                let top = argument()
                return .binomial(top, argument())
            case "sqrt":
                skipSpaces()
                var index: MathNode?
                if current == "[" {
                    position += 1
                    index = row(until: "]")
                }
                return .root(argument(), index: index)
            case "text", "textrm", "mathrm", "operatorname", "textit", "textsf", "mathsf", "texttt", "mathtt", "mbox":
                if current == "*" { position += 1 }
                return .text(rawGroup().replacingOccurrences(of: "\\", with: ""), .upright)
            case "textbf", "mathbf", "boldsymbol", "bm", "pmb":
                return .text(StudyMath.linear(argument()), .bold)
            case "mathbb":
                return .text(rawGroup().map { StudyMath.doubleStruck[$0] ?? String($0) }.joined(), .upright)
            case "mathcal", "mathscr":
                return .text(rawGroup().map { StudyMath.script[$0] ?? String($0) }.joined(), .upright)
            case "mathit", "displaystyle", "textstyle", "scriptstyle", "left.", "nonumber", "notag", "big", "Big", "bigg", "Bigg", "bigl", "bigr", "Bigl", "Bigr":
                return name == "mathit" ? argument() : .row([])
            case "hat", "widehat", "bar", "overline", "vec", "overrightarrow", "dot", "ddot", "tilde", "widetilde":
                let mark = ["hat": "^", "widehat": "^", "bar": "‾", "overline": "‾", "vec": "→", "overrightarrow": "→", "dot": "˙", "ddot": "¨", "tilde": "~", "widetilde": "~"][name] ?? ""
                return .accent(argument(), mark)
            case "underline", "boxed", "cancel", "phantom", "underbrace", "overbrace", "color", "textcolor", "hphantom", "vphantom":
                if name.hasSuffix("color") { _ = rawGroup(); return name == "color" ? .row([]) : argument() }
                return argument()
            case "left":
                let opening = delimiter()
                let body = row(until: nil)
                var closing = ""
                if startsCommand("right") {
                    position += 6
                    closing = delimiter()
                }
                return .delimited(opening, body, closing)
            case "begin":
                return environment(rawGroup())
            case ",", ":", ">": return .space(0.2)
            case ";", " ": return .space(0.3)
            case "!": return .row([])
            case "quad": return .space(1)
            case "qquad": return .space(2)
            case "tag", "label": _ = rawGroup(); return .row([])
            case "overset", "stackrel":
                let top = argument()
                return .script(argument(), sub: nil, sup: top, stacked: true)
            case "underset":
                let bottom = argument()
                return .script(argument(), sub: bottom, sup: nil, stacked: true)
            case "pmod":
                return .row([.space(0.3), .text("(mod ", .upright), argument(), .text(")", .upright)])
            case "not":
                // As one line "=" has a space on each side, so it is looked up without them.
                let next = StudyMath.linear(argument()).trimmingCharacters(in: .whitespaces)
                return .text(["=": "≠", "∈": "∉", "⊂": "⊄", "≡": "≢"][next] ?? "¬" + next, .symbol)
            default:
                if let symbol = StudyMath.symbols[name] { return .text(symbol, StudyMath.greekLower.contains(name) ? .variable : .symbol) }
                if StudyMath.functions.contains(name) { return .text(name, .upright) }
                if name.count == 1, let only = name.first, !only.isLetter { return StudyMath.character(only) }
                // Unknown: shown by its name rather than dropped.
                return .text(name, .upright)
            }
        }

        private mutating func environment(_ name: String) -> MathNode {
            if name.hasPrefix("array") || name.hasPrefix("alignat") { _ = rawGroup() }
            var rows: [[MathNode]] = [[]]
            var guardCount = 0
            while position < latex.count, guardCount < 600 {
                guardCount += 1
                skipSpaces()
                if startsCommand("end") { position += 4; _ = rawGroup(); break }
                if startsWith("\\\\") { position += 2; rows.append([]); continue }
                if startsWith("\\hline") { position += 6; continue }
                if startsWith("&") {
                    position += 1
                    // An empty cell before or between separators keeps its place.
                    skipSpaces()
                    if rows[rows.count - 1].isEmpty { rows[rows.count - 1].append(.row([])) }
                    if startsWith("&") || startsWith("\\\\") { rows[rows.count - 1].append(.row([])) }
                    continue
                }
                if startsCommand("right") { position += 6; _ = delimiter(); continue }
                let before = position
                rows[rows.count - 1].append(row(until: nil))
                if position == before { position += 1 }
            }
            rows.removeAll(where: \.isEmpty)
            let columns = min(12, rows.map(\.count).max() ?? 0)
            rows = rows.prefix(30).map { Array(($0 + Array(repeating: .row([]), count: max(0, columns - $0.count))).prefix(columns)) }
            switch name.replacingOccurrences(of: "*", with: "") {
            case "pmatrix": return .matrix(rows, left: "(", right: ")")
            case "bmatrix": return .matrix(rows, left: "[", right: "]")
            case "Bmatrix": return .matrix(rows, left: "{", right: "}")
            case "vmatrix": return .matrix(rows, left: "|", right: "|")
            case "Vmatrix": return .matrix(rows, left: "‖", right: "‖")
            case "cases": return .matrix(rows, left: "{", right: "")
            default: return .matrix(rows, left: "", right: "")
            }
        }
    }

    private static func character(_ character: Character) -> MathNode {
        switch character {
        case "*": return .text("∗", .symbol)
        case "-": return .text("−", .symbol)
        case "+", "=", "<", ">", "/", ":", "|", "!", ",", ";", "(", ")", "[", "]", ".": return .text(String(character), .symbol)
        default: return .text(String(character), character.isLetter ? .variable : .upright)
        }
    }

    static func stacksLimits(_ node: MathNode) -> Bool {
        guard case .text(let text, _) = node else { return false }
        return ["∑", "∏", "⋃", "⋂", "lim", "max", "min", "sup", "inf", "argmax", "argmin"].contains(text)
    }

    // MARK: As one line of text

    static func linear(_ node: MathNode) -> String {
        switch node {
        case .text(let text, let style):
            guard style == .symbol else { return text }
            if ["=", "<", ">", "≤", "≥", "≠", "≈", "→", "⇒", "⇔", "∈", "+", "−", "×", "·", "∗", "∝", "≡", "±", "⊂", "⊆", "∪", "∩", "∧", "∨"].contains(text) { return " \(text) " }
            return text == "," ? ", " : text
        case .row(let nodes):
            let joined = nodes.enumerated().map { index, part -> String in
                // A minus at the start, or after a bracket, belongs to what follows.
                if case .text(let text, .symbol) = part, ["−", "+", "±"].contains(text) {
                    if index == 0 { return text }
                    if case .text(let before, .symbol) = nodes[index - 1], "([=<>≤≥,".contains(before) { return text }
                }
                // "sin x", not "sinx".
                if case .text(let name, .upright) = part, functions.contains(name), index + 1 < nodes.count {
                    if case .text("(", .symbol) = nodes[index + 1] { return name }
                    return name + " "
                }
                return linear(part)
            }.joined()
            return joined.replacingOccurrences(of: #" {2,}"#, with: " ", options: .regularExpression).trimmingCharacters(in: .whitespaces)
        case .fraction(let top, let bottom): return "\(wrapped(top))/\(wrapped(bottom))"
        case .binomial(let top, let bottom): return "C(\(linear(top)), \(linear(bottom)))"
        case .root(let body, let index):
            // Worked out once: an index can hold a root with an index of its own.
            let sign = index.map(linear).map { ["3": "∛", "4": "∜"][$0] ?? raised($0) + "√" } ?? "√"
            return sign + wrapped(body)
        case .script(let base, let sub, let sup, _):
            return (isSimple(base) ? linear(base) : "(\(linear(base)))") + (sub.map { lowered(linear($0)) } ?? "") + (sup.map { raised(linear($0)) } ?? "")
        case .accent(let base, let mark):
            let combining = ["^": "\u{0302}", "‾": "\u{0304}", "→": "\u{20D7}", "˙": "\u{0307}", "¨": "\u{0308}", "~": "\u{0303}"][mark] ?? ""
            let text = linear(base)
            return text.count == 1 ? text + combining : text.map { String($0) + (mark == "‾" ? "\u{0304}" : "") }.joined()
        case .delimited(let left, let body, let right): return left + linear(body) + right
        case .matrix(let rows, let left, let right):
            let body = rows.map { $0.map(linear).filter { !$0.isEmpty }.joined(separator: left.isEmpty && right.isEmpty ? " " : ", ") }.joined(separator: "; ")
            return left + body + right
        case .space(let width): return width >= 1 ? "  " : " "
        }
    }

    private static func isSimple(_ node: MathNode) -> Bool {
        switch node {
        case .text, .accent, .delimited, .matrix, .script, .root, .binomial: return true
        case .row(let nodes): return nodes.count <= 1
        default: return false
        }
    }

    private static func wrapped(_ node: MathNode) -> String {
        let text = linear(node)
        return isSimple(node) || text.allSatisfy({ $0.isNumber || $0.isLetter }) && text.count <= 3 ? text : "(\(text))"
    }

    private static let superscripts: [Character: Character] = Dictionary(uniqueKeysWithValues: zip("0123456789+−-=()nioabcdefghjklmprstuvwxyzTNAB′∗", "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁻⁼⁽⁾ⁿⁱᵒᵃᵇᶜᵈᵉᶠᵍʰʲᵏˡᵐᵖʳˢᵗᵘᵛʷˣʸᶻᵀᴺᴬᴮ′*"))
    private static let subscripts: [Character: Character] = Dictionary(uniqueKeysWithValues: zip("0123456789+−-=()aeijhklmnoprstuvxβγρφχ", "₀₁₂₃₄₅₆₇₈₉₊₋₋₌₍₎ₐₑᵢⱼₕₖₗₘₙₒₚᵣₛₜᵤᵥₓᵦᵧᵨᵩᵪ"))

    static func raised(_ text: String) -> String {
        let tight = text.replacingOccurrences(of: " ", with: "")
        if tight == "∘" { return "°" }
        if tight.allSatisfy({ superscripts[$0] != nil }) { return String(tight.map { superscripts[$0]! }) }
        return tight.count == 1 ? "^\(tight)" : "^(\(text))"
    }

    static func lowered(_ text: String) -> String {
        let tight = text.replacingOccurrences(of: " ", with: "")
        if tight.allSatisfy({ subscripts[$0] != nil }) { return String(tight.map { subscripts[$0]! }) }
        return tight.count == 1 || tight.allSatisfy(\.isLetter) ? "_\(tight)" : "_(\(text))"
    }

    // MARK: Names

    static let functions: Set<String> = ["sin", "cos", "tan", "cot", "sec", "csc", "arcsin", "arccos", "arctan", "sinh", "cosh", "tanh", "log", "ln", "lg", "exp", "lim", "max", "min", "sup", "inf", "det", "dim", "ker", "gcd", "lcm", "deg", "arg", "argmax", "argmin", "Pr", "mod", "rank", "tr", "sgn"]
    static let greekLower: Set<String> = ["alpha", "beta", "gamma", "delta", "epsilon", "varepsilon", "zeta", "eta", "theta", "vartheta", "iota", "kappa", "lambda", "mu", "nu", "xi", "pi", "rho", "sigma", "tau", "upsilon", "phi", "varphi", "chi", "psi", "omega"]

    static let symbols: [String: String] = [
        "alpha": "α", "beta": "β", "gamma": "γ", "delta": "δ", "epsilon": "ε", "varepsilon": "ε", "zeta": "ζ", "eta": "η", "theta": "θ", "vartheta": "ϑ", "iota": "ι",
        "kappa": "κ", "lambda": "λ", "mu": "μ", "nu": "ν", "xi": "ξ", "pi": "π", "rho": "ρ", "sigma": "σ", "tau": "τ", "upsilon": "υ", "phi": "φ", "varphi": "φ", "chi": "χ", "psi": "ψ", "omega": "ω",
        "Gamma": "Γ", "Delta": "Δ", "Theta": "Θ", "Lambda": "Λ", "Xi": "Ξ", "Pi": "Π", "Sigma": "Σ", "Phi": "Φ", "Psi": "Ψ", "Omega": "Ω",
        "times": "×", "cdot": "·", "div": "÷", "pm": "±", "mp": "∓", "ast": "∗", "star": "⋆", "circ": "∘", "bullet": "•", "oplus": "⊕", "otimes": "⊗", "odot": "⊙",
        "le": "≤", "leq": "≤", "ge": "≥", "geq": "≥", "ne": "≠", "neq": "≠", "approx": "≈", "equiv": "≡", "sim": "∼", "simeq": "≃", "cong": "≅", "propto": "∝", "ll": "≪", "gg": "≫", "doteq": "≐",
        "to": "→", "rightarrow": "→", "leftarrow": "←", "leftrightarrow": "↔", "Rightarrow": "⇒", "Leftarrow": "⇐", "Leftrightarrow": "⇔", "implies": "⇒", "iff": "⇔", "mapsto": "↦", "longrightarrow": "⟶", "uparrow": "↑", "downarrow": "↓", "rightleftharpoons": "⇌", "hookrightarrow": "↪",
        "sum": "∑", "prod": "∏", "int": "∫", "iint": "∬", "iiint": "∭", "oint": "∮", "bigcup": "⋃", "bigcap": "⋂", "partial": "∂", "nabla": "∇", "infty": "∞",
        "in": "∈", "notin": "∉", "ni": "∋", "subset": "⊂", "subseteq": "⊆", "supset": "⊃", "supseteq": "⊇", "cup": "∪", "cap": "∩", "setminus": "∖", "emptyset": "∅", "varnothing": "∅",
        "forall": "∀", "exists": "∃", "nexists": "∄", "neg": "¬", "lnot": "¬", "land": "∧", "wedge": "∧", "lor": "∨", "vee": "∨", "top": "⊤", "bot": "⊥", "vdash": "⊢", "models": "⊨", "therefore": "∴", "because": "∵",
        "ldots": "…", "dots": "…", "cdots": "⋯", "vdots": "⋮", "ddots": "⋱", "prime": "′", "angle": "∠", "perp": "⊥", "parallel": "∥", "mid": "∣", "triangle": "△", "degree": "°", "hbar": "ħ", "ell": "ℓ", "Re": "ℜ", "Im": "ℑ", "aleph": "ℵ",
        "langle": "⟨", "rangle": "⟩", "lfloor": "⌊", "rfloor": "⌋", "lceil": "⌈", "rceil": "⌉", "lbrace": "{", "rbrace": "}", "vert": "|", "Vert": "‖", "{": "{", "}": "}", "%": "%", "$": "$", "#": "#", "&": "&", "_": "_", "|": "‖", "backslash": "∖", "bowtie": "⋈", "ltimes": "⋉", "rtimes": "⋊"
    ]
    static let doubleStruck: [Character: String] = ["R": "ℝ", "N": "ℕ", "Z": "ℤ", "Q": "ℚ", "C": "ℂ", "P": "ℙ", "E": "𝔼", "H": "ℍ", "F": "𝔽"]
    static let script: [Character: String] = ["L": "ℒ", "F": "ℱ", "H": "ℋ", "O": "𝒪", "N": "𝒩", "D": "𝒟", "B": "ℬ", "R": "ℛ", "S": "𝒮", "T": "𝒯", "P": "𝒫", "M": "ℳ", "E": "ℰ", "G": "𝒢", "C": "𝒞", "A": "𝒜", "X": "𝒳", "Y": "𝒴"]
}
