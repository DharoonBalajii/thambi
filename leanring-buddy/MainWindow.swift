//
//  MainWindow.swift
//  leanring-buddy
//
//  The Thambi window: a place to study, beside the menu bar buddy.
//
//  • Ask: typed questions answered from your own materials, with sources you can open.
//  • Library: your subjects and materials (PDFs, Word files, slides, photos of notes, text).
//  • Notes: what you or Thambi wrote down, kept as Markdown files and searchable like the rest.
//  • Study mode (Read, Write, Restricted) sits at the bottom of the sidebar and applies everywhere.
//
//  Console system: graphite surfaces, amber marks what you chose or must act on, cool blue is
//  Thambi. Measured values (pages, passages) are monospaced; nothing else is.
//

import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Window

@MainActor
final class MainWindowController: NSObject, NSWindowDelegate {

    private var window: NSWindow?
    /// Where the student is, or was when the window closed.
    private var lastPage = initialPage
    private var release: Task<Void, Never>?
    private let library = StudyLibraryStore.shared
    private let chat = StudyChatModel()

    /// Asks an open window to turn to the page in `userInfo["page"]`.
    static let turnPageNotification = Notification.Name("ThambiTurnPage")

    /// Without a page the window opens where the student left it.
    func show(_ page: MainWindowPage? = nil) {
        library.loadIfNeeded()
        release?.cancel()
        RevisionStore.shared.isWindowOpen = true
        let isNew = window == nil
        if isNew { window = makeWindow(page: page ?? lastPage) }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        if !isNew, let page { NotificationCenter.default.post(name: Self.turnPageNotification, object: nil, userInfo: ["page": page]) }
    }

    private func makeWindow(page: MainWindowPage) -> NSWindow {
        let newWindow = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 1080, height: 720),
            styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
            backing: .buffered, defer: false
        )
        newWindow.title = "Thambi"
        newWindow.titlebarAppearsTransparent = true
        newWindow.titleVisibility = .hidden
        newWindow.isReleasedWhenClosed = false
        newWindow.minSize = NSSize(width: 820, height: 560)
        newWindow.backgroundColor = NSColor(DS.Colors.chrome)
        newWindow.contentView = NSHostingView(rootView: MainWindowView(library: library, chat: chat, onPage: { [weak self] in self?.lastPage = $0 }, page: page))
        newWindow.setFrameAutosaveName("ThambiMainWindow")
        if newWindow.frame.origin == .zero { newWindow.center() }
        newWindow.delegate = self
        return newWindow
    }

    /// The phone may have something new.
    func windowDidBecomeKey(_ notification: Notification) { PhoneSync.shared.sync(.window) }

    /// Thambi stays in the menu bar for days, so a closed window gives back its memory. A few seconds
    /// later: one that was closed by mistake comes back exactly as it was.
    func windowWillClose(_ notification: Notification) {
        RevisionStore.shared.isWindowOpen = false
        release?.cancel()
        release = Task { [weak self] in
            try? await Task.sleep(for: .seconds(5))
            guard !Task.isCancelled else { return }
            self?.releaseWindow()
        }
    }

    private func releaseWindow() {
        guard let closed = window, !closed.isVisible, !closed.isMiniaturized, closed.sheets.isEmpty else { return }
        // Ask keeps its question in `chat`, and Notes saves its note as its page goes. Anything typed
        // on another page is only in the page, so that window is kept.
        guard lastPage == .ask || lastPage == .notes || !WindowTyping.isIn(closed.contentView) else { return }
        window = nil
        closed.delegate = nil
        // The next window saves its place under the same name, which only one window can have.
        closed.setFrameAutosaveName("")
        closed.contentView = nil
    }

    private static var initialPage: MainWindowPage {
        #if DEBUG
        switch UserDefaults.standard.string(forKey: "ThambiDebugWindowPage") {
        case "library": return .library
        case "notes": return .notes
        case "practice": return .practice
        case "friends": return .friends
        case "admin": return .admin
        case "plan": return .plan
        case "skills": return .skills
        case "ask": return .ask
        case "leaves": return .whatLeaves
        default: return .today
        }
        #else
        return .today
        #endif
    }

    #if DEBUG
    var debugLibrary: StudyLibraryStore { library }
    var debugChat: StudyChatModel { chat }
    /// The window as a picture (AppKit-drawn controls included), for test runs.
    func debugSnapshot(to url: URL) {
        guard let contentView = window?.contentView,
              let rep = contentView.bitmapImageRepForCachingDisplay(in: contentView.bounds) else { return }
        contentView.cacheDisplay(in: contentView.bounds, to: rep)
        try? rep.representation(using: .png, properties: [:])?.write(to: url)
    }
    #endif
}

// MARK: - Root

enum MainWindowPage: Hashable {
    case today, ask, library, notes, practice, plan, skills, friends, admin, whatLeaves

    /// The pages with a number key, at most nine. "What leaves this Mac" is opened from the More
    /// menu, the search (⌘K) and the menu bar panel.
    static let ordered: [MainWindowPage] = [.today, .ask, .library, .notes, .practice, .plan, .skills, .friends, .admin]

    var title: String {
        switch self {
        case .today: return "Today"
        case .ask: return "Ask"
        case .library: return "Library"
        case .notes: return "Notes"
        case .practice: return "Practice"
        case .plan: return "Plan"
        case .skills: return "Skills"
        case .friends: return "Friends"
        case .admin: return "Usage"
        case .whatLeaves: return "What leaves this Mac"
        }
    }

    var icon: String {
        switch self {
        case .today: return "sun.max"
        case .ask: return "text.bubble"
        case .library: return "books.vertical"
        case .notes: return "note.text"
        case .practice: return "rectangle.on.rectangle.angled"
        case .plan: return "calendar"
        case .skills: return "slash.circle"
        case .friends: return "person.2"
        case .admin: return "chart.bar"
        case .whatLeaves: return "hand.raised"
        }
    }
}

struct MainWindowView: View {
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel
    /// Told which page is open, now and each time it changes.
    var onPage: (MainWindowPage) -> Void = { _ in }
    @ObservedObject private var practice = StudyPracticeStore.shared
    @ObservedObject private var planner = StudyPlanStore.shared
    @ObservedObject private var insights = StudyInsightsStore.shared
    @ObservedObject private var skills = StudySkillStore.shared
    @ObservedObject private var social = StudySocialStore.shared
    @ObservedObject private var progress = StudyProgressStore.shared
    /// Not watched here: only its row in the sidebar changes with it.
    private let focusTimer = StudyFocusTimer.shared
    @ObservedObject private var privateMode = PrivateModeControl.shared

    @State var page: MainWindowPage = .today
    @State private var pendingAdd: [URL]?
    @State private var needsConsent = !ThambiPrivacy.hasAcceptedCurrentVersion
    @State private var legalDocument: ThambiPrivacy.Document?
    @State private var showsPalette = false
    @State private var paletteSource: StudySource?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing: 0) {
            MainSidebar(library: library, chat: chat, practice: practice, social: social, progress: progress, focusTimer: focusTimer, page: $page, onSearch: openPalette, onAdd: chooseFilesToAdd)
                .frame(width: DS.Layout.sidebarWidth)
            // The page is a sheet inset from the window, so the sidebar and chrome read as one frame
            // around it.
            let sheet = RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous)
            VStack(spacing: 0) {
                VStack(spacing: 0) {
                    ZStack {
                        pageView
                            .id(page)
                            .transition(reduceMotion ? .opacity : .asymmetric(insertion: .opacity.combined(with: .offset(y: DS.Motion.rise)), removal: .opacity))
                    }
                    .animation(DS.Motion.choose(DS.Motion.page, reduceMotion: reduceMotion), value: page)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    SaveProblemLine()
                }
                .background(DS.Colors.background)
                .clipShape(sheet)
                .overlay(sheet.strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
                .shadow(color: .black.opacity(0.05), radius: 2, y: 1)
                .padding([.top, .trailing, .bottom], DS.Layout.sheetInset)
                StudyExtrasBar(library: library, page: $page)
            }
        }
        .followsScreenEye()
        .background(DSMaterial(material: .sidebar))
        .background(DS.Colors.chrome)
        .background(pageShortcuts)
        .overlay(alignment: .top) {
            if showsPalette {
                ZStack(alignment: .top) {
                    Color.black.opacity(0.35).contentShape(Rectangle()).onTapGesture { showsPalette = false }.accessibilityHidden(true)
                    CommandPalette(items: paletteItems, findPassages: palettePassages) { showsPalette = false }
                        .padding(.top, 96)
                }
            }
        }
        .overlay(alignment: .bottom) {
            // Private mode can end anywhere (Friends, the panel), so it is said on whatever page is open.
            if let notice = privateMode.notice, page != .whatLeaves {
                PrivateModeNoticeBar(text: notice) { page = .whatLeaves } onClose: { privateMode.notice = nil }
                    .padding(.leading, DS.Layout.sidebarWidth)
                    .padding(24)
            }
        }
        .onChange(of: page, initial: true) { _, page in onPage(page) }
        .onChange(of: privateMode.notice, initial: true) { _, notice in
            if let notice { AccessibilityNotification.Announcement(notice).post() }
        }
        .ignoresSafeArea(.container, edges: .top)
        .onReceive(NotificationCenter.default.publisher(for: MainWindowController.turnPageNotification)) { note in
            if let target = note.userInfo?["page"] as? MainWindowPage { page = target }
        }
        .sheet(item: $paletteSource) { source in SourcePageSheet(source: source, library: library) { paletteSource = nil } }
        .onAppear { practice.loadIfNeeded(); skills.loadIfNeeded() }
        .sheet(isPresented: $needsConsent) { ConsentSheet { needsConsent = false } }
        .sheet(item: $legalDocument) { document in LegalDocumentSheet(document: document) { legalDocument = nil } }
        .onReceive(NotificationCenter.default.publisher(for: .thambiShowLegalDocument)) { note in
            legalDocument = (note.object as? String).flatMap(ThambiPrivacy.Document.init(rawValue:))
        }
        .onDrop(of: [.fileURL], isTargeted: nil) { providers in
            loadDroppedURLs(providers)
            return true
        }
        #if DEBUG
        .task {
            if UserDefaults.standard.bool(forKey: "ThambiDebugPalette") { try? await Task.sleep(nanoseconds: 2_000_000_000); openPalette() }
        }
        #endif
        .sheet(isPresented: Binding(get: { pendingAdd != nil }, set: { if !$0 { pendingAdd = nil } })) {
            AddMaterialsSheet(
                urls: pendingAdd ?? [],
                subjects: library.subjects.filter { $0 != StudyLibraryStore.notesSubject },
                suggestedSubject: chat.subjectScope ?? library.subjects.first(where: { $0 != StudyLibraryStore.notesSubject }) ?? "",
                onAdd: { subject in
                    library.add(pendingAdd ?? [], subject: subject)
                    pendingAdd = nil
                    page = .library
                },
                onCancel: { pendingAdd = nil }
            )
        }
    }

    @ViewBuilder
    private var pageView: some View {
        switch page {
        case .today: TodayPage(library: library, chat: chat, practice: practice, planner: planner, insights: insights, progress: progress, social: social, page: $page, onAdd: chooseFilesToAdd)
        case .ask: AskPage(library: library, chat: chat, onAdd: chooseFilesToAdd)
        case .library: LibraryPage(library: library, chat: chat, onAdd: chooseFilesToAdd) { pendingAdd = $0 }
        case .notes: NotesPage(library: library, chat: chat)
        case .practice: PracticePage(practice: practice, library: library, chat: chat, progress: progress)
        case .plan: PlanPage(planner: planner, library: library, chat: chat)
        case .skills: SkillsPage(store: skills, library: library, chat: chat, page: $page)
        case .friends: FriendsPage(social: social, library: library, practice: practice)
        case .admin: AdminPage(library: library, chat: chat)
        case .whatLeaves: WhatLeavesPage(social: social, page: $page)
        }
    }

    /// Command-1 onwards switches pages, in sidebar order.
    private var pageShortcuts: some View {
        ZStack {
            ForEach(Array(MainWindowPage.ordered.enumerated()), id: \.offset) { index, target in
                Button("") { page = target }
                    .keyboardShortcut(KeyEquivalent(Character("\(index + 1)")), modifiers: .command)
            }
            Button("") { if showsPalette { showsPalette = false } else { openPalette() } }
                .keyboardShortcut("k", modifiers: .command)
            Button("") { page = .ask; if !chat.messages.isEmpty { chat.clear() } }
                .keyboardShortcut("n", modifiers: .command)
        }
        .opacity(0)
        .accessibilityHidden(true)
    }

    // MARK: ⌘K

    private func openPalette() {
        StudyConversationStore.shared.loadIfNeeded()
        insights.loadIfNeeded()
        showsPalette = true
    }

    private var paletteItems: [PaletteItem] {
        var items: [PaletteItem] = []
        func add(_ group: PaletteItem.Group, _ icon: String, _ title: String, _ detail: String = "", keywords: String = "", id: String? = nil, _ run: @escaping () -> Void) {
            items.append(PaletteItem(id: id ?? "\(group.rawValue)-\(title)-\(items.count)", group: group, icon: icon, title: title, detail: detail, keywords: keywords, run: run))
        }
        for (index, entry) in MainWindowPage.ordered.enumerated() { add(.actions, entry.icon, entry.title, "⌘\(index + 1)", id: "page-\(index)") { page = entry } }
        add(.actions, MainWindowPage.whatLeaves.icon, MainWindowPage.whatLeaves.title, keywords: "privacy private mode network sent") { page = .whatLeaves }
        add(.actions, "plus", "Add materials", keywords: "import upload file pdf") { chooseFilesToAdd() }
        add(.actions, "square.and.pencil", "New conversation", keywords: "chat clear ask") { chat.clear(); page = .ask }
        add(.actions, "rectangle.on.rectangle.angled", "Review cards", keywords: "flashcards due") { practice.wantsReview = true; page = .practice }
        add(.actions, "questionmark.bubble", "Start a quiz", keywords: "test practice") { practice.startQuiz(subject: chat.subjectScope); page = .practice }
        add(.actions, "person.wave.2", "Explain a topic back", keywords: "teach") { insights.startTeachBack(topic: "", subject: chat.subjectScope); page = .practice }
        add(.actions, "timer", "Focus for 25 minutes", keywords: "pomodoro timer") { focusTimer.start(minutes: 25, subject: chat.subjectScope) }
        for subject in library.subjects where subject != StudyLibraryStore.notesSubject { add(.actions, "folder", "Ask in \(subject)", keywords: subject) { chat.subjectScope = subject; page = .ask } }
        for model in ThambiDrawing.modelCatalogue {
            add(.actions, "cube", model.title, "3D model", keywords: "3d model \(model.id)", id: "model-\(model.id)") {
                NotificationCenter.default.post(name: StudySocialStore.showDrawingNotification, object: nil, userInfo: ["source": StudySocial.modelDrawingSource(model.id)])
            }
        }
        add(.actions, "cube", "Open a 3D model file", keywords: "usdz obj stl ply import") { openModelFile() }
        for skill in skills.skills {
            add(.actions, "slash.circle", skill.name, "Skill", keywords: "skill prompt", id: skill.id.uuidString) {
                chat.suggestedQuestion = skill.needsTopic ? "/\(skill.name) " : skill.filled(topic: nil, subject: chat.subjectScope)
                page = .ask
            }
        }
        for material in library.materials {
            if material.kind == .note {
                add(.notes, "note.text", material.title) { library.noteToOpen = material.id; page = .notes }
            } else {
                add(.materials, "doc.text", material.title, material.subject) { library.openOriginal(material) }
            }
        }
        for conversation in StudyConversationStore.shared.conversations {
            add(.conversations, "bubble.left.and.bubble.right", conversation.title, conversation.subject ?? "", id: conversation.id.uuidString) { chat.open(conversation); page = .ask }
        }
        for card in practice.cards { add(.cards, "rectangle.on.rectangle", card.front, card.back, id: card.id.uuidString) { chat.subjectScope = card.subject; page = .practice } }
        return items
    }

    private func palettePassages(_ query: String) async -> [PaletteItem] {
        let found = await library.sources(for: query, limit: 5)
        // Looser than for an answer: showing a passage is free.
        let words = query.lowercased().split(separator: " ").map(String.init)
        let shown = found.sources.filter { source in found.isRelevant ? source.score > 0.3 : words.allSatisfy { source.text.lowercased().contains($0) } }
        return shown.map { source in
            PaletteItem(id: "passage-\(source.number)-\(source.materialID)", group: .passages, icon: "text.quote", title: StudyPalette.snippet(query, in: source.text), detail: source.placeLabel) {
                guard let material = library.materials.first(where: { $0.id == source.materialID }) else { return }
                switch material.kind {
                case .pdf, .image: paletteSource = source
                case .note: library.noteToOpen = material.id; page = .notes
                default: library.openOriginal(material)
                }
            }
        }
    }

    private func openModelFile() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = ThambiModels.fileExtensions.compactMap { UTType(filenameExtension: $0) }
        panel.message = "Choose a 3D model: USDZ, OBJ, STL or PLY, up to 80 MB."
        guard panel.runModal() == .OK, let url = panel.url else { return }
        NotificationCenter.default.post(name: StudySocialStore.showDrawingNotification, object: nil, userInfo: ["file": url])
    }

    private func chooseFilesToAdd() {
        let openPanel = NSOpenPanel()
        openPanel.allowsMultipleSelection = true
        openPanel.canChooseDirectories = true
        openPanel.canChooseFiles = true
        openPanel.prompt = "Add"
        openPanel.message = "Choose notes, PDFs, Word files, slides or photos of notes. A folder adds everything in it."
        guard openPanel.runModal() == .OK, !openPanel.urls.isEmpty else { return }
        pendingAdd = openPanel.urls
    }

    private func loadDroppedURLs(_ providers: [NSItemProvider]) {
        var collected: [URL] = []
        let group = DispatchGroup()
        for provider in providers {
            group.enter()
            _ = provider.loadObject(ofClass: URL.self) { url, _ in
                if let url { DispatchQueue.main.async { collected.append(url) } }
                group.leave()
            }
        }
        group.notify(queue: .main) {
            DispatchQueue.main.async { if !collected.isEmpty { pendingAdd = collected } }
        }
    }
}
