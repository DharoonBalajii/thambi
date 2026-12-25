//
//  PhoneSyncMac.swift
//  leanring-buddy
//
//  This Mac's side of "Send to my phone": hands the flashcards, notes, exam plans and study days to
//  PhoneSync.swift, and puts into the stores what came back. What comes from the phone is not a
//  review of this Mac, so nothing here counts for the streak a second time.
//

import Combine
import Foundation

@MainActor
final class PhoneSyncMac: PhoneSyncPlace {
    var onChange: () -> Void = {}

    private let library = StudyLibraryStore.shared
    private let practice = StudyPracticeStore.shared
    private let planner = StudyPlanStore.shared
    private let progress = StudyProgressStore.shared
    /// The files themselves and not the library's list: a note that is missing from the list is not deleted.
    private let notes = PhoneSyncNotes(folder: StudyLibraryStore.notesDirectory)
    private var changes: AnyCancellable?

    init() {
        // The library's list changes whenever a note was saved or deleted. PhoneSync waits until it has
        // been quiet for a moment.
        changes = Publishers.MergeMany(
            practice.$cards.dropFirst().map { _ in }.eraseToAnyPublisher(),
            planner.$plans.dropFirst().map { _ in }.eraseToAnyPublisher(),
            progress.$reviewsByDay.dropFirst().map { _ in }.eraseToAnyPublisher(),
            progress.$minutesByDay.dropFirst().map { _ in }.eraseToAnyPublisher(),
            library.$materials.dropFirst().map { _ in }.eraseToAnyPublisher()
        ).sink { [weak self] in self?.onChange() }
    }

    func prepare() async {
        practice.loadIfNeeded()
        planner.loadIfNeeded()
        await library.waitUntilLoaded()
    }

    var cardsWereRead: Bool { practice.fileWasRead }
    var plansWereRead: Bool { planner.fileWasRead }
    var hasNotesFolder: Bool { notes.exists }

    // MARK: - What is here

    func snapshot(_ kinds: Set<SyncGroup>, state: SyncState) -> SyncSnapshot {
        var here = SyncSnapshot()
        if kinds.contains(.cards) { here.cards = practice.cards.map { SyncCard($0) } }
        if kinds.contains(.notes) { here.notes = notes.notes(known: Set(state.notes.values), beingEdited: library.noteBeingEdited) }
        if kinds.contains(.plans) {
            here.plans = plans(state)
            here.days = SyncDay.own(device: state.device, reviews: progress.reviewsByDay, minutes: progress.minutesByDay)
        }
        return here
    }

    /// Nil when a plan that was sent can't be put into words any more: it must not look deleted.
    private func plans(_ state: SyncState) -> [SyncLocalPlan]? {
        var plans: [SyncLocalPlan] = []
        for plan in planner.plans {
            let local = SyncLocalPlan(id: plan.id, subject: plan.subject, examDate: StudyDay.key(for: plan.examDate), units: plan.units,
                                      days: plan.days.map { ($0.dayKey, $0.tasks) }, questions: plan.questions, doneTaskIDs: plan.doneTaskIDs, createdAt: plan.createdAt)
            if let local { plans.append(local) } else if state.items[SyncItem.key(.plan, SyncID.text(plan.id))] != nil { return nil }
        }
        return plans
    }

    // MARK: - What came back

    func perform(_ actions: [SyncAction]) throws -> [String: String] {
        guard !actions.isEmpty else { return [:] }
        // The notes first: only they can fail. The library hears of every file that did change.
        defer { library.notesChangedBySync(written: notes.changes.written.map { ($0.file, $0.before) }, removed: notes.changes.removed) }
        let otherNames = try notes.perform(actions)
        practice.takeFromPhone(actions)
        planner.takeFromPhone(actions)
        return otherNames
    }

    func isSaved() -> Bool { ThambiFiles.finishWrites() }

    func keep(_ scan: SyncScan) async -> PhoneSyncScanResult {
        let file = PhoneSyncScan.file(for: scan, in: StudyLibraryStore.baseDirectory.appendingPathComponent("From phone", isDirectory: true))
        let result = await Task.detached(priority: .utility) { PhoneSyncScan.write(scan, to: file) }.value
        guard result == .kept else { return result }
        await library.waitUntilLoaded()
        let subject = StudyLibrary.cleanedSubjectName(scan.subject ?? "")
        let known = library.subjects.first { $0.caseInsensitiveCompare(subject) == .orderedSame }
        // The pages were read and drawn above, so what fails here is the disk: they come again.
        return await library.take(file, subject: known ?? subject) ? .kept : .notSaved
    }

    func show(_ days: [SyncDay]) { progress.showOtherDevices(days) }
}

extension PhoneSync {
    static let shared: PhoneSync = {
        let sync = PhoneSync(place: PhoneSyncMac(), transport: PhoneSyncCloud(token: { ThambiKeychain.read(.thambiCloud) }),
                             file: StudyLibraryStore.baseDirectory.appendingPathComponent("Sync", isDirectory: true).appendingPathComponent("state.json"),
                             defaults: .standard)
        // Through private mode, so that its switches show the same.
        sync.switchOff = { PrivateModeControl.shared.set(.phoneSync, open: false) }
        sync.onStopped = { PrivateModeControl.shared.notice = PhoneSyncRules.text(of: $0) }
        return sync
    }()
}
