//
//  MarkPainting.swift
//  leanring-buddy
//
//  From a mark and a moment to what is painted: the dark edge, the line so far, the dot that leads
//  it, the fill, the number and the label, as a short list of steps. The overlay paints the list
//  with SwiftUI (`MarkLayer`); this file paints the same list into a picture with Core Graphics,
//  for "Save as picture", for the pictures of the interface and for the tests.
//
//  No UI in here, so it is tested on its own. Places are the screen's points, from its top left.
//

import CoreGraphics
import CoreText
import Foundation
import ImageIO

/// One mark at one moment, ready to paint.
nonisolated struct MarkPainting: Sendable {
    enum Step: Sendable {
        case fill([CGPoint], color: String, opacity: Double)
        case lines([[CGPoint]], color: String, width: Double, opacity: Double)
        case dot(CGPoint, width: Double, color: String, opacity: Double)
        case plate(CGRect, corner: Double, color: String, opacity: Double)
        case words(String, middle: CGPoint, size: Double, color: String, opacity: Double)
    }

    /// Black over the whole screen except this outline, under all the marks. 0 when nothing is dimmed.
    let clearing: [CGPoint]
    let dimOpacity: Double
    /// The steps are painted together, then shown at this opacity and size, about `middle`.
    let steps: [Step]
    let opacity: Double
    let scale: Double
    let middle: CGPoint

    static let labelTextSize = 12.0
    static let numberTextSize = 15.0
    static let labelHeight = 21.0
    static let labelPadding = 7.0
    static let labelCorner = 5.0

    /// Nil when nothing of the mark can be seen at this moment.
    init?(_ shown: ShownMark, at time: Double, options: MarkOptions, increaseContrast: Bool = false) {
        self.init(shown, frame: shown.timeline.frame(at: time), options: options, increaseContrast: increaseContrast)
    }

    /// `MarkFrame()` is the finished mark, standing still.
    init?(_ shown: ShownMark, frame: MarkFrame, options: MarkOptions, increaseContrast: Bool = false) {
        let mark = shown.mark, shape = shown.shape
        guard frame.drawn > 0, frame.opacity > 0 else { return nil }
        let ink = MarkPalette.ink(for: mark.kind, options: options, isOnLight: mark.isOnLight, increaseContrast: increaseContrast).at(frame)
        clearing = shape.clearing
        dimOpacity = ink.dimOpacity * frame.opacity
        opacity = frame.opacity
        scale = frame.scale
        middle = CGPoint(x: shape.bounds.midX, y: shape.bounds.midY)

        let lines = shape.drawn(to: frame.drawn)
        let edge = Step.lines(lines, color: MarkPalette.edge, width: ink.edgeWidth, opacity: ink.edgeOpacity)
        let fill = Step.fill(shape.fill(to: frame.drawn), color: ink.color, opacity: ink.fillOpacity)
        // The edge lies under a badge, so only its outer half shows, and on top of the see-through band.
        var steps = ink.fillOpacity == 0 ? [edge] : mark.kind == .highlight ? [fill, edge] : [edge, fill]
        if ink.lineWidth > 0 { steps.append(.lines(lines, color: ink.color, width: ink.lineWidth, opacity: 1)) }
        if frame.showsPenTip {
            let tip = shape.penTip(at: frame.drawn)
            steps.append(.dot(tip, width: ink.penTipWidth + 3, color: MarkPalette.edge, opacity: ink.edgeOpacity))
            steps.append(.dot(tip, width: ink.penTipWidth, color: ink.color, opacity: 1))
        }
        if let number = shown.number {
            steps.append(.words("\(number)", middle: middle, size: Self.numberTextSize, color: MarkPalette.edge, opacity: frame.drawn))
        }
        if !mark.label.isEmpty, frame.labelOpacity > 0 {
            let place = Self.labelRect(of: shown)
            steps.append(.plate(place.insetBy(dx: -1, dy: -1), corner: Self.labelCorner + 1, color: MarkPalette.edge, opacity: ink.edgeOpacity * frame.labelOpacity))
            steps.append(.plate(place, corner: Self.labelCorner, color: ink.color, opacity: frame.labelOpacity))
            steps.append(.words(mark.label, middle: CGPoint(x: place.midX, y: place.midY), size: Self.labelTextSize, color: MarkPalette.edge, opacity: frame.labelOpacity))
        }
        self.steps = steps
    }

    /// Where a mark's label stands. Zero when it has none.
    static func labelRect(of shown: ShownMark) -> CGRect {
        guard !shown.mark.label.isEmpty else { return .zero }
        let size = CGSize(width: width(of: shown.mark.label, size: labelTextSize) + 2 * labelPadding, height: labelHeight)
        return shown.shape.labelRect(for: size, on: shown.mark.displayFrame.size)
    }

    /// Everything a mark takes up, its label included.
    static func reach(of shown: ShownMark) -> CGRect {
        let label = labelRect(of: shown)
        return label.isEmpty ? shown.shape.bounds : shown.shape.bounds.union(label)
    }

    // MARK: - Words

    static func font(size: Double) -> CTFont {
        CTFontCreateUIFontForLanguage(.emphasizedSystem, size, nil) ?? CTFontCreateWithName("Helvetica-Bold" as CFString, size, nil)
    }

    private static func line(_ words: String, size: Double, color: CGColor?) -> CTLine {
        var attributes: [NSAttributedString.Key: Any] = [NSAttributedString.Key(kCTFontAttributeName as String): font(size: size)]
        if let color { attributes[NSAttributedString.Key(kCTForegroundColorAttributeName as String)] = color }
        return CTLineCreateWithAttributedString(NSAttributedString(string: words, attributes: attributes))
    }

    static func width(of words: String, size: Double) -> Double {
        CTLineGetTypographicBounds(line(words, size: size, color: nil), nil, nil, nil).rounded(.up)
    }

    // MARK: - Into a picture

    /// Paints marks into a context whose origin is at the top left, with y growing downward.
    /// Dimmed screens come first, so a spotlight never darkens another mark.
    static func paint(_ paintings: [MarkPainting], in context: CGContext, screen: CGSize) {
        for painting in paintings where painting.dimOpacity > 0 {
            context.setFillColor(CGColor(srgbRed: 0, green: 0, blue: 0, alpha: painting.dimOpacity))
            context.addRect(CGRect(origin: .zero, size: screen))
            context.addLines(between: painting.clearing)
            context.closePath()
            context.fillPath(using: .evenOdd)
        }
        for painting in paintings {
            context.saveGState()
            context.translateBy(x: painting.middle.x, y: painting.middle.y)
            context.scaleBy(x: painting.scale, y: painting.scale)
            context.translateBy(x: -painting.middle.x, y: -painting.middle.y)
            context.setAlpha(painting.opacity)
            context.beginTransparencyLayer(auxiliaryInfo: nil)
            painting.steps.forEach { paint($0, in: context) }
            context.endTransparencyLayer()
            context.restoreGState()
        }
    }

    private static func paint(_ step: Step, in context: CGContext) {
        switch step {
        case .fill(let outline, let color, let opacity):
            guard outline.count > 2 else { return }
            context.setFillColor(self.color(color, opacity))
            context.addLines(between: outline)
            context.closePath()
            context.fillPath()
        case .lines(let lines, let color, let width, let opacity):
            context.setStrokeColor(self.color(color, opacity))
            context.setLineWidth(width)
            context.setLineCap(.round)
            context.setLineJoin(.round)
            // One path, so that where two strokes meet the see-through edge is not laid on twice.
            for line in lines where line.count > 1 { context.addLines(between: line) }
            context.strokePath()
        case .dot(let middle, let width, let color, let opacity):
            context.setFillColor(self.color(color, opacity))
            context.fillEllipse(in: CGRect(x: middle.x - width / 2, y: middle.y - width / 2, width: width, height: width))
        case .plate(let rect, let corner, let color, let opacity):
            context.setFillColor(self.color(color, opacity))
            context.addPath(CGPath(roundedRect: rect, cornerWidth: corner, cornerHeight: corner, transform: nil))
            context.fillPath()
        case .words(let words, let middle, let size, let color, let opacity):
            let line = line(words, size: size, color: self.color(color, opacity))
            let capHeight = CTFontGetCapHeight(font(size: size)), width = CTLineGetTypographicBounds(line, nil, nil, nil)
            context.textMatrix = CGAffineTransform(scaleX: 1, y: -1)
            context.textPosition = CGPoint(x: middle.x - width / 2, y: middle.y + capHeight / 2)
            CTLineDraw(line, context)
        }
    }

    static func color(_ hex: String, _ opacity: Double = 1) -> CGColor {
        let (red, green, blue) = MarkPalette.rgb(hex)
        return CGColor(srgbRed: red / 255, green: green / 255, blue: blue / 255, alpha: opacity)
    }

    /// The marks of one screen drawn over the picture that was taken of it, for "Save as picture".
    /// Each is shown finished and clear, whatever it looks like on the screen just now. Nil when
    /// the picture cannot be read.
    static func picture(of marks: [ShownMark], over jpeg: Data, screen: CGSize, options: MarkOptions, increaseContrast: Bool = false) -> CGImage? {
        guard screen.width > 0, screen.height > 0,
              let source = CGImageSourceCreateWithData(jpeg as CFData, nil), let image = CGImageSourceCreateImageAtIndex(source, 0, nil),
              let context = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        context.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        context.translateBy(x: 0, y: CGFloat(image.height))
        context.scaleBy(x: CGFloat(image.width) / screen.width, y: -CGFloat(image.height) / screen.height)
        paint(marks.compactMap { MarkPainting($0, frame: MarkFrame(), options: options, increaseContrast: increaseContrast) }, in: context, screen: screen)
        return context.makeImage()
    }
}
