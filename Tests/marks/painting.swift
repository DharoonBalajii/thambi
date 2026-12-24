// What is really painted: marks drawn into a small picture and looked at pixel by pixel, and where
// the buddy and the "Clear" chip go. Called from main.swift.

import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// A page of one grey, as pixels that can be read back. One pixel for each point.
final class Page {
    let width: Int, height: Int
    private let context: CGContext

    init(width: Int = 400, height: Int = 300, grey: Double) {
        self.width = width
        self.height = height
        context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
        context.setFillColor(CGColor(srgbRed: grey, green: grey, blue: grey, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
    }

    func paint(_ paintings: [MarkPainting]) {
        context.saveGState()
        context.translateBy(x: 0, y: CGFloat(height))
        context.scaleBy(x: 1, y: -1)
        MarkPainting.paint(paintings, in: context, screen: CGSize(width: width, height: height))
        context.restoreGState()
    }

    /// Red, green and blue at a point from the top left.
    func pixel(_ x: Int, _ y: Int) -> [Int] {
        let bytes = context.data!.assumingMemoryBound(to: UInt8.self)
        return (0..<3).map { Int(bytes[y * width * 4 + x * 4 + $0]) }
    }

    /// Every point that is not the page's own grey, and the box around them.
    func painted(on grey: Double) -> (points: [(x: Int, y: Int)], bounds: CGRect) {
        let paper = Int((grey * 255).rounded())
        var points: [(x: Int, y: Int)] = []
        for y in 0..<height { for x in 0..<width where pixel(x, y).contains(where: { abs($0 - paper) > 3 }) { points.append((x, y)) } }
        guard let first = points.first else { return ([], .null) }
        let bounds = points.reduce(CGRect(x: first.x, y: first.y, width: 1, height: 1)) { $0.union(CGRect(x: $1.x, y: $1.y, width: 1, height: 1)) }
        return (points, bounds)
    }

    var image: CGImage { context.makeImage()! }
}

/// The marks of one answer, all shown at 0 on a small screen.
func shownMarks(_ marks: [ScreenMark], options: MarkOptions = MarkOptions(), reduceMotion: Bool = false) -> [ShownMark] {
    var board = MarkBoard()
    board.questionAsked(keep: .untilCleared, at: 0)
    for mark in marks { board.show(mark, options: options, reduceMotion: reduceMotion, at: 0) }
    board.answerEnded(at: 0)
    return board.marks
}

func paintingChecks() {
    let small = CGRect(x: 0, y: 0, width: 400, height: 300)
    func made(_ kind: Kind, label: String = "", isOnLight: Bool = true) -> ScreenMark {
        var mark: ScreenMark
        switch kind {
        case .arrow:
            mark = ScreenMark(kind: .arrow, localRect: CGRect(x: 100, y: 100, width: 200, height: 80), displayFrame: small, label: label,
                              arrow: .init(from: CGPoint(x: 100, y: 100), to: CGPoint(x: 300, y: 180), bend: 0.1))
        case .number, .tick, .cross: mark = ScreenMark(kind: kind, localRect: CGRect(x: 200, y: 150, width: 0, height: 0), displayFrame: small, label: label)
        case .underline: mark = ScreenMark(kind: kind, localRect: CGRect(x: 100, y: 150, width: 200, height: 0), displayFrame: small, label: label)
        case .circle: mark = ScreenMark(kind: kind, localRect: CGRect(x: 160, y: 110, width: 80, height: 80), displayFrame: small, label: label)
        case .box, .highlight, .bracket, .spotlight: mark = ScreenMark(kind: kind, localRect: CGRect(x: 120, y: 110, width: 160, height: 60), displayFrame: small, label: label)
        }
        mark.isOnLight = isOnLight
        return mark
    }
    func distance(_ pixel: [Int], _ hex: String) -> Double {
        let (red, green, blue) = MarkPalette.rgb(hex)
        return max(abs(Double(pixel[0]) - red), abs(Double(pixel[1]) - green), abs(Double(pixel[2]) - blue))
    }

    for kind in Kind.allCases {
        for isOnLight in [true, false] {
            let grey = isOnLight ? 1.0 : 0.1, name = "\(kind.rawValue) on a \(isOnLight ? "light" : "dark") page"
            let shown = shownMarks([made(kind, isOnLight: isOnLight)])[0]
            let ink = MarkPalette.ink(for: kind, options: MarkOptions(), isOnLight: isOnLight)
            let still = Page(grey: grey)
            still.paint([MarkPainting(shown, frame: MarkFrame(), options: MarkOptions())!])
            let (points, bounds) = still.painted(on: grey)
            check(!points.isEmpty, "\(name) is painted")
            if kind == .spotlight {
                check(still.pixel(200, 140) == Page(grey: grey).pixel(200, 140), "\(name): the region stays clear")
                check(distance(still.pixel(10, 10), MarkPalette.mixed(MarkPalette.hex(red: grey * 255, green: grey * 255, blue: grey * 255), with: "#000000", amount: 0.45)) <= 2, "\(name): the rest is dimmed")
            } else {
                check(shown.shape.bounds.insetBy(dx: -5, dy: -5).contains(bounds), "\(name) stays in its place: \(bounds) in \(shown.shape.bounds)")
            }
            if kind != .highlight { check(points.contains { distance(still.pixel($0.x, $0.y), ink.color) <= 3 }, "\(name) shows its own colour") }
            if isOnLight { check(points.contains { still.pixel($0.x, $0.y).max()! < 150 }, "\(name) has its dark edge") }

            // Half-way there is less of it, and a moment before its start there is nothing.
            let half = Page(grey: grey), duration = MarkMotion.drawDuration(length: shown.shape.length)
            half.paint([MarkPainting(shown, at: duration / 2, options: MarkOptions())!])
            if kind != .spotlight { check(half.painted(on: grey).points.count < points.count, "\(name) is drawn bit by bit") }
            check(MarkPainting(shown, at: 0, options: MarkOptions()) == nil, "\(name) is not there before its line starts")

            // Reduce Motion: the finished shape at once.
            let calm = Page(grey: grey)
            calm.paint([MarkPainting(shownMarks([made(kind, isOnLight: isOnLight)], reduceMotion: true)[0], at: 0, options: MarkOptions())!])
            check(calm.painted(on: grey).points.count >= points.count, "\(name) is whole at once with Reduce Motion")
        }
    }

    // A label: on the mark's colour, dark words, off the mark, on the screen.
    for kind in Kind.allCases {
        let shown = shownMarks([made(kind, label: "Ready queue")])[0], label = MarkPainting.labelRect(of: shown)
        let page = Page(grey: 1)
        page.paint([MarkPainting(shown, frame: MarkFrame(), options: MarkOptions())!])
        let inside = (Int(label.minY) + 4..<Int(label.maxY) - 4).flatMap { y in (Int(label.minX) + 5..<Int(label.maxX) - 5).map { page.pixel($0, y) } }
        let ink = MarkPalette.ink(for: kind, options: MarkOptions(), isOnLight: true)
        check(inside.filter { distance($0, ink.color) <= 3 }.count > inside.count / 3, "\(kind.rawValue): the label stands on the mark's colour")
        check(inside.filter { distance($0, MarkPalette.edge) <= 40 }.count > 60, "\(kind.rawValue): the label's words are dark")
        check(small.contains(label), "\(kind.rawValue): the label is on the screen")
    }
    // The words are the right way up: a T has its bar at the top.
    let letter = Page(grey: 1), words = shownMarks([made(.box, label: "T")])[0], plate = MarkPainting.labelRect(of: words)
    letter.paint([MarkPainting(words, frame: MarkFrame(), options: MarkOptions())!])
    func dark(_ rows: Range<Int>) -> Int { rows.map { y in (Int(plate.minX) + 3..<Int(plate.maxX) - 3).filter { letter.pixel($0, y).max()! < 120 }.count }.max() ?? 0 }
    check(dark(Int(plate.minY) + 4..<Int(plate.midY)) > dark(Int(plate.midY) + 1..<Int(plate.maxY) - 4) + 2, "words are the right way up")

    // Fading takes the whole mark along, its edge under its line too.
    let faint = Page(grey: 1), box = shownMarks([made(.box)])[0]
    var quiet = MarkFrame()
    quiet.opacity = 0.55
    faint.paint([MarkPainting(box, frame: quiet, options: MarkOptions())!])
    check(distance(faint.pixel(200, 105), MarkPalette.mixed("#FFFFFF", with: MarkPalette.yellow.onLight, amount: 0.55)) <= 3, "a faint mark is one see-through picture: \(faint.pixel(200, 105))")

    // "Save as picture": the marks land where they were, on a picture of another size.
    let taken = Page(width: 200, height: 150, grey: 1), jpeg = NSMutableData()
    let writer = CGImageDestinationCreateWithData(jpeg, UTType.jpeg.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(writer, taken.image, nil)
    CGImageDestinationFinalize(writer)
    let saved = MarkPainting.picture(of: shownMarks([made(.box)]), over: jpeg as Data, screen: small.size, options: MarkOptions())
    check(saved?.width == 200 && saved?.height == 150, "the saved picture is as large as the one that was taken")
    if let saved, let data = saved.dataProvider?.data as Data? {
        func pixel(_ x: Int, _ y: Int) -> [Int] { (0..<3).map { Int(data[y * saved.bytesPerRow + x * 4 + $0]) } }
        check(distance(pixel(100, 52), MarkPalette.yellow.onLight) <= 12 && distance(pixel(100, 70), "#FFFFFF") <= 3, "its marks are where they were: \(pixel(100, 52))")
    }
    check(MarkPainting.picture(of: [], over: Data([1, 2, 3]), screen: small.size, options: MarkOptions()) == nil, "no picture, nothing saved")

    // The buddy and the chip.
    check(near(MarkGuide.flightDuration(distance: 0), 0.15) && near(MarkGuide.flightDuration(distance: 5000), 0.55), "he is never long on his way")
    let big = CGSize(width: 1440, height: 900), chip = CGSize(width: 64, height: 26), screenRect = CGRect(origin: .zero, size: big)
    for x in stride(from: 0.0, through: 1300, by: 130) {
        for y in stride(from: 0.0, through: 860, by: 86) {
            for size in [CGSize(width: 20, height: 20), CGSize(width: 300, height: 40), CGSize(width: 700, height: 500)] {
                let region = CGRect(origin: CGPoint(x: x, y: y), size: size).intersection(screenRect), label = CGRect(x: max(0, x), y: max(0, y - 27), width: 90, height: 21)
                let spot = MarkGuide.restingSpot(after: CGPoint(x: region.midX, y: region.minY), beside: region, taken: [region, label], on: big)
                let head = CGRect(x: spot.x - 11, y: spot.y - 11, width: 22, height: 22)
                check(screenRect.contains(head) && !head.intersects(region) && !head.intersects(label), "he rests beside the mark at \(region)")
                let place = MarkGuide.chipRect(size: chip, beside: region.union(label), taken: [region, label, CGRect(x: 0, y: region.maxY + 4, width: 1440, height: 60)], on: big)
                check(screenRect.contains(place) && !place.intersects(region), "the chip is beside the mark at \(region)")
            }
        }
    }
    let whole = MarkGuide.chipRect(size: chip, beside: screenRect, taken: [screenRect], on: big)
    check(whole.maxX == 1432 && whole.maxY == 892, "around the whole screen the chip goes to a corner")
}
