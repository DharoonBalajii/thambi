//
//  SkillsPage.swift
//  leanring-buddy
//
//  Skills: saved requests, routines that run by themselves, and longer jobs done in parts.
//

import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct SkillsPage: View {
    @ObservedObject var store: StudySkillStore
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel
    @Binding var page: MainWindowPage

    @State private var editing: StudySkill?
    @State private var isNew = false
    @State private var routineText = ""
    @State private var jobDraft: StudyJob?
    @State private var showsQuestions = false

    private var subjects: [String] { library.subjects.filter { $0 != StudyLibraryStore.notesSubject } }
    private var parsedRoutine: StudyRoutine? { StudyRoutineParser.parse(routineText, now: Date()) }

    var body: some View {
        VStack(spacing: 0) {
            PageHeader(title: "Skills", subtitle: "Saved requests, routines and longer jobs. Type / on the Ask page to use a skill.") {
                WindowButton(title: "New skill", systemImage: "plus") { isNew = true; editing = StudySkill(id: UUID(), name: "", prompt: "") }
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 30) {
                    if let error = store.errorText { Text(error).font(DS.font(13)).foregroundColor(DS.Colors.destructiveText) }
                    skillSection
                    routineSection
                    jobSection
                }
                .pageContent(maxWidth: 760)
            }
        }
        .onAppear { store.loadIfNeeded() }
        .sheet(item: $editing) { skill in
            SkillEditor(skill: skill, isNew: isNew, onSave: { store.keep($0); editing = nil }, onCancel: { editing = nil })
        }
        .sheet(item: $jobDraft) { job in
            JobConfirmation(job: job, onStart: { store.addJob($0); jobDraft = nil }, onCancel: { jobDraft = nil })
        }
        .sheet(isPresented: $showsQuestions) {
            QuestionBankSheet(subjects: subjects, initialSubject: chat.subjectScope, onMake: { job in
                showsQuestions = false
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { jobDraft = job }
            }, onCancel: { showsQuestions = false })
        }
    }

    // MARK: Skills

    private var skillSection: some View {
        section("Skills", "Choose one to put it in the question box. {topic} and {subject} are filled in for you.") {
            VStack(spacing: 0) {
                if store.skills.isEmpty {
                    Text("No skills yet. Save a request you make often, like a quiz on {topic}, then type / on the Ask page to use it.")
                        .font(DS.Text.body).foregroundColor(DS.Colors.textSecondary)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .fixedSize(horizontal: false, vertical: true)
                }
                VStack(spacing: 0) {
                ForEach(store.skills) { skill in
                    HStack(spacing: 12) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(skill.name).font(DS.font(13, .medium)).foregroundColor(DS.Colors.textPrimary)
                            Text(skill.prompt).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).lineLimit(1)
                        }
                        Spacer(minLength: 12)
                        WindowButton(title: "Use") {
                            chat.suggestedQuestion = skill.needsTopic ? "/\(skill.name) " : skill.filled(topic: nil, subject: chat.subjectScope)
                            page = .ask
                        }
                        .accessibilityLabel("Use \(skill.name)")
                        rowMenu("\(skill.name) options") {
                            Button("Edit") { isNew = false; editing = skill }
                            Button("Remove", role: .destructive) { store.remove(skill) }
                        }
                    }
                    .padding(.vertical, 9)
                    .padding(.horizontal, 14)
                    if skill.id != store.skills.last?.id { divider }
                }
                }
                .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(store.skills.isEmpty ? Color.clear : DS.Colors.surface1))
                .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(store.skills.isEmpty ? Color.clear : DS.Colors.borderSubtle, lineWidth: 1))
                HStack(spacing: 8) {
                    WindowButton(title: "Import", action: importSkills)
                    WindowButton(title: "Export", isEnabled: !store.skills.isEmpty, action: exportSkills)
                    Spacer()
                }
                .padding(.top, 10)
            }
        }
    }

    private func importSkills() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.json]
        panel.message = "Choose a skills file from a friend. Only names and wording are read."
        guard panel.runModal() == .OK, let url = panel.url else { return }
        store.errorText = nil
        store.importSkills(from: url)
    }

    private func exportSkills() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.json]
        panel.nameFieldStringValue = "Thambi skills.json"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do { try StudySkill.exporting(store.skills).write(to: url) } catch { store.errorText = "The file couldn't be saved." }
    }

    // MARK: Routines

    private var routineSection: some View {
        section("Routines", "Runs by itself while Thambi is open and saves a note. About ₹0.03 each time; it pauses after three failures.") {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 8) {
                    TextField("Every evening at 7, summarise today's notes", text: $routineText)
                        .textFieldStyle(.plain).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary)
                        .padding(.horizontal, 10).frame(height: DS.Layout.controlHeight + 2).background(SkillWell())
                        .onSubmit(addRoutine)
                        .accessibilityLabel("New routine")
                    WindowButton(title: "Add", prominence: .primary, isEnabled: parsedRoutine != nil, action: addRoutine)
                }
                if let parsed = parsedRoutine {
                    Text("\(parsed.whenText()): \(parsed.request)\(chat.subjectScope.map { ", in \($0)" } ?? "")").font(DS.font(12)).foregroundColor(DS.Colors.textSecondary)
                } else if routineText.count > 12 {
                    Text("Say when, like \"every day at 7 pm\" or \"every Sunday at 10\", and what to do.").font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
                }
                ForEach(store.routines) { routine in
                    HStack(spacing: 12) {
                        Toggle("", isOn: Binding(get: { routine.isOn }, set: { store.setRoutine(routine.id, on: $0) }))
                            .toggleStyle(.switch).controlSize(.mini).tint(DS.Colors.accent).labelsHidden()
                            .accessibilityLabel("\(routine.request), \(routine.whenText())")
                        VStack(alignment: .leading, spacing: 2) {
                            Text(routine.request).font(DS.font(13, .medium)).foregroundColor(DS.Colors.textPrimary).lineLimit(2)
                            Text(routineDetail(routine)).font(DS.font(12)).foregroundColor(routine.pausedBecause == nil ? DS.Colors.textTertiary : DS.Colors.warningText)
                        }
                        Spacer(minLength: 12)
                        if store.runningRoutineID == routine.id {
                            Text("Running").font(DS.font(12)).foregroundColor(DS.Colors.textSecondary)
                        } else {
                            WindowButton(title: "Run now", isEnabled: store.runningRoutineID == nil) { store.run(routine) }
                        }
                        rowMenu("Routine options") { Button("Remove", role: .destructive) { store.removeRoutine(routine.id) } }
                    }
                    .padding(.vertical, 9)
                    .padding(.horizontal, 14)
                    .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(DS.Colors.surface1))
                    .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
                }
            }
        }
    }

    private func routineDetail(_ routine: StudyRoutine) -> String {
        if let reason = routine.pausedBecause { return reason }
        var parts = [routine.whenText()]
        if let subject = routine.subject { parts.append(subject) }
        if routine.isOn, let next = routine.nextRun(after: Date()) { parts.append("next \(next.formatted(.relative(presentation: .named)))") }
        if routine.spentRupees > 0 { parts.append(String(format: "₹%.2f so far", routine.spentRupees)) }
        if routine.failuresInARow > 0 { parts.append("last run failed") }
        return parts.joined(separator: ", ")
    }

    private func addRoutine() {
        guard var routine = parsedRoutine else { return }
        routine.subject = chat.subjectScope
        store.addRoutine(routine)
        routineText = ""
    }

    // MARK: Longer jobs

    private var jobSection: some View {
        section("Longer jobs", "Done in parts, with the cost shown first and a limit it can't pass. Carries on after a stop.") {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 8) {
                    Menu("Revision pack for a subject") {
                        ForEach(subjects, id: \.self) { subject in
                            Button(subject) {
                                store.errorText = nil
                                if let job = store.prepareRevisionPack(subject: subject) { jobDraft = job } else { store.errorText = "There is no readable material in \(subject)." }
                            }
                        }
                    }
                    .menuStyle(.borderlessButton).fixedSize().disabled(subjects.isEmpty)
                    WindowButton(title: "Answer a question bank") { showsQuestions = true }
                }
                ForEach(store.jobs) { job in
                    VStack(alignment: .leading, spacing: 7) {
                        HStack(spacing: 10) {
                            Text(job.title).font(DS.font(13, .medium)).foregroundColor(DS.Colors.textPrimary).lineLimit(1)
                            Spacer(minLength: 12)
                            if job.state == .running {
                                WindowButton(title: "Stop") { store.stop(job.id) }
                            } else if job.state != .finished {
                                WindowButton(title: "Carry on", isEnabled: store.runningJob == nil) { store.start(job.id) }
                            }
                            if let path = job.notePath, let note = library.notes.first(where: { $0.sourcePath == path }) {
                                WindowButton(title: "Open note") { library.noteToOpen = note.id; page = .notes }
                            }
                            rowMenu("\(job.title) options") { Button("Remove from this list", role: .destructive) { store.removeJob(job.id) } }
                        }
                        if job.state != .finished { ProgressView(value: job.progress).tint(DS.Colors.accent).accessibilityLabel("\(job.doneCount) of \(job.parts.count) parts done") }
                        Text("\(job.doneCount) of \(job.parts.count) parts, \(String(format: "₹%.2f", job.spentRupees)) spent\(job.message.map { ". \($0)" } ?? "")")
                            .font(DS.font(12)).foregroundColor(job.state == .failed ? DS.Colors.warningText : DS.Colors.textTertiary)
                    }
                    .padding(.vertical, 8)
                }
            }
        }
    }

    // MARK: Pieces

    private var divider: some View { Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1) }

    private func rowMenu<Content: View>(_ label: String, @ViewBuilder content: () -> Content) -> some View {
        Menu { content() } label: { Image(systemName: "ellipsis").font(DS.font(13)).foregroundColor(DS.Colors.textSecondary) }
            .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().accessibilityLabel(label)
    }

    private func section<Content: View>(_ title: String, _ detail: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                Text(title).font(DS.font(15, .semibold)).foregroundColor(DS.Colors.textPrimary).accessibilityAddTraits(.isHeader)
                Text(detail).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).fixedSize(horizontal: false, vertical: true)
            }
            content()
        }
    }
}

private struct SkillWell: View {
    var body: some View {
        RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well)
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
    }
}

private struct SkillEditor: View {
    let skill: StudySkill
    let isNew: Bool
    let onSave: (StudySkill) -> Void
    let onCancel: () -> Void

    @State private var name = ""
    @State private var prompt = ""

    private var made: StudySkill? { StudySkill.make(id: skill.id, name: name, prompt: prompt) }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(isNew ? "New skill" : "Edit skill").font(DS.font(17, .semibold)).foregroundColor(DS.Colors.textPrimary)
            TextField("Name, for example Quiz me", text: $name)
                .textFieldStyle(.plain).font(DS.font(14)).foregroundColor(DS.Colors.textPrimary)
                .padding(.horizontal, 10).frame(height: 32).background(SkillWell()).accessibilityLabel("Name")
            TextEditor(text: $prompt)
                .font(DS.font(13)).foregroundColor(DS.Colors.textPrimary).scrollContentBackground(.hidden)
                .padding(8).frame(height: 150).background(SkillWell()).accessibilityLabel("What to ask")
            Text("Write what you would ask. {topic} becomes the words typed after the skill's name; {subject} becomes the chosen subject.")
                .font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).fixedSize(horizontal: false, vertical: true)
            HStack {
                Spacer()
                WindowButton(title: "Cancel", action: onCancel).keyboardShortcut(.cancelAction)
                WindowButton(title: "Save", prominence: .primary, isEnabled: made != nil) { if let made { onSave(made) } }.keyboardShortcut(.defaultAction)
            }
        }
        .padding(22).frame(width: 480).background(DS.Colors.surface1)
        .onAppear { name = skill.name; prompt = skill.prompt }
    }
}

private struct QuestionBankSheet: View {
    let subjects: [String]
    let initialSubject: String?
    let onMake: (StudyJob) -> Void
    let onCancel: () -> Void

    @State private var text = ""
    @State private var subject: String?
    @State private var format: StudyAnswerFormat = .normal

    private var questions: [String] { StudyJob.questions(in: text) }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Answer a question bank").font(DS.font(17, .semibold)).foregroundColor(DS.Colors.textPrimary)
            TextEditor(text: $text)
                .font(DS.font(13)).foregroundColor(DS.Colors.textPrimary).scrollContentBackground(.hidden)
                .padding(8).frame(height: 220).background(SkillWell()).accessibilityLabel("Questions")
            HStack(spacing: 12) {
                Menu(subject.map { "In \($0)" } ?? "In all subjects") {
                    Button("All subjects") { subject = nil }
                    ForEach(subjects, id: \.self) { name in Button(name) { subject = name } }
                }
                .menuStyle(.borderlessButton).fixedSize()
                Menu(format.title) { ForEach(StudyAnswerFormat.allCases, id: \.self) { option in Button(option.title) { format = option } } }
                    .menuStyle(.borderlessButton).fixedSize()
            }
            Text(questions.isEmpty ? "Paste the questions, one on each line or numbered." : "\(questions.count) \(questions.count == 1 ? "question" : "questions") found.")
                .font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
            HStack {
                Spacer()
                WindowButton(title: "Cancel", action: onCancel).keyboardShortcut(.cancelAction)
                WindowButton(title: "Next", prominence: .primary, isEnabled: !questions.isEmpty) {
                    if let job = StudyJob.answerBank(subject: subject, questions: questions, marks: format.instruction, now: Date()) { onMake(job) }
                }
            }
        }
        .padding(22).frame(width: 560).background(DS.Colors.surface1)
        .onAppear { subject = initialSubject.flatMap { subjects.contains($0) ? $0 : nil } }
    }
}

private struct JobConfirmation: View {
    let job: StudyJob
    let onStart: (StudyJob) -> Void
    let onCancel: () -> Void

    @ObservedObject private var localAnswers = LocalAnswers.shared
    private var isFree: Bool { localAnswers.engine == .onThisMac }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(job.title).font(DS.font(17, .semibold)).foregroundColor(DS.Colors.textPrimary)
            Text(isFree
                 ? "\(job.parts.count) \(job.parts.count == 1 ? "part" : "parts"), written on this Mac. Free, but slow: allow about a minute for each part."
                 : "\(job.parts.count) \(job.parts.count == 1 ? "part" : "parts"), about \(String(format: "₹%.2f", StudyJob.estimatedRupees(parts: job.parts))). It stops before passing \(String(format: "₹%.0f", job.limitRupees)).")
                .font(DS.font(13)).foregroundColor(DS.Colors.textSecondary).fixedSize(horizontal: false, vertical: true)
            if !isFree {
                Text(job.kind == .revisionPack ? "The text of these materials goes to the AI service, part by part." : "Each question and the passages found for it go to the AI service.")
                    .font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).fixedSize(horizontal: false, vertical: true)
            }
            Text(job.parts.prefix(6).map(\.title).joined(separator: "\n") + (job.parts.count > 6 ? "\nand \(job.parts.count - 6) more" : ""))
                .font(DS.font(12)).foregroundColor(DS.Colors.textTertiary)
            HStack {
                Spacer()
                WindowButton(title: "Cancel", action: onCancel).keyboardShortcut(.cancelAction)
                WindowButton(title: "Start", prominence: .primary) { onStart(job) }.keyboardShortcut(.defaultAction)
            }
        }
        .padding(22).frame(width: 460).background(DS.Colors.surface1)
    }
}
