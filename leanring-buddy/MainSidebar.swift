//
//  MainSidebar.swift
//  leanring-buddy
//
//  The main window's sidebar: pages, study mode, and the rows in it.
//

import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Sidebar

struct MainSidebar: View {
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel
    @ObservedObject var practice: StudyPracticeStore
    @ObservedObject var social: StudySocialStore
    @ObservedObject var progress: StudyProgressStore
    @ObservedObject var focusTimer: StudyFocusTimer
    @Binding var page: MainWindowPage
    let onSearch: () -> Void
    let onAdd: () -> Void
    @Namespace private var pageSelection
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                ThambiMascot(mood: chat.isAnswering ? .thinking : .idle, size: 22)
                Text("Thambi")
                    .font(DS.font(14, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Spacer()
            }
            .padding(.horizontal, 18)
            .padding(.top, 44)
            .padding(.bottom, 12)

            // Search reads as a field, the way Mac sidebars put it, and opens the palette.
            Button(action: onSearch) {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
                    Text("Search").font(DS.Text.body).foregroundColor(DS.Colors.textTertiary)
                    Spacer(minLength: 4)
                    Text("⌘K").font(DS.mono(11)).foregroundColor(DS.Colors.textTertiary)
                }
                .padding(.horizontal, 8)
                .frame(height: 26)
                .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.textPrimary.opacity(0.05)))
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain).pointerCursor().help("Search everything (⌘K)").accessibilityLabel("Search everything")
            .padding(.horizontal, 12)
            .padding(.bottom, 14)

            VStack(spacing: 2) {
                SidebarRow(title: "Today", systemImage: "sun.max", selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .today) { page = .today }
                SidebarRow(title: "Ask", systemImage: "text.bubble", selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .ask) { page = .ask }
                SidebarRow(title: "Library", systemImage: "books.vertical", count: library.materials.filter { $0.kind != .note }.count, selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .library) { page = .library }
                SidebarRow(title: "Notes", systemImage: "note.text", count: library.notes.count, selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .notes) { page = .notes }
                SidebarRow(title: "Practice", systemImage: "rectangle.on.rectangle.angled", count: practice.dueCards(subject: nil).count, selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .practice) { page = .practice }
                SidebarRow(title: "Plan", systemImage: "calendar", selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .plan) { page = .plan }
                SidebarRow(title: "Skills", systemImage: "slash.circle", selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .skills) { page = .skills }
                SidebarRow(title: "Friends", systemImage: "person.2", count: social.totalUnread, selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .friends) { page = .friends }
                SidebarRow(title: "Admin", systemImage: "chart.bar.xaxis", selectionSpace: reduceMotion ? nil : pageSelection, isSelected: page == .admin) { page = .admin }
            }
            .padding(.horizontal, 8)
            .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: page)

            HStack {
                Text("Subjects")
                    .font(DS.Text.label)
                    .foregroundColor(DS.Colors.textTertiary)
                Spacer()
                Button(action: onAdd) {
                    Image(systemName: "plus")
                        .font(DS.font(11, .semibold))
                        .foregroundColor(DS.Colors.textTertiary)
                        .frame(width: 22, height: 22)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .pointerCursor()
                .help("Add materials")
                .accessibilityLabel("Add materials")
            }
            .padding(.leading, 18)
            .padding(.trailing, 12)
            .padding(.top, 20)
            .padding(.bottom, 4)

            ScrollView {
                VStack(spacing: 2) {
                    SidebarRow(title: "All subjects", systemImage: "square.stack", isSelected: chat.subjectScope == nil, isScope: true) {
                        chat.subjectScope = nil
                    }
                    ForEach(library.subjects, id: \.self) { subject in
                        SidebarRow(
                            title: subject,
                            systemImage: library.isKeptInMemory(subject) ? "memorychip" : (subject == StudyLibraryStore.notesSubject ? "note.text" : "folder"),
                            count: library.materials.filter { $0.subject == subject }.count,
                            isSelected: chat.subjectScope == subject, isScope: true
                        ) {
                            chat.subjectScope = subject
                        }
                        .contextMenu {
                            Toggle("Keep in memory", isOn: Binding(
                                get: { library.isKeptInMemory(subject) },
                                set: { library.setKeptInMemory(subject, $0) }
                            ))
                        }
                        .help(library.isKeptInMemory(subject) ? "\(subject) is kept in memory" : subject)
                    }
                }
                .padding(.horizontal, 8)
            }

            Spacer(minLength: 0)
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            FocusTimerWidget(timer: focusTimer, progress: progress, subject: chat.subjectScope)
                .padding(.horizontal, 12)
                .padding(.top, 12)
            StudyModePicker(chat: chat)
                .padding(.horizontal, 12)
                .padding(.top, 14)
            HStack(spacing: 12) {
                ForEach([ThambiPrivacy.Document.privacy, .terms]) { document in
                    Button(document == .privacy ? "Privacy" : "Terms") {
                        NotificationCenter.default.post(name: .thambiShowLegalDocument, object: document.rawValue)
                    }
                    .buttonStyle(.plain)
                    .font(DS.Text.caption)
                    .foregroundColor(DS.Colors.textTertiary)
                    .pointerCursor()
                    .accessibilityLabel(document.title)
                }
            }
            .padding(.horizontal, 12)
            .padding(.top, 10)
            .padding(.bottom, 12)
        }
        .background(DSMaterial(material: .sidebar))
    }
}

struct SidebarRow: View {
    let title: String
    let systemImage: String
    var count: Int? = nil
    /// Page rows share one highlight that slides to the chosen row.
    var selectionSpace: Namespace.ID? = nil
    let isSelected: Bool
    /// A subject row changes what Ask searches and what Library shows; a page row changes the page.
    var isScope = false
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Image(systemName: systemImage)
                    .font(DS.font(13, .regular))
                    .foregroundColor(isSelected ? DS.Colors.accentText : DS.Colors.textSecondary)
                    .frame(width: 18)
                Text(title)
                    .font(DS.font(13, isSelected ? .medium : .regular))
                    .foregroundColor(DS.Colors.textPrimary)
                    .lineLimit(1)
                Spacer(minLength: 4)
                if let count, count > 0 {
                    Text("\(count)")
                        .font(DS.mono(11))
                        .foregroundColor(DS.Colors.textTertiary)
                }
            }
            .padding(.horizontal, 8)
            .frame(height: DS.Layout.rowHeight)
            .background {
                let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                ZStack {
                    if isHovered && !isSelected { shape.fill(DS.Colors.textPrimary.opacity(0.04)) }
                    if isSelected {
                        if let selectionSpace {
                            shape.fill(DS.Colors.textPrimary.opacity(0.08)).matchedGeometryEffect(id: "page-selection", in: selectionSpace)
                        } else {
                            shape.fill(DS.Colors.textPrimary.opacity(0.08))
                        }
                    }
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
        .pointerCursor()
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(isScope ? "Subject, \(title)" : title)
        .accessibilityValue((count ?? 0) > 0 ? "\(count ?? 0)" : "")
        .accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
        .accessibilityAction(.default, action)
    }
}

/// Read, Write, Restricted. The current one is amber: it is the student's choice.
struct StudyModePicker: View {
    @ObservedObject var chat: StudyChatModel

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Study mode")
                .font(DS.Text.label)
                .foregroundColor(DS.Colors.textTertiary)
            HStack(spacing: 2) {
                ForEach(StudyMode.allCases, id: \.self) { mode in
                    let isSelected = chat.mode == mode
                    Button(action: { chat.setMode(mode) }) {
                        Text(mode.title)
                            .font(DS.font(12, isSelected ? .semibold : .regular))
                            .lineLimit(1)
                            .minimumScaleFactor(0.85)
                            .foregroundColor(isSelected ? DS.Colors.accentText : DS.Colors.textSecondary)
                            .frame(maxWidth: .infinity)
                            .frame(height: 24)
                            .background(RoundedRectangle(cornerRadius: 5, style: .continuous).fill(isSelected ? DS.Colors.controlThumb : Color.clear).shadow(color: .black.opacity(isSelected ? 0.08 : 0), radius: 1, y: 0.5))
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .pointerCursor()
                    .help(mode.explanation)
                    .accessibilityAddTraits(isSelected ? .isSelected : [])
                }
            }
            .padding(2)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small + 1, style: .continuous).fill(DS.Colors.textPrimary.opacity(0.06)))
            Text(chat.mode.explanation)
                .font(DS.Text.caption)
                .foregroundColor(DS.Colors.textTertiary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}
