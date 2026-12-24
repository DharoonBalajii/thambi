//
//  SketchShapes.swift
//  leanring-buddy
//
//  What the student drew with the mouse while talking: a rough loop becomes a clean circle, a
//  rough rectangle a clean box, and with Shift held the stroke is a straight line. Anything else
//  stays exactly as it was drawn.
//
//  Pure, and only about the form of a stroke, so it works in points and in pixels alike.
//  Core/Sketch/SketchShapes.cs is the same file for Windows, tested with the same strokes.
//

import CoreGraphics
import Foundation

nonisolated enum SketchShapes {
    enum Form: Equatable, Sendable { case circle, box, asDrawn }

    /// A stroke is closed when its ends are this near each other, as a part of its size.
    static let closedWithin = 0.2
    /// A side of a box may lean this many degrees.
    static let leaning = 20.0
    /// Most of a box's outline runs level or upright. Of a circle it is less than half.
    static let boxShare = 0.5
    /// How far the outline may stray from the clean shape on average, as a part of half its size.
    static let straying = 0.16
    /// A line held with Shift that leans less than this is made level or upright.
    static let levelling = 5.0

    static func form(of points: [CGPoint]) -> Form {
        let bounds = ScreenSketchRules.boundingRect(of: points)
        let size = max(bounds.width, bounds.height), narrow = min(bounds.width, bounds.height)
        // Going back and forth along a line of text is not a loop around it.
        guard points.count >= 4, narrow >= 12, narrow >= size * 0.04, isClosed(points, size: size) else { return .asDrawn }
        // Stretched to a square, so a flat loop around a line of text is judged like a round one.
        let outline = evenly(points.map { CGPoint(x: ($0.x - bounds.midX) / bounds.width * 2, y: ($0.y - bounds.midY) / bounds.height * 2) })

        // Over a longer piece at a time, so the tremble of a hand does not count as a direction.
        let piece = 6
        guard outline.count > piece else { return .asDrawn }
        var straight = 0.0, all = 0.0
        for index in piece..<outline.count {
            let dx = outline[index].x - outline[index - piece].x, dy = outline[index].y - outline[index - piece].y
            let step = hypot(dx, dy)
            all += step
            if min(abs(dx), abs(dy)) <= step * sin(leaning * .pi / 180) { straight += step }
        }
        let fromBox = outline.reduce(0) { $0 + abs(max(abs($1.x), abs($1.y)) - 1) } / Double(outline.count)
        let fromCircle = outline.reduce(0) { $0 + abs(hypot($1.x, $1.y) - 1) } / Double(outline.count)
        if fromBox < fromCircle { return fromBox <= straying && straight >= all * boxShare ? .box : .asDrawn }
        return fromCircle <= straying ? .circle : .asDrawn
    }

    /// The stroke redrawn cleanly, or unchanged when it is no shape we know.
    static func cleaned(_ points: [CGPoint]) -> [CGPoint] {
        let bounds = ScreenSketchRules.boundingRect(of: points)
        switch form(of: points) {
        case .asDrawn:
            return points
        case .box:
            return [CGPoint(x: bounds.minX, y: bounds.minY), CGPoint(x: bounds.maxX, y: bounds.minY),
                    CGPoint(x: bounds.maxX, y: bounds.maxY), CGPoint(x: bounds.minX, y: bounds.maxY), CGPoint(x: bounds.minX, y: bounds.minY)]
        case .circle:
            return (0...72).map { step in
                let angle = Double(step) * 5 * .pi / 180
                return CGPoint(x: bounds.midX + bounds.width / 2 * sin(angle), y: bounds.midY + bounds.height / 2 * cos(angle))
            }
        }
    }

    /// A straight line from the first point to the last, exactly level or upright when it nearly is.
    static func straightened(_ points: [CGPoint]) -> [CGPoint] {
        guard let first = points.first, var last = points.last, points.count > 1 else { return points }
        let dx = abs(last.x - first.x), dy = abs(last.y - first.y), slope = tan(levelling * .pi / 180)
        if dy <= dx * slope { last.y = first.y } else if dx <= dy * slope { last.x = first.x }
        return [first, last]
    }

    /// The ends meet, or the pen ran on a little past its start.
    private static func isClosed(_ points: [CGPoint], size: Double) -> Bool {
        let first = points[0], last = points[points.count - 1], part = max(1, points.count / 5)
        func gap(_ one: CGPoint, _ other: CGPoint) -> Double { hypot(one.x - other.x, one.y - other.y) }
        guard ScreenSketchRules.length(of: points) >= size * 1.8 else { return false }
        return gap(first, last) <= size * closedWithin
            || points.prefix(part).contains { gap($0, last) <= size * closedWithin / 2 }
            || points.suffix(part).contains { gap($0, first) <= size * closedWithin / 2 }
    }

    /// The same line as 64 points at equal distances: a slow hand leaves many points close together.
    private static func evenly(_ points: [CGPoint]) -> [CGPoint] {
        let count = 64, step = ScreenSketchRules.length(of: points) / Double(count - 1)
        guard step > 0 else { return points }
        var result = [points[0]], travelled = 0.0
        for (from, to) in zip(points, points.dropFirst()) {
            let long = hypot(to.x - from.x, to.y - from.y)
            while result.count < count - 1, long > 0, travelled + long >= step * Double(result.count) {
                let part = (step * Double(result.count) - travelled) / long
                result.append(CGPoint(x: from.x + (to.x - from.x) * part, y: from.y + (to.y - from.y) * part))
            }
            travelled += long
        }
        return result + [points[points.count - 1]]
    }
}
