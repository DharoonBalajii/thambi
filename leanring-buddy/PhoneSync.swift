//
//  PhoneSync.swift
//  leanring-buddy
//
//  "Send to my phone": keeps notes, flashcards and exam plans on this Mac and on the phone the same,
//  through Thambi Cloud. Off until the student turns it on and has read what is sent.
//
//  This is the engine (PhoneSync.cs on Windows). It decides nothing about single items: what is sent
//  and what is done with what comes back is SyncPlanner.swift, when it runs and every word is
//  PhoneSyncRules.swift, this Mac's stores are PhoneSyncMac.swift and the connection is
//  PhoneSyncCloud.swift. The tests run it with stand-ins for both.
//
//  • One run at a time: send, fetch until nothing is left, send what had to wait for the fetch.
//  • Runs when it is turned on, at launch, when the study window comes to the front, five seconds
//    after a change here and on "Sync now". Nothing asks the server in between.
//  • What came back is carried out in one go right after this Mac's stores were read, with nothing in
//    between, so nothing the student does meanwhile is written over.
//  • The state (Sync/state.json) is saved before every push and after every answer, and only when all
//    that belongs to it is on the disk. Otherwise the same answer has to come again.
//

import Combine
import Foundation

/// This Mac's side of it: the stores and the notes folder.
@MainActor
protocol PhoneSyncPlace: AnyObject {
    /// Called when something changed here that may have to be sent.
    var onChange: () -> Void { get set }
    /// Waits until the stores have read their files.
    func prepare() async
    /// Whether the stores found their files when they were read, and whether the notes folder is there.
    var cardsWereRead: Bool { get }
    var plansWereRead: Bool { get }
    var hasNotesFolder: Bool { get }
    /// Everything that can be sent, of these kinds. A part that can't be read just now is nil.
    func snapshot(_ kinds: Set<SyncGroup>, state: SyncState) -> SyncSnapshot
    /// Carries out everything but `takeScan`. Gives back the names of notes that had to be called
    /// something else. When it throws, no note was lost and all of it may come again.
    func perform(_ actions: [SyncAction]) throws -> [String: String]
    /// Whether everything the stores hold is on the disk.
    func isSaved() -> Bool
    func keep(_ scan: SyncScan) async -> PhoneSyncScanResult
    /// The study days of the student's other devices, for the streak.
    func show(_ days: [SyncDay])
}

// MARK: - What is remembered in the settings

/// The same names on Windows. The main switch is the door's own setting.
@MainActor
struct PhoneSyncSettings {
    let defaults: UserDefaults

    private static let kindKeys: [SyncGroup: String] = [.notes: "phoneSyncNotes", .cards: "phoneSyncCards", .plans: "phoneSyncPlans"]

    var isOn: Bool {
        get { defaults.bool(forKey: NetworkSettings.phoneSyncKey) }
        nonmutating set { defaults.set(newValue, forKey: NetworkSettings.phoneSyncKey) }
    }

    /// The three switches, all on until the student turns one off.
    var kinds: Set<SyncGroup> { Set(SyncGroup.allCases.filter { defaults.object(forKey: Self.kindKeys[$0]!) as? Bool ?? true }) }
    func set(_ kind: SyncGroup, _ on: Bool) { defaults.set(on, forKey: Self.kindKeys[kind]!) }

    /// The student has read what is sent, with this account.
    var wasExplained: Bool {
        get { defaults.bool(forKey: "phoneSyncExplained") }
        nonmutating set { defaults.set(newValue, forKey: "phoneSyncExplained") }
    }

    /// The username the state belongs to.
    var account: String? {
        get { defaults.string(forKey: "phoneSyncAccount") }
        nonmutating set { defaults.set(newValue, forKey: "phoneSyncAccount") }
    }

    var device: String? {
        get { defaults.string(forKey: "phoneSyncDevice") }
        nonmutating set { defaults.set(newValue, forKey: "phoneSyncDevice") }
    }

    var epoch: Int {
        get { defaults.integer(forKey: "phoneSyncEpoch") }
        nonmutating set { defaults.set(newValue, forKey: "phoneSyncEpoch") }
    }

    /// Milliseconds.
    var lastDone: Int64? {
        get { (defaults.object(forKey: "phoneSyncLastDone") as? NSNumber)?.int64Value }
        nonmutating set { defaults.set(newValue.map { NSNumber(value: $0) }, forKey: "phoneSyncLastDone") }
    }

    /// Why sending was switched off without the student, until it is turned on again.
    var stoppedBy: PhoneSyncRules.Problem? {
        get { defaults.string(forKey: "phoneSyncStoppedBy").flatMap(PhoneSyncRules.Problem.init(rawValue:)).flatMap { $0.turnsOff ? $0 : nil } }
        nonmutating set { defaults.set(newValue?.rawValue, forKey: "phoneSyncStoppedBy") }
    }
}

// MARK: - The state file

/// `Sync/state.json`. Titles of notes are in it, so only this macOS user may read it.
@MainActor
final class PhoneSyncFile {
    private let file: URL
    private var written: String?

    init(_ file: URL) { self.file = file }

    var exists: Bool { FileManager.default.fileExists(atPath: file.path) }

    /// Nil when there is none. One that can't be read is moved aside, and sync starts again.
    func read() -> SyncState? {
        guard let data = ThambiFiles.contents(of: file) else { return nil }
        if let state = String(data: data, encoding: .utf8).flatMap(SyncState.decode) { return state }
        ThambiFiles.moveAside(file)
        return nil
    }

    func write(_ state: SyncState) -> Bool {
        let text = state.encode()
        guard text != written || !exists else { return true }
        guard ThambiFiles.replace(file, with: Data(text.utf8)) else { return false }
        written = text
        return true
    }

    func delete() {
        written = nil
        try? FileManager.default.removeItem(at: file)
    }
}

// MARK: - The engine

@MainActor
final class PhoneSync: ObservableObject {
    struct Space: Equatable {
        var used: Int
        var limit: Int
    }

    enum AccountDeletion: Equatable {
        case deleted(isSignInKept: Bool)
        case failed(PhoneSyncRules.Problem)
    }

    @Published private(set) var isOn: Bool
    @Published private(set) var kinds: Set<SyncGroup>
    @Published private(set) var isRunning = false
    @Published private(set) var isDeleting = false
    /// Milliseconds.
    @Published private(set) var lastDone: Int64?
    @Published private(set) var problem: PhoneSyncRules.Problem?
    @Published private(set) var notSent: [SyncRefusal: Int] = [:]
    /// Kinds that are switched off and still being deleted from the server.
    @Published private(set) var leaving: Set<SyncGroup> = []
    @Published private(set) var space: Space?
    @Published private(set) var hasUnreadableScan = false

    /// Turns the main switch off the way the student would, so that private mode knows too.
    var switchOff: () -> Void = {}
    /// The switch was turned off without the student: says why, wherever the student is just now.
    var onStopped: (PhoneSyncRules.Problem) -> Void = { _ in }

    private let place: any PhoneSyncPlace
    private let transport: any PhoneSyncTransport
    private let file: PhoneSyncFile
    private let settings: PhoneSyncSettings
    private let now: () -> Int64

    private var state: SyncState?
    private var requests: [Request] = []
    private var run: Task<Void, Never>?
    private var nextReason: PhoneSyncRules.Reason?
    private var changeTask: Task<Void, Never>?
    /// When the last run began.
    private var lastStart: Int64?
    /// Goes up when a switch changes: a run that began before stops at the next answer.
    private var revision = 0
    /// The access token whose account was checked.
    private var checkedPass: String?
    private var hasLookedForLostFiles = false
    private var isClosed = false
    /// The kinds that could be read when the run that is going on began.
    private var readable: Set<SyncGroup>?

    private var scans: [SyncScan] = []
    /// From when a scan is handed over until its pages are given back.
    private var scansInHand: Set<String> = []
    private var scanTask: Task<Void, Never>?

    /// Changes to the state from outside a run. They wait for the next one.
    private enum Request: Equatable {
        case withdraw(SyncGroup)
        case tryAgain
        case scanDone(id: String, remove: Bool)
    }

    private enum Stop: Error {
        case problem(PhoneSyncRules.Problem)
        /// A switch was changed, or Thambi's data is being erased.
        case changed
        /// A note was written by something else while the answer was read, or a kind can't be read any more.
        case noteChanged
    }

    init(place: any PhoneSyncPlace, transport: any PhoneSyncTransport, file: URL, defaults: UserDefaults, now: @escaping () -> Int64 = { SyncTime.milliseconds(Date()) }) {
        self.place = place
        self.transport = transport
        self.file = PhoneSyncFile(file)
        self.now = now
        settings = PhoneSyncSettings(defaults: defaults)
        isOn = settings.isOn && settings.wasExplained
        kinds = settings.kinds
        lastDone = settings.lastDone
        problem = settings.stoppedBy
        switchOff = { [weak self] in self?.setOn(false) }
        place.onChange = { [weak self] in self?.somethingChanged() }
    }

    /// Something of this computer is on Thambi Cloud, as far as it knows.
    var hasSent: Bool { state?.items.values.contains(where: \.isThere) ?? false }

    #if DEBUG
    /// Sample states for the design gallery: no stores and no network.
    static func preview(isOn: Bool) -> PhoneSync {
        let sync = PhoneSync(place: PreviewPlace(), transport: PreviewTransport(), file: FileManager.default.temporaryDirectory.appendingPathComponent("thambi-preview/state.json"), defaults: UserDefaults(suiteName: "thambi-preview") ?? .standard)
        sync.isOn = isOn
        sync.kinds = [.notes, .cards]
        sync.problem = nil
        if isOn {
            sync.lastDone = SyncTime.milliseconds(Date()) - 5 * 60_000
            sync.space = Space(used: 3_355_443, limit: 20 * 1_048_576)
            sync.notSent = [.size: 2]
            sync.leaving = [.plans]
        }
        return sync
    }

    private final class PreviewPlace: PhoneSyncPlace {
        var onChange: () -> Void = {}
        let cardsWereRead = true, plansWereRead = true, hasNotesFolder = true
        func prepare() async {}
        func snapshot(_ kinds: Set<SyncGroup>, state: SyncState) -> SyncSnapshot { SyncSnapshot() }
        func perform(_ actions: [SyncAction]) throws -> [String: String] { [:] }
        func isSaved() -> Bool { false }
        func keep(_ scan: SyncScan) async -> PhoneSyncScanResult { .notSaved }
        func show(_ days: [SyncDay]) {}
    }

    private nonisolated struct PreviewTransport: PhoneSyncTransport {
        @MainActor var pass: String? { nil }
        func send(_ call: PhoneSyncCall, pass: String) async throws -> PhoneSyncAnswer { throw URLError(.cancelled) }
    }
    #endif

    // MARK: - Switches

    var wasExplained: Bool { settings.wasExplained }

    /// The student read the sheet and pressed "Turn on". The switch itself is turned after this.
    func explained() { settings.wasExplained = true }

    /// The main switch. Use `PrivateModeControl.set(.phoneSync, open:)`, which calls this.
    func setOn(_ on: Bool) {
        // Never without the sheet, whoever asks.
        let on = on && settings.wasExplained
        settings.isOn = on
        guard on != isOn else { return }
        isOn = on
        revision += 1
        if on {
            problem = nil
            settings.stoppedBy = nil
            sync(.turnedOn)
        }
    }

    /// One of the three. With `deleting` what was sent of it goes from Thambi Cloud, so from the phone
    /// and from other computers too.
    func set(_ kind: SyncGroup, on: Bool, deleting: Bool = false) {
        settings.set(kind, on)
        kinds = settings.kinds
        revision += 1
        requests.removeAll { $0 == .withdraw(kind) }
        if deleting, !on {
            requests.append(.withdraw(kind))
            leaving.insert(kind)
        }
        // This run writes it down before it connects.
        sync(.turnedOn)
    }

    // MARK: - When it runs

    /// At launch. What is remembered is read also while it is off: the streak counts the phone's days.
    func start() {
        guard isOn || file.exists else { return }
        Task {
            await place.prepare()
            guard !isClosed else { return }
            if (try? openState()) != nil { publish() }
            sync(.launch)
        }
    }

    private var canRun: Bool { isOn && settings.wasExplained && !isDeleting && !isClosed }

    func sync(_ reason: PhoneSyncRules.Reason) {
        guard canRun, PhoneSyncRules.isDue(reason, last: lastStart, now: now()) else { return }
        if reason == .button {
            requests.append(.tryAgain)
            hasUnreadableScan = false
        }
        guard run == nil else {
            // One at a time. What changed meanwhile gets a run of its own.
            if reason != .window { nextReason = nextReason == nil || nextReason == .change ? reason : nextReason }
            return
        }
        run = Task { await keepRunning(reason) }
    }

    private func somethingChanged() {
        guard canRun else { return }
        changeTask?.cancel()
        changeTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(PhoneSyncRules.changeDelay * 1_000_000_000))
            if !Task.isCancelled { self?.sync(.change) }
        }
    }

    private func keepRunning(_ first: PhoneSyncRules.Reason) async {
        var reason: PhoneSyncRules.Reason? = first
        while let current = reason, canRun {
            nextReason = nil
            await runOnce(current)
            reason = nextReason
        }
        nextReason = nil
        run = nil
    }

    /// Waits until nothing is running, for the tests.
    func finish() async {
        while run != nil || scanTask != nil {
            await run?.value
            await scanTask?.value
        }
    }

    /// Ends the run that is going on, if any, and waits for it.
    private func stopRunning() async {
        revision += 1
        changeTask?.cancel()
        run?.cancel()
        await run?.value
    }

    /// "Erase everything": from here on nothing is sent and nothing is written any more.
    func close() {
        isClosed = true
        revision += 1
        changeTask?.cancel()
        run?.cancel()
        scanTask?.cancel()
    }

    // MARK: - One run

    private func runOnce(_ reason: PhoneSyncRules.Reason) async {
        let begun = revision
        readable = nil
        defer { isRunning = false }
        if reason != .change { isRunning = true }
        do {
            await place.prepare()
            try check(begun)
            try openState()
            // What changed here is noted with its time first, also when there is no connection.
            let hasWork = try look()
            if reason == .change, !hasWork {
                publish()
                return
            }
            isRunning = true
            lastStart = now()
            guard let pass = transport.pass else { throw Stop.problem(.signInAgain) }
            try await checkAccount(pass, begun)
            try await send(afterFetch: false, pass, begun)
            try await fetch(pass, begun)
            try await send(afterFetch: true, pass, begun)
            lastDone = now()
            settings.lastDone = lastDone
            problem = nil
        } catch Stop.problem(let found) {
            problem = found
            if found.turnsOff {
                settings.stoppedBy = found
                switchOff()
                onStopped(found)
            }
        } catch {
            // A switch changed: once more, with the switches as they are now.
            if begun != revision { nextReason = .turnedOn } else if case Stop.noteChanged = error { somethingChanged() }
        }
        if !isClosed { publish() }
    }

    /// After every wait: may this run go on?
    private func check(_ begun: Int) throws {
        guard begun == revision, !isClosed else { throw Stop.changed }
    }

    /// The state as it was saved, with everything that was asked for in the meantime.
    private func openState() throws {
        var next = state ?? PhoneSyncRules.state(saved: file.read(), device: settings.device, epoch: settings.epoch)
        // Lost files are looked for before the first snapshot. The folder can go at any time.
        if state == nil || !hasLookedForLostFiles || !place.hasNotesFolder {
            let isFirst = !hasLookedForLostFiles
            next = PhoneSyncRules.forgetting(PhoneSyncRules.lostKinds(next, cardsWereRead: !isFirst || place.cardsWereRead, plansWereRead: !isFirst || place.plansWereRead,
                                                                      hasNotesFolder: place.hasNotesFolder), in: next)
            hasLookedForLostFiles = true
        }
        for request in requests {
            switch request {
            case .withdraw(let kind): next = SyncPlanner.withdraw(kind, state: next, now: now())
            case .tryAgain: next = SyncPlanner.tryAgain(next)
            case .scanDone(let id, let remove):
                next = SyncPlanner.scanDone(id, state: next, now: now(), remove: remove)
                scansInHand.remove(id)
            }
        }
        requests = []
        try save(next)
    }

    private func save(_ next: SyncState) throws {
        guard !isClosed else { throw Stop.changed }
        state = next
        if settings.device != next.device { settings.device = next.device }
        if settings.epoch != next.epoch { settings.epoch = next.epoch }
        guard place.isSaved(), file.write(next) else { throw Stop.problem(.notSaved) }
    }

    /// This Mac as it is now. A kind that could be read when the run began and can't be now ends the run:
    /// what the phone changed in it would pass by.
    private func snapshot() throws -> SyncSnapshot {
        let here = place.snapshot(kinds, state: state!)
        let now = Set(SyncGroup.allCases.filter(here.has))
        guard let before = readable else {
            readable = now
            return here
        }
        guard before.intersection(kinds).isSubset(of: now) else { throw Stop.noteChanged }
        return here
    }

    /// Notes down what changed here. True when there is something to connect for.
    private func look() throws -> Bool {
        let here = try snapshot()
        let next = SyncPlanner.changes(in: here, state: state!, now: now(), afterFetch: false).state
        try save(next)
        let edited = Set((here.notes ?? []).filter(\.isBeingEdited).map(\.title))
        return PhoneSyncRules.hasWork(next) { id in next.notes[id].map(edited.contains) ?? false }
    }

    /// One student's notes must never go to another student's phone: when somebody else is signed in now,
    /// sending goes off and starts from nothing, with the sheet, when it is turned on again.
    private func checkAccount(_ pass: String, _ begun: Int) async throws {
        guard pass != checkedPass else { return }
        let body = try await call(.account, pass)
        try check(begun)
        guard let name = SyncFields(text: String(decoding: body, as: UTF8.self))?.text("name", 1...64) else { throw Stop.problem(.busy) }
        guard PhoneSyncRules.isSameAccount(saved: settings.account, now: name) else {
            forgetServer(epoch: 0)
            settings.account = nil
            settings.wasExplained = false
            throw Stop.problem(.otherAccount)
        }
        settings.account = name
        checkedPass = pass
    }

    private func send(afterFetch: Bool, _ pass: String, _ begun: Int) async throws {
        // Before the first fetch the epoch is not known, and nothing goes out without it.
        guard state!.epoch > 0 || afterFetch else { return }
        // An answer can bring something that has to go out again, so it is looked at more than once.
        for _ in 0..<3 {
            var sending = SyncPlanner.changes(in: try snapshot(), state: state!, now: now(), afterFetch: afterFetch)
            try save(sending.state)
            guard !sending.left.isEmpty else { return }
            while case let batch = sending.nextBatch, !batch.isEmpty {
                let body = try await call(.push(SyncItem.push(batch, epoch: state!.epoch)), pass)
                guard !isClosed else { throw Stop.changed }
                guard let answer = await Self.read(body, { SyncPushReply.decode($0) }) else { throw Stop.problem(.busy) }
                guard !isClosed else { throw Stop.changed }
                let result = SyncPlanner.sent(batch, answer: answer, sending: sending, snapshot: try snapshot(), now: now())
                sending = result.sending
                try settle(sending.state, result.actions)
                // Taken in first: the server has these items, whatever was switched off meanwhile.
                try check(begun)
            }
            if !afterFetch { return }
        }
    }

    private func fetch(_ pass: String, _ begun: Int) async throws {
        var since = state!.fetchFrom, hasStartedAgain = false
        // A stop for a server that says "more" for ever. A full account is about 40 pages.
        for _ in 0..<500 {
            let body = try await call(.fetch(since: since), pass)
            try check(begun)
            guard let reply = await Self.read(body, { SyncPullReply.decode($0) }) else { throw Stop.problem(.busy) }
            try check(begun)
            if !hasStartedAgain, PhoneSyncRules.serverIsBehind(reply, state!), reply.epoch == state!.epoch || state!.epoch == 0 {
                hasStartedAgain = true
                try save(SyncPlanner.changes(in: try snapshot(), state: SyncPlanner.startAgain(state!, epoch: reply.epoch), now: now(), afterFetch: false).state)
                since = 0
                continue
            }
            let step = SyncPlanner.apply(reply, since: since, state: state!, snapshot: try snapshot(), now: now())
            try settle(step.state, step.actions)
            if step.wasDeletedElsewhere { throw Stop.problem(.deletedElsewhere) }
            if let used = reply.usedBytes, let limit = reply.limitBytes, limit > 0 { space = Space(used: used, limit: limit) }
            guard let next = step.next else { return }
            since = next
        }
        throw Stop.problem(.busy)
    }

    /// Does what the planner decided, then saves the state it belongs to. When something can't be done
    /// here the old state stays, and the same answer comes again.
    private func settle(_ next: SyncState, _ actions: [SyncAction]) throws {
        let otherNames: [String: String]
        do { otherNames = try place.perform(actions) } catch is PhoneSyncNotes.ChangedMeanwhile { throw Stop.noteChanged } catch { throw Stop.problem(.notSaved) }
        var next = next
        if !otherNames.isEmpty { next.notes = next.notes.mapValues { otherNames[$0] ?? $0 } }
        takeScans(actions.compactMap { if case .takeScan(let scan) = $0 { scan } else { nil } })
        try save(next)
    }

    private func call(_ call: PhoneSyncCall, _ pass: String) async throws -> Data {
        let answer: PhoneSyncAnswer
        do { answer = try await transport.send(call, pass: pass) } catch {
            switch error {
            // The door is shut: the switch was turned off, and the run ends without a word.
            case NetworkDoor.Refusal.switchedOff, is CancellationError: throw Stop.changed
            case is NetworkDoor.Refusal: throw Stop.problem(.busy)
            case let error as URLError where error.code == .cancelled: throw Stop.changed
            case let error as URLError where [.timedOut, .cannotConnectToHost, .badServerResponse, .dataLengthExceedsMaximum].contains(error.code): throw Stop.problem(.busy)
            default: throw Stop.problem(.offline)
            }
        }
        let fields = answer.status == 200 ? nil : SyncFields(text: String(decoding: answer.body.prefix(4000), as: UTF8.self))
        guard let problem = PhoneSyncRules.problem(status: answer.status, type: SyncFields(fields?.values["error"])?.text("type", 1...64)) else { return answer.body }
        if problem == .deletedElsewhere, !isClosed { forgetServer(epoch: fields?.whole("epoch", 0...Int(Int32.max)) ?? 0) }
        throw Stop.problem(problem)
    }

    /// Off the main thread: an answer can be two megabytes.
    private static func read<Reply: Sendable>(_ body: Data, _ decode: @escaping @Sendable (String) -> Reply?) async -> Reply? {
        await Task.detached(priority: .userInitiated) { decode(String(decoding: body, as: UTF8.self)) }.value
    }

    /// Everything about the server is unknown again. Nothing on this Mac is touched.
    private func forgetServer(epoch: Int) {
        if let before = state, (try? save(SyncPlanner.startAgain(before, epoch: epoch))) == nil {
            // The old one must not stay: it belongs to data that is gone, or to another account. The
            // device key and the epoch are in the settings.
            file.delete()
        }
        (space, lastDone, settings.lastDone) = (nil, nil, nil)
    }

    private func publish() {
        guard let state else { return }
        notSent = state.notSent
        leaving = Set(state.groups.filter { $0.value == .leaving }.keys)
        for case .withdraw(let kind) in requests { leaving.insert(kind) }
        place.show(state.otherDays.values.sorted { $0.id < $1.id })
    }

    // MARK: - Scans

    /// Putting a scan into the library means reading its pages, which takes a while. Until it is there
    /// its pages stay on the server.
    private func takeScans(_ new: [SyncScan]) {
        for scan in new where scansInHand.insert(scan.id).inserted { scans.append(scan) }
        guard scanTask == nil, !scans.isEmpty else { return }
        scanTask = Task {
            while !scans.isEmpty, !isClosed {
                let scan = scans.removeFirst()
                switch await place.keep(scan) {
                case .kept: requests.append(.scanDone(id: scan.id, remove: true))
                case .unreadable:
                    requests.append(.scanDone(id: scan.id, remove: false))
                    hasUnreadableScan = true
                case .notSaved:
                    scansInHand.remove(scan.id)
                    problem = .notSaved
                }
            }
            scanTask = nil
            if !requests.isEmpty { sync(.change) }
        }
    }

    // MARK: - Deleting

    /// Deletes everything synced from Thambi Cloud and turns sending off. Nil when it worked. Everything
    /// on this Mac stays.
    func deleteSyncedData() async -> PhoneSyncRules.Problem? {
        guard !isDeleting, !isClosed else { return .busy }
        isDeleting = true
        defer { isDeleting = false }
        do {
            let body = try await deleteOnServer(.deleteData)
            forgetServer(epoch: SyncFields(text: String(decoding: body, as: UTF8.self))?.whole("epoch", 0...Int(Int32.max)) ?? 0)
            // With the sheet first when it is turned on again: private mode remembers the switch, and
            // ending it would otherwise send everything once more.
            settings.wasExplained = false
        } catch Stop.problem(let problem) { return problem } catch { return .busy }
        afterDeleting()
        return nil
    }

    /// Deletes the account and everything Thambi Cloud keeps with it. Signing out is up to the caller.
    func deleteAccount() async -> AccountDeletion {
        guard !isDeleting, !isClosed else { return .failed(.busy) }
        isDeleting = true
        defer { isDeleting = false }
        let signIn: String?
        do {
            let body = try await deleteOnServer(.deleteAccount)
            signIn = SyncFields(text: String(decoding: body, as: UTF8.self))?.text("sign_in", 1...20)
        } catch Stop.problem(let problem) { return .failed(problem) } catch { return .failed(.busy) }
        forgetServer(epoch: 0)
        file.delete()
        settings.account = nil
        settings.wasExplained = false
        checkedPass = nil
        afterDeleting()
        return .deleted(isSignInKept: signIn == "kept")
    }

    private func deleteOnServer(_ deletion: PhoneSyncCall) async throws -> Data {
        let wasOn = isOn
        await stopRunning()
        guard let pass = transport.pass else { throw Stop.problem(.signInAgain) }
        await place.prepare()
        try openState()
        readable = nil
        // What was written on the phone since the last run comes here first: it may be nowhere else.
        if wasOn {
            problem = nil
            do {
                try await checkAccount(pass, revision)
                for round in 0..<3 {
                    // A note with edits that are not saved yet waits for them, which takes two seconds.
                    if round > 0 { try? await Task.sleep(nanoseconds: 2_500_000_000) }
                    do {
                        _ = try look()
                        try await fetch(pass, revision)
                    } catch Stop.noteChanged where round < 2 { continue }
                    if state!.waiting.isEmpty { break }
                }
                await scanTask?.value
                if problem == .notSaved { throw Stop.problem(.notSaved) }
            } catch Stop.problem(let found) where found.turnsOff {
                // Nothing of this Mac's is there any more, or it is another account's: only the deletion is left.
            }
        }
        return try await call(deletion, pass)
    }

    private func afterDeleting() {
        (requests, scans, scansInHand, notSent, leaving) = ([], [], [], [:], [])
        problem = nil
        settings.stoppedBy = nil
        hasUnreadableScan = false
        switchOff()
        publish()
    }
}
