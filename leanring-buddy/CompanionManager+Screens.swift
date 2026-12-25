//
//  CompanionManager+Screens.swift
//  leanring-buddy
//
//  What one question sees of the screen: which screens are taken (`ScreenChoice`), how many of
//  today's pictures that may use, and what is said about them. Pictures are only ever taken by
//  CompanionScreenCaptureUtility, which asks "Thambi can see my screen" itself.
//
//  The last words of a spoken question arrive a moment after the keys are let go. The pictures are
//  taken in that moment (`EarlyLook`), so nothing waits for them afterwards.
//

import AppKit
import CoreGraphics
import Foundation

/// The screens at one moment, and what is known about each without looking at it.
struct ScreensNow {
    var displays: [CGDirectDisplayID] = []
    /// In the same order.
    var facts: [ScreenChoice.Screen] = []
    /// What is in front, for the marks: they belong to the page the question is about.
    var page: MarkPage?

    var somethingWasDrawn: Bool { facts.contains(where: \.hasStudentMark) }

    func chosen(_ indexes: [Int]) -> CompanionScreenCaptureUtility.Chosen {
        .init(displays: indexes.map { displays[$0] }, pointer: facts.firstIndex(where: \.hasPointer).map { displays[$0] })
    }
}

/// What goes along with one question.
struct ScreenLook {
    /// The pictures in the order they are sent. Pointing, marks and the student's strokes count
    /// screens in this list and in no other.
    var captures: [CompanionScreenCapture] = []
    /// Why there are none. Nil also when the question has nothing to do with the screen: then
    /// nothing is missing.
    var missing: MissingPicture?
    var isAboutTheScreen = true
    var page: MarkPage?
    /// All of the student's screens, also those left out.
    var screenCount = 0
    /// Screens were left out, and there are pictures left today to look at them after all.
    var mayAskForOthers = false

    /// Thambi may point and draw: the AI saw where things are.
    var mayDrawOnScreen: Bool { missing == nil && !captures.isEmpty }

    /// The pictures stay on this Mac after all.
    mutating func goesWithout(_ reason: MissingPicture) {
        captures = []
        missing = reason
        mayAskForOthers = false
    }
}

/// Pictures taken as the talk keys were let go. They are used by the answer that follows within
/// three seconds, or dropped unread.
@MainActor
final class EarlyLook {
    /// The screens as they were then: the student has just stopped pointing at something.
    let now: ScreensNow
    private let displays: Set<CGDirectDisplayID>
    private let startedAt = ContinuousClock.now
    private let work: Task<[CompanionScreenCapture], Error>
    private var isDropped = false

    init(_ indexes: [Int], of now: ScreensNow) {
        let chosen = now.chosen(indexes)
        self.now = now
        displays = Set(chosen.displays)
        work = Task(priority: .userInitiated) { try await CompanionScreenCaptureUtility.captureScreensAsJPEG(chosen) }
    }

    var isFresh: Bool { AheadOfTime.arePicturesFresh(age: startedAt.duration(to: .now) / .seconds(1)) }

    func drop() {
        isDropped = true
        work.cancel()
    }

    /// The pictures of these displays, in this order. Nil when they have to be taken anew: one is
    /// missing, or the screen was switched off since, even for a moment.
    func pictures(of wanted: [CGDirectDisplayID]) async -> [CompanionScreenCapture]? {
        guard !isDropped, displays.isSuperset(of: wanted), let taken = try? await work.value,
              !isDropped, ScreenEyeControl.shared.isOpenNow() else { return nil }
        let pictures = wanted.compactMap { id in taken.first { $0.displayID == id } }
        return pictures.count == wanted.count ? pictures : nil
    }
}

/// Where the busy (text-heavy) parts of a question's pictures are, so the pointing arrow and its
/// label can sit where they hide the least. Worked out only once something is to be placed there.
@MainActor
final class BusyPlaces {
    /// The question's screens in the order they were sent, without their pictures. The maps are in
    /// here once they are ready; pointing and marks work without them too.
    private(set) var screens: [MarkScreen]
    private var captures: [CompanionScreenCapture]
    private var work: Task<[ScreenBusynessMap?], Never>?

    init(of captures: [CompanionScreenCapture]) {
        self.captures = captures
        screens = CompanionManager.markScreens(captures)
    }

    func map(on displayFrame: CGRect) -> ScreenBusynessMap? {
        screens.first { $0.displayFrame == displayFrame }?.layoutMap
    }

    /// Begins ahead of `maps`, while the answer is still arriving.
    func prepare() {
        guard work == nil, !captures.isEmpty else { return }
        let maps = Task.detached(priority: .userInitiated) { [captures] in
            captures.map { capture in
                Task.isCancelled ? nil : ScreenBusynessMap(
                    imageData: capture.imageData, screenSizeInPoints: CGSize(width: capture.displayWidthInPoints, height: capture.displayHeightInPoints))
            }
        }
        work = maps
        captures = []
        Task { keep(await maps.value) }
    }

    /// One for each picture, in the same order.
    @discardableResult
    func maps() async -> [ScreenBusynessMap?] {
        prepare()
        guard let maps = await work?.value else { return [] }
        keep(maps)
        return maps
    }

    private func keep(_ maps: [ScreenBusynessMap?]) {
        for (index, map) in maps.enumerated() where index < screens.count { screens[index].layoutMap = map }
    }

    func cancel() {
        work?.cancel()
        captures = []
    }
}

extension CompanionManager {

    // MARK: - Ahead of the words

    /// The student let go of the talk keys. When something was heard, the pictures are taken now.
    func lookBeforeTheLastWords() {
        dropEarlyLook()
        let heard = buddyDictationManager.wordsHeardSoFar
        guard buddyDictationManager.isRecordingFromKeyboardShortcut, !heard.isEmpty, ScreenEyeControl.shared.isOpenNow(), !isAnsweredLocally(heard) else { return }
        let now = screensNow()
        guard !ScreenChoice.isPlainlyNotAboutTheScreen(heard, somethingWasDrawn: now.somethingWasDrawn) else { return }
        let choice = ScreenChoice.choose(question: heard, screens: now.facts)
        let allowed = ThambiCloud.picturesToSend(available: choice.indexes.count, uploadsLeft: ThambiCloud.allowanceToday()?.uploadsLeft)
        guard allowed > 0 else { return }
        let look = EarlyLook(Array(choice.indexes.prefix(allowed)), of: now)
        earlyLook = look
        Task { [weak self, weak look] in
            try? await Task.sleep(for: .seconds(AheadOfTime.picturesLast))
            if let look, self?.earlyLook === look { self?.dropEarlyLook() }
        }
    }

    /// The pictures are of no use any more: nothing was said, or the screen was switched off.
    func dropEarlyLook() {
        earlyLook?.drop()
        earlyLook = nil
    }

    // MARK: - For the answer

    func screensNow() -> ScreensNow {
        let pointer = NSEvent.mouseLocation, sketches = ScreenSketchRules.numbered(studentSketches)
        var now = ScreensNow(page: FrontPage.now())
        let front = now.page.flatMap { ScreenChoice.screen(holding: $0.windowFrame, among: $0.displays) }
        for (index, screen) in NSScreen.screens.enumerated() {
            guard let display = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID else { continue }
            now.displays.append(display)
            // Not `contains`: at the very top of a screen, in its menu bar, that says no.
            now.facts.append(ScreenChoice.Screen(
                hasPointer: NSMouseInRect(pointer, screen.frame, false), hasFrontWindow: index == front,
                hasStudentMark: !ScreenSketchRules.sketches(sketches, on: screen.frame).isEmpty))
        }
        return now
    }

    /// Takes the pictures a question needs: only of the screens that matter, only as many as are
    /// left today, and none for a question that has nothing to do with the screen.
    func lookAtScreen(for question: String) async throws -> ScreenLook {
        // It stays where a switched-off screen finds and drops it until its pictures are here.
        let taken = earlyLook, early = taken?.isFresh == true ? taken : nil
        defer { if earlyLook === taken { dropEarlyLook() } }
        let now = early?.now ?? screensNow()
        var look = ScreenLook(page: now.page, screenCount: now.displays.count)
        guard !ScreenChoice.isPlainlyNotAboutTheScreen(question, somethingWasDrawn: now.somethingWasDrawn) else {
            look.isAboutTheScreen = false
            return look
        }
        let choice = ScreenChoice.choose(question: question, screens: now.facts), uploadsLeft = ThambiCloud.allowanceToday()?.uploadsLeft
        let plan = MissingPicture.plan(isEyeOpen: ScreenEyeControl.shared.isOpenNow(), picturesTaken: choice.indexes.count, uploadsLeft: uploadsLeft)
        if let missing = plan.missing {
            look.goesWithout(missing)
            return look
        }
        try await take(Array(choice.indexes.prefix(plan.picturesToSend)), of: now, early: early, for: &look)
        look.mayAskForOthers = !look.captures.isEmpty && choice.leavesSomeOut && (uploadsLeft.map { $0 > plan.picturesToSend } ?? true)
        return look
    }

    /// The AI said that what the student means is on a screen it was not shown: all of them, or as
    /// many as are left today, taken anew.
    func lookAtOtherScreens(after first: ScreenLook) async throws -> ScreenLook {
        let now = screensNow()
        var look = ScreenLook(page: now.page, screenCount: now.displays.count)
        let shown = first.captures.compactMap { now.displays.firstIndex(of: $0.displayID) }
        let plan = MissingPicture.plan(isEyeOpen: ScreenEyeControl.shared.isOpenNow(), picturesTaken: now.displays.count, uploadsLeft: ThambiCloud.allowanceToday()?.uploadsLeft)
        if let missing = plan.missing {
            look.goesWithout(missing)
            return look
        }
        try await take(ScreenChoice.forSecondLook(screens: now.facts, shown: shown, allowed: plan.picturesToSend), of: now, for: &look)
        return look
    }

    private func take(_ indexes: [Int], of now: ScreensNow, early: EarlyLook? = nil, for look: inout ScreenLook) async throws {
        let chosen = now.chosen(indexes)
        if let pictures = await early?.pictures(of: chosen.displays) {
            look.captures = pictures
            print("🖥️ Looking at \(pictures.count) of \(now.displays.count) screen(s), taken as the keys were let go")
            return
        }
        try Task.checkCancellation()
        do {
            look.captures = try await CompanionScreenCaptureUtility.captureScreensAsJPEG(chosen)
            print("🖥️ Looking at \(look.captures.count) of \(now.displays.count) screen(s)")
        } catch is ScreenEye.Closed {
            print("👁️ The screen is switched off: answering from the words alone")
            look.goesWithout(.eyeClosed)
        }
    }

    /// The pictures as they are sent, each with what the AI is told about it. The student's strokes
    /// are drawn into their screen's picture.
    static func labelledPictures(_ captures: [CompanionScreenCapture], sketches: [StudentSketch]) async -> [(data: Data, label: String)] {
        var pictures: [(data: Data, label: String)] = []
        for (position, capture) in captures.enumerated() {
            // The AI's coordinates are the pixels of the picture it sees.
            let label = capture.label(at: position, of: captures.count)
                + " (image dimensions: \(capture.screenshotWidthInPixels)x\(capture.screenshotHeightInPixels) pixels)"
            let strokes = ScreenSketchRules.sketches(sketches, on: capture.displayFrame)
            // Drawing into a picture means reading and writing it anew: not on the main thread.
            let drawn = strokes.isEmpty ? nil : await Task.detached(priority: .userInitiated) {
                ScreenSketchRules.drawing(strokes, ontoJPEG: capture.imageData, displayFrame: capture.displayFrame)
            }.value
            pictures.append((drawn ?? capture.imageData, label))
        }
        return pictures
    }
}
