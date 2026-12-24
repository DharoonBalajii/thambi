//
//  MarkMotion.swift
//  leanring-buddy
//
//  How a mark on the screen moves: drawn along its line, two soft pulses, then its label, going
//  faint while the next one is drawn, and leaving. One pure timeline worked out from the time
//  alone, so any moment can be drawn or tested by itself, and the drawing loop knows when it can
//  stop. The shared timings and curves for the rest of the app are here too (`DS.Motion`).
//
//  Core/Design/MarkMotion.cs is the same file for Windows: same numbers, same test table.
//

import Foundation

nonisolated enum MarkMotion {

    // MARK: - Shared timings, in seconds, and the two curves

    /// A small change: a label, a press.
    static let quick = 0.12
    /// Most things.
    static let normal = 0.22
    /// Something large, or far to go.
    static let slow = 0.4

    /// For arriving: quick at first, gentle at the end (cubic).
    static func out(_ time: Double) -> Double {
        let left = 1 - fraction(time)
        return 1 - left * left * left
    }

    /// For moving, and for a line being drawn: gentle at both ends.
    static func inOut(_ time: Double) -> Double {
        let part = fraction(time)
        return part < 0.5 ? 2 * part * part : 1 - (2 - 2 * part) * (2 - 2 * part) / 2
    }

    /// Kept between 0 and 1. Anything that is not a number counts as 0.
    static func fraction(_ value: Double) -> Double {
        value > 0 ? (value < 1 ? value : 1) : 0
    }

    // MARK: - Drawing a mark

    /// A long box takes longer than a short underline, but nobody waits a second for either.
    static func drawDuration(length: Double) -> Double {
        guard length > 0 else { return 0.3 }
        return min(max(0.25 + length / 1400, 0.3), 0.9)
    }

    /// The dot that leads the line is this much wider than the line.
    static let penTipExtra = 3.0
    /// The label comes after its shape: "here, and this is what it is".
    static let labelDelay = 0.1
    static let labelFade = 0.12

    // MARK: - Pulses

    static let pulses = 2
    /// Two pulses take 0.9 s, so there are never more than three flashes in a second.
    static let pulseDuration = 0.45
    static let pulseLineScale = 1.6
    /// How far the colour moves toward white at the height of a pulse.
    static let pulseBrightness = 0.25

    // MARK: - Faint, and leaving

    /// Earlier marks while a later one is being talked about.
    static let quietOpacity = 0.55
    /// Marks that were made on a page that is no longer there.
    static let lastPageOpacity = 0.35
    static let emphasisFade = 0.2
    static let leaveDuration = 0.25
    static let leaveScale = 0.97

    /// With Reduce Motion a mark never moves. It is this much thicker instead of pulsing.
    static let reducedMotionLineScale = 1.25

    // MARK: - The pointer arrow

    static let pointerBobs = 2
    static let pointerBobDistance = 7.0
    static let pointerBobDuration = 0.5

    /// How far the arrow has moved toward what it points at, `time` seconds after it landed: two
    /// bobs, then perfectly still.
    static func pointerBob(at time: Double, reduceMotion: Bool) -> Double {
        guard !pointerIsSettled(at: time, reduceMotion: reduceMotion), time > 0 else { return 0 }
        return pointerBobDistance * (1 - cos(2 * .pi * time / pointerBobDuration)) / 2
    }

    static func pointerIsSettled(at time: Double, reduceMotion: Bool) -> Bool {
        reduceMotion || time >= Double(pointerBobs) * pointerBobDuration
    }
}

/// How a mark looks at one moment.
nonisolated struct MarkFrame: Equatable, Sendable {
    /// How much of the line is there, 0 to 1. The dim of a spotlight and the fill of a band follow it.
    var drawn = 1.0
    /// The dot at the front of the line, only while the line is being drawn.
    var showsPenTip = false
    var labelOpacity = 1.0
    /// Every line is this many times its width.
    var lineScale = 1.0
    /// How far the colour moves toward white, 0 to 1.
    var brightness = 0.0
    /// The whole mark, its label included.
    var opacity = 1.0
    /// The whole mark, about its middle.
    var scale = 1.0
}

/// One mark's life from the moment its line starts. Times are seconds on any clock that only goes
/// forward. Each change gives a new timeline, so one being drawn is never altered half-way.
nonisolated struct MarkTimeline: Equatable, Sendable {
    /// The length of the mark's line, in points.
    let length: Double
    let blinks: Bool
    let reduceMotion: Bool
    /// When the line starts. It may be a little ahead: the buddy is on his way.
    private(set) var startsAt: Double
    /// When the mark began to leave, or nil while it stays.
    private(set) var leavesAt: Double?
    private var pulsesAt: Double
    private var pulseCount: Int
    private var emphasisFrom = 1.0
    private var emphasisAt: Double
    /// How strongly the mark is shown, or is on its way to being shown: 1, 0.55 or 0.35.
    private(set) var emphasis = 1.0

    init(startsAt: Double, length: Double, blinks: Bool = true, reduceMotion: Bool = false) {
        self.length = length
        self.blinks = blinks
        self.reduceMotion = reduceMotion
        self.startsAt = startsAt
        emphasisAt = startsAt
        pulsesAt = startsAt + (reduceMotion ? 0 : MarkMotion.drawDuration(length: length))
        pulseCount = blinks && !reduceMotion ? MarkMotion.pulses : 0
    }

    /// When the line is finished.
    var drawnAt: Double { reduceMotion ? startsAt : startsAt + MarkMotion.drawDuration(length: length) }

    // MARK: - What can happen to it

    /// The buddy is not coming after all: the line starts now instead of when he would have arrived.
    func startingNow(at time: Double) -> MarkTimeline {
        guard time < startsAt else { return self }
        var changed = self
        changed.pulsesAt -= startsAt - time
        changed.startsAt = time
        return changed
    }

    /// The voice came back to this mark: it pulses twice again instead of being drawn twice. A
    /// pulse already under way finishes first, so the line never jumps and never flashes faster.
    func revisited(at time: Double) -> MarkTimeline {
        guard blinks, !reduceMotion, leavesAt == nil, time >= pulsesAt else { return self }
        var changed = self
        if time < pulsesAt + Double(pulseCount) * MarkMotion.pulseDuration {
            changed.pulseCount = Int((time - pulsesAt) / MarkMotion.pulseDuration) + 1 + MarkMotion.pulses
        } else {
            changed.pulsesAt = time
            changed.pulseCount = MarkMotion.pulses
        }
        return changed
    }

    /// Fainter, or back to full. Starts from however it looks at this moment.
    func emphasised(_ level: Double, at time: Double) -> MarkTimeline {
        guard level != emphasis else { return self }
        var changed = self
        changed.emphasisFrom = shownEmphasis(at: time)
        changed.emphasis = level
        changed.emphasisAt = time
        return changed
    }

    /// Begins to leave. One that is already leaving goes on as it was, and one whose line had not
    /// started yet is never drawn.
    func leaving(at time: Double) -> MarkTimeline {
        guard leavesAt == nil else { return self }
        var changed = self
        changed.leavesAt = time
        if time < startsAt { changed.startsAt = .infinity }
        return changed
    }

    // MARK: - What it looks like

    func frame(at time: Double) -> MarkFrame {
        var frame = MarkFrame()
        let hasStarted = time >= startsAt
        if reduceMotion {
            frame.drawn = hasStarted ? 1 : 0
            frame.labelOpacity = frame.drawn
            frame.lineScale = MarkMotion.reducedMotionLineScale
        } else {
            frame.drawn = MarkMotion.inOut((time - startsAt) / MarkMotion.drawDuration(length: length))
            frame.showsPenTip = hasStarted && time < drawnAt
            frame.labelOpacity = MarkMotion.out((time - drawnAt - MarkMotion.labelDelay) / MarkMotion.labelFade)
            let pulse = pulse(at: time)
            frame.lineScale = 1 + (MarkMotion.pulseLineScale - 1) * pulse
            frame.brightness = MarkMotion.pulseBrightness * pulse
        }
        let gone = leftBy(time)
        frame.opacity = shownEmphasis(at: time) * (1 - gone)
        frame.scale = reduceMotion ? 1 : 1 - (1 - MarkMotion.leaveScale) * gone
        return frame
    }

    /// True when nothing changes any more, so nothing has to be redrawn.
    func isSettled(at time: Double) -> Bool {
        if let leavesAt { return time >= leavesAt + (reduceMotion ? 0 : MarkMotion.leaveDuration) }
        if reduceMotion { return time >= startsAt }
        return time >= drawnAt + MarkMotion.labelDelay + MarkMotion.labelFade
            && time >= pulsesAt + Double(pulseCount) * MarkMotion.pulseDuration
            && (emphasisFrom == emphasis || time >= emphasisAt + MarkMotion.emphasisFade)
    }

    /// True when it has left and can be forgotten.
    func isGone(at time: Double) -> Bool { leavesAt != nil && isSettled(at: time) }

    /// 0 between pulses, 1 at the height of one.
    private func pulse(at time: Double) -> Double {
        let since = time - pulsesAt
        guard since > 0, since < Double(pulseCount) * MarkMotion.pulseDuration else { return 0 }
        let position = since / MarkMotion.pulseDuration
        return sin(.pi * (position - position.rounded(.down)))
    }

    private func shownEmphasis(at time: Double) -> Double {
        guard !reduceMotion else { return emphasis }
        return emphasisFrom + (emphasis - emphasisFrom) * MarkMotion.inOut((time - emphasisAt) / MarkMotion.emphasisFade)
    }

    private func leftBy(_ time: Double) -> Double {
        guard let leavesAt else { return 0 }
        return reduceMotion ? (time >= leavesAt ? 1 : 0) : MarkMotion.inOut((time - leavesAt) / MarkMotion.leaveDuration)
    }
}
