//
//  SpokenAnswerMemory.swift
//  leanring-buddy
//
//  The last thing Thambi said, for "say that again" (SpokenAnswerMemory in RememberingSpeech.cs on
//  Windows). Only in memory, only the last one, and only for ten minutes: after that the student means
//  something else, and the question goes to the AI.
//

import Foundation

struct SpokenAnswerMemory {
    static let keptFor: TimeInterval = 600

    private var text = ""
    private var saidAt: Date?

    mutating func said(_ words: String, at now: Date = Date()) {
        let words = words.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !words.isEmpty else { return }
        text = words
        saidAt = now
    }

    /// The rest of an answer whose beginning is being said already.
    mutating func wentOn(_ words: String, at now: Date = Date()) {
        said([text, words].joined(separator: " "), at: now)
    }

    /// The same words once more: the ten minutes begin again.
    mutating func saidAgain(at now: Date = Date()) {
        if saidAt != nil { saidAt = now }
    }

    mutating func forget() {
        text = ""
        saidAt = nil
    }

    func whole(at now: Date = Date()) -> String? {
        guard let saidAt, now >= saidAt, now.timeIntervalSince(saidAt) < Self.keptFor else { return nil }
        return text
    }

    /// "Repeat the last part": the last two sentences.
    func end(at now: Date = Date()) -> String? {
        whole(at: now).map { SpeechSentenceSplitter.sentences(in: $0).suffix(2).joined(separator: " ") }
    }
}
