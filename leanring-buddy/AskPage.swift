//
//  AskPage.swift
//  leanring-buddy
//
//  The Ask page: the conversation, the question box, answers and their sources.
//

import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Ask

struct AskPage: View {
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel
    let onAdd: () -> Void

    @ObservedObject private var conversations = StudyConversationStore.shared
    @ObservedObject private var skills = StudySkillStore.shared
    @ObservedObject private var localAnswers = LocalAnswers.shared
    @ObservedObject private var network = ThambiNetwork.shared
    @State private var showsHistory = false
    @State private var question = ""
    @FocusState private var isComposerFocused: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var scopeLabel: String { chat.subjectScope ?? "All subjects" }

    var body: some View {
        VStack(spacing: 0) {
            PageHeader(title: "Ask", subtitle: subtitle) {
                WindowButton(title: "History", systemImage: "clock.arrow.circlepath") { showsHistory = true }
                    .popover(isPresented: $showsHistory, arrowEdge: .bottom) {
                        ConversationList(store: conversations, currentID: chat.conversationID) { conversation in
                            showsHistory = false
                            chat.open(conversation)
                        }
                    }
                if !chat.messages.isEmpty {
                    WindowButton(title: "New conversation", action: chat.clear)
                }
            }

            if let notice = conversations.notice { keptNotice(notice) }

            if chat.messages.isEmpty {
                askEmptyState
            } else {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 22) {
                            ForEach(chat.messages) { message in
                                ChatMessageView(message: message, mayWrite: chat.mode.mayWrite, hasMaterials: !library.materials.isEmpty,
                                                isRepeatable: message.id == chat.messages.last?.id && !chat.isAnswering,
                                                answerFormat: chat.answerFormat, chat: chat, library: library)
                                    .equatable()
                                    .id(message.id)
                                    .transition(reduceMotion ? .opacity : .opacity.combined(with: .offset(y: DS.Motion.rise)))
                            }
                        }
                        .animation(DS.Motion.choose(DS.Motion.reveal, reduceMotion: reduceMotion), value: chat.messages.count)
                        // A past conversation opening is a new list, drawn at once rather than row by row.
                        .id(chat.conversationID)
                        .frame(maxWidth: 760, alignment: .leading)
                        .padding(.horizontal, DS.Layout.pageGutter)
                        .padding(.top, 24)
                        .padding(.bottom, 12)
                        .frame(maxWidth: .infinity)
                    }
                    .onChange(of: chat.messages.last?.text) { _ in
                        if let lastID = chat.messages.last?.id { proxy.scrollTo(lastID, anchor: .bottom) }
                    }
                }
            }

            composer
                .frame(maxWidth: 760)
                .padding(.horizontal, DS.Layout.pageGutter)
                .padding(.bottom, 20)
                .padding(.top, 8)
                .frame(maxWidth: .infinity)
        }
        .onAppear {
            isComposerFocused = true
            conversations.loadIfNeeded()
            if ThambiFeatures.answersOnThisMac { Task { await localAnswers.refresh() } }
            // A skill that was just picked goes before what was left here.
            if chat.suggestedQuestion == nil { question = chat.draft }
            takeSuggestion()
        }
        .onChange(of: question) { chat.draft = question }
        .onChange(of: chat.suggestedQuestion) { takeSuggestion() }
        .onChange(of: chat.isAnswering) { _, isAnswering in
            // The answer appears word by word, so VoiceOver is told once when it is whole.
            if !isAnswering, let last = chat.messages.last, last.role == .thambi, last.errorText == nil { AccessibilityNotification.Announcement("Answer ready").post() }
        }
    }

    private var subtitle: String {
        let materialCount = library.materials.filter { chat.subjectScope == nil || $0.subject == chat.subjectScope }.count
        if materialCount == 0 { return "Searching \(scopeLabel.lowercased() == "all subjects" ? "your library" : scopeLabel): nothing added yet" }
        return "Searching \(scopeLabel): \(materialCount) \(materialCount == 1 ? "material" : "materials")"
    }

    private var askEmptyState: some View {
        VStack(spacing: 10) {
            Spacer()
            ThambiMascot(mood: .idle, size: 36)
                .padding(.bottom, 6)
            Text(library.materials.isEmpty ? "Add what you study, then ask" : "What are you studying?")
                .font(DS.font(22, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
            Text(library.materials.isEmpty
                 ? "Answers come from your own notes and books, with the page each one is from."
                 : "Answers come from \(scopeLabel == "All subjects" ? "your library" : scopeLabel), with the page. Type / for a skill.")
                .font(DS.Text.body)
                .foregroundColor(DS.Colors.textTertiary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 400)
            if library.materials.isEmpty {
                WindowButton(title: "Add materials", systemImage: "plus", prominence: .primary, action: onAdd)
                    .padding(.top, 8)
            }
            Spacer()
        }
        .frame(maxWidth: .infinity)
        .padding(.horizontal, DS.Layout.pageGutter)
        .dsArrival()
    }

    private func keptNotice(_ notice: KeptConversationsNotice) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 8) {
            Text(notice.words)
                .font(DS.font(12))
                .foregroundColor(DS.Colors.warningText)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            if notice.canBeDismissed { WindowButton(title: "OK", prominence: .plain, action: conversations.dismissNotice) }
        }
        .padding(.horizontal, DS.Layout.pageGutter)
        .padding(.vertical, 8)
        .background(DS.Colors.surface2)
    }

    /// A skill or the guided start puts its words in the question box.
    private func takeSuggestion() {
        guard let suggested = chat.suggestedQuestion else { return }
        if question.isEmpty || question.hasPrefix("/") { question = suggested }
        chat.suggestedQuestion = nil
    }

    /// Skills that fit what is typed after "/".
    private var skillMatches: [StudySkill] { StudySkill.matches(typed: question, in: skills.skills) ?? [] }

    private var skillList: some View {
        VStack(alignment: .leading, spacing: 1) {
            ForEach(skillMatches.prefix(7)) { skill in
                Button {
                    if let topic = skill.topic(inTyped: question) { question = "/\(skill.name) \(topic)"; send() }
                    else if skill.needsTopic { question = "/\(skill.name) "; isComposerFocused = true }
                    else { question = "/\(skill.name)"; send() }
                } label: {
                    HStack(spacing: 10) {
                        Text(skill.name).font(DS.font(13, .medium)).foregroundColor(DS.Colors.textPrimary)
                        Text(skill.needsTopic ? "then type a topic" : skill.prompt).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).lineLimit(1)
                        Spacer(minLength: 0)
                    }
                    .padding(.horizontal, 10).frame(height: 30).contentShape(Rectangle())
                }
                .buttonStyle(.plain).pointerCursor().accessibilityLabel("Skill: \(skill.name)")
            }
        }
        .padding(5)
        .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(DS.Colors.well))
        .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
        .shadow(color: .black.opacity(0.08), radius: 8, y: 3)
    }

    private var composer: some View {
        VStack(alignment: .leading, spacing: 8) {
            if !skillMatches.isEmpty { skillList }
            // One box: the question on top, how it is answered underneath, and Ask at the corner.
            VStack(alignment: .leading, spacing: 4) {
                TextField(chat.mode == .restricted ? "Ask about your materials" : "Ask a question", text: $question, axis: .vertical)
                    .textFieldStyle(.plain)
                    .font(DS.font(14))
                    .foregroundColor(DS.Colors.textPrimary)
                    .lineLimit(1...6)
                    .focused($isComposerFocused)
                    .onSubmit(send)
                    .padding(.horizontal, 14)
                    .padding(.top, 12)
                    .accessibilityLabel("Question")
                HStack(spacing: 4) {
                    answerOptions
                    Spacer(minLength: 8)
                    if chat.isAnswering {
                        WindowButton(title: "Stop", systemImage: "stop.fill", action: chat.stop)
                    } else {
                        WindowButton(title: "Ask", prominence: .primary, isEnabled: !question.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, action: send)
                            .keyboardShortcut(.return, modifiers: [.command])
                    }
                }
                .padding(.leading, 8)
                .padding(.trailing, 8)
                .padding(.bottom, 8)
            }
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous).fill(DS.Colors.well))
            .overlay(
                RoundedRectangle(cornerRadius: DS.CornerRadius.extraLarge, style: .continuous)
                    .strokeBorder(isComposerFocused ? DS.Colors.accent.opacity(0.6) : DS.Colors.borderStrong.opacity(0.7), lineWidth: isComposerFocused ? 1.5 : 1)
            )
            .shadow(color: .black.opacity(isComposerFocused ? 0.08 : 0.04), radius: isComposerFocused ? 12 : 5, y: 2)
            .animation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion), value: isComposerFocused)

            Text(modeLine)
                .font(DS.Text.caption)
                .foregroundColor(DS.Colors.textTertiary)
                .lineLimit(1)
                .padding(.leading, 6)
        }
    }

    /// Subject, length, language and where the answer is made, as quiet menus inside the box.
    private var answerOptions: some View {
            HStack(spacing: 2) {
                Menu {
                    Button("All subjects") { chat.subjectScope = nil }
                    Divider()
                    ForEach(library.subjects, id: \.self) { subject in
                        Button(subject) { chat.subjectScope = subject }
                    }
                } label: {
                    Text("In \(chat.subjectScope ?? "all subjects")")
                        .font(DS.Text.callout)
                        .foregroundColor(DS.Colors.textSecondary)
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .help("Which subject to search")
                Menu {
                    ForEach(StudyAnswerFormat.allCases, id: \.self) { format in
                        Button(format.title) { chat.answerFormat = format }
                    }
                } label: {
                    Text(chat.answerFormat.shortTitle)
                        .font(DS.Text.callout)
                        .foregroundColor(chat.answerFormat == .normal ? DS.Colors.textSecondary : DS.Colors.accentText)
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .help("Write answers the way an exam marks them. Writing \"for 5 marks\" in a question works too.")
                .accessibilityLabel("Answer length: \(chat.answerFormat.title)")
                Menu {
                    ForEach(StudyLanguage.allCases, id: \.self) { language in
                        Button(language.title) { chat.answerLanguage = language }
                    }
                } label: {
                    Text(chat.answerLanguage == .sameAsQuestion ? "Language" : chat.answerLanguage.title)
                        .font(DS.Text.callout)
                        .foregroundColor(chat.answerLanguage == .sameAsQuestion ? DS.Colors.textSecondary : DS.Colors.accentText)
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .help("The language of answers, quizzes and cards. Technical terms stay in English.")
                .accessibilityLabel("Answer language: \(chat.answerLanguage.title)")
                // Answers on this Mac are not shipped: every answer comes from Thambi Cloud.
                if ThambiFeatures.answersOnThisMac {
                    Menu {
                        ForEach(AnswerEngine.allCases, id: \.self) { engine in
                            Button(engine.title) { localAnswers.engine = engine }
                        }
                        Divider()
                        Text(localAnswers.model.map { "On this Mac: \($0.name)" } ?? "No model on this Mac. \(localAnswers.appleStatus).")
                        if localAnswers.ollamaModels.count > 1 {
                            Menu("Ollama model") { ForEach(localAnswers.ollamaModels, id: \.self) { name in Button(name) { localAnswers.choose(name) } } }
                        }
                    } label: {
                        Text(localAnswers.engine == .onThisMac ? "On this Mac" : (network.isOnline ? "Cloud" : "Offline"))
                            .font(DS.Text.callout)
                            .foregroundColor(localAnswers.engine == .onThisMac || !network.isOnline ? DS.Colors.accentText : DS.Colors.textSecondary)
                    }
                    .menuStyle(.borderlessButton)
                    .fixedSize()
                    .help("Where answers are made. On this Mac is free, works offline and sends nothing, but answers are simpler.")
                    .accessibilityLabel("Where answers are made: \(localAnswers.engine.title)")
                }
            }
    }

    private var modeLine: String {
        switch chat.mode {
        case .restricted: return "Restricted: only your materials, hints not finished work"
        case .read: return "Read: Thambi explains, it doesn't save anything"
        case .write: return "Write: you can save answers as notes"
        }
    }

    private func send() {
        let text = question
        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, !chat.isAnswering else { return }
        // "/quiz me osmosis": the skill's words are what is asked.
        if text.hasPrefix("/"), let skill = skillMatches.first(where: { $0.topic(inTyped: text) != nil || text.dropFirst().trimmingCharacters(in: .whitespaces).lowercased() == $0.name.lowercased() }) {
            question = ""
            chat.ask(skill.filled(topic: skill.topic(inTyped: text), subject: chat.subjectScope))
            return
        }
        // Return picks the only skill that fits.
        if text.hasPrefix("/"), skillMatches.count == 1 { question = "/\(skillMatches[0].name) "; return }
        question = ""
        chat.ask(text)
    }
}

/// One message. It is given plain values and watches nothing, so while an answer is being written only
/// that one is drawn again. What the body shows has to come in as a value that `==` compares.
struct ChatMessageView: View, Equatable {
    let message: StudyChatMessage
    let mayWrite: Bool
    let hasMaterials: Bool
    /// The last answer, and nothing is being written: it can be asked for again.
    let isRepeatable: Bool
    /// The marks the next answer is written for.
    let answerFormat: StudyAnswerFormat
    /// Only for what the buttons do.
    let chat: StudyChatModel
    let library: StudyLibraryStore

    static func == (one: ChatMessageView, other: ChatMessageView) -> Bool {
        one.message == other.message && one.mayWrite == other.mayWrite && one.hasMaterials == other.hasMaterials
            && one.isRepeatable == other.isRepeatable && one.answerFormat == other.answerFormat
    }

    @State private var openSourceNumber: Int?
    @State private var pageSource: StudySource?
    @State private var didCopy = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        switch message.role {
        case .student:
            HStack {
                Spacer(minLength: 80)
                Text(message.text)
                    .font(DS.font(14))
                    .foregroundColor(DS.Colors.textPrimary)
                    .textSelection(.enabled)
                    .padding(.horizontal, 14)
                    .padding(.vertical, 9)
                    .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(DS.Colors.surface1))
                    .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
            }
        case .thambi:
            HStack(alignment: .top, spacing: 12) {
                ThambiMascot(mood: message.isStreaming ? (message.text.isEmpty ? .thinking : .speaking) : .idle, size: 22, isActive: message.isStreaming)
                    .padding(.top, 1)
                VStack(alignment: .leading, spacing: 12) {
                    if message.text.isEmpty && message.isStreaming {
                        BreathingText(text: message.sources.isEmpty ? "Looking through your materials" : "Reading \(message.sources.count) passages")
                    } else {
                        AnswerTextView(text: message.text, isGrowing: message.isStreaming).equatable()
                    }
                    if message.wasCutOff { cutOffLine }
                    if let errorText = message.errorText {
                        Text(errorText)
                            .font(DS.font(13))
                            .foregroundColor(DS.Colors.destructiveText)
                    }
                    if !message.isStreaming && message.errorText == nil {
                        sourcesList
                        if let hereLine = message.hereLine { answeredHere(hereLine) }
                        actions
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .sheet(item: $pageSource) { source in
                SourcePageSheet(source: source, library: library) { pageSource = nil }
            }
        }
    }

    private var cutOffLine: some View {
        HStack(spacing: 8) {
            Text(CutOffAnswer.line)
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textTertiary)
            if isRepeatable {
                WindowButton(title: CutOffAnswer.buttonTitle, prominence: .plain) { chat.goOn(after: message.id) }
                    .help("Ask Thambi to continue this answer")
            }
        }
    }

    private var citedSources: [StudySource] {
        message.citedNumbers.compactMap { number in message.sources.first { $0.number == number } }
    }

    @ViewBuilder
    private var sourcesList: some View {
        if !citedSources.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                Text("Sources")
                    .font(DS.Text.label)
                    .foregroundColor(DS.Colors.textTertiary)
                VStack(spacing: 0) {
                    ForEach(Array(citedSources.enumerated()), id: \.element.id) { index, source in
                        if index > 0 { Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1) }
                        SourceRow(source: source, isOpen: openSourceNumber == source.number, library: library, onOpenPage: { pageSource = source }) {
                            withAnimation(DS.Motion.choose(DS.Motion.settle, reduceMotion: reduceMotion)) {
                                openSourceNumber = openSourceNumber == source.number ? nil : source.number
                            }
                        }
                    }
                }
                .clipShape(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.medium, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
            }
        } else if hasMaterials, !message.isSum {
            Text(message.sources.isEmpty ? "Nothing in your materials matched this question." : "This answer didn't use your materials.")
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textTertiary)
        }
    }

    private func answeredHere(_ line: String) -> some View {
        HStack(spacing: 8) {
            Text(line)
                .font(DS.font(12))
                .foregroundColor(DS.Colors.textTertiary)
            if message.writtenAt != nil, isRepeatable {
                WindowButton(title: "Ask again", prominence: .plain) { chat.regenerate(message.id) }
                    .help("Get a new answer. It uses one of today's questions.")
            }
        }
    }

    private var actions: some View {
        HStack(spacing: 4) {
            WindowButton(title: didCopy ? "Copied" : "Copy", systemImage: "doc.on.doc", prominence: .plain) {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(NotesMarkdown.plainText(from: StudyMath.readable(message.text)), forType: .string)
                didCopy = true
            }
            if message.savedNotePath != nil {
                Text("Saved to My notes")
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.success)
            } else if mayWrite {
                WindowButton(title: "Save as note", systemImage: "square.and.arrow.down", prominence: .plain) { chat.saveAsNote(message.id) }
            } else {
                Text("Switch to Write mode to save answers")
                    .font(DS.Text.callout)
                    .padding(.horizontal, 6)
                    .foregroundColor(DS.Colors.textTertiary)
            }
            if isRepeatable, message.hereLine == nil {
                WindowButton(title: "Again", systemImage: "arrow.clockwise", prominence: .plain) { chat.regenerate(message.id) }
                    .help("Write this answer again\(answerFormat == .normal ? "" : " for \(answerFormat.title)")")
            }
            Spacer()
            if let localModel = message.localModel {
                Text("On this Mac, free").font(DS.font(11)).foregroundColor(DS.Colors.textTertiary).help("Written by \(localModel)")
            } else if message.hereLine != nil {
                Text("Free").font(DS.font(11)).foregroundColor(DS.Colors.textTertiary)
            } else if let cost = message.costRupees {
                Text(StudyCost.label(rupees: cost))
                    .font(DS.mono(11))
                    .foregroundColor(DS.Colors.textTertiary)
                    .help("What this answer cost, worked out from its token counts")
            }
        }
    }
}

/// One cited source: where it is from, and the passage itself when opened.
struct SourceRow: View {
    let source: StudySource
    let isOpen: Bool
    @ObservedObject var library: StudyLibraryStore
    let onOpenPage: () -> Void
    let toggle: () -> Void

    @State private var isHovered = false

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Button(action: toggle) {
                HStack(spacing: 8) {
                    Text("\(source.number)")
                        .font(DS.mono(11, .semibold))
                        .foregroundColor(DS.Colors.cool)
                        .frame(width: 20, height: 20)
                        .background(RoundedRectangle(cornerRadius: 5, style: .continuous).fill(DS.Colors.coolSubtle))
                    Text(source.placeLabel)
                        .font(DS.font(13))
                        .foregroundColor(DS.Colors.textPrimary)
                        .lineLimit(1)
                    Text(source.subject)
                        .font(DS.font(12))
                        .foregroundColor(DS.Colors.textTertiary)
                        .lineLimit(1)
                    Spacer()
                    Image(systemName: "chevron.right")
                        .font(DS.font(9, .semibold))
                        .foregroundColor(DS.Colors.textTertiary)
                        .rotationEffect(.degrees(isOpen ? 90 : 0))
                }
                .padding(.horizontal, 10)
                .frame(height: 34)
                .background(isHovered || isOpen ? DS.Colors.surface1 : DS.Colors.background)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .onHover { isHovered = $0 }
            .animation(.easeOut(duration: DS.Animation.fast), value: isHovered)
            .pointerCursor()
            .accessibilityLabel("Source \(source.number), \(source.placeLabel)")

            if isOpen {
                VStack(alignment: .leading, spacing: 10) {
                    Text(source.text)
                        .font(DS.font(13))
                        .foregroundColor(DS.Colors.textSecondary)
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                    if let material = library.materials.first(where: { $0.id == source.materialID }) {
                        HStack(spacing: 8) {
                            if material.kind == .pdf || material.kind == .image {
                                WindowButton(title: source.page.map { "Show page \($0)" } ?? "Show", systemImage: "doc.viewfinder", action: onOpenPage)
                            }
                            WindowButton(title: "Open \(material.kind == .note ? "note" : "original")", systemImage: "arrow.up.forward.app") {
                                library.openOriginal(material)
                            }
                        }
                    }
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(DS.Colors.well)
                .transition(.opacity)
            }
        }
    }
}

/// Markdown answer: paragraphs, lists, tables and fenced code blocks. Use it with `.equatable()`:
/// the same text is not drawn again.
struct AnswerTextView: View, Equatable {
    let text: String
    /// The answer is still being written.
    var isGrowing = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            ForEach(Array(AnswerParts.of(text, isGrowing: isGrowing).enumerated()), id: \.offset) { _, part in
                switch part {
                case .lines(let lines):
                    VStack(alignment: .leading, spacing: 6) {
                        ForEach(Array(lines.enumerated()), id: \.offset) { _, line in
                            NotesLineView(line: line).equatable()
                        }
                    }
                    .foregroundColor(DS.Colors.textPrimary)
                case .formula(let latex):
                    FormulaView(latex: latex).equatable()
                case .code(let code):
                    ScrollView(.horizontal, showsIndicators: false) {
                        Text(code)
                            .font(DS.mono(12.5))
                            .foregroundColor(DS.Colors.codeText)
                            .textSelection(.enabled)
                            .padding(12)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well))
                }
            }
        }
        .textSelection(.enabled)
    }
}

/// The line shown while Thambi looks for an answer: Thambi's blue, gently fading in and out so it
/// reads as working. Still under Reduce Motion.
struct BreathingText: View {
    let text: String
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        TimelineView(.animation(minimumInterval: 1 / 30, paused: reduceMotion || DS.Motion.picturesAreStill)) { context in
            let phase = context.date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 1.8) / 1.8
            let opacity = reduceMotion || DS.Motion.picturesAreStill ? 1 : 0.55 + 0.45 * (0.5 + 0.5 * cos(phase * 2 * .pi))
            Text(text)
                .font(DS.font(13))
                .foregroundColor(DS.Colors.cool)
                .opacity(opacity)
        }
    }
}
