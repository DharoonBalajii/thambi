//
//  StreamGathering.swift
//  leanring-buddy
//
//  An answer arrives in many small pieces, often fifty or more a second, and drawing it each time is
//  work nobody can see. This lets a piece through at most twelve times a second. What came in between
//  is not lost: the newest text waits for the next turn, and the last one always arrives.
//
//  Pure Foundation, no UI and no clock of its own, so it can be unit-tested.
//

import Foundation

nonisolated struct StreamGathering {
    static let mostPerSecond = 12.0

    enum Step: Equatable {
        /// Show this text now.
        case show(String)
        /// Too soon. Call `turn` after so many seconds.
        case wait(Double)
        /// Too soon, and a turn is already on its way.
        case keep
    }

    private(set) var waiting: String?
    private var shownAt: Double?

    /// `text` is the whole answer so far, so a newer one replaces one that still waits.
    mutating func add(_ text: String, at now: Double) -> Step {
        let left = shownAt.map { $0 + 1 / Self.mostPerSecond - now } ?? 0
        guard left > 0 else {
            waiting = nil
            shownAt = now
            return .show(text)
        }
        let isTurnComing = waiting != nil
        waiting = text
        return isTurnComing ? .keep : .wait(left)
    }

    /// The text that waited, if there is any: its turn has come, or the answer has ended.
    mutating func turn(at now: Double) -> String? {
        defer { waiting = nil }
        if waiting != nil { shownAt = now }
        return waiting
    }
}
