//
//  PDFPageText.swift
//  leanring-buddy
//
//  The text of a PDF page as a student sees it: without letters that are hidden on it
//  (HiddenText.swift has the rule). The page is drawn small, off the screen, to see what is behind
//  each word.
//

import AppKit
import PDFKit

nonisolated enum PDFPageText {

    /// The page's text, and whether something was left out of it.
    static func read(_ page: PDFPage) -> (text: String, leftOut: Bool) {
        let whole = page.string ?? ""
        // The colours and sizes belong to the same letters only when both texts are the same.
        guard !whole.isEmpty, let styled = page.attributedString, styled.string == whole else { return (whole, false) }
        let visible = page.bounds(for: .cropBox)
        guard visible.width > 0, visible.height > 0 else { return (whole, false) }

        let words = words(of: styled)
        let picture = page.pageRef.flatMap { PagePicture(of: $0, visible: visible) }
        let runs = words.map { run(for: $0, on: page, picture: picture) }
        let hidden = HiddenText.leftOut(of: runs, on: HiddenText.Area(visible))
        guard !hidden.isEmpty, page.pageRef.map({ PagePaint(of: $0, visible: visible).isScan }) != true else { return (whole, false) }

        let text = NSMutableString(string: whole)
        for index in hidden.reversed() { text.replaceCharacters(in: words[index].range, with: "") }
        return (text as String, true)
    }

    // MARK: Words

    private struct Word {
        var range: NSRange
        var size: Double
        var color: NSColor?
    }

    /// The words, cut where the font or the colour changes inside one.
    private static func words(of styled: NSAttributedString) -> [Word] {
        let text = styled.string as NSString
        var words: [Word] = []
        styled.enumerateAttributes(in: NSRange(location: 0, length: styled.length)) { attributes, range, _ in
            let size = Double((attributes[.font] as? NSFont)?.pointSize ?? .infinity)
            let color = attributes[.foregroundColor] as? NSColor
            var start: Int?
            for place in range.location...(range.location + range.length) {
                let isLetter = place < range.location + range.length && !isSpace(text.character(at: place))
                if isLetter, start == nil { start = place }
                if !isLetter, let first = start {
                    words.append(Word(range: NSRange(location: first, length: place - first), size: size, color: color))
                    start = nil
                }
            }
        }
        return words
    }

    private static func isSpace(_ unit: unichar) -> Bool {
        Unicode.Scalar(unit).map { CharacterSet.whitespacesAndNewlines.contains($0) } ?? false
    }

    private static func run(for word: Word, on page: PDFPage, picture: PagePicture?) -> HiddenText.Run {
        let place = page.selection(for: word.range)?.bounds(for: page) ?? .null
        // Without a place there is only its size to judge.
        guard !place.isNull, !place.isInfinite, !place.isEmpty else {
            return HiddenText.Run(letters: word.range.length, size: word.size, area: HiddenText.Area(page.bounds(for: .cropBox)))
        }
        return HiddenText.Run(letters: word.range.length, size: word.size, area: HiddenText.Area(place),
                              color: word.color.flatMap(hex), behind: picture?.average(in: place))
    }

    /// Nil for a pattern, and for a colour that lets what is behind it through.
    private static func hex(_ color: NSColor) -> String? {
        guard let plain = color.usingColorSpace(.sRGB), plain.alphaComponent > 0.99 else { return nil }
        return MarkPalette.hex(red: plain.redComponent * 255, green: plain.greenComponent * 255, blue: plain.blueComponent * 255)
    }
}

nonisolated private extension HiddenText.Area {
    init(_ rect: CGRect) {
        self.init(left: rect.minX, bottom: rect.minY, right: rect.maxX, top: rect.maxY)
    }
}

// MARK: - What the page looks like

/// The page, drawn about 200 dots wide on white paper.
nonisolated private struct PagePicture {
    private static let width = 200
    private static let mostRows = 2_000

    private let dots: [UInt8]
    private let columns: Int
    private let rows: Int
    private let visible: CGRect
    private let scale: CGFloat

    init?(of page: CGPDFPage, visible: CGRect) {
        let scale = min(CGFloat(Self.width) / visible.width, CGFloat(Self.mostRows) / visible.height)
        let columns = max(1, Int((visible.width * scale).rounded())), rows = max(1, Int((visible.height * scale).rounded()))
        var dots = [UInt8](repeating: 255, count: columns * rows * 4)
        let isDrawn = dots.withUnsafeMutableBytes { bytes -> Bool in
            guard let space = CGColorSpace(name: CGColorSpace.sRGB),
                  let context = CGContext(data: bytes.baseAddress, width: columns, height: rows, bitsPerComponent: 8, bytesPerRow: columns * 4,
                                          space: space, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return false }
            context.scaleBy(x: scale, y: scale)
            context.translateBy(x: -visible.minX, y: -visible.minY)
            context.drawPDFPage(page)
            return true
        }
        guard isDrawn else { return nil }
        (self.dots, self.columns, self.rows, self.visible, self.scale) = (dots, columns, rows, visible, scale)
    }

    /// The colour that is left when everything in this place runs together. Nil outside the page.
    func average(in place: CGRect) -> String? {
        let shown = place.intersection(visible)
        guard !shown.isNull else { return nil }
        let left = min(columns - 1, Int((shown.minX - visible.minX) * scale)), right = min(columns - 1, Int((shown.maxX - visible.minX) * scale))
        // The first row in memory is the top of the page.
        let top = min(rows - 1, Int((visible.maxY - shown.maxY) * scale)), bottom = min(rows - 1, Int((visible.maxY - shown.minY) * scale))
        var red = 0, green = 0, blue = 0
        for row in top...bottom {
            for column in left...right {
                let dot = (row * columns + column) * 4
                red += Int(dots[dot]); green += Int(dots[dot + 1]); blue += Int(dots[dot + 2])
            }
        }
        let count = Double((bottom - top + 1) * (right - left + 1))
        return MarkPalette.hex(red: Double(red) / count, green: Double(green) / count, blue: Double(blue) / count)
    }
}

// MARK: - How the page is painted

/// Goes through the page's painting steps once, to tell a scanned page from any other: how much of it
/// is covered by pictures, and how many letters are written without being painted or lie under one.
nonisolated private final class PagePaint {
    private struct State {
        var matrix = CGAffineTransform.identity
        /// The text rendering mode. 3 and 7 paint nothing.
        var mode = 0
    }

    private let visible: CGRect
    private var state = State()
    private var saved: [State] = []
    private var depth = 0
    private var letters = 0
    private var unseen = 0
    private var pictureArea: CGFloat = 0
    /// Pictures painted since the last letter: together they may lie over all letters before them.
    private var areaSinceLetters: CGFloat = 0

    var isScan: Bool {
        HiddenText.isScan(pictureShare: Double(min(1, pictureArea / (visible.width * visible.height))), unseen: unseen, letters: letters)
    }

    init(of page: CGPDFPage, visible: CGRect) {
        self.visible = visible
        scan(CGPDFContentStreamCreateWithPage(page))
    }

    private static func painter(_ info: UnsafeMutableRawPointer?) -> PagePaint? {
        info.map { Unmanaged<PagePaint>.fromOpaque($0).takeUnretainedValue() }
    }

    private static let table: CGPDFOperatorTableRef? = {
        guard let table = CGPDFOperatorTableCreate() else { return nil }
        CGPDFOperatorTableSetCallback(table, "q") { _, info in
            guard let painter = PagePaint.painter(info), painter.saved.count < 512 else { return }
            painter.saved.append(painter.state)
        }
        CGPDFOperatorTableSetCallback(table, "Q") { _, info in
            guard let painter = PagePaint.painter(info), let last = painter.saved.popLast() else { return }
            painter.state = last
        }
        CGPDFOperatorTableSetCallback(table, "cm") { scanner, info in
            var values = [CGPDFReal](repeating: 0, count: 6)
            for index in (0..<6).reversed() { guard CGPDFScannerPopNumber(scanner, &values[index]) else { return } }
            guard let painter = PagePaint.painter(info) else { return }
            painter.state.matrix = CGAffineTransform(a: values[0], b: values[1], c: values[2], d: values[3], tx: values[4], ty: values[5]).concatenating(painter.state.matrix)
        }
        CGPDFOperatorTableSetCallback(table, "Tr") { scanner, info in
            var mode: CGPDFInteger = 0
            if CGPDFScannerPopInteger(scanner, &mode) { PagePaint.painter(info)?.state.mode = mode }
        }
        for name in ["Tj", "'", "\""] {
            CGPDFOperatorTableSetCallback(table, name) { scanner, info in
                var text: CGPDFStringRef?
                if CGPDFScannerPopString(scanner, &text), let text { PagePaint.painter(info)?.write(CGPDFStringGetLength(text)) }
            }
        }
        CGPDFOperatorTableSetCallback(table, "TJ") { scanner, info in
            var parts: CGPDFArrayRef?
            guard CGPDFScannerPopArray(scanner, &parts), let parts else { return }
            var length = 0
            for index in 0..<CGPDFArrayGetCount(parts) {
                var text: CGPDFStringRef?
                if CGPDFArrayGetString(parts, index, &text), let text { length += CGPDFStringGetLength(text) }
            }
            PagePaint.painter(info)?.write(length)
        }
        // A picture in the page's own steps.
        CGPDFOperatorTableSetCallback(table, "EI") { _, info in PagePaint.painter(info)?.paintPicture() }
        CGPDFOperatorTableSetCallback(table, "Do") { scanner, info in
            var name: UnsafePointer<CChar>?
            guard CGPDFScannerPopName(scanner, &name), let name else { return }
            PagePaint.painter(info)?.paintObject(named: name, from: CGPDFScannerGetContentStream(scanner))
        }
        return table
    }()

    private func scan(_ stream: CGPDFContentStreamRef) {
        guard let table = Self.table else { return }
        let scanner = CGPDFScannerCreate(stream, table, Unmanaged.passUnretained(self).toOpaque())
        CGPDFScannerScan(scanner)
        CGPDFScannerRelease(scanner)
        CGPDFContentStreamRelease(stream)
    }

    private func write(_ count: Int) {
        letters += count
        if state.mode == 3 || state.mode == 7 { unseen += count }
        areaSinceLetters = 0
    }

    /// A picture fills the square from 0 to 1, wherever that lies now.
    private func paintPicture() {
        let place = CGRect(x: 0, y: 0, width: 1, height: 1).applying(state.matrix).intersection(visible)
        guard !place.isNull else { return }
        pictureArea += place.width * place.height
        areaSinceLetters += place.width * place.height
        if areaSinceLetters >= HiddenText.wholePageShare * visible.width * visible.height { unseen = letters }
    }

    /// A picture, or a group of steps with a name of its own.
    private func paintObject(named name: UnsafePointer<CChar>, from parent: CGPDFContentStreamRef) {
        var stream: CGPDFStreamRef?, kind: UnsafePointer<CChar>?
        guard let object = CGPDFContentStreamGetResource(parent, "XObject", name), CGPDFObjectGetValue(object, .stream, &stream), let stream,
              let about = CGPDFStreamGetDictionary(stream), CGPDFDictionaryGetName(about, "Subtype", &kind), let kind else { return }
        if strcmp(kind, "Image") == 0 { return paintPicture() }
        guard strcmp(kind, "Form") == 0, depth < 8 else { return }

        let before = (state, saved)
        depth += 1
        saved = []
        var matrix: CGPDFArrayRef?
        if CGPDFDictionaryGetArray(about, "Matrix", &matrix), let matrix {
            var values = [CGPDFReal](repeating: 0, count: 6)
            if (0..<6).allSatisfy({ CGPDFArrayGetNumber(matrix, $0, &values[$0]) }) {
                state.matrix = CGAffineTransform(a: values[0], b: values[1], c: values[2], d: values[3], tx: values[4], ty: values[5]).concatenating(state.matrix)
            }
        }
        var resources: CGPDFDictionaryRef?
        if CGPDFDictionaryGetDictionary(about, "Resources", &resources), let resources {
            scan(CGPDFContentStreamCreateWithStream(stream, resources, parent))
        }
        depth -= 1
        (state, saved) = before
    }
}
