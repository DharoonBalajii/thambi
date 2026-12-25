//
//  PhoneSyncRules.swift
//  leanring-buddy
//
//  "Send to my phone" as rules and words: when it runs, what an answer of Thambi Cloud means, what
//  a missing file means, and every sentence the student reads about it. PhoneSync.swift does the
//  work, SyncPlanner.swift decides about single items. PhoneSyncRules.cs on Windows says and decides
//  the same, and both are tested with Tests/fixtures/sync/desktop.json.
//
//  Pure Foundation, no files, no network, so it can be unit-tested on its own.
//

import Foundation

nonisolated enum PhoneSyncRules {

    // MARK: - When it runs

    enum Reason: String, Sendable {
        case turnedOn = "turned_on"
        case launch
        /// The study window came to the front.
        case window
        /// Something changed on this computer.
        case change
        /// "Sync now".
        case button
    }

    /// The window comes to the front many times an hour.
    static let windowPause: Int64 = 120_000
    /// Seconds after the last change, so that a burst of them goes together.
    static let changeDelay = 5.0

    /// `last` is when the last run began, in milliseconds. A clock that was set back does not stop it.
    static func isDue(_ reason: Reason, last: Int64?, now: Int64) -> Bool {
        guard reason == .window, let last else { return true }
        return now < last || now - last >= windowPause
    }

    /// Whether a change on this computer is a reason to connect. Asked after the planner has looked.
    /// `isEdited` tells whether the note with this id has edits that are not saved yet.
    static func hasWork(_ state: SyncState, isEdited: (String) -> Bool) -> Bool {
        if state.groups.values.contains(where: { $0 != .met }) { return true }
        if state.waiting.keys.contains(where: { key in SyncItem.parts(ofKey: key).map { !isEdited($0.id) } ?? false }) { return true }
        return state.items.contains { key, mark in
            guard let change = mark.change, change.refusal == nil else { return false }
            // Of a kind that is switched off nothing goes.
            return SyncGroup(ofKey: key).map { state.groups[$0] != nil } ?? true
        }
    }

    // MARK: - What an answer means

    enum Problem: String, CaseIterable, Sendable {
        case offline
        /// Thambi Cloud is there but could not do it.
        case busy
        case signInAgain = "sign_in_again"
        /// Something could not be saved on this computer.
        case notSaved = "not_saved"
        /// The last two switch sending off.
        case deletedElsewhere = "deleted_elsewhere"
        case otherAccount = "other_account"

        var turnsOff: Bool { self == .deletedElsewhere || self == .otherAccount }
    }

    /// Nil when the answer can be read. `type` is the server's name for the error.
    static func problem(status: Int, type: String?) -> Problem? {
        switch status {
        case 200..<300: return nil
        case 401: return .signInAgain
        case 409 where type == "sync_epoch": return .deletedElsewhere
        default: return .busy
        }
    }

    /// The server's numbers only go up. When its last one is lower than what was seen already, its data
    /// was put back from a copy: everything is fetched and compared again, which only adds.
    static func serverIsBehind(_ reply: SyncPullReply, _ state: SyncState) -> Bool { !reply.more && reply.rev < state.rev }

    /// Whether this computer is signed in to the account its state belongs to. The first time there is
    /// nothing to compare with.
    static func isSameAccount(saved: String?, now: String) -> Bool { saved == nil || saved == now }

    // MARK: - Files that are gone

    /// Kinds whose file is missing or was damaged although both sides had some of them. The store is
    /// empty then, and that must not look as if the student had deleted everything.
    static func lostKinds(_ state: SyncState, cardsWereRead: Bool, plansWereRead: Bool, hasNotesFolder: Bool) -> Set<SyncGroup> {
        var lost: Set<SyncGroup> = []
        for key in state.items.keys {
            switch SyncItem.parts(ofKey: key)?.kind {
            case .card where !cardsWereRead: lost.insert(.cards)
            case .plan where !plansWereRead: lost.insert(.plans)
            case .document where !hasNotesFolder: lost.insert(.notes)
            default: break
            }
        }
        return lost
    }

    /// Without marks nothing is ever deleted, on either side: these kinds start again and come back.
    static func forgetting(_ kinds: Set<SyncGroup>, in state: SyncState) -> SyncState {
        var state = state
        guard !kinds.isEmpty else { return state }
        for kind in kinds { state.groups[kind] = nil }
        state.items = state.items.filter { key, _ in SyncGroup(ofKey: key).map { !kinds.contains($0) } ?? true }
        if kinds.contains(.notes) {
            state.notes = [:]
            state.waiting = [:]
        }
        return state
    }

    /// The state to go on from. `saved` is nil when there is no file or it could not be read. The device
    /// key and the epoch are kept in the settings too: with a new key every study day would count twice,
    /// and without the epoch data that was deleted elsewhere would be sent again.
    static func state(saved: SyncState?, device: String?, epoch: Int, newDevice: () -> String = SyncID.newDevice) -> SyncState {
        if let saved { return saved }
        return SyncState(device: device.flatMap { SyncID.isDevice($0) ? $0 : nil } ?? newDevice(), epoch: max(0, epoch))
    }

    // MARK: - Asking first

    /// The word that has to be typed before the account is deleted.
    static func isConfirmed(_ typed: String) -> Bool { typed.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() == "delete" }
}

// MARK: - Cards

nonisolated extension SyncCard {
    /// This computer's cards after what the phone made, edited, reviewed or deleted.
    static func applying(_ actions: [SyncAction], to cards: [StudyCard]) -> [StudyCard] {
        var cards = cards, removed: Set<String> = []
        var places = Dictionary(cards.enumerated().map { (SyncID.text($1.id), $0) }, uniquingKeysWith: { first, _ in first })
        for action in actions {
            switch action {
            case .putCard(let card):
                let place = places[card.id]
                guard let own = card.studyCard(replacing: place.map { cards[$0] }) else { continue }
                if let place { cards[place] = own } else {
                    places[card.id] = cards.count
                    cards.append(own)
                }
                removed.remove(card.id)
            case .removeCard(let id): removed.insert(id)
            case .tick, .writeNote, .keepCopy, .trashNote, .takeScan: continue
            }
        }
        return removed.isEmpty ? cards : cards.filter { !removed.contains(SyncID.text($0.id)) }
    }
}

// MARK: - The words

nonisolated extension PhoneSyncRules {
    static let title = "Send to my phone"
    static let offBefore = "Your notes, flashcards and exam dates on your phone, and what you change there back on this Mac. Nothing is sent until you turn it on."
    static let offAgain = "Off. What was sent before stays on Thambi Cloud until you delete it."

    static func title(of kind: SyncGroup) -> String {
        switch kind {
        case .notes: return "My notes"
        case .cards: return "Flashcards"
        case .plans: return "Exam plans, exam dates and streak"
        }
    }

    static func detail(of kind: SyncGroup) -> String {
        switch kind {
        case .notes: return "The text of every note"
        case .cards: return "Both sides of each card, and when it is due"
        case .plans: return "Tasks, ticks, likely questions, and how much you studied each day"
        }
    }

    /// In the order they are shown.
    static let kinds: [SyncGroup] = [.notes, .cards, .plans]

    static let leaving = "Being deleted from Thambi Cloud"

    // MARK: Before it is turned on for the first time

    static let sheetTitle = "Before you turn this on"
    static let sheetPoints = [
        "Sent: your notes, your flashcards, your exam plans with their likely questions, your exam dates, and how many reviews and minutes you studied each day. Each kind has its own switch.",
        "Not sent: your PDFs and slides, your conversations, your screen and your voice.",
        "It is stored on Thambi Cloud so that your phone can fetch it. It is not sealed like messages to friends, so whoever runs Thambi Cloud could read it.",
        "What you change on your phone comes back to this Mac. Pages you scan there arrive in your library.",
        "You can delete all of it from Thambi Cloud at any time, here in Connect phone.",
    ]
    static let sheetEnd = "Nothing has been sent until now."
    /// One more line while private mode is on, because turning this on ends it.
    static let sheetEndsPrivateMode = "Private mode is on. Turning this on ends it."
    static let sheetTurnOn = "Turn on"
    static let sheetCancel = "Not now"

    // MARK: How it is going

    static let syncing = "Syncing"
    static let syncNow = "Sync now"

    /// Times in milliseconds.
    static func lastSynced(_ last: Int64?, now: Int64) -> String {
        guard let last else { return "Not synced yet" }
        let minutes = Int((now - last) / 60_000)
        if minutes < 1 { return "Last synced just now" }
        if minutes < 60 { return "Last synced \(count(minutes, "minute")) ago" }
        if minutes < 24 * 60 { return "Last synced \(count(minutes / 60, "hour")) ago" }
        return "Last synced \(count(minutes / (24 * 60), "day")) ago"
    }

    static func text(of problem: Problem) -> String {
        switch problem {
        case .offline: return "You're offline, so Thambi tries again later."
        case .busy: return "Thambi Cloud didn't answer, so Thambi tries again later."
        case .signInAgain: return "Sign in again to keep your phone up to date."
        case .notSaved: return "Thambi couldn't save on this Mac, so it stopped. Make some room on the disk, then press Sync now."
        case .deletedElsewhere: return "Your synced data was deleted from another device. Sending to your phone is off."
        case .otherAccount: return "You're signed in to another account now. Sending to your phone is off."
        }
    }

    static let scanUnreadable = "A scan from your phone couldn't be read. Scan it again on your phone."

    /// "3.2 of 20 MB". Something is never shown as nothing.
    static func space(used: Int, limit: Int) -> String {
        func megabytes(_ bytes: Int) -> String {
            let tenths = bytes <= 0 ? 0 : max(1, (bytes * 10 + 524_288) / 1_048_576)
            return tenths % 10 == 0 ? "\(tenths / 10)" : "\(tenths / 10).\(tenths % 10)"
        }
        return "\(megabytes(used)) of \(megabytes(limit)) MB"
    }

    static let spaceTitle = "Space used on Thambi Cloud"

    /// One line for each reason, in the order of `SyncRefusal`.
    static func notSent(_ counts: [SyncRefusal: Int]) -> [String] {
        SyncRefusal.allCases.compactMap { reason in
            guard let number = counts[reason], number > 0 else { return nil }
            let one = number == 1
            switch reason {
            case .space: return "\(count(number, "change")) could not be sent because your space on Thambi Cloud is full. Delete something you no longer need, then press Sync now."
            case .size: return one ? "1 item is too long to send. It stays on this Mac." : "\(number) items are too long to send. They stay on this Mac."
            case .unfit: return one ? "1 item has something missing or too long, so it was not sent. It stays on this Mac." : "\(number) items have something missing or too long, so they were not sent. They stay on this Mac."
            }
        }
    }

    // MARK: Switching a kind off

    static func stopTitle(_ kind: SyncGroup) -> String {
        switch kind {
        case .notes: return "Stop sending your notes?"
        case .cards: return "Stop sending your flashcards?"
        case .plans: return "Stop sending your plans, exam dates and streak?"
        }
    }

    static func stopText(_ kind: SyncGroup) -> String {
        switch kind {
        case .notes: return "What was sent can stay on Thambi Cloud, or you can delete it there. Deleting takes your notes off your phone too, and moves them to the Trash on your other computers. The notes on this Mac stay."
        case .cards: return "What was sent can stay on Thambi Cloud, or you can delete it there. Deleting takes your flashcards off your phone and your other computers too. The ones on this Mac stay."
        case .plans: return "What was sent can stay on Thambi Cloud, or you can delete it there. Deleting takes the plans, exam dates and study days of this Mac off your phone too. On this Mac they stay."
        }
    }

    static let stopOnly = "Stop sending"
    static let stopAndDelete = "Stop and delete"

    // MARK: Deleting everything

    static let cancel = "Cancel"

    static let deleteData = "Delete synced data"
    static let deleteDataTitle = "Delete your synced data?"
    static let deleteDataText = "This deletes the notes, flashcards, exam plans, exam dates, study days and scanned pages on Thambi Cloud, and the reminders made from them. Your phone empties its copy too, with anything that was written only there. Everything on this Mac and your other computers stays. Sending to your phone is switched off."
    static let deleteDataDone = "Your synced data is deleted from Thambi Cloud."

    static let deleteAccount = "Delete my account"
    static let deleteAccountTitle = "Delete your Thambi account?"
    static let deleteAccountGoes = "Deleted: your username, your connected phones, your online friends and the messages waiting for you, the count of what you used, and everything synced with your phone, with anything that was written only there."
    static let deleteAccountStays = "Stays on this Mac: your library, notes, flashcards, plans and conversations. Thambi can't answer questions until you sign in with a new account."
    static let deleteAccountEnd = "This can't be undone."
    static let deleteAccountPrompt = "Type delete to confirm"
    static let deleteAccountDone = "Your Thambi account is deleted. Your library, notes, flashcards and plans are still on this Mac."
    static let signInKept = "Your email and password are kept separately by Clerk, the sign-in service. To remove them too, delete the account on your Clerk account page."

    /// In the question of "Erase everything", when something was sent.
    static let erasingKeeps = "What you sent to your phone stays on Thambi Cloud. To remove that too, cancel and press Delete synced data in Connect phone first."

    static func deletingFailed(_ problem: Problem) -> String {
        switch problem {
        case .signInAgain: return "Sign in to your Thambi account first, then delete it here."
        case .notSaved: return "Thambi couldn't save on this Mac what your phone had sent, so nothing was deleted. Make some room on the disk and try again."
        default: return "Thambi Cloud didn't answer, so your data may still be there. Try again when you're online."
        }
    }

    /// In the question before one note is deleted.
    static func noteDeletion(isSent: Bool) -> String {
        "The Markdown file moves to the Trash." + (isSent ? " The note is deleted from your phone too, and moves to the Trash on your other computers." : "")
    }

    private static func count(_ number: Int, _ word: String) -> String { "\(number) \(word)\(number == 1 ? "" : "s")" }
}
