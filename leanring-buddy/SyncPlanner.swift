//
//  SyncPlanner.swift
//  leanring-buddy
//
//  What this computer sends to the phone, and what it does with what comes back. Only decisions:
//  the engine reads the stores, talks to Thambi Cloud and carries the actions out. SyncPlanner.cs
//  on Windows decides the same, and both are tested with the cases in Tests/fixtures/sync/planner.json.
//
//  One run of the engine:
//    1. `changes(afterFetch: false)`, save its state, then push `nextBatch` until it is empty,
//       giving every answer to `sent`.
//    2. Fetch from `state.fetchFrom` and give each page to `apply` until its `next` is nil.
//    3. `changes(afterFetch: true)` and push again: notes and exams that both sides had wait for
//       the fetch, because the phone may have written in them too.
//  Take the snapshot anew for every call, and carry out the actions right after it with nothing in
//  between, so that nothing the student does meanwhile is overwritten. Save the new state only when
//  every action worked: otherwise the same page has to come again.
//
//  • The stores do not note edits. The text of every item is compared with the hash of what both
//    sides had last (its mark). A new hash is a change, an id that is gone is a deletion, and the
//    moment it was noticed is saved, so an edit made on a train keeps its real time.
//  • Without a mark nothing is ever deleted, on either side. A missing or damaged state file starts
//    again with a full fetch and only adds.
//  • A note's text is never thrown away: the version that loses is kept beside the other, and a note
//    that was written in on one side and deleted on the other comes back or goes to the Trash.
//
//  Pure Foundation, no files, no network, so it can be unit-tested on its own.
//

import Foundation

// MARK: - What this computer has

/// The three switches under "Send to my phone".
nonisolated enum SyncGroup: String, CaseIterable, Sendable {
    case cards, notes, plans

    init?(ofKey key: String) {
        guard let kind = SyncItem.parts(ofKey: key)?.kind else { return nil }
        self.init(kind)
    }

    /// Nil for scanned pages, which come in whatever is switched on, and for what only the phone keeps.
    init?(_ kind: SyncKind) {
        switch kind {
        case .card: self = .cards
        case .document: self = .notes
        case .exam, .plan, .tick, .day: self = .plans
        case .scanPage, .readingPlace: return nil
        }
    }
}

/// One Markdown file in the notes folder.
nonisolated struct SyncNote: Equatable, Sendable {
    /// The file's name without ".md".
    var title: String
    var text: String
    /// When the file was last changed.
    var modified: Int64
    /// The Notes page has edits in it that are not saved yet.
    var isBeingEdited = false
}

/// An exam plan of this computer with its ticks.
nonisolated struct SyncLocalPlan: Equatable, Sendable {
    var plan: SyncPlan
    /// Ticked tasks, in the words they are sent in.
    var done: Set<String>
    var created: Int64
    /// This computer's own id of every task, by the words it is sent in. They differ only when a
    /// unit's name was too long.
    var taskIDs: [String: String]

    /// Nil for a plan without a subject or a real exam date.
    init?(id: UUID, subject: String, examDate: String, units: [String], days: [(day: String, tasks: [StudyPlanTask])], questions: [RepeatedQuestion],
          doneTaskIDs: Set<String>, createdAt: Date) {
        guard let plan = SyncPlan(id: id, subject: subject, examDate: examDate, units: units, days: days, questions: questions) else { return nil }
        self.plan = plan
        done = Set(doneTaskIDs.compactMap(SyncTick.task))
        created = SyncTime.milliseconds(createdAt)
        taskIDs = [:]
        for own in days.flatMap({ day in day.tasks.map { $0.id(on: day.day) } }) + doneTaskIDs.sorted() {
            if let task = SyncTick.task(own), taskIDs[task] == nil { taskIDs[task] = own }
        }
    }
}

/// Everything on this computer that can go to the phone. A part is nil when its switch is off or its
/// store could not be read. That is not the same as empty: nil never looks like a deletion.
nonisolated struct SyncSnapshot: Equatable, Sendable {
    var cards: [SyncCard]?
    var notes: [SyncNote]?
    var plans: [SyncLocalPlan]?
    /// This computer's own study days (`SyncDay.own`). They go with the plans.
    var days: [SyncDay] = []

    func has(_ group: SyncGroup) -> Bool {
        switch group {
        case .cards: return cards != nil
        case .notes: return notes != nil
        case .plans: return plans != nil
        }
    }
}

// MARK: - What is remembered between runs

/// Why the server did not take an item. It is not sent again until the item changes or, when there
/// was no space, until some is free.
nonisolated enum SyncRefusal: String, CaseIterable, Sendable {
    /// Thambi Cloud is full for this student.
    case space
    /// The item is too long.
    case size
    /// An empty card, or something the server could not read.
    case unfit
}

/// The file `Sync/state.json`.
nonisolated struct SyncState: Equatable, Sendable {
    /// A change of this computer that the other side does not have yet.
    struct Change: Equatable, Sendable {
        /// Of the text it was changed to. Empty when it was deleted.
        var hash: String
        var at: Int64
        var refusal: SyncRefusal?
    }

    /// What both sides had last.
    struct Mark: Equatable, Sendable {
        /// Of the text on this computer that says the same as the copy on the server. Empty when
        /// there is no copy there, "?" when there is one and nothing here to compare it with.
        var hash = ""
        var updatedAt: Int64 = 0
        var rev = 0
        /// The copy itself, for exams (this computer changes only two of its fields) and ticks (their
        /// id does not say which task it is).
        var body: String?
        /// Of a text that was sent and has no answer yet: the server may have it or not.
        var sent: String?
        var change: Change?

        var isThere: Bool { !hash.isEmpty || sent != nil }
    }

    enum Progress: String, Sendable {
        /// Everything on the server is being fetched once, and nothing is sent or deleted before that.
        case catchingUp = "catching_up"
        case met
        /// Switched off, and its items are still being deleted from the server.
        case leaving
    }

    /// Pages of one scan seen so far. The pictures stay on the server until all pages are there.
    struct Scan: Equatable, Sendable {
        var pages: Int
        var have: Set<Int>
        /// The server's number of the first of them.
        var from: Int
        var at: Int64

        var isComplete: Bool { have.count == pages }
    }

    /// This computer's own 8 letters and digits. Keep them in the settings too: with new ones after a
    /// damaged file every study day would count twice.
    var device: String
    /// 0 until the server has said one.
    var epoch = 0
    /// Everything up to this number of the server has been taken in.
    var rev = 0
    var groups: [SyncGroup: Progress] = [:]
    /// By `SyncItem.key`.
    var items: [String: Mark] = [:]
    /// The file name (without ".md") of every note, by its id.
    var notes: [String: String] = [:]
    /// Study days of the student's other devices, by id. The streak counts them too.
    var otherDays: [String: SyncDay] = [:]
    var scans: [String: Scan] = [:]
    /// Notes changed on the phone while they were being edited here, with the number to fetch again.
    var waiting: [String: Int] = [:]
    /// How full the server was when it refused something for space.
    var fullAt: Int?

    /// During one fetch only, not saved: the pages in memory, the scans already handed over, and the
    /// scans whose pages were asked for a second time.
    fileprivate(set) var pictures: [String: [Int: SyncScanPage]] = [:]
    fileprivate(set) var handedOver: Set<String> = []
    fileprivate(set) var askedAgain: Set<String> = []

    init(device: String, epoch: Int = 0) {
        self.device = device
        self.epoch = epoch
    }

    /// Where the next fetch starts.
    var fetchFrom: Int {
        let again = Array(waiting.values) + scans.values.filter(\.isComplete).map(\.from)
        return max(0, min(rev, (again.min() ?? Int.max) - 1))
    }

    /// How many changes could not be sent, by reason, for the line under the switches.
    var notSent: [SyncRefusal: Int] {
        items.values.reduce(into: [:]) { counts, mark in
            if let refusal = mark.change?.refusal { counts[refusal, default: 0] += 1 }
        }
    }
}

// MARK: - What comes out

/// What the engine does on this computer.
nonisolated enum SyncAction: Equatable, Sendable {
    /// Add this card, or replace the one with its id (`SyncCard.studyCard(replacing:)`). It is not a
    /// review of this computer, so it does not count for the streak here.
    case putCard(SyncCard)
    case removeCard(id: String)
    /// Tick this computer's task of this plan, or take the tick back. Does not count as a review either.
    case tick(plan: String, task: String, done: Bool)
    /// Write the note's file. `replacing` is the title of the file that holds it now: when it is
    /// another title the file is renamed first. Without it the file is new, and no file has the name.
    case writeNote(title: String, text: String, replacing: String?)
    /// The note was changed on both sides: keep this version in a new file.
    case keepCopy(title: String, text: String)
    /// Move the note's file to the Trash or the Recycle Bin.
    case trashNote(title: String)
    /// Put these pages into the library as one PDF, then call `SyncPlanner.scanDone`.
    case takeScan(SyncScan)
}

nonisolated struct SyncScan: Equatable, Sendable {
    var id: String
    var title: String
    var subject: String?
    var pages: [Data]
}

/// What is left to send, and the state to save.
nonisolated struct SyncSending: Equatable, Sendable {
    fileprivate(set) var state: SyncState
    /// In the order it is sent.
    fileprivate(set) var left: [SyncItem]

    /// The next push: up to 200 items and 1.2 MB.
    var nextBatch: [SyncItem] {
        var bytes = 0
        return Array(left.prefix(SyncLimits.itemsPerPush).prefix { item in
            bytes += item.pushed.utf8.count + 1
            return bytes <= SyncLimits.bytesPerPush
        })
    }
}

/// What to do after one page of a fetch or one answer to a push.
nonisolated struct SyncStep: Equatable, Sendable {
    var state: SyncState
    var actions: [SyncAction]
    /// Fetch again from here; nil when the fetch is complete.
    var next: Int?
    /// The student's synced data was deleted from another device: turn sending off and say so. The
    /// state starts again, and nothing is deleted here.
    var wasDeletedElsewhere = false
}

// MARK: - The planner

nonisolated enum SyncPlanner {

    /// What to send now. Call it once before the fetch and once after it (`afterFetch`).
    static func changes(in snapshot: SyncSnapshot, state: SyncState, now: Int64, afterFetch: Bool, newID: @escaping () -> String = SyncID.new) -> SyncSending {
        var work = SyncWork(snapshot: snapshot, state: state, now: now, newID: newID)
        let left = work.changes(afterFetch: afterFetch)
        return SyncSending(state: work.state, left: left)
    }

    /// The server's answer to one push.
    static func sent(_ batch: [SyncItem], answer: SyncPushReply, sending: SyncSending, snapshot: SyncSnapshot, now: Int64,
                     newID: @escaping () -> String = SyncID.new) -> (sending: SyncSending, actions: [SyncAction]) {
        var work = SyncWork(snapshot: snapshot, state: sending.state, now: now, newID: newID)
        let left = work.sent(batch, answer: answer, left: sending.left)
        return (SyncSending(state: work.state, left: left), work.actions)
    }

    /// One page of a fetch that was asked for with `since`.
    static func apply(_ reply: SyncPullReply, since: Int, state: SyncState, snapshot: SyncSnapshot, now: Int64, newID: @escaping () -> String = SyncID.new) -> SyncStep {
        if state.epoch != 0, reply.epoch != 0, reply.epoch != state.epoch {
            return SyncStep(state: startAgain(state, epoch: reply.epoch), actions: [], next: nil, wasDeletedElsewhere: true)
        }
        var work = SyncWork(snapshot: snapshot, state: state, now: now, newID: newID)
        let next = work.apply(reply, since: since)
        return SyncStep(state: work.state, actions: work.actions, next: next)
    }

    /// After a 409, or when the student deleted the synced data here: everything is unknown again.
    static func startAgain(_ state: SyncState, epoch: Int) -> SyncState { SyncState(device: state.device, epoch: epoch) }

    /// "Sync now": try again what had no space.
    static func tryAgain(_ state: SyncState) -> SyncState {
        var state = state
        state.forgetSpaceRefusals()
        return state
    }

    /// The pages of this scan are in the library: delete them from the server. With `remove` false
    /// (a page is not a real picture) they are only left alone; the server drops them after 14 days.
    static func scanDone(_ id: String, state: SyncState, now: Int64, remove: Bool = true) -> SyncState {
        var state = state
        guard let scan = state.scans.removeValue(forKey: id), remove else { return state }
        for page in scan.have {
            let item = SyncItem(kind: .scanPage, id: SyncID.page(page, ofScan: id), updatedAt: scan.at)
            state.items[item.key] = SyncState.Mark(hash: "?", updatedAt: scan.at, rev: scan.from, change: .init(hash: "", at: max(now, scan.at + 1)))
        }
        return state
    }

    /// The student turned a switch off and wants its items deleted from Thambi Cloud too. They go
    /// with the next `changes`; everything on this computer stays.
    static func withdraw(_ group: SyncGroup, state: SyncState, now: Int64) -> SyncState {
        var state = state
        state.groups[group] = .leaving
        for (key, mark) in state.items where SyncGroup(ofKey: key) == group {
            var mark = mark
            mark.change = .init(hash: "", at: max(now, mark.updatedAt + 1))
            // An exam with a time or a syllabus from the phone is the student's own by now.
            let isTheirs = mark.body.flatMap { SyncExam.decode(id: String(key.dropFirst(5)), body: $0) }?.hasMore == true && key.hasPrefix("exam/")
            state.items[key] = mark.isThere && !isTheirs ? mark : nil
        }
        return state
    }
}

nonisolated private extension SyncState {
    mutating func forgetSpaceRefusals() {
        fullAt = nil
        for (key, mark) in items where mark.change?.refusal == .space { items[key]?.change?.refusal = nil }
    }
}

/// The state being worked on in one call.
nonisolated private struct SyncWork {
    var state: SyncState
    var actions: [SyncAction] = []
    let snapshot: SyncSnapshot
    let now: Int64
    let newID: () -> String
    let cards: [String: SyncCard]
    let plans: [String: SyncLocalPlan]
    let days: [String: SyncDay]
    /// By title in small letters: on both computers "Cells.md" and "cells.md" are one file.
    let notes: [String: SyncNote]
    let noteHashes: [String: String]
    /// Names given to copies in this call, in small letters.
    var copies: Set<String> = []

    init(snapshot: SyncSnapshot, state: SyncState, now: Int64, newID: @escaping () -> String) {
        self.snapshot = snapshot
        self.state = state
        self.now = now
        self.newID = newID
        cards = Dictionary((snapshot.cards ?? []).map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        plans = Dictionary((snapshot.plans ?? []).map { ($0.plan.id, $0) }, uniquingKeysWith: { first, _ in first })
        days = Dictionary(snapshot.days.filter { $0.device == state.device }.map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        notes = Dictionary((snapshot.notes ?? []).map { ($0.title.lowercased(), $0) }, uniquingKeysWith: { first, _ in first })
        noteHashes = notes.mapValues { SyncNotes.hash(SyncNotes.document(title: $0.title, file: $0.text)) }
    }

    // MARK: Comparing

    private func isMet(_ kind: SyncKind) -> Bool { SyncGroup(kind).map { state.groups[$0] == .met } ?? false }

    /// Remembers a mark, or forgets the item when neither side has it.
    private mutating func keep(_ mark: SyncState.Mark, _ key: String) { state.items[key] = mark.isThere || mark.change != nil ? mark : nil }

    /// Compares this computer's text with what both sides had last, and remembers a change with its
    /// time. The hash is empty when this computer does not have the item.
    private mutating func weigh(_ key: String, _ hash: String, madeAt: Int64?, body: String? = nil) {
        var mark = state.items[key] ?? SyncState.Mark()
        if mark.hash == hash, mark.sent == nil {
            mark.change = nil
        } else if mark.change?.hash != hash {
            // The time the store knows, when that is after everything known before. Always after what
            // both sides had, also when this computer's clock is behind the phone's.
            let before = max(mark.updatedAt, mark.change?.at ?? mark.updatedAt)
            let made = madeAt.flatMap { $0 > before && $0 <= now ? $0 : nil } ?? now
            mark.change = SyncState.Change(hash: hash, at: max(made, mark.updatedAt + 1))
        }
        if mark.body == nil { mark.body = body }
        keep(mark, key)
    }

    private enum Verdict {
        /// Both say the same, or there is nothing new over there.
        case same
        /// Changed on both sides, and this computer's change is the later one.
        case ours
        case theirs
        /// Changed on both sides, and theirs is the later one.
        case theirsOverOurs
    }

    /// Whose copy counts, and the new mark. `theirs` and `ours` are hashes, empty when that side does
    /// not have the item.
    private mutating func judge(_ remote: SyncItem, theirs: String, ours: String, madeAt: Int64?, body: String? = nil) -> Verdict {
        let known = state.items[remote.key]
        var mark = SyncState.Mark(hash: theirs, updatedAt: remote.updatedAt, rev: remote.rev, body: body)
        defer { keep(mark, remote.key) }
        if theirs == ours { return .same }
        if let known, isOld(remote, theirs, known) {
            // A change made here stays, and comes after it.
            if known.rev == remote.rev { mark.hash = known.hash }
            mark.change = known.change.map { .init(hash: $0.hash, at: max($0.at, remote.updatedAt + 1), refusal: $0.refusal) }
            return .same
        }
        var changed: Int64?
        if known != nil {
            weigh(remote.key, ours, madeAt: madeAt)
            changed = state.items[remote.key]?.change?.at
        } else if !ours.isEmpty {
            // Not seen before on this computer (the state was lost): without a time of its own the
            // other copy counts, but a deletion never does.
            changed = madeAt.map { min($0, now) } ?? (isMet(remote.kind) ? now : 0)
            if theirs.isEmpty { changed = max(changed ?? 0, remote.updatedAt + 1) }
        }
        guard let changed else { return .theirs }
        guard changed > remote.updatedAt else { return .theirsOverOurs }
        mark.change = SyncState.Change(hash: ours, at: changed, refusal: known?.change?.hash == ours ? known?.change?.refusal : nil)
        return .ours
    }

    /// True when both sides had this copy already, or this computer sent it itself.
    private func isOld(_ remote: SyncItem, _ theirs: String, _ known: SyncState.Mark) -> Bool {
        if remote.rev != 0, remote.rev == known.rev { return true }
        // A tick only says yes or no: the same answer given again later counts as a new one.
        if remote.kind == .tick { return remote.updatedAt <= known.updatedAt }
        return theirs.isEmpty ? !known.isThere : theirs == known.hash || theirs == known.sent
    }

    /// The copy of something only this computer writes: remembered, and written over when it differs.
    private mutating func remember(_ remote: SyncItem, theirs: String, ours: String, body: String? = nil) {
        var mark = SyncState.Mark(hash: theirs, updatedAt: remote.updatedAt, rev: remote.rev, body: body, change: state.items[remote.key]?.change)
        // Deleted over there (the switch was off for a while): it goes there again.
        if mark.change == nil, theirs.isEmpty, !ours.isEmpty { mark.change = SyncState.Change(hash: ours, at: now) }
        if mark.change?.hash == theirs { mark.change = nil }
        if let at = mark.change?.at { mark.change?.at = max(at, remote.updatedAt + 1) }
        keep(mark, remote.key)
    }

    // MARK: What to send

    mutating func changes(afterFetch: Bool) -> [SyncItem] {
        for group in SyncGroup.allCases {
            if !snapshot.has(group) {
                // Off, or not readable just now. What the phone changes meanwhile passes by, so it is
                // all fetched again later.
                if state.groups[group] != .leaving { state.groups[group] = nil }
            } else if state.groups[group] == .met, !storeWasLost(group) {
                continue
            } else if state.groups[group] == .catchingUp {
                if afterFetch { state.groups[group] = .met }
            } else {
                // Switched on. In the middle of a run this waits for the next one: the fetch that has
                // just been did not begin at the start.
                state.groups[group] = .catchingUp
                state.rev = 0
            }
        }
        // A scan that never became complete is gone from the server after 14 days.
        state.scans = state.scans.filter { $0.value.at > now - 15 * 86_400_000 }

        if state.groups[.cards] == .met { weighCards() }
        if state.groups[.notes] == .met { weighNotes() }
        if state.groups[.plans] == .met { weighPlans() }

        var left: [SyncItem] = []
        for (key, mark) in state.items {
            guard let change = mark.change, change.refusal == nil, let (kind, id) = SyncItem.parts(ofKey: key) else { continue }
            var item = SyncItem(kind: kind, id: id, updatedAt: change.at)
            if let group = SyncGroup(kind), state.groups[group] != .met {
                // Only deletions that the student asked for go while a kind is switched off.
                guard state.groups[group] == .leaving, change.hash.isEmpty else { continue }
            } else if kind == .exam || kind == .document, mark.isThere, !afterFetch || state.waiting[key] != nil {
                // The phone may have written in it too, and the server keeps only the later text.
                continue
            }
            if !change.hash.isEmpty {
                guard let body = body(kind, id, mark) else { continue }
                guard body.utf8.count <= SyncLimits.bodyBytes, SyncText.quotedBytes(body) < SyncLimits.bytesPerPush - 1000 else {
                    state.items[key]?.change?.refusal = .size
                    continue
                }
                item.body = body
                state.items[key]?.sent = change.hash
            }
            left.append(item)
        }
        for group in SyncGroup.allCases where state.groups[group] == .leaving && !left.contains(where: { SyncGroup($0.kind) == group }) {
            state.groups[group] = nil
        }
        // Deleted notes first, then short ones: when space runs out it runs out on the longest.
        func place(_ item: SyncItem) -> (Int, Int, String) {
            (SyncKind.allCases.firstIndex(of: item.kind)!, item.kind == .document ? item.body?.utf8.count ?? 0 : 0, item.id)
        }
        return left.map { (place($0), $0) }.sorted { $0.0 < $1.0 }.map(\.1)
    }

    /// The text to send for an item of this computer.
    private func body(_ kind: SyncKind, _ id: String, _ mark: SyncState.Mark) -> String? {
        switch kind {
        case .card: return cards[id]?.encode()
        case .document: return state.notes[id].flatMap { notes[$0.lowercased()] }.map { SyncNotes.document(title: $0.title, file: $0.text) }
        case .plan: return plans[id]?.plan.encode()
        case .exam:
            guard let plan = plans[String(id.dropFirst(5))]?.plan else { return nil }
            var exam = SyncExam(of: plan)
            if let there = mark.body.flatMap({ SyncExam.decode(id: id, body: $0) }) { (exam.topics, exam.others) = (there.topics, there.others) }
            return exam.encode()
        case .tick:
            guard var tick = mark.body.flatMap({ SyncTick.decode(id: id, body: $0) }), let local = plans[tick.plan] else { return nil }
            tick.done = local.done.contains(tick.task)
            return tick.encode()
        case .day: return days[id]?.encode()
        case .scanPage, .readingPlace: return nil
        }
    }

    /// Thambi deletes cards and notes one at a time. When many are gone at once and not one is left,
    /// their file was damaged or their folder is gone: the phone keeps them and they come back.
    private mutating func storeWasLost(_ group: SyncGroup) -> Bool {
        let kind: SyncKind, limit: Int
        switch group {
        case .cards: (kind, limit) = (.card, 20)
        case .notes: (kind, limit) = (.document, 5)
        case .plans: return false
        }
        var gone: [String] = []
        for (key, mark) in state.items where mark.isThere && mark.change?.hash != "" {
            guard let (itsKind, id) = SyncItem.parts(ofKey: key), itsKind == kind else { continue }
            if kind == .card ? cards[id] != nil : state.notes[id].map({ notes[$0.lowercased()] != nil }) ?? false { return false }
            gone.append(id)
        }
        guard gone.count >= limit else { return false }
        for id in gone {
            state.items[SyncItem.key(kind, id)] = nil
            if kind == .document { state.notes[id] = nil }
        }
        return true
    }

    private mutating func weighCards() {
        for card in cards.values {
            let key = SyncItem.key(.card, card.id)
            weigh(key, card.hash, madeAt: madeAt(card))
            if !card.fits, state.items[key]?.change != nil { state.items[key]?.change?.refusal = .unfit }
        }
        weighMissing(.card, from: Set(cards.keys))
    }

    /// A card that was only reviewed was changed when it was reviewed. A new one when it was made.
    private func madeAt(_ card: SyncCard) -> Int64? {
        guard let mark = state.items[SyncItem.key(.card, card.id)], !mark.hash.isEmpty else { return max(card.created, card.lastReview ?? card.created) }
        return mark.hash.prefix(20) == card.hash.prefix(20) ? card.lastReview : nil
    }

    private mutating func weighMissing(_ kind: SyncKind, from own: Set<String>) {
        for key in Array(state.items.keys) {
            if let (itsKind, id) = SyncItem.parts(ofKey: key), itsKind == kind, !own.contains(id) { weigh(key, "", madeAt: nil) }
        }
    }

    private mutating func weighPlans() {
        for local in plans.values {
            weigh(SyncItem.key(.exam, SyncID.exam(ofPlan: local.plan.id)), Self.hash(examOf: local), madeAt: local.created)
            weigh(SyncItem.key(.plan, local.plan.id), SyncText.hash(local.plan.encode()), madeAt: local.created)
            for task in local.done {
                let tick = SyncTick(plan: local.plan.id, task: task, done: true)
                weigh(SyncItem.key(.tick, tick.id), SyncText.hash(tick.encode()), madeAt: nil, body: tick.encode())
            }
        }
        for (key, mark) in state.items {
            guard let (kind, id) = SyncItem.parts(ofKey: key) else { continue }
            if kind == .tick {
                guard var tick = mark.body.flatMap({ SyncTick.decode(id: id, body: $0) }), let local = plans[tick.plan] else {
                    weigh(key, "", madeAt: nil)
                    continue
                }
                // Taking a tick back is written down, not deleted: an old tick of a phone that was off
                // for a month must not come back.
                tick.done = local.done.contains(tick.task)
                if !tick.done { weigh(key, SyncText.hash(tick.encode()), madeAt: nil) }
            } else if kind == .exam, plans[String(id.dropFirst(5))] == nil {
                // An exam the student added something to on the phone is theirs now.
                if mark.body.flatMap({ SyncExam.decode(id: id, body: $0) })?.hasMore == true { state.items[key] = nil } else { weigh(key, "", madeAt: nil) }
            }
        }
        weighMissing(.plan, from: Set(plans.keys))
        // Days are never deleted: a day that is no longer kept here still counts.
        for row in days.values { weigh(SyncItem.key(.day, row.id), SyncText.hash(row.encode()), madeAt: nil) }
    }

    /// Only of the two fields this computer writes.
    private static func hash(examOf local: SyncLocalPlan) -> String { SyncText.hash(SyncExam(of: local.plan).encode()) }

    // MARK: Notes and their files

    private mutating func weighNotes() {
        followRenames()
        let named = Set(state.notes.values.map { $0.lowercased() })
        for title in notes.keys.sorted() where !named.contains(title) { state.notes[newID()] = notes[title]!.title }
        for (id, title) in state.notes {
            let key = SyncItem.key(.document, id)
            weigh(key, noteHashes[title.lowercased()] ?? "", madeAt: notes[title.lowercased()]?.modified)
            if state.items[key] == nil { state.notes[id] = nil }
        }
    }

    /// A file that is gone and a new file with the same text under its heading are one note.
    private mutating func followRenames() {
        var gone: [String: [String]] = [:], new: [String: [String]] = [:]
        for (id, title) in state.notes {
            if let note = notes[title.lowercased()] { state.notes[id] = note.title; continue }
            guard let mark = state.items[SyncItem.key(.document, id)] else { continue }
            let hash = mark.change.flatMap { $0.hash.isEmpty ? nil : $0.hash } ?? mark.hash
            gone[String(hash.suffix(20)), default: []].append(id)
        }
        let named = Set(state.notes.values.map { $0.lowercased() })
        for (title, hash) in noteHashes where !named.contains(title) { new[String(hash.suffix(20)), default: []].append(title) }
        for (text, ids) in gone where text != SyncNotes.noText && ids.count == 1 {
            if let titles = new[text], titles.count == 1 { state.notes[ids[0]] = notes[titles[0]]!.title }
        }
    }

    /// The file that holds this note, if there is one.
    private mutating func ownNote(_ remote: SyncItem) -> SyncNote? {
        if let title = state.notes[remote.id] { return notes[title.lowercased()] }
        // The first time, a file that is already here is taken for the same note instead of making a
        // second one: the same text, the same text under another heading, or else the same title.
        guard let document = remote.body, !isMet(.document), state.items[remote.key] == nil else { return nil }
        let named = Set(state.notes.values.map { $0.lowercased() }), hash = SyncNotes.hash(document), title = SyncNotes.title(of: document).lowercased()
        let free = notes.keys.filter { !named.contains($0) }.sorted()
        guard let found = free.first(where: { noteHashes[$0] == hash })
            ?? free.first(where: { hash.suffix(20) != SyncNotes.noText && noteHashes[$0]!.suffix(20) == hash.suffix(20) })
            ?? free.first(where: { $0 == title }) else { return nil }
        state.notes[remote.id] = notes[found]!.title
        return notes[found]
    }

    /// The file name for a note from the phone. A file that is called like its heading follows the
    /// heading; any other keeps its name.
    private func title(for document: String, id: String, note: SyncNote?) -> String {
        let heading = SyncNotes.heading(of: document)
        if let note {
            let own = SyncNotes.heading(of: note.text)
            guard let heading, heading != own ?? note.title, own.map(SyncNotes.fileTitle) ?? note.title == note.title else { return note.title }
        }
        return freeTitle(SyncNotes.title(of: document), for: id)
    }

    /// A file name no other note has.
    private func freeTitle(_ title: String, for id: String?) -> String {
        let own = id.flatMap { state.notes[$0]?.lowercased() }
        let taken = Set(notes.keys).union(state.notes.values.map { $0.lowercased() }).filter { $0 != own }
        return SyncNotes.freeTitle(title, taken: taken.union(copies))
    }

    /// The version that lost, in a file of its own. An empty one, or the same text under another
    /// heading, is not worth a file.
    private mutating func keepCopy(title: String, file: String, unlike hash: String) {
        let document = SyncNotes.document(title: title, file: file), under = SyncNotes.hash(document).suffix(20)
        guard under != SyncNotes.noText, under != hash.suffix(20) else { return }
        let name = freeTitle(SyncText.cut(title, to: 50) + " (copy)", for: nil)
        copies.insert(name.lowercased())
        actions.append(.keepCopy(title: name, text: SyncNotes.file(title: name, document: SyncNotes.copied(document))))
    }

    // MARK: What came back

    mutating func apply(_ reply: SyncPullReply, since: Int) -> Int? {
        if reply.epoch != 0 { state.epoch = reply.epoch }
        if isMet(.document) { followRenames() }
        for item in reply.items { take(item) }
        // A waiting note that this page should have held and did not has a newer number, or is gone.
        state.waiting = state.waiting.filter { key, rev in rev <= since || rev > reply.rev || reply.items.contains { $0.key == key } }
        state.rev = max(state.rev, reply.rev)
        if let used = reply.usedBytes, state.notSent[.space] != nil {
            if let full = state.fullAt, used < full { state.forgetSpaceRefusals() } else if state.fullAt == nil { state.fullAt = used }
        }
        if reply.more, reply.rev > since { return reply.rev }
        // All pages of a scan are on the server but some came in an earlier fetch: get them once more.
        let again = state.scans.filter { $0.value.isComplete && !state.handedOver.contains($0.key) && !state.askedAgain.contains($0.key) }
        if let from = again.values.map(\.from).min() {
            state.askedAgain.formUnion(again.keys)
            return max(0, from - 1)
        }
        state.pictures = [:]
        state.handedOver = []
        state.askedAgain = []
        return nil
    }

    private mutating func take(_ remote: SyncItem) {
        state.waiting[remote.key] = nil
        switch remote.kind {
        case .card: if snapshot.cards != nil { takeCard(remote) }
        case .document: if snapshot.notes != nil { takeNote(remote) }
        case .exam: if snapshot.plans != nil { takeExam(remote) }
        case .plan: if snapshot.plans != nil { takePlan(remote) }
        case .tick: if snapshot.plans != nil { takeTick(remote) }
        case .day: if snapshot.plans != nil { takeDay(remote) }
        case .scanPage: takePage(remote)
        case .readingPlace: break
        }
    }

    private mutating func takeCard(_ remote: SyncItem) {
        let own = cards[remote.id]
        guard let body = remote.body else {
            let verdict = judge(remote, theirs: "", ours: own?.hash ?? "", madeAt: own.flatMap(madeAt))
            if own != nil, verdict == .theirs || verdict == .theirsOverOurs { actions.append(.removeCard(id: remote.id)) }
            return
        }
        guard let card = SyncCard.decode(id: remote.id, body: body) else { return }
        let verdict = judge(remote, theirs: card.hash, ours: own?.hash ?? "", madeAt: own.flatMap(madeAt))
        if verdict == .theirs || verdict == .theirsOverOurs { actions.append(.putCard(card)) }
    }

    private mutating func takeNote(_ remote: SyncItem) {
        let note = ownNote(remote), known = state.items[remote.key]
        let ours = note.flatMap { noteHashes[$0.title.lowercased()] } ?? ""
        var title = "", file = "", theirs = ""
        if let document = remote.body {
            title = self.title(for: document, id: remote.id, note: note)
            file = SyncNotes.file(title: title, document: document)
            // Of the text as this computer will have it: a note without a heading gets one here.
            theirs = SyncNotes.hash(SyncNotes.document(title: title, file: file))
        }
        // Never under the student's hands: it is fetched again when the edits are saved.
        if let note, note.isBeingEdited, theirs != ours, known.map({ !isOld(remote, theirs, $0) }) ?? true {
            state.waiting[remote.key] = remote.rev
            return
        }
        let verdict = judge(remote, theirs: theirs, ours: ours, madeAt: note?.modified)
        if theirs.isEmpty {
            if verdict == .theirs || verdict == .theirsOverOurs, let note { actions.append(.trashNote(title: note.title)) }
            if verdict != .ours, state.items[remote.key] == nil { state.notes[remote.id] = nil }
            return
        }
        switch verdict {
        case .same:
            return
        case .ours where note != nil:
            keepCopy(title: title, file: file, unlike: ours)
            return
        case .ours:
            // Deleted here, but written in on the phone meanwhile: the text comes back.
            state.items[remote.key]?.change = nil
        case .theirs, .theirsOverOurs:
            if verdict == .theirsOverOurs, let note { keepCopy(title: note.title, file: note.text, unlike: theirs) }
        }
        state.notes[remote.id] = title
        if note?.title != title || note?.text != file { actions.append(.writeNote(title: title, text: file, replacing: note?.title)) }
    }

    private mutating func takeExam(_ remote: SyncItem) {
        let local = remote.id.hasPrefix("plan-") ? plans[String(remote.id.dropFirst(5))] : nil
        // Exams made on the phone stay there.
        guard local != nil || state.items[remote.key] != nil else { return }
        var theirs = ""
        if let body = remote.body {
            guard let exam = SyncExam.decode(id: remote.id, body: body) else { return }
            theirs = SyncText.hash(SyncExam(id: exam.id, subject: exam.subject, date: exam.date).encode())
        }
        let ours = local.map(Self.hash(examOf:)) ?? ""
        let verdict = judge(remote, theirs: theirs, ours: ours, madeAt: local?.created, body: remote.body)
        guard verdict == .theirs || verdict == .theirsOverOurs else { return }
        // Moved to another day or deleted on the phone. It stays that way until the plan changes here.
        state.items[remote.key] = local == nil ? nil : SyncState.Mark(hash: ours, updatedAt: remote.updatedAt, rev: remote.rev, body: remote.body)
    }

    private mutating func takePlan(_ remote: SyncItem) {
        // Another computer's plans are not this one's to change or delete.
        guard plans[remote.id] != nil || state.items[remote.key] != nil else { return }
        remember(remote, theirs: remote.body.map(SyncText.hash) ?? "", ours: plans[remote.id].map { SyncText.hash($0.plan.encode()) } ?? "")
    }

    private mutating func takeTick(_ remote: SyncItem) {
        let known = state.items[remote.key]
        guard var tick = (remote.body ?? known?.body).flatMap({ SyncTick.decode(id: remote.id, body: $0) }) else { return }
        let body = tick.encode(), theirs = remote.body == nil ? "" : SyncText.hash(body), isDone = tick.done
        guard let local = plans[tick.plan] else {
            if known != nil { remember(remote, theirs: theirs, ours: "", body: body) }
            return
        }
        guard let own = local.taskIDs[tick.task] else {
            state.items[remote.key] = nil
            return
        }
        tick.done = local.done.contains(tick.task)
        // A task that was never ticked here has nothing to say.
        let ours = tick.done || known != nil ? SyncText.hash(tick.encode()) : ""
        let verdict = judge(remote, theirs: theirs, ours: ours, madeAt: nil, body: body)
        if verdict == .theirs || verdict == .theirsOverOurs, !theirs.isEmpty, isDone != tick.done { actions.append(.tick(plan: tick.plan, task: own, done: isDone)) }
    }

    private mutating func takeDay(_ remote: SyncItem) {
        guard remote.id.hasSuffix("-" + state.device) else {
            state.otherDays[remote.id] = remote.body.flatMap { SyncDay.decode(id: remote.id, body: $0) }
            return
        }
        remember(remote, theirs: remote.body.map(SyncText.hash) ?? "", ours: days[remote.id].map { SyncText.hash($0.encode()) } ?? "")
    }

    private mutating func takePage(_ remote: SyncItem) {
        guard let body = remote.body else {
            state.items[remote.key] = nil
            guard remote.id.utf8.count == 35, let page = Int(remote.id.suffix(2)) else { return }
            let id = String(remote.id.prefix(32))
            state.pictures[id]?[page] = nil
            state.scans[id]?.have.remove(page)
            if state.scans[id]?.have.isEmpty == true { state.scans[id] = nil }
            return
        }
        if let at = state.items[remote.key]?.change?.at {
            // In the library already, and its deletion is on its way.
            state.items[remote.key]?.change?.at = max(at, remote.updatedAt + 1)
            return
        }
        guard let page = SyncScanPage.decode(id: remote.id, body: body), !state.handedOver.contains(page.scan) else { return }
        var scan = state.scans[page.scan] ?? SyncState.Scan(pages: page.pages, have: [], from: remote.rev, at: remote.updatedAt)
        guard scan.pages == page.pages else { return }
        scan.have.insert(page.page)
        scan.from = min(scan.from, remote.rev)
        scan.at = max(scan.at, remote.updatedAt)
        state.scans[page.scan] = scan
        state.pictures[page.scan, default: [:]][page.page] = page
        guard let pictures = state.pictures[page.scan], pictures.count == scan.pages, let first = pictures[1] else { return }
        actions.append(.takeScan(SyncScan(id: page.scan, title: first.title, subject: first.subject, pages: (1...scan.pages).compactMap { pictures[$0]?.jpeg })))
        state.handedOver.insert(page.scan)
        state.pictures[page.scan] = nil
    }

    // MARK: What the server said

    mutating func sent(_ batch: [SyncItem], answer: SyncPushReply, left: [SyncItem]) -> [SyncItem] {
        if state.epoch == 0 { state.epoch = answer.epoch }
        let results = Dictionary(answer.results.map { ($0.key, $0) }, uniquingKeysWith: { _, last in last })
        let answered = batch.filter { results[$0.key] != nil }
        for item in answered { settle(item, results[item.key]!) }
        // The server answers as many as it has room for; the others go again with the next batch. With
        // no answer at all they wait for the next run, so that this always comes to an end.
        let done = Set((answered.isEmpty ? batch : answered).map(\.key))
        return left.filter { !done.contains($0.key) }
    }

    private mutating func settle(_ item: SyncItem, _ result: SyncResult) {
        guard var mark = state.items[item.key] else { return }
        let hash = item.body == nil ? "" : mark.sent ?? ""
        mark.sent = nil
        switch result.status {
        case .ok:
            (mark.hash, mark.updatedAt, mark.rev) = (hash, item.updatedAt, result.rev)
            if item.kind == .exam || item.kind == .tick, item.body != nil { mark.body = item.body }
            if mark.change?.hash == hash { mark.change = nil }
        case .stale:
            keep(mark, item.key)
            guard let current = result.current, current.key == item.key else { return }
            if let group = SyncGroup(item.kind), !snapshot.has(group) {
                // Switched off and on its way out: it goes again, after the change that was in its way.
                if let at = mark.change?.at { state.items[item.key]?.change?.at = max(at, current.updatedAt + 1) }
            } else {
                take(current)
            }
            return
        case .quota: mark.change?.refusal = .space
        case .tooLarge: mark.change?.refusal = .size
        case .invalid: mark.change?.refusal = .unfit
        }
        keep(mark, item.key)
        if item.kind == .document, item.body == nil, state.items[item.key] == nil { state.notes[item.id] = nil }
    }
}

// MARK: - The state file

nonisolated extension SyncState {
    /// The text of `Sync/state.json`, the same on both computers. Titles of notes are in it, so it is
    /// written like the notes themselves: for this user only.
    func encode() -> String {
        func object(_ parts: [String]) -> String { "{" + parts.joined(separator: ",") + "}" }
        func list<Value>(_ values: [String: Value], _ write: (Value) -> String) -> String {
            object(values.keys.sorted().map { "\(SyncText.quoted($0)):\(write(values[$0]!))" })
        }
        func time(_ time: Int64) -> String { "\"\(SyncTime.text(time))\"" }
        func written(_ change: Change) -> String {
            object(["\"hash\":\(SyncText.quoted(change.hash))", "\"at\":\(time(change.at))"] + (change.refusal.map { ["\"refusal\":\"\($0.rawValue)\""] } ?? []))
        }
        func written(_ mark: Mark) -> String {
            object(["\"hash\":\(SyncText.quoted(mark.hash))", "\"updated_at\":\(time(mark.updatedAt))", "\"rev\":\(mark.rev)"]
                + (mark.body.map { ["\"body\":\(SyncText.quoted($0))"] } ?? []) + (mark.sent.map { ["\"sent\":\(SyncText.quoted($0))"] } ?? [])
                + (mark.change.map { ["\"change\":\(written($0))"] } ?? []))
        }
        func written(_ scan: Scan) -> String {
            object(["\"pages\":\(scan.pages)", "\"have\":[\(scan.have.sorted().map(String.init).joined(separator: ","))]", "\"from\":\(scan.from)", "\"at\":\(time(scan.at))"])
        }
        let groups = Dictionary(uniqueKeysWithValues: self.groups.map { ($0.key.rawValue, $0.value.rawValue) })
        return object(["\"v\":1", "\"device\":\(SyncText.quoted(device))", "\"epoch\":\(epoch)", "\"rev\":\(rev)", "\"groups\":\(list(groups, SyncText.quoted))",
                       "\"items\":\(list(items, written))", "\"notes\":\(list(notes, SyncText.quoted))", "\"other_days\":\(list(otherDays) { SyncText.quoted($0.encode()) })",
                       "\"scans\":\(list(scans, written))", "\"waiting\":\(list(waiting) { String($0) })"] + (fullAt.map { ["\"full_at\":\($0)"] } ?? []))
    }

    /// Nil when anything in it does not fit. Starting again (`SyncState(device:)`) is always safe: it
    /// fetches everything once and only adds.
    static func decode(_ text: String) -> SyncState? {
        let count = 0...Int(Int32.max)
        guard let fields = SyncFields(item: text), let device = fields.text("device", 8...8), SyncID.isDevice(device),
              let epoch = fields.whole("epoch", count), let rev = fields.whole("rev", count),
              let groups = fields.values["groups"] as? [String: String], let items = fields.values["items"] as? [String: Any],
              let notes = fields.values["notes"] as? [String: String], let otherDays = fields.values["other_days"] as? [String: String],
              let scans = fields.values["scans"] as? [String: Any], let waiting = fields.values["waiting"] as? [String: Any],
              let fullAt = fields.optionalWhole("full_at", count) else { return nil }
        var state = SyncState(device: device, epoch: epoch)
        (state.rev, state.notes, state.fullAt) = (rev, notes, fullAt)
        for (name, progress) in groups {
            guard let group = SyncGroup(rawValue: name), let progress = Progress(rawValue: progress) else { return nil }
            state.groups[group] = progress
        }
        for (key, value) in items {
            guard SyncItem.parts(ofKey: key) != nil, let mark = readMark(value) else { return nil }
            state.items[key] = mark
        }
        for (id, body) in otherDays {
            guard let row = SyncDay.decode(id: id, body: body) else { return nil }
            state.otherDays[id] = row
        }
        for (id, value) in scans {
            guard let scan = readScan(value) else { return nil }
            state.scans[id] = scan
        }
        for (key, value) in waiting {
            guard let rev = SyncFields.whole(value, count) else { return nil }
            state.waiting[key] = rev
        }
        return state
    }

    private static func readMark(_ value: Any) -> Mark? {
        guard let fields = SyncFields(value), let hash = fields.text("hash", 0...40), let updatedAt = fields.time("updated_at"),
              let rev = fields.whole("rev", 0...Int(Int32.max)), let body = fields.optionalText("body", atMost: SyncLimits.bodyBytes),
              let sent = fields.optionalText("sent", atMost: 40) else { return nil }
        var mark = Mark(hash: hash, updatedAt: updatedAt, rev: rev, body: body, sent: sent)
        if !fields.isMissing("change") {
            guard let change = SyncFields(fields.values["change"]), let hash = change.text("hash", 0...40), let at = change.time("at"),
                  let refusal = change.optionalText("refusal", atMost: 20) else { return nil }
            mark.change = Change(hash: hash, at: at, refusal: refusal.flatMap(SyncRefusal.init(rawValue:)))
        }
        return mark
    }

    private static func readScan(_ value: Any) -> Scan? {
        guard let fields = SyncFields(value), let pages = fields.whole("pages", 1...SyncScanPage.mostPages), let list = fields.list("have", atMost: pages),
              let from = fields.whole("from", 0...Int(Int32.max)), let at = fields.time("at") else { return nil }
        let have = list.compactMap { SyncFields.whole($0, 1...pages) }
        return have.count == list.count ? Scan(pages: pages, have: Set(have), from: from, at: at) : nil
    }
}
