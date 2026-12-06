//
//  StudentSketchController.swift
//  leanring-buddy
//
//  The windows that catch the mouse while the talk keys are held, so the student can circle or
//  underline something without clicking or selecting in the app underneath. One clear panel per
//  screen, above Thambi's overlay. The panels never take focus or activate Thambi, and they are
//  closed the moment the keys are let go. Finished strokes are handed to CompanionManager, which
//  shows them on the overlay and draws them into the screenshot.
//

import AppKit
import SwiftUI

@MainActor
final class StudentSketchController {
    private var panels: [StudentSketchPanel] = []

    var isActive: Bool { !panels.isEmpty }

    /// Opens a drawing surface on every screen. `onStroke` gets each finished stroke.
    func begin(onStroke: @escaping (StudentSketch) -> Void) {
        end()
        for screen in NSScreen.screens {
            let panel = StudentSketchPanel(screen: screen, onStroke: onStroke)
            panels.append(panel)
            panel.orderFrontRegardless()
        }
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
}

/// Collects one stroke per drag and draws it as it goes. Works with Control held (the usual talk
/// keys), where a normal view would open a context menu.
final class StudentSketchCaptureView: NSView {
    private let displayFrame: CGRect
    private let onStroke: (StudentSketch) -> Void
    private var globalPoints: [CGPoint] = []
    private let edgeLayer = CAShapeLayer()
    private let strokeLayer = CAShapeLayer()
    private let localPath = CGMutablePath()

    init(displayFrame: CGRect, onStroke: @escaping (StudentSketch) -> Void) {
        self.displayFrame = displayFrame
        self.onStroke = onStroke
        super.init(frame: .zero)
        wantsLayer = true
        for (shapeLayer, color, width) in [(edgeLayer, NSColor(white: 0.07, alpha: 0.6), CGFloat(8)),
                                           (strokeLayer, NSColor(DS.Colors.accent), CGFloat(3.5))] {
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
        add(event)
    }

    override func mouseDragged(with event: NSEvent) { add(event) }

    override func mouseUp(with event: NSEvent) {
        add(event)
        finishStroke()
    }

    private func add(_ event: NSEvent) {
        guard let window else { return }
        let local = convert(event.locationInWindow, from: nil)
        let global = window.convertPoint(toScreen: event.locationInWindow)
        if let last = globalPoints.last, hypot(global.x - last.x, global.y - last.y) < 1.5 { return }
        if globalPoints.isEmpty { localPath.move(to: local) } else { localPath.addLine(to: local) }
        globalPoints.append(global)
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        edgeLayer.path = localPath
        strokeLayer.path = localPath
        CATransaction.commit()
    }

    func finishStroke() {
        // Earlier strokes stay drawn while the keys are held; the next drag starts a new piece.
        defer { globalPoints = [] }
        guard ScreenSketchRules.isMark(globalPoints) else { return }
        onStroke(StudentSketch(points: ScreenSketchRules.simplified(globalPoints), displayFrame: displayFrame))
    }
}

/// Finished strokes on Thambi's overlay, in the student's amber, until the answer has been spoken.
struct StudentSketchLayer: View {
    /// Each stroke's points in this view's own coordinates (top-left origin).
    let strokes: [(id: UUID, points: [CGPoint])]

    var body: some View {
        ZStack {
            ForEach(strokes, id: \.id) { stroke in
                let path = Path { path in path.addLines(stroke.points) }
                path.stroke(Color(white: 0.07, opacity: 0.6), style: StrokeStyle(lineWidth: 8, lineCap: .round, lineJoin: .round))
                path.stroke(DS.Colors.accent, style: StrokeStyle(lineWidth: 3.5, lineCap: .round, lineJoin: .round))
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .allowsHitTesting(false)
        .accessibilityElement()
        .accessibilityLabel(strokes.count == 1 ? "Your mark" : "Your \(strokes.count) marks")
    }
}
