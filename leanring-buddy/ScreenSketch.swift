//
//  ScreenSketch.swift
//  leanring-buddy
//
//  Draw while talking: while the talk keys are held, the student can drag the mouse to circle,
//  underline or scribble over what they mean. The strokes are drawn into that screen's screenshot
//  in orange with a white edge (the student's pen; Thambi's own marks are yellow) and the question
//  says where they are, so "what is this?" means the part they circled. Two or more are numbered.
//
//  The rules here are pure (Foundation and Core Graphics, no UI) so they can be unit-tested.
//  Nothing is stored: strokes live in memory until the answer has been spoken.
//

import CoreGraphics
import CoreText
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// One stroke the student drew, in global AppKit coordinates (origin at the bottom left of the main screen).
nonisolated struct StudentSketch: Identifiable, Equatable {
    let id = UUID()
    let points: [CGPoint]
    let displayFrame: CGRect
    let drawnAt: Date
    /// Its place in the question, from 1, when the student made two or more marks.
    var number: Int?

    init(points: [CGPoint], displayFrame: CGRect, drawnAt: Date = Date()) {
        self.points = points
        self.displayFrame = displayFrame
        self.drawnAt = drawnAt
    }

    static func == (left: StudentSketch, right: StudentSketch) -> Bool { left.id == right.id }
}

nonisolated enum ScreenSketchRules {
    /// Strokes older than this belong to an earlier question and are not sent.
    static let freshFor: TimeInterval = 120
    /// A stroke shorter than this (in points) was a click, not a mark.
    static let shortestStroke: CGFloat = 12
    /// At most this many points per stroke are kept.
    static let mostPoints = 300

    /// Drops points that add nothing to the shape (Ramer-Douglas-Peucker), then thins evenly if
    /// still too many. The first and last points are always kept.
    static func simplified(_ points: [CGPoint], tolerance: CGFloat = 1.5) -> [CGPoint] {
        guard points.count > 2 else { return points }
        var keep = [Bool](repeating: false, count: points.count)
        keep[0] = true
        keep[points.count - 1] = true
        var stack = [(0, points.count - 1)]
        while let (start, end) = stack.popLast() {
            guard end > start + 1 else { continue }
            var farthest = start
            var farthestDistance: CGFloat = 0
            for index in (start + 1)..<end {
                let distance = distanceFromLine(points[index], points[start], points[end])
                if distance > farthestDistance { farthestDistance = distance; farthest = index }
            }
            if farthestDistance > tolerance {
                keep[farthest] = true
                stack.append((start, farthest))
                stack.append((farthest, end))
            }
        }
        var result = zip(points, keep).filter { $0.1 }.map { $0.0 }
        if result.count > mostPoints {
            let step = Double(result.count - 1) / Double(mostPoints - 1)
            result = (0..<mostPoints).map { result[Int((Double($0) * step).rounded())] }
        }
        return result
    }

    private static func distanceFromLine(_ point: CGPoint, _ lineStart: CGPoint, _ lineEnd: CGPoint) -> CGFloat {
        let dx = lineEnd.x - lineStart.x, dy = lineEnd.y - lineStart.y
        let length = (dx * dx + dy * dy).squareRoot()
        guard length > 0 else { return hypot(point.x - lineStart.x, point.y - lineStart.y) }
        return abs(dy * point.x - dx * point.y + lineEnd.x * lineStart.y - lineEnd.y * lineStart.x) / length
    }

    static func length(of points: [CGPoint]) -> CGFloat {
        zip(points, points.dropFirst()).reduce(0) { $0 + hypot($1.1.x - $1.0.x, $1.1.y - $1.0.y) }
    }

    /// True when the stroke is worth keeping: long enough to be a mark, not a click.
    static func isMark(_ points: [CGPoint]) -> Bool {
        points.count >= 3 && length(of: points) >= shortestStroke
    }

    /// A stroke as it is kept: straight when Shift was held, a clean circle or box when it is
    /// roughly one, otherwise as it was drawn with needless points dropped. Nil for a click.
    static func finished(_ points: [CGPoint], isStraight: Bool = false) -> [CGPoint]? {
        guard isMark(points) else { return nil }
        guard isStraight else { return SketchShapes.cleaned(simplified(points)) }
        let line = SketchShapes.straightened(points)
        return length(of: line) >= shortestStroke ? line : nil
    }

    /// The strokes of this question in the order they were drawn, numbered when there are two or more.
    static func numbered(_ sketches: [StudentSketch], now: Date = Date()) -> [StudentSketch] {
        let fresh = sketches.filter { now.timeIntervalSince($0.drawnAt) <= freshFor }
        return fresh.enumerated().map { index, sketch in
            var sketch = sketch
            sketch.number = fresh.count > 1 ? index + 1 : nil
            return sketch
        }
    }

    /// A loop (circle, lasso) when the ends meet again; otherwise a line (underline, arrow, scribble).
    static func isLoop(_ points: [CGPoint]) -> Bool {
        guard points.count >= 4, let first = points.first, let last = points.last else { return false }
        let bounds = boundingRect(of: points)
        let diagonal = hypot(bounds.width, bounds.height)
        guard diagonal >= 20 else { return false }
        return hypot(last.x - first.x, last.y - first.y) <= max(30, diagonal * 0.3) && length(of: points) >= diagonal * 1.5
    }

    static func boundingRect(of points: [CGPoint]) -> CGRect {
        guard let first = points.first else { return .zero }
        var minX = first.x, maxX = first.x, minY = first.y, maxY = first.y
        for point in points {
            minX = min(minX, point.x); maxX = max(maxX, point.x)
            minY = min(minY, point.y); maxY = max(maxY, point.y)
        }
        return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
    }

    /// A global point as a pixel in that screen's screenshot (origin at the top left).
    static func pixelPoint(_ point: CGPoint, displayFrame: CGRect, pixelSize: CGSize) -> CGPoint {
        guard displayFrame.width > 0, displayFrame.height > 0 else { return .zero }
        let x = (point.x - displayFrame.minX) / displayFrame.width * pixelSize.width
        let y = (displayFrame.maxY - point.y) / displayFrame.height * pixelSize.height
        return CGPoint(x: min(max(x, 0), pixelSize.width), y: min(max(y, 0), pixelSize.height))
    }

    static func pixelRect(of points: [CGPoint], displayFrame: CGRect, pixelSize: CGSize) -> CGRect {
        boundingRect(of: points.map { pixelPoint($0, displayFrame: displayFrame, pixelSize: pixelSize) })
    }

    /// The strokes that belong to a screen and to this question.
    static func sketches(_ sketches: [StudentSketch], on displayFrame: CGRect, now: Date = Date()) -> [StudentSketch] {
        sketches.filter { $0.displayFrame == displayFrame && now.timeIntervalSince($0.drawnAt) <= freshFor }
    }

    /// What the AI is told about the strokes, or nil when there are none. `screens` are the
    /// screenshots in the order they are sent, so "screen 2" matches the second image.
    static func promptNote(sketches: [StudentSketch], screens: [(displayFrame: CGRect, pixelSize: CGSize)], now: Date = Date()) -> String? {
        var lines: [String] = []
        for (index, screen) in screens.enumerated() {
            for sketch in Self.sketches(sketches, on: screen.displayFrame, now: now) {
                let rect = pixelRect(of: sketch.points, displayFrame: screen.displayFrame, pixelSize: screen.pixelSize).integral
                let place = "from (\(Int(rect.minX)),\(Int(rect.minY))) to (\(Int(rect.maxX)),\(Int(rect.maxY))) in screenshot pixels"
                let shape = isLoop(sketch.points) ? "a loop around the area" : "a line over the area"
                lines.append("- " + (sketch.number.map { "mark \($0), " } ?? "") + "screen \(index + 1): \(shape) \(place)")
            }
        }
        guard !lines.isEmpty else { return nil }
        let count = lines.count == 1 ? "one mark" : "\(lines.count) marks"
        let shown = lines.count == 1 ? "the orange line" : "the numbered orange lines"
        return """


        (while asking, the user drew \(count) on the screen with the mouse, shown as \(shown) in the screenshot:
        \(lines.joined(separator: "\n"))
        "this", "here" and "that" mean what they marked. answer about it first, and point at it if pointing helps. \(shown) \(lines.count == 1 ? "is" : "are") theirs, not part of the page.)
        """
    }

    /// The screenshot with the strokes drawn on it in orange over a white edge, so they show on any
    /// page, each with its number when it has one.
    /// Returns nil if the image cannot be read; the caller then sends the screenshot as it was.
    static func drawing(_ sketches: [StudentSketch], ontoJPEG data: Data, displayFrame: CGRect, quality: CGFloat = 0.8) -> Data? {
        guard !sketches.isEmpty,
              let source = CGImageSourceCreateWithData(data as CFData, nil),
              let image = CGImageSourceCreateImageAtIndex(source, 0, nil) else { return nil }
        let width = image.width, height = image.height
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        let pixelSize = CGSize(width: width, height: height)
        let lineWidth = max(4, CGFloat(width) / 300)
        let pen = color(MarkPalette.pen), edge = color(MarkPalette.penEdge)
        context.setLineCap(.round)
        context.setLineJoin(.round)
        for sketch in sketches where sketch.points.count >= 2 {
            // Core Graphics counts y from the bottom, the screenshot's pixels from the top.
            let points = sketch.points.map { point -> CGPoint in
                let pixel = pixelPoint(point, displayFrame: displayFrame, pixelSize: pixelSize)
                return CGPoint(x: pixel.x, y: CGFloat(height) - pixel.y)
            }
            for (color, widthFactor) in [(edge, 2.0), (pen, 1.0)] {
                context.setStrokeColor(color)
                context.setLineWidth(lineWidth * widthFactor)
                context.beginPath()
                context.addLines(between: points)
                context.strokePath()
            }
        }
        // The numbers come last, so no stroke crosses one.
        for sketch in sketches where sketch.points.count >= 2 {
            guard let number = sketch.number else { continue }
            let badge = badgeCircle(for: pixelRect(of: sketch.points, displayFrame: displayFrame, pixelSize: pixelSize), pixelSize: pixelSize)
            let circle = CGRect(x: badge.minX, y: CGFloat(height) - badge.maxY, width: badge.width, height: badge.height)
            context.setFillColor(edge)
            context.fillEllipse(in: circle.insetBy(dx: -lineWidth / 2, dy: -lineWidth / 2))
            context.setFillColor(pen)
            context.fillEllipse(in: circle)
            let font = CTFontCreateUIFontForLanguage(.emphasizedSystem, badge.height * 0.62, nil) ?? CTFontCreateWithName("Helvetica-Bold" as CFString, badge.height * 0.62, nil)
            let digits = NSAttributedString(string: "\(number)", attributes: [
                NSAttributedString.Key(kCTFontAttributeName as String): font,
                NSAttributedString.Key(kCTForegroundColorAttributeName as String): color(MarkPalette.edge)
            ])
            let line = CTLineCreateWithAttributedString(digits)
            let ink = CTLineGetBoundsWithOptions(line, .useGlyphPathBounds)
            context.textPosition = CGPoint(x: circle.midX - ink.midX, y: circle.midY - ink.midY)
            CTLineDraw(line, context)
        }
        guard let marked = context.makeImage() else { return nil }
        let output = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(output, UTType.jpeg.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(destination, marked, [kCGImageDestinationLossyCompressionQuality: quality] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else { return nil }
        return output as Data
    }

    /// Where a stroke's number goes: on the top-left corner of the box around it, which a loop
    /// leaves empty, and always whole on the picture. Pixels, from the top left.
    static func badgeCircle(for stroke: CGRect, pixelSize: CGSize) -> CGRect {
        let radius = max(11, pixelSize.width / 96), margin = radius + 3
        let x = min(max(stroke.minX, margin), max(margin, pixelSize.width - margin))
        let y = min(max(stroke.minY, margin), max(margin, pixelSize.height - margin))
        return CGRect(x: x - radius, y: y - radius, width: radius * 2, height: radius * 2)
    }

    private static func color(_ hex: String) -> CGColor {
        let (red, green, blue) = MarkPalette.rgb(hex)
        return CGColor(srgbRed: red / 255, green: green / 255, blue: blue / 255, alpha: 1)
    }
}
