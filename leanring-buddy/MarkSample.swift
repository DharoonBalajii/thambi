//
//  MarkSample.swift
//  leanring-buddy
//
//  A small made-up slide with a mark of each kind on it: the live preview in Settings, and the
//  pictures of every kind and colour (`DesignGalleryDebug`). Drawn in code; nobody's page.
//

import SwiftUI

enum MarkSample {
    static let size = CGSize(width: 440, height: 226)

    private static let heading = CGRect(x: 40, y: 24, width: 170, height: 14)
    private static let lines = [CGRect(x: 40, y: 58, width: 300, height: 8), CGRect(x: 40, y: 78, width: 330, height: 8), CGRect(x: 40, y: 98, width: 240, height: 8)]
    private static let boxes = [CGRect(x: 40, y: 150, width: 84, height: 46), CGRect(x: 178, y: 150, width: 84, height: 46), CGRect(x: 316, y: 150, width: 84, height: 46)]

    private static func mark(_ kind: SpeechTimedTags.MarkKind, _ rect: CGRect, _ label: String = "", isOnLight: Bool, arrow: ScreenMark.Arrow? = nil) -> ScreenMark {
        var mark = ScreenMark(kind: kind, localRect: rect, displayFrame: CGRect(origin: .zero, size: size), label: label, arrow: arrow)
        mark.isOnLight = isOnLight
        return mark
    }

    /// The five an answer uses most, for the preview.
    static func usual(isOnLight: Bool) -> [ScreenMark] {
        [
            mark(.highlight, lines[1].insetBy(dx: -2, dy: -4), isOnLight: isOnLight),
            mark(.box, boxes[0], "ready", isOnLight: isOnLight),
            mark(.arrow, .zero, isOnLight: isOnLight, arrow: .init(from: CGPoint(x: boxes[0].maxX + 10, y: boxes[0].midY), to: CGPoint(x: boxes[1].minX - 10, y: boxes[1].midY))),
            mark(.circle, boxes[1].insetBy(dx: -2, dy: 0), isOnLight: isOnLight),
            mark(.number, spot(boxes[2].minX, boxes[2].minY), isOnLight: isOnLight)
        ]
    }

    /// One of each, except the spotlight, which dims everything else.
    static func all(isOnLight: Bool) -> [ScreenMark] {
        usual(isOnLight: isOnLight) + [
            mark(.underline, CGRect(x: heading.minX, y: heading.maxY, width: heading.width, height: 0), "topic", isOnLight: isOnLight),
            mark(.bracket, CGRect(x: lines[0].minX - 4, y: lines[0].minY - 4, width: 340, height: 56), isOnLight: isOnLight),
            mark(.tick, spot(boxes[2].midX + 20, boxes[2].midY), isOnLight: isOnLight),
            mark(.cross, spot(boxes[2].midX - 20, boxes[2].midY), isOnLight: isOnLight)
        ]
    }

    static func spotlight(isOnLight: Bool) -> [ScreenMark] {
        [mark(.spotlight, lines[0].union(lines[2]).insetBy(dx: -4, dy: -4), "read this", isOnLight: isOnLight)]
    }

    private static func spot(_ x: Double, _ y: Double) -> CGRect { CGRect(x: x, y: y, width: 0, height: 0) }

    /// The marks as they are shown when each begins `gap` seconds after the one before. Every mark
    /// has a board of its own, so none goes faint for the next.
    static func shown(_ marks: [ScreenMark], options: MarkOptions, reduceMotion: Bool, startingAt start: Double, gap: Double = 0) -> [ShownMark] {
        marks.enumerated().flatMap { index, mark -> [ShownMark] in
            var board = MarkBoard()
            board.questionAsked(keep: .untilCleared, at: start)
            board.show(mark, options: options, reduceMotion: reduceMotion, at: start, startingAt: start + (reduceMotion ? 0 : Double(index) * gap))
            return board.marks
        }
    }

    /// The slide itself: a heading, three lines of text and three boxes.
    struct Slide: View {
        let isDark: Bool

        var body: some View {
            Canvas { context, size in
                let ink = Color(white: isDark ? 0.82 : 0.22)
                context.fill(Path(CGRect(origin: .zero, size: size)), with: .color(Color(white: isDark ? 0.12 : 0.97)))
                context.fill(Path(roundedRect: heading, cornerRadius: 3), with: .color(ink.opacity(0.85)))
                for line in lines { context.fill(Path(roundedRect: line, cornerRadius: 2), with: .color(ink.opacity(0.4))) }
                for box in boxes {
                    context.stroke(Path(roundedRect: box, cornerRadius: 5), with: .color(ink.opacity(0.5)), lineWidth: 1.5)
                    context.fill(Path(roundedRect: CGRect(x: box.midX - 20, y: box.midY - 4, width: 40, height: 8), cornerRadius: 2), with: .color(ink.opacity(0.6)))
                }
            }
        }
    }
}

/// The slide in Settings. Each mark draws itself once when it appears and whenever a choice about
/// highlighting changes, and then nothing moves.
struct MarkPreview: View {
    let options: MarkOptions

    @State private var shown: [ShownMark] = []
    @State private var isMoving = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorSchemeContrast) private var contrast

    /// `keep` and `prefersMarks` change nothing that can be seen here.
    private struct Looks: Equatable {
        let color: MarkColor, style: MarkStyle, line: MarkLine, blinks: Bool, reduceMotion: Bool
    }

    var body: some View {
        ZStack {
            MarkSample.Slide(isDark: false)
            TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !isMoving)) { _ in
                MarkPictures(marks: shown, time: MarkClock.now, options: options, increasesContrast: contrast == .increased)
            }
        }
        .frame(width: MarkSample.size.width, height: MarkSample.size.height)
        .clipShape(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous))
        .task(id: Looks(color: options.color, style: options.style, line: options.line, blinks: options.blinks, reduceMotion: reduceMotion)) {
            shown = MarkSample.shown(MarkSample.usual(isOnLight: true), options: options, reduceMotion: reduceMotion, startingAt: MarkClock.now + 0.1, gap: 0.4)
            isMoving = true
            while !Task.isCancelled, !shown.allSatisfy({ $0.timeline.isSettled(at: MarkClock.now) }) { try? await Task.sleep(nanoseconds: 50_000_000) }
            if !Task.isCancelled { isMoving = false }
        }
        .accessibilityElement()
        .accessibilityLabel("A sample slide with Thambi's marks as you have chosen them")
    }
}
