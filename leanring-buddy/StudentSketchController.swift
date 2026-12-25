//
//  StudentSketchController.swift
//  leanring-buddy
//
//  The windows that catch the mouse while the talk keys are held, so the student can circle or
//  underline something without clicking or selecting in the app underneath. One clear panel per
//  screen, above Thambi's overlay. The panels never take focus or activate Thambi, and they are
//  closed the moment the keys are let go. Finished strokes are handed to CompanionManager, which
//  shows them on the overlay and draws them into the screenshot. With Shift held a stroke is a
//  straight line; Escape takes the last one back (`CompanionManager.undoStudentSketch`).
//
//  They open with every press of the talk keys, most of which draw nothing. That costs next to
//  nothing: an empty panel is one colour, with no picture of the screen's size behind it (measured
//  at 0.3 MB and 1.4 ms). It has to be there first, or the click that starts a stroke would go to
//  the app underneath.
//

import AppKit
import SwiftUI

@MainActor
final class StudentSketchController {
    private var panels: [StudentSketchPanel] = []

    var isActive: Bool { !panels.isEmpty }

    /// Opens a drawing surface on every screen. `onStroke` gets each finished stroke.
    /// Nothing opens while "Thambi can see my screen" is off: there is no picture to draw into.
    func begin(onStroke: @escaping (StudentSketch) -> Void) {
        end()
        guard ScreenEyeControl.shared.isOpenNow() else { return }
        for screen in NSScreen.screens {
            let panel = StudentSketchPanel(screen: screen, onStroke: onStroke)
            panels.append(panel)
            panel.orderFrontRegardless()
        }
    }

    /// Drops the stroke being drawn just now. False when there is none.
    func cancelStroke() -> Bool {
        panels.reduce(false) { $1.cancelStroke() || $0 }
    }

    /// Closes the surfaces. A stroke still being drawn when the keys are let go is kept.
    func end() {
        for panel in panels {
            panel.finishStroke()
            panel.orderOut(nil)
            panel.contentView = nil
        }
        panels.removeAll()
    }
}

/// A clear, non-activating panel that receives the mouse even while another app is in front.
final class StudentSketchPanel: NSPanel {
    private let captureView: StudentSketchCaptureView

    init(screen: NSScreen, onStroke: @escaping (StudentSketch) -> Void) {
        captureView = StudentSketchCaptureView(displayFrame: screen.frame, onStroke: onStroke)
        super.init(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isOpaque = false
        // Almost clear rather than clear: fully clear pixels would let the clicks fall through.
        backgroundColor = NSColor(white: 0, alpha: 0.004)
        ignoresMouseEvents = false
        level = NSWindow.Level(rawValue: NSWindow.Level.screenSaver.rawValue + 1)
        collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        isReleasedWhenClosed = false
        hasShadow = false
        hidesOnDeactivate = false
        becomesKeyOnlyIfNeeded = true
        setFrame(screen.frame, display: false)
        captureView.frame = CGRect(origin: .zero, size: screen.frame.size)
        contentView = captureView
        setAccessibilityLabel("Drawing surface: drag to mark part of the screen")
    }

    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }

    func finishStroke() { captureView.finishStroke() }
    func cancelStroke() -> Bool { captureView.cancelStroke() }
}

/// Collects one stroke per drag and draws it as it goes; the overlay shows it once it is finished.
/// Works with Control held (the usual talk keys), where a normal view would open a context menu.
final class StudentSketchCaptureView: NSView {
    private let displayFrame: CGRect
    private let onStroke: (StudentSketch) -> Void
    private var globalPoints: [CGPoint] = []
    private let edgeLayer = CAShapeLayer()
    private let strokeLayer = CAShapeLayer()
    private var localPath = CGMutablePath()
    /// Shift is held: the stroke is the straight line between its ends.
    private var isStraight = false
    /// Escape took the stroke back while the button was down: the rest of the drag draws nothing.
    private var isCancelled = false

    init(displayFrame: CGRect, onStroke: @escaping (StudentSketch) -> Void) {
        self.displayFrame = displayFrame
        self.onStroke = onStroke
        super.init(frame: .zero)
        wantsLayer = true
        for (shapeLayer, color, width) in [(edgeLayer, NSColor(DS.Colors.penEdge), CGFloat(7)),
                                           (strokeLayer, NSColor(DS.Colors.penOrange), CGFloat(3.5))] {
            shapeLayer.fillColor = nil
            shapeLayer.strokeColor = color.cgColor
            shapeLayer.lineWidth = width
            shapeLayer.lineCap = .round
            shapeLayer.lineJoin = .round
            layer?.addSublayer(shapeLayer)
        }
    }

    required init?(coder: NSCoder) { nil }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func menu(for event: NSEvent) -> NSMenu? { nil }
    override func rightMouseDown(with event: NSEvent) {}

    override func mouseDown(with event: NSEvent) {
        finishStroke()
        isCancelled = false
        add(event)
    }

    override func mouseDragged(with event: NSEvent) { add(event) }

    override func mouseUp(with event: NSEvent) {
        add(event)
        finishStroke()
    }

    private func add(_ event: NSEvent) {
        guard let window, !isCancelled else { return }
        let wasStraight = isStraight
        isStraight = event.modifierFlags.contains(.shift)
        let global = window.convertPoint(toScreen: event.locationInWindow)
        if let last = globalPoints.last, hypot(global.x - last.x, global.y - last.y) < 1.5, isStraight == wasStraight { return }
        let local = inView(global)
        if globalPoints.isEmpty { localPath.move(to: local) } else { localPath.addLine(to: local) }
        globalPoints.append(global)
        guard isStraight else { return show(localPath) }
        let line = CGMutablePath()
        line.addLines(between: SketchShapes.straightened(globalPoints).map(inView))
        show(line)
    }

    /// The panel covers its screen exactly, and both count from the bottom left.
    private func inView(_ global: CGPoint) -> CGPoint { CGPoint(x: global.x - displayFrame.minX, y: global.y - displayFrame.minY) }

    private func show(_ path: CGPath?) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        edgeLayer.path = path
        strokeLayer.path = path
        CATransaction.commit()
    }

    func finishStroke() {
        let points = globalPoints
        startOver()
        guard let kept = ScreenSketchRules.finished(points, isStraight: isStraight) else { return }
        onStroke(StudentSketch(points: kept, displayFrame: displayFrame))
    }

    func cancelStroke() -> Bool {
        guard !globalPoints.isEmpty else { return false }
        startOver()
        isCancelled = true
        return true
    }

    private func startOver() {
        globalPoints = []
        localPath = CGMutablePath()
        show(nil)
    }
}

/// Finished strokes on Thambi's overlay, in the student's orange pen, until the answer has been spoken.
/// Two or more carry the numbers they have in the question.
struct StudentSketchLayer: View {
    let sketches: [StudentSketch]
    let displayFrame: CGRect

    var body: some View {
        // From the screens' coordinates to this view's own (top-left origin).
        let strokes = sketches.map { sketch in
            (id: sketch.id, number: sketch.number, points: sketch.points.map { CGPoint(x: $0.x - displayFrame.minX, y: displayFrame.maxY - $0.y) })
        }
        ZStack {
            ForEach(strokes, id: \.id) { stroke in
                let path = Path { path in path.addLines(stroke.points) }
                path.stroke(DS.Colors.penEdge, style: StrokeStyle(lineWidth: 7, lineCap: .round, lineJoin: .round))
                path.stroke(DS.Colors.penOrange, style: StrokeStyle(lineWidth: 3.5, lineCap: .round, lineJoin: .round))
            }
            ForEach(strokes, id: \.id) { stroke in
                if let number = stroke.number {
                    let badge = ScreenSketchRules.badgeCircle(for: ScreenSketchRules.boundingRect(of: stroke.points), pixelSize: displayFrame.size)
                    Text("\(number)")
                        .font(DS.font(badge.height * 0.62, .bold))
                        .foregroundColor(DS.Colors.highlightEdge)
                        .frame(width: badge.width, height: badge.height)
                        .background(Circle().fill(DS.Colors.penOrange))
                        .overlay(Circle().inset(by: -2).strokeBorder(DS.Colors.penEdge, lineWidth: 2))
                        .position(x: badge.midX, y: badge.midY)
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .allowsHitTesting(false)
        .accessibilityElement()
        .accessibilityLabel(sketches.count == 1 ? "Your mark" : "Your \(sketches.count) marks")
    }
}
