//
//  MarkPersistence.swift
//  leanring-buddy
//
//  How long marks stay on the screen, how numbers are counted, which mark is shown clearly while
//  the others go faint, when marks belong to a page that is no longer there, and what the next
//  question is told about them. `MarkBoard` holds the marks and is changed by what happens; the
//  overlay only draws what it holds. Nothing here looks at the screen or at the clock.
//
//  For each question, in this order: `pictureTaken` (is it still the same page?), `note` (for the
//  question), `questionAsked`. Then `show` for each mark as the voice reaches it, `answerEnded` or
//  `answerStopped` however the answer ends, and `stayIsOver` 7 seconds after the voice.
//
//  Core/Marks/MarkPersistence.cs is the same file for Windows, tested with the same cases.
//

import CoreGraphics
import Foundation

nonisolated enum MarkPersistence {
    /// Kept marks never pile up beyond this. The oldest go first.
    static let mostMarks = 20
    /// How long marks stay after the voice stops, in seconds, when nothing else was chosen.
    static let stayAfterSpeech = 7.0

    static let clearTitle = "Clear"
    static let lastPageTitle = "Marks are from the last page. Clear"

    // MARK: - Is it still the same page?

    /// Two fingerprints of one place show different pages when the steps from each cell to the next
    /// one in its row changed by more than this on average (out of 255), or when the whole place
    /// became this much lighter or darker. Measured on rendered pages: compression, a blinking
    /// caret and a row lighting up under the pointer stay at 2 or below, other words and a scrolled
    /// page are nearly always above 2.5.
    static let changedPattern = 2.5
    static let changedBrightness = 40.0

    /// Compares two `ScreenBrightness.fingerprint`s. When one is missing nothing is claimed.
    static func looksDifferent(_ before: [UInt8], _ after: [UInt8]) -> Bool {
        guard !before.isEmpty, before.count == after.count else { return false }
        let changes = zip(before, after).map { Double($1) - Double($0) }
        var steps = 0.0, count = 0.0
        for index in 1..<changes.count where index % ScreenBrightness.fingerprintColumns != 0 {
            steps += abs(changes[index] - changes[index - 1])
            count += 1
        }
        let overall = changes.reduce(0, +) / Double(changes.count)
        return steps > changedPattern * count || abs(overall) > changedBrightness
    }

    /// Keys that turn the page of a slideshow: the arrows, space, page down and page up (Mac key codes).
    static func turnsThePage(keyCode: UInt16) -> Bool {
        [123, 124, 125, 126, 49, 121, 116].contains(keyCode)
    }
}

/// What can be told about the page without taking a picture: which window is in front, where it
/// is, and the screens. Thambi's own windows never count as the one in front.
nonisolated struct MarkPage: Sendable {
    let windowNumber: Int
    let windowFrame: CGRect
    let displays: [CGRect]

    func isSame(as other: MarkPage) -> Bool {
        func isClose(_ one: CGRect, _ two: CGRect) -> Bool {
            abs(one.minX - two.minX) <= 2 && abs(one.minY - two.minY) <= 2 && abs(one.maxX - two.maxX) <= 2 && abs(one.maxY - two.maxY) <= 2
        }
        return windowNumber == other.windowNumber && isClose(windowFrame, other.windowFrame)
            && displays.count == other.displays.count && displays.allSatisfy { other.displays.contains($0) }
    }

    /// The window in front covers a whole screen, as a slideshow does. Only then do the keys of
    /// `turnsThePage` turn a page; anywhere else they are ordinary typing.
    var fillsAScreen: Bool {
        displays.contains { windowFrame.minX <= $0.minX + 2 && windowFrame.minY <= $0.minY + 2 && windowFrame.maxX >= $0.maxX - 2 && windowFrame.maxY >= $0.maxY - 2 }
    }
}

/// One mark on the screen, with everything needed to draw it at any moment.
nonisolated struct ShownMark: Identifiable, Sendable {
    let mark: ScreenMark
    /// Counted by the app for a number mark. Nil for every other kind.
    let number: Int?
    let shape: MarkShape
    fileprivate(set) var timeline: MarkTimeline
    /// The page it was drawn on is no longer there.
    fileprivate(set) var isFromLastPage = false
    /// What was in front when its question was asked.
    fileprivate var page: MarkPage?
    fileprivate var pageWasTurned = false

    var id: UUID { mark.id }
    var isLeaving: Bool { timeline.leavesAt != nil }
}

nonisolated struct MarkBoard: Sendable {
    enum Outcome: Sendable {
        /// A new mark, now the last in `marks`.
        case drawn
        /// The mark was there already. It pulses again instead.
        case pulsed
        /// The page has changed since the question's picture, so its place would be wrong.
        case skipped
    }

    /// Oldest first. A mark that is leaving stays in the list until it has gone.
    private(set) var marks: [ShownMark] = []
    /// The number the next number mark gets.
    private(set) var nextNumber = 1
    /// From the question until the voice stops.
    private(set) var isAnswering = false
    /// The mark the voice is talking about. The others are fainter until the answer ends.
    private var current: UUID?
    /// The page of the question being answered, and whether it is still there.
    private var page: MarkPage?
    private var pageIsThere = true
    private var pageWasTurned = false

    /// True while there is something to clear.
    var isShowing: Bool { marks.contains { !$0.isLeaving } }
    /// The newest mark that is staying: the "Clear" chip goes beside it.
    var newest: ShownMark? { marks.last { !$0.isLeaving } }

    // MARK: - An answer

    /// A new question. Marks of earlier answers go, unless they stay until they are cleared; a
    /// spotlight always goes. Numbers start again at 1 when nothing stays. `page` is what was in
    /// front for the question's picture.
    mutating func questionAsked(page: MarkPage? = nil, keep: MarkKeep, at time: Double) {
        leave(at: time) { keep != .untilCleared || $0.mark.kind == .spotlight }
        if !isShowing { nextNumber = 1 }
        isAnswering = true
        current = nil
        self.page = page
        pageIsThere = true
        pageWasTurned = false
        refresh(at: time)
    }

    /// The voice has reached a mark. `startingAt` may be a little later than `time`, when the
    /// buddy first flies to where the line begins.
    @discardableResult
    mutating func show(_ mark: ScreenMark, options: MarkOptions, reduceMotion: Bool, at time: Double, startingAt: Double? = nil) -> Outcome {
        guard pageIsThere, !pageWasTurned else { return .skipped }
        // One pen: a line still waiting for the buddy starts now, and he goes straight on to this one.
        for index in marks.indices { marks[index].timeline = marks[index].timeline.startingNow(at: time) }

        if let index = marks.lastIndex(where: { !$0.isLeaving && $0.mark.isSamePlace(as: mark) }) {
            if !marks[index].isFromLastPage {
                marks[index].timeline = marks[index].timeline.revisited(at: time)
                current = marks[index].id
                refresh(at: time)
                return .pulsed
            }
            // The same spot, but on a page that has gone: the old mark makes room for the new one.
            marks[index].timeline = marks[index].timeline.leaving(at: time)
        }
        // Two dimmed screens on top of each other would hide everything.
        if mark.kind == .spotlight { leave(at: time) { $0.mark.kind == .spotlight } }

        let shape = MarkShape(mark, style: options.style)
        let timeline = MarkTimeline(startsAt: max(time, startingAt ?? time), length: shape.length, blinks: options.blinks, reduceMotion: reduceMotion)
        marks.append(ShownMark(mark: mark, number: mark.kind == .number ? nextNumber : nil, shape: shape, timeline: timeline, page: page))
        if mark.kind == .number { nextNumber += 1 }
        current = mark.id
        for _ in 0..<max(0, marks.count { !$0.isLeaving } - MarkPersistence.mostMarks) {
            guard let oldest = marks.firstIndex(where: { !$0.isLeaving }) else { break }
            marks[oldest].timeline = marks[oldest].timeline.leaving(at: time)
        }
        refresh(at: time)
        return .drawn
    }

    /// The voice has said everything: all marks are shown clearly again.
    mutating func answerEnded(at time: Double) {
        isAnswering = false
        current = nil
        refresh(at: time)
    }

    /// The student stopped the answer (Escape). Marks that only stay for a few seconds go at once.
    /// The others stay, so that a second Escape can clear them.
    mutating func answerStopped(keep: MarkKeep, at time: Double) {
        answerEnded(at: time)
        if keep == .sevenSeconds { clear(at: time) }
    }

    /// Seven seconds after the voice. A spotlight always goes now: the screen never stays dim.
    mutating func stayIsOver(keep: MarkKeep, at time: Double) {
        guard !isAnswering else { return }
        leave(at: time) { keep == .sevenSeconds || $0.mark.kind == .spotlight }
    }

    /// The student cleared the marks.
    mutating func clear(at time: Double) {
        leave(at: time) { _ in true }
    }

    // MARK: - The page underneath

    /// What is in front now, told whenever the window in front or the screens may have changed.
    /// Marks of another page go, or turn faint when they stay until cleared. When their own page is
    /// in front again they are clear again.
    mutating func pageIs(_ now: MarkPage, keep: MarkKeep, at time: Double) {
        if let page { pageIsThere = now.isSame(as: page) }
        for index in marks.indices {
            guard let own = marks[index].page else { continue }
            marks[index].isFromLastPage = marks[index].pageWasTurned || !now.isSame(as: own)
        }
        pageMayHaveChanged(keep: keep, at: time)
    }

    /// A slideshow took a key that turns its page.
    mutating func pageTurned(keep: MarkKeep, at time: Double) {
        pageWasTurned = true
        for index in marks.indices {
            marks[index].pageWasTurned = true
            marks[index].isFromLastPage = true
        }
        pageMayHaveChanged(keep: keep, at: time)
    }

    /// The next question's picture: the only time Thambi looks at the screen again. Each mark's
    /// place is compared with what was under it before, which also finds a slide turned back.
    mutating func pictureTaken(_ screens: [MarkScreen], page: MarkPage? = nil, keep: MarkKeep, at time: Double) {
        for index in marks.indices {
            let mark = marks[index].mark
            guard let brightness = screens.first(where: { $0.displayFrame == mark.displayFrame })?.layoutMap?.brightness else { continue }
            let now = brightness.fingerprint(of: MarkPlacing.lookedAt(by: mark))
            guard !now.isEmpty, now.count == mark.fingerprint.count else { continue }
            let isOther = MarkPersistence.looksDifferent(mark.fingerprint, now)
            marks[index].isFromLastPage = isOther
            if !isOther {
                marks[index].pageWasTurned = false
                marks[index].page = page ?? marks[index].page
            }
        }
        pageMayHaveChanged(keep: keep, at: time)
    }

    private mutating func pageMayHaveChanged(keep: MarkKeep, at time: Double) {
        if keep != .untilCleared { leave(at: time) { $0.isFromLastPage } }
        refresh(at: time)
    }

    // MARK: - For the overlay

    /// Forgets marks that have finished leaving.
    mutating func removeGone(at time: Double) {
        marks.removeAll { $0.timeline.isGone(at: time) }
    }

    /// True when nothing on the board changes any more, so the drawing can stop.
    func isSettled(at time: Double) -> Bool {
        marks.allSatisfy { $0.timeline.isSettled(at: time) }
    }

    /// The words on the small chip that clears the marks, or nil when it is not shown: while an
    /// answer is being spoken, and when marks go by themselves.
    func chipTitle(keep: MarkKeep) -> String? {
        guard keep != .sevenSeconds, !isAnswering, isShowing else { return nil }
        return marks.allSatisfy { $0.isLeaving || $0.isFromLastPage } ? MarkPersistence.lastPageTitle : MarkPersistence.clearTitle
    }

    // MARK: - For the next question

    /// One line for the user's message about the marks that were showing when the question was
    /// asked, so "what about number 2?" works although they are not in the picture. Nil when there
    /// are none. `screens` are the pictures in the order they are sent.
    func note(on screens: [MarkScreen], keep: MarkKeep) -> String? {
        let places = marks.compactMap { shown -> String? in
            guard !shown.isLeaving, let index = screens.firstIndex(where: { $0.displayFrame == shown.mark.displayFrame }) else { return nil }
            let label = Self.cleaned(shown.mark.label)
            let name = shown.mark.kind.rawValue + (shown.number.map { " \($0)" } ?? "") + (label.isEmpty ? "" : " \"\(label)\"")
            guard !shown.isFromLastPage else { return name + " on an earlier page" }
            return name + " " + Self.place(of: shown.mark, on: screens[index]) + (screens.count > 1 ? " on screen \(index + 1)" : "")
        }
        guard !places.isEmpty else { return nil }
        let after: String
        if keep != .untilCleared {
            after = "they go away now, so mark a place again if you talk about it."
        } else if nextNumber > 1 {
            after = "they stay there. the next number mark will be \(nextNumber)."
        } else {
            after = "they stay there."
        }
        return "\n\n(marks from earlier answers, on the screen when the user asked but left out of the picture: \(places.joined(separator: "; ")). \(after))"
    }

    /// Where a mark is, in the pixels of the new picture.
    private static func place(of mark: ScreenMark, on screen: MarkScreen) -> String {
        func pixel(_ point: CGPoint) -> String {
            guard screen.displayFrame.width > 0, screen.displayFrame.height > 0 else { return "(0,0)" }
            let x = (point.x / screen.displayFrame.width * screen.pixelSize.width).rounded(), y = (point.y / screen.displayFrame.height * screen.pixelSize.height).rounded()
            return "(\(Int(max(0, min(x, screen.pixelSize.width)))),\(Int(max(0, min(y, screen.pixelSize.height)))))"
        }
        let rect = mark.localRect
        switch mark.kind {
        case .number, .tick, .cross, .circle: return "at " + pixel(CGPoint(x: rect.midX, y: rect.midY))
        case .arrow: return "from " + pixel(mark.arrow?.from ?? rect.origin) + " to " + pixel(mark.arrow?.to ?? CGPoint(x: rect.maxX, y: rect.maxY))
        case .box, .underline, .highlight, .bracket, .spotlight:
            return "from " + pixel(rect.origin) + " to " + pixel(CGPoint(x: rect.maxX, y: rect.maxY))
        }
    }

    /// A label as it can stand in quotes on one line.
    private static func cleaned(_ label: String) -> String {
        let words = label.replacingOccurrences(of: "\"", with: "").split(whereSeparator: \.isWhitespace).joined(separator: " ")
        return String(words.prefix(SpeechTimedTags.maximumLabelCharacters))
    }

    // MARK: - Small helpers

    private mutating func leave(at time: Double, where isLeaving: (ShownMark) -> Bool) {
        for index in marks.indices where isLeaving(marks[index]) { marks[index].timeline = marks[index].timeline.leaving(at: time) }
    }

    /// How strongly each mark is shown now.
    private mutating func refresh(at time: Double) {
        for index in marks.indices where !marks[index].isLeaving {
            let level = marks[index].isFromLastPage ? MarkMotion.lastPageOpacity
                : current == nil || current == marks[index].id ? 1 : MarkMotion.quietOpacity
            marks[index].timeline = marks[index].timeline.emphasised(level, at: time)
        }
    }
}
