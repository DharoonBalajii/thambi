//
//  StudyPlanStore.swift
//  leanring-buddy
//
//  Exam plans on this Mac: one per subject, with the exam date, the syllabus units, the past
//  papers chosen for it and what has been ticked off. The rules live in StudyPlanner.swift.
//
//  • Finding repeated questions and spreading the days is free and happens on this Mac.
//  • "Sort by unit with AI" is optional and one small call (about ₹0.03): the questions and unit
//    names go up, nothing else.
//

import Combine
import Foundation

nonisolated struct SavedStudyPlan: Codable, Identifiable, Equatable, Sendable {
    struct Day: Codable, Equatable, Sendable {
        var dayKey: String
        var tasks: [StudyPlanTask]
    }

    var id = UUID()
    var subject: String
    var examDate: Date
    var units: [String]
    var paperMaterialIDs: [UUID] = []
    var questions: [RepeatedQuestion] = []
    var days: [Day] = []
    var doneTaskIDs: Set<String> = []
    /// Every task ever ticked, so that ticking one again does not count as another review. Nil in
    /// plans saved before this was kept.
    var everTickedTaskIDs: Set<String>?
    var createdAt = Date()

    var planDays: [StudyPlanDay] {
        days.compactMap { day in
            StudyDay.date(fromKey: day.dayKey).map { StudyPlanDay(date: $0, dayKey: day.dayKey, tasks: day.tasks) }
        }
    }

    var weightedUnits: [(name: String, weight: Int)] {
        let weights = Dictionary(uniqueKeysWithValues: StudyPapers.unitWeights(questions, units: units).map { ($0.unit, $0.marks) })
        return units.map { ($0, weights[$0] ?? 0) }
    }

    func tasks(on dayKey: String) -> [StudyPlanTask] { days.first { $0.dayKey == dayKey }?.tasks ?? [] }

    var progress: (done: Int, total: Int) {
        let ids = days.flatMap { day in day.tasks.map { $0.id(on: day.dayKey) } }
        return (ids.filter(doneTaskIDs.contains).count, ids.count)
    }
}

@MainActor
final class StudyPlanStore: ObservableObject {
    static let shared = StudyPlanStore()

    @Published private(set) var plans: [SavedStudyPlan] = []
    @Published private(set) var isWorking = false
    @Published var errorText: String?

    private let library: StudyLibraryStore
    private var isLoaded = false
    /// False when there was no file, or a damaged one: no plans then does not mean that they were deleted.
    private(set) var fileWasRead = false

    init(library: StudyLibraryStore = .shared) { self.library = library }

    nonisolated private static var file: URL {
        StudyLibraryStore.baseDirectory.appendingPathComponent("Practice", isDirectory: true).appendingPathComponent("plans.json")
    }

    func loadIfNeeded() {
        guard !isLoaded else { return }
        isLoaded = true
        if let decoded = ThambiFiles.load([SavedStudyPlan].self, from: Self.file) {
            plans = decoded.sorted { $0.examDate < $1.examDate }
            fileWasRead = true
        }
    }

    private func save() {
        ThambiFiles.write(plans, to: Self.file)
        StudyReminder.shared.reschedule()
    }

    func plan(for subject: String) -> SavedStudyPlan? { plans.first { $0.subject == subject } }

    // MARK: Making a plan

    /// Reads the chosen papers and builds the plan. Free.
    func makePlan(subject: String, examDate: Date, units: [String], paperMaterialIDs: [UUID]) {
        guard !isWorking, !units.isEmpty else { return }
        guard StudyDay.daysBetween(Date(), examDate) >= 1 else {
            errorText = "Choose an exam date after today."
            return
        }
        isWorking = true
        errorText = nil
        let papers = library.materials.filter { paperMaterialIDs.contains($0.id) }
        Task {
            defer { isWorking = false }
            let found = await Task.detached(priority: .userInitiated) { () -> [PaperQuestion] in
                papers.flatMap { paper -> [PaperQuestion] in
                    // The file itself is read again: a paper's questions are told apart by its lines,
                    // and stored passages overlap (which would count a question twice).
                    let text = (try? StudyMaterialReader.read(URL(fileURLWithPath: paper.sourcePath), kind: paper.kind))?.pageTexts.joined(separator: "\n") ?? ""
                    return StudyPapers.questions(inPaperText: text, paperTitle: paper.title)
                }
            }.value
            let repeated = Array(StudyPapers.repeatedQuestions(found).prefix(60))
            var plan = SavedStudyPlan(subject: subject, examDate: Calendar.current.startOfDay(for: examDate), units: units, paperMaterialIDs: paperMaterialIDs)
            plan.questions = StudyUnits.matchByWords(repeated, units: units)
            plan.days = Self.days(StudyPlanBuilder.plan(units: plan.weightedUnits, today: Date(), examDate: examDate))
            if !papers.isEmpty, found.isEmpty {
                errorText = "No numbered questions were found in those papers, so every unit counts the same."
            }
            // Ticks on the same task and day survive a rebuilt plan.
            if let old = self.plan(for: subject) {
                plan.doneTaskIDs = old.doneTaskIDs
                plan.everTickedTaskIDs = old.everTickedTaskIDs
                plan.id = old.id
            }
            plans.removeAll { $0.subject == subject }
            plans.append(plan)
            plans.sort { $0.examDate < $1.examDate }
            save()
        }
    }

    /// One small AI call places the questions no unit name matched, then the days are re-spread.
    func sortQuestionsWithAI(_ planID: UUID) {
        guard !isWorking, let plan = plans.first(where: { $0.id == planID }), !plan.questions.isEmpty else { return }
        isWorking = true
        errorText = nil
        Task {
            defer { isWorking = false }
            do {
                let top = Array(plan.questions.prefix(40))
                let reply = try await StudyAI.complete(system: StudyPapers.unitMappingSystemPrompt, document: nil,
                                                       prompt: StudyPapers.unitMappingPrompt(questions: top, units: plan.units), maximumOutputTokens: 1_200)
                let mapped = StudyPapers.applyUnitMapping(reply.text, to: top, units: plan.units)
                change(planID) {
                    $0.questions = mapped + $0.questions.dropFirst(mapped.count)
                    $0.days = Self.days(StudyPlanProgress.catchUp(units: $0.weightedUnits, learned: StudyPlanProgress.learnedUnits(in: $0.planDays, done: $0.doneTaskIDs), today: Date(), examDate: $0.examDate))
                }
            } catch {
                errorText = StudyAI.friendlyError(error)
            }
        }
    }

    // MARK: Following it

    func setDone(_ task: StudyPlanTask, on dayKey: String, planID: UUID, _ isDone: Bool) {
        var countsAsReview = false
        change(planID) {
            countsAsReview = StudyPlanProgress.tick(task.id(on: dayKey), isDone: isDone, done: &$0.doneTaskIDs, everTicked: &$0.everTickedTaskIDs)
        }
        if countsAsReview { StudyProgressStore.shared.recordReview() }
    }

    /// Tasks ticked on the phone, or whose tick was taken back there (PhoneSyncMac.swift). The phone
    /// counts them for the streak itself.
    func takeFromPhone(_ actions: [SyncAction]) {
        var changed = plans
        for case .tick(let plan, let task, let done) in actions {
            guard let index = changed.firstIndex(where: { SyncID.text($0.id) == plan }) else { continue }
            _ = StudyPlanProgress.tick(task, isDone: done, done: &changed[index].doneTaskIDs, everTicked: &changed[index].everTickedTaskIDs)
        }
        guard changed != plans else { return }
        plans = changed
        save()
    }

    func missedCount(_ plan: SavedStudyPlan) -> Int {
        StudyPlanProgress.missed(in: plan.planDays, done: plan.doneTaskIDs, todayKey: StudyDay.key(for: Date())).count
    }

    /// Spreads what is left over the days that are left.
    func catchUp(_ planID: UUID) {
        change(planID) { plan in
            let learned = StudyPlanProgress.learnedUnits(in: plan.planDays, done: plan.doneTaskIDs)
            plan.days = Self.days(StudyPlanProgress.catchUp(units: plan.weightedUnits, learned: learned, today: Date(), examDate: plan.examDate))
        }
    }

    func remove(_ planID: UUID) {
        plans.removeAll { $0.id == planID }
        save()
    }

    /// Today's tasks across every plan whose exam is still ahead.
    var todaysTasks: [(plan: SavedStudyPlan, task: StudyPlanTask, isDone: Bool)] {
        let today = StudyDay.key(for: Date())
        return plans.filter { $0.examDate >= Calendar.current.startOfDay(for: Date()) }.flatMap { plan in
            plan.tasks(on: today).map { (plan, $0, plan.doneTaskIDs.contains($0.id(on: today))) }
        }
    }

    private static func days(_ days: [StudyPlanDay]) -> [SavedStudyPlan.Day] {
        days.map { SavedStudyPlan.Day(dayKey: $0.dayKey, tasks: $0.tasks) }
    }

    private func change(_ planID: UUID, _ edit: (inout SavedStudyPlan) -> Void) {
        guard let index = plans.firstIndex(where: { $0.id == planID }) else { return }
        edit(&plans[index])
        save()
    }
}
