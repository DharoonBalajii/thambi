//
//  MarkPalette.swift
//  leanring-buddy
//
//  The colours and widths of everything drawn over the screen. Yellow is what Thambi marks; cool
//  blue stays Thambi himself; the student's own pen is orange with a white edge.
//
//  A mark lands on any page, so each colour has two values: a deeper one for light places and a
//  brighter one for dark places, chosen from the screenshot already taken for the question. A
//  near-black edge lies under every line, so the line shows wherever it falls. `DS.Colors` takes
//  its highlight colours from here, and the contrast is checked by the tests.
//
//  Core/Marks/MarkPalette.cs is the same file for Windows; its values are in Core/Design/DesignTokens.cs.
//

import Foundation

nonisolated enum MarkPalette {

    /// One colour, for the two kinds of place it can land on.
    struct Pair: Equatable, Sendable {
        /// Deeper, for a white slide or a light page.
        let onLight: String
        /// Brighter, for a dark slide or a dark app.
        let onDark: String

        func value(isOnLight: Bool) -> String { isOnLight ? onLight : onDark }
    }

    static let yellow = Pair(onLight: "#F5B800", onDark: "#FFD60A")
    static let blue = Pair(onLight: "#2A9BF2", onDark: "#7CCBFF")
    static let pink = Pair(onLight: "#F0559E", onDark: "#FFA3D1")
    static let green = Pair(onLight: "#1FA958", onDark: "#6EE7A0")
    /// Right and wrong. Status colours, the same whatever colour the student chose.
    static let tick = Pair(onLight: "#1FA35A", onDark: "#5BDD8E")
    static let cross = Pair(onLight: "#F0483E", onDark: "#FF9A91")

    /// Near-black: under every line, and the words on a mark.
    static let edge = "#1A1400"
    static let edgeOpacity = 0.65
    /// The student's own pen over the screen.
    static let pen = "#F26B1D"
    static let penEdge = "#FFFFFF"
    /// How dark the rest of the screen goes around a spotlight.
    static let spotlightDim = 0.45

    static func pair(for color: MarkColor) -> Pair {
        switch color {
        case .yellow: return yellow
        case .blue: return blue
        case .pink: return pink
        case .green: return green
        }
    }

    // MARK: - Light or dark places

    /// From this average brightness (0 black, 1 white) a place counts as light. Above the middle on
    /// purpose: over mid-grey, in a photo for example, the brighter value shows better.
    static let lightFrom = 0.6

    /// Which value to use for what lies under a mark. With no picture to look at, the deeper one:
    /// most pages are light.
    static func isLight(_ brightness: Double?) -> Bool {
        brightness.map { $0 >= lightFrom } ?? true
    }

    // MARK: - What a mark is drawn with

    /// The colours and widths of one kind of mark, before it moves (`MarkInk.at` adds the movement).
    static func ink(for kind: SpeechTimedTags.MarkKind, options: MarkOptions, isOnLight: Bool, increaseContrast: Bool = false) -> MarkInk {
        let colors: Pair
        switch kind {
        case .tick: colors = tick
        case .cross: colors = cross
        default: colors = pair(for: options.color)
        }
        // Points at the normal thickness: the line, and the dark edge under it.
        let line: Double, under: Double
        switch kind {
        case .box, .underline, .circle, .arrow, .bracket, .tick, .cross: (line, under) = (4, 7)
        case .number: (line, under) = (3, 6)
        case .spotlight: (line, under) = (2, 4)
        case .highlight: (line, under) = (0, 1.5)
        }
        let fill: Double
        switch kind {
        case .highlight: fill = isOnLight ? 0.38 : 0.45
        case .number: fill = 1
        default: fill = 0
        }
        let factor = options.line.factor * (increaseContrast ? 1.5 : 1)
        return MarkInk(
            color: colors.value(isOnLight: isOnLight),
            lineWidth: line * factor,
            edgeWidth: under * factor,
            edgeOpacity: increaseContrast ? 1 : edgeOpacity,
            fillOpacity: fill,
            dimOpacity: kind == .spotlight ? spotlightDim : 0,
            penTipWidth: max(line, kind == .highlight ? 4 : 0) * factor + MarkMotion.penTipExtra
        )
    }

    // MARK: - Contrast (WCAG 2)

    /// "#RRGGBB" as three numbers from 0 to 255. Anything else is black.
    static func rgb(_ hex: String) -> (red: Double, green: Double, blue: Double) {
        let digits = hex.hasPrefix("#") ? hex.dropFirst() : hex[...]
        guard digits.count == 6, let value = UInt32(digits, radix: 16) else { return (0, 0, 0) }
        return (Double(value >> 16 & 0xFF), Double(value >> 8 & 0xFF), Double(value & 0xFF))
    }

    static func hex(red: Double, green: Double, blue: Double) -> String {
        "#" + [red, green, blue].map { String(format: "%02X", Int(min(max($0, 0), 255).rounded())) }.joined()
    }

    static func luminance(_ color: String) -> Double {
        func linear(_ channel: Double) -> Double {
            let part = channel / 255
            return part <= 0.03928 ? part / 12.92 : pow((part + 0.055) / 1.055, 2.4)
        }
        let (red, green, blue) = rgb(color)
        return 0.2126 * linear(red) + 0.7152 * linear(green) + 0.0722 * linear(blue)
    }

    /// 1 (the same) to 21 (black on white).
    static func contrast(_ first: String, _ second: String) -> Double {
        let one = luminance(first), other = luminance(second)
        return (max(one, other) + 0.05) / (min(one, other) + 0.05)
    }

    /// `over` laid on `under` at an opacity, or a colour moved part of the way to another.
    static func mixed(_ under: String, with over: String, amount: Double) -> String {
        let from = rgb(under), to = rgb(over), part = MarkMotion.fraction(amount)
        return hex(red: from.red + (to.red - from.red) * part,
                   green: from.green + (to.green - from.green) * part,
                   blue: from.blue + (to.blue - from.blue) * part)
    }
}

/// What one mark is drawn with: a line of `color` over a wider near-black edge, and for some kinds
/// a fill or a dimmed screen. Widths are in points. Words on it are always `MarkPalette.edge`.
nonisolated struct MarkInk: Equatable, Sendable {
    var color: String
    /// 0 for the marker-pen band, which has only its fill and a thin edge line along the bottom.
    var lineWidth: Double
    var edgeWidth: Double
    var edgeOpacity: Double
    /// The band's see-through colour, or the badge's solid one. 0 when nothing is filled.
    var fillOpacity: Double
    /// Black over the rest of the screen, around a spotlight.
    var dimOpacity: Double
    /// Across the dot that leads the line while it is drawn.
    var penTipWidth: Double

    /// The same ink at one moment of the mark's life: thicker and brighter during a pulse, and a
    /// spotlight's dim arriving with its line. The mark's own opacity is left to whoever draws it.
    func at(_ frame: MarkFrame) -> MarkInk {
        var ink = self
        ink.color = frame.brightness > 0 ? MarkPalette.mixed(color, with: "#FFFFFF", amount: frame.brightness) : color
        ink.lineWidth = lineWidth * frame.lineScale
        ink.edgeWidth = edgeWidth * frame.lineScale
        ink.fillOpacity = min(1, fillOpacity * (1 + frame.brightness))
        ink.dimOpacity = dimOpacity * frame.drawn
        return ink
    }
}
