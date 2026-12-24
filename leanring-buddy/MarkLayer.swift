//
//  MarkLayer.swift
//  leanring-buddy
//
//  Thambi's marks as the overlay draws them, live. What is painted at each moment is decided by
//  `MarkPainting`; this only puts it on the screen, and stops drawing when nothing moves any more.
//

import SwiftUI

/// The marks on one screen, in that screen's own coordinates (top-left origin).
struct ScreenMarksLayer: View {
    @ObservedObject var marks: MarkController
    let displayFrame: CGRect

    var body: some View {
        let shown = marks.board.marks.filter { $0.mark.displayFrame == displayFrame }
        if !shown.isEmpty {
            TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !marks.isMoving)) { _ in
                MarkPictures(marks: shown, time: MarkClock.now, options: marks.options, increasesContrast: marks.increasesContrast)
            }
            .accessibilityElement()
            .accessibilityLabel(MarkPictures.accessibilityLabel(for: shown))
        }
    }
}

/// Marks at one moment. Also draws the preview in Settings and the pictures of the interface.
struct MarkPictures: View {
    let marks: [ShownMark]
    let time: Double
    let options: MarkOptions
    var increasesContrast = false

    var body: some View {
        ZStack(alignment: .topLeading) {
            // Dimmed screens first, so a spotlight never darkens another mark.
            ForEach(marks.filter { $0.mark.kind == .spotlight }) { shown in
                AllBut(clearing: shown.shape.clearing)
                    .fill(Color.black, style: FillStyle(eoFill: true))
                    .opacity(MarkPainting(shown, at: time, options: options, increaseContrast: increasesContrast)?.dimOpacity ?? 0)
            }
            ForEach(marks) { shown in
                // One that stands still looks the same from now on, so it is not drawn again.
                MarkPicture(shown: shown, time: shown.timeline.isSettled(at: time) ? .infinity : time, options: options, increasesContrast: increasesContrast)
                    .equatable()
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .allowsHitTesting(false)
    }

    static func accessibilityLabel(for marks: [ShownMark]) -> String {
        let names = marks.filter { !$0.isLeaving }.map { shown in
            [shown.number.map { "number \($0)" }, shown.mark.label.isEmpty ? nil : shown.mark.label].compactMap { $0 }.joined(separator: ", ")
        }.filter { !$0.isEmpty }
        return names.isEmpty ? "Marked by Thambi" : "Marked by Thambi: " + names.joined(separator: "; ")
    }

    /// The whole screen except one outline.
    private struct AllBut: Shape {
        let clearing: [CGPoint]

        func path(in rect: CGRect) -> Path {
            var path = Path(rect)
            path.addLines(clearing)
            path.closeSubpath()
            return path
        }
    }
}

/// One mark, on a canvas no larger than it needs, which keeps drawing it light work.
private struct MarkPicture: View, Equatable {
    let shown: ShownMark
    let time: Double
    let options: MarkOptions
    let increasesContrast: Bool

    /// Room for the thickest line at the height of a pulse.
    private static let margin = 16.0

    nonisolated static func == (left: MarkPicture, right: MarkPicture) -> Bool {
        left.shown.id == right.shown.id && left.shown.timeline == right.shown.timeline && left.time == right.time
            && left.options == right.options && left.increasesContrast == right.increasesContrast
    }

    var body: some View {
        if let painting = MarkPainting(shown, at: time, options: options, increaseContrast: increasesContrast) {
            let place = MarkPainting.reach(of: shown).insetBy(dx: -Self.margin, dy: -Self.margin).integral
            Canvas { context, _ in
                context.translateBy(x: painting.middle.x - place.minX, y: painting.middle.y - place.minY)
                context.scaleBy(x: painting.scale, y: painting.scale)
                context.translateBy(x: -painting.middle.x, y: -painting.middle.y)
                painting.steps.forEach { Self.paint($0, in: &context) }
            }
            .frame(width: place.width, height: place.height)
            // As one picture, so a line's dark edge does not shine through the line.
            .opacity(painting.opacity)
            .offset(x: place.minX, y: place.minY)
        }
    }

    private static func paint(_ step: MarkPainting.Step, in context: inout GraphicsContext) {
        switch step {
        case .fill(let outline, let color, let opacity):
            var path = Path()
            path.addLines(outline)
            path.closeSubpath()
            context.fill(path, with: self.color(color, opacity))
        case .lines(let lines, let color, let width, let opacity):
            var path = Path()
            for line in lines where line.count > 1 { path.addLines(line) }
            context.stroke(path, with: self.color(color, opacity), style: StrokeStyle(lineWidth: width, lineCap: .round, lineJoin: .round))
        case .dot(let middle, let width, let color, let opacity):
            context.fill(Path(ellipseIn: CGRect(x: middle.x - width / 2, y: middle.y - width / 2, width: width, height: width)), with: self.color(color, opacity))
        case .plate(let rect, let corner, let color, let opacity):
            context.fill(Path(roundedRect: rect, cornerRadius: corner), with: self.color(color, opacity))
        case .words(let words, let middle, let size, let color, let opacity):
            let text = Text(verbatim: words).font(SwiftUI.Font(MarkPainting.font(size: size))).foregroundColor(Color(cgColor: MarkPainting.color(color, opacity)))
            context.draw(text, at: middle, anchor: .center)
        }
    }

    private static func color(_ hex: String, _ opacity: Double) -> GraphicsContext.Shading { .color(Color(cgColor: MarkPainting.color(hex, opacity))) }
}
