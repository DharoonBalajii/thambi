//
//  PlanPage.swift
//  leanring-buddy
//
//  Plan: an exam date, the syllabus and past papers in; the questions that keep coming back and a
//  day-by-day plan out. Building it is free and happens on this Mac.
//

import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct PlanPage: View {
    @ObservedObject var planner: StudyPlanStore
    @ObservedObject var library: StudyLibraryStore
    @ObservedObject var chat: StudyChatModel
    /// Watched for the day it is: the days to the exam change at midnight.
    @ObservedObject private var studyDays = StudyProgressStore.shared

    @State private var isEditing = false
    @State private var selectedSubject: String?
    @State private var planPendingRemoval: SavedStudyPlan?

    private var subjects: [String] { library.subjects.filter { $0 != StudyLibraryStore.notesSubject } }
    private var plan: SavedStudyPlan? {
        if let wanted = selectedSubject ?? chat.subjectScope, let match = planner.plan(for: wanted) { return match }
        return selectedSubject == nil ? planner.plans.first : nil
    }

    var body: some View {
        VStack(spacing: 0) {
            PageHeader(title: "Plan", subtitle: subtitle) {
                if planner.plans.count > 1, !isEditing {
                    Menu(plan?.subject ?? "Choose a plan") {
                        ForEach(planner.plans) { saved in Button(saved.subject) { selectedSubject = saved.subject } }
                    }
                    .menuStyle(.borderlessButton)
                    .fixedSize()
                }
                if isEditing {
                    if !planner.plans.isEmpty { WindowButton(title: "Cancel") { isEditing = false } }
                } else if plan != nil {
                    WindowButton(title: "New plan", systemImage: "plus") { isEditing = true }
                }
            }
            if isEditing || plan == nil {
                PlanEditor(planner: planner, library: library, subjects: subjects, initialSubject: chat.subjectScope) { subject in
                    selectedSubject = subject
                    isEditing = false
                }
            } else if let plan {
                PlanView(plan: plan, planner: planner) { planPendingRemoval = plan }
            }
        }
        .onAppear { planner.loadIfNeeded() }
        .confirmationDialog("Delete the plan for \(planPendingRemoval?.subject ?? "this subject")?",
                            isPresented: Binding(get: { planPendingRemoval != nil }, set: { if !$0 { planPendingRemoval = nil } }), titleVisibility: .visible) {
            Button("Delete plan", role: .destructive) {
                if let plan = planPendingRemoval { planner.remove(plan.id) }
                planPendingRemoval = nil
                selectedSubject = nil
            }
            Button("Cancel", role: .cancel) { planPendingRemoval = nil }
        } message: { Text("Your materials and flashcards stay.") }
    }

    private var subtitle: String {
        guard !isEditing, let plan else { return "Past papers in, a day-by-day plan out. Made on this Mac, free." }
        let days = StudyDay.daysBetween(Date(), plan.examDate)
        let when = days > 1 ? "\(days) days to the \(plan.subject) exam" : (days == 1 ? "\(plan.subject) exam is tomorrow" : (days == 0 ? "\(plan.subject) exam is today" : "The \(plan.subject) exam has passed"))
        let progress = plan.progress
        return "\(when). \(progress.done) of \(progress.total) tasks done."
    }
}

// MARK: - Making a plan

private struct PlanEditor: View {
    @ObservedObject var planner: StudyPlanStore
    @ObservedObject var library: StudyLibraryStore
    let subjects: [String]
    let initialSubject: String?
    let onMade: (String) -> Void

    @State private var subject = ""
    @State private var examDate = Calendar.current.date(byAdding: .day, value: 14, to: Date()) ?? Date()
    @State private var syllabus = ""
    @State private var papers: Set<UUID> = []
    @State private var isWaiting = false

    private var units: [String] { StudyUnits.parse(syllabus) }
    private var subjectMaterials: [StudyMaterial] { library.materials.filter { $0.subject == subject && $0.kind != .note } }
    private var trimmedSubject: String { subject.trimmingCharacters(in: .whitespaces) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                field("Subject") {
                    HStack(spacing: 8) {
                        TextField("For example DBMS", text: $subject)
                            .textFieldStyle(.plain).font(DS.font(14)).foregroundColor(DS.Colors.textPrimary)
                            .padding(.horizontal, 10).frame(width: 260, height: 32).background(wellBackground)
                            .accessibilityLabel("Subject")
                        if !subjects.isEmpty {
                            Menu("From library") { ForEach(subjects, id: \.self) { name in Button(name) { subject = name; suggestPapers() } } }
                                .menuStyle(.borderlessButton).fixedSize()
                        }
                    }
                }
                field("Exam date") {
                    DatePicker("Exam date", selection: $examDate, in: (Calendar.current.date(byAdding: .day, value: 1, to: Date()) ?? Date())..., displayedComponents: .date)
                        .labelsHidden()
                }
                field("Units", detail: units.isEmpty ? "Paste the syllabus, or write one unit on each line." : "\(units.count) \(units.count == 1 ? "unit" : "units") found: \(units.joined(separator: ", "))") {
                    TextEditor(text: $syllabus)
                        .font(DS.font(13)).foregroundColor(DS.Colors.textPrimary).scrollContentBackground(.hidden)
                        .padding(8).frame(height: 130).background(wellBackground)
                        .accessibilityLabel("Syllabus")
                }
                field("Past papers", detail: subjectMaterials.isEmpty ? "Add question papers to this subject in Library to see what keeps being asked. You can plan without them." : "Tick the question papers. Thambi counts which questions repeat.") {
                    VStack(alignment: .leading, spacing: 6) {
                        ForEach(subjectMaterials) { material in
                            Toggle(material.title, isOn: Binding(get: { papers.contains(material.id) }, set: { if $0 { papers.insert(material.id) } else { papers.remove(material.id) } }))
                                .toggleStyle(.checkbox).font(DS.font(13)).tint(DS.Colors.accent)
                        }
                    }
                }
                if let error = planner.errorText { Text(error).font(DS.font(13)).foregroundColor(DS.Colors.destructiveText) }
                WindowButton(title: planner.isWorking ? "Reading papers" : "Make the plan", prominence: .primary,
                             isEnabled: !planner.isWorking && !units.isEmpty && !trimmedSubject.isEmpty) {
                    isWaiting = true
                    planner.makePlan(subject: StudyLibrary.cleanedSubjectName(trimmedSubject), examDate: examDate, units: units, paperMaterialIDs: Array(papers))
                }
            }
            .pageContent(maxWidth: 680)
        }
        .onAppear {
            if subject.isEmpty, let initialSubject, initialSubject != StudyLibraryStore.notesSubject { subject = initialSubject }
            suggestPapers()
        }
        .onChange(of: planner.isWorking) { _, isWorking in
            guard isWaiting, !isWorking else { return }
            isWaiting = false
            let name = StudyLibrary.cleanedSubjectName(trimmedSubject)
            if planner.plan(for: name) != nil { onMade(name) }
        }
    }

    /// Files that look like question papers are ticked to start with.
    private func suggestPapers() {
        guard papers.isEmpty else { return }
        let words = ["question", "paper", "pyq", "qp", "previous", "exam", "model"]
        papers = Set(subjectMaterials.filter { material in
            let title = material.title.lowercased()
            return words.contains { title.contains($0) } || StudyPapers.year(in: title) != nil
        }.map(\.id))
    }

    private var wellBackground: some View {
        RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).fill(DS.Colors.well)
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous).strokeBorder(DS.Colors.borderStrong, lineWidth: 1))
    }

    private func field<Content: View>(_ title: String, detail: String? = nil, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 7) {
            Text(title).font(DS.font(13, .medium)).foregroundColor(DS.Colors.textPrimary)
            content()
            if let detail { Text(detail).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary).fixedSize(horizontal: false, vertical: true) }
        }
    }
}

// MARK: - Following a plan

private struct PlanView: View {
    let plan: SavedStudyPlan
    @ObservedObject var planner: StudyPlanStore
    let onRemove: () -> Void

    /// Watched for the day it is, so "Today" moves on at midnight.
    @ObservedObject private var studyDays = StudyProgressStore.shared
    @State private var showsAllQuestions = false

    private var todayKey: String { studyDays.today }
    private var missed: Int { planner.missedCount(plan) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                if let error = planner.errorText { Text(error).font(DS.font(13)).foregroundColor(DS.Colors.warningText) }
                if missed > 0 {
                    HStack(spacing: 12) {
                        Text("\(missed) earlier \(missed == 1 ? "task is" : "tasks are") not ticked. Spread what is left over the days you have.")
                            .font(DS.font(13)).foregroundColor(DS.Colors.textSecondary)
                        Spacer()
                        WindowButton(title: "Re-spread", prominence: .primary) { planner.catchUp(plan.id) }
                    }
                    .dsCard(padding: 14, fill: DS.Colors.accentSubtle)
                }
                HStack(alignment: .top, spacing: 28) {
                    dayList.frame(maxWidth: .infinity, alignment: .topLeading)
                    sideColumn.frame(width: 290, alignment: .topLeading)
                }
            }
            .pageContent()
        }
    }

    private var dayList: some View {
        VStack(alignment: .leading, spacing: 0) {
            ForEach(plan.planDays, id: \.dayKey) { day in
                let isToday = day.dayKey == todayKey
                HStack(alignment: .top, spacing: 16) {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(isToday ? "Today" : day.date.formatted(.dateTime.weekday(.abbreviated)))
                            .font(DS.font(12, isToday ? .semibold : .regular)).foregroundColor(isToday ? DS.Colors.accentText : DS.Colors.textTertiary)
                        Text(day.date.formatted(.dateTime.day().month(.abbreviated)))
                            .font(DS.mono(12)).foregroundColor(DS.Colors.textSecondary)
                    }
                    .frame(width: 64, alignment: .leading)
                    VStack(alignment: .leading, spacing: 8) {
                        if day.tasks.isEmpty { Text("Free day").font(DS.font(13)).foregroundColor(DS.Colors.textTertiary) }
                        ForEach(day.tasks, id: \.self) { task in
                            PlanTaskToggle(title: task.title, isDone: plan.doneTaskIDs.contains(task.id(on: day.dayKey))) {
                                planner.setDone(task, on: day.dayKey, planID: plan.id, $0)
                            }
                        }
                    }
                    Spacer(minLength: 0)
                }
                .padding(.vertical, 11)
                .opacity(day.dayKey < todayKey ? 0.6 : 1)
                Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
            }
        }
    }

    /// How far along the plan is: the exam countdown and the ticks so far.
    private var summary: some View {
        let days = max(0, StudyDay.daysBetween(Date(), plan.examDate))
        let total = plan.planDays.reduce(0) { $0 + $1.tasks.count }
        let done = plan.planDays.reduce(0) { sum, day in sum + day.tasks.filter { plan.doneTaskIDs.contains($0.id(on: day.dayKey)) }.count }
        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                Text("\(days)").font(DS.mono(28, .semibold)).foregroundColor(DS.Colors.textPrimary)
                Text(days == 1 ? "day to the exam" : "days to the exam").font(DS.Text.body).foregroundColor(DS.Colors.textSecondary)
            }
            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Capsule().fill(DS.Colors.surface3)
                    Capsule().fill(DS.Colors.accent).frame(width: total == 0 ? 0 : max(4, proxy.size.width * CGFloat(done) / CGFloat(total)))
                }
            }
            .frame(height: 5)
            Text("\(done) of \(total) tasks done").font(DS.Text.callout).foregroundColor(DS.Colors.textTertiary)
            HStack(spacing: 6) {
                WindowButton(title: "Add to calendar", systemImage: "calendar") { exportCalendar() }
                    .help("Saves a calendar file you can open in Calendar or Google Calendar")
                WindowButton(title: "Delete", systemImage: "trash", prominence: .plain, action: onRemove)
                    .help("Delete this plan")
            }
            .padding(.top, 4)
        }
        .accessibilityElement(children: .contain)
    }

    private var sideColumn: some View {
        VStack(alignment: .leading, spacing: 20) {
            summary
            if !plan.questions.isEmpty {
                Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
                VStack(alignment: .leading, spacing: 10) {
                    Text("Marks by unit").font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary)
                    let weights = StudyPapers.unitWeights(plan.questions, units: plan.units)
                    let most = max(1, weights.first?.marks ?? 1)
                    ForEach(weights, id: \.unit) { entry in
                        VStack(alignment: .leading, spacing: 3) {
                            HStack {
                                Text(entry.unit).font(DS.font(12)).foregroundColor(DS.Colors.textSecondary).lineLimit(1)
                                Spacer()
                                Text("\(entry.marks)").font(DS.mono(12)).foregroundColor(DS.Colors.textTertiary)
                            }
                            GeometryReader { proxy in
                                Capsule().fill(DS.Colors.cool).frame(width: max(2, proxy.size.width * CGFloat(entry.marks) / CGFloat(most)))
                            }
                            .frame(height: 4)
                        }
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel("\(entry.unit), \(entry.marks) marks in past papers")
                    }
                    if plan.questions.contains(where: { $0.unit == nil }) {
                        WindowButton(title: planner.isWorking ? "Sorting" : "Sort the rest with AI", isEnabled: !planner.isWorking) { planner.sortQuestionsWithAI(plan.id) }
                            .help("Sends the question texts and unit names, about ₹0.03")
                    }
                }
                VStack(alignment: .leading, spacing: 10) {
                    Text("Asked most").font(DS.Text.headline).foregroundColor(DS.Colors.textPrimary)
                    ForEach(Array(plan.questions.prefix(showsAllQuestions ? 60 : 8).enumerated()), id: \.offset) { _, question in
                        VStack(alignment: .leading, spacing: 2) {
                            Text(question.text).font(DS.font(12)).foregroundColor(DS.Colors.textPrimary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                            Text(questionDetail(question)).font(DS.font(11)).foregroundColor(DS.Colors.textTertiary)
                        }
                    }
                    if plan.questions.count > 8 {
                        WindowButton(title: showsAllQuestions ? "Show fewer" : "Show all \(plan.questions.count)") { showsAllQuestions.toggle() }
                    }
                }
            }
        }
        .dsCard(padding: 18)
    }

    private func questionDetail(_ question: RepeatedQuestion) -> String {
        var parts = ["asked \(question.askedCount) \(question.askedCount == 1 ? "time" : "times")"]
        if let marks = question.marks { parts.append("\(marks) marks") }
        if !question.years.isEmpty { parts.append(question.years.joined(separator: ", ")) }
        return parts.joined(separator: ", ")
    }

    private func exportCalendar() {
        let text = StudyPlanProgress.calendarFile(subject: plan.subject, days: plan.planDays, examDate: plan.examDate)
        ThambiExport.save(text: text, suggestedName: "\(plan.subject) study plan.ics", type: UTType(filenameExtension: "ics") ?? .data)
    }
}

/// A task you tick. Amber when done, because it is your doing.
struct PlanTaskToggle: View {
    let title: String
    var detail: String? = nil
    let isDone: Bool
    let onChange: (Bool) -> Void

    var body: some View {
        Button { onChange(!isDone) } label: {
            HStack(alignment: .firstTextBaseline, spacing: 9) {
                Image(systemName: isDone ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 14)).foregroundColor(isDone ? DS.Colors.accent : DS.Colors.textTertiary)
                Text(title).font(DS.font(13)).foregroundColor(isDone ? DS.Colors.textTertiary : DS.Colors.textPrimary).strikethrough(isDone)
                    .fixedSize(horizontal: false, vertical: true)
                if let detail { Text(detail).font(DS.font(12)).foregroundColor(DS.Colors.textTertiary) }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .pointerCursor()
        .accessibilityLabel(title)
        .accessibilityValue(isDone ? "done" : "not done")
        .accessibilityAddTraits(.isToggle)
    }
}

/// Saving a file where the student chooses.
@MainActor
enum ThambiExport {
    /// A title as a file name, without its ending: nothing in it that a disk refuses or that leads to
    /// another folder.
    static func fileName(_ title: String) -> String {
        let refused = CharacterSet(charactersIn: "/\\:?*\"<>|").union(CharacterSet(charactersIn: "\u{0}"..."\u{1F}"))
        let clean = title.components(separatedBy: refused).joined(separator: " ")
            .trimmingCharacters(in: CharacterSet(charactersIn: ".").union(.whitespacesAndNewlines))
        var name = String(clean.prefix(80))
        // A disk takes 255 bytes, and a Tamil or Hindi letter can be six or more.
        while name.utf8.count > 200 { name.removeLast() }
        return name.isEmpty ? "Note" : name
    }

    /// A note as a PDF where the student chooses. What to say afterwards; nil when they changed their mind.
    static func savePDF(markdown: String, title: String) async -> String? {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.pdf]
        panel.canCreateDirectories = true
        panel.nameFieldStringValue = fileName(title) + ".pdf"
        guard panel.runModal() == .OK, let url = panel.url else { return nil }
        // A long note takes a moment to lay out.
        return await Task.detached(priority: .userInitiated) {
            guard let data = NotePDF.data(markdown: markdown, title: title), (try? data.write(to: url, options: .atomic)) != nil else { return "Couldn't save the file" }
            return "Saved"
        }.value
    }

    @discardableResult
    static func save(text: String, suggestedName: String, type: UTType) -> Bool {
        save(data: Data(text.utf8), suggestedName: suggestedName, type: type)
    }

    @discardableResult
    static func save(data: Data, suggestedName: String, type: UTType) -> Bool {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = suggestedName.replacingOccurrences(of: "/", with: "-")
        panel.allowedContentTypes = [type]
        guard panel.runModal() == .OK, let url = panel.url else { return false }
        do { try data.write(to: url, options: .atomic); return true } catch {
            NSAlert(error: error).runModal()
            return false
        }
    }
}
