//
//  MarkShape.swift
//  leanring-buddy
//
//  The shapes Thambi marks the screen with, worked out as plain points: box, underline, circle,
//  marker-pen band, arrow, numbered badge, bracket, spotlight, tick and cross, each exact or
//  hand-drawn. Nothing here draws. The overlay asks for the line "so far" at any moment and
//  strokes it, so a shape can be drawn live, held half-way in a picture, or tested.
//
//  All places are in the screen's own points, from its top-left corner.
//  Core/Marks/MarkShape.cs is the same file for Windows, tested with the same numbers.
//

import CoreGraphics
import Foundation

nonisolated struct MarkShape: Equatable, Sendable {

    // MARK: - Sizes, in points

    /// Air between a region and the line around it.
    static let boxAir = 5.0
    static let circleAir = 6.0
    static let spotlightAir = 6.0
    static let bandAir = 2.0
    static let boxCorner = 8.0
    static let bandCorner = 4.0
    /// How far below the words an underline lies.
    static let underlineDrop = 3.0
    /// From a bracket's lines to the ends of its arms, and the length of the arms.
    static let bracketGap = 4.0
    static let bracketArm = 8.0
    static let bracketCorner = 4.0
    static let badgeRadius = 13.0
    /// An arrow's head: how long its two lines are, and how wide they open from the shaft.
    static let headLength = 16.0
    static let headAngle = Double.pi / 6
    /// A bent arrow never bows out further than this.
    static let deepestBend = 60.0
    /// Lines stay this far inside the screen, so a mark at the very edge can still be seen.
    static let screenEdge = 4.0
    /// A hand-drawn line strays at most this far from the exact one.
    static let wobble = 1.5
    /// A hand-drawn circle runs past its start, in degrees, like a teacher's pen.
    static let circleOvershoot = 12.0

    let kind: SpeechTimedTags.MarkKind
    /// The strokes of the pen, in the order they are drawn. Each has at least two points.
    let strokes: [[CGPoint]]
    /// The marker-pen band: the lines along its top and its bottom, both from left to right and as
    /// many points in one as in the other. Empty for every other kind.
    let bandTop: [CGPoint]
    let bandBottom: [CGPoint]
    /// All strokes together. `MarkMotion.drawDuration` turns it into a time.
    let length: Double
    /// The box around every point. The width of the line comes on top.
    let bounds: CGRect
    private let labelPlace: Int

    /// The shape for a mark. The same mark always gives the same points, hand-drawn or not.
    init(_ mark: ScreenMark, style: MarkStyle = .clean) {
        kind = mark.kind
        labelPlace = mark.labelPlace
        let screen = mark.displayFrame.size
        let rect = mark.localRect
        func air(_ amount: Double) -> Double { mark.fitsExactly ? 0 : amount }
        var lines: [[CGPoint]]
        var top: [CGPoint] = [], bottom: [CGPoint] = []
        switch mark.kind {
        case .box:
            lines = [Self.roundedBox(Self.keptInside(rect.insetBy(dx: -air(Self.boxAir), dy: -air(Self.boxAir)), screen), corner: Self.boxCorner)]
        case .spotlight:
            lines = [Self.roundedBox(Self.keptInside(rect.insetBy(dx: -air(Self.spotlightAir), dy: -air(Self.spotlightAir)), screen), corner: Self.boxCorner)]
        case .circle:
            lines = [Self.ellipse(in: rect.insetBy(dx: -Self.circleAir, dy: -Self.circleAir), sweep: style == .handDrawn ? 360 + Self.circleOvershoot : 360)]
        case .underline:
            let y = screen.height > 0 ? min(rect.maxY + air(Self.underlineDrop), screen.height - Self.screenEdge) : rect.maxY + air(Self.underlineDrop)
            lines = [[CGPoint(x: rect.minX, y: y), CGPoint(x: rect.maxX, y: y)]]
        case .highlight:
            let band = Self.keptInside(rect.insetBy(dx: -air(Self.bandAir), dy: -air(Self.bandAir)), screen)
            (top, bottom) = Self.band(band, seed: style == .handDrawn ? Self.seed(of: mark) : nil)
            // Its edge line runs along the bottom, between the rounded corners.
            let corner = min(Self.bandCorner, band.width / 2)
            let line = bottom.filter { $0.x >= band.minX + corner - 0.001 && $0.x <= band.maxX - corner + 0.001 }
            lines = [line.count > 1 ? line : [bottom[0], bottom[bottom.count - 1]]]
        case .arrow:
            let arrow = mark.arrow ?? ScreenMark.Arrow(from: rect.origin, to: CGPoint(x: rect.maxX, y: rect.maxY))
            lines = Self.arrow(arrow)
        case .number:
            let center = Self.keptInside(rect.origin, screen, by: Self.badgeRadius + Self.screenEdge)
            lines = [Self.ellipse(in: CGRect(x: center.x - Self.badgeRadius, y: center.y - Self.badgeRadius, width: Self.badgeRadius * 2, height: Self.badgeRadius * 2), sweep: 360)]
        case .bracket:
            lines = [Self.bracket(beside: rect, screen: screen)]
        case .tick:
            let center = Self.keptInside(rect.origin, screen, by: 9 + Self.screenEdge)
            lines = [[(-9, 1), (-3, 7), (9, -7)].map { CGPoint(x: center.x + $0.0, y: center.y + $0.1) }]
        case .cross:
            let center = Self.keptInside(rect.origin, screen, by: 7 + Self.screenEdge)
            lines = [[(-7, -7), (7, 7)], [(7, -7), (-7, 7)]].map { $0.map { CGPoint(x: center.x + $0.0, y: center.y + $0.1) } }
        }
        if style == .handDrawn, mark.kind != .highlight {
            let seed = Self.seed(of: mark)
            lines = lines.enumerated().map { Self.wobbled($1, seed: seed, stroke: $0) }
        }
        strokes = lines
        bandTop = top
        bandBottom = bottom
        length = lines.reduce(0) { $0 + Self.length(of: $1) }
        bounds = Self.box(around: lines.flatMap { $0 } + top + bottom)
    }

    // MARK: - The shape so far

    /// The strokes up to a part of the whole length: what the pen has drawn by then.
    func drawn(to part: Double) -> [[CGPoint]] {
        let part = MarkMotion.fraction(part)
        guard part > 0 else { return [] }
        guard part < 1 else { return strokes }
        var left = length * part
        var result: [[CGPoint]] = []
        for stroke in strokes {
            var piece = [stroke[0]]
            for (from, to) in zip(stroke, stroke.dropFirst()) {
                let step = Self.distance(from, to)
                guard step < left else {
                    // The pen is on this bit.
                    piece.append(Self.between(from, to, step > 0 ? left / step : 0))
                    return result + [piece]
                }
                piece.append(to)
                left -= step
            }
            result.append(piece)
        }
        return result
    }

    /// Where the tip of the pen is. A band is drawn with a broad pen, so its tip is in the middle.
    func penTip(at part: Double) -> CGPoint {
        if kind == .highlight, let first = bandTop.first, let last = bandTop.last {
            let x = first.x + (last.x - first.x) * MarkMotion.fraction(part)
            return CGPoint(x: x, y: (Self.height(of: bandTop, atX: x) + Self.height(of: bandBottom, atX: x)) / 2)
        }
        return drawn(to: part).last?.last ?? start
    }

    /// Where the pen first touches the screen.
    var start: CGPoint { kind == .highlight ? penTip(at: 0) : strokes[0][0] }

    /// The filled area so far, as one closed outline: the band as far as the pen has got, or the
    /// badge growing from its middle. Empty for shapes that are only a line.
    func fill(to part: Double) -> [CGPoint] {
        let part = MarkMotion.fraction(part)
        guard part > 0 else { return [] }
        switch kind {
        case .highlight:
            guard let first = bandTop.first, let last = bandTop.last else { return [] }
            let x = first.x + (last.x - first.x) * part
            return Self.cut(bandTop, atX: x) + Self.cut(bandBottom, atX: x).reversed()
        case .number:
            let middle = CGPoint(x: bounds.midX, y: bounds.midY)
            return strokes[0].map { Self.between(middle, $0, part) }
        default:
            return []
        }
    }

    /// The part of the screen a spotlight leaves clear, as one closed outline. Empty for the others.
    var clearing: [CGPoint] { kind == .spotlight ? strokes[0] : [] }

    // MARK: - Its label

    /// Where a label of this size goes: beside the shape, not over the region, and always on the
    /// screen. The place found calmest when the mark was resolved comes first, then the usual ones.
    func labelRect(for size: CGSize, on screen: CGSize, gap: Double = 6) -> CGRect {
        let places = labelPlaces(for: size, on: screen, gap: gap)
        let order = (labelPlace < places.count ? [places[labelPlace]] : []) + places
        // With no room outside (a box around the whole screen) it goes inside, at the top.
        return order.first { Self.isOn(screen, $0) } ?? CGRect(
            x: Self.kept(bounds.minX + gap, size.width, in: screen.width),
            y: Self.kept(bounds.minY + gap, size.height, in: screen.height), width: size.width, height: size.height
        )
    }

    /// Which of the possible places hides the least of what is on the screen (`ScreenMark.labelPlace`).
    /// The usual place wins unless another is clearly calmer.
    func calmestLabelPlace(for label: String, on screen: CGSize, layoutMap: ScreenBusynessMap) -> Int {
        // The words are not measured here: about right is enough to compare places.
        let places = labelPlaces(for: CGSize(width: Double(label.count) * 7 + 14, height: 21), on: screen, gap: 6)
        func cost(_ index: Int) -> Double { Double(layoutMap.meanBusyness(in: places[index])) + Double(index) * 0.03 }
        return places.indices.filter { Self.isOn(screen, places[$0]) }.min { cost($0) < cost($1) } ?? 0
    }

    /// The places a label can go, the usual one first. Above the shape or below it; to the side of
    /// a badge, a tick and a cross; outside a bracket; at the middle of an arrow, on either side.
    private func labelPlaces(for size: CGSize, on screen: CGSize, gap: Double) -> [CGRect] {
        func label(x: Double, y: Double) -> CGRect { CGRect(x: x, y: y, width: size.width, height: size.height) }
        // Sliding along the shape does no harm, so only the other direction has to have room.
        let x = Self.kept(bounds.minX, size.width, in: screen.width), y = Self.kept(bounds.midY - size.height / 2, size.height, in: screen.height)
        let above = label(x: x, y: bounds.minY - gap - size.height), below = label(x: x, y: bounds.maxY + gap)
        let onTheLeft = label(x: bounds.minX - gap - size.width, y: y), onTheRight = label(x: bounds.maxX + gap, y: y)
        switch kind {
        case .number, .tick, .cross:
            return [onTheRight, onTheLeft, above, below]
        case .bracket:
            // The side its arms do not point to.
            return [strokes[0][0].x > bounds.midX ? onTheLeft : onTheRight, above, below]
        case .arrow:
            let shaft = strokes[0], tail = shaft[0], head = shaft[shaft.count - 1], middle = drawn(to: 0.5 * Self.length(of: shaft) / length).first?.last ?? tail
            let long = max(Self.distance(tail, head), 0.001)
            // Straight out from the shaft, far enough that the whole label is clear of it.
            let out = CGPoint(x: (head.y - tail.y) / long, y: (tail.x - head.x) / long)
            let far = abs(out.x) * size.width / 2 + abs(out.y) * size.height / 2 + gap
            func beside(_ side: Double) -> CGRect {
                label(x: middle.x + out.x * far * side - size.width / 2, y: middle.y + out.y * far * side - size.height / 2)
            }
            // On the outer side of the bend first, or else above a level arrow.
            let straight = Self.between(tail, head, 0.5)
            let bow = (middle.x - straight.x) * out.x + (middle.y - straight.y) * out.y
            let first = abs(bow) > 1 ? (bow > 0 ? 1.0 : -1.0) : (out.y > 0 ? -1.0 : 1.0)
            return [beside(first), beside(-first), above, below]
        case .box, .underline, .circle, .highlight, .spotlight:
            return [above, below]
        }
    }

    private static func isOn(_ screen: CGSize, _ rect: CGRect) -> Bool {
        rect.minX >= screenEdge - 0.5 && rect.minY >= screenEdge - 0.5
            && rect.maxX <= screen.width - screenEdge + 0.5 && rect.maxY <= screen.height - screenEdge + 0.5
    }

    /// The start of something this long, moved so that it lies inside the screen.
    private static func kept(_ start: Double, _ long: Double, in screen: Double) -> Double {
        max(screenEdge, min(start, screen - screenEdge - long))
    }

    // MARK: - Exact shapes

    /// Clockwise from the end of the top-left corner, back to where it began.
    private static func roundedBox(_ rect: CGRect, corner: Double) -> [CGPoint] {
        let radius = min(corner, rect.width / 2, rect.height / 2)
        let centers = [(rect.maxX - radius, rect.minY + radius, -90.0), (rect.maxX - radius, rect.maxY - radius, 0.0),
                       (rect.minX + radius, rect.maxY - radius, 90.0), (rect.minX + radius, rect.minY + radius, 180.0)]
        var points = [CGPoint(x: rect.minX + radius, y: rect.minY)]
        for (x, y, startAngle) in centers {
            for step in 0...5 {
                let angle = (startAngle + Double(step) * 18) * .pi / 180
                points.append(CGPoint(x: x + radius * cos(angle), y: y + radius * sin(angle)))
            }
        }
        return points
    }

    /// Clockwise from the top, a point about every five degrees.
    private static func ellipse(in rect: CGRect, sweep: Double) -> [CGPoint] {
        let steps = Int((sweep / 5).rounded(.up))
        return (0...steps).map { step in
            let angle = (-90 + sweep * Double(step) / Double(steps)) * .pi / 180
            return CGPoint(x: rect.midX + rect.width / 2 * cos(angle), y: rect.midY + rect.height / 2 * sin(angle))
        }
    }

    /// A place on the way of an arrow, 0 at its tail and 1 at its tip.
    static func point(on arrow: ScreenMark.Arrow, at part: Double) -> CGPoint {
        let control = control(of: arrow), left = 1 - part
        return CGPoint(x: left * left * arrow.from.x + 2 * left * part * control.x + part * part * arrow.to.x,
                       y: left * left * arrow.from.y + 2 * left * part * control.y + part * part * arrow.to.y)
    }

    /// The point a bent arrow leans toward: twice as far out as the middle of the curve.
    private static func control(of arrow: ScreenMark.Arrow) -> CGPoint {
        let long = distance(arrow.from, arrow.to)
        let middle = between(arrow.from, arrow.to, 0.5)
        guard arrow.bend != 0, long > 0 else { return middle }
        let out = max(-deepestBend, min(arrow.bend * long, deepestBend)) * 2 / long
        return CGPoint(x: middle.x + (arrow.to.y - arrow.from.y) * out, y: middle.y - (arrow.to.x - arrow.from.x) * out)
    }

    /// The shaft, then the head as one stroke through the tip.
    private static func arrow(_ arrow: ScreenMark.Arrow) -> [[CGPoint]] {
        let shaft = arrow.bend == 0 ? [arrow.from, arrow.to] : (0...24).map { point(on: arrow, at: Double($0) / 24) }
        let lean = control(of: arrow)
        let angle = atan2(arrow.to.y - lean.y, arrow.to.x - lean.x)
        // A short arrow gets a short head.
        let side = min(headLength, max(8, distance(arrow.from, arrow.to) * 0.35))
        let head = [angle - headAngle, angle + headAngle].map { CGPoint(x: arrow.to.x - side * cos($0), y: arrow.to.y - side * sin($0)) }
        return [shaft, [head[0], arrow.to, head[1]]]
    }

    /// Like a square bracket, its arms toward the lines it holds together. On the left of them, on
    /// the right when there is no room there, and along the very edge when there is no room at all.
    private static func bracket(beside rect: CGRect, screen: CGSize) -> [CGPoint] {
        let reach = bracketGap + bracketArm
        let top = max(screenEdge, rect.minY - 2)
        let bottom = screen.height > 0 ? min(rect.maxY + 2, screen.height - screenEdge) : rect.maxY + 2
        var spine = rect.minX - reach, arm = bracketArm
        if spine < screenEdge {
            if rect.maxX + reach <= screen.width - screenEdge { (spine, arm) = (rect.maxX + reach, -bracketArm) } else { spine = screenEdge }
        }
        let radius = min(bracketCorner, max(0, bottom - top) / 2), side = arm < 0 ? -1.0 : 1.0
        var points = [CGPoint(x: spine + arm, y: top)]
        // Two rounded corners, each in a few short steps.
        for step in 0...4 {
            let angle = Double(step) * 22.5 * .pi / 180
            points.append(CGPoint(x: spine + side * radius * (1 - sin(angle)), y: top + radius * (1 - cos(angle))))
        }
        for step in 0...4 {
            let angle = Double(step) * 22.5 * .pi / 180
            points.append(CGPoint(x: spine + side * radius * (1 - cos(angle)), y: bottom - radius * (1 - sin(angle))))
        }
        return points + [CGPoint(x: spine + arm, y: bottom)]
    }

    /// The top and bottom lines of a band with rounded corners. With a seed they waver a little.
    private static func band(_ rect: CGRect, seed: UInt32?) -> ([CGPoint], [CGPoint]) {
        let radius = min(bandCorner, rect.width / 2, rect.height / 2)
        var places = [0, 0.1, 0.35, 1].map { $0 * radius }
        let middle = rect.width - 2 * radius
        let steps = seed == nil ? 1 : max(1, Int((middle / 6).rounded(.up)))
        places += (1..<max(steps, 1)).map { radius + middle * Double($0) / Double(steps) }
        places += [1, 0.35, 0.1, 0].map { rect.width - $0 * radius }
        var top: [CGPoint] = [], bottom: [CGPoint] = []
        for place in places {
            // How far the rounded corner has come in at this place.
            let near = max(0, radius - min(place, rect.width - place))
            let inward = radius - max(0, radius * radius - near * near).squareRoot()
            let above = seed.map { waver(place, seed: $0, stroke: 0) } ?? 0, below = seed.map { waver(place, seed: $0, stroke: 1) } ?? 0
            top.append(CGPoint(x: rect.minX + place, y: rect.minY + inward + above))
            bottom.append(CGPoint(x: rect.minX + place, y: rect.maxY - inward + below))
        }
        return (top, bottom)
    }

    // MARK: - By hand

    /// The line with a small, slow waver: each point moves sideways, never further than `wobble`.
    /// It comes from the mark's own numbers, so it is the same in every frame.
    static func wobbled(_ line: [CGPoint], seed: UInt32, stroke: Int) -> [CGPoint] {
        var points: [CGPoint] = [line[0]]
        for (from, to) in zip(line, line.dropFirst()) {
            let steps = max(1, Int((distance(from, to) / 6).rounded(.up)))
            for step in 1...steps { points.append(between(from, to, Double(step) / Double(steps))) }
        }
        var travelled = 0.0
        return points.indices.map { index in
            if index > 0 { travelled += distance(points[index - 1], points[index]) }
            let before = points[max(0, index - 1)], after = points[min(points.count - 1, index + 1)]
            let long = distance(before, after)
            guard long > 0 else { return points[index] }
            let aside = waver(travelled, seed: seed, stroke: stroke)
            return CGPoint(x: points[index].x - (after.y - before.y) / long * aside, y: points[index].y + (after.x - before.x) / long * aside)
        }
    }

    /// Two slow waves added together, between -1.5 and 1.5: a hand drifts, it does not shake.
    private static func waver(_ travelled: Double, seed: UInt32, stroke: Int) -> Double {
        let start = Double(seed % 6283) / 1000 + Double(stroke) * 2.1, other = Double(seed / 6283 % 6283) / 1000 + Double(stroke) * 1.3
        return wobble * (0.65 * sin(travelled / 37 + start) + 0.35 * sin(travelled / 11 + other))
    }

    /// A number made from where the mark is (FNV-1a over its kind and whole points).
    static func seed(of mark: ScreenMark) -> UInt32 {
        let ends = mark.arrow.map { [$0.from.x, $0.from.y, $0.to.x, $0.to.y] }
            ?? [mark.localRect.minX, mark.localRect.minY, mark.localRect.width, mark.localRect.height]
        var hash: UInt32 = 2_166_136_261
        for value in [Double(SpeechTimedTags.MarkKind.allCases.firstIndex(of: mark.kind) ?? 0)] + ends.map({ Double($0) }) {
            let whole = UInt32(truncatingIfNeeded: Int(max(-1_000_000, min(value, 1_000_000)).rounded()))
            for shift in stride(from: UInt32(0), to: 32, by: 8) { hash = (hash ^ (whole >> shift & 0xFF)) &* 16_777_619 }
        }
        return hash
    }

    // MARK: - Small helpers

    static func distance(_ one: CGPoint, _ other: CGPoint) -> Double { hypot(other.x - one.x, other.y - one.y) }

    static func length(of line: [CGPoint]) -> Double {
        zip(line, line.dropFirst()).reduce(0) { $0 + distance($1.0, $1.1) }
    }

    private static func between(_ from: CGPoint, _ to: CGPoint, _ part: Double) -> CGPoint {
        CGPoint(x: from.x + (to.x - from.x) * part, y: from.y + (to.y - from.y) * part)
    }

    private static func box(around points: [CGPoint]) -> CGRect {
        guard let first = points.first else { return .zero }
        var left = first.x, right = first.x, top = first.y, bottom = first.y
        for point in points {
            left = min(left, point.x); right = max(right, point.x)
            top = min(top, point.y); bottom = max(bottom, point.y)
        }
        return CGRect(x: left, y: top, width: right - left, height: bottom - top)
    }

    /// Pulls a region's edges just inside the screen. A screen with no size is not known: no change.
    private static func keptInside(_ rect: CGRect, _ screen: CGSize) -> CGRect {
        guard screen.width > 0, screen.height > 0 else { return rect }
        let left = min(max(rect.minX, screenEdge), screen.width - screenEdge), right = max(min(rect.maxX, screen.width - screenEdge), left)
        let top = min(max(rect.minY, screenEdge), screen.height - screenEdge), bottom = max(min(rect.maxY, screen.height - screenEdge), top)
        return CGRect(x: left, y: top, width: right - left, height: bottom - top)
    }

    private static func keptInside(_ point: CGPoint, _ screen: CGSize, by margin: Double) -> CGPoint {
        guard screen.width > margin * 2, screen.height > margin * 2 else { return point }
        return CGPoint(x: min(max(point.x, margin), screen.width - margin), y: min(max(point.y, margin), screen.height - margin))
    }

    /// A line that runs from left to right, up to a place across it.
    private static func cut(_ line: [CGPoint], atX x: Double) -> [CGPoint] {
        line.filter { $0.x < x } + [CGPoint(x: x, y: height(of: line, atX: x))]
    }

    private static func height(of line: [CGPoint], atX x: Double) -> Double {
        guard let last = line.last else { return 0 }
        guard let next = line.firstIndex(where: { $0.x >= x }) else { return last.y }
        guard next > 0, line[next].x > line[next - 1].x else { return line[next].y }
        return line[next - 1].y + (line[next].y - line[next - 1].y) * (x - line[next - 1].x) / (line[next].x - line[next - 1].x)
    }
}
