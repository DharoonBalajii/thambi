//
//  StudyConversations.swift
//  leanring-buddy
//
//  Ask conversations kept on this Mac, so an explanation can be found again. Each is one small
//  file, readable only by this macOS user, and only the passages an answer cited are kept with it.
//

import Combine
import Foundation

nonisolated struct SavedConversation: Codable, Identifiable, Equatable, Sendable {
    struct Message: Codable, Equatable, Sendable {
        var isStudent: Bool
        var text: String
        var sources: [StudySource] = []
        var citedNumbers: [Int] = []
        var subject: String?
        var format: StudyAnswerFormat?
        var costRupees: Double?
        var savedNotePath: String?
        var localModel: String?
    }

    var id = UUID()
    var subject: String?
    var createdAt = Date()
    var updatedAt = Date()
    var messages: [Message]

    var title: String {
        let question = messages.first(where: \.isStudent)?.text ?? "Conversation"
        return String(question.replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression).prefix(80))
    }
}

nonisolated enum StudyConversationRules {
    static let maximumKept = 300
    static let maximumMessages = 60
    static let maximumPassageCharacters = 1_200

    /// Smaller to keep: the latest messages, with only the passages their answers cited.
    static func prepared(_ conversation: SavedConversation) -> SavedConversation {
        var kept = conversation
        kept.messages = Array(conversation.messages.suffix(maximumMessages)).map { message in
            var message = message
            message.sources = message.sources.filter { message.citedNumbers.contains($0.number) }.map { source in
                var source = source
                source.text = String(source.text.prefix(maximumPassageCharacters))
                return source
            }
            return message
        }
        return kept
    }

    /// Conversations holding every word, newest first.
    static func search(_ query: String, in conversations: [SavedConversation]) -> [SavedConversation] {
        let words = query.lowercased().split(whereSeparator: \.isWhitespace).map(String.init)
        let sorted = conversations.sorted { $0.updatedAt > $1.updatedAt }
        guard !words.isEmpty else { return sorted }
        return sorted.filter { conversation in
            let text = conversation.messages.map(\.text).joined(separator: " ").lowercased() + " " + (conversation.subject ?? "").lowercased()
            return words.allSatisfy { text.contains($0) }
        }
    }

    /// "Today", "Yesterday", "This week", "Earlier", in that order, empty ones left out.
    static func grouped(_ conversations: [SavedConversation], now: Date, calendar: Calendar = .current) -> [(title: String, items: [SavedConversation])] {
        func title(_ date: Date) -> String {
            let days = calendar.dateComponents([.day], from: calendar.startOfDay(for: date), to: calendar.startOfDay(for: now)).day ?? 0
            return days <= 0 ? "Today" : (days == 1 ? "Yesterday" : (days < 7 ? "This week" : "Earlier"))
        }
        let groups = Dictionary(grouping: conversations) { title($0.updatedAt) }
        return ["Today", "Yesterday", "This week", "Earlier"].compactMap { name in groups[name].map { (name, $0) } }
    }

    /// Those past the limit, oldest first: they are deleted.
    static func overflow(_ conversations: [SavedConversation]) -> [SavedConversation] {
        Array(conversations.sorted { $0.updatedAt > $1.updatedAt }.dropFirst(maximumKept))
    }
}

@MainActor
final class StudyConversationStore: ObservableObject {
    static let shared = StudyConversationStore()

    @Published private(set) var conversations: [SavedConversation] = []
    /// On unless the student turns it off.
    @Published private(set) var isKeeping = UserDefaults.standard.object(forKey: "keepConversations") as? Bool ?? true

    private var isLoaded = false

    private nonisolated static var folder: URL { StudyLibraryStore.baseDirectory.appendingPathComponent("Conversations", isDirectory: true) }
    private nonisolated static func file(_ id: UUID) -> URL { folder.appendingPathComponent("\(id.uuidString).json") }

    func loadIfNeeded() {
        guard !isLoaded else { return }
        isLoaded = true
        Task {
            let loaded = await Task.detached(priority: .userInitiated) { () -> [SavedConversation] in
                let files = (try? FileManager.default.contentsOfDirectory(at: Self.folder, includingPropertiesForKeys: nil)) ?? []
                return files.filter { $0.pathExtension == "json" }.compactMap { ThambiFiles.read(SavedConversation.self, from: $0) }
            }.value
            // Anything saved while loading is newer than its file.
            let newer = Set(conversations.map(\.id))
            conversations += loaded.filter { !newer.contains($0.id) }
        }
    }

    func save(_ conversation: SavedConversation) {
        guard isKeeping, !conversation.messages.isEmpty else { return }
        let kept = StudyConversationRules.prepared(conversation)
        conversations.removeAll { $0.id == kept.id }
        conversations.insert(kept, at: 0)
        ThambiFiles.write(kept, to: Self.file(kept.id))
        guard isLoaded else { return }
        for old in StudyConversationRules.overflow(conversations) { delete(old.id) }
    }

    func delete(_ id: UUID) {
        conversations.removeAll { $0.id == id }
        ThambiFiles.delete(Self.file(id))
    }

    func deleteAll() {
        for conversation in conversations { ThambiFiles.delete(Self.file(conversation.id)) }
        conversations = []
    }

    func setKeeping(_ keeps: Bool) {
        isKeeping = keeps
        UserDefaults.standard.set(keeps, forKey: "keepConversations")
    }
}
