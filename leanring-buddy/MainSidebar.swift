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

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 9) {
                ThambiMascot(mood: chat.isAnswering ? .thinking : .idle, size: 24)
                Text("Thambi")
                    .font(DS.font(15, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Spacer()
                Button(action: onSearch) {
                    Image(systemName: "magnifyingglass").font(DS.font(13)).foregroundColor(DS.Colors.textSecondary).frame(width: 26, height: 26).contentShape(Rectangle())
                }
                .buttonStyle(.plain).pointerCursor().help("Search everything (⌘K)").accessibilityLabel("Search everything")
            }
            .padding(.horizontal, 16)
            .padding(.top, 50)
            .padding(.bottom, 18)

            VStack(spacing: 2) {
                SidebarRow(title: "Today", systemImage: "sun.max", isSelected: page == .today) { page = .today }
                SidebarRow(title: "Ask", systemImage: "text.bubble", isSelected: page == .ask) { page = .ask }
                SidebarRow(title: "Library", systemImage: "books.vertical", count: library.materials.filter { $0.kind != .note }.count, isSelected: page == .library) { page = .library }
                SidebarRow(title: "Notes", systemImage: "note.text", count: library.notes.count, isSelected: page == .notes) { page = .notes }
                SidebarRow(title: "Practice", systemImage: "rectangle.on.rectangle.angled", count: practice.dueCards(subject: nil).count, isSelected: page == .practice) { page = .practice }
                SidebarRow(title: "Plan", systemImage: "calendar", isSelected: page == .plan) { page = .plan }
                SidebarRow(title: "Skills", systemImage: "slash.circle", isSelected: page == .skills) { page = .skills }
                SidebarRow(title: "Friends", systemImage: "person.2", count: social.totalUnread, isSelected: page == .friends) { page = .friends }
                SidebarRow(title: "Admin", systemImage: "chart.bar.xaxis", isSelected: page == .admin) { page = .admin }
            }
            .padding(.horizontal, 8)

            HStack {
                Text("Subjects")
                    .font(DS.font(12, .medium))
                    .foregroundColor(DS.Colors.textTertiary)
                Spacer()
                Button(action: onAdd) {
                    Image(systemName: "plus")
                        .font(DS.font(11, .semibold))
                        .foregroundColor(DS.Colors.textSecondary)
                        .frame(width: 22, height: 22)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .pointerCursor()
                .help("Add materials")
                .accessibilityLabel("Add materials")
            }
            .padding(.horizontal, 16)
            .padding(.top, 22)
            .padding(.bottom, 6)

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
            FocusTimerWidget(timer: focusTimer, progress: progress, subject: chat.subjectScope)
                .padding(.horizontal, 12)
                .padding(.top, 10)
            StudyModePicker(chat: chat)
                .padding(.horizontal, 12)
                .padding(.top, 12)
            HStack(spacing: 12) {
                ForEach([ThambiPrivacy.Document.privacy, .terms]) { document in
                    Button(document == .privacy ? "Privacy" : "Terms") {
                        NotificationCenter.default.post(name: .thambiShowLegalDocument, object: document.rawValue)
                    }
                    .buttonStyle(.plain)
                    .font(DS.font(11))
                    .foregroundColor(DS.Colors.textTertiary)
                    .pointerCursor()
                    .accessibilityLabel(document.title)
                }
            }
            .padding(.horizontal, 12)
            .padding(.top, 6)
            .padding(.bottom, 10)
        }
        .background(DS.Colors.surface1)
    }
}

struct SidebarRow: View {
    let title: String
    let systemImage: String
    var count: Int? = nil
    let isSelected: Bool
    /// A subject row changes what Ask searches and what Library shows; a page row changes the page.
    var isScope = false
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 9) {
                Image(systemName: systemImage)
                    .font(DS.font(12, .medium))
                    .foregroundColor(isSelected ? DS.Colors.accentText : DS.Colors.textTertiary)
                    .frame(width: 16)
                Text(title)
                    .font(DS.font(13, isSelected ? .semibold : .regular))
                    .foregroundColor(isSelected ? DS.Colors.textPrimary : DS.Colors.textSecondary)
                    .lineLimit(1)
                Spacer(minLength: 4)
                if let count, count > 0 {
                    Text("\(count)")
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundColor(DS.Colors.textTertiary)
                }
            }
            .padding(.horizontal, 8)
            .frame(height: 30)
            .background(
                RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                    .fill(isSelected ? (isScope ? DS.Colors.surface3 : DS.Colors.accentSubtle) : (isHovered ? DS.Colors.surface2 : Color.clear))
            )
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
                .font(DS.font(12, .medium))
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
                            .frame(height: 26)
                            .background(RoundedRectangle(cornerRadius: 4, style: .continuous).fill(isSelected ? DS.Colors.accentSubtle : Color.clear))
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .pointerCursor()
                    .help(mode.explanation)
                    .accessibilityAddTraits(isSelected ? .isSelected : [])
                }
            }
            .padding(2)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well))
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
            Text(chat.mode.explanation)
                .font(DS.font(11))
                .foregroundColor(DS.Colors.textTertiary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}
