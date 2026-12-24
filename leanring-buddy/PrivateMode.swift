//
//  PrivateMode.swift
//  leanring-buddy
//
//  Private mode, as a rule (PrivateMode.cs on Windows): one switch that closes everything Thambi
//  can do without, remembers what was open, and puts it back when it is switched off. Questions
//  still go to Thambi Cloud, or Thambi could not answer. PrivateModeControl.swift does the closing
//  and opening. Pure, so both apps are held to the same table of tests.
//

import Foundation

nonisolated enum PrivateMode {

    /// What private mode closes. The raw values are the names in the saved text, so they never
    /// change.
    nonisolated enum Item: String, CaseIterable, Sendable {
        /// Spoken questions heard by the cloud service (closed: heard on this Mac).
        case cloudHearing = "hear"
        /// Dictated words tidied by the AI (closed: tidied on this Mac).
        case cloudTidying = "tidy"
        case crashReports = "crash"
        case onlineFriends = "online"
        case wifiFriends = "wifi"
        case phoneSync = "phone"
        /// Thambi seeing the screen.
        case screenEye = "eye"
    }

    nonisolated enum State: Equatable, Sendable {
        case off
        /// `before` is what was open when it was switched on.
        case on(before: Set<Item>)

        var isOn: Bool { self != .off }
    }

    // MARK: - Kept between launches

    /// "off", or "on hear=1 tidy=0 crash=1 online=0 wifi=0 phone=0 eye=1", where 1 was open before.
    static func text(for state: State) -> String {
        guard case let .on(before) = state else { return "off" }
        return "on" + Item.allCases.map { " \($0.rawValue)=\(before.contains($0) ? 1 : 0)" }.joined()
    }

    /// Nothing saved is off, which is how a new Mac starts. Text that can't be read counts as on
    /// with nothing remembered: something was private, and guessing could open what the student
    /// closed. An item the text does not name was not known then, so it stays closed.
    static func read(_ text: String?) -> (state: State, wasDamaged: Bool) {
        guard let text, text != "off" else { return (.off, false) }
        let damaged = (state: State.on(before: []), wasDamaged: true)
        var words = text.components(separatedBy: " ")
        guard words.removeFirst() == "on" else { return damaged }
        var before: Set<Item> = [], seen: Set<Item> = []
        for word in words {
            let halves = word.components(separatedBy: "=")
            guard halves.count == 2, let item = Item(rawValue: halves[0]), seen.insert(item).inserted,
                  halves[1] == "0" || halves[1] == "1" else { return damaged }
            if halves[1] == "1" { before.insert(item) }
        }
        return (.on(before: before), false)
    }

    // MARK: - Switching

    /// Switching it on. Switched on already, it keeps what it remembered the first time: by now
    /// everything is closed, and that is not what the student had.
    static func switchedOn(_ state: State, openNow: Set<Item>) -> State {
        state.isOn ? state : .on(before: openNow)
    }

    /// What opens again when the student switches private mode off with its own switch: all of it.
    static func reopened(bySwitchingOff state: State) -> Set<Item> {
        guard case let .on(before) = state else { return [] }
        return before
    }

    /// What opens again when private mode ends because the student opened one thing by hand. That
    /// one is opened by the student's own press, so it is not in the answer. Neither is the screen:
    /// Thambi sees it again only by its own switch, or by switching private mode itself off.
    static func reopened(byOpening item: Item, in state: State) -> Set<Item> {
        guard case let .on(before) = state else { return [] }
        return before.subtracting([item, .screenEye])
    }

    // MARK: - Words

    static let title = "Private mode"
    static let explanation = "Your questions still go to Thambi Cloud to be answered. Private mode stops everything else."
    /// Two things the student starts by hand keep working, and the page says so.
    static let stillWorks = "Signing in and connecting a phone still work when you open them."
    /// After text that could not be read.
    static let couldNotRead = "Thambi couldn't read how private mode was set, so it is on. Nothing will be switched back on when you turn it off."

    /// "Private mode is now off because you turned on online friends." Then what that did to the
    /// rest, so nothing opens or stays shut without a word.
    static func endedNotice(byOpening item: Item, in state: State) -> String {
        var sentences = ["Private mode is now off because you \(act(item))."]
        if !reopened(byOpening: item, in: state).isEmpty { sentences.append("Your other switches are back to how they were.") }
        if case let .on(before) = state, item != .screenEye, before.contains(.screenEye) { sentences.append("Thambi still can't see your screen.") }
        return sentences.joined(separator: " ")
    }

    private static func act(_ item: Item) -> String {
        switch item {
        case .cloudHearing: return "stopped hearing questions on this Mac"
        case .cloudTidying: return "chose AI to tidy up what you dictate"
        case .crashReports: return "turned on crash reports"
        case .onlineFriends: return "turned on online friends"
        case .wifiFriends: return "turned on friends on the same Wi-Fi"
        case .phoneSync: return "turned on sending to your phone"
        case .screenEye: return "let Thambi see your screen"
        }
    }
}
