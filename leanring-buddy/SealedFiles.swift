//
//  SealedFiles.swift
//  leanring-buddy
//
//  Saved conversations and friends' messages, sealed on the disk (SealedFile.swift) so that someone
//  who gets hold of the disk can't read them. The key is in the Keychain (ConversationKey.swift).
//
//  What must never happen is that a saved conversation is lost. So:
//   - A file is replaced as a whole, after its replacement is complete on the disk.
//   - A file that can't be opened is moved aside, never written over.
//   - While the Keychain can't be asked, nothing is written and nothing is moved: what should be
//     saved waits in memory for the next save.
//   - A new key is made only when the Keychain says clearly that there is none, and only after
//     every file sealed with the lost one was moved aside.
//
//  An old, open file is read as it is. It is sealed on its next save, or quietly at launch.
//

import CryptoKit
import Foundation

/// Where the key is kept. The tests bring their own, never the real Keychain.
nonisolated protocol SealingKeyStore: Sendable {
    func look() -> SealingKeyAnswer
    /// Keeps a new key. Never replaces one that is there.
    func add(_ key: Data)
}

nonisolated enum SealingKeyAnswer: Equatable, Sendable {
    case found(Data)
    /// The store answered: there is no key.
    case missing
    /// Locked, refused or broken. There may well be a key.
    case unavailable
}

nonisolated final class SealedFiles: @unchecked Sendable {
    /// A folder with sealed files. `ours` gives the exact name of a file Thambi wrote there, or nil.
    struct Place: Sendable {
        let folder: URL
        let ours: @Sendable (String) -> String?
    }

    enum Loaded<Value> {
        case value(Value)
        case missing
        /// It was there and can't be opened. It is kept under another name.
        case setAside
        /// It is there, and the key or the disk can't be asked right now. Ask again later, and until
        /// then don't save anything in its place.
        case notNow

        /// The value, or `empty` when there is none to be had. Nil means: not now.
        func value(or empty: Value) -> Value? {
            switch self {
            case .value(let value): return value
            case .missing, .setAside: return empty
            case .notNow: return nil
            }
        }
    }

    private let places: [Place]
    private let keys: SealingKeyStore
    /// After a refusal the store is left alone for this long, so many files don't mean many questions.
    private let pause: TimeInterval
    private let replace: @Sendable (URL, Data) -> Bool
    private let queue = DispatchQueue(label: "com.dharoon.thambi.sealed-files", qos: .utility)

    // Everything below is used on `queue` only.
    private var key: Data?
    private var askAgain = Date.distantPast
    /// Saves that have not reached the disk, the newest for each file.
    private var waiting: [URL: Data] = [:]
    /// Files this run has read or written. Any other file is looked at before it is replaced.
    private var known: Set<URL> = []
    private var isClosed = false

    init(places: [Place], keys: SealingKeyStore, pause: TimeInterval = 5, replace: @escaping @Sendable (URL, Data) -> Bool = { SealedFiles.replaceOnDisk($0, with: $1) }) {
        self.places = places
        self.keys = keys
        self.pause = pause
        self.replace = replace
    }

    // MARK: - Reading

    func load<Value: Decodable>(_ type: Value.Type, from file: URL) -> Loaded<Value> {
        queue.sync {
            if let unsaved = waiting[file], let value = try? JSONDecoder().decode(type, from: unsaved) { return .value(value) }
            switch opened(file) {
            case .value(let plain):
                if let value = try? JSONDecoder().decode(type, from: plain) { return .value(value) }
                return setAside(file) ? .setAside : .notNow
            case .missing: return .missing
            case .setAside: return .setAside
            case .notNow: return .notNow
            }
        }
    }

    /// Every file of one folder. `isWhole` is false when some could not be opened right now.
    func loadAll<Value: Decodable>(_ type: Value.Type, in folder: URL) -> (values: [Value], isWhole: Bool) {
        guard let names = Self.names(in: folder), let place = places.first(where: { $0.folder == folder }) else { return ([], false) }
        var values: [Value] = [], isWhole = true
        for name in Set(names.compactMap(place.ours)) {
            switch load(type, from: folder.appendingPathComponent(name)) {
            case .value(let value): values.append(value)
            case .missing, .setAside: break
            case .notNow: isWhole = false
            }
        }
        return (values, isWhole)
    }

    /// The names of files that were moved aside in a folder.
    func setAsideNames(in folder: URL) -> [String] {
        (Self.names(in: folder) ?? []).filter { $0.contains(".json.corrupt-") }.sorted()
    }

    // MARK: - Saving

    /// Saves in order, off the main thread. `done` hears whether it reached the disk. If not, it
    /// waits in memory and goes with the next save.
    func save<Value: Encodable & Sendable>(_ value: Value, to file: URL, done: (@Sendable (Bool) -> Void)? = nil) {
        queue.async { [self] in
            guard !isClosed else { return }
            guard let plain = try? JSONEncoder().encode(value) else {
                print("⚠️ Couldn't write down something to save")
                done?(false)
                return
            }
            waiting[file] = plain
            writeWaiting()
            done?(waiting[file] == nil)
        }
    }

    /// True when the newest save of this file is on the disk. One that waits is tried once more.
    func isSaved(_ file: URL) async -> Bool {
        await withCheckedContinuation { answer in
            queue.async { [self] in
                if waiting[file] != nil { writeWaiting() }
                answer.resume(returning: waiting[file] == nil)
            }
        }
    }

    /// Removes a file, and what was moved aside under its name.
    func delete(_ file: URL) {
        queue.async { [self] in
            waiting[file] = nil
            known.remove(file)
            let folder = file.deletingLastPathComponent(), name = file.lastPathComponent.lowercased()
            for other in Self.names(in: folder) ?? [] where other.lowercased() == name || other.lowercased().hasPrefix(name + ".") {
                try? FileManager.default.removeItem(at: folder.appendingPathComponent(other))
            }
        }
    }

    /// Removes every file Thambi wrote in a folder: also those it could not open.
    func deleteAll(in folder: URL) {
        guard let place = places.first(where: { $0.folder == folder }) else { return }
        queue.async { [self] in
            for file in waiting.keys where file.deletingLastPathComponent().path == folder.path { waiting[file] = nil }
            for name in Self.names(in: folder) ?? [] {
                guard let end = name.range(of: ".json"), place.ours(String(name[..<end.upperBound])) != nil else { continue }
                try? FileManager.default.removeItem(at: folder.appendingPathComponent(name))
            }
        }
    }

    /// Before quitting: one more try for what is still only in memory.
    func finish() {
        queue.sync {
            askAgain = .distantPast
            writeWaiting()
        }
    }

    /// Before everything is erased: from here on no file is written and no key is made, however late
    /// a save comes.
    func close() {
        queue.sync {
            isClosed = true
            key = nil
            waiting = [:]
        }
    }

    // MARK: - Old files

    /// Seals the open files older versions left, one at a time so nobody waits long for the queue.
    /// Stops at the first that doesn't work (a full disk, a locked Keychain): the next launch goes on.
    func sealOldFiles() {
        queue.async { [self] in
            var files: [URL] = []
            for place in places {
                for name in Self.names(in: place.folder) ?? [] {
                    let file = place.folder.appendingPathComponent(name)
                    if let ours = place.ours(name) { files.append(place.folder.appendingPathComponent(ours)) }
                    if Self.isLeftover(file) { try? FileManager.default.removeItem(at: file) }
                }
            }
            sealNext(files[...])
        }
    }

    private func sealNext(_ files: ArraySlice<URL>) {
        guard let file = files.first else { return }
        queue.async { [self] in
            guard !isClosed, sealIfOpen(file) else { return }
            sealNext(files.dropFirst())
        }
    }

    /// False when it should have been sealed and could not be.
    private func sealIfOpen(_ file: URL) -> Bool {
        // A damaged one is left to whoever loads it: that is where the student is told.
        guard waiting[file] == nil, let data = try? Data(contentsOf: file), !SealedFile.isSealed(data),
              (try? JSONSerialization.jsonObject(with: data, options: .fragmentsAllowed)) != nil else { return true }
        return write(data, to: file)
    }

    /// Half a file from a save that was cut off. An hour, in case a second copy of Thambi is saving.
    private static func isLeftover(_ file: URL) -> Bool {
        guard file.pathExtension == "tmp" || file.lastPathComponent.hasPrefix(".dat.nosync"),
              let changed = try? file.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate else { return false }
        return changed < Date().addingTimeInterval(-3600)
    }

    // MARK: - On the queue

    /// What a file on the disk holds, opened.
    private func opened(_ file: URL) -> Loaded<Data> {
        guard !isClosed else { return .notNow }
        let onDisk = bytes(of: file)
        guard case .value(let data) = onDisk else { return onDisk }
        if SealedFile.isSealed(data) {
            switch sealingKey() {
            case .unavailable: return .notNow
            case .missing: return setAside(file) ? .setAside : .notNow
            case .found(let key):
                guard let plain = try? SealedFile.open(data, key: key, name: file.lastPathComponent) else { return setAside(file) ? .setAside : .notNow }
                known.insert(file)
                return .value(plain)
            }
        }
        known.insert(file)
        return .value(data)
    }

    /// A file as it is on the disk. One that is there and can't be read, also not a moment later, is moved aside.
    private func bytes(of file: URL) -> Loaded<Data> {
        for attempt in 0..<2 {
            if attempt > 0 { Thread.sleep(forTimeInterval: 0.1) }
            do { return .value(try Data(contentsOf: file)) } catch {
                guard FileManager.default.fileExists(atPath: file.path) else { return .missing }
                let reason = (error as NSError).userInfo[NSUnderlyingErrorKey] as? NSError
                // The Mac is short of something. That is not the file's fault.
                if let reason, reason.domain == NSPOSIXErrorDomain, [EMFILE, ENFILE, ENOMEM, EINTR, EAGAIN].contains(Int32(reason.code)) { return .notNow }
            }
        }
        return setAside(file) ? .setAside : .notNow
    }

    private func setAside(_ file: URL) -> Bool {
        known.remove(file)
        return ThambiFiles.moveAside(file) != nil
    }

    private func writeWaiting() {
        for (file, plain) in waiting where write(plain, to: file) { waiting[file] = nil }
    }

    private func write(_ plain: Data, to file: URL) -> Bool {
        guard !isClosed else { return false }
        if !known.contains(file), case .notNow = opened(file) { return false }
        guard case .found(let key) = sealingKey(forWriting: true),
              let sealed = try? SealedFile.seal(plain, key: key, name: file.lastPathComponent), replace(file, sealed) else {
            print("⚠️ Couldn't save a sealed file")
            return false
        }
        known.insert(file)
        return true
    }

    private enum Key { case found(SymmetricKey), missing, unavailable }

    /// The key for opening a file. `forWriting` also makes one when there is none, and makes sure the
    /// store still has it: what is sealed with a key nobody keeps is lost at the next launch.
    private func sealingKey(forWriting: Bool = false) -> Key {
        let opened = key.map { Key.found(SymmetricKey(data: $0)) }
        if let opened, !forWriting { return opened }
        guard Date() >= askAgain else { return opened ?? .unavailable }
        var answer = keys.look()
        if answer == .missing {
            guard forWriting else { return .missing }
            guard key != nil || setAsideAllSealed() else { return .unavailable }
            keys.add(key ?? SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) })
            // What the store holds now is the key, also when another copy of Thambi was quicker.
            answer = keys.look()
        }
        if case .found(let stored) = answer, stored.count == SealedFile.keyBytes {
            key = stored
            return .found(SymmetricKey(data: stored))
        }
        askAgain = Date().addingTimeInterval(pause)
        // Locked since it was read: the key is still there, so the one in memory is right.
        return answer == .unavailable ? opened ?? .unavailable : .unavailable
    }

    /// The key is gone, so no sealed file can be opened again. False when one could not be moved.
    private func setAsideAllSealed() -> Bool {
        for place in places {
            guard let names = Self.names(in: place.folder) else { return false }
            for name in Set(names.compactMap(place.ours)) {
                let file = place.folder.appendingPathComponent(name)
                switch bytes(of: file) {
                case .value(let data): if SealedFile.isSealed(data), !setAside(file) { return false }
                case .missing, .setAside: break
                case .notNow: return false
                }
            }
        }
        return true
    }

    // MARK: - The disk

    /// The names in a folder: none when there is no such folder, nil when it can't be read.
    private static func names(in folder: URL) -> [String]? {
        do { return try FileManager.default.contentsOfDirectory(atPath: folder.path) } catch {
            return FileManager.default.fileExists(atPath: folder.path) ? nil : []
        }
    }

    /// Writes next to the file, makes sure it is all there, and only then puts it in the file's
    /// place. If the power goes out in between, the old file is still whole.
    static func replaceOnDisk(_ file: URL, with data: Data) -> Bool {
        let fileManager = FileManager.default
        try? fileManager.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let new = file.appendingPathExtension("tmp")
        do {
            try? fileManager.removeItem(at: new)
            guard fileManager.createFile(atPath: new.path, contents: nil, attributes: [.posixPermissions: 0o600]) else { return false }
            let handle = try FileHandle(forWritingTo: new)
            defer { try? handle.close() }
            try handle.write(contentsOf: data)
            // The words reach the disk before the new name does. Not every disk knows the first way.
            if fcntl(handle.fileDescriptor, F_BARRIERFSYNC) == -1 { try handle.synchronize() }
            guard try Data(contentsOf: new) == data, rename(new.path, file.path) == 0 else { throw CocoaError(.fileWriteUnknown) }
            return true
        } catch {
            try? fileManager.removeItem(at: new)
            return false
        }
    }
}
