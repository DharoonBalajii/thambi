// Tests for the marks Thambi draws over the screen: tags, words that ask for them, colours,
// movement, shapes, how long they stay, and the student's own pen. Run with scripts/run-tests.sh.
// The checks here were worked out by hand; table.swift holds both platforms to the same numbers.
import CoreGraphics
import Foundation

var failures = 0, passes = 0
func check(_ ok: Bool, _ name: String) { if ok { passes += 1 } else { failures += 1; print("FAIL:", name) } }
func near(_ one: Double, _ other: Double, _ slack: Double = 0.0001) -> Bool { abs(one - other) <= slack }
func near(_ one: CGPoint, _ other: CGPoint, _ slack: Double = 0.001) -> Bool { near(one.x, other.x, slack) && near(one.y, other.y, slack) }
func near(_ one: CGRect, _ other: CGRect, _ slack: Double = 0.001) -> Bool { near(one.origin, other.origin, slack) && near(one.width, other.width, slack) && near(one.height, other.height, slack) }
typealias Tags = SpeechTimedTags

let screen = CGRect(x: 0, y: 0, width: 1440, height: 900)
func mark(_ kind: Kind, _ x: Double, _ y: Double, _ width: Double = 0, _ height: Double = 0, label: String = "", on frame: CGRect = screen) -> ScreenMark {
    ScreenMark(kind: kind, localRect: CGRect(x: x, y: y, width: width, height: height), displayFrame: frame, label: label)
}
func arrow(_ from: CGPoint, _ to: CGPoint, bend: Double = 0) -> ScreenMark {
    ScreenMark(kind: .arrow, localRect: CGRect(x: min(from.x, to.x), y: min(from.y, to.y), width: abs(to.x - from.x), height: abs(to.y - from.y)), displayFrame: screen, arrow: .init(from: from, to: to, bend: bend))
}

// MARK: Tags
func events(_ text: String) -> [Tags.Event] { Tags.extract(from: text).events }
func spoken(_ text: String) -> String { Tags.stripped(Tags.extract(from: text).text) }
check(events("a. [MARK:box:10,20,300,80:loop body]") == [.mark(.init(kind: .box, numbers: [10, 20, 300, 80], label: "loop body", screenNumber: nil))], "a box as before")
check(events("a. [MARK:underline:1,2,3,4] [MARK:circle:5,6,7:x:screen2]") == [.mark(.init(kind: .underline, numbers: [1, 2, 3, 4], label: "", screenNumber: nil)), .mark(.init(kind: .circle, numbers: [5, 6, 7], label: "x", screenNumber: 2))], "an underline and a circle as before")
check(Kind.allCases.allSatisfy { kind in
    let numbers = (1...kind.numberCount).map { "\($0 * 20)" }.joined(separator: ",")
    guard case .mark(let tag)? = events("a. [MARK:\(kind.rawValue.uppercased()):\(numbers):two words]").first else { return false }
    return tag.kind == kind && tag.numbers.count == kind.numberCount && tag.label == "two words"
        && events("a. [MARK:\(kind.rawValue):\(numbers),9]").isEmpty && events("a. [MARK:\(kind.rawValue):5]").isEmpty
}, "every kind is read in any case, with exactly its own count of numbers")
check(events("a. [MARK:tick:10,20:screen2]") == [.mark(.init(kind: .tick, numbers: [10, 20], label: "", screenNumber: 2))], "a screen without a label is not a label")
check(events("a. [MARK:number:10,20:3.]") == [.mark(.init(kind: .number, numbers: [10, 20], label: "", screenNumber: nil))], "the app counts, so a number written as the label is dropped")
check(events("a. [MARK:box:1,2,3,4:20]") == [.mark(.init(kind: .box, numbers: [1, 2, 3, 4], label: "20", screenNumber: nil))], "but a box may be labelled 20")
for bad in ["[MARK:box:1,2,3]", "[MARK:box:-1,2,3,4]", "[MARK:box:1,2,3,20001]", "[MARK:star:1,2,3,4]", "[MARK:box:here]", "[MARK]", "[MARK:box:1,2,3"] {
    check(events("look. \(bad)").isEmpty && spoken("look. \(bad)") == "look.", "\(bad) disappears and is not read out")
}
check(spoken("look. [MARK:box:10, 20, 30, 40:loop body and then it prints.") == "look. body and then it prints.", "a tag that was never closed does not swallow the sentence")
check(spoken("keep [this] and [POINT:1,2:x].") == "keep [this] and [POINT:1,2:x].", "other brackets are left alone")
check(events((1...20).map { "a. [MARK:tick:\($0),5]" }.joined(separator: " ")).count == 12, "at most twelve marks an answer")
if case .mark(let long)? = events("a. [MARK:box:1,2,30,40:\(String(repeating: "word ", count: 20))]").first { check(long.label.count == 40, "labels are cut to 40 characters") } else { check(false, "labels are cut to 40 characters") }

// MARK: Words that ask for marks
let asks = gateSentences.prefix { $0 != "explain this slide" }, asksNot = gateSentences.drop { $0 != "explain this slide" }
check(asks.count == 22 && asksNot.count == 17, "the sentences are all there")
for sentence in asks { check(Tags.userAskedToMark(sentence), "asks for marks: \(sentence)") }
check(asks.allSatisfy { Tags.userAskedToDrawOnScreen($0) == $0.hasPrefix("draw") }, "drawing around something on the screen is a mark")
// A new drawing goes to the drawing window whatever else it mentions; see where the app asks both.
for sentence in asksNot { check(sentence.hasPrefix("draw") ? !Tags.userAskedToDrawOnScreen(sentence) : !Tags.userAskedToMark(sentence), "does not ask for marks: \(sentence)") }

// MARK: The instructions, the same bytes on both platforms
let instructions = Tags.markPromptSection + "\n\n" + Tags.markRequestSection
check(instructions.split(whereSeparator: \.isWhitespace).count < 260, "the instructions stay under 260 words")
check(Kind.allCases.allSatisfy { Tags.markPromptSection.contains("[MARK:\($0.rawValue):") }, "every kind is explained")
check(["right after the sentence", "one to three words", "only what is visible", "at most eight marks", "steps in order", "connect two things", "over text", "only when asked to look at one place", "user's own work", "never mark and point at the same thing"].allSatisfy(Tags.markPromptSection.contains), "the rules are all there")
check(!instructions.contains("\u{2014}") && !Tags.preferMarksNote.contains("\u{2014}") && Tags.markPromptSection.hasPrefix("\n\nmarking the screen:"), "plain punctuation, and a section of its own")

/// The words between a constant's triple quotes in a source file, without its indentation.
func literal(_ name: String, in source: String) -> String? {
    guard let start = source.range(of: "\(name) = \"\"\"\n"), let end = source.range(of: "\n *\"\"\"", options: .regularExpression, range: start.upperBound..<source.endIndex) else { return nil }
    let indent = source[end].filter { $0 == " " }.count
    return source[start.upperBound..<end.lowerBound].components(separatedBy: "\n").map { String($0.dropFirst(indent)) }.joined(separator: "\n")
}
func source(_ path: String) -> String? { try? String(contentsOfFile: path, encoding: .utf8).replacingOccurrences(of: "\r\n", with: "\n") }
if let windows = source("windows/src/Thambi.Core/Tags/TimedTags.cs") {
    check(literal("MarkPromptSection", in: windows) == Tags.markPromptSection, "Windows sends the same marking instructions")
    check(literal("MarkRequestSection", in: windows) == Tags.markRequestSection, "Windows sends the same marking request")
    check(literal("PreferMarksNote", in: windows) == Tags.preferMarksNote, "Windows sends the same note for \"prefer marks\"")
} else { check(false, "the Windows tags are there to compare") }
check(literal("static let markPromptSection", in: source("leanring-buddy/SpeechTimedTags.swift") ?? "") == Tags.markPromptSection, "the comparison reads a literal as the compiler does")

// MARK: Colours
let pairs: [(String, MarkPalette.Pair)] = [("yellow", MarkPalette.yellow), ("blue", MarkPalette.blue), ("pink", MarkPalette.pink), ("green", MarkPalette.green), ("tick", MarkPalette.tick), ("cross", MarkPalette.cross)]
check(MarkPalette.yellow == .init(onLight: "#F5B800", onDark: "#FFD60A") && MarkPalette.edge == "#1A1400" && MarkPalette.pen == "#F26B1D" && MarkOptions().color == .yellow, "yellow is Thambi's highlight colour")
check(near(MarkPalette.contrast("#000000", "#FFFFFF"), 21) && near(MarkPalette.contrast("#777777", "#FFFFFF"), 4.4781, 0.001), "contrast is worked out as WCAG does")
for (name, pair) in pairs {
    check(MarkPalette.contrast(MarkPalette.edge, pair.onLight) >= 4.5 && MarkPalette.contrast(MarkPalette.edge, pair.onDark) >= 4.5, "words on \(name) can be read")
    check(MarkPalette.luminance(pair.onDark) > MarkPalette.luminance(pair.onLight), "\(name) is brighter on dark places")
    // A line shows when it, or the edge beside it, stands out from the page, or the two from each other.
    let weakest = (0...255).map { grey -> Double in
        let page = MarkPalette.hex(red: Double(grey), green: Double(grey), blue: Double(grey))
        let line = pair.value(isOnLight: MarkPalette.isLight(Double(grey) / 255)), edge = MarkPalette.mixed(page, with: MarkPalette.edge, amount: MarkPalette.edgeOpacity)
        return max(MarkPalette.contrast(line, page), MarkPalette.contrast(edge, page), MarkPalette.contrast(line, edge))
    }.min() ?? 0
    check(weakest >= 3, "\(name) shows on every page from black to white, at least \(weakest) to 1")
}
for color in MarkColor.allCases {
    let light = MarkPalette.ink(for: .highlight, options: MarkOptions(color: color), isOnLight: true), dark = MarkPalette.ink(for: .highlight, options: MarkOptions(color: color), isOnLight: false)
    check(MarkPalette.contrast(MarkPalette.mixed("#000000", with: light.color, amount: light.fillOpacity), MarkPalette.mixed("#FFFFFF", with: light.color, amount: light.fillOpacity)) >= 4.5
        && MarkPalette.contrast(MarkPalette.mixed("#FFFFFF", with: dark.color, amount: dark.fillOpacity), MarkPalette.mixed("#000000", with: dark.color, amount: dark.fillOpacity)) >= 4.5, "text under the \(color.rawValue) band can still be read")
}
check(MarkPalette.isLight(nil) && MarkPalette.isLight(0.95) && !MarkPalette.isLight(0.1) && !MarkPalette.isLight(0.5), "the deeper colour on light places and when there is no picture")
let plainInk = MarkPalette.ink(for: .box, options: MarkOptions(), isOnLight: true), strongInk = MarkPalette.ink(for: .box, options: MarkOptions(), isOnLight: true, increaseContrast: true)
check(plainInk.lineWidth == 4 && plainInk.edgeWidth == 7 && plainInk.edgeOpacity == 0.65 && plainInk.penTipWidth == 7, "a line of 4 over an edge of 7")
check(strongInk.lineWidth == 6 && strongInk.edgeWidth == 10.5 && strongInk.edgeOpacity == 1, "high contrast: half as thick again, and the edge at full strength")
check(near(MarkPalette.ink(for: .box, options: MarkOptions(line: .thick), isOnLight: true).lineWidth, 5.4) && near(MarkPalette.ink(for: .box, options: MarkOptions(line: .thin), isOnLight: true).lineWidth, 3.2), "thin and thick lines")
check(MarkPalette.ink(for: .highlight, options: MarkOptions(), isOnLight: true).fillOpacity == 0.38 && MarkPalette.ink(for: .highlight, options: MarkOptions(), isOnLight: false).fillOpacity == 0.45, "the band is stronger on dark places")
check(MarkPalette.ink(for: .tick, options: MarkOptions(color: .pink), isOnLight: true).color == MarkPalette.tick.onLight, "right and wrong keep their own colours")
check(MarkPalette.ink(for: .spotlight, options: MarkOptions(), isOnLight: true).at(MarkFrame(drawn: 0.5)).dimOpacity == 0.225, "a spotlight dims the rest as it is drawn")
if let tokens = source("windows/src/Thambi.Core/Design/DesignTokens.cs") {
    let expected = [("HighlightYellow", MarkPalette.yellow), ("HighlightBlue", MarkPalette.blue), ("HighlightPink", MarkPalette.pink), ("HighlightGreen", MarkPalette.green), ("HighlightTick", MarkPalette.tick), ("HighlightCross", MarkPalette.cross)]
        .flatMap { [($0.0, $0.1.onDark), ($0.0 + "Deep", $0.1.onLight)] } + [("HighlightEdge", MarkPalette.edge), ("PenOrange", MarkPalette.pen), ("PenEdge", MarkPalette.penEdge)]
    for (name, value) in expected { check(tokens.contains("const string \(name) = \"\(value)\";"), "Windows has the same \(name)") }
} else { check(false, "the Windows colours are there to compare") }

// MARK: Movement
check(near(MarkMotion.drawDuration(length: 0), 0.3) && near(MarkMotion.drawDuration(length: 700), 0.75) && near(MarkMotion.drawDuration(length: 5000), 0.9) && near(MarkMotion.drawDuration(length: .nan), 0.3), "longer lines take longer, within limits")
check(near(MarkMotion.inOut(0.25), 0.125) && near(MarkMotion.inOut(0.5), 0.5) && near(MarkMotion.inOut(0.75), 0.875) && near(MarkMotion.out(0.5), 0.875), "the two curves")
let still = MarkTimeline(startsAt: 10, length: 700)
check(still.frame(at: 9.9).drawn == 0 && near(still.frame(at: 10.375).drawn, 0.5) && still.frame(at: 10.375).showsPenTip && still.frame(at: 10.375).labelOpacity == 0, "half drawn half-way, with the pen on it and no label yet")
check(near(still.frame(at: 10.975).lineScale, 1.6) && near(still.frame(at: 11.2).lineScale, 1) && near(still.frame(at: 11.425).lineScale, 1.6) && still.frame(at: 11.7) == MarkFrame(), "two pulses, then perfectly still")
check(!still.isSettled(at: 11.6) && still.isSettled(at: 11.66), "nothing has to be drawn again after the second pulse")
check(MarkMotion.pulseDuration >= 1.0 / 3, "never more than three flashes a second")
let calm = MarkTimeline(startsAt: 10, length: 700, reduceMotion: true)
check(calm.frame(at: 10) == MarkFrame(lineScale: 1.25) && calm.isSettled(at: 10) && calm.revisited(at: 12) == calm, "reduce motion: the finished shape at once, thicker, and it never moves")
check(calm.leaving(at: 12).frame(at: 12) == MarkFrame(lineScale: 1.25, opacity: 0) && calm.leaving(at: 12).isGone(at: 12), "reduce motion: it is simply gone")
let leaving = still.leaving(at: 20)
check(near(leaving.frame(at: 20.125).opacity, 0.5) && near(leaving.frame(at: 20.125).scale, 0.985) && !leaving.isGone(at: 20.2) && leaving.isGone(at: 20.26) && !still.isGone(at: 99), "leaving fades and shrinks a little")
let quiet = still.emphasised(0.55, at: 15)
check(near(quiet.frame(at: 15.1).opacity, 0.775) && near(quiet.frame(at: 15.3).opacity, 0.55) && !quiet.isSettled(at: 15.1) && quiet.isSettled(at: 15.21), "earlier marks go faint")
check((0...400).map { still.revisited(at: 11).frame(at: 10 + Double($0) / 100).lineScale }.adjacentPairs().allSatisfy { abs($0 - $1) < 0.05 }, "a second look during a pulse never makes the line jump")
check(near(MarkMotion.pointerBob(at: 0.25, reduceMotion: false), 7) && MarkMotion.pointerBob(at: 0.25, reduceMotion: true) == 0 && MarkMotion.pointerBob(at: 1.2, reduceMotion: false) == 0 && MarkMotion.pointerIsSettled(at: 1, reduceMotion: false), "the pointer arrow bobs twice and rests")

// MARK: Shapes
let box = MarkShape(mark(.box, 100, 100, 300, 80))
check(near(box.bounds, CGRect(x: 95, y: 95, width: 310, height: 90)) && near(box.length, 2 * (310 + 90) - 8 * 8 + 16 * Double.pi, 0.3) && near(box.start, CGPoint(x: 103, y: 95)), "a box with 5 points of air and round corners")
check(near(MarkShape(mark(.circle, 200, 200, 60, 60)).bounds, CGRect(x: 194, y: 194, width: 72, height: 72)), "a circle with 6 points of air")
check(near(MarkShape(mark(.box, 0, 0, 1440, 900)).bounds, CGRect(x: 4, y: 4, width: 1432, height: 892)), "a box around the whole screen can still be seen")
let bracket = MarkShape(mark(.bracket, 100, 200, 300, 90)), crowded = MarkShape(mark(.bracket, 6, 200, 300, 90))
check(near(bracket.bounds, CGRect(x: 88, y: 198, width: 8, height: 94)) && bracket.strokes[0][0].x > bracket.bounds.minX, "a bracket on the left, its arms toward the lines")
check(crowded.bounds.minX > 306 && crowded.strokes[0][0].x < crowded.bounds.maxX, "on the right when there is no room on the left")
let straightArrow = MarkShape(arrow(CGPoint(x: 100, y: 100), CGPoint(x: 160, y: 100))), bentArrow = MarkShape(arrow(CGPoint(x: 100, y: 400), CGPoint(x: 600, y: 400), bend: 0.1))
check(straightArrow.strokes.count == 2 && straightArrow.strokes[0] == [CGPoint(x: 100, y: 100), CGPoint(x: 160, y: 100)] && straightArrow.strokes[1][1] == CGPoint(x: 160, y: 100), "a straight shaft, then the head through its tip")
let headStart = 160 - 16 * cos(Double.pi / 6)
check(near(straightArrow.strokes[1][0], CGPoint(x: headStart, y: 108)) && near(straightArrow.strokes[1][2], CGPoint(x: headStart, y: 92)), "the head opens 30 degrees to each side")
check(near(bentArrow.strokes[0][12], CGPoint(x: 350, y: 350)) && near(bentArrow.strokes[0][24], CGPoint(x: 600, y: 400)), "a bent arrow going right bows upward by a tenth of its length")
check(MarkShape(mark(.number, 0, 0)).bounds.minX >= 4 && MarkShape(mark(.cross, 1440, 900)).bounds.maxX <= 1436, "a badge or a cross at the corner stays whole")
let half = box.drawn(to: 0.5)
check(near(half.reduce(0) { $0 + MarkShape.length(of: $1) }, box.length / 2) && near(box.penTip(at: 0.5), half[0][half[0].count - 1]) && box.drawn(to: 0).isEmpty && box.drawn(to: 1) == box.strokes, "half a line is half as long, and the pen is at its end")
check(MarkShape(mark(.cross, 300, 300)).drawn(to: 0.75).count == 2, "the second stroke comes after the first")
let band = MarkShape(mark(.highlight, 100, 300, 260, 22))
check(near(band.bounds, CGRect(x: 98, y: 298, width: 264, height: 26)) && near(band.penTip(at: 0.5), CGPoint(x: 230, y: 311)) && band.fill(to: 0.5).allSatisfy { $0.x <= 230.001 } && band.strokes[0].allSatisfy { $0.y == 324 }, "a band is filled from left to right, with a line along its bottom")
check(near(MarkShape.point(on: .init(from: .zero, to: CGPoint(x: 1000, y: 0), bend: 0.1), at: 0.5).y, -60), "a long arrow never bows out further than 60")
var fitted = mark(.box, 100, 100, 300, 80); fitted.fitsExactly = true
check(near(MarkShape(fitted).bounds, CGRect(x: 100, y: 100, width: 300, height: 80)), "no more air around a region that already fits")
let kinds: [ScreenMark] = [mark(.box, 100, 100, 300, 80), mark(.underline, 100, 200, 240), mark(.circle, 200, 200, 60, 60), mark(.highlight, 100, 300, 260, 22), arrow(CGPoint(x: 100, y: 100), CGPoint(x: 400, y: 300), bend: 0.1),
                             mark(.number, 400, 300), mark(.bracket, 100, 200, 300, 90), mark(.spotlight, 500, 300, 300, 200), mark(.tick, 700, 500), mark(.cross, 700, 500)]
check(kinds.map(\.kind) == Kind.allCases.sorted { a, b in (kinds.firstIndex { $0.kind == a } ?? 99) < (kinds.firstIndex { $0.kind == b } ?? 99) } && kinds.count == Kind.allCases.count, "every kind is looked at below")
for one in kinds {
    let exact = MarkShape(one), byHand = MarkShape(one, style: .handDrawn)
    /// How far a point is from the nearest part of a line.
    func away(_ point: CGPoint, _ lines: [[CGPoint]]) -> Double {
        lines.flatMap { line in zip(line, line.dropFirst()).map { a, b -> Double in
            let long = pow(b.x - a.x, 2) + pow(b.y - a.y, 2), part = long > 0 ? max(0, min(1, ((point.x - a.x) * (b.x - a.x) + (point.y - a.y) * (b.y - a.y)) / long)) : 0
            return hypot(point.x - a.x - (b.x - a.x) * part, point.y - a.y - (b.y - a.y) * part)
        } }.min() ?? 99
    }
    check(byHand == MarkShape(one, style: .handDrawn), "\(one.kind.rawValue): the same hand in every frame")
    check(byHand.strokes.flatMap { $0 }.allSatisfy { away($0, exact.strokes) <= 1.55 } && byHand.strokes != exact.strokes, "\(one.kind.rawValue): by hand, but never more than 1.5 points off")
}
let handCircle = MarkShape(mark(.circle, 200, 200, 60, 60), style: .handDrawn).strokes[0]
check(near(atan2(handCircle[handCircle.count - 1].x - 230, 230 - handCircle[handCircle.count - 1].y) * 180 / .pi, 12, 2.5), "a circle by hand runs about 12 degrees past its start")
check(MarkShape(mark(.box, 100, 100, 300, 80), style: .handDrawn) != MarkShape(mark(.box, 101, 100, 300, 80), style: .handDrawn), "two marks do not waver alike")
// Labels: on the screen, and never over what is marked, wherever the mark is.
for kind in Kind.allCases where kind != .arrow {
    var isGood = true
    for x in stride(from: 0.0, through: 1400, by: 100) { for y in stride(from: 0.0, through: 880, by: 80) {
        let one = mark(kind, x, y, [.number, .tick, .cross].contains(kind) ? 0 : 120, [.number, .tick, .cross, .underline].contains(kind) ? 0 : 40)
        for place in 0..<4 {
            var placed = one; placed.labelPlace = place
            let shape = MarkShape(placed), label = shape.labelRect(for: CGSize(width: 96, height: 21), on: screen.size)
            if !screen.insetBy(dx: 3, dy: 3).contains(label) || label.intersects(shape.bounds.insetBy(dx: 1, dy: 1)) { isGood = false }
        }
    } }
    check(isGood, "\(kind.rawValue): its label is always beside it and on the screen")
}
check(near(bentArrow.labelRect(for: CGSize(width: 60, height: 20), on: screen.size), CGRect(x: 320, y: 324, width: 60, height: 20), 0.01), "an arrow's label stands on the outer side of its bend")

// MARK: From the tag to the screen
let two = [MarkScreen(displayFrame: CGRect(x: 0, y: 0, width: 1440, height: 900), pixelSize: CGSize(width: 1152, height: 720), isCursorScreen: true), MarkScreen(displayFrame: CGRect(x: 1440, y: 200, width: 1920, height: 1080), pixelSize: CGSize(width: 1152, height: 648), isCursorScreen: false)]
func placed(_ text: String) -> ScreenMark? { if case .mark(let tag)? = events("a. " + text).first { return MarkPlacing.place(tag, on: two) }; return nil }
check(placed("[MARK:box:80,80,320,160:loop]").map { near($0.localRect, CGRect(x: 100, y: 100, width: 300, height: 100)) && near($0.globalRect, CGRect(x: 100, y: 700, width: 300, height: 100)) && $0.label == "loop" && $0.isOnLight && $0.fingerprint.isEmpty } == true, "a box lands where it did before")
check(placed("[MARK:box:320,160,80,80]").map { near($0.localRect, CGRect(x: 100, y: 100, width: 300, height: 100)) } == true, "corners in any order")
check(placed("[MARK:underline:80,80,320,160]").map { near($0.localRect, CGRect(x: 100, y: 200, width: 300, height: 0)) } == true, "an underline lies at its lower end")
check(placed("[MARK:circle:120,60,30:x:screen2]").map { near($0.localRect, CGRect(x: 150, y: 50, width: 100, height: 100)) && $0.displayFrame.minX == 1440 && near($0.globalRect, CGRect(x: 1590, y: 1130, width: 100, height: 100)) } == true, "the second screen has its own scale and place")
check(placed("[MARK:box:0,0,20000,20000]").map { near($0.localRect, CGRect(x: 0, y: 0, width: 1440, height: 900)) } == true, "a place off the picture is moved to its edge")
check(placed("[MARK:arrow:80,80,320,160:calls]").map { $0.arrow == .init(from: CGPoint(x: 100, y: 100), to: CGPoint(x: 400, y: 200)) && near($0.localRect, CGRect(x: 100, y: 100, width: 300, height: 100)) } == true, "an arrow keeps its direction, and is straight when nothing is known about its way")
check(["box:10,10,13,90", "highlight:10,10,13,90", "underline:10,10,13,10", "spotlight:10,10,13,90", "arrow:10,10,18,14"].allSatisfy { placed("[MARK:\($0)]") == nil }, "what is too small to see is not drawn")
check(placed("[MARK:arrow:10,10,20,10]") != nil && placed("[MARK:box:10,10,14,90]") != nil, "just large enough is drawn")
check(MarkPlacing.place(.init(kind: .box, numbers: [1, 2, 30, 40], label: "", screenNumber: nil), on: []) == nil && MarkPlacing.place(.init(kind: .box, numbers: [1, 2], label: "", screenNumber: nil), on: two) == nil, "no screen, or a tag that was not read here: nothing, and no crash")
let page = Picture.all[0].screen(), dark = Picture.all[1].screen()
func on(_ screen: MarkScreen, _ kind: Kind, _ numbers: [Double], label: String = "") -> ScreenMark { MarkPlacing.place(.init(kind: kind, numbers: numbers, label: label, screenNumber: nil), on: [screen])! }
check(on(page, .box, [80, 80, 520, 160]).isOnLight && !on(dark, .box, [80, 80, 520, 160]).isOnLight && !on(dark, .highlight, [80, 80, 520, 160]).isOnLight, "deeper on a light page, brighter on a dark one")
check(on(page, .arrow, [60, 90, 560, 92]).arrow?.bend == 0.1 && on(page, .arrow, [560, 92, 60, 90]).arrow?.bend == -0.1 && on(page, .arrow, [900, 560, 1100, 700]).arrow?.bend == 0, "an arrow bows up and over a line of text, and is straight over an empty place")
/// A screen of 1000 by 1000 points in cells of 20, busy where asked.
func grid(_ isBusy: (Int) -> Bool) -> ScreenBusynessMap { ScreenBusynessMap(density: (0..<2500).map { isBusy($0 / 50) ? 1 : 0 }, columnCount: 50, rowCount: 50, screenSizeInPoints: CGSize(width: 1000, height: 1000)) }
func bend(_ map: ScreenBusynessMap, to end: Double = 800) -> Double { MarkPlacing.bend(from: CGPoint(x: 200, y: 500), to: CGPoint(x: end, y: 500), layoutMap: map) }
check(bend(grid { _ in true }) == 0 && bend(grid { _ in false }) == 0, "bending is no use where everything is busy, and not needed where nothing is")
check(bend(grid { $0 >= 24 }) == 0.1 && bend(grid { $0 <= 25 }) == -0.1, "it bows to the calmer side")
check(bend(grid { $0 >= 24 }, to: 315) == 0 && MarkPlacing.bend(from: .zero, to: CGPoint(x: 500, y: 0), layoutMap: nil) == 0, "a short arrow is always straight, and so is one with nothing known about its way")

// MARK: Brightness
let checkered = ScreenBrightness(cells: [0, 255, 255, 0], columns: 2, rows: 2, screenSize: CGSize(width: 100, height: 100))!
check(near(checkered.mean(in: CGRect(x: 0, y: 0, width: 100, height: 100))!, 0.5) && checkered.mean(in: CGRect(x: 60, y: 10, width: 10, height: 10)) == 1 && checkered.mean(in: CGRect(x: 200, y: 0, width: 10, height: 10)) == nil, "the average brightness of an area, and none off the screen")
check(ScreenBrightness(cells: [1, 2, 3], columns: 2, rows: 2, screenSize: CGSize(width: 1, height: 1)) == nil && ScreenBrightness(cells: [1], columns: 1, rows: 1, screenSize: .zero) == nil, "a grid that does not add up is refused")
let flat = [UInt8](repeating: 200, count: 128), brighter = flat.map { $0 + 30 }, striped = flat.indices.map { $0 % 2 == 0 ? UInt8(200) : 190 }
check(!MarkPersistence.looksDifferent(flat, flat) && !MarkPersistence.looksDifferent(flat, brighter) && MarkPersistence.looksDifferent(flat, striped) && MarkPersistence.looksDifferent(flat, flat.map { $0 - 60 }), "a tint is the same page, other words or a dark page are not")
check(!MarkPersistence.looksDifferent([], flat) && !MarkPersistence.looksDifferent(flat, []), "with nothing to compare nothing is claimed")

// MARK: How long marks stay
var board = MarkBoard()
func counted(_ y: Double, _ label: String = "") -> ScreenMark { mark(.number, 100, y, label: label) }
board.questionAsked(keep: .untilCleared, at: 0)
for index in 0..<25 { board.show(counted(20 + Double(index) * 30), options: MarkOptions(), reduceMotion: true, at: Double(index)) }
check(board.marks.filter { !$0.isLeaving }.count == 20 && board.marks.filter { !$0.isLeaving }.first?.number == 6 && board.newest?.number == 25, "at most twenty, the oldest go first")
board.removeGone(at: 30)
check(board.marks.count == 20 && board.isShowing, "marks that left are forgotten")
board.clear(at: 31); board.questionAsked(keep: .untilCleared, at: 32); board.show(counted(50), options: MarkOptions(), reduceMotion: true, at: 33)
check(board.newest?.number == 1, "after clearing, numbers start again")
check(MarkBoard().isSettled(at: 0) && !MarkBoard().isShowing && MarkBoard().chipTitle(keep: .untilCleared) == nil && MarkBoard().note(on: two, keep: .untilCleared) == nil, "an empty board has nothing to say")
check(MarkPersistence.turnsThePage(keyCode: 124) && MarkPersistence.turnsThePage(keyCode: 49) && MarkPersistence.turnsThePage(keyCode: 121) && !MarkPersistence.turnsThePage(keyCode: 0) && !MarkPersistence.turnsThePage(keyCode: 53), "arrow, space and page down turn a slide, a letter and Escape do not")
check(MarkPage(windowNumber: 1, windowFrame: screen, displays: [screen]).fillsAScreen && !MarkPage(windowNumber: 1, windowFrame: screen.insetBy(dx: 0, dy: 20), displays: [screen]).fillsAScreen, "only a window over the whole screen is a slideshow")
var second = MarkBoard()
second.questionAsked(keep: .untilCleared, at: 0)
second.show(mark(.box, 10, 20, 100, 50, label: "a \"quoted\"\nlabel"), options: MarkOptions(), reduceMotion: false, at: 1)
check(second.note(on: [MarkScreen(displayFrame: screen, pixelSize: CGSize(width: 1152, height: 720), isCursorScreen: true)], keep: .untilCleared)?.contains("box \"a quoted label\" from (8,16) to (88,56). they stay there.)") == true, "the note says where a mark is in the new picture's pixels")
check(second.note(on: [MarkScreen(displayFrame: screen.offsetBy(dx: 5000, dy: 0), pixelSize: CGSize(width: 1152, height: 720), isCursorScreen: true)], keep: .untilCleared) == nil, "a mark on a screen that is gone is left out")

// MARK: The student's pen
let ring = (0...60).map { CGPoint(x: 300 + 80 * sin(Double($0) / 60 * 2 * .pi), y: 200 + 50 * cos(Double($0) / 60 * 2 * .pi)) }
check(SketchShapes.form(of: ring) == .circle && ScreenSketchRules.isLoop(SketchShapes.cleaned(ring)), "a ring is a circle, and stays a loop")
check(near(ScreenSketchRules.boundingRect(of: SketchShapes.cleaned(ring)), ScreenSketchRules.boundingRect(of: ring), 0.2), "the clean circle is as large as the drawn one")
check(SketchShapes.straightened([CGPoint(x: 0, y: 0), CGPoint(x: 50, y: 40), CGPoint(x: 200, y: 9)]) == [.zero, CGPoint(x: 200, y: 0)] && SketchShapes.straightened([.zero, CGPoint(x: 100, y: 60)]) == [.zero, CGPoint(x: 100, y: 60)], "Shift makes a straight line, level when it nearly is")
check(ScreenSketchRules.finished([CGPoint(x: 1, y: 1), CGPoint(x: 2, y: 1), CGPoint(x: 2, y: 2)]) == nil && ScreenSketchRules.finished(ring, isStraight: true) == nil, "a click is nothing, and neither is a straight line back to its start")

// MARK: What is painted
paintingChecks()

// MARK: The shared table
let path = "Tests/fixtures/marks/table.json", table = markTable()
if ProcessInfo.processInfo.environment["WRITE_MARK_TABLE"] == "1" {
    try! FileManager.default.createDirectory(atPath: "Tests/fixtures/marks", withIntermediateDirectories: true)
    try! table.written().write(toFile: path, atomically: true, encoding: .utf8)
    print("wrote \(path)")
}
if let data = FileManager.default.contents(atPath: path), let read = try? JSONSerialization.jsonObject(with: data) {
    let found = table.difference(from: read)
    check(found == nil, "the rules give what the shared table says \(found ?? "")")
} else { check(false, "the shared table can be read") }

checkHeldKeys()

print(failures == 0 ? "ALL \(passes) PASSED" : "\(failures) FAILED, \(passes) passed")
exit(failures == 0 ? 0 : 1)

extension Array {
    func adjacentPairs() -> [(Element, Element)] { Swift.zip(self, dropFirst()).map { ($0, $1) } }
}
