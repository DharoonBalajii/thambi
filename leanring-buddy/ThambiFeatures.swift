//
//  ThambiFeatures.swift
//  leanring-buddy
//
//  Which built features ship. A feature switched off here keeps all its code and tests, so it
//  can come back later; futureimplementations.md says what each one needs first.
//

import Foundation

/// Features that are built but not shipped. Their code stays in the app, switched off here, so they
/// can come back later (see futureimplementations.md). Changing one is a product decision.
nonisolated enum ThambiFeatures {
    /// "Do it for me": Thambi clicking and typing on the Mac. Not shipped: no setting, no hand-over,
    /// and the AI is never told it can operate the Mac.
    static let computerControl = false
    /// Answers made on this Mac (Apple Intelligence or Ollama). Not shipped: every answer comes
    /// from Thambi Cloud.
    static let answersOnThisMac = false
}
