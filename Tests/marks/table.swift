//
//  The shared table for marks: what the Mac's rules give for a few hundred inputs. The Windows
//  tests (Thambi.Core.Tests/MarkTableTests.cs) read the same file, so both platforms are held to
//  the same numbers. main.swift compares the rules with the file; run the suite with
//  WRITE_MARK_TABLE=1 to write the file anew after a rule was changed on purpose.
//

import CoreGraphics
import Foundation

/// JSON in a fixed order, so a changed rule shows as a small difference in the file.
enum Json {
    case number(Double), text(String), flag(Bool), none, list([Json]), record([(String, Json)])

    static func numbers(_ values: [Double]) -> Json { .list(values.map { .number($0) }) }

    /// Numbers with four decimals; every item of a long list on its own line.
    func written(_ depth: Int = 0) -> String {
        let indent = String(repeating: " ", count: depth + 1)
        switch self {
        case .number(let value):
            let text = String(format: "%.4f", value).replacingOccurrences(of: #"\.?0+$"#, with: "", options: .regularExpression)
            return text == "-0" ? "0" : text
        case .text(let value):
            let data = try! JSONSerialization.data(withJSONObject: [value], options: [.withoutEscapingSlashes])
            return String(String(decoding: data, as: UTF8.self).dropFirst().dropLast())
        case .flag(let value): return value ? "true" : "false"
        case .none: return "null"
        case .list(let items):
            let isLong = depth < 3 && items.contains { if case .record = $0 { return true }; if case .list = $0 { return true }; return false }
            return isLong ? "[\n" + items.map { indent + $0.written(depth + 1) }.joined(separator: ",\n") + "\n" + String(indent.dropLast()) + "]"
                : "[" + items.map { $0.written(9) }.joined(separator: ", ") + "]"
        case .record(let fields):
            return depth == 0 ? "{\n" + fields.map { "\"\($0.0)\": " + $0.1.written(1) }.joined(separator: ",\n") + "\n}\n"
                : "{" + fields.map { "\"\($0.0)\": " + $0.1.written(9) }.joined(separator: ", ") + "}"
        }
    }

    /// The first place where this and what was read from the file differ, or nil.
    func difference(from read: Any?, at place: String = "") -> String? {
        switch self {
        case .number(let value):
            guard let other = read as? NSNumber, abs(other.doubleValue - value) <= 0.0002 else { return "\(place): \(value), in the file \(read ?? "nothing")" }
        case .text(let value):
            guard let other = read as? String, other == value else { return "\(place): \(value), in the file \(read ?? "nothing")" }
        case .flag(let value):
            guard let other = read as? NSNumber, other.boolValue == value else { return "\(place): \(value), in the file \(read ?? "nothing")" }
        case .none:
            guard read is NSNull else { return "\(place): nothing, in the file \(read ?? "nothing")" }
        case .list(let items):
            guard let others = read as? [Any], others.count == items.count else { return "\(place): \(items.count) items, in the file \((read as? [Any])?.count ?? -1)" }
            for (index, item) in items.enumerated() { if let found = item.difference(from: others[index], at: "\(place)[\(index)]") { return found } }
        case .record(let fields):
            guard let others = read as? [String: Any], others.count == fields.count else { return "\(place): other fields" }
            for (name, value) in fields { if let found = value.difference(from: others[name], at: place + "." + name) { return found } }
        }
        return nil
    }
}

func list(_ rect: CGRect) -> Json { .numbers([rect.minX, rect.minY, rect.width, rect.height]) }
func list(_ point: CGPoint) -> Json { .numbers([point.x, point.y]) }

typealias Kind = SpeechTimedTags.MarkKind

// MARK: - Pictures

/// A made-up grey page: paper with blocks of "text" on it, with gaps between the words and lines of
/// different lengths. Both platforms paint it the same way.
struct Picture {
    var paper: UInt8 = 250
    var ink: UInt8 = 30
    var text: [[Int]] = []
    static let width = 576, height = 360

    var pixels: [UInt8] {
        var pixels = [UInt8](repeating: paper, count: Self.width * Self.height)
        for block in text {
            let left = block[0], top = block[1], words = block[4]
            for y in 0..<block[3] where y % 12 < 7 {
                let line = y / 12, long = block[2] - (line * 37 + words * 29) % 5 * block[2] / 12
                for x in 0..<long where (x / 5 * 31 + line * 17 + words * 13) % 9 > 1 && (x * 7 + y * 3 + x / 5 * 5) % 11 < 4 {
                    pixels[(top + y) * Self.width + left + x] = ink
                }
            }
        }
        return pixels
    }

    /// As the question sees it: a screen of 1440 by 900 points, sent as 1152 by 720 pixels.
    func screen(at origin: CGPoint = .zero, isCursorScreen: Bool = true) -> MarkScreen {
        let size = CGSize(width: 1440, height: 900)
        return MarkScreen(
            displayFrame: CGRect(origin: origin, size: size), pixelSize: CGSize(width: 1152, height: 720), isCursorScreen: isCursorScreen,
            layoutMap: ScreenBusynessMap(grayscalePixels: pixels, width: Self.width, height: Self.height, screenSizeInPoints: size)
        )
    }

    var json: Json { .record([("paper", .number(Double(paper))), ("ink", .number(Double(ink))), ("text", .list(text.map { .numbers($0.map(Double.init)) }))]) }

    // x, y, width, height and a number that varies the words, in pixels of the picture.
    static let all = [
        Picture(text: [[40, 40, 220, 84, 0], [320, 40, 200, 84, 3], [40, 200, 480, 36, 5]]),
        Picture(paper: 20, ink: 225, text: [[40, 40, 220, 84, 0], [320, 40, 200, 84, 3], [40, 200, 480, 36, 5]]),
        // The same layout with other words, and an emptier page.
        Picture(text: [[40, 40, 220, 84, 6], [320, 40, 200, 84, 9], [40, 200, 480, 36, 1]]),
        Picture(text: [[60, 280, 100, 24, 2]])
    ]
}

// MARK: - The table

func markTable() -> Json {
    .record([
        ("about", .text("Marks over the screen, worked out by the Mac's rules (Tests/marks). Every port must give the same numbers, to 0.0002. Points from the top left.")),
        ("draw_duration", .list([0, 20, 70, 140, 350, 700, 910, 2000].map { .numbers([$0, MarkMotion.drawDuration(length: $0)]) })),
        ("curves", .list([-1, 0, 0.1, 0.25, 0.5, 0.6, 0.75, 0.9, 1, 3].map { .numbers([$0, MarkMotion.out($0), MarkMotion.inOut($0)]) })),
        ("pointer", .list([-0.1, 0, 0.125, 0.25, 0.4, 0.5, 0.75, 0.99, 1, 4].map {
            .list([.number($0), .number(MarkMotion.pointerBob(at: $0, reduceMotion: false)), .flag(MarkMotion.pointerIsSettled(at: $0, reduceMotion: false))])
        })),
        ("timelines", .list(timelines())),
        ("shapes", .list(shapes())),
        ("inks", .list(inks())),
        ("tags", .list(tags())),
        ("gate", .list(gateSentences.map { .list([.text($0), .flag(SpeechTimedTags.userAskedToMark($0)), .flag(SpeechTimedTags.userAskedToDrawOnScreen($0))]) })),
        ("pictures", .list(Picture.all.map(\.json))),
        ("brightness", .list(brightness())),
        ("places", .list(places())),
        ("different", .list(differences())),
        ("snapping", .list(snapping())),
        ("strokes", .list(strokes())),
        ("board", .list(boardStories()))
    ])
}

private func timelines() -> [Json] {
    typealias Change = (what: String, at: Double, value: Double)
    let times = [0, 0.05, 0.2, 0.375, 0.6, 0.75, 0.8, 0.86, 0.9, 0.975, 1.1, 1.2, 1.3, 1.425, 1.65, 1.8, 2, 2.2, 2.65, 3, 3.1, 3.2, 3.25, 5]
    func line(_ name: String, length: Double, blinks: Bool = true, reduceMotion: Bool = false, startsAt: Double = 0, _ changes: [Change] = []) -> Json {
        var line = MarkTimeline(startsAt: startsAt, length: length, blinks: blinks, reduceMotion: reduceMotion)
        for change in changes {
            switch change.what {
            case "startingNow": line = line.startingNow(at: change.at)
            case "revisited": line = line.revisited(at: change.at)
            case "emphasised": line = line.emphasised(change.value, at: change.at)
            default: line = line.leaving(at: change.at)
            }
        }
        return .record([
            ("name", .text(name)), ("length", .number(length)), ("blinks", .flag(blinks)), ("reduce_motion", .flag(reduceMotion)), ("starts_at", .number(startsAt)),
            ("changes", .list(changes.map { .list([.text($0.what), .number($0.at), .number($0.value)]) })),
            ("frames", .list(times.map { time in
                let frame = line.frame(at: time)
                return .list([.number(time), .number(frame.drawn), .flag(frame.showsPenTip), .number(frame.labelOpacity), .number(frame.lineScale), .number(frame.brightness),
                              .number(frame.opacity), .number(frame.scale), .flag(line.isSettled(at: time)), .flag(line.isGone(at: time))])
            }))
        ])
    }
    return [
        line("drawn, two pulses, still", length: 700),
        line("a short one", length: 10),
        line("no blinking", length: 700, blinks: false),
        line("reduce motion", length: 700, reduceMotion: true, startsAt: 0.2),
        line("starts when the buddy arrives", length: 350, startsAt: 0.8),
        line("the buddy went on to the next mark", length: 350, startsAt: 0.8, [("startingNow", 0.2, 0)]),
        line("looked at again when still", length: 70, [("revisited", 2, 0)]),
        line("looked at again during a pulse", length: 70, [("revisited", 0.6, 0)]),
        line("looked at again while it is drawn", length: 700, [("revisited", 0.375, 0)]),
        line("faint, then clear again half-way", length: 70, blinks: false, [("emphasised", 1.1, 0.55), ("emphasised", 1.2, 1)]),
        line("faint, from another page, then leaving", length: 70, blinks: false, [("emphasised", 0.8, 0.55), ("emphasised", 1.8, 0.35), ("leaving", 3, 0), ("leaving", 3.1, 0)]),
        line("leaves while it is drawn", length: 910, [("leaving", 0.6, 0)]),
        line("leaves before it was drawn", length: 70, startsAt: 0.8, [("leaving", 0.75, 0)]),
        line("faint and leaving with reduce motion", length: 70, reduceMotion: true, [("emphasised", 0.8, 0.55), ("leaving", 2, 0)])
    ]
}

private func shapes() -> [Json] {
    struct Case { var kind: Kind; var rect: CGRect; var arrow: ScreenMark.Arrow?; var fits = false; var screen = CGSize(width: 1440, height: 900); var places = 0 }
    func at(_ x: Double, _ y: Double) -> CGRect { CGRect(x: x, y: y, width: 0, height: 0) }
    func arrow(_ x1: Double, _ y1: Double, _ x2: Double, _ y2: Double, bend: Double = 0) -> Case {
        Case(kind: .arrow, rect: CGRect(x: min(x1, x2), y: min(y1, y2), width: abs(x2 - x1), height: abs(y2 - y1)),
             arrow: .init(from: CGPoint(x: x1, y: y1), to: CGPoint(x: x2, y: y2), bend: bend))
    }
    let cases = [
        Case(kind: .box, rect: CGRect(x: 100, y: 100, width: 300, height: 80)),
        Case(kind: .box, rect: CGRect(x: 100, y: 100, width: 300, height: 80), fits: true),
        Case(kind: .box, rect: CGRect(x: 0, y: 0, width: 1440, height: 900)),
        Case(kind: .box, rect: CGRect(x: 1300, y: 880, width: 140, height: 20)),
        Case(kind: .box, rect: CGRect(x: 100, y: 10, width: 6, height: 2)),
        Case(kind: .underline, rect: CGRect(x: 100, y: 200, width: 240, height: 0)),
        Case(kind: .underline, rect: CGRect(x: 100, y: 899, width: 240, height: 0)),
        Case(kind: .circle, rect: CGRect(x: 200, y: 200, width: 60, height: 60)),
        Case(kind: .circle, rect: CGRect(x: -20, y: 860, width: 80, height: 80)),
        Case(kind: .highlight, rect: CGRect(x: 100, y: 300, width: 260, height: 22)),
        Case(kind: .highlight, rect: CGRect(x: 100, y: 300, width: 5, height: 40)),
        arrow(100, 100, 160, 130), arrow(100, 100, 100, 114), arrow(100, 400, 600, 430, bend: 0.1), arrow(1200, 700, 200, 100, bend: -0.1), arrow(700, 40, 700, 300, bend: 0.1), arrow(900, 30, 500, 30),
        Case(kind: .number, rect: at(400, 300)), Case(kind: .number, rect: at(0, 0)), Case(kind: .number, rect: at(1440, 500)),
        Case(kind: .bracket, rect: CGRect(x: 100, y: 200, width: 300, height: 90)),
        Case(kind: .bracket, rect: CGRect(x: 6, y: 200, width: 300, height: 90)),
        Case(kind: .bracket, rect: CGRect(x: 2, y: 890, width: 1436, height: 10)),
        Case(kind: .spotlight, rect: CGRect(x: 500, y: 300, width: 300, height: 200)),
        Case(kind: .spotlight, rect: CGRect(x: 3, y: 3, width: 300, height: 200)),
        Case(kind: .tick, rect: at(700, 500)), Case(kind: .cross, rect: at(1439, 2))
    ]
    return cases.flatMap { one -> [Json] in
        MarkStyle.allCases.map { style in
            var mark = ScreenMark(kind: one.kind, localRect: one.rect, displayFrame: CGRect(origin: .zero, size: one.screen), arrow: one.arrow)
            mark.fitsExactly = one.fits
            let shape = MarkShape(mark, style: style)
            func area(_ outline: [CGPoint]) -> Double {
                guard let last = outline.last else { return 0 }
                return abs(zip([last] + outline, outline).reduce(0) { $0 + Double($1.0.x * $1.1.y - $1.1.x * $1.0.y) }) / 2
            }
            return .record([
                ("kind", .text(one.kind.rawValue)), ("style", .text(style.rawValue)), ("screen", .numbers([one.screen.width, one.screen.height])), ("rect", list(one.rect)),
                ("arrow", one.arrow.map { .numbers([$0.from.x, $0.from.y, $0.to.x, $0.to.y, $0.bend]) } ?? .none), ("fits", .flag(one.fits)),
                ("seed", .number(Double(MarkShape.seed(of: mark)))), ("points", .numbers(shape.strokes.map { Double($0.count) })),
                ("length", .number(shape.length)), ("bounds", list(shape.bounds)), ("start", list(shape.start)),
                ("tips", .list([0.2, 0.5, 0.85, 1].map { part in
                    let tip = shape.penTip(at: part)
                    return .numbers([part, tip.x, tip.y, Double(shape.drawn(to: part).reduce(0) { $0 + $1.count })])
                })),
                ("fills", .list([0.3, 1].map { part in let fill = shape.fill(to: part); return .numbers([part, Double(fill.count), area(fill)]) })),
                ("clearing", .number(Double(shape.clearing.count))),
                ("label", list(shape.labelRect(for: CGSize(width: 90, height: 20), on: one.screen)))
            ])
        }
    }
}

private func inks() -> [Json] {
    let cases: [(Kind, MarkOptions, Bool, Bool)] = Kind.allCases.flatMap { kind in [(kind, MarkOptions(), true, false), (kind, MarkOptions(), false, false)] }
        + MarkColor.allCases.map { (.box, MarkOptions(color: $0, line: .thick), true, true) }
        + MarkColor.allCases.map { (.highlight, MarkOptions(color: $0, line: .thin), false, false) }
    let pulse = MarkFrame(drawn: 0.5, lineScale: 1.6, brightness: 0.25)
    return cases.map { kind, options, isOnLight, contrast in
        let ink = MarkPalette.ink(for: kind, options: options, isOnLight: isOnLight, increaseContrast: contrast)
        func values(_ ink: MarkInk) -> Json {
            .list([.text(ink.color)] + [ink.lineWidth, ink.edgeWidth, ink.edgeOpacity, ink.fillOpacity, ink.dimOpacity, ink.penTipWidth].map { .number($0) })
        }
        return .record([("kind", .text(kind.rawValue)), ("color", .text(options.color.rawValue)), ("line", .text(options.line.rawValue)), ("on_light", .flag(isOnLight)),
                        ("contrast", .flag(contrast)), ("ink", values(ink)), ("pulse", values(ink.at(pulse)))])
    }
}

private func tags() -> [Json] {
    let many = (1...14).map { "one. [MARK:number:\($0),2]" }.joined(separator: " ")
    let texts = [
        "first. [STEP] the loop. [MARK:box:10,20,300,80:loop body] done.",
        "a. [MARK:underline:1,2,3,4:x:screen2] b. [mark:Circle:5.5, 6, 7] c. [MARK:HIGHLIGHT:1,2,30,40:key term]",
        "a. [MARK:arrow:1,2,30,40:calls] b. [MARK:bracket:1,2,3,40] c. [MARK:spotlight:1,2,30,40:legend:screen1]",
        "a. [MARK:tick:10,20:screen2] b. [MARK:cross:30,40] c. [MARK:number:5,6:lexer] d. [MARK:number:7,8:2] e. [MARK:number:7,8:#3.]",
        "wrong count. [MARK:box:1,2,3] [MARK:circle:1,2] [MARK:number:1,2,3] [MARK:arrow:1,2,3,4,5] end.",
        "bad numbers. [MARK:box:-1,2,3,4] [MARK:box:1,2,3,20001] [MARK:box:1,2,3,4.5.6] end.",
        "unknown. [MARK:star:1,2,3,4:x] [MARK:box:a,b,c,d] [MARK] [MARK:box] end.",
        "cut off. [MARK:box:10,20,30",
        "never closed. [MARK:box:10, 20, 30, 40:loop body and then it prints.",
        "a markdown list, [not a tag], and [POINT:1,2:x] stay.",
        "long label. [MARK:box:1,2,30,40:this label is much longer than forty characters are]",
        many
    ]
    return texts.map { text in
        let found = SpeechTimedTags.extract(from: text)
        return .record([("text", .text(text)), ("spoken", .text(SpeechTimedTags.stripped(found.text))), ("events", .list(found.events.map { event in
            switch event {
            case .revealStep: return .list([.text("step")])
            case .mark(let tag): return .list([.text(tag.kind.rawValue), .numbers(tag.numbers), .text(tag.label), tag.screenNumber.map { .number(Double($0)) } ?? .none])
            }
        }))])
    }
}

let gateSentences = [
    // Asks for marks.
    "highlight the important line", "circle the bug", "underline the verbs", "put a box around the loop", "Mark the mistakes in my essay",
    "put an arrow between them", "use arrows to show the flow", "add a bracket around these lines", "spotlight the legend", "show me where the error is",
    "point out the verbs", "number the steps", "can you number each part", "tick the correct answers", "put a tick next to the right ones", "add numbers beside the steps",
    "draw a circle around the mistake", "draw an arrow pointing to the legend", "draw a red box around this", "draw a line under the key terms", "draw a ring around what matters", "draw two arrows on the screen",
    // Does not.
    "explain this slide", "what is the atomic number of carbon", "the checkpoint outage", "what about number 2", "what does this arrow mean", "what is the closing bracket for",
    "what number the page is", "tell me the number each group got", "a tick is an arachnid", "is a tick the same as an insect", "who is in the spotlight here", "the pointer went out of range",
    "draw a circle with radius 3", "draw a line graph of y equals x", "draw a circle over a square", "draw a circle at the origin", "draw the water cycle with arrows"
]

private func brightness() -> [Json] {
    let areas = [CGRect(x: 100, y: 100, width: 300, height: 100), CGRect(x: 1000, y: 600, width: 200, height: 200), CGRect(x: -50, y: -50, width: 100, height: 100), CGRect(x: 1500, y: 10, width: 20, height: 20), CGRect(x: 120, y: 140, width: 0, height: 0)]
    let line = [CGPoint(x: 90, y: 90), CGPoint(x: 700, y: 95), CGPoint(x: 700, y: 400)]
    return Picture.all.indices.map { index in
        let map = Picture.all[index].screen().layoutMap!, grid = map.brightness!
        return .record([
            ("picture", .number(Double(index))),
            ("means", .list(areas.map { area in .list([list(area), grid.mean(in: area).map { .number($0) } ?? .none, .number(Double(map.meanBusyness(in: area)))]) })),
            ("line", .numbers(line.flatMap { [$0.x, $0.y] })), ("along", .number(grid.mean(along: [line]) ?? -1)),
            ("print", .numbers(grid.fingerprint(of: areas[0]).map(Double.init)))
        ])
    }
}

private func places() -> [Json] {
    let tags = [
        "[MARK:box:80,80,520,160:loop body]", "[MARK:box:520,160,80,80:loop body]", "[MARK:box:700,560,1000,640]", "[MARK:highlight:82,400,560,420:term]", "[MARK:underline:82,400,560,420:term]", "[MARK:circle:300,100,40:word]",
        "[MARK:circle:300,100,1]", "[MARK:circle:300,100,900]", "[MARK:arrow:600,300,300,460:calls]", "[MARK:arrow:200,250,1000,250:next]", "[MARK:arrow:60,90,560,92:over]", "[MARK:arrow:560,92,60,90:back]", "[MARK:arrow:60,160,560,160:through]", "[MARK:arrow:300,40,300,700:down]", "[MARK:arrow:900,560,1100,700:free]",
        "[MARK:number:70,90:first]", "[MARK:number:1152,720:last]", "[MARK:bracket:84,84,520,240:three lines]", "[MARK:bracket:1,84,1150,240:whole page]", "[MARK:spotlight:640,80,1040,250:legend]", "[MARK:tick:560,100]", "[MARK:cross:3000,3000:no]",
        "[MARK:box:100,100,200,180:other:screen2]", "[MARK:box:100,100,200,180:none:screen9]",
        // Too small to mark anything.
        "[MARK:box:100,100,102,180]", "[MARK:highlight:100,100,102,180]", "[MARK:underline:100,100,102,100]", "[MARK:spotlight:100,100,200,102]", "[MARK:arrow:100,100,106,104]", "[MARK:bracket:100,100,200,102]"
    ]
    return [[0, 1], [1, 0]].flatMap { pair -> [Json] in
        let screens = [Picture.all[pair[0]].screen(), Picture.all[pair[1]].screen(at: CGPoint(x: 1440, y: 0), isCursorScreen: false)]
        return tags.map { text in
            guard case .mark(let tag)? = SpeechTimedTags.extract(from: text).events.first else { return .none }
            let mark = MarkPlacing.place(tag, on: screens)
            return .record([("pictures", .numbers(pair.map(Double.init))), ("tag", .text(text)), ("mark", mark.map { mark in .record([
                ("screen", .number(mark.displayFrame.minX == 0 ? 0 : 1)), ("kind", .text(mark.kind.rawValue)), ("label", .text(mark.label)), ("rect", list(mark.localRect)),
                ("arrow", mark.arrow.map { .numbers([$0.from.x, $0.from.y, $0.to.x, $0.to.y, $0.bend]) } ?? .none), ("on_light", .flag(mark.isOnLight)),
                ("label_place", .number(Double(mark.labelPlace))), ("looked_at", list(MarkPlacing.lookedAt(by: mark))),
                ("print_sum", .number(Double(mark.fingerprint.reduce(0) { $0 + Int($1) })))
            ]) } ?? .none)])
        }
    }
}

/// Each picture compared with each other one, in the same place.
private func differences() -> [Json] {
    let areas = [CGRect(x: 92, y: 92, width: 316, height: 60), CGRect(x: 40, y: 76, width: 136, height: 64)]
    return areas.flatMap { area in
        Picture.all.indices.flatMap { first in
            Picture.all.indices.map { second -> Json in
                let before = Picture.all[first].screen().layoutMap!.brightness!.fingerprint(of: area), after = Picture.all[second].screen().layoutMap!.brightness!.fingerprint(of: area)
                return .record([("area", list(area)), ("before", .number(Double(first))), ("after", .number(Double(second))), ("different", .flag(MarkPersistence.looksDifferent(before, after)))])
            }
        }
    }
}

private func snapping() -> [Json] {
    let line = CGRect(x: 100, y: 200, width: 240, height: 20)
    let cases: [(String, Kind, CGRect, [CGRect])] = [
        ("a little off", .box, CGRect(x: 92, y: 192, width: 240, height: 26), [line]),
        ("a band a little off", .highlight, CGRect(x: 110, y: 206, width: 220, height: 20), [line, CGRect(x: 100, y: 230, width: 240, height: 20)]),
        ("the same line found twice", .box, CGRect(x: 92, y: 192, width: 240, height: 26), [line, CGRect(x: 102, y: 199, width: 237, height: 22)]),
        ("two that fit", .box, CGRect(x: 100, y: 200, width: 240, height: 24), [CGRect(x: 100, y: 194, width: 240, height: 20), CGRect(x: 100, y: 208, width: 240, height: 20)]),
        ("nothing there", .box, CGRect(x: 92, y: 192, width: 240, height: 26), []),
        ("too far away", .box, CGRect(x: 100, y: 212, width: 240, height: 20), [line]),
        ("much larger", .box, CGRect(x: 100, y: 200, width: 100, height: 20), [line]),
        ("much smaller", .box, CGRect(x: 90, y: 150, width: 400, height: 200), [line]),
        ("under its text", .underline, CGRect(x: 104, y: 221, width: 230, height: 0), [line, CGRect(x: 100, y: 230, width: 240, height: 20)]),
        ("through its text", .underline, CGRect(x: 104, y: 212, width: 230, height: 0), [line]),
        ("over its text", .underline, CGRect(x: 104, y: 206, width: 230, height: 0), [line]),
        ("a word in a long line", .underline, CGRect(x: 104, y: 221, width: 60, height: 0), [line]),
        ("a circle is never moved", .circle, CGRect(x: 100, y: 200, width: 240, height: 20), [line]),
        ("an empty candidate", .box, CGRect(x: 92, y: 192, width: 240, height: 26), [CGRect(x: 100, y: 200, width: 0, height: 20)])
    ]
    return cases.map { name, kind, rect, candidates in
        let moved = MarkSnapping.snapped(ScreenMark(kind: kind, localRect: rect, displayFrame: CGRect(x: 0, y: 0, width: 1440, height: 900)), to: candidates)
        return .record([("name", .text(name)), ("kind", .text(kind.rawValue)), ("rect", list(rect)), ("candidates", .list(candidates.map(list))), ("moved", list(moved.localRect)), ("fits", .flag(moved.fitsExactly))])
    }
}

private func strokes() -> [Json] {
    /// A line through corners, a point every few pixels, with a small repeatable tremble.
    func drawn(_ corners: [(Double, Double)], step: Double = 7) -> [CGPoint] {
        var points: [CGPoint] = []
        for (from, to) in zip(corners, corners.dropFirst()) {
            let steps = max(1, Int(hypot(to.0 - from.0, to.1 - from.1) / step))
            for index in 0..<steps { points.append(CGPoint(x: from.0 + (to.0 - from.0) * Double(index) / Double(steps), y: from.1 + (to.1 - from.1) * Double(index) / Double(steps))) }
        }
        points.append(CGPoint(x: corners[corners.count - 1].0, y: corners[corners.count - 1].1))
        return points.enumerated().map { CGPoint(x: (($1.x + 2.5 * sin(Double($0) * 0.9)) * 10).rounded() / 10, y: (($1.y + 2.5 * cos(Double($0) * 0.6)) * 10).rounded() / 10) }
    }
    func loop(_ width: Double, _ height: Double, from: Double = -90, sweep: Double) -> [CGPoint] {
        drawn((0...40).map { let angle = (from + sweep * Double($0) / 40) * .pi / 180; return (400 + width / 2 * cos(angle), 300 + height / 2 * sin(angle)) })
    }
    let cases: [(String, [CGPoint])] = [
        ("a circle", loop(160, 130, sweep: 350)), ("a circle that runs on past its start", loop(160, 130, sweep: 395)), ("a circle drawn twice", loop(160, 130, sweep: 720)),
        ("a flat loop around a line of text", loop(420, 46, sweep: 355)), ("a loop left open", loop(160, 130, sweep: 290)),
        ("a box", drawn([(100, 100), (300, 104), (297, 220), (103, 216), (98, 104)])), ("a flat box", drawn([(100, 100), (500, 103), (502, 140), (99, 138), (102, 101)])),
        ("a triangle", drawn([(200, 100), (300, 260), (100, 260), (200, 100)])), ("a diamond", drawn([(200, 100), (300, 200), (200, 300), (100, 200), (200, 100)])),
        ("an underline", drawn([(100, 100), (400, 106)])), ("an underline drawn back and forth", drawn([(100, 100), (400, 104), (100, 107), (400, 110), (104, 111)])),
        ("a scribble", drawn([(100, 100), (260, 110), (105, 130), (260, 145), (103, 160), (260, 175), (100, 100)])), ("a steep line", drawn([(100, 100), (106, 320)])), ("a slanted line", drawn([(100, 100), (300, 200)])),
        ("a tiny loop", drawn([(100, 100), (108, 100), (108, 108), (100, 108), (100, 100)], step: 3)), ("a click", [CGPoint(x: 100, y: 100), CGPoint(x: 101, y: 101), CGPoint(x: 102, y: 101)])
    ]
    return cases.map { name, points in
        func kept(_ points: [CGPoint]?) -> Json {
            guard let points, let first = points.first, let last = points.last else { return .none }
            return .list([.number(Double(points.count)), list(first), list(last), list(ScreenSketchRules.boundingRect(of: points)), .number(ScreenSketchRules.length(of: points))])
        }
        let form = SketchShapes.form(of: points)
        return .record([
            ("name", .text(name)), ("points", .numbers(points.flatMap { [$0.x, $0.y] })), ("form", .text(form == .circle ? "circle" : form == .box ? "box" : "asDrawn")),
            ("finished", kept(ScreenSketchRules.finished(points))), ("straight", kept(ScreenSketchRules.finished(points, isStraight: true)))
        ])
    }
}

// MARK: - Stories for the board

/// What happens, one step after another, with what the board holds after each. The Windows tests
/// play the same steps.
private func boardStories() -> [Json] {
    let screenFrame = CGRect(x: 0, y: 0, width: 1440, height: 900)
    let pages = [
        MarkPage(windowNumber: 7, windowFrame: CGRect(x: 100, y: 80, width: 1000, height: 700), displays: [screenFrame]),
        MarkPage(windowNumber: 7, windowFrame: CGRect(x: 101, y: 81, width: 1000, height: 700), displays: [screenFrame]),
        MarkPage(windowNumber: 7, windowFrame: CGRect(x: 180, y: 80, width: 1000, height: 700), displays: [screenFrame]),
        MarkPage(windowNumber: 9, windowFrame: CGRect(x: 100, y: 80, width: 1000, height: 700), displays: [screenFrame]),
        MarkPage(windowNumber: 7, windowFrame: CGRect(x: 100, y: 80, width: 1000, height: 700), displays: [screenFrame, CGRect(x: 1440, y: 0, width: 1920, height: 1080)])
    ]
    enum Step {
        case asked(Int?, MarkKeep, Double), show(String, Double, starting: Double? = nil), ended(Double), stopped(MarkKeep, Double), stayOver(MarkKeep, Double), clear(Double)
        case pageIs(Int, MarkKeep, Double), turned(MarkKeep, Double), picture(Int, MarkKeep, Double), forget(Double), note(MarkKeep)
    }
    func story(_ name: String, _ steps: [Step]) -> Json {
        var board = MarkBoard()
        var text = Json.none, outcome = Json.none
        return .record([("name", .text(name)), ("steps", .list(steps.map { step in
            var what: [Json] = []
            text = .none; outcome = .none
            switch step {
            case .asked(let page, let keep, let time):
                board.questionAsked(page: page.map { pages[$0] }, keep: keep, at: time)
                what = [.text("asked"), page.map { .number(Double($0)) } ?? .none, .text(keep.rawValue), .number(time)]
            case .show(let tagText, let time, let starting):
                if case .mark(let tag)? = SpeechTimedTags.extract(from: tagText).events.first, let mark = MarkPlacing.place(tag, on: [Picture.all[0].screen()]) {
                    outcome = .text("\(board.show(mark, options: MarkOptions(), reduceMotion: false, at: time, startingAt: starting))")
                }
                what = [.text("show"), .text(tagText), .number(time), starting.map { .number($0) } ?? .none]
            case .ended(let time): board.answerEnded(at: time); what = [.text("ended"), .number(time)]
            case .stopped(let keep, let time): board.answerStopped(keep: keep, at: time); what = [.text("stopped"), .text(keep.rawValue), .number(time)]
            case .stayOver(let keep, let time): board.stayIsOver(keep: keep, at: time); what = [.text("stay over"), .text(keep.rawValue), .number(time)]
            case .clear(let time): board.clear(at: time); what = [.text("clear"), .number(time)]
            case .pageIs(let page, let keep, let time): board.pageIs(pages[page], keep: keep, at: time); what = [.text("page is"), .number(Double(page)), .text(keep.rawValue), .number(time)]
            case .turned(let keep, let time): board.pageTurned(keep: keep, at: time); what = [.text("page turned"), .text(keep.rawValue), .number(time)]
            case .picture(let picture, let keep, let time):
                board.pictureTaken([Picture.all[picture].screen()], page: pages[0], keep: keep, at: time)
                what = [.text("picture"), .number(Double(picture)), .text(keep.rawValue), .number(time)]
            case .forget(let time): board.removeGone(at: time); what = [.text("forget"), .number(time)]
            case .note(let keep):
                text = board.note(on: [Picture.all[0].screen(), Picture.all[1].screen(at: CGPoint(x: 1440, y: 0), isCursorScreen: false)], keep: keep).map { .text($0) } ?? .none
                what = [.text("note"), .text(keep.rawValue)]
            }
            return .record([
                ("step", .list(what)), ("outcome", outcome), ("note", text),
                // Kind, number, how clearly it is shown, leaving, from the last page, when its line starts.
                ("marks", .list(board.marks.map { .list([.text($0.mark.kind.rawValue), $0.number.map { .number(Double($0)) } ?? .none, .number($0.timeline.emphasis), .flag($0.isLeaving), .flag($0.isFromLastPage),
                                                          $0.timeline.startsAt.isFinite ? .number($0.timeline.startsAt) : .none]) })),
                ("next", .number(Double(board.nextNumber))), ("answering", .flag(board.isAnswering)), ("newest", board.newest.map { .text($0.mark.label) } ?? .none),
                ("chips", .list(MarkKeep.allCases.map { keep in board.chipTitle(keep: keep).map { .text($0) } ?? .none })),
                ("settled", .flag(board.isSettled(at: 1000)))
            ])
        }))])
    }
    let box = "[MARK:box:80,80,520,160:loop body]", nearBox = "[MARK:box:86,84,526,165:the loop]", term = "[MARK:highlight:82,400,560,420:key \"term\"]", spot = "[MARK:spotlight:640,80,1040,250:legend]"
    func number(_ y: Int, _ label: String) -> String { "[MARK:number:70,\(y):\(label)]" }
    return [
        story("seven seconds, as always", [
            .asked(0, .sevenSeconds, 0), .show(number(90, "lexer"), 1), .show(number(130, "parser"), 3), .show(box, 5), .ended(8), .stayOver(.sevenSeconds, 15), .forget(15.1), .forget(15.3),
            .asked(0, .sevenSeconds, 20), .show(number(90, "again"), 21)
        ]),
        story("the voice comes back to a mark", [
            .asked(0, .sevenSeconds, 0), .show(box, 1), .show(term, 3), .show(nearBox, 5), .show("[MARK:underline:80,80,520,160]", 6), .show("[MARK:arrow:600,300,300,460:calls]", 7), .show("[MARK:arrow:604,306,296,452:calls]", 8), .show("[MARK:arrow:300,460,600,300:back]", 9), .ended(10)
        ]),
        story("kept until the next question", [
            .asked(0, .untilNextQuestion, 0), .show(number(90, "lexer"), 1), .show(spot, 2), .ended(3), .note(.untilNextQuestion), .stayOver(.untilNextQuestion, 10), .forget(11), .note(.untilNextQuestion),
            .picture(0, .untilNextQuestion, 20), .asked(0, .untilNextQuestion, 20), .note(.untilNextQuestion), .show(number(90, "first"), 21)
        ]),
        story("kept until cleared: numbers carry on", [
            .asked(0, .untilCleared, 0), .show(number(90, "lexer"), 1), .show(number(130, "parser"), 2), .show(spot, 3), .ended(4), .note(.untilCleared), .asked(0, .untilCleared, 6), .show(term, 7), .show(number(300, "tree"), 8), .ended(9),
            .note(.untilCleared), .clear(12), .note(.untilCleared), .asked(0, .untilCleared, 13), .show(number(90, "new"), 14)
        ]),
        story("cleared while the answer goes on: the count goes on too", [
            .asked(0, .untilCleared, 0), .show(number(90, "one"), 1), .show(number(130, "two"), 2), .clear(3), .show(number(170, "three"), 4), .ended(5), .stopped(.untilCleared, 6)
        ]),
        story("stopped with escape", [.asked(0, .sevenSeconds, 0), .show(box, 1), .stopped(.sevenSeconds, 2), .asked(0, .untilCleared, 3), .show(box, 4), .stopped(.untilCleared, 5), .clear(6)]),
        story("one spotlight at a time", [.asked(0, .untilCleared, 0), .show(spot, 1), .show("[MARK:spotlight:80,80,520,240:words]", 3), .show(box, 4), .asked(0, .untilCleared, 6), .ended(8), .stayOver(.untilCleared, 15)]),
        story("the buddy goes straight on", [.asked(0, .sevenSeconds, 0), .show(box, 1, starting: 1.5), .show(term, 1.2, starting: 1.9), .ended(4)]),
        story("another window, and back", [
            .asked(0, .untilCleared, 0), .show(number(90, "lexer"), 1), .pageIs(1, .untilCleared, 2), .show(number(130, "parser"), 3), .pageIs(3, .untilCleared, 4), .show(number(170, "tree"), 5), .ended(6), .note(.untilCleared),
            .pageIs(0, .untilCleared, 7), .pageIs(2, .untilCleared, 8), .pageIs(4, .untilCleared, 9), .pageIs(0, .untilCleared, 10)
        ]),
        story("another window when marks go by themselves", [.asked(0, .sevenSeconds, 0), .show(box, 1), .pageIs(3, .sevenSeconds, 2), .show(term, 3), .pageIs(0, .sevenSeconds, 4), .show(term, 5)]),
        story("the next slide, and back", [
            .asked(0, .untilCleared, 0), .show(box, 1), .show(number(90, "lexer"), 2), .ended(3), .turned(.untilCleared, 4), .pageIs(0, .untilCleared, 5), .picture(2, .untilCleared, 6), .note(.untilCleared), .asked(0, .untilCleared, 6.1),
            .show(nearBox, 7), .ended(8), .picture(0, .untilCleared, 9), .note(.untilCleared), .picture(3, .untilNextQuestion, 10)
        ]),
        story("the slide is turned while the answer goes on", [.asked(0, .untilNextQuestion, 0), .show(box, 1), .turned(.untilNextQuestion, 2), .show(term, 3), .ended(4)]),
        story("at most twenty", [.asked(0, .untilCleared, 0)] + (0..<12).map { .show(number(20 + $0 * 40, "a\($0)"), 1 + Double($0)) } + [.ended(14), .asked(0, .untilCleared, 15)]
              + (0..<11).map { .show("[MARK:number:600,\(20 + $0 * 40):b\($0)]", 16 + Double($0)) } + [.ended(30), .forget(40)])
    ]
}
