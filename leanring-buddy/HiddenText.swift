//
//  HiddenText.swift
//  leanring-buddy
//
//  Which letters of a PDF page are left out when it is added to the library: those a student could
//  not see on the page, but the AI would read. Tiny letters, letters outside the page, and letters in
//  the colour of what is behind them.
//
//  Only the rule: PDFPageText.swift looks at the page. Core/Library/HiddenText.cs is the same file for
//  Windows, and both are tested with Tests/fixtures/hidden-text/cases.json.
//

import Foundation

nonisolated enum HiddenText {

    /// Letters smaller than this, in points as they stand on the page, can't be read.
    static let smallestSize = 3.0
    /// Below this the text is as light, or as dark, as what is behind it. The faintest grey people really use on white is above it.
    static let leastContrast = 1.15
    /// Red on a grey that is just as dark can still be read. It has to be the same colour too: no part
    /// of it (red, green, blue, from 0 to 255) further away than this.
    static let sameColor = 64.0
    /// A picture over at least this much of the page is the page.
    static let wholePageShare = 0.8

    struct Area: Equatable, Sendable {
        var left, bottom, right, top: Double
    }

    /// Some letters that stand together and look the same.
    struct Run: Equatable, Sendable {
        /// How many, without spaces.
        var letters: Int
        var size: Double
        var area: Area
        /// "#RRGGBB", or nil when it isn't one colour or isn't known. Then it is not judged.
        var color: String?
        var behind: String?
    }

    static func isHidden(_ run: Run, on page: Area) -> Bool {
        if run.size < smallestSize { return true }
        if run.area.right <= page.left || run.area.left >= page.right || run.area.top <= page.bottom || run.area.bottom >= page.top { return true }
        guard let color = run.color, let behind = run.behind else { return false }
        return looksTheSame(color, behind)
    }

    static func looksTheSame(_ color: String, _ behind: String) -> Bool {
        let one = MarkPalette.rgb(color), other = MarkPalette.rgb(behind)
        let distance = max(abs(one.red - other.red), abs(one.green - other.green), abs(one.blue - other.blue))
        return distance <= sameColor && MarkPalette.contrast(color, behind) < leastContrast
    }

    /// The places in `runs` of those to leave out. None when it would be more than half of the
    /// letters: then it is the page that is unusual, and losing its words would be worse.
    static func leftOut(of runs: [Run], on page: Area) -> [Int] {
        let hidden = runs.indices.filter { isHidden(runs[$0], on: page) }
        let gone = hidden.reduce(0) { $0 + runs[$1].letters }
        return gone * 2 > runs.reduce(0) { $0 + $1.letters } ? [] : Array(hidden)
    }

    /// A scanned page carries its words as letters nobody sees, laid over or under the picture of the
    /// page. Nothing is ever left out of one.
    /// - Parameters:
    ///   - pictureShare: How much of the page is covered by pictures, 0 to 1.
    ///   - unseen: How many of the letters are written without being painted, or are covered by the picture.
    static func isScan(pictureShare: Double, unseen: Int, letters: Int) -> Bool {
        pictureShare >= wholePageShare && unseen > 0 && unseen * 2 >= letters
    }
}
