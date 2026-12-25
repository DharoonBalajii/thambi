//
//  CommandPalette.swift
//  leanring-buddy
//
//  ⌘K: go anywhere and find anything. Pages, actions, subjects, files, notes, cards and past
//  conversations by name, and passages in the student's materials by what they say. All on this Mac.
//

import SwiftUI

struct PaletteItem: Identifiable {
    enum Group: String, CaseIterable { case actions = "Go to", materials = "Library", notes = "Notes", conversations = "Conversations", cards = "Flashcards", passages = "In your materials" }
    let id: String
    let group: Group
    let icon: String
    let title: String
    var detail = ""
    /// Extra words it can be found by.
    var keywords = ""
    let run: () -> Void
}

struct CommandPalette: View {
    /// Everything that can be found by name.
    let items: [PaletteItem]
    /// Passages that answer the query, found by meaning.
    let findPassages: (String) async -> [PaletteItem]
    let onClose: () -> Void

    @State private var query = ""
    @State private var selection = 0
    @State private var passages: [PaletteItem] = []
    @State private var isSearching = false
    @FocusState private var isFocused: Bool

    private var results: [PaletteItem] {
        let wanted = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !wanted.isEmpty else { return items.filter { $0.group == .actions } }
        let named = items.compactMap { item -> (PaletteItem, Double)? in
            let score = max(StudyPalette.score(wanted, title: item.title), StudyPalette.score(wanted, title: item.keywords) * 0.7, StudyPalette.score(wanted, title: item.detail) * 0.4)
            return score > 0 ? (item, score) : nil
        }
        // Best group first, at most five of each, so one kind can't hide the rest.
        var shown: [PaletteItem] = []
        let groups = Dictionary(grouping: named) { $0.0.group }
        for group in groups.sorted(by: { ($0.value.map(\.1).max() ?? 0) > ($1.value.map(\.1).max() ?? 0) }) {
            shown += group.value.sorted { $0.1 > $1.1 }.prefix(5).map(\.0)
        }
        return shown + passages
    }

    var body: some View {
        let results = results
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Image(systemName: "magnifyingglass").foregroundColor(DS.Colors.textTertiary).accessibilityHidden(true)
                TextField("Find a page, file, note, card or passage", text: $query)
                    .textFieldStyle(.plain).font(DS.font(16)).foregroundColor(DS.Colors.textPrimary)
                    .focused($isFocused)
                    .onSubmit { run(results) }
                    .onKeyPress(.downArrow) { selection = min(selection + 1, max(0, results.count - 1)); return .handled }
                    .onKeyPress(.upArrow) { selection = max(selection - 1, 0); return .handled }
                    .onKeyPress(.escape) { onClose(); return .handled }
                    .accessibilityLabel("Search Thambi")
            }
            .padding(.horizontal, 16).frame(height: 50)
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            if results.isEmpty {
                Text(isSearching ? "Looking through your materials" : "Nothing found").font(DS.font(13)).foregroundColor(DS.Colors.textTertiary).padding(24)
            } else {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 1) {
                            ForEach(Array(results.enumerated()), id: \.element.id) { index, item in
                                if index == 0 || results[index - 1].group != item.group {
                                    Text(item.group.rawValue).font(DS.font(11, .medium)).foregroundColor(DS.Colors.textTertiary)
                                        .padding(.horizontal, 10).padding(.top, index == 0 ? 4 : 10).padding(.bottom, 3)
                                        .accessibilityAddTraits(.isHeader)
                                }
                                row(item, isSelected: index == selection).id(item.id)
                            }
                        }
                        .padding(8)
                    }
                    .frame(height: min(400, CGFloat(results.count) * 33 + CGFloat(Set(results.map(\.group)).count) * 28 + 16))
                    .onChange(of: selection) { if results.indices.contains(selection) { proxy.scrollTo(results[selection].id) } }
                }
            }
        }
        .frame(width: 580)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous).fill(DS.Colors.background))
        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
        .clipShape(RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous))
        .shadow(color: .black.opacity(0.35), radius: 30, y: 14)
        .onAppear {
            isFocused = true
            #if DEBUG
            query = UserDefaults.standard.string(forKey: "ThambiDebugPaletteQuery") ?? ""
            #endif
        }
        .task(id: query) {
            selection = 0
            passages = []
            let wanted = query.trimmingCharacters(in: .whitespacesAndNewlines)
            guard wanted.count >= 3 else { isSearching = false; return }
            isSearching = true
            // Not on every key: the meaning search takes a moment in a big library.
            try? await Task.sleep(nanoseconds: 220_000_000)
            guard !Task.isCancelled else { return }
            let found = await findPassages(wanted)
            if !Task.isCancelled { passages = found; isSearching = false }
        }
    }

    private func run(_ results: [PaletteItem]) {
        guard results.indices.contains(selection) else { return }
        onClose()
        results[selection].run()
    }

    private func row(_ item: PaletteItem, isSelected: Bool) -> some View {
        Button {
            onClose()
            item.run()
        } label: {
            HStack(spacing: 11) {
                Image(systemName: item.icon).font(DS.font(13)).foregroundColor(isSelected ? DS.Colors.accentText : DS.Colors.textTertiary).frame(width: 18).accessibilityHidden(true)
                Text(item.title).font(DS.font(13, isSelected ? .medium : .regular)).foregroundColor(DS.Colors.textPrimary).lineLimit(1)
                Spacer(minLength: 12)
                // The detail (a shortcut, a subject, a kind) sits at the trailing edge, so each row is one line.
                if !item.detail.isEmpty {
                    Text(item.detail)
                        .font(item.detail.hasPrefix("⌘") ? DS.mono(11) : DS.font(11))
                        .foregroundColor(DS.Colors.textTertiary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .frame(maxWidth: 220, alignment: .trailing)
                }
            }
            .padding(.horizontal, 10).frame(height: 32)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(isSelected ? DS.Colors.textPrimary.opacity(0.08) : Color.clear))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(isSelected ? .isSelected : [])
    }
}

// MARK: - Past conversations

struct ConversationList: View {
    @ObservedObject var store: StudyConversationStore
    let currentID: UUID
    let onOpen: (SavedConversation) -> Void

    @State private var query = ""
    @State private var confirmsDeleteAll = false

    var body: some View {
        let found = StudyConversationRules.search(query, in: store.conversations)
        VStack(alignment: .leading, spacing: 10) {
            TextField("Search conversations", text: $query)
                .textFieldStyle(.plain).font(DS.font(13)).padding(8)
                .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well))
            if found.isEmpty {
                Text(store.conversations.isEmpty ? "Conversations you have on Ask collect here." : "No conversation has those words.")
                    .font(DS.font(13)).foregroundColor(DS.Colors.textTertiary).frame(maxWidth: .infinity, minHeight: 120)
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 2) {
                        ForEach(StudyConversationRules.grouped(found, now: Date()), id: \.title) { group in
                            Text(group.title).font(DS.font(11, .medium)).foregroundColor(DS.Colors.textTertiary).padding(.horizontal, 8).padding(.top, 8)
                                .accessibilityAddTraits(.isHeader)
                            ForEach(group.items) { conversation in row(conversation) }
                        }
                    }
                }
            }
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            HStack {
                Toggle("Keep conversations on this Mac", isOn: Binding(get: { store.isKeeping }, set: { store.setKeeping($0) }))
                    .toggleStyle(.checkbox).font(DS.font(12)).tint(DS.Colors.accent)
                Spacer()
                Button("Delete all") { confirmsDeleteAll = true }
                    .buttonStyle(.plain).font(DS.font(12)).foregroundColor(DS.Colors.textSecondary).pointerCursor().disabled(store.conversations.isEmpty && store.notice == nil)
            }
        }
        .padding(14).frame(width: 380, height: 460)
        .background(DS.Colors.surface1)
        .confirmationDialog("Delete every saved conversation?", isPresented: $confirmsDeleteAll, titleVisibility: .visible) {
            Button("Delete all", role: .destructive) { store.deleteAll() }
            Button("Cancel", role: .cancel) {}
        }
    }

    private func row(_ conversation: SavedConversation) -> some View {
        HStack(spacing: 6) {
            Button { onOpen(conversation) } label: {
                VStack(alignment: .leading, spacing: 1) {
                    Text(conversation.title).font(DS.font(13, conversation.id == currentID ? .medium : .regular)).foregroundColor(DS.Colors.textPrimary).lineLimit(1)
                    Text("\(conversation.subject ?? "All subjects"), \(conversation.messages.filter(\.isStudent).count) \(conversation.messages.filter(\.isStudent).count == 1 ? "question" : "questions")")
                        .font(DS.font(11)).foregroundColor(DS.Colors.textTertiary)
                }
                .frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
            }
            .buttonStyle(.plain).pointerCursor()
            Button { store.delete(conversation.id) } label: { Image(systemName: "trash").font(DS.font(11)).foregroundColor(DS.Colors.textTertiary) }
                .buttonStyle(.plain).pointerCursor().help("Delete").accessibilityLabel("Delete \(conversation.title)")
        }
        .padding(.horizontal, 8).padding(.vertical, 6)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(conversation.id == currentID ? DS.Colors.surface3 : Color.clear))
    }
}
