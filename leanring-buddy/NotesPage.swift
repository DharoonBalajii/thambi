//
//  NotesPage.swift
//  leanring-buddy
//
//  The Notes page: the list, the editor, and sharing a note.
//

import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Notes

struct NotesPage: View {
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel

    @ObservedObject private var lecture = LectureRecorder.shared
    @State private var showsLecture = false
    @State private var selectedNoteID: UUID?
    @State private var draftTitle = ""
    @State private var draftText = ""
    @State private var isDirty = false
    /// The file this draft was last saved to, until the library lists it. A second save before then
    /// (autosave, or a rename) must overwrite that file, not make "Untitled note 2".
    @State private var savedPathAwaitingEntry: String?
    @State private var autosaveTask: Task<Void, Never>?
    @State private var notePendingRemoval: StudyMaterial?
    @State private var shareStatus: String?

    var body: some View {
        VStack(spacing: 0) {
            PageHeader(title: showsLecture ? "Lecture to notes" : "Notes", subtitle: showsLecture ? "The sound isn't kept" : "Markdown files on this Mac") {
                if showsLecture {
                    WindowButton(title: "Back to notes") { showsLecture = false }
                } else {
                    WindowButton(title: lecture.phase == .recording ? "Recording \(LectureText.clock(lecture.elapsed))" : "Lecture to notes", systemImage: "mic") { showsLecture = true }
                    WindowButton(title: "New note", systemImage: "square.and.pencil", action: newNote)
                }
            }
            Color.clear.frame(height: 16)
            if showsLecture {
                LectureView(recorder: lecture, library: library) { showsLecture = false; selectedNoteID = nil }
            } else if library.notes.isEmpty && selectedNoteID == nil && draftText.isEmpty && !isDirty {
                notesEmptyState
            } else {
                HStack(spacing: 0) {
                    notesList.frame(width: 240)
                    Rectangle().fill(DS.Colors.borderSubtle).frame(width: 1)
                    editor
                }
                .clipShape(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
                .padding(.horizontal, DS.Layout.pageGutter)
                .padding(.bottom, 22)
            }
        }
        .onAppear {
            openRequestedNote()
            // Open on the newest note rather than an empty editor.
            if selectedNoteID == nil, !isDirty, let newest = library.notes.first { select(newest) }
        }
        .onChange(of: library.noteToOpen) { _ in openRequestedNote() }
        // The page is destroyed when another page is picked, and @State goes with it.
        .onDisappear { saveIfDirty() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.willTerminateNotification)) { _ in saveIfDirty() }
        .onChange(of: library.notes.map(\.id)) { _ in pickSavedNoteOnceListed() }
        .onChange(of: library.notes.first?.id) { _ in
            if selectedNoteID == nil, !isDirty, let newest = library.notes.first { select(newest) }
        }
        .confirmationDialog(
            "Delete \(notePendingRemoval?.title ?? "this note")?",
            isPresented: Binding(get: { notePendingRemoval != nil }, set: { if !$0 { notePendingRemoval = nil } }),
            titleVisibility: .visible
        ) {
            Button("Delete note", role: .destructive) {
                if let note = notePendingRemoval {
                    library.remove(note)
                    if selectedNoteID == note.id { selectedNoteID = nil; savedPathAwaitingEntry = nil; draftText = ""; draftTitle = ""; isDirty = false }
                }
                notePendingRemoval = nil
            }
            Button("Cancel", role: .cancel) { notePendingRemoval = nil }
        } message: {
            Text("The Markdown file is deleted from this Mac.")
        }
    }

    private var notesEmptyState: some View {
        VStack(spacing: 14) {
            Spacer()
            Image(systemName: "note.text")
                .font(DS.font(34, .light))
                .foregroundColor(DS.Colors.textTertiary)
            Text("No notes yet")
                .font(DS.font(20, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
            Text(chat.mode.mayWrite
                 ? "Write your own, or ask Thambi to make notes and save the answer."
                 : "Write your own. In Write mode Thambi can save notes for you too.")
                .font(DS.font(14))
                .foregroundColor(DS.Colors.textSecondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 420)
            WindowButton(title: "New note", systemImage: "square.and.pencil", prominence: .primary, action: newNote)
                .padding(.top, 4)
            Spacer()
        }
        .frame(maxWidth: .infinity)
    }

    private var notesList: some View {
        ScrollView {
            LazyVStack(spacing: 2) {
                ForEach(library.notes) { note in
                    Button(action: { select(note) }) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(note.title)
                                .font(DS.font(13, selectedNoteID == note.id ? .semibold : .regular))
                                .foregroundColor(DS.Colors.textPrimary)
                                .lineLimit(1)
                            Text(note.addedAt.formatted(.dateTime.day().month(.abbreviated).hour().minute()))
                                .font(DS.font(11))
                                .foregroundColor(DS.Colors.textTertiary)
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 8)
                        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(selectedNoteID == note.id ? DS.Colors.surface3 : Color.clear))
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .pointerCursor()
                    .contextMenu {
                        Button("Show in Finder") { library.revealOriginal(note) }
                        Button("Delete note", role: .destructive) { notePendingRemoval = note }
                    }
                }
            }
            .padding(6)
        }
        .background(DS.Colors.surface1)
    }

    private var editor: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                TextField("Title", text: $draftTitle)
                    .accessibilityLabel("Note title")
                    .textFieldStyle(.plain)
                    .font(DS.font(16, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                    .onChange(of: draftTitle) { _ in isDirty = true; scheduleAutosave() }
                Spacer()
                if selectedNoteID != nil { shareMenu }
                if let selected = library.notes.first(where: { $0.id == selectedNoteID }) {
                    WindowButton(title: "Delete") { notePendingRemoval = selected }
                }
                WindowButton(title: isDirty ? "Save" : "Saved", prominence: isDirty ? .primary : .secondary, isEnabled: isDirty, action: save)
                    .keyboardShortcut("s", modifiers: .command)
            }
            .padding(.horizontal, 16)
            .frame(height: 48)
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            TextEditor(text: $draftText)
                .font(DS.font(14))
                .foregroundColor(DS.Colors.textPrimary)
                .scrollContentBackground(.hidden)
                .padding(12)
                .onChange(of: draftText) { _ in isDirty = true; scheduleAutosave() }
                .accessibilityLabel("Note text")
        }
        .background(DS.Colors.background)
    }

    private var noteMarkdown: String { "# \(draftTitle)\n\n\(draftText)" }

    /// Notes going elsewhere, each only when chosen.
    private var shareMenu: some View {
        HStack(spacing: 8) {
            if let shareStatus { Text(shareStatus).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).lineLimit(1) }
            Menu {
                Button("Copy with formatting") {
                    let html = NoteBlocks.html(NoteBlocks.blocks(from: noteMarkdown))
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(html, forType: .html)
                    NSPasteboard.general.setString(NotesMarkdown.plainText(from: noteMarkdown), forType: .string)
                    shareStatus = "Copied. Paste it in Google Docs, Word or Mail."
                }
                Button("Copy for Notion") {
                    // Notion turns pasted Markdown into its own headings, lists, code and tables.
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(noteMarkdown, forType: .string)
                    shareStatus = "Copied. Paste it into a Notion page."
                }
                Button("Save as Markdown") { saveAsMarkdown() }
            } label: { Text("Share").font(DS.font(13, .medium)) }
            .menuStyle(.borderlessButton).fixedSize()
        }
        .onChange(of: selectedNoteID) { shareStatus = nil }
    }

    /// A copy of the note as a .md file wherever the student picks: Obsidian, Notion import, a USB stick.
    private func saveAsMarkdown() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [UTType(filenameExtension: "md") ?? .plainText]
        panel.canCreateDirectories = true
        let cleanTitle = draftTitle.components(separatedBy: CharacterSet(charactersIn: "/\\:?*\"<>|")).joined(separator: " ")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        panel.nameFieldStringValue = (cleanTitle.isEmpty ? "Note" : String(cleanTitle.prefix(80))) + ".md"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try Data(noteMarkdown.utf8).write(to: url, options: .atomic)
            shareStatus = "Saved"
        } catch {
            shareStatus = "Couldn't save the file"
        }
    }

    private func openRequestedNote() {
        guard let id = library.noteToOpen else { return }
        library.noteToOpen = nil
        if let note = library.notes.first(where: { $0.id == id }) {
            showsLecture = false
            select(note)
        }
    }

    private func select(_ note: StudyMaterial) {
        saveIfDirty()
        savedPathAwaitingEntry = nil
        selectedNoteID = note.id
        draftTitle = note.title
        let fullText = library.noteText(for: note)
        // The title line is shown in the title field, not twice.
        if fullText.hasPrefix("# ") {
            draftText = fullText.components(separatedBy: "\n").dropFirst().joined(separator: "\n").trimmingCharacters(in: .newlines)
        } else {
            draftText = fullText
        }
        DispatchQueue.main.async { isDirty = false }
    }

    private func newNote() {
        saveIfDirty()
        savedPathAwaitingEntry = nil
        selectedNoteID = nil
        draftTitle = "Untitled note"
        draftText = ""
        DispatchQueue.main.async { isDirty = true }
    }

    /// The student's own writing is always theirs to save, whatever the study mode.
    private func save() {
        autosaveTask?.cancel()
        let title = draftTitle.trimmingCharacters(in: .whitespaces).isEmpty ? "Untitled note" : draftTitle
        let existingPath = library.notes.first(where: { $0.id == selectedNoteID })?.sourcePath ?? savedPathAwaitingEntry
        let savedURL = library.saveNote(title: title, markdown: "# \(title)\n\n\(draftText)", replacing: existingPath)
        isDirty = false
        // A new or renamed note gets its library entry once the file has been read; it is picked
        // by its file then (pickSavedNoteOnceListed), never guessed by title after a fixed delay.
        if let savedURL, library.notes.first(where: { $0.id == selectedNoteID })?.sourcePath != savedURL.path {
            savedPathAwaitingEntry = savedURL.path
            pickSavedNoteOnceListed()
        }
    }

    private func saveIfDirty() {
        guard isDirty else { return }
        // An untouched new note is not worth a file.
        if selectedNoteID == nil, savedPathAwaitingEntry == nil, draftText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return }
        save()
    }

    /// Saves about 2 seconds after the last key press.
    private func scheduleAutosave() {
        autosaveTask?.cancel()
        autosaveTask = Task { @MainActor in
            try? await Task.sleep(nanoseconds: 2_000_000_000)
            guard !Task.isCancelled else { return }
            saveIfDirty()
        }
    }

    private func pickSavedNoteOnceListed() {
        guard let path = savedPathAwaitingEntry, let note = library.notes.first(where: { $0.sourcePath == path }) else { return }
        selectedNoteID = note.id
        savedPathAwaitingEntry = nil
    }
}
