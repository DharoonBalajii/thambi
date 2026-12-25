//
//  StudyConversations.swift
//  leanring-buddy
//
//  Ask conversations kept on this Mac, so an explanation can be found again. Each is one small
//  file, sealed (SealedFiles.swift), and only the passages an answer cited are kept with it.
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
        /// With an answer that may be shown again when the same question is asked (EarlierAnswer.swift).
        var askedWith: EarlierAnswer.AskedWith?
        /// Shown again from an earlier conversation: when it was written.
        var writtenAt: Date?
        /// A sum that was worked out on this Mac.
        var isSum: Bool?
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

    /// What the Ask page says when saving or opening does not work.
    @Published private(set) var notice: KeptConversationsNotice?

    /// True once every saved conversation was read. One that can't be opened right now is asked for again.
    private var isLoaded = false
    private var isLoading = false
    /// Deleted while the files were still being read.
    private var deleted: Set<UUID> = []
    private var deletedAll = false
    private var canSave = true
    private var canOpen = true
    private var setAside: [String] = []
    private static let dismissedKey = "conversationsSetAside"

    private nonisolated static let folder = SealedFiles.conversationsFolder
    private nonisolated static func file(_ id: UUID) -> URL { folder.appendingPathComponent(SealedFiles.conversationName(id)) }

    func loadIfNeeded() {
        guard !isLoaded, !isLoading else { return }
        isLoading = true
        deleted = []
        deletedAll = false
        Task {
            let found = await Task.detached(priority: .userInitiated) {
                let files = SealedFiles.app.loadAll(SavedConversation.self, in: Self.folder)
                return (conversations: files.values, isWhole: files.isWhole, setAside: SealedFiles.app.setAsideNames(in: Self.folder))
            }.value
            isLoading = false
            // Then nothing is left to load.
            guard !deletedAll else { return }
            isLoaded = found.isWhole
            canOpen = found.isWhole
            setAside = found.setAside
            // Anything saved while loading is newer than its file.
            let newer = Set(conversations.map(\.id))
            conversations += found.conversations.filter { !newer.contains($0.id) && !deleted.contains($0.id) }
            updateNotice()
        }
    }

    func save(_ conversation: SavedConversation) {
        guard isKeeping, !conversation.messages.isEmpty else { return }
        let kept = StudyConversationRules.prepared(conversation)
        conversations.removeAll { $0.id == kept.id }
        conversations.insert(kept, at: 0)
        SealedFiles.app.save(kept, to: Self.file(kept.id)) { isSaved in
            Task { @MainActor in self.saved(isSaved) }
        }
        guard isLoaded else { return }
        for old in StudyConversationRules.overflow(conversations) { delete(old.id) }
    }

    private func saved(_ isSaved: Bool) {
        canSave = isSaved
        updateNotice()
        // The key can be had again, so the older ones can be opened too.
        if isSaved { loadIfNeeded() }
    }

    func delete(_ id: UUID) {
        deleted.insert(id)
        conversations.removeAll { $0.id == id }
        SealedFiles.app.delete(Self.file(id))
    }

    /// Also those that could not be opened.
    func deleteAll() {
        SealedFiles.app.deleteAll(in: Self.folder)
        conversations = []
        setAside = []
        deletedAll = true
        isLoaded = true
        canOpen = true
        canSave = true
        updateNotice()
    }

    func setKeeping(_ keeps: Bool) {
        isKeeping = keeps
        UserDefaults.standard.set(keeps, forKey: "keepConversations")
    }

    /// The student has read that some could not be opened. It is not said again for the same files.
    func dismissNotice() {
        UserDefaults.standard.set(setAside, forKey: Self.dismissedKey)
        updateNotice()
    }

    private func updateNotice() {
        let dismissed = UserDefaults.standard.stringArray(forKey: Self.dismissedKey) ?? []
        notice = .choose(canSave: canSave, canOpen: canOpen, setAside: setAside, dismissed: dismissed)
    }
}
