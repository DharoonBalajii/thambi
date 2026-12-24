//
//  ScreenEyeControl.swift
//  leanring-buddy
//
//  The switch "Thambi can see my screen" while Thambi runs. It is read once, when Thambi starts,
//  and then held in memory, so asking it costs nothing and never waits for the Keychain.
//
//  • Whatever looks at the screen asks `requireOpen()` itself, right before it looks. No caller can
//    forget to.
//  • Only the student changes it, with a click: `studentTurnedOn` and `studentTurnedOff` are called
//    from the panel and from private mode's own switch, and nowhere else. A question, an answer, a
//    file or another app has no way in. The rule tests read the source and fail if another file
//    calls them.
//
//  Where it is saved is in ScreenEyeStorage.swift; the rules are in ScreenEye.swift.
//

import Combine
import Foundation

/// Where the switch is saved. The app uses the Keychain and the settings, the tests a few variables.
@MainActor
protocol ScreenEyeStorage: AnyObject {
    /// The switch's own text.
    func readText() -> ScreenEye.Stored
    /// True when it was saved.
    func writeText(_ text: String) -> Bool

    // Small notes in the ordinary settings. Other programs could change those, so none of them
    // may open the eye on its own.

    /// This Mac has had the switch before.
    var isIntroduced: Bool { get set }
    /// An "off" that could not be saved yet, so that quitting now does not bring the eye back.
    var unsavedOff: String? { get set }
    /// The student has heard that Thambi can't see the screen, since they last switched it off.
    var isClosedLineSaid: Bool { get set }
}

@MainActor
final class ScreenEyeControl: ObservableObject {

    /// What the switch says. For showing it; whatever looks at the screen asks `requireOpen()`.
    @Published private(set) var state: ScreenEye.State = .off

    private let storage: ScreenEyeStorage
    private let now: () -> Date
    /// Closed only because the saved text could not be asked for.
    private var isForNow = false
    /// A choice that could not be saved yet.
    private var unsavedText: String?
    private var retriesLeft = ScreenEyeControl.mostRetries
    private var timer: Timer?
    private var isForgotten = false

    /// How often the clock is looked at while an hour of "off" runs.
    private static let secondsBetweenChecks: TimeInterval = 20
    /// A Keychain that says no is asked again for a few minutes, not for ever.
    private static let mostRetries = 10

    init(storage: ScreenEyeStorage, now: @escaping () -> Date = { Date() }) {
        self.storage = storage
        self.now = now
        readStorage()
    }

    // MARK: - Asking

    /// Whether Thambi may look at the screen right now. Closes and opens by the clock first, so an
    /// hour that ended a second ago counts. Not for drawing a view: it may change `state`.
    func isOpenNow() -> Bool {
        checkClock()
        return state == .on
    }

    /// Asked by everything that looks at the screen, right before it does.
    func requireOpen() throws {
        guard isOpenNow() else { throw ScreenEye.Closed() }
    }

    /// For drawing: the buddy's eyes, the menu bar icon, the switch.
    var isClosed: Bool { shownState != .on }

    var shownState: ScreenEye.State {
        #if DEBUG
        if let galleryState { return galleryState }
        #endif
        return state
    }

    #if DEBUG
    /// Pictures of the interface show the switch either way. Only what is drawn changes:
    /// `isOpenNow()` keeps going by the real state.
    @Published var galleryState: ScreenEye.State?
    #endif

    // MARK: - The student's click

    func studentTurnedOn() { choose(.on) }

    func studentTurnedOff(forAnHour: Bool) {
        choose(forAnHour ? ScreenEye.offForAnHour(now: ScreenEye.seconds(now())) : .off)
    }

    private func choose(_ newState: ScreenEye.State) {
        guard !isForgotten else { return }
        isForNow = false
        retriesLeft = Self.mostRetries
        show(newState)
        save(ScreenEye.text(for: newState))
        updateTimer()
    }

    // MARK: - The line said once

    /// Whether the next answer starts with "I can't see your screen right now".
    var isClosedLineSaid: Bool { storage.isClosedLineSaid }

    /// The voice has started to say it. An answer that was stopped before that does not count.
    func closedLineWasSaid() {
        guard !isForgotten, state != .on, !storage.isClosedLineSaid else { return }
        storage.isClosedLineSaid = true
    }

    // MARK: - Erase everything

    /// Called before the Keychain and the settings are emptied: nothing is saved after this, so
    /// nothing comes back.
    func forget() {
        isForgotten = true
        timer?.invalidate()
        timer = nil
    }

    // MARK: - Reading and saving

    private func readStorage() {
        let seconds = ScreenEye.seconds(now())
        if let unsavedOff = storage.unsavedOff {
            // Last time an "off" could not be saved. It still counts, but only as an "off".
            let reading = ScreenEye.read(.text(unsavedOff), now: seconds, isIntroduced: true)
            if reading.state != .on {
                show(reading.state)
                save(ScreenEye.text(for: reading.state))
                updateTimer()
                return
            }
            storage.unsavedOff = nil
        }
        take(ScreenEye.read(storage.readText(), now: seconds, isIntroduced: storage.isIntroduced))
    }

    private func take(_ reading: ScreenEye.Reading) {
        isForNow = reading.isForNow
        show(reading.state)
        if let text = reading.write {
            save(text)
        } else if reading.introduces {
            storage.isIntroduced = true
        }
        updateTimer()
    }

    private func show(_ newState: ScreenEye.State) {
        // Open again: the next time it is switched off is said again.
        if newState == .on, storage.isClosedLineSaid { storage.isClosedLineSaid = false }
        if newState != state { state = newState }
    }

    private func save(_ text: String) {
        guard !isForgotten else { return }
        if storage.writeText(text) {
            unsavedText = nil
            if storage.unsavedOff != nil { storage.unsavedOff = nil }
            if !storage.isIntroduced { storage.isIntroduced = true }
        } else {
            unsavedText = text
            storage.unsavedOff = text == ScreenEye.onText ? nil : text
            print("⚠️ The screen switch could not be saved yet")
        }
    }

    // MARK: - The clock

    private func checkClock() {
        guard !isForgotten, let reading = ScreenEye.refreshed(state, now: ScreenEye.seconds(now())) else { return }
        take(reading)
    }

    /// Every few seconds while there is something to wait for: the end of the hour, or a Keychain
    /// that could not be asked.
    func timerTicked() {
        guard !isForgotten else { return }
        checkClock()
        if retriesLeft > 0, isForNow || unsavedText != nil {
            retriesLeft -= 1
            if isForNow { readStorage() } else if let unsavedText { save(unsavedText) }
        }
        updateTimer()
    }

    private func updateTimer() {
        var isNeeded = retriesLeft > 0 && (isForNow || unsavedText != nil)
        if case .offUntil = state { isNeeded = true }
        guard isNeeded, !isForgotten else {
            timer?.invalidate()
            timer = nil
            return
        }
        guard timer == nil else { return }
        let timer = Timer(timeInterval: Self.secondsBetweenChecks, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.timerTicked() }
        }
        timer.tolerance = 4
        // Common modes: an open menu or a scroll must not hold the clock up.
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }
}
