//
//  OverlayWindow.swift
//  leanring-buddy
//
//  System-wide transparent overlay window for blue glowing cursor.
//  One OverlayWindow is created per screen so the cursor buddy
//  seamlessly follows the cursor across multiple monitors.
//

import AppKit
import AVFoundation
import SwiftUI

class OverlayWindow: NSWindow {
    init(screen: NSScreen) {
        // Create window covering entire screen
        super.init(
            contentRect: screen.frame,
            styleMask: .borderless,
            backing: .buffered,
            defer: false
        )

        // Make window transparent and non-interactive
        self.isOpaque = false
        self.backgroundColor = .clear
        self.appearance = NSAppearance(named: .darkAqua)
        self.level = .screenSaver  // Always on top, above submenus and popups
        self.ignoresMouseEvents = true  // Click-through
        self.collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary]
        self.isReleasedWhenClosed = false
        self.hasShadow = false

        // Important: Allow the window to appear even when app is not active
        self.hidesOnDeactivate = false

        // Cover the entire screen
        self.setFrame(screen.frame, display: true)

        // Make sure it's on the right screen
        if let screenForWindow = NSScreen.screens.first(where: { $0.frame == screen.frame }) {
            self.setFrameOrigin(screenForWindow.frame.origin)
        }
    }

    // Prevent window from becoming key (no focus stealing)
    override var canBecomeKey: Bool {
        return false
    }

    override var canBecomeMain: Bool {
        return false
    }
}

// Cursor-like triangle shape (equilateral)
struct Triangle: Shape {
    func path(in rect: CGRect) -> Path {
        var path = Path()
        let size = min(rect.width, rect.height)
        let height = size * sqrt(3.0) / 2.0

        // Top vertex
        path.move(to: CGPoint(x: rect.midX, y: rect.midY - height / 1.5))
        // Bottom left vertex
        path.addLine(to: CGPoint(x: rect.midX - size / 2, y: rect.midY + height / 3))
        // Bottom right vertex
        path.addLine(to: CGPoint(x: rect.midX + size / 2, y: rect.midY + height / 3))
        path.closeSubpath()
        return path
    }
}

// PreferenceKey for tracking bubble size
struct SizePreferenceKey: PreferenceKey {
    static var defaultValue: CGSize = .zero
    static func reduce(value: inout CGSize, nextValue: () -> CGSize) {
        value = nextValue()
    }
}

struct NavigationBubbleSizePreferenceKey: PreferenceKey {
    static var defaultValue: CGSize = .zero
    static func reduce(value: inout CGSize, nextValue: () -> CGSize) {
        value = nextValue()
    }
}

/// The buddy's behavioral mode. Controls whether it follows the cursor,
/// is flying toward a detected UI element, or is pointing at an element.
enum BuddyNavigationMode {
    /// Default — buddy follows the mouse cursor with spring animation
    case followingCursor
    /// Buddy is animating toward a detected UI element location
    case navigatingToTarget
    /// Buddy has arrived at the target and is pointing at it with a speech bubble
    case pointingAtTarget
    /// Buddy is on his way to a mark, drawing it, or waiting beside it for the next one
    case drawingMark
}

// SwiftUI view for the blue glowing cursor pointer.
// Each screen gets its own BlueCursorView. The view checks whether
// the cursor is currently on THIS screen and only shows the buddy
// triangle when it is. During voice interaction, the triangle is
// replaced by a waveform (listening), spinner (processing), or
// streaming text bubble (responding).
// MARK: - Speech bubble

/// The little label beside the buddy: the welcome, the onboarding hint and what it points at.
/// `freshness` is 1 the moment it appears and 0 once it has settled.
struct OverlayBubble: View {
    let text: String
    var freshness: Double = 0

    @Environment(\.colorSchemeContrast) private var contrast

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.small + 1, style: .continuous)
        Text(text)
            .font(DS.font(12, .semibold))
            .foregroundColor(.white)
            .padding(.horizontal, 9)
            .padding(.vertical, 5)
            .background(
                shape
                    .fill(DS.Colors.overlayCursorBlue)
                    // A soft glow when it first appears, settling to a plain drop shadow.
                    .shadow(color: DS.Colors.overlayCursorBlue.opacity(0.25 + freshness * 0.6), radius: 3 + freshness * 14, x: 0, y: 0)
                    .shadow(color: .black.opacity(0.18), radius: 2, x: 0, y: 1)
            )
            // A light edge keeps the bubble readable on blue or busy pages.
            .overlay(shape.strokeBorder(Color.white.opacity(contrast == .increased ? 0.9 : 0.28), lineWidth: 1))
            .fixedSize()
    }
}

struct BlueCursorView: View {
    let screenFrame: CGRect
    let isFirstAppearance: Bool
    @ObservedObject var companionManager: CompanionManager
    @ObservedObject private var marks: MarkController

    @State private var cursorPosition: CGPoint
    @State private var isCursorOnThisScreen: Bool

    init(screenFrame: CGRect, isFirstAppearance: Bool, companionManager: CompanionManager) {
        self.screenFrame = screenFrame
        self.isFirstAppearance = isFirstAppearance
        self.companionManager = companionManager
        marks = companionManager.marks

        // Seed the cursor position from the current mouse location so the
        // buddy doesn't flash at (0,0) before onAppear fires.
        let mouseLocation = NSEvent.mouseLocation
        let localX = mouseLocation.x - screenFrame.origin.x
        let localY = screenFrame.height - (mouseLocation.y - screenFrame.origin.y)
        _cursorPosition = State(initialValue: CGPoint(x: localX + 35, y: localY + 25))
        _isCursorOnThisScreen = State(initialValue: screenFrame.contains(mouseLocation))
    }
    @State private var mouseFollowing: UUID?
    @State private var welcomeText: String = ""
    @State private var showWelcome: Bool = true
    @State private var bubbleSize: CGSize = .zero
    @State private var bubbleOpacity: Double = 1.0
    @State private var cursorOpacity: Double = 0.0

    // MARK: - Buddy Navigation State

    /// The buddy's current behavioral mode (following cursor, navigating, or pointing).
    @State private var buddyNavigationMode: BuddyNavigationMode = .followingCursor

    /// The rotation angle of the triangle in degrees. Default is -35° (cursor-like).
    /// Changes to face the direction of travel when navigating to a target.
    @State private var triangleRotationDegrees: Double = -35.0

    /// Speech bubble text shown when pointing at a detected element.
    @State private var navigationBubbleText: String = ""
    @State private var navigationBubbleOpacity: Double = 0.0
    @State private var navigationBubbleSize: CGSize = .zero

    /// The cursor position at the moment navigation started, used to detect
    /// if the user moves the cursor enough to cancel the navigation.
    @State private var cursorPositionWhenNavigationStarted: CGPoint = .zero

    /// Timer driving the frame-by-frame bezier arc flight animation.
    /// Invalidated when the flight completes, is canceled, or the view disappears.
    @State private var navigationAnimationTimer: Timer?

    /// Scale factor applied to the buddy triangle during flight. Grows to ~1.3x
    /// at the midpoint of the arc and shrinks back to 1.0x on landing, creating
    /// an energetic "swooping" feel.
    @State private var buddyFlightScale: CGFloat = 1.0

    /// Scale factor for the navigation speech bubble's pop-in entrance.
    /// Starts at 0.5 and springs to 1.0 when the first character appears.
    @State private var navigationBubbleScale: CGFloat = 1.0

    /// True when the buddy is flying BACK to the cursor after pointing.
    /// Only during the return flight can cursor movement cancel the animation.
    @State private var isReturningToCursor: Bool = false

    // MARK: - Target Highlight (LOCAL ADDITION: drawn ring + arrow at the pointed-at spot)

    /// Exact target (SwiftUI coords) captured when navigation starts, shown once the buddy lands.
    @State private var pendingHighlightTargetInSwiftUI: CGPoint?
    /// Non-nil while the arrow should be drawn on this screen.
    @State private var highlightedTargetInSwiftUI: CGPoint?
    /// Where the buddy rests (the arrow's tail end), away from the target so the target stays visible.
    @State private var pendingHighlightBuddyRestingPosition: CGPoint = .zero
    /// Identity of the current pointing session (see holdPointingThenFlyBack).
    @State private var currentPointingSessionIdentifier = UUID()
    @State private var highlightedBuddyRestingPosition: CGPoint = .zero

    /// The label bubble sits on the far side of the buddy from the target, never on the target itself.
    private var navigationBubbleCenterAwayFromTarget: CGPoint {
        guard let targetInSwiftUI = pendingHighlightTargetInSwiftUI ?? highlightedTargetInSwiftUI else {
            return CGPoint(x: cursorPosition.x + 10 + (navigationBubbleSize.width / 2), y: cursorPosition.y + 18)
        }
        return TargetArrowLayout.bubbleCenter(
            buddyPosition: cursorPosition,
            target: targetInSwiftUI,
            bubbleSize: navigationBubbleSize,
            screenSize: screenFrame.size
        )
    }

    private let fullWelcomeMessage = "hey! i'm thambi"

    private let navigationPointerPhrases = [
        "right here!",
        "this one!",
        "over here!",
        "click this!",
        "here it is!",
        "found it!"
    ]

    var body: some View {
        ZStack {
            // Nearly transparent background (helps with compositing)
            Color.black.opacity(0.001)

            // Welcome speech bubble (first launch only)
            if isCursorOnThisScreen && showWelcome && !welcomeText.isEmpty {
                OverlayBubble(text: welcomeText)
                    .overlay(
                        GeometryReader { geo in
                            Color.clear
                                .preference(key: SizePreferenceKey.self, value: geo.size)
                        }
                    )
                    .opacity(bubbleOpacity)
                    .position(x: cursorPosition.x + 10 + (bubbleSize.width / 2), y: cursorPosition.y + 18)
                    .animation(.spring(response: 0.2, dampingFraction: 0.6, blendDuration: 0), value: cursorPosition)
                    .animation(.easeOut(duration: 0.5), value: bubbleOpacity)
                    .onPreferenceChange(SizePreferenceKey.self) { newSize in
                        bubbleSize = newSize
                    }
            }

            // Onboarding prompt — "press control + option and say hi" streamed after the welcome message
            if isCursorOnThisScreen && companionManager.showOnboardingPrompt && !companionManager.onboardingPromptText.isEmpty {
                OverlayBubble(text: companionManager.onboardingPromptText)
                    .overlay(
                        GeometryReader { geo in
                            Color.clear
                                .preference(key: SizePreferenceKey.self, value: geo.size)
                        }
                    )
                    .opacity(companionManager.onboardingPromptOpacity)
                    .position(x: cursorPosition.x + 10 + (bubbleSize.width / 2), y: cursorPosition.y + 18)
                    .animation(.spring(response: 0.2, dampingFraction: 0.6, blendDuration: 0), value: cursorPosition)
                    .animation(.easeOut(duration: 0.4), value: companionManager.onboardingPromptOpacity)
                    .onPreferenceChange(SizePreferenceKey.self) { newSize in
                        bubbleSize = newSize
                    }
            }

            // Navigation pointer bubble — shown when buddy arrives at a detected element.
            // Pops in with a scale-bounce (0.5x → 1.0x spring) and a bright initial
            // glow that settles, creating a "materializing" effect.
            if buddyNavigationMode == .pointingAtTarget && !navigationBubbleText.isEmpty {
                OverlayBubble(text: navigationBubbleText, freshness: 1.0 - navigationBubbleScale)
                    .overlay(
                        GeometryReader { geo in
                            Color.clear
                                .preference(key: NavigationBubbleSizePreferenceKey.self, value: geo.size)
                        }
                    )
                    .scaleEffect(navigationBubbleScale)
                    .opacity(navigationBubbleOpacity)
                    .position(navigationBubbleCenterAwayFromTarget)
                    .animation(.spring(response: 0.2, dampingFraction: 0.6, blendDuration: 0), value: cursorPosition)
                    .animation(.spring(response: 0.4, dampingFraction: 0.6), value: navigationBubbleScale)
                    .animation(.easeOut(duration: 0.5), value: navigationBubbleOpacity)
                    .onPreferenceChange(NavigationBubbleSizePreferenceKey.self) { newSize in
                        navigationBubbleSize = newSize
                    }
            }

            // Everything Thambi draws on this screen as he explains it.
            ScreenMarksLayer(marks: marks, displayFrame: screenFrame)

            // What the student circled or underlined while asking, in their orange pen.
            StudentSketchLayer(sketches: ScreenSketchRules.numbered(companionManager.studentSketches, now: .distantPast).filter { $0.displayFrame == screenFrame }, displayFrame: screenFrame)

            // Drawn arrow from the buddy to just short of the exact spot being pointed at.
            if let highlightedTargetInSwiftUI {
                TargetHighlightView(target: highlightedTargetInSwiftUI, buddyRestingPosition: highlightedBuddyRestingPosition)
                    .allowsHitTesting(false)
                    .transition(.opacity)
            }

            // Blue triangle cursor — shown when idle or while TTS is playing (responding).
            // All three states (triangle, waveform, spinner) stay in the view tree
            // permanently and cross-fade via opacity so SwiftUI doesn't remove/re-insert
            // them (which caused a visible cursor "pop").
            //
            // During cursor following: fast spring animation for snappy tracking.
            // During navigation: NO implicit animation — the frame-by-frame bezier
            // timer controls position directly at 60fps for a smooth arc flight.
            // Thambi's face is the buddy: it blinks while waiting, opens its eyes wide while you
            // talk, glances about while thinking, and its mouth moves while it explains.
            // It leans a little into the direction it is flying, and stays upright otherwise.
            ThambiMascot(
                mood: buddyMascotMood,
                size: 22,
                audioLevel: companionManager.currentAudioPowerLevel,
                isActive: buddyIsVisibleOnThisScreen
            )
                .followsScreenEye()
                .rotationEffect(.degrees(buddyNavigationMode == .navigatingToTarget ? buddyFlightLeanDegrees : 0))
                .shadow(color: DS.Colors.well.opacity(0.45), radius: 3, x: 0, y: 1)
                .scaleEffect(buddyFlightScale)
                .opacity(buddyIsVisibleOnThisScreen ? cursorOpacity : 0)
                .position(cursorPosition)
                .animation(
                    buddyNavigationMode == .followingCursor
                        ? .spring(response: 0.2, dampingFraction: 0.6, blendDuration: 0)
                        : nil,
                    value: cursorPosition
                )
                .animation(.easeIn(duration: DS.Motion.normal), value: companionManager.voiceState)
                .animation(.easeOut(duration: DS.Motion.slow), value: companionManager.isOverlayOnlyForMarks)
                .animation(
                    buddyNavigationMode == .navigatingToTarget ? nil : .easeInOut(duration: 0.3),
                    value: triangleRotationDegrees
                )

            // A small waveform beside the face while you talk, so you can see it hears you.
            BlueCursorWaveformView(
                audioPowerLevel: companionManager.currentAudioPowerLevel,
                isAnimating: companionManager.voiceState == .listening
            )
                .scaleEffect(0.7)
                .opacity(buddyIsVisibleOnThisScreen && companionManager.voiceState == .listening ? cursorOpacity : 0)
                .position(x: cursorPosition.x + 24, y: cursorPosition.y)
                .animation(.spring(response: 0.2, dampingFraction: 0.6, blendDuration: 0), value: cursorPosition)
                .animation(.easeIn(duration: 0.15), value: companionManager.voiceState)

        }
        .frame(width: screenFrame.width, height: screenFrame.height)
        .ignoresSafeArea()
        .onAppear {
            // Set initial cursor position immediately before starting animation
            let mouseLocation = NSEvent.mouseLocation
            isCursorOnThisScreen = screenFrame.contains(mouseLocation)

            let swiftUIPosition = convertScreenPointToSwiftUICoordinates(mouseLocation)
            self.cursorPosition = CGPoint(x: swiftUIPosition.x + 35, y: swiftUIPosition.y + 25)

            startTrackingCursor()

            // Only show welcome message on first appearance (app start)
            // and only if the cursor starts on this screen
            if isFirstAppearance && isCursorOnThisScreen {
                withAnimation(.easeIn(duration: 2.0)) {
                    self.cursorOpacity = 1.0
                }
                DispatchQueue.main.asyncAfter(deadline: .now() + 2.0) {
                    self.bubbleOpacity = 0.0
                    startWelcomeAnimation()
                }
            } else {
                self.cursorOpacity = 1.0
            }
        }
        .onDisappear {
            mouseFollowing.map(MouseFollower.shared.stopFollowing)
            navigationAnimationTimer?.invalidate()
            marks.buddyIsGone(from: screenFrame)
        }
        // The next mark is reached from where he is.
        .onChange(of: cursorPosition, initial: true) { _, position in
            marks.buddyIs(at: position, on: screenFrame)
        }
        .onChange(of: marks.drawing) { _, drawing in
            if let drawing, drawing.displayFrame == screenFrame {
                drawMark(drawing)
            } else if drawing != nil {
                standDownBecauseNextTargetIsOnAnotherScreen()
            } else if buddyNavigationMode == .drawingMark {
                startFlyingBackToCursor()
            }
        }
        .onChange(of: companionManager.detectedElementScreenLocation) { newLocation in
            // When a UI element location is detected, navigate the buddy to
            // that position so it points at the element.
            guard let screenLocation = newLocation,
                  let displayFrame = companionManager.detectedElementDisplayFrame else {
                return
            }

            // Only navigate if the target is on THIS screen
            guard screenFrame.contains(CGPoint(x: displayFrame.midX, y: displayFrame.midY))
                  || displayFrame == screenFrame else {
                // The voice moved on to a target on another screen: stop pointing here.
                standDownBecauseNextTargetIsOnAnotherScreen()
                return
            }

            startNavigatingToElement(screenLocation: screenLocation)
        }
    }

    /// What the buddy's face is doing right now.
    private var buddyMascotMood: ThambiMascot.Mood {
        if companionManager.isControlTaskRunning {
            switch companionManager.computerControlAgent.phase {
            case .waitingForApproval: return .asking
            case .looking: return .thinking
            default: return .acting
            }
        }
        if companionManager.isTypingByVoice { return .listening }
        switch companionManager.voiceState {
        case .idle: return .idle
        case .listening: return .listening
        case .processing: return .thinking
        case .responding: return .speaking
        }
    }

    /// A gentle lean into the direction of flight (at most 14 degrees), never a full spin.
    private var buddyFlightLeanDegrees: Double {
        let heading = (triangleRotationDegrees - 90) * .pi / 180
        return max(-14, min(14, cos(heading) * 14))
    }

    /// Whether the buddy triangle should be visible on this screen.
    /// True when cursor is on this screen during normal following, or
    /// when navigating/pointing at a target on this screen. When another
    /// screen is navigating (detectedElementScreenLocation is set but this
    /// screen isn't the one animating), hide the cursor so only one buddy
    /// is ever visible at a time.
    private var buddyIsVisibleOnThisScreen: Bool {
        switch buddyNavigationMode {
        case .followingCursor:
            // If another screen's BlueCursorView is navigating to an element,
            // hide the cursor on this screen to prevent a duplicate buddy
            if companionManager.detectedElementScreenLocation != nil || marks.drawing != nil {
                return false
            }
            return isCursorOnThisScreen && !companionManager.isOverlayOnlyForMarks
        case .navigatingToTarget, .pointingAtTarget, .drawingMark:
            return true
        }
    }

    // MARK: - Cursor Tracking

    private func startTrackingCursor() {
        mouseFollowing = MouseFollower.shared.follow { mouseLocation in
            // Only touch SwiftUI state when something changed: writing the same value 60 times a
            // second redraws the overlay for nothing and keeps the CPU busy while the mouse is still.
            let isMouseOnThisScreen = self.screenFrame.contains(mouseLocation)
            if self.isCursorOnThisScreen != isMouseOnThisScreen {
                self.isCursorOnThisScreen = isMouseOnThisScreen
            }

            // LOCAL: pointing is never disturbed by mouse movement. The flight out, the arrow, the
            // wait between spoken targets and the flight back all run to completion no matter what the
            // mouse does (the upstream version cancelled the return flight if you moved >100pt).
            if self.buddyNavigationMode == .navigatingToTarget && self.isReturningToCursor {
                return
            }

            // During forward navigation or pointing, just skip cursor tracking
            if self.buddyNavigationMode != .followingCursor {
                return
            }

            // Normal cursor following
            let swiftUIPosition = self.convertScreenPointToSwiftUICoordinates(mouseLocation)
            let buddyX = swiftUIPosition.x + 35
            let buddyY = swiftUIPosition.y + 25
            let newCursorPosition = CGPoint(x: buddyX, y: buddyY)
            if self.cursorPosition != newCursorPosition {
                self.cursorPosition = newCursorPosition
            }
        }
    }

    /// Converts a macOS screen point (AppKit, bottom-left origin) to SwiftUI
    /// coordinates (top-left origin) relative to this screen's overlay window.
    private func convertScreenPointToSwiftUICoordinates(_ screenPoint: CGPoint) -> CGPoint {
        let x = screenPoint.x - screenFrame.origin.x
        let y = (screenFrame.origin.y + screenFrame.height) - screenPoint.y
        return CGPoint(x: x, y: y)
    }

    // MARK: - Element Navigation

    /// Starts animating the buddy toward a detected UI element location.
    private func startNavigatingToElement(screenLocation: CGPoint) {
        // Don't interrupt welcome animation
        guard !showWelcome || welcomeText.isEmpty else { return }

        // LOCAL: when moving between several targets, drop the previous target's drawing first.
        withAnimation(.easeOut(duration: DS.Motion.normal)) {
            highlightedTargetInSwiftUI = nil
        }
        // He may have been waiting beside a mark.
        marks.buddyIsDone(on: screenFrame)

        // Convert the AppKit screen location to SwiftUI coordinates for this screen
        let targetInSwiftUI = convertScreenPointToSwiftUICoordinates(screenLocation)
        let exactTargetInSwiftUI = CGPoint(
            x: max(0, min(targetInSwiftUI.x, screenFrame.width)),
            y: max(0, min(targetInSwiftUI.y, screenFrame.height))
        )
        pendingHighlightTargetInSwiftUI = exactTargetInSwiftUI

        // LOCAL: the buddy no longer lands ON the element. It rests away from it, at the tail of
        // an arrow that points at the exact spot, so the thing being pointed at stays fully visible.
        let clampedTarget = TargetArrowLayout.bestBuddyRestingPosition(
            forTarget: exactTargetInSwiftUI,
            screenSize: screenFrame.size,
            bubbleSize: TargetArrowLayout.estimatedBubbleSize(forLabel: companionManager.detectedElementBubbleText),
            busyness: companionManager.detectedElementLayoutMap
        )
        pendingHighlightBuddyRestingPosition = clampedTarget

        // Record the current cursor position so we can detect if the user
        // moves the mouse enough to cancel the return flight
        let mouseLocation = NSEvent.mouseLocation
        cursorPositionWhenNavigationStarted = convertScreenPointToSwiftUICoordinates(mouseLocation)

        // Enter navigation mode — stop cursor following
        buddyNavigationMode = .navigatingToTarget
        isReturningToCursor = false

        animateBezierFlightArc(to: clampedTarget) {
            guard self.buddyNavigationMode == .navigatingToTarget else { return }
            self.startPointingAtElement()
        }
    }

    /// Animates the buddy along a quadratic bezier arc from its current position
    /// to the specified destination. The triangle rotates to face its direction
    /// of travel (tangent to the curve) each frame, scales up at the midpoint
    /// for a "swooping" feel, and the glow intensifies during flight.
    private func animateBezierFlightArc(
        to destination: CGPoint,
        onComplete: @escaping () -> Void
    ) {
        navigationAnimationTimer?.invalidate()

        let startPosition = cursorPosition
        let endPosition = destination

        let deltaX = endPosition.x - startPosition.x
        let deltaY = endPosition.y - startPosition.y
        let distance = hypot(deltaX, deltaY)

        // Flight duration scales with distance: short hops are quick, long
        // flights are more dramatic. Clamped to 0.6s–1.4s.
        // With Reduce Motion on, Thambi is simply there instead of flying across the screen.
        let flightDurationSeconds = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? 0.05 : min(max(distance / 800.0, 0.6), 1.4)
        let frameInterval: Double = 1.0 / 60.0
        let totalFrames = Int(flightDurationSeconds / frameInterval)
        var currentFrame = 0

        // Control point for the quadratic bezier arc. Offset the midpoint
        // upward (negative Y in SwiftUI) so the buddy flies in a parabolic arc.
        let midPoint = CGPoint(
            x: (startPosition.x + endPosition.x) / 2.0,
            y: (startPosition.y + endPosition.y) / 2.0
        )
        let arcHeight = min(distance * 0.2, 80.0)
        let controlPoint = CGPoint(x: midPoint.x, y: midPoint.y - arcHeight)

        navigationAnimationTimer = Timer.scheduledTimer(withTimeInterval: frameInterval, repeats: true) { _ in
            currentFrame += 1

            if currentFrame > totalFrames {
                self.navigationAnimationTimer?.invalidate()
                self.navigationAnimationTimer = nil
                self.cursorPosition = endPosition
                self.buddyFlightScale = 1.0
                onComplete()
                return
            }

            // Linear progress 0→1 over the flight duration
            let linearProgress = Double(currentFrame) / Double(totalFrames)

            // Smoothstep easeInOut: 3t² - 2t³ (Hermite interpolation)
            let t = linearProgress * linearProgress * (3.0 - 2.0 * linearProgress)

            // Quadratic bezier: B(t) = (1-t)²·P0 + 2(1-t)t·P1 + t²·P2
            let oneMinusT = 1.0 - t
            let bezierX = oneMinusT * oneMinusT * startPosition.x
                        + 2.0 * oneMinusT * t * controlPoint.x
                        + t * t * endPosition.x
            let bezierY = oneMinusT * oneMinusT * startPosition.y
                        + 2.0 * oneMinusT * t * controlPoint.y
                        + t * t * endPosition.y

            self.cursorPosition = CGPoint(x: bezierX, y: bezierY)

            // Rotation: face the direction of travel by computing the tangent
            // to the bezier curve. B'(t) = 2(1-t)(P1-P0) + 2t(P2-P1)
            let tangentX = 2.0 * oneMinusT * (controlPoint.x - startPosition.x)
                         + 2.0 * t * (endPosition.x - controlPoint.x)
            let tangentY = 2.0 * oneMinusT * (controlPoint.y - startPosition.y)
                         + 2.0 * t * (endPosition.y - controlPoint.y)
            // +90° offset because the triangle's "tip" points up at 0° rotation,
            // and atan2 returns 0° for rightward movement
            self.triangleRotationDegrees = atan2(tangentY, tangentX) * (180.0 / .pi) + 90.0

            // Scale pulse: sin curve peaks at midpoint of the flight.
            // Buddy grows to ~1.3x at the apex, then shrinks back to 1.0x on landing.
            let scalePulse = sin(linearProgress * .pi)
            self.buddyFlightScale = 1.0 + scalePulse * 0.3
        }
    }

    /// Transitions to pointing mode — shows a speech bubble with a bouncy
    /// scale-in entrance and variable-speed character streaming.
    private func startPointingAtElement() {
        buddyNavigationMode = .pointingAtTarget

        // Draw the ring + arrow on the exact spot now that the buddy has landed.
        highlightedBuddyRestingPosition = pendingHighlightBuddyRestingPosition
        withAnimation(.easeOut(duration: DS.Motion.normal)) {
            highlightedTargetInSwiftUI = pendingHighlightTargetInSwiftUI
        }

        // Rotate back to default pointer angle now that we've arrived
        triangleRotationDegrees = -35.0

        // Reset navigation bubble state — start small for the scale-bounce entrance
        navigationBubbleText = ""
        navigationBubbleOpacity = 1.0
        navigationBubbleSize = .zero
        navigationBubbleScale = 0.5

        // Use custom bubble text from the companion manager (e.g. onboarding demo)
        // if available, otherwise fall back to a random pointer phrase
        let pointerPhrase = companionManager.detectedElementBubbleText
            ?? navigationPointerPhrases.randomElement()
            ?? "right here!"

        // LOCAL: each pointing session gets an identity so a stale hold/wait from an earlier
        // target can never fly the buddy home while a newer target is being pointed at.
        let pointingSessionIdentifier = UUID()
        currentPointingSessionIdentifier = pointingSessionIdentifier

        streamNavigationBubbleCharacter(phrase: pointerPhrase, characterIndex: 0) {
            // All characters streamed: stay on this target, then fly back (or move to the next
            // target when the voice reaches it).
            self.holdPointingThenFlyBack(
                pointingSessionIdentifier: pointingSessionIdentifier,
                holdStartedAt: Date()
            )
        }
    }

    /// LOCAL: holds the arrow on the current target. If more targets are still coming in time with
    /// the voice, it keeps waiting here (up to 60s) and the voice's next target takes over. When
    /// nothing more is coming it holds for 3 seconds in total, then flies back to the cursor.
    private func holdPointingThenFlyBack(pointingSessionIdentifier: UUID, holdStartedAt: Date) {
        guard buddyNavigationMode == .pointingAtTarget,
              currentPointingSessionIdentifier == pointingSessionIdentifier else { return }

        let heldSeconds = Date().timeIntervalSince(holdStartedAt)
        let isWaitingForNextSpokenTarget = companionManager.hasPendingSpeechSyncedPointTargets && heldSeconds < 60
        if isWaitingForNextSpokenTarget || heldSeconds < 3.0 {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) {
                self.holdPointingThenFlyBack(
                    pointingSessionIdentifier: pointingSessionIdentifier,
                    holdStartedAt: holdStartedAt
                )
            }
            return
        }

        navigationBubbleOpacity = 0.0
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
            guard self.buddyNavigationMode == .pointingAtTarget,
                  self.currentPointingSessionIdentifier == pointingSessionIdentifier else { return }
            self.startFlyingBackToCursor()
        }
    }

    /// LOCAL: another screen's overlay is taking over the next target, so this one stands down
    /// WITHOUT clearing the shared pointing state.
    private func standDownBecauseNextTargetIsOnAnotherScreen() {
        guard buddyNavigationMode != .followingCursor else { return }
        navigationAnimationTimer?.invalidate()
        navigationAnimationTimer = nil
        putDownPointer()
        buddyNavigationMode = .followingCursor
        isReturningToCursor = false
        marks.buddyIsDone(on: screenFrame)
    }

    /// The arrow and its label go, and anything still waiting to happen for them.
    private func putDownPointer() {
        currentPointingSessionIdentifier = UUID()
        withAnimation(.easeOut(duration: DS.Motion.normal)) {
            highlightedTargetInSwiftUI = nil
        }
        navigationBubbleText = ""
        navigationBubbleOpacity = 0.0
        navigationBubbleScale = 1.0
        triangleRotationDegrees = -35.0
        buddyFlightScale = 1.0
    }

    // MARK: - Drawing marks

    /// The buddy draws a mark: he flies to where its line starts, follows the line with the tip of
    /// his head while it is drawn, and steps aside. Only the clock decides where he is, the same one
    /// the line goes by, so the two are never apart.
    private func drawMark(_ drawing: MarkController.Drawing) {
        // The welcome is not interrupted: this mark draws itself.
        guard !showWelcome || welcomeText.isEmpty else { return marks.buddyIsDone(on: screenFrame) }
        putDownPointer()
        companionManager.clearDetectedElementLocation()
        pendingHighlightTargetInSwiftUI = nil
        buddyNavigationMode = .drawingMark
        isReturningToCursor = false

        let session = currentPointingSessionIdentifier, takeoff = cursorPosition, leftAt = MarkClock.now
        func holdingPen(at part: Double) -> CGPoint { MarkGuide.holdingPen(at: drawing.shape.penTip(at: part)) }
        func between(_ start: CGPoint, _ end: CGPoint, _ part: Double) -> CGPoint {
            CGPoint(x: start.x + (end.x - start.x) * part, y: start.y + (end.y - start.y) * part)
        }
        navigationAnimationTimer?.invalidate()
        navigationAnimationTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 60.0, repeats: true) { timer in
            let now = MarkClock.now
            if now < drawing.startsAt {
                cursorPosition = between(takeoff, holdingPen(at: 0), MarkMotion.inOut((now - leftAt) / (drawing.startsAt - leftAt)))
            } else if now < drawing.endsAt {
                cursorPosition = holdingPen(at: MarkMotion.inOut((now - drawing.startsAt) / (drawing.endsAt - drawing.startsAt)))
            } else if now < drawing.endsAt + DS.Motion.slow {
                cursorPosition = between(holdingPen(at: 1), drawing.restingSpot, MarkMotion.inOut((now - drawing.endsAt) / DS.Motion.slow))
            } else {
                timer.invalidate()
                cursorPosition = drawing.restingSpot
                waitBesideMark(session: session, since: now)
            }
        }
    }

    /// Waits for the voice's next mark or target (up to a minute), which then takes over. When
    /// nothing more is coming he goes home after a moment.
    private func waitBesideMark(session: UUID, since: Double) {
        guard buddyNavigationMode == .drawingMark, currentPointingSessionIdentifier == session else { return }
        let waited = MarkClock.now - since
        let hasMoreToShow = marks.marksToCome > 0 || companionManager.hasPendingSpeechSyncedPointTargets
        guard waited < 1.5 || (hasMoreToShow && waited < 60) else { return startFlyingBackToCursor() }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { waitBesideMark(session: session, since: since) }
    }

    /// Streams the navigation bubble text one character at a time with variable
    /// delays (30–60ms) for a natural "speaking" rhythm.
    private func streamNavigationBubbleCharacter(
        phrase: String,
        characterIndex: Int,
        onComplete: @escaping () -> Void
    ) {
        guard buddyNavigationMode == .pointingAtTarget else { return }
        guard characterIndex < phrase.count else {
            onComplete()
            return
        }

        let charIndex = phrase.index(phrase.startIndex, offsetBy: characterIndex)
        navigationBubbleText.append(phrase[charIndex])

        // On the first character, trigger the scale-bounce entrance
        if characterIndex == 0 {
            navigationBubbleScale = 1.0
        }

        let characterDelay = Double.random(in: 0.03...0.06)
        DispatchQueue.main.asyncAfter(deadline: .now() + characterDelay) {
            self.streamNavigationBubbleCharacter(
                phrase: phrase,
                characterIndex: characterIndex + 1,
                onComplete: onComplete
            )
        }
    }

    /// Flies the buddy back to the current cursor position after pointing is done.
    private func startFlyingBackToCursor() {
        withAnimation(.easeOut(duration: DS.Motion.slow)) {
            highlightedTargetInSwiftUI = nil
        }
        let mouseLocation = NSEvent.mouseLocation
        let cursorInSwiftUI = convertScreenPointToSwiftUICoordinates(mouseLocation)
        let cursorWithTrackingOffset = CGPoint(x: cursorInSwiftUI.x + 35, y: cursorInSwiftUI.y + 25)

        cursorPositionWhenNavigationStarted = cursorInSwiftUI

        buddyNavigationMode = .navigatingToTarget
        isReturningToCursor = true

        animateBezierFlightArc(to: cursorWithTrackingOffset) {
            self.finishNavigationAndResumeFollowing()
        }
    }

    /// Returns the buddy to normal cursor-following mode after navigation completes.
    private func finishNavigationAndResumeFollowing() {
        navigationAnimationTimer?.invalidate()
        navigationAnimationTimer = nil
        highlightedTargetInSwiftUI = nil
        pendingHighlightTargetInSwiftUI = nil
        buddyNavigationMode = .followingCursor
        isReturningToCursor = false
        triangleRotationDegrees = -35.0
        buddyFlightScale = 1.0
        navigationBubbleText = ""
        navigationBubbleOpacity = 0.0
        navigationBubbleScale = 1.0
        companionManager.clearDetectedElementLocation()
        marks.buddyIsDone(on: screenFrame)
    }

    // MARK: - Welcome Animation

    private func startWelcomeAnimation() {
        withAnimation(.easeIn(duration: 0.4)) {
            self.bubbleOpacity = 1.0
        }

        var currentIndex = 0
        Timer.scheduledTimer(withTimeInterval: 0.03, repeats: true) { timer in
            guard currentIndex < self.fullWelcomeMessage.count else {
                timer.invalidate()
                // Hold the text for 2 seconds, then fade it out
                DispatchQueue.main.asyncAfter(deadline: .now() + 2.0) {
                    self.bubbleOpacity = 0.0
                }
                DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) {
                    self.showWelcome = false
                    // Show the "press control + option and say hi" hint right after the welcome text disappears
                    self.companionManager.showOnboardingHint()
                }
                return
            }

            let index = self.fullWelcomeMessage.index(self.fullWelcomeMessage.startIndex, offsetBy: currentIndex)
            self.welcomeText.append(self.fullWelcomeMessage[index])
            currentIndex += 1
        }
    }
}

// MARK: - Blue Cursor Waveform

/// A small blue waveform that replaces the triangle cursor while
/// the user is holding the push-to-talk shortcut and speaking.
private struct BlueCursorWaveformView: View {
    let audioPowerLevel: CGFloat
    /// The view stays in the tree (hidden) when not listening; it must not redraw then, or the
    /// app burns CPU all day for an invisible animation.
    let isAnimating: Bool

    private let barCount = 5
    private let listeningBarProfile: [CGFloat] = [0.4, 0.7, 1.0, 0.7, 0.4]

    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 36.0, paused: !isAnimating)) { timelineContext in
            HStack(alignment: .center, spacing: 2) {
                ForEach(0..<barCount, id: \.self) { barIndex in
                    RoundedRectangle(cornerRadius: 1.5, style: .continuous)
                        .fill(DS.Colors.overlayCursorBlue)
                        .frame(
                            width: 2,
                            height: barHeight(
                                for: barIndex,
                                timelineDate: timelineContext.date
                            )
                        )
                }
            }
            .shadow(color: DS.Colors.overlayCursorBlue.opacity(0.6), radius: 6, x: 0, y: 0)
            .animation(.linear(duration: 0.08), value: audioPowerLevel)
        }
    }

    private func barHeight(for barIndex: Int, timelineDate: Date) -> CGFloat {
        let animationPhase = CGFloat(timelineDate.timeIntervalSinceReferenceDate * 3.6) + CGFloat(barIndex) * 0.35
        let normalizedAudioPowerLevel = max(audioPowerLevel - 0.008, 0)
        let easedAudioPowerLevel = pow(min(normalizedAudioPowerLevel * 2.85, 1), 0.76)
        let reactiveHeight = easedAudioPowerLevel * 10 * listeningBarProfile[barIndex]
        let idlePulse = (sin(animationPhase) + 1) / 2 * 1.5
        return 3 + reactiveHeight + idlePulse
    }
}

// MARK: - Blue Cursor Spinner

/// A small blue spinning indicator that replaces the triangle cursor
/// while the AI is processing a voice input.
private struct BlueCursorSpinnerView: View {
    /// Only spins while it is showing; hidden, it costs nothing.
    let isAnimating: Bool

    private static let secondsPerTurn = 0.8

    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !isAnimating)) { timelineContext in
            let turns = timelineContext.date.timeIntervalSinceReferenceDate / Self.secondsPerTurn
            Circle()
                .trim(from: 0.15, to: 0.85)
                .stroke(
                    AngularGradient(
                        colors: [
                            DS.Colors.overlayCursorBlue.opacity(0.0),
                            DS.Colors.overlayCursorBlue
                        ],
                        center: .center
                    ),
                    style: StrokeStyle(lineWidth: 2.5, lineCap: .round)
                )
                .frame(width: 14, height: 14)
                .rotationEffect(.degrees(turns.truncatingRemainder(dividingBy: 1) * 360))
                .shadow(color: DS.Colors.overlayCursorBlue.opacity(0.6), radius: 6, x: 0, y: 0)
        }
    }
}

// Manager for overlay windows — creates one per screen so the cursor
// buddy seamlessly follows the cursor across multiple monitors.
@MainActor
class OverlayWindowManager {
    private var overlayWindows: [OverlayWindow] = []
    var hasShownOverlayBefore = false

    func showOverlay(onScreens screens: [NSScreen], companionManager: CompanionManager) {
        // Hide any existing overlays
        hideOverlay()

        // Track if this is the first time showing overlay (welcome message)
        let isFirstAppearance = !hasShownOverlayBefore
        hasShownOverlayBefore = true

        // Create one overlay window per screen
        for screen in screens {
            let window = OverlayWindow(screen: screen)

            let contentView = BlueCursorView(
                screenFrame: screen.frame,
                isFirstAppearance: isFirstAppearance,
                companionManager: companionManager
            )

            let hostingView = NSHostingView(rootView: contentView)
            hostingView.frame = screen.frame
            window.contentView = hostingView

            overlayWindows.append(window)
            window.orderFrontRegardless()
        }
    }

    func hideOverlay() {
        for window in overlayWindows {
            window.orderOut(nil)
            window.contentView = nil
        }
        overlayWindows.removeAll()
    }

    /// Fades out overlay windows over `duration` seconds, then removes them.
    func fadeOutAndHideOverlay(duration: TimeInterval = 0.4) {
        let windowsToFade = overlayWindows
        overlayWindows.removeAll()

        NSAnimationContext.runAnimationGroup({ context in
            context.duration = duration
            context.timingFunction = CAMediaTimingFunction(name: .easeIn)
            for window in windowsToFade {
                window.animator().alphaValue = 0
            }
        }, completionHandler: {
            for window in windowsToFade {
                window.orderOut(nil)
                window.contentView = nil
            }
        })
    }

    func isShowingOverlay() -> Bool {
        return !overlayWindows.isEmpty
    }
}

// MARK: - Target Highlight (LOCAL ADDITION)

/// Draws a single arrow from the buddy to just short of the exact spot Thambi is pointing at.
/// Arrow only (no circles), and the arrow stops short of the target and sits off to one side,
/// so the thing being pointed at is never covered. The shaft draws on, the head follows, the arrow
/// bobs twice toward the target and is then perfectly still. White under-strokes keep it readable
/// on both light and dark slides.
struct TargetHighlightView: View {
    let target: CGPoint
    let buddyRestingPosition: CGPoint
    /// True draws the finished arrow at once, with no movement (pictures of the overlay).
    var startsDrawn = false

    @State private var landedAt = MarkClock.now
    @State private var isStill = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private let blueStrokeStyle = StrokeStyle(lineWidth: 5, lineCap: .round, lineJoin: .round)
    private let whiteOutlineStrokeStyle = StrokeStyle(lineWidth: 9, lineCap: .round, lineJoin: .round)

    /// The shaft, then the head, then the bobs.
    private static let drawnAfter = DS.Motion.slow + DS.Motion.quick
    private static let stillAfter = drawnAfter + Double(MarkMotion.pointerBobs) * MarkMotion.pointerBobDuration

    var body: some View {
        // Pictures, and Reduce Motion: the finished arrow at once.
        let isFinished = startsDrawn || reduceMotion || isStill
        TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: isFinished)) { _ in
            arrow(at: isFinished ? Self.stillAfter : MarkClock.now - landedAt)
        }
        .task {
            guard !isFinished else { return }
            try? await Task.sleep(nanoseconds: UInt64(Self.stillAfter * 1_000_000_000))
            if !Task.isCancelled { isStill = true }
        }
    }

    private func arrow(at time: Double) -> some View {
        let ends = TargetArrowLayout.arrowEndpoints(target: target, buddyRestingPosition: buddyRestingPosition)
        let length = max(hypot(ends.head.x - ends.tail.x, ends.head.y - ends.tail.y), 0.001)
        let bob = MarkMotion.pointerBob(at: time - Self.drawnAfter, reduceMotion: false)
        let shaft = HighlightArrowShaftShape(tail: ends.tail, head: ends.head).trim(from: 0, to: MarkMotion.out(time / DS.Motion.slow))
        let head = HighlightArrowHeadShape(tail: ends.tail, head: ends.head)
        let headOpacity = MarkMotion.out((time - DS.Motion.slow) / DS.Motion.quick)
        return ZStack {
            shaft.stroke(Color.white, style: whiteOutlineStrokeStyle)
            head.stroke(Color.white, style: whiteOutlineStrokeStyle).opacity(headOpacity)
            shaft.stroke(DS.Colors.overlayCursorBlue, style: blueStrokeStyle)
            head.stroke(DS.Colors.overlayCursorBlue, style: blueStrokeStyle).opacity(headOpacity)
        }
        .offset(x: (ends.head.x - ends.tail.x) / length * bob, y: (ends.head.y - ends.tail.y) / length * bob)
    }
}

private struct HighlightArrowShaftShape: Shape {
    let tail: CGPoint
    let head: CGPoint

    func path(in rect: CGRect) -> Path {
        var shaftPath = Path()
        shaftPath.move(to: tail)
        shaftPath.addLine(to: head)
        return shaftPath
    }
}

private struct HighlightArrowHeadShape: Shape {
    let tail: CGPoint
    let head: CGPoint

    func path(in rect: CGRect) -> Path {
        let travelAngle = atan2(head.y - tail.y, head.x - tail.x)
        let headLength: CGFloat = 24
        let headSpreadAngle = CGFloat.pi / 7
        let leftBarbPoint = CGPoint(
            x: head.x - headLength * cos(travelAngle - headSpreadAngle),
            y: head.y - headLength * sin(travelAngle - headSpreadAngle)
        )
        let rightBarbPoint = CGPoint(
            x: head.x - headLength * cos(travelAngle + headSpreadAngle),
            y: head.y - headLength * sin(travelAngle + headSpreadAngle)
        )
        var headPath = Path()
        headPath.move(to: leftBarbPoint)
        headPath.addLine(to: head)
        headPath.addLine(to: rightBarbPoint)
        return headPath
    }
}
