//
//  NotePDF.swift
//  leanring-buddy
//
//  A note as an A4 PDF, to print or hand in: headings, lists, tables, code and page numbers. The
//  text stays text, so it can be selected and searched, and letters the font doesn't have (Tamil,
//  Hindi, Urdu) come from the system's own fonts. Links stay links. Pictures aren't part of it.
//
//  Core Text into a PDF: no window, no print dialog, and nothing on screen is touched. The colours
//  are ink on white paper, also when the Mac is in dark mode.
//

import CoreGraphics
import CoreText
import Foundation

nonisolated enum NotePDF {

    static let pageWidth = 595.0, pageHeight = 842.0
    static let margin = 56.0
    static let bodySize = 11.0
    /// With more columns than this a table can't be read on A4, and its rows are written as lines.
    static let maximumColumns = 10

    /// Nil only when macOS can't make a PDF at all.
    static func data(markdown: String, title: String) -> Data? {
        let data = NSMutableData()
        var page = CGRect(x: 0, y: 0, width: pageWidth, height: pageHeight)
        guard let consumer = CGDataConsumer(data: data),
              let context = CGContext(consumer: consumer, mediaBox: &page, [kCGPDFContextTitle: title, kCGPDFContextCreator: "Thambi"] as CFDictionary) else { return nil }
        let paper = Paper(context: context)
        for block in NoteBlocks.blocks(from: withReadableFormulas(markdown)) { paper.add(block) }
        paper.finish()
        return data as Data
    }

    // MARK: Rules (the same in NotePdf.cs)

    /// "$x^2$" becomes "x²" everywhere but in code.
    static func withReadableFormulas(_ markdown: String) -> String {
        var isCode = false
        return markdown.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n").map { line in
            if line.trimmingCharacters(in: .whitespaces).hasPrefix("```") { isCode.toggle(); return line }
            return isCode ? line : StudyMath.withInlineFormulas(line)
        }.joined(separator: "\n")
    }

    /// How wide each column is: a column that needs less than its share gives the rest to the others.
    static func columnWidths(needed: [Double], available: Double) -> [Double] {
        var widths = needed
        var open = Array(needed.indices)
        var left = available
        while !open.isEmpty {
            let share = left / Double(open.count)
            let small = open.filter { needed[$0] <= share }
            if small.isEmpty {
                for index in open { widths[index] = share }
                break
            }
            left -= small.reduce(0) { $0 + needed[$1] }
            open.removeAll { small.contains($0) }
        }
        return widths
    }

    /// Urdu, Arabic and Hebrew start at the right edge.
    static func readsFromTheRight(_ text: String) -> Bool {
        for scalar in text.unicodeScalars {
            switch scalar.value {
            case 0x0590...0x08FF, 0xFB1D...0xFDFF, 0xFE70...0xFEFF: return true
            default: if scalar.properties.isAlphabetic { return false }
            }
        }
        return false
    }

    static func headingSize(_ level: Int) -> Double { level <= 1 ? 20 : level == 2 ? 16 : level == 3 ? 13 : bodySize }

    // MARK: Paper

    /// Writes from the top of a page to its end, and goes on with the next.
    private final class Paper {
        private let context: CGContext
        private var pageNumber = 0
        /// How far down the page is written.
        private var y = 0.0
        private var isPageOpen = false
        private var lastNumber = 0

        private let ink = CGColor(gray: 0.1, alpha: 1), paleInk = CGColor(gray: 0.45, alpha: 1)
        private let hairline = CGColor(gray: 0.8, alpha: 1), codeGround = CGColor(gray: 0.955, alpha: 1)

        init(context: CGContext) { self.context = context }

        func finish() {
            if pageNumber == 0 { startPage() }
            endPage()
            context.closePDF()
        }

        private func startPage() {
            context.beginPDFPage(nil)
            isPageOpen = true
            pageNumber += 1
            y = NotePDF.margin
        }

        private func endPage() {
            guard isPageOpen else { return }
            let number = CTLineCreateWithAttributedString(NSAttributedString(string: "\(pageNumber)", attributes: attributes(font(size: 9), color: paleInk)))
            context.textPosition = CGPoint(x: (NotePDF.pageWidth - CTLineGetTypographicBounds(number, nil, nil, nil)) / 2, y: NotePDF.margin / 2)
            CTLineDraw(number, context)
            context.endPDFPage()
            isPageOpen = false
        }

        /// Makes room for something that must not be cut. True when that took a new page.
        @discardableResult
        private func makeRoom(for height: Double) -> Bool {
            if isPageOpen, y + height <= NotePDF.pageHeight - NotePDF.margin { return false }
            endPage()
            startPage()
            return true
        }

        /// Space above a block, which a new page doesn't need.
        private func space(_ height: Double) { if isPageOpen, y > NotePDF.margin { y += height } }

        // MARK: Blocks

        func add(_ block: NoteBlocks.Block) {
            var number = 0
            switch block {
            case .heading(let level, let runs):
                space(level <= 1 ? 14 : 12)
                // A heading is not left alone at the end of a page.
                let size = NotePDF.headingSize(level)
                makeRoom(for: size * 1.4 + NotePDF.bodySize * 3)
                write(styled(runs, size: size, isBold: true), tag: level <= 1 ? .header1 : level == 2 ? .header2 : .header3)
                y += 4
            case .paragraph(let runs):
                space(6)
                write(styled(runs))
            case .bullet(let runs):
                number = lastNumber
                space(3)
                write(styled(runs), indent: 18, marker: "•")
            case .numbered(let runs):
                number = lastNumber + 1
                space(3)
                write(styled(runs), indent: 22, marker: "\(number).")
            case .quote(let runs):
                space(6)
                write(styled(runs, color: paleInk), indent: 14, hasBar: true)
            case .code(let code, _):
                number = lastNumber
                space(8)
                let text = code.replacingOccurrences(of: "\t", with: "    ")
                // Every line on its own: spaces at the start of a line belong to the code.
                for line in text.components(separatedBy: "\n") {
                    write(NSAttributedString(string: line.isEmpty ? " " : line, attributes: attributes(fixedFont(size: 9.5))), indent: 8, ground: codeGround)
                }
                y += 4
            case .formula(let latex):
                number = lastNumber
                space(8)
                write(NSAttributedString(string: StudyMath.linear(StudyMath.parse(latex)), attributes: attributes(font(size: NotePDF.bodySize + 1))), isCentred: true)
                y += 4
            case .divider:
                space(10)
                makeRoom(for: 2)
                rule(from: NotePDF.margin, to: NotePDF.pageWidth - NotePDF.margin, at: y)
                y += 6
            case .table(let rows):
                space(8)
                table(rows)
                y += 4
            }
            // The numbers go on after code, a formula or points in between, and start again after anything else.
            lastNumber = number
        }

        private func table(_ rows: [[String]]) {
            let padding = 5.0, full = NotePDF.pageWidth - NotePDF.margin * 2
            guard let columns = rows.first?.count, columns > 0 else { return }
            guard columns <= NotePDF.maximumColumns else {
                for row in rows { write(styled(NoteBlocks.runs(row.filter { !$0.isEmpty }.joined(separator: "; ")))) }
                return
            }
            let cells = rows.enumerated().map { row, texts in texts.map { styled(NoteBlocks.runs($0), size: 10, isBold: row == 0) } }
            let needed = (0..<columns).map { column in
                (cells.map { width(of: CTLineCreateWithAttributedString($0[column])) }.max() ?? 0) + padding * 2 + 1
            }
            let widths = NotePDF.columnWidths(needed: needed, available: full)
            let end = NotePDF.margin + widths.reduce(0, +)
            for (rowIndex, row) in cells.enumerated() {
                let lines = zip(row, widths).map { broken($0, width: $1 - padding * 2) }
                let heights = (0..<(lines.map(\.count).max() ?? 0)).map { index in lines.compactMap { index < $0.count ? height(of: $0[index], size: 10) : nil }.max() ?? 0 }
                // A row stays in one piece when it fits on a page.
                let whole = heights.reduce(0, +) + padding * 2
                makeRoom(for: whole <= NotePDF.pageHeight - NotePDF.margin * 2 ? whole : (heights.first ?? 0) + padding * 2)
                if rowIndex == 0 || y == NotePDF.margin { rule(from: NotePDF.margin, to: end, at: y) }
                y += padding
                for (index, height) in heights.enumerated() {
                    makeRoom(for: height)
                    var x = NotePDF.margin
                    for (column, width) in widths.enumerated() {
                        if index < lines[column].count {
                            draw(lines[column][index], of: row[column].string, from: x + padding, to: x + width - padding, height: height, startsRight: NotePDF.readsFromTheRight(row[column].string))
                        }
                        x += width
                    }
                    y += height
                }
                y += padding
                rule(from: NotePDF.margin, to: end, at: y)
            }
        }

        // MARK: Lines

        private func write(_ text: NSAttributedString, indent: Double = 0, marker: String? = nil, hasBar: Bool = false, ground: CGColor? = nil, isCentred: Bool = false, tag: CGPDFTagType = .paragraph) {
            let startsRight = ground == nil && NotePDF.readsFromTheRight(text.string)
            let left = NotePDF.margin + (startsRight ? 0 : indent), right = NotePDF.pageWidth - NotePDF.margin - (startsRight || ground != nil ? indent : 0)
            let size = text.length > 0 ? (text.attribute(Self.fontKey, at: 0, effectiveRange: nil) as! CTFont?).map { CTFontGetSize($0) } ?? NotePDF.bodySize : NotePDF.bodySize
            for (index, line) in broken(text, width: right - left).enumerated() {
                let height = height(of: line, size: size)
                makeRoom(for: height)
                if let ground {
                    context.setFillColor(ground)
                    // A hair more, so that no white line shows between two lines of code.
                    context.fill(CGRect(x: NotePDF.margin, y: NotePDF.pageHeight - y - height - 0.2, width: NotePDF.pageWidth - NotePDF.margin * 2, height: height + 0.4))
                }
                if hasBar {
                    context.setFillColor(hairline)
                    context.fill(CGRect(x: startsRight ? NotePDF.pageWidth - NotePDF.margin - 2 : NotePDF.margin, y: NotePDF.pageHeight - y - height, width: 2, height: height))
                }
                if index == 0, let marker {
                    let sign = CTLineCreateWithAttributedString(NSAttributedString(string: marker, attributes: attributes(font(size: NotePDF.bodySize), color: paleInk)))
                    if startsRight { draw(sign, of: marker, from: right + 4, to: NotePDF.pageWidth - NotePDF.margin, height: height, startsRight: true) }
                    else { draw(sign, of: marker, from: NotePDF.margin + 2, to: left, height: height, startsRight: false) }
                }
                let spare = isCentred ? max(0, (right - left - width(of: line)) / 2) : 0
                draw(line, of: text.string, from: left + spare, to: right - spare, height: height, startsRight: startsRight, tag: tag)
                y += height
            }
        }

        private func broken(_ text: NSAttributedString, width: Double) -> [CTLine] {
            guard text.length > 0 else { return [] }
            let typesetter = CTTypesetterCreateWithAttributedString(text)
            var lines: [CTLine] = [], start = 0
            while start < text.length {
                let count = max(1, CTTypesetterSuggestLineBreak(typesetter, start, width))
                lines.append(CTTypesetterCreateLine(typesetter, CFRange(location: start, length: count)))
                start += count
            }
            return lines
        }

        private func width(of line: CTLine) -> Double { CTLineGetTypographicBounds(line, nil, nil, nil) - CTLineGetTrailingWhitespaceWidth(line) }

        /// Tamil and Hindi letters reach further up and down than Latin ones, and get the room.
        private func height(of line: CTLine, size: Double) -> Double {
            var ascent: CGFloat = 0, descent: CGFloat = 0
            CTLineGetTypographicBounds(line, &ascent, &descent, nil)
            return max(size * 1.42, ascent + descent + 2)
        }

        private func draw(_ line: CTLine, of text: String, from left: Double, to right: Double, height: Double, startsRight: Bool, tag: CGPDFTagType = .paragraph) {
            var ascent: CGFloat = 0, descent: CGFloat = 0
            CTLineGetTypographicBounds(line, &ascent, &descent, nil)
            let x = startsRight ? right - width(of: line) : left
            let baseline = NotePDF.pageHeight - y - (height + ascent - descent) / 2
            context.textMatrix = .identity
            context.textPosition = CGPoint(x: x, y: baseline)
            // Marked as text to read, headings as headings: screen readers go by that.
            CGPDFContextBeginTag(context, tag, [:] as CFDictionary)
            let runs = CTLineGetGlyphRuns(line) as? [CTRun] ?? []
            let range = CTLineGetStringRange(line)
            let isJoined = Self.hasJoinedLetters((text as NSString).substring(with: NSRange(location: range.location, length: range.length)))
            for run in runs {
                if isJoined { writeWithLetters(run, of: text) } else { CTRunDraw(run, context, CFRange()) }
                guard let link = (CTRunGetAttributes(run) as NSDictionary)[Self.linkKey.rawValue] as? String, let url = URL(string: link) else { continue }
                let range = CTRunGetStringRange(run)
                let start = CTLineGetOffsetForStringIndex(line, range.location, nil), end = CTLineGetOffsetForStringIndex(line, range.location + range.length, nil)
                let place = CGRect(x: x + min(start, end), y: baseline - descent, width: abs(end - start), height: ascent + descent)
                context.setFillColor(ink)
                context.fill(CGRect(x: place.minX, y: baseline - 1.6, width: place.width, height: 0.6))
                context.setURL(url as CFURL, for: place)
            }
            CGPDFContextEndTag(context)
        }

        /// In Tamil, Hindi and Urdu one drawn sign can be several letters, or a letter in another place.
        /// The letters go into the PDF beside the signs, for searching, copying and reading aloud.
        private func writeWithLetters(_ run: CTRun, of text: String) {
            let range = CTRunGetStringRange(run)
            let letters = (text as NSString).substring(with: NSRange(location: range.location, length: range.length))
            CGPDFContextBeginTag(context, .span, [CGPDFTagProperty.actualText.rawValue: letters] as CFDictionary)
            CTRunDraw(run, context, CFRange())
            CGPDFContextEndTag(context)
        }

        private static func hasJoinedLetters(_ text: String) -> Bool {
            text.unicodeScalars.contains { (0x0590...0x109F).contains($0.value) || (0x1780...0x17FF).contains($0.value) }
        }

        private func rule(from left: Double, to right: Double, at height: Double) {
            context.setFillColor(hairline)
            context.fill(CGRect(x: left, y: NotePDF.pageHeight - height, width: right - left, height: 0.6))
        }

        // MARK: Type

        private static let fontKey = NSAttributedString.Key(kCTFontAttributeName as String)
        private static let linkKey = NSAttributedString.Key("ThambiLink")

        private func font(size: Double, isBold: Bool = false, isItalic: Bool = false) -> CTFont {
            let font = CTFontCreateUIFontForLanguage(isBold ? .emphasizedSystem : .system, size, nil) ?? CTFontCreateWithName("Helvetica Neue" as CFString, size, nil)
            return isItalic ? CTFontCreateCopyWithSymbolicTraits(font, size, nil, .traitItalic, .traitItalic) ?? font : font
        }

        private func fixedFont(size: Double) -> CTFont { CTFontCreateWithName("Menlo" as CFString, size, nil) }

        private func attributes(_ font: CTFont, color: CGColor? = nil) -> [NSAttributedString.Key: Any] {
            [Self.fontKey: font, NSAttributedString.Key(kCTForegroundColorAttributeName as String): color ?? ink]
        }

        private func styled(_ runs: [NoteBlocks.Run], size: Double = NotePDF.bodySize, isBold: Bool = false, color: CGColor? = nil) -> NSAttributedString {
            let text = NSMutableAttributedString()
            for run in runs {
                var look = attributes(run.isCode ? fixedFont(size: size * 0.9) : font(size: size, isBold: isBold || run.isBold, isItalic: run.isItalic), color: color)
                if let link = run.link { look[Self.linkKey] = link }
                text.append(NSAttributedString(string: run.text, attributes: look))
            }
            return text
        }
    }
}
