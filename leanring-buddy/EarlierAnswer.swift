//
//  EarlierAnswer.swift
//  leanring-buddy
//
//  The same typed question again (EarlierAnswer.cs on Windows): the answer the student already has, from
//  a kept conversation, instead of one more question to the AI. Only when nothing it depended on has
//  changed: the subject, the study mode, the marks, the language and the materials. Only the first
//  question of a conversation, because a later one means something only after the ones before it.
//
//  Pure, and held to the same table as Windows, Tests/fixtures/local-answers.json.
//

import Foundation

nonisolated enum EarlierAnswer {
    static let maximumAge: TimeInterval = 90 * 86_400
    static let fewestWords = 3

    /// Kept with an answer that may be shown again: one from the AI, whole, to the first question of a
    /// conversation. With the question's subject and the answer's marks this is all it depended on.
    nonisolated struct AskedWith: Codable, Equatable, Sendable {
        var at: Date
        /// `StudyMode` and `StudyLanguage` by their names, so an unknown one never spoils a conversation.
        var mode: String
        var language: String
        /// `fingerprint` of the materials that were searched.
        var materials: String
    }

    /// The materials a question is answered from, in a few letters that change when one is added,
    /// removed, moved or read again. Of the ids only, so it says nothing about what they are.
    static func fingerprint(_ materials: [(id: UUID, passages: Int)]) -> String {
        // FNV-1a: short, and the same on both computers.
        var hash: UInt64 = 0xcbf2_9ce4_8422_2325
        for byte in materials.map({ "\($0.id.uuidString):\($0.passages)" }).sorted().joined(separator: "\n").utf8 {
            hash = (hash ^ UInt64(byte)) &* 0x0000_0100_0000_01b3
        }
        let hex = String(hash, radix: 16)
        return String(repeating: "0", count: 16 - hex.count) + hex
    }

    /// The newest answer to the same question. Nil when the AI has to answer.
    /// - Parameter asked: How the question would be asked now.
    static func find(_ question: String, subject: String?, format: StudyAnswerFormat, asked: AskedWith, in conversations: [SavedConversation]) -> SavedConversation.Message? {
        let words = LocalReply.prepare(question)
        guard words.split(separator: " ").count >= fewestWords else { return nil }
        var newest: (message: SavedConversation.Message, at: Date)?
        for conversation in conversations {
            for (before, answer) in zip(conversation.messages, conversation.messages.dropFirst()) {
                guard before.isStudent, !answer.isStudent, let with = answer.askedWith,
                      with.mode == asked.mode, with.language == asked.language, with.materials == asked.materials,
                      before.subject == subject, (answer.format ?? .normal) == format,
                      with.at <= asked.at, asked.at.timeIntervalSince(with.at) <= maximumAge, with.at > newest?.at ?? .distantPast,
                      LocalReply.prepare(before.text) == words else { continue }
                newest = (answer, with.at)
            }
        }
        return newest?.message
    }

    /// "From your conversation on 12 December."
    static func line(for date: Date, in zone: TimeZone = .current) -> String {
        let months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"]
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        let day = calendar.dateComponents([.day, .month], from: date)
        return "From your conversation on \(day.day ?? 1) \(months[(day.month ?? 1) - 1])."
    }
}
