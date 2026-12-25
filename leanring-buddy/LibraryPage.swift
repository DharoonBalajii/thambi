//
//  LibraryPage.swift
//  leanring-buddy
//
//  The Library page: subjects, materials, what Thambi remembers, and adding files.
//

import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Library

struct LibraryPage: View {
    @ObservedObject var library: StudyLibraryStore
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @ObservedObject var chat: StudyChatModel
    let onAdd: () -> Void
    let onReceive: ([URL]) -> Void

    @State private var materialPendingRemoval: StudyMaterial?
    @State private var aiReading: AIReading?

    /// A material about to be read with AI, and which of its pages.
    private struct AIReading {
        var material: StudyMaterial
        var picturePages: [Int]
        var allPages: [Int]
    }

    private func prepareAIReading(_ material: StudyMaterial) {
        Task {
            let url = URL(fileURLWithPath: material.sourcePath)
            let pages = await Task.detached { () -> ([Int], [Int]) in
                (StudyMaterialReader.pagesToReadWithAI(url, kind: material.kind, everyPage: false),
                 StudyMaterialReader.pagesToReadWithAI(url, kind: material.kind, everyPage: true))
            }.value
            // A long scan is read in parts: pages already read are not sent again, unless all are.
            let done = Set(material.pagesReadWithAI ?? [])
            func left(_ pages: [Int]) -> [Int] { pages.filter { !done.contains($0) }.isEmpty ? pages : pages.filter { !done.contains($0) } }
            aiReading = AIReading(material: material, picturePages: left(pages.0), allPages: left(pages.1))
        }
    }

    private func readButtonTitle(_ pages: [Int], _ name: String) -> String {
        let count = min(pages.count, StudyPageReading.maximumPagesAtOnce)
        return "Send \(count) \(name)\(count == 1 ? "" : "s"), about \(StudyCost.label(rupees: StudyPageReading.estimatedRupees(pages: count)))"
    }

    private var shownMaterials: [StudyMaterial] {
        library.materials.filter { $0.kind != .note && (chat.subjectScope == nil || $0.subject == chat.subjectScope) }
    }

    var body: some View {
        VStack(spacing: 0) {
            PageHeader(title: chat.subjectScope ?? "Library", subtitle: subtitle) {
                if let subject = chat.subjectScope { ConceptMapButton(subject: subject) }
                PhoneImportButton(onReceive: onReceive)
                WindowButton(title: "Add materials", systemImage: "plus", prominence: .primary, action: onAdd)
            }
            Color.clear.frame(height: 16)

            if let subject = chat.subjectScope, !shownMaterials.isEmpty {
                SubjectMemoryRow(subject: subject, library: library)
                    .padding(.horizontal, DS.Layout.pageGutter)
                    .padding(.bottom, 14)
            }

            if !library.importItems.isEmpty {
                VStack(spacing: 4) {
                    ForEach(library.importItems) { item in importRow(item) }
                }
                .padding(.horizontal, DS.Layout.pageGutter)
                .padding(.bottom, 10)
            }

            if !library.isLoaded {
                Spacer()
                Text("Opening your library")
                    .font(DS.font(13))
                    .foregroundColor(DS.Colors.textTertiary)
                Spacer()
            } else if shownMaterials.isEmpty && library.importItems.isEmpty {
                libraryEmptyState
            } else {
                materialsTable
            }
        }
        .confirmationDialog(
            "Remove \(materialPendingRemoval?.title ?? "this material") from your library?",
            isPresented: Binding(get: { materialPendingRemoval != nil }, set: { if !$0 { materialPendingRemoval = nil } }),
            titleVisibility: .visible
        ) {
            Button("Remove", role: .destructive) {
                if let material = materialPendingRemoval { library.remove(material) }
                materialPendingRemoval = nil
            }
            Button("Cancel", role: .cancel) { materialPendingRemoval = nil }
        } message: {
            Text(materialPendingRemoval.map(library.isSavedByThambi) == true
                 ? "The picture Thambi saved moves to the Trash."
                 : "Its passages are deleted from Thambi. The original file stays where it is.")
        }
        .confirmationDialog(
            "Read \(aiReading?.material.title ?? "this") with AI?",
            isPresented: Binding(get: { aiReading != nil }, set: { if !$0 { aiReading = nil } }), titleVisibility: .visible
        ) {
            if let reading = aiReading {
                if !reading.picturePages.isEmpty {
                    Button(readButtonTitle(reading.picturePages, reading.material.kind == .image ? "picture" : "scanned page")) { library.readWithAI(reading.material, pages: reading.picturePages) }
                }
                if reading.allPages.count > reading.picturePages.count {
                    Button(readButtonTitle(reading.allPages, "page")) { library.readWithAI(reading.material, pages: reading.allPages) }
                }
            }
            Button("Cancel", role: .cancel) { aiReading = nil }
        } message: {
            Text(aiReading?.allPages.isEmpty == true
                 ? "The original file couldn't be opened. Was it moved?"
                 : "Pictures of these pages go to the AI service, which writes out their text. Use it for Tamil, Hindi and other Indian scripts, or handwriting this Mac couldn't read. Up to \(StudyPageReading.maximumPagesAtOnce) pages at a time.")
        }
    }

    private var subtitle: String {
        let pages = shownMaterials.reduce(0) { $0 + $1.pageCount }
        guard !shownMaterials.isEmpty else { return "Read and searched on this Mac. Nothing is uploaded." }
        let withAI = shownMaterials.reduce(0) { $0 + ($1.pagesReadWithAI?.count ?? 0) }
        return "\(shownMaterials.count) \(shownMaterials.count == 1 ? "material" : "materials"), \(pages) \(pages == 1 ? "page" : "pages"). "
            + (withAI == 0 ? "Read on this Mac, nothing uploaded." : "Read on this Mac, except \(withAI) you read with AI.")
    }

    private var libraryEmptyState: some View {
        VStack(spacing: 14) {
            Spacer()
            Image(systemName: "tray.and.arrow.down")
                .font(DS.font(34, .light))
                .foregroundColor(DS.Colors.textTertiary)
            Text(chat.subjectScope == nil ? "Your library is empty" : "Nothing in \(chat.subjectScope ?? "") yet")
                .font(DS.font(20, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
            Text("Drop PDFs, Word files, slides or photos of your notes here. Thambi reads scans and handwriting too.")
                .font(DS.font(14))
                .foregroundColor(DS.Colors.textSecondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 420)
            WindowButton(title: "Add materials", systemImage: "plus", prominence: .primary, action: onAdd)
                .padding(.top, 4)
            Spacer()
        }
        .frame(maxWidth: .infinity)
    }

    private var materialsTable: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Text("Name").frame(maxWidth: .infinity, alignment: .leading)
                Text("Subject").frame(width: 150, alignment: .leading)
                Text("Pages").frame(width: 56, alignment: .trailing)
                Text("Passages").frame(width: 70, alignment: .trailing)
                Text("Added").frame(width: 90, alignment: .trailing)
                Color.clear.frame(width: 28)
            }
            .font(DS.font(12, .medium))
            .foregroundColor(DS.Colors.textTertiary)
            .padding(.horizontal, 12)
            .frame(height: 28)
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)

            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(shownMaterials) { material in
                        MaterialRow(material: material, subjects: library.subjects.filter { $0 != StudyLibraryStore.notesSubject }, library: library, onReadWithAI: { prepareAIReading(material) }) {
                            materialPendingRemoval = material
                        }
                        Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
                    }
                    .transition(.opacity)
                }
                // A new material fades in where it lands; one removed fades out.
                .animation(reduceMotion ? DS.Motion.fade : DS.Motion.reveal, value: shownMaterials.count)
            }
        }
        .padding(.horizontal, DS.Layout.pageGutter)
        .padding(.bottom, 16)
    }

    private func importRow(_ item: StudyLibraryStore.ImportItem) -> some View {
        HStack(spacing: 10) {
            switch item.status {
            case .reading:
                ProgressView().controlSize(.small)
                Text("Reading \(item.fileName)")
                    .font(DS.font(13))
                    .foregroundColor(DS.Colors.cool)
                    .lineLimit(1)
                Spacer()
            case .failed(let reason):
                Image(systemName: "exclamationmark.triangle")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.destructiveText)
                Text(reason)
                    .font(DS.font(13))
                    .foregroundColor(DS.Colors.textSecondary)
                    .lineLimit(2)
                Spacer()
                WindowButton(title: "Dismiss") { library.dismissImportItem(item) }
            }
        }
        .padding(.horizontal, 12)
        .frame(minHeight: 38)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.surface1))
    }
}

/// "Keep in memory" for one subject: the whole subject rides along with every question about it,
/// cached for an hour, so answers know all of it and follow-ups are cheap.
struct SubjectMemoryRow: View {
    let subject: String
    @ObservedObject var library: StudyLibraryStore

    private var isKept: Binding<Bool> {
        Binding(get: { library.isKeptInMemory(subject) }, set: { library.setKeptInMemory(subject, $0) })
    }

    private var detail: String {
        guard library.isKeptInMemory(subject) else {
            return "Off: Thambi sends only the few passages that match each question."
        }
        let isComplete = library.subjectMemory(for: subject)?.isComplete ?? true
        return isComplete
            ? "On: every question about \(subject) sees all of it. Kept cached for an hour, so follow-ups cost little."
            : "On: \(subject) is longer than fits, so the start of each material is kept. Cached for an hour."
    }

    var body: some View {
        HStack(alignment: .center, spacing: 12) {
            Image(systemName: "memorychip")
                .font(DS.font(14))
                .foregroundColor(library.isKeptInMemory(subject) ? DS.Colors.cool : DS.Colors.textTertiary)
            VStack(alignment: .leading, spacing: 2) {
                Text("Keep \(subject) in memory")
                    .font(DS.font(13, .medium))
                    .foregroundColor(DS.Colors.textPrimary)
                Text(detail)
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textTertiary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Spacer()
            Toggle("Keep \(subject) in memory", isOn: isKept)
                .labelsHidden()
                .toggleStyle(.switch)
                .controlSize(.small)
                .tint(DS.Colors.accent)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).fill(DS.Colors.surface1))
        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
    }
}

struct MaterialRow: View {
    let material: StudyMaterial
    let subjects: [String]
    @ObservedObject var library: StudyLibraryStore
    let onReadWithAI: () -> Void
    let onRemove: () -> Void

    @State private var isHovered = false

    private var icon: String {
        switch material.kind {
        case .pdf: return "doc.richtext"
        case .document: return "doc.text"
        case .slides: return "rectangle.on.rectangle"
        case .image: return "photo"
        case .note: return "note.text"
        case .text: return "doc.plaintext"
        }
    }

    private var howItWasRead: String? {
        let hidden = material.leftOutHiddenText == true ? "Some hidden text was left out." : nil
        let pages: String?
        if let count = material.pagesReadWithAI?.count {
            pages = "\(count) \(count == 1 ? "page" : "pages") read with AI"
        } else if material.pagesReadFromPictures > 0 {
            pages = "\(material.pagesReadFromPictures) \(material.pagesReadFromPictures == 1 ? "page" : "pages") read from pictures"
        } else {
            pages = nil
        }
        guard let pages else { return hidden }
        return hidden.map { "\(pages). \($0)" } ?? pages
    }

    var body: some View {
        HStack(spacing: 12) {
            HStack(spacing: 10) {
                Image(systemName: icon)
                    .font(DS.font(13))
                    .foregroundColor(DS.Colors.textTertiary)
                    .frame(width: 18)
                VStack(alignment: .leading, spacing: 1) {
                    Text(material.title)
                        .font(DS.font(13))
                        .foregroundColor(DS.Colors.textPrimary)
                        .lineLimit(1)
                    if material.looksGarbled == true {
                        Button("Text looks unreadable. Read it with AI") { onReadWithAI() }
                            .buttonStyle(.plain).font(DS.font(11)).foregroundColor(DS.Colors.warningText).pointerCursor()
                    } else if let howItWasRead {
                        Text(howItWasRead).font(DS.font(11)).foregroundColor(DS.Colors.textTertiary).lineLimit(1).help(howItWasRead)
                    }
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            Text(material.subject)
                .font(DS.font(13))
                .foregroundColor(DS.Colors.textSecondary)
                .lineLimit(1)
                .frame(width: 150, alignment: .leading)
            Text("\(material.pageCount)")
                .font(.system(size: 12, design: .monospaced))
                .foregroundColor(DS.Colors.textSecondary)
                .accessibilityLabel("\(material.pageCount) \(material.pageCount == 1 ? "page" : "pages")")
                .frame(width: 56, alignment: .trailing)
            Text("\(material.passageCount)")
                .font(.system(size: 12, design: .monospaced))
                .foregroundColor(DS.Colors.textSecondary)
                .accessibilityLabel("\(material.passageCount) \(material.passageCount == 1 ? "passage" : "passages")")
                .frame(width: 70, alignment: .trailing)
            Text(material.addedAt.formatted(.dateTime.day().month(.abbreviated)))
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textTertiary)
                .frame(width: 90, alignment: .trailing)
            Menu {
                rowMenu
            } label: {
                Image(systemName: "ellipsis")
                    .font(DS.font(12, .semibold))
                    .foregroundColor(DS.Colors.textSecondary)
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .frame(width: 28)
            .opacity(isHovered ? 1 : 0.5)
            .help("More")
            .accessibilityLabel("More for \(material.title)")
        }
        .padding(.horizontal, 12)
        .frame(height: 44)
        .background(isHovered ? DS.Colors.surface1 : Color.clear)
        .contentShape(Rectangle())
        .onHover { isHovered = $0 }
        .onTapGesture(count: 2) { library.openOriginal(material) }
        .contextMenu { rowMenu }
        .accessibilityElement(children: .contain)
        .accessibilityLabel(material.title)
        .accessibilityAction(named: "Open") { library.openOriginal(material) }
    }

    @ViewBuilder
    private var rowMenu: some View {
        Button("Open") { library.openOriginal(material) }
        Button("Show in Finder") { library.revealOriginal(material) }
        Menu("Move to subject") {
            ForEach(subjects.filter { $0 != material.subject }, id: \.self) { subject in
                Button(subject) { library.move(material, toSubject: subject) }
            }
        }
        if material.kind == .pdf || material.kind == .image {
            Button("Read pages with AI (Tamil, Hindi, handwriting)", action: onReadWithAI)
        }
        RevisionMenu(material: material)
        Divider()
        Button("Remove from library", role: .destructive, action: onRemove)
    }
}

// MARK: - Add materials sheet

struct AddMaterialsSheet: View {
    let urls: [URL]
    let subjects: [String]
    let suggestedSubject: String
    let onAdd: (String?) -> Void
    let onCancel: () -> Void

    @State private var subject = ""
    @FocusState private var isSubjectFocused: Bool

    private var hasFolders: Bool {
        urls.contains { (try? $0.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) == true }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(urls.count == 1 ? "Add \(urls[0].lastPathComponent)" : "Add \(urls.count) items")
                .font(DS.font(16, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
                .lineLimit(1)

            VStack(alignment: .leading, spacing: 6) {
                Text("Subject")
                    .font(DS.font(12, .medium))
                    .foregroundColor(DS.Colors.textSecondary)
                HStack(spacing: 6) {
                    TextField(hasFolders ? "Use each folder's name" : "For example DBMS or Physics", text: $subject)
                        .textFieldStyle(.plain)
                        .font(DS.font(13))
                        .foregroundColor(DS.Colors.textPrimary)
                        .focused($isSubjectFocused)
                        .onSubmit(add)
                        .padding(.horizontal, 10)
                        .frame(height: 30)
                        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well))
                        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(isSubjectFocused ? DS.Colors.accent : DS.Colors.borderStrong, lineWidth: 1))
                    if !subjects.isEmpty {
                        Menu {
                            ForEach(subjects, id: \.self) { existing in Button(existing) { subject = existing } }
                        } label: {
                            Text("Existing").font(DS.font(12, .medium))
                        }
                        .menuStyle(.borderlessButton)
                        .fixedSize()
                    }
                }
                Text("Thambi reads the files on this Mac and keeps their text. The originals stay where they are.")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textTertiary)
                    .fixedSize(horizontal: false, vertical: true)
            }

            HStack {
                Spacer()
                WindowButton(title: "Cancel", action: onCancel)
                    .keyboardShortcut(.cancelAction)
                WindowButton(title: "Add", prominence: .primary, action: add)
                    .keyboardShortcut(.defaultAction)
            }
        }
        .padding(22)
        .frame(width: 420)
        .background(DS.Colors.surface1)
        .onAppear {
            subject = hasFolders ? "" : suggestedSubject
            isSubjectFocused = true
        }
    }

    private func add() {
        let trimmed = subject.trimmingCharacters(in: .whitespacesAndNewlines)
        onAdd(trimmed.isEmpty ? (hasFolders ? nil : "General") : StudyLibrary.cleanedSubjectName(trimmed))
    }
}
