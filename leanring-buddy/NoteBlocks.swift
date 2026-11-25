//
//  NoteBlocks.swift
//  leanring-buddy
//
//  A Markdown note as blocks, for the places notes can be sent: formatted text for Google Docs or
//  Word (through the clipboard), and Notion's own blocks. Pure Foundation, unit-tested.
//

import Foundation

nonisolated enum NoteBlocks {

    struct Run: Equatable, Sendable {
        var text: String
        var isBold = false
        var isItalic = false
        var isCode = false
        var link: String?
    }

    enum Block: Equatable, Sendable {
        case heading(level: Int, [Run])
        case paragraph([Run])
        case bullet([Run])
        case numbered([Run])
        case quote([Run])
        case code(String, language: String)
        case formula(String)
        case divider
        case table([[String]])
    }

    // MARK: Reading Markdown

    static func blocks(from markdown: String) -> [Block] {
        var blocks: [Block] = []
        var paragraph: [String] = []
        let lines = markdown.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        func flush() {
            if !paragraph.isEmpty { blocks.append(.paragraph(runs(paragraph.joined(separator: " ")))) }
            paragraph = []
        }
        var index = 0
        while index < lines.count {
            let line = lines[index].trimmingCharacters(in: .whitespaces)
            index += 1
            if line.isEmpty { flush(); continue }
            if line.hasPrefix("```") {
                flush()
                var code: [String] = []
                while index < lines.count, !lines[index].trimmingCharacters(in: .whitespaces).hasPrefix("```") { code.append(lines[index]); index += 1 }
                index += 1
                blocks.append(.code(code.joined(separator: "\n"), language: String(line.dropFirst(3)).trimmingCharacters(in: .whitespaces)))
                continue
            }
            if line.hasPrefix("$$") {
                flush()
                var formula = String(line.dropFirst(2))
                if let end = formula.range(of: "$$") { formula = String(formula[..<end.lowerBound]) }
                else {
                    while index < lines.count {
                        let next = lines[index]
                        index += 1
                        if let end = next.range(of: "$$") { formula += "\n" + next[..<end.lowerBound]; break }
                        formula += "\n" + next
                    }
                }
                let trimmed = formula.trimmingCharacters(in: .whitespacesAndNewlines)
                if !trimmed.isEmpty { blocks.append(.formula(trimmed)) }
                continue
            }
            if line.range(of: #"^(-{3,}|\*{3,}|_{3,})$"#, options: .regularExpression) != nil { flush(); blocks.append(.divider); continue }
            if let mark = line.range(of: #"^#{1,6}\s+"#, options: .regularExpression) {
                flush()
                blocks.append(.heading(level: line[mark].filter { $0 == "#" }.count, runs(String(line[mark.upperBound...]))))
                continue
            }
            if let mark = line.range(of: #"^[-*•+]\s+"#, options: .regularExpression) { flush(); blocks.append(.bullet(runs(String(line[mark.upperBound...])))); continue }
            if let mark = line.range(of: #"^\d{1,3}[.)]\s+"#, options: .regularExpression) { flush(); blocks.append(.numbered(runs(String(line[mark.upperBound...])))); continue }
            if line.hasPrefix(">") { flush(); blocks.append(.quote(runs(String(line.dropFirst()).trimmingCharacters(in: .whitespaces)))); continue }
            if line.hasPrefix("|"), line.hasSuffix("|"), line.count > 2 {
                flush()
                var rows: [[String]] = [cells(line)]
                while index < lines.count {
                    let next = lines[index].trimmingCharacters(in: .whitespaces)
                    guard next.hasPrefix("|"), next.hasSuffix("|"), next.count > 2 else { break }
                    index += 1
                    let row = cells(next)
                    if row.allSatisfy({ $0.range(of: #"^:?-+:?$"#, options: .regularExpression) != nil }) { continue }
                    rows.append(row)
                }
                let width = rows.map(\.count).max() ?? 0
                blocks.append(.table(rows.map { $0 + Array(repeating: "", count: width - $0.count) }))
                continue
            }
            paragraph.append(line)
        }
        flush()
        return blocks
    }

    private static func cells(_ line: String) -> [String] {
        line.dropFirst().dropLast().components(separatedBy: "|").map { $0.trimmingCharacters(in: .whitespaces) }
    }

    /// **bold**, *italic*, `code`, $formula$ and [links](https://…). Anything unmatched stays as typed.
    static func runs(_ text: String) -> [Run] {
        let pattern = #"\*\*(.+?)\*\*|__(.+?)__|`([^`]+)`|\$([^$\n]+)\$|\[([^\]]+)\]\((https?://[^)\s]+)\)|(?<![*\w])\*(?=\S)([^*\n]+)(?<=\S)\*(?![*\w])|(?<!\w)_(?=\S)([^_\n]+)(?<=\S)_(?!\w)"#
        guard let expression = try? NSRegularExpression(pattern: pattern) else { return [Run(text: text)] }
        var runs: [Run] = []
        var position = text.startIndex
        for match in expression.matches(in: text, range: NSRange(text.startIndex..., in: text)) {
            guard let whole = Range(match.range, in: text) else { continue }
            if whole.lowerBound > position { runs.append(Run(text: String(text[position..<whole.lowerBound]))) }
            func group(_ number: Int) -> String? { Range(match.range(at: number), in: text).map { String(text[$0]) } }
            if let bold = group(1) ?? group(2) { runs.append(Run(text: bold, isBold: true)) }
            else if let code = group(3) ?? group(4) { runs.append(Run(text: code, isCode: true)) }
            else if let label = group(5) { runs.append(Run(text: label, link: group(6))) }
            else if let italic = group(7) ?? group(8) { runs.append(Run(text: italic, isItalic: true)) }
            position = whole.upperBound
        }
        if position < text.endIndex { runs.append(Run(text: String(text[position...]))) }
        return runs
    }

    // MARK: HTML (pastes as formatted text)

    static func html(_ blocks: [Block]) -> String {
        func escaped(_ text: String) -> String {
            text.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;").replacingOccurrences(of: "\"", with: "&quot;")
        }
        func inline(_ runs: [Run]) -> String {
            runs.map { run in
                var text = escaped(run.text)
                if run.isCode { text = "<code>\(text)</code>" }
                if run.isBold { text = "<b>\(text)</b>" }
                if run.isItalic { text = "<i>\(text)</i>" }
                if let link = run.link { text = "<a href=\"\(escaped(link))\">\(text)</a>" }
                return text
            }.joined()
        }
        var output = ""
        var list = ""
        func close() { if !list.isEmpty { output += "</\(list)>"; list = "" } }
        func item(_ kind: String, _ runs: [Run]) {
            if list != kind { close(); output += "<\(kind)>"; list = kind }
            output += "<li>\(inline(runs))</li>"
        }
        for block in blocks {
            switch block {
            case .bullet(let runs): item("ul", runs); continue
            case .numbered(let runs): item("ol", runs); continue
            default: close()
            }
            switch block {
            case .heading(let level, let runs): output += "<h\(min(level, 4))>\(inline(runs))</h\(min(level, 4))>"
            case .paragraph(let runs): output += "<p>\(inline(runs))</p>"
            case .quote(let runs): output += "<blockquote>\(inline(runs))</blockquote>"
            case .code(let code, _): output += "<pre><code>\(escaped(code))</code></pre>"
            case .formula(let formula): output += "<p><code>\(escaped(formula))</code></p>"
            case .divider: output += "<hr>"
            case .table(let rows):
                output += "<table>" + rows.enumerated().map { rowIndex, row in
                    "<tr>" + row.map { rowIndex == 0 ? "<th>\(inline(runs($0)))</th>" : "<td>\(inline(runs($0)))</td>" }.joined() + "</tr>"
                }.joined() + "</table>"
            case .bullet, .numbered: break
            }
        }
        close()
        return "<meta charset=\"utf-8\">" + output
    }

    // MARK: Notion

    /// Notion refuses longer text in one run and more blocks in one request.
    static let notionTextLimit = 1_900
    static let notionBlocksPerRequest = 90

    static func notionJSON(_ blocks: [Block]) -> [[String: Any]] {
        func text(_ runs: [Run]) -> [[String: Any]] {
            runs.flatMap { run -> [[String: Any]] in
                pieces(run.text).map { piece in
                    var content: [String: Any] = ["content": piece]
                    if let link = run.link { content["link"] = ["url": link] }
                    return ["type": "text", "text": content, "annotations": ["bold": run.isBold, "italic": run.isItalic, "code": run.isCode]]
                }
            }.prefix(95).map { $0 }
        }
        func block(_ type: String, _ body: [String: Any]) -> [String: Any] { ["object": "block", "type": type, type: body] }
        return blocks.flatMap { item -> [[String: Any]] in
            switch item {
            case .heading(let level, let runs): return [block("heading_\(min(max(level, 1), 3))", ["rich_text": text(runs)])]
            case .paragraph(let runs): return [block("paragraph", ["rich_text": text(runs)])]
            case .bullet(let runs): return [block("bulleted_list_item", ["rich_text": text(runs)])]
            case .numbered(let runs): return [block("numbered_list_item", ["rich_text": text(runs)])]
            case .quote(let runs): return [block("quote", ["rich_text": text(runs)])]
            case .code(let code, let language):
                let known = ["c", "c++", "c#", "css", "go", "html", "java", "javascript", "json", "kotlin", "latex", "matlab", "python", "r", "rust", "sql", "swift", "typescript"]
                let wanted = ["cpp": "c++", "js": "javascript", "py": "python", "ts": "typescript"][language.lowercased()] ?? language.lowercased()
                return [block("code", ["rich_text": text([Run(text: code)]), "language": known.contains(wanted) ? wanted : "plain text"])]
            case .formula(let formula): return [block("equation", ["expression": String(formula.prefix(950))])]
            case .divider: return [block("divider", [:])]
            case .table(let rows):
                let width = rows.first?.count ?? 0
                guard width > 0 else { return [] }
                // A request holds at most 100 blocks, the rows included.
                return [block("table", ["table_width": width, "has_column_header": true, "has_row_header": false, "children": rows.prefix(80).map { row in
                    block("table_row", ["cells": row.map { text(runs($0)) }])
                }])]
            }
        }
    }

    /// Blocks in requests Notion accepts. A table's rows count.
    static func notionRequests(_ json: [[String: Any]]) -> [[[String: Any]]] {
        var requests: [[[String: Any]]] = []
        var current: [[String: Any]] = [], count = 0
        for block in json {
            let rows = ((block["table"] as? [String: Any])?["children"] as? [Any])?.count ?? 0
            if count + 1 + rows > notionBlocksPerRequest, !current.isEmpty { requests.append(current); current = []; count = 0 }
            current.append(block)
            count += 1 + rows
        }
        if !current.isEmpty { requests.append(current) }
        return requests
    }

    private static func pieces(_ text: String) -> [String] {
        guard text.utf16.count > notionTextLimit else { return [text] }
        var pieces: [String] = [], current = "", units = 0
        for character in text {
            let size = character.utf16.count
            if units + size > notionTextLimit { pieces.append(current); current = ""; units = 0 }
            current.append(character)
            units += size
        }
        if !current.isEmpty { pieces.append(current) }
        return pieces
    }

    /// The page a Notion link points to: "https://www.notion.so/me/Notes-0123…" → its id with dashes. Nil when there is none.
    static func notionPageID(from link: String) -> String? {
        let trimmed = link.trimmingCharacters(in: .whitespacesAndNewlines)
        var text = trimmed
        if trimmed.contains("://") {
            guard let components = URLComponents(string: trimmed), components.scheme == "https", let host = components.host?.lowercased(),
                  host == "notion.so" || host.hasSuffix(".notion.so") || host == "notion.com" || host.hasSuffix(".notion.com") || host.hasSuffix(".notion.site") else { return nil }
            text = components.path
        }
        let last = text.components(separatedBy: "/").last ?? ""
        let hex = last.replacingOccurrences(of: "-", with: "").lowercased()
        guard let match = hex.range(of: #"[0-9a-f]{32}$"#, options: .regularExpression) else { return nil }
        let id = Array(hex[match])
        return [id[0..<8], id[8..<12], id[12..<16], id[16..<20], id[20..<32]].map { String($0) }.joined(separator: "-")
    }
}
