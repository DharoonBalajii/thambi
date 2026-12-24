//
//  HearingOnDevice.swift
//  leanring-buddy
//
//  The words beside "Hear questions on this Mac" (HearingOnDevice.cs on Windows). The switch
//  promises that no sound leaves the Mac, so when this Mac's own language can't be heard here, the
//  row says what happens instead and how to change it. Pure, so it can be tested on its own.
//

import Foundation

nonisolated enum HearingOnDevice {
    static let title = "Hear questions on this Mac"
    static let explanation = "Your voice is turned into text on this Mac and never sent. It is a little less accurate with unusual words."

    /// Said when the student asks out loud and this Mac has nothing to hear them with.
    static let notSetUp = "This Mac can't turn speech into text by itself yet. Turn on Dictation in System Settings, Keyboard, then try again."

    /// Nil when this Mac's language is heard on this Mac, so there is nothing to add.
    static func note(macLanguageWorks: Bool, englishWorks: Bool, languageName: String?) -> String? {
        if macLanguageWorks { return nil }
        guard englishWorks else { return notSetUp }
        let language = languageName.map { $0.isEmpty ? "your language" : $0 } ?? "your language"
        return "This Mac can't hear \(language) by itself yet, so it listens for English. To add your language, turn on Dictation for it in System Settings, Keyboard."
    }
}
