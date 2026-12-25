//
//  ScreenEye.swift
//  leanring-buddy
//
//  The rules behind the switch "Thambi can see my screen": what its saved text means, when an
//  hour of "off" is over, and what the student and the AI are told while it is off.
//
//  When in doubt the eye is closed. A damaged, missing or strange text never opens it: the only
//  things that do are the student's own click, the end of the hour they chose, and the very first
//  start of a version that has the switch.
//
//  Pure, so it can be tested. The same rules with the same test table are on Windows, in
//  windows/src/Thambi.Core/Privacy/ScreenEye.cs: change both together.
//

import Foundation

nonisolated enum ScreenEye {

    /// What the switch says.
    enum State: Equatable, Sendable {
        case on
        /// Off until the student turns it on.
        case off
        /// Off until this moment, in whole seconds since 1970.
        case offUntil(Int)
    }

    /// What the place it is saved in answered.
    enum Stored: Equatable, Sendable {
        case text(String)
        /// Asked, and there is nothing.
        case missing
        /// Could not be asked just now (locked, access refused).
        case unavailable
    }

    /// Thrown instead of a picture while the switch is off.
    struct Closed: LocalizedError, Equatable {
        var errorDescription: String? { ScreenEye.closedStatus }
    }

    // MARK: - The saved text

    static let onText = "on"
    static let offText = "off"
    private static let timedPrefix = "off-until:"
    /// Enough digits for any real date, few enough that no number overflows.
    private static let mostDigits = 12

    /// "For 1 hour".
    static let hourInSeconds = 3_600
    /// Thambi never saves an end more than an hour ahead. One more than a day ahead means the text
    /// is damaged or the clock was set back, and then nobody can say when the hour is over.
    static let furthestEndInSeconds = 86_400

    static func text(for state: State) -> String {
        switch state {
        case .on: return onText
        case .off: return offText
        case .offUntil(let end): return timedPrefix + String(end)
        }
    }

    static func offForAnHour(now: Int) -> State { .offUntil(now + hourInSeconds) }

    /// Whole seconds since 1970, the form the text uses.
    static func seconds(_ date: Date) -> Int { Int(date.timeIntervalSince1970.rounded(.down)) }

    // MARK: - Reading it

    struct Reading: Equatable, Sendable {
        var state: State
        /// Text to save now; nil leaves what is saved alone.
        var write: String?
        /// The switch is known on this device from now on (the marker).
        var introduces = false
        /// Closed only because the saved text could not be asked for: ask again later.
        var isForNow = false
    }

    /// What the saved text means at this moment. `isIntroduced` is the marker: this device has had
    /// the switch before, so a missing text was removed by something and is not a first start.
    static func read(_ stored: Stored, now: Int, isIntroduced: Bool) -> Reading {
        switch stored {
        case .unavailable:
            return Reading(state: .off, write: nil, isForNow: true)
        case .missing:
            // First start with the switch: Thambi worked with the screen before, and the welcome
            // steps ask for the permission.
            return isIntroduced ? Reading(state: .off, write: offText) : Reading(state: .on, write: onText, introduces: true)
        case .text(let text):
            var reading = meaning(of: text, now: now)
            reading.introduces = !isIntroduced
            return reading
        }
    }

    private static func meaning(of text: String, now: Int) -> Reading {
        if text == onText { return Reading(state: .on, write: nil) }
        if text == offText { return Reading(state: .off, write: nil) }
        guard let end = timedEnd(in: text), end - now <= furthestEndInSeconds else {
            return Reading(state: .off, write: offText)
        }
        // The hour is over. "on" is saved, so setting the clock back can't close the eye again.
        guard now < end else { return Reading(state: .on, write: onText) }
        return Reading(state: .offUntil(end), write: nil)
    }

    /// The end in "off-until:1800003600". Only digits, exactly as Thambi writes them.
    private static func timedEnd(in text: String) -> Int? {
        guard text.hasPrefix(timedPrefix) else { return nil }
        let digits = String(text.dropFirst(timedPrefix.count))
        guard digits.count <= mostDigits, let end = Int(digits), end >= 0, String(end) == digits else { return nil }
        return end
    }

    /// The same question while Thambi runs: nil when nothing changed. The hour may be over, or the
    /// clock may have been set back so far that its end is out of reach (then: off until turned on).
    static func refreshed(_ state: State, now: Int) -> Reading? {
        let reading = read(.text(text(for: state)), now: now, isIntroduced: true)
        return reading.state == state ? nil : reading
    }

    // MARK: - Words the student reads

    static let title = "Thambi can see my screen"
    static let offForAnHourTitle = "Off for 1 hour"
    static let offUntilTurnedOnTitle = "Off until I turn it on"
    static let closedStatus = "Thambi can't see your screen"

    /// "Thambi can't see your screen until 4:35 pm", with the time as the student's settings write it.
    static func statusText(until time: String?) -> String {
        guard let time, !time.isEmpty else { return closedStatus }
        return "\(closedStatus) until \(time)"
    }

    // MARK: - Words for the AI

    /// Where the student finds the switch. The only words that differ on Windows ("tray menu").
    static let place = "menu bar"

    /// Goes with a question about the switch itself while the eye is open, so the AI never says it
    /// switched something off. While the eye is closed every question carries `MissingPicture`'s note.
    static let switchPromptNote = "\n\n(if i'm asking you to stop or start seeing my screen: only i can do that, by clicking, so don't say you did. in one short sentence tell me the switch \"\(title)\" is in the \(place), then answer anything else i asked.)"

    /// "Turn off the screen eye", "stop looking at my screen", "close your eyes".
    static func asksAboutTheSwitch(_ words: String) -> Bool {
        let eye = "(the |your |my )?(screen eye|eyes?|screen access|screen sharing|screen reading|screenshots)"
        let patterns = [
            #"\b(stop|quit|don't|dont|do not|never) (looking at|look at|watching|watch|seeing|see|reading|read|capturing|capture) (my|the) screen\b"#,
            #"\b(turn|switch) ((off|on) "# + eye + "|" + eye + #" (off|on))\b"#,
            #"\b(close|shut|cover|open) your eyes?\b"#,
        ]
        let tidied = words.replacingOccurrences(of: "\u{2019}", with: "'")
        return patterns.contains { tidied.range(of: $0, options: [.regularExpression, .caseInsensitive]) != nil }
    }

    /// Said when the student asks Thambi to do something on the computer while the eye is closed.
    static let cannotOperateLine = "I can't do that while I can't see your screen. You can switch it on in the \(place)."
}

/// Why a question goes to the AI without a picture of the screen, and everything that follows from
/// it. There is one way of answering without a picture, and it has these two reasons.
nonisolated enum MissingPicture: Equatable, Sendable {
    /// Today's pictures are used up.
    case usedUp
    /// The student switched off "Thambi can see my screen".
    case eyeClosed

    struct Plan: Equatable, Sendable {
        /// How many of the pictures taken may be sent.
        let picturesToSend: Int
        /// nil: the question goes with a picture, and Thambi may point and draw on the screen.
        let missing: MissingPicture?
    }

    /// `picturesTaken` is how many there are, or would be. The closed eye comes first: whatever was
    /// taken before it closed stays here.
    static func plan(isEyeOpen: Bool, picturesTaken: Int, uploadsLeft: Int?) -> Plan {
        guard isEyeOpen else { return Plan(picturesToSend: 0, missing: .eyeClosed) }
        let allowed = ThambiCloud.picturesToSend(available: picturesTaken, uploadsLeft: uploadsLeft)
        return Plan(picturesToSend: allowed, missing: allowed == 0 && picturesTaken > 0 ? .usedUp : nil)
    }

    /// Goes after the student's words, in the same message. Never in the instructions: those are
    /// kept by the AI service between questions, and one changed letter would cost them again.
    var promptNote: String {
        switch self {
        case .usedUp: return ThambiCloud.withoutScreenPromptNote
        case .eyeClosed:
            return "\n\n(no screenshot this time: i switched off \"\(ScreenEye.title)\", so you can't see my screen at all. answer from my words alone. don't guess what is on the screen, and don't use [POINT] or [MARK] tags. if my question needs the screen, say so in one short sentence and tell me the switch \"\(ScreenEye.title)\" is in the \(ScreenEye.place). only i can turn it on.)"
        }
    }

    /// Everything that goes after the student's words with this question. What they drew on the
    /// screen (`sketchNote`) only makes sense beside the picture it is drawn into.
    static func note(forWords words: String, missing: MissingPicture?, sketchNote: String?) -> String {
        if missing == .eyeClosed { return MissingPicture.eyeClosed.promptNote }
        return (missing?.promptNote ?? sketchNote ?? "") + (ScreenEye.asksAboutTheSwitch(words) ? ScreenEye.switchPromptNote : "")
    }

    /// Said before the answer, so the student knows why. The closed eye is their own choice, so it
    /// is said once each time they switch it off; nil when it was said already.
    func spokenNote(isClosedLineSaid: Bool) -> String? {
        switch self {
        case .usedUp: return ThambiCloud.withoutScreenSpokenNote
        case .eyeClosed: return isClosedLineSaid ? nil : "I can't see your screen right now, so I'll answer from what you said. "
        }
    }
}
