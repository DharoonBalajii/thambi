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
    /// Only handed to the focus row, which watches it itself.
    let focusTimer: StudyFocusTimer
    @Binding var page: MainWindowPage
    let onSearch: () -> Void
    let onAdd: () -> Void
    @Namespace private var pageSelection
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var selection: Namespace.ID? { reduceMotion ? nil : pageSelection }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                ThambiMascot(mood: chat.isAnswering ? .thinking : .idle, size: 20)
                Text("Thambi")
                    .font(DS.font(13, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                Spacer()
                Button(action: { chat.clear(); page = .ask }) {
                    Image(systemName: "square.and.pencil")
                        .font(DS.font(13))
                        .foregroundColor(DS.Colors.textSecondary)
                        .frame(width: 26, height: 26)
                        .contentShape(Rectangle())
                }
                .buttonStyle(SidebarIconButtonStyle())
                .pointerCursor()
                .help("New question (⌘N)")
                .accessibilityLabel("New question")
            }
            .padding(.leading, 16)
            .padding(.trailing, 10)
            .padding(.top, 42)
            .padding(.bottom, 10)

            // Search reads as a field, the way Mac sidebars put it, and opens the palette.
            Button(action: onSearch) {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
                    Text("Search").font(DS.Text.body).foregroundColor(DS.Colors.textTertiary)
                    Spacer(minLength: 4)
                    Text("⌘K").font(DS.font(11)).foregroundColor(DS.Colors.textTertiary)
                }
                .padding(.horizontal, 8)
                .frame(height: 28)
                .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.textPrimary.opacity(0.05)))
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain).pointerCursor().help("Search everything (⌘K)").accessibilityLabel("Search everything")
            .padding(.horizontal, 10)
            .padding(.bottom, 12)

            ScrollView(showsIndicators: false) {
                VStack(alignment: .leading, spacing: 1) {
                    row(.today)
                    row(.ask)
                    row(.library, count: library.materials.filter { $0.kind != .note }.count)
                    row(.notes, count: library.notes.count)

                    SidebarSectionTitle(title: "Study")
                    row(.practice, count: practice.dueCards(subject: nil).count, countIsAttention: true)
                    row(.plan)
                    row(.skills)
                    row(.friends, count: social.totalUnread, countIsAttention: true)

                    HStack(spacing: 0) {
                        SidebarSectionTitle(title: "Subjects")
                        Spacer()
                        Button(action: onAdd) {
                            Image(systemName: "plus")
                                .font(DS.font(11, .semibold))
                                .foregroundColor(DS.Colors.textTertiary)
                                .frame(width: 22, height: 22)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(SidebarIconButtonStyle())
                        .pointerCursor()
                        .help("Add materials")
                        .accessibilityLabel("Add materials")
                        .padding(.top, 14)
                        .padding(.trailing, 2)
                    }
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
                            ConceptMapMenu(subject: subject)
                        }
                        .help(library.isKeptInMemory(subject) ? "\(subject) is kept in memory" : subject)
                    }
                }
                .padding(.horizontal, 8)
                .padding(.bottom, 12)
                .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: page)
            }

            VStack(alignment: .leading, spacing: 8) {
                SidebarFocusRow(timer: focusTimer, progress: progress, subject: chat.subjectScope)
                StudyModePicker(chat: chat)
                    .padding(.vertical, 2)
                SidebarFooterMenu(page: $page)
            }
            .padding(.horizontal, 8)
            .padding(.top, 10)
            .padding(.bottom, 10)
        }
    }

    private func row(_ target: MainWindowPage, count: Int? = nil, countIsAttention: Bool = false) -> some View {
        SidebarRow(title: target.title, systemImage: target.icon, count: count, countIsAttention: countIsAttention,
                   selectionSpace: selection, isSelected: page == target) { page = target }
    }
}

/// A small grey heading over a group of sidebar rows.
struct SidebarSectionTitle: View {
    let title: String

    var body: some View {
        Text(title)
            .font(DS.font(11, .medium))
            .foregroundColor(DS.Colors.textTertiary)
            .padding(.leading, 8)
            .padding(.top, 16)
            .padding(.bottom, 4)
            .accessibilityAddTraits(.isHeader)
    }
}

/// Icon buttons in the sidebar: no chrome until the pointer is on them.
struct SidebarIconButtonStyle: ButtonStyle {
    @State private var isHovered = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                .fill(DS.Colors.textPrimary.opacity(configuration.isPressed ? 0.1 : (isHovered ? 0.06 : 0))))
            .onHover { isHovered = $0 }
            .animation(.easeOut(duration: DS.Animation.fast), value: isHovered)
    }
}

/// Focus timer in one row: a menu of lengths at rest, the time left and a thin bar while running.
struct SidebarFocusRow: View {
    @ObservedObject var timer: StudyFocusTimer
    @ObservedObject var progress: StudyProgressStore
    let subject: String?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        Group {
            if timer.isRunning {
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 8) {
                        Image(systemName: "timer").font(DS.font(12)).foregroundColor(DS.Colors.cool)
                        FocusClock(timer: timer) { now in
                            Text(StudyTimerRules.clockLabel(seconds: timer.remainingSeconds(at: now)))
                                .font(DS.mono(13, .medium))
                                .foregroundColor(DS.Colors.textPrimary)
                                .contentTransition(.numericText(countsDown: true))
                        }
                        if let subject = timer.subject {
                            Text(subject).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).lineLimit(1)
                        }
                        Spacer(minLength: 4)
                        Button("Stop") { timer.stop() }
                            .buttonStyle(.plain)
                            .font(DS.font(12, .medium))
                            .foregroundColor(DS.Colors.textSecondary)
                            .pointerCursor()
                    }
                    FocusClock(timer: timer) { now in
                        GeometryReader { proxy in
                            ZStack(alignment: .leading) {
                                Capsule().fill(DS.Colors.textPrimary.opacity(0.08))
                                Capsule().fill(DS.Colors.cool).frame(width: proxy.size.width * timer.progress(at: now))
                            }
                        }
                        .frame(height: 3)
                        .accessibilityLabel("Focus session, \((timer.remainingSeconds(at: now) + 59) / 60) minutes left")
                    }
                }
                .padding(.horizontal, 8)
                .transition(.opacity)
            } else {
                Menu {
                    ForEach(StudyTimerRules.focusChoices, id: \.self) { minutes in
                        Button("\(minutes) minutes") { timer.start(minutes: minutes, subject: subject) }
                    }
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "timer").font(DS.font(12)).foregroundColor(DS.Colors.textSecondary).frame(width: 18)
                        Text(timer.lastFinishedMinutes.map { "\($0) \($0 == 1 ? "minute" : "minutes") done" } ?? "Focus")
                            .font(DS.font(13))
                            .foregroundColor(timer.lastFinishedMinutes == nil ? DS.Colors.textPrimary : DS.Colors.success)
                        Spacer(minLength: 4)
                        if progress.minutesToday > 0 {
                            Text(StudyTimerRules.durationLabel(minutes: progress.minutesToday))
                                .font(DS.font(12))
                                .foregroundColor(DS.Colors.textTertiary)
                                .help("Focus today")
                        }
                    }
                    .frame(height: DS.Layout.rowHeight)
                    .contentShape(Rectangle())
                }
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 8)
                .modifier(SidebarHover())
                .pointerCursor()
                .help("Start a focus session\(subject.map { " on \($0)" } ?? "")")
                .accessibilityLabel("Focus timer")
                .transition(.opacity)
            }
        }
        .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: timer.isRunning)
    }
}

/// The hover and selected fill of a sidebar row, for rows that are menus.
struct SidebarHover: ViewModifier {
    var isSelected = false
    @State private var isHovered = false

    func body(content: Content) -> some View {
        content
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                .fill(DS.Colors.textPrimary.opacity(isSelected ? 0.08 : (isHovered ? 0.04 : 0))))
            .onHover { isHovered = $0 }
            .animation(.easeOut(duration: DS.Animation.fast), value: isHovered)
    }
}

/// Usage, what leaves this Mac, the data folder and the legal pages, kept out of the way in one menu.
struct SidebarFooterMenu: View {
    @Binding var page: MainWindowPage

    /// The page that is open, when it is one of this menu's.
    private var openPage: MainWindowPage? { page == .admin || page == .whatLeaves ? page : nil }

    var body: some View {
        Menu {
            Button("Usage on this Mac") { page = .admin }
            Button(MainWindowPage.whatLeaves.title) { page = .whatLeaves }
            Button("Show data folder") { NSWorkspace.shared.activateFileViewerSelecting([StudyLibraryStore.baseDirectory]) }
            Divider()
            ForEach([ThambiPrivacy.Document.privacy, .terms]) { document in
                Button(document.title) { NotificationCenter.default.post(name: .thambiShowLegalDocument, object: document.rawValue) }
            }
        } label: {
            HStack(spacing: 8) {
                Image(systemName: "ellipsis.circle").font(DS.font(12)).foregroundColor(DS.Colors.textSecondary).frame(width: 18)
                Text(openPage?.title ?? "More")
                    .font(DS.font(13, openPage == nil ? .regular : .medium))
                    .foregroundColor(DS.Colors.textPrimary)
                Spacer()
            }
            .frame(height: DS.Layout.rowHeight)
            .contentShape(Rectangle())
        }
        .menuStyle(.borderlessButton)
        .menuIndicator(.hidden)
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 8)
        .modifier(SidebarHover(isSelected: openPage != nil))
        .pointerCursor()
        .accessibilityLabel("More: usage, what leaves this Mac, data folder, privacy and terms")
    }
}

struct SidebarRow: View {
    let title: String
    let systemImage: String
    var count: Int? = nil
    /// Due cards and unread messages want the student: their count is amber.
    var countIsAttention = false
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
                    .foregroundColor(isSelected ? DS.Colors.textPrimary : DS.Colors.textSecondary)
                    .frame(width: 18)
                Text(title)
                    .font(DS.font(13, isSelected ? .medium : .regular))
                    .foregroundColor(DS.Colors.textPrimary)
                    .lineLimit(1)
                Spacer(minLength: 4)
                if let count, count > 0 {
                    Text("\(count)")
                        .font(DS.font(12, countIsAttention ? .semibold : .regular))
                        .monospacedDigit()
                        .foregroundColor(countIsAttention ? DS.Colors.accentText : DS.Colors.textTertiary)
                        .contentTransition(.numericText())
                }
            }
            .padding(.horizontal, 8)
            .frame(height: DS.Layout.rowHeight)
            .background {
                let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                ZStack {
                    shape.fill(DS.Colors.textPrimary.opacity(isHovered && !isSelected ? 0.04 : 0))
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
        .animation(.easeOut(duration: DS.Animation.fast), value: isHovered)
        .pointerCursor()
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(isScope ? "Subject, \(title)" : title)
        .accessibilityValue((count ?? 0) > 0 ? "\(count ?? 0)" : "")
        .accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
        .accessibilityAction(.default, action)
    }
}

/// Read, Write, Restricted. The thumb slides to the current one; what each means is in its tooltip.
struct StudyModePicker: View {
    @ObservedObject var chat: StudyChatModel
    @Namespace private var thumb
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing: 2) {
            ForEach(StudyMode.allCases, id: \.self) { mode in
                let isSelected = chat.mode == mode
                Button(action: { chat.setMode(mode) }) {
                    Text(mode.title)
                        .font(DS.font(12, isSelected ? .medium : .regular))
                        .lineLimit(1)
                        .minimumScaleFactor(0.85)
                        .foregroundColor(isSelected ? DS.Colors.textPrimary : DS.Colors.textSecondary)
                        .frame(maxWidth: .infinity)
                        .frame(height: 24)
                        .background {
                            if isSelected {
                                RoundedRectangle(cornerRadius: 5, style: .continuous)
                                    .fill(DS.Colors.controlThumb)
                                    .shadow(color: .black.opacity(0.1), radius: 1, y: 0.5)
                                    .matchedGeometryEffect(id: "mode-thumb", in: thumb)
                            }
                        }
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .pointerCursor()
                .help(mode.explanation)
                .accessibilityLabel("Study mode, \(mode.title)")
                .accessibilityHint(mode.explanation)
                .accessibilityAddTraits(isSelected ? .isSelected : [])
            }
        }
        .padding(2)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small + 1, style: .continuous).fill(DS.Colors.textPrimary.opacity(0.06)))
        .animation(DS.Motion.choose(DS.Motion.snappy, reduceMotion: reduceMotion), value: chat.mode)
    }
}
