//
//  MarkController.swift
//  leanring-buddy
//
//  Thambi's marks while the app runs. The rules (`MarkBoard`, `MarkTimeline`) say what is on the
//  screen and how it looks at any moment; this gives them the time, the settings and the news: a
//  question was asked, the voice reached a mark, the window in front changed, the student cleared.
//
//  Nothing runs while nothing moves. The overlay redraws only while `isMoving`, the window in front
//  is followed only while there are marks, by its own notifications, and the screen is never looked
//  at from here: the only pictures are the ones a question took anyway (`questionAsked`).
//

import AppKit
import Combine
import Foundation

/// The clock of everything drawn over the screen. It only goes forward, whatever the time of day does.
nonisolated enum MarkClock {
    static var now: Double { ProcessInfo.processInfo.systemUptime }
}

@MainActor
final class MarkController: ObservableObject {

    /// A mark the buddy draws: where, and when its line starts and ends.
    struct Drawing: Equatable {
        let id: UUID
        let displayFrame: CGRect
        let shape: MarkShape
        let startsAt: Double
        let endsAt: Double
        /// Where he waits afterwards, on that screen.
        let restingSpot: CGPoint
    }

    @Published private(set) var board = MarkBoard()
    /// Something is being drawn, pulsing or fading. While false the overlay does not redraw.
    @Published private(set) var isMoving = false
    @Published private(set) var options = ThambiSettings.markOptions
    @Published private(set) var increasesContrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
    /// What the buddy is busy with, until he is home again.
    @Published private(set) var drawing: Drawing?
    /// Said in the panel after "Save as picture".
    @Published private(set) var savedStatus: String?

    /// Called when the last mark has gone.
    var onAllGone: (() -> Void)?

    var isShowing: Bool { board.isShowing }
    var hasPicture: Bool { !savableMarks.isEmpty }
    /// Marks of this answer the voice has not reached yet: the buddy waits beside the last one.
    private(set) var marksToCome = 0

    /// The question's own pictures, kept only while marks are drawn on them.
    private struct Picture {
        let displayFrame: CGRect
        let jpeg: Data
    }
    private var pictures: [Picture] = []
    /// The marks as they were when the question was asked, for when it is asked once more with more
    /// screens: by then some of them have been sent away.
    private var boardWhenAsked: MarkBoard?
    /// Marks that belong to what is in `pictures`.
    private var picturedMarks: Set<UUID> = []
    /// Where the buddy is on each screen, told by the overlay. Empty while there is no overlay.
    private var buddySpots: [(displayFrame: CGRect, spot: CGPoint)] = []

    private var settleTask: Task<Void, Never>?
    private var stayTask: Task<Void, Never>?
    private var savedStatusTask: Task<Void, Never>?
    private let frontPage = FrontPageWatch()
    private let chip = MarkChipPanelController()
    private var observers: Set<AnyCancellable> = []

    init() {
        NotificationCenter.default.publisher(for: ThambiSettings.markOptionsChangedNotification)
            .receive(on: DispatchQueue.main)
            .sink { [weak self] _ in self?.optionsChanged() }
            .store(in: &observers)
        NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification)
            .receive(on: DispatchQueue.main)
            .sink { [weak self] _ in self?.increasesContrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast }
            .store(in: &observers)
        frontPage.onChange = { [weak self] page in self?.pageIs(page) }
    }

    // MARK: - A question and its answer

    /// A question with its pictures, before it is sent. Decides what happens to the marks that are
    /// showing, and returns the line about them for the user's message, or nil.
    /// `captures` are the pictures in the order they are sent, `layoutMaps` may be empty when no
    /// marks are showing. `looksAgain`: the same question goes once more, with more screens.
    func questionAsked(_ captures: [CompanionScreenCapture], layoutMaps: [ScreenBusynessMap?], page: MarkPage?, looksAgain: Bool = false) -> String? {
        let now = MarkClock.now, screens = CompanionManager.markScreens(captures, layoutMaps: layoutMaps)
        stayTask?.cancel()
        var asked = looksAgain ? boardWhenAsked ?? board : board
        boardWhenAsked = asked
        asked.pictureTaken(screens, page: page, keep: options.keep, at: now)
        let note = asked.note(on: screens, keep: options.keep)
        board.pictureTaken(screens, page: page, keep: options.keep, at: now)
        board.questionAsked(page: page, keep: options.keep, at: now)
        // A screen that was left out this time keeps its older picture while marks are on it.
        let staying = board.marks.filter { !$0.isLeaving }
        let isTaken = { (frame: CGRect) in captures.contains { $0.displayFrame == frame } }
        picturedMarks = Set(staying.filter { isTaken($0.mark.displayFrame) ? !$0.isFromLastPage : picturedMarks.contains($0.id) }.map(\.id))
        pictures = pictures.filter { old in !isTaken(old.displayFrame) && staying.contains { $0.mark.displayFrame == old.displayFrame && picturedMarks.contains($0.id) } }
            + captures.map { Picture(displayFrame: $0.displayFrame, jpeg: $0.imageData) }
        drawing = nil
        marksToCome = 0
        changed()
        return note
    }

    /// The answer has this many marks. From now on what is in front matters: their places are only
    /// right on the page the question was asked about.
    func expects(_ count: Int) {
        marksToCome = count
        changed()
    }

    /// The voice has reached a mark. With `withBuddy` he flies over and draws it, when he is there.
    func show(_ mark: ScreenMark, layoutMap: ScreenBusynessMap?, withBuddy: Bool) {
        marksToCome = max(0, marksToCome - 1)
        let now = MarkClock.now, reduceMotion = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        let shape = MarkShape(mark, style: options.style)
        var startsAt = now
        if withBuddy, !reduceMotion, let spot = buddySpots.first(where: { $0.displayFrame == mark.displayFrame })?.spot {
            let pen = MarkGuide.holdingPen(at: shape.start)
            startsAt += MarkGuide.flightDuration(distance: hypot(pen.x - spot.x, pen.y - spot.y))
        }
        let outcome = board.show(mark, options: options, reduceMotion: reduceMotion, at: now, startingAt: startsAt)
        if case .drawn = outcome {
            picturedMarks.insert(mark.id)
            if startsAt > now, let shown = board.marks.last {
                let taken = board.marks.filter { !$0.isLeaving && $0.mark.displayFrame == mark.displayFrame }
                    .flatMap { $0.mark.kind == .spotlight ? [$0.shape.bounds] : [$0.shape.bounds, MarkPainting.labelRect(of: $0)] }.filter { !$0.isEmpty }
                drawing = Drawing(
                    id: mark.id, displayFrame: mark.displayFrame, shape: shown.shape, startsAt: startsAt,
                    endsAt: startsAt + MarkMotion.drawDuration(length: shown.shape.length),
                    restingSpot: MarkGuide.restingSpot(after: shown.shape.penTip(at: 1), beside: shown.shape.bounds, taken: taken, on: mark.displayFrame.size, layoutMap: layoutMap)
                )
            }
        }
        changed()
    }

    /// The voice has said everything. Marks stay a little, or as long as was chosen.
    func answerEnded() {
        guard board.isAnswering else { return }
        marksToCome = 0
        board.answerEnded(at: MarkClock.now)
        changed()
        letThemStay()
    }

    /// Escape, or Stop.
    func answerStopped() {
        guard board.isAnswering else { return }
        marksToCome = 0
        drawing = nil
        board.answerStopped(keep: options.keep, at: MarkClock.now)
        changed()
        letThemStay()
    }

    /// The student began to talk, or asked something else: this answer says nothing more. Its marks
    /// stay as they would have after its last word.
    func answerInterrupted() {
        drawing = nil
        answerEnded()
    }

    /// The student cleared the marks. An answer that goes on may still draw new ones.
    func clear() {
        stayTask?.cancel()
        drawing = nil
        board.clear(at: MarkClock.now)
        changed()
    }

    /// The pictures of the question are only kept for "Save as picture".
    func forgetPictures() {
        pictures = []
        picturedMarks = []
    }

    // MARK: - The buddy

    func buddyIs(at spot: CGPoint, on displayFrame: CGRect) {
        if let index = buddySpots.firstIndex(where: { $0.displayFrame == displayFrame }) { buddySpots[index].spot = spot } else { buddySpots.append((displayFrame, spot)) }
    }

    /// The overlay of this screen has gone, and the buddy with it.
    func buddyIsGone(from displayFrame: CGRect) {
        buddySpots.removeAll { $0.displayFrame == displayFrame }
        buddyIsDone(on: displayFrame)
    }

    /// He is with the pointer again, or has something else to do.
    func buddyIsDone(on displayFrame: CGRect) {
        if drawing?.displayFrame == displayFrame { drawing = nil }
    }

    // MARK: - The page underneath

    /// A key went down that turns the page of a slideshow. Anywhere else it is ordinary typing.
    func pageTurnKeyPressed() {
        guard isFollowingPage, let page = FrontPage.now(), page.fillsAScreen, !FrontPage.isTakingText else { return }
        board.pageTurned(keep: options.keep, at: MarkClock.now)
        changed()
    }

    /// While true the keys of a slideshow matter: from a question until its marks have gone.
    var isFollowingPage: Bool { board.isAnswering || isShowing }

    private func pageIs(_ page: MarkPage) {
        board.pageIs(page, keep: options.keep, at: MarkClock.now)
        changed()
    }

    // MARK: - Save as picture

    private var savableMarks: [ShownMark] { pictures.isEmpty ? [] : board.marks.filter { !$0.isLeaving && picturedMarks.contains($0.id) } }

    /// The question's picture with its marks, saved among the student's notes. Only on a click, and
    /// never by looking at the screen again.
    func saveAsPicture() {
        let marks = savableMarks
        guard !marks.isEmpty else { return }
        var saved = 0
        for picture in pictures {
            let onIt = marks.filter { $0.mark.displayFrame == picture.displayFrame }
            guard !onIt.isEmpty,
                  let image = MarkPainting.picture(of: onIt, over: picture.jpeg, screen: picture.displayFrame.size, options: options, increaseContrast: increasesContrast),
                  let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]),
                  StudyLibraryStore.shared.savePicture(png, title: "Marked screen \(Self.stamp(Date()))") != nil else { continue }
            saved += 1
        }
        print("🖍️ Marked screen saved: \(saved) picture(s)")
        savedStatus = saved > 0 ? "Saved in your library, under \(StudyLibraryStore.notesSubject)" : "It couldn't be saved"
        savedStatusTask?.cancel()
        savedStatusTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 6_000_000_000)
            if !Task.isCancelled { self?.savedStatus = nil }
        }
    }

    /// "2026-12-25 14.05", which sorts by time and can stand in a file name.
    private static func stamp(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd HH.mm"
        return formatter.string(from: date)
    }

    // MARK: - After every change

    private func optionsChanged() {
        options = ThambiSettings.markOptions
        changed()
        letThemStay()
    }

    /// Seven seconds after the voice, `MarkBoard` decides what goes.
    private func letThemStay() {
        stayTask?.cancel()
        guard !board.isAnswering, isShowing else { return }
        stayTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(MarkPersistence.stayAfterSpeech * 1_000_000_000))
            guard !Task.isCancelled, let self else { return }
            board.stayIsOver(keep: options.keep, at: MarkClock.now)
            changed()
        }
    }

    private func changed() {
        updateChip()
        if isShowing || (board.isAnswering && marksToCome > 0) { frontPage.start() } else { frontPage.stop() }
        if !isShowing && !board.isAnswering { forgetPictures() }
        guard settleTask == nil, !board.marks.isEmpty else { return }
        isMoving = true
        settleTask = Task { [weak self] in
            // The marks know when they are still. Until then this looks twenty times a second.
            while let self, !board.isSettled(at: MarkClock.now) { try? await Task.sleep(nanoseconds: 50_000_000) }
            self?.settled()
        }
    }

    private func settled() {
        settleTask = nil
        board.removeGone(at: MarkClock.now)
        isMoving = false
        updateChip()
        if board.marks.isEmpty { onAllGone?() }
    }

    private func updateChip() {
        guard let title = board.chipTitle(keep: options.keep), let newest = board.newest,
              NSScreen.screens.contains(where: { $0.frame == newest.mark.displayFrame }) else { return chip.hide() }
        let others = board.marks.filter { !$0.isLeaving && $0.mark.displayFrame == newest.mark.displayFrame }
        chip.show(title: title, beside: MarkPainting.reach(of: newest), taken: others.flatMap { [$0.shape.bounds, MarkPainting.labelRect(of: $0)] }.filter { !$0.isEmpty }, on: newest.mark.displayFrame) { [weak self] in
            self?.clear()
        }
    }
}
