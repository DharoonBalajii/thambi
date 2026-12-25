//
//  ThambiFiles.swift
//  leanring-buddy
//
//  Small JSON files in Thambi's data folder, written in order off the main thread and readable
//  only by this macOS user.
//

import Foundation

nonisolated enum ThambiFiles {
    private static let queue = DispatchQueue(label: "com.dharoon.thambi.files", qos: .utility)

    /// Files whose last save did not reach the disk (it was full, say), with that save. Used on `queue` only.
    private nonisolated(unsafe) static var unsaved: [URL: @Sendable () -> Bool] = [:]

    /// What a file holds, for the log and for `lastSaveError`. A file's own name can say what a
    /// student is studying, so it is never told.
    enum Kind: String, Sendable {
        case library, cards, plans, mistakes, skills, lecture, other

        init(of file: URL) {
            switch (file.deletingLastPathComponent().lastPathComponent, file.lastPathComponent) {
            case ("Library", _), ("passages", _): self = .library
            case (_, "cards.json"): self = .cards
            case (_, "plans.json"): self = .plans
            case (_, "attempts.json"): self = .mistakes
            case (_, "skills.json"): self = .skills
            case (_, "lecture-draft.json"): self = .lecture
            default: self = .other
            }
        }
    }

    /// Posted on the main queue with the new `lastSaveError` as its object, or none.
    static let lastSaveErrorChanged = Notification.Name("ThambiLastSaveErrorChanged")
    /// Used on `queue` only.
    private nonisolated(unsafe) static var saveError: Kind?
    /// What could not be saved, twice in a row. Nil again as soon as everything is on the disk.
    static var lastSaveError: Kind? { queue.sync { saveError } }

    /// How long after a failed save it is tried once more: something else may have held the file.
    private static let secondTryAfter = 1.0

    /// Held while a file is written, so that none can be half way when everything is erased.
    private static let writing = NSLock()
    /// Used while `writing` is held only.
    private nonisolated(unsafe) static var isClosed = false

    /// Writes happen one after another, so a quick second save can never be overtaken by the first.
    static func write<Value: Encodable & Sendable>(_ value: Value, to file: URL) {
        write(file) { try? JSONEncoder().encode(value) }
    }

    /// The same for something large, which was encoded before: whoever waits for the queue waits less.
    static func write(encoded data: Data, to file: URL) { write(file) { data } }

    private static func write(_ file: URL, _ content: @escaping @Sendable () -> Data?) {
        queue.async {
            let save: @Sendable () -> Bool = { content().map { replace(file, with: $0) } ?? false }
            if save() || writing.withLock({ isClosed }) {
                unsaved[file] = nil
                // The disk takes files again: so it will take the others.
                if saveError != nil { saveTheUnsaved() }
            } else {
                unsaved[file] = save
                queue.asyncAfter(deadline: .now() + secondTryAfter) { tryOnceMore(file) }
            }
        }
    }

    /// On `queue`. A newer save of the same file may have worked by now; then there is nothing to do.
    private static func tryOnceMore(_ file: URL) {
        guard let save = unsaved[file] else { return }
        if save() {
            unsaved[file] = nil
            if saveError != nil { saveTheUnsaved() }
        } else {
            let kind = Kind(of: file)
            print("⚠️ Couldn't save (\(kind.rawValue))")
            tell(kind)
        }
    }

    /// On `queue`.
    private static func saveTheUnsaved() {
        for (file, save) in unsaved where save() { unsaved[file] = nil }
        if unsaved.isEmpty { tell(nil) }
    }

    /// On `queue`.
    private static func tell(_ kind: Kind?) {
        guard kind != saveError else { return }
        saveError = kind
        DispatchQueue.main.async { NotificationCenter.default.post(name: lastSaveErrorChanged, object: kind) }
    }

    /// Replaces a file as a whole, readable only by this macOS user. False when that did not work: then
    /// the old file is still there.
    static func replace(_ file: URL, with data: Data) -> Bool {
        writing.lock()
        defer { writing.unlock() }
        guard !isClosed else { return false }
        let fileManager = FileManager.default
        try? fileManager.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        guard (try? data.write(to: file, options: .atomic)) != nil else { return false }
        try? fileManager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        return true
    }

    /// Waits for every write queued so far and tries the failed ones once more. False when something is
    /// still only in memory. Sync asks before it notes down what both sides have: a card that is in its
    /// notes and not on the disk would look deleted after the next launch.
    static func finishWrites() -> Bool {
        queue.sync {
            saveTheUnsaved()
            return unsaved.isEmpty
        }
    }

    /// Everything is about to be erased: waits for the queued writes and lets go of the failed ones,
    /// which would otherwise be tried again and bring data back.
    static func forgetUnsaved() {
        queue.sync {
            unsaved = [:]
            tell(nil)
        }
    }

    /// "Erase everything": from here on nothing is written any more, also by work that began before and
    /// ends later. A file that is being read for the library would otherwise bring its text back.
    static func close() {
        writing.withLock { isClosed = true }
        forgetUnsaved()
    }

    static func read<Value: Decodable>(_ type: Value.Type, from file: URL) -> Value? {
        guard let data = try? Data(contentsOf: file) else { return nil }
        return try? JSONDecoder().decode(type, from: data)
    }

    /// Reads a saved file. One that exists but can't be decoded (half-written, damaged, or from a
    /// newer version with a field this one doesn't know) is moved aside to
    /// `<name>.corrupt-<date>` first, so the store starting empty can't overwrite it on its next save.
    static func load<Value: Decodable>(_ type: Value.Type, from file: URL) -> Value? {
        // Waits for queued writes so it never reads a file that is about to be replaced.
        waitForWrites()
        guard let data = contents(of: file) else { return nil }
        if let value = try? JSONDecoder().decode(type, from: data) { return value }
        moveAside(file)
        return nil
    }

    /// What is in a file, or nil when there is none. One that is there but can't be opened (a disk
    /// error, a wrong permission) is tried once more and then moved aside too: a store that starts
    /// empty would save over it.
    static func contents(of file: URL) -> Data? {
        if let data = try? Data(contentsOf: file) { return data }
        guard FileManager.default.fileExists(atPath: file.path) else { return nil }
        Thread.sleep(forTimeInterval: 0.1)
        if let data = try? Data(contentsOf: file) { return data }
        moveAside(file)
        return nil
    }

    /// Renames an unreadable file so it is kept for recovery. Returns the new location.
    @discardableResult
    static func moveAside(_ file: URL, now: Date = Date()) -> URL? {
        let stamp = ISO8601DateFormatter.string(from: now, timeZone: .current, formatOptions: [.withFullDate, .withTime])
        let aside = file.deletingLastPathComponent().appendingPathComponent("\(file.lastPathComponent).corrupt-\(stamp)")
        do {
            try FileManager.default.moveItem(at: file, to: aside)
            print("⚠️ \(file.lastPathComponent) couldn't be read; kept as \(aside.lastPathComponent)")
            return aside
        } catch {
            print("⚠️ \(file.lastPathComponent) couldn't be read or moved aside")
            return nil
        }
    }

    /// Runs after every write queued so far (before quitting, and in tests).
    static func waitForWrites() { queue.sync {} }

    /// True for two names of one file, which "Cells.md" and "cells.md" are on most Macs.
    static func isSameFile(_ path: String, _ other: String) -> Bool {
        func number(_ path: String) -> Int? { (try? FileManager.default.attributesOfItem(atPath: path))?[.systemFileNumber] as? Int }
        return path == other || number(path).map { $0 == number(other) } ?? false
    }

    static func delete(_ file: URL) {
        queue.async {
            unsaved[file] = nil
            try? FileManager.default.removeItem(at: file)
            if unsaved.isEmpty { tell(nil) }
        }
    }
}
