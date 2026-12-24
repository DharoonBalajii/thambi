//
//  ScreenMark.swift
//  leanring-buddy
//
//  A mark placed on a real screen, and the rules that place it there: from the screenshot pixels
//  the AI wrote to that screen's own points, whether the page under it is light or dark, and which
//  way an arrow bends. What does not fit (too small, no such screen) is not drawn. A place is
//  never made up.
//
//  Pure, so it is tested on its own. The same rules for Windows are in Core/Pointing/ScreenMapping.cs.
//

import CoreGraphics
import Foundation

/// One mark on one screen. All places are in that screen's own points, from its top-left corner.
nonisolated struct ScreenMark: Identifiable, Equatable, Sendable {
    /// An arrow's two ends, and how it gets from one to the other.
    struct Arrow: Equatable, Sendable {
        var from: CGPoint
        var to: CGPoint
        /// How far the middle bows out, as a part of the length. 0 is straight. Above 0 is to the
        /// left of the way it travels, so an arrow going right bows upward.
        var bend: Double = 0
    }

    let id: UUID
    let kind: SpeechTimedTags.MarkKind
    let label: String
    /// The screen it is on, in global AppKit coordinates.
    let displayFrame: CGRect
    /// The region it marks. An underline has no height and lies at its lower end; a circle's is the
    /// square around it; a number, a tick and a cross have no size; an arrow's holds both its ends.
    var localRect: CGRect
    /// The region as the AI wrote it, kept when `localRect` is moved to fit what is under it.
    let saidRect: CGRect
    var arrow: Arrow?
    /// The region already lies closely around its text or control (`MarkSnapping`), so the shape
    /// adds no more air.
    var fitsExactly = false
    /// The page under it is light, so it is drawn in the deeper colour.
    var isOnLight = true
    /// What was under it when it was placed (`ScreenBrightness.fingerprint`). Empty when not known.
    var fingerprint: [UInt8] = []
    /// Which of the possible places for its label hides the least (`MarkShape.calmestLabelPlace`).
    var labelPlace = 0

    init(kind: SpeechTimedTags.MarkKind, localRect: CGRect, displayFrame: CGRect, label: String = "", arrow: Arrow? = nil, id: UUID = UUID()) {
        self.id = id
        self.kind = kind
        self.label = label
        self.displayFrame = displayFrame
        self.localRect = localRect
        self.arrow = arrow
        saidRect = localRect
    }

    static func == (left: ScreenMark, right: ScreenMark) -> Bool { left.id == right.id }

    /// The region in global AppKit coordinates (origin at the bottom left).
    var globalRect: CGRect {
        CGRect(x: displayFrame.minX + localRect.minX, y: displayFrame.maxY - localRect.maxY, width: localRect.width, height: localRect.height)
    }

    /// True when the voice has come back to a mark that is already there: the same kind on the same
    /// screen, with every edge (or both ends of an arrow) within 12 points.
    func isSamePlace(as other: ScreenMark) -> Bool {
        guard kind == other.kind, displayFrame == other.displayFrame else { return false }
        if let arrow, let otherArrow = other.arrow {
            return MarkPlacing.isNear(arrow.from, otherArrow.from) && MarkPlacing.isNear(arrow.to, otherArrow.to)
        }
        return MarkPlacing.isNear(localRect, other.localRect) || MarkPlacing.isNear(saidRect, other.saidRect)
    }
}

/// One screen as the question saw it.
nonisolated struct MarkScreen: Sendable {
    /// In global AppKit coordinates.
    let displayFrame: CGRect
    /// The size of the picture the AI was sent, the space its numbers are in.
    let pixelSize: CGSize
    let isCursorScreen: Bool
    /// What the picture shows where, when it could be read.
    var layoutMap: ScreenBusynessMap?
}

nonisolated enum MarkPlacing {
    /// A box, band, underline or spotlight narrower than this marks nothing. In points.
    static let smallestWidth = 4.0
    static let shortestArrow = 12.0
    /// Two marks this close are the same mark.
    static let samePlace = 12.0
    /// An arrow shorter than this is always straight.
    static let shortestBentArrow = 120.0
    /// How far the middle of a bent arrow bows out, as a part of its length.
    static let arrowBend = 0.1
    /// An arrow whose way is busier than this crosses something.
    static let crossesSomething = 0.05

    /// The screen a tag names (counted from 1), or the one with the pointer.
    static func screen(_ number: Int?, in screens: [MarkScreen]) -> MarkScreen? {
        if let number, number >= 1, number <= screens.count { return screens[number - 1] }
        return screens.first(where: \.isCursorScreen) ?? screens.first
    }

    /// Where a mark goes, or nil when it cannot be drawn. A place off the picture is moved to its edge.
    static func place(_ tag: SpeechTimedTags.MarkTag, on screens: [MarkScreen]) -> ScreenMark? {
        guard let screen = screen(tag.screenNumber, in: screens), screen.pixelSize.width > 0, screen.pixelSize.height > 0,
              tag.numbers.count == tag.kind.numberCount else { return nil }
        let scaleX = screen.displayFrame.width / screen.pixelSize.width, scaleY = screen.displayFrame.height / screen.pixelSize.height
        func point(_ index: Int) -> CGPoint {
            CGPoint(x: min(max(0, tag.numbers[index]), screen.pixelSize.width) * scaleX,
                    y: min(max(0, tag.numbers[index + 1]), screen.pixelSize.height) * scaleY)
        }
        let first = point(0)
        var rect = CGRect(origin: first, size: .zero)
        var arrow: ScreenMark.Arrow?
        switch tag.kind {
        case .number, .tick, .cross:
            break
        case .circle:
            let radius = min(max(8, tag.numbers[2] * scaleX), 400)
            rect = CGRect(x: first.x - radius, y: first.y - radius, width: radius * 2, height: radius * 2)
        case .box, .highlight, .bracket, .spotlight, .underline, .arrow:
            let second = point(2)
            rect = CGRect(x: min(first.x, second.x), y: min(first.y, second.y), width: abs(second.x - first.x), height: abs(second.y - first.y))
            switch tag.kind {
            case .arrow:
                guard hypot(second.x - first.x, second.y - first.y) >= shortestArrow else { return nil }
                arrow = ScreenMark.Arrow(from: first, to: second, bend: bend(from: first, to: second, layoutMap: screen.layoutMap))
            case .bracket:
                // It stands beside its lines, so its height is what counts.
                guard rect.height >= smallestWidth else { return nil }
            case .spotlight:
                // Dimming the whole screen around nothing would only hide it.
                guard rect.width >= smallestWidth, rect.height >= smallestWidth else { return nil }
            default:
                guard rect.width >= smallestWidth else { return nil }
                // A line: no height, at the lower of the two ends.
                if tag.kind == .underline { rect = CGRect(x: rect.minX, y: rect.maxY, width: rect.width, height: 0) }
            }
        }
        var mark = ScreenMark(kind: tag.kind, localRect: rect, displayFrame: screen.displayFrame, label: tag.label, arrow: arrow)
        if let map = screen.layoutMap {
            if !mark.label.isEmpty { mark.labelPlace = MarkShape(mark).calmestLabelPlace(for: mark.label, on: screen.displayFrame.size, layoutMap: map) }
            if let brightness = map.brightness {
                mark.isOnLight = MarkPalette.isLight(brightnessUnder(mark, in: brightness))
                mark.fingerprint = brightness.fingerprint(of: lookedAt(by: mark))
            }
        }
        return mark
    }

    /// Which way an arrow bends. A short one, or one with a clear way, is straight. One that would
    /// cross something bows out to the calmer side, unless both sides are as busy as the straight way.
    static func bend(from: CGPoint, to: CGPoint, layoutMap: ScreenBusynessMap?) -> Double {
        guard let layoutMap, hypot(to.x - from.x, to.y - from.y) >= shortestBentArrow else { return 0 }
        func busyness(_ bend: Double) -> Double {
            // The two ends lie on the things the arrow connects, so only the way between them counts.
            let arrow = ScreenMark.Arrow(from: from, to: to, bend: bend)
            let way = (3...17).map { MarkShape.point(on: arrow, at: Double($0) / 20) }
            return zip(way, way.dropFirst()).reduce(0) { $0 + Double(layoutMap.busynessAlongSegment(from: $1.0, to: $1.1)) } / Double(way.count - 1)
        }
        let straight = busyness(0), left = busyness(arrowBend), right = busyness(-arrowBend)
        guard straight > crossesSomething, min(left, right) < straight else { return 0 }
        return left <= right ? arrowBend : -arrowBend
    }

    /// The average brightness where the mark's own ink will lie.
    static func brightnessUnder(_ mark: ScreenMark, in brightness: ScreenBrightness) -> Double? {
        mark.kind == .highlight ? brightness.mean(in: mark.localRect) : brightness.mean(along: MarkShape(mark).strokes)
    }

    /// The part of the screen a mark is about, to compare with the same part later: its region with
    /// a little around it, the words above an underline, what an arrow points at.
    static func lookedAt(by mark: ScreenMark) -> CGRect {
        let region: CGRect
        switch mark.kind {
        case .number, .tick, .cross, .arrow:
            let spot = mark.arrow?.to ?? mark.localRect.origin
            region = CGRect(x: spot.x - 100, y: spot.y - 24, width: 200, height: 48)
        case .underline:
            region = CGRect(x: mark.localRect.minX, y: mark.localRect.minY - 24, width: mark.localRect.width, height: 24)
        case .box, .circle, .highlight, .bracket, .spotlight:
            region = mark.localRect
        }
        return region.insetBy(dx: -8, dy: -8)
    }

    static func isNear(_ one: CGPoint, _ other: CGPoint) -> Bool {
        abs(one.x - other.x) <= samePlace && abs(one.y - other.y) <= samePlace
    }

    static func isNear(_ one: CGRect, _ other: CGRect) -> Bool {
        isNear(CGPoint(x: one.minX, y: one.minY), CGPoint(x: other.minX, y: other.minY))
            && isNear(CGPoint(x: one.maxX, y: one.maxY), CGPoint(x: other.maxX, y: other.maxY))
    }
}
