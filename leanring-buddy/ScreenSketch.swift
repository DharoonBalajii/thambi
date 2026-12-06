//
//  ScreenSketch.swift
//  leanring-buddy
//
//  Draw while talking: while the talk keys are held, the student can drag the mouse to circle,
//  underline or scribble over what they mean. The strokes are drawn into that screen's screenshot
//  in amber (the student's colour) and the question says where they are, so "what is this?" means
//  the part they circled.
//
//  The rules here are pure (Foundation and Core Graphics, no UI) so they can be unit-tested.
//  Nothing is stored: strokes live in memory until the answer has been spoken.
//

import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// One stroke the student drew, in global AppKit coordinates (origin at the bottom left of the main screen).
nonisolated struct StudentSketch: Identifiable, Equatable {
    let id = UUID()
    let points: [CGPoint]
    let displayFrame: CGRect
    let drawnAt: Date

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
                lines.append("- screen \(index + 1): \(shape) \(place)")
            }
        }
        guard !lines.isEmpty else { return nil }
        let count = lines.count == 1 ? "one mark" : "\(lines.count) marks"
        return """


        (while asking, the user drew \(count) on the screen with the mouse, shown as the amber line in the screenshot:
        \(lines.joined(separator: "\n"))
        "this", "here" and "that" mean what they marked. answer about it first, and point at it if pointing helps. the amber line is theirs, not part of the page.)
        """
    }

    /// The screenshot with the strokes drawn on it in amber over a dark edge, so they show on any page.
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
        context.setLineCap(.round)
        context.setLineJoin(.round)
        for sketch in sketches where sketch.points.count >= 2 {
            // Core Graphics counts y from the bottom, the screenshot's pixels from the top.
            let points = sketch.points.map { point -> CGPoint in
                let pixel = pixelPoint(point, displayFrame: displayFrame, pixelSize: pixelSize)
                return CGPoint(x: pixel.x, y: CGFloat(height) - pixel.y)
            }
            for (color, widthFactor) in [(CGColor(red: 0.07, green: 0.07, blue: 0.08, alpha: 0.6), 2.2), (CGColor(red: 0.96, green: 0.65, blue: 0.14, alpha: 1), 1.0)] {
                context.setStrokeColor(color)
                context.setLineWidth(lineWidth * widthFactor)
                context.beginPath()
                context.addLines(between: points)
                context.strokePath()
            }
        }
        guard let marked = context.makeImage() else { return nil }
        let output = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(output, UTType.jpeg.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(destination, marked, [kCGImageDestinationLossyCompressionQuality: quality] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else { return nil }
        return output as Data
    }
}
