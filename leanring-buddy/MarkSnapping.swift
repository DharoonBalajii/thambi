//
//  MarkSnapping.swift
//  leanring-buddy
//
//  Marks that fit what they mark. The AI's boxes are often a little off, so a box, a band or an
//  underline is moved onto the text line or control that is really there, when exactly one fits.
//  The candidates come from what is already at hand: names from accessibility, or text lines read
//  on this device from the screenshot that was taken anyway.
//
//  Pure, so it is tested on its own. Core/Marks/MarkSnapping.cs is the same file for Windows.
//

import CoreGraphics
import Foundation

nonisolated enum MarkSnapping {
    /// The two must share at least this much of the smaller one.
    static let smallestOverlap = 0.6
    /// The candidate must be between half and twice the size of the mark.
    static let smallestSize = 0.5
    static let largestSize = 2.0
    /// Air left around the candidate, in points.
    static let air = 3.0
    /// Reading the text lines may take this long. After that the mark is drawn where the AI said.
    static let timeLimit = 0.4
    /// Candidates this close are the same thing, found in two ways.
    static let sameThing = 4.0

    static func canSnap(_ kind: SpeechTimedTags.MarkKind) -> Bool {
        kind == .box || kind == .highlight || kind == .underline
    }

    /// The mark moved onto the one candidate that fits, or unchanged. Never a place that is not a
    /// candidate: with none, or with two to choose from, the AI's own place is kept.
    static func snapped(_ mark: ScreenMark, to candidates: [CGRect]) -> ScreenMark {
        guard canSnap(mark.kind), !mark.fitsExactly else { return mark }
        var fitting: [CGRect] = []
        for candidate in candidates where fits(candidate, mark: mark) && !fitting.contains(where: { isSameThing($0, candidate) }) {
            fitting.append(candidate)
        }
        guard fitting.count == 1 else { return mark }
        var moved = mark
        let place = fitting[0].insetBy(dx: -air, dy: -air)
        moved.localRect = mark.kind == .underline ? CGRect(x: place.minX, y: place.maxY, width: place.width, height: 0) : place
        moved.fitsExactly = true
        return moved
    }

    private static func fits(_ candidate: CGRect, mark: ScreenMark) -> Bool {
        let region = mark.localRect
        guard candidate.width > 0, candidate.height > 0 else { return false }
        let across = min(candidate.maxX, region.maxX) - max(candidate.minX, region.minX)
        if mark.kind == .underline {
            // A line has no area: it belongs to the text it runs under, from the middle of the
            // letters to half a line below them, and only its width can be compared.
            guard region.width > 0, region.minY >= candidate.midY, region.minY <= candidate.maxY + candidate.height / 2 else { return false }
            return across >= smallestOverlap * min(candidate.width, region.width) && isAboutAsLarge(candidate.width, region.width)
        }
        let down = min(candidate.maxY, region.maxY) - max(candidate.minY, region.minY)
        guard region.width > 0, region.height > 0, across > 0, down > 0 else { return false }
        let area = candidate.width * candidate.height, marked = region.width * region.height
        return across * down >= smallestOverlap * min(area, marked) && isAboutAsLarge(area, marked)
    }

    private static func isAboutAsLarge(_ candidate: Double, _ marked: Double) -> Bool {
        candidate >= smallestSize * marked && candidate <= largestSize * marked
    }

    private static func isSameThing(_ one: CGRect, _ other: CGRect) -> Bool {
        abs(one.minX - other.minX) <= sameThing && abs(one.minY - other.minY) <= sameThing
            && abs(one.maxX - other.maxX) <= sameThing && abs(one.maxY - other.maxY) <= sameThing
    }
}
