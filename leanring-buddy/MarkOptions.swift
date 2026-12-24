//
//  MarkOptions.swift
//  leanring-buddy
//
//  What the student can choose about the marks Thambi draws on the screen (Settings,
//  "Highlighting"): colour, style, line, blinking, how long they stay, and whether Thambi should
//  prefer marks to the pointer. `ThambiSettings` keeps them; this file only says what they are.
//
//  Core/Marks/MarkOptions.cs is the same file for Windows, with the same saved words.
//

import Foundation

/// The colour Thambi marks the screen in. The values are in `MarkPalette`.
nonisolated enum MarkColor: String, CaseIterable, Sendable {
    case yellow, blue, pink, green

    var title: String {
        switch self {
        case .yellow: return "Yellow"
        case .blue: return "Blue"
        case .pink: return "Pink"
        case .green: return "Green"
        }
    }
}

/// Exact shapes, or slightly uneven ones like a teacher's pen.
nonisolated enum MarkStyle: String, CaseIterable, Sendable {
    case clean, handDrawn

    var title: String {
        switch self {
        case .clean: return "Clean"
        case .handDrawn: return "Hand-drawn"
        }
    }
}

nonisolated enum MarkLine: String, CaseIterable, Sendable {
    case thin, normal, thick

    var title: String {
        switch self {
        case .thin: return "Thin"
        case .normal: return "Normal"
        case .thick: return "Thick"
        }
    }

    /// Every line of a mark is this many times its normal width.
    var factor: Double {
        switch self {
        case .thin: return 0.8
        case .normal: return 1
        case .thick: return 1.35
        }
    }
}

/// How long marks stay on the screen.
nonisolated enum MarkKeep: String, CaseIterable, Sendable {
    /// Seven seconds after the voice stops, so nothing is left over the student's work unasked.
    case sevenSeconds
    case untilNextQuestion
    case untilCleared

    var title: String {
        switch self {
        case .sevenSeconds: return "For 7 seconds"
        case .untilNextQuestion: return "Until my next question"
        case .untilCleared: return "Until I clear them"
        }
    }
}

/// Every highlighting choice together, as the overlay and the preview in Settings use them.
nonisolated struct MarkOptions: Equatable, Sendable {
    var color = MarkColor.yellow
    var style = MarkStyle.clean
    var line = MarkLine.normal
    /// Two soft pulses when a mark has been drawn. Never shown with Reduce Motion.
    var blinks = true
    var keep = MarkKeep.sevenSeconds
    /// Ask the AI to mark a region where it would otherwise point at it.
    var prefersMarks = false
}
