//
//  KeptConversationsNotice.swift
//  leanring-buddy
//
//  What the Ask page says when saved conversations can't be opened or saved. Pure rule, no UI.
//

import Foundation

nonisolated enum KeptConversationsNotice: Equatable, Sendable {
    case notSaved, notOpenNow, setAside

    /// The most pressing one, or nil. `dismissed` are the files the student was told about before.
    static func choose(canSave: Bool, canOpen: Bool, setAside: [String], dismissed: [String]) -> KeptConversationsNotice? {
        if !canSave { return .notSaved }
        if !canOpen { return .notOpenNow }
        return Set(setAside).isSubset(of: dismissed) ? nil : .setAside
    }

    var words: String {
        switch self {
        case .notSaved: return "Thambi can't save this conversation right now. It stays here until you quit, and Thambi tries again after your next question."
        case .notOpenNow: return "Your saved conversations can't be opened right now. Nothing is lost. Thambi tries again when you come back to this page."
        case .setAside: return "Some saved conversations could not be opened. They were kept in Thambi's folder."
        }
    }

    /// The other two go away by themselves.
    var canBeDismissed: Bool { self == .setAside }
}
