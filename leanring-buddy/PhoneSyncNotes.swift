//
//  PhoneSyncNotes.swift
//  leanring-buddy
//
//  The notes folder as sync reads and changes it. A note is only ever replaced as a whole: the new
//  text is written beside it first and then takes its place, so when anything fails (the disk is
//  full, a file is locked) the note that was there is still there.
//

import Foundation

@MainActor
final class PhoneSyncNotes {

    /// Something else wrote in the note since it was read, so what was decided no longer fits.
    struct ChangedMeanwhile: Error {}

    struct Changes: Equatable {
        /// Files with new text, and what each was called before when it was renamed.
        var written: [Written] = []
        var removed: [URL] = []
        /// Names that could not be used, and the ones that were used instead.
        var otherNames: [String: String] = [:]

        struct Written: Equatable {
            var file: URL
            var before: URL?
        }
    }

    /// Bigger files are not notes. The library refuses them too.
    static let mostBytes = 30_000_000
    private static let unfinished = ".thambi-sync-"

    private struct Seen {
        var file: URL
        var modified: Date
        var bytes: Int
        /// Nil when it can't be read as text.
        var text: String?
    }

    let folder: URL
    private let moveToTrash: (URL) throws -> Void
    /// By title. Files that did not change are not read again.
    private var seen: [String: Seen] = [:]

    init(folder: URL, moveToTrash: @escaping (URL) throws -> Void = { try FileManager.default.trashItem(at: $0, resultingItemURL: nil) }) {
        self.folder = folder
        self.moveToTrash = moveToTrash
        // Left behind when Thambi was stopped in the middle of a change.
        for name in (try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? [] where name.hasPrefix(Self.unfinished) {
            try? FileManager.default.removeItem(at: folder.appendingPathComponent(name))
        }
    }

    var exists: Bool { FileManager.default.fileExists(atPath: folder.path) }

    // MARK: - Reading

    /// Every note, or nil when that can't be said for sure: the folder can't be read, or a note that
    /// both sides know (`known`, by title) is there but can't be read. A note must not look deleted
    /// because of that. A file that was never sent and can't be read is only left out.
    func notes(known: Set<String>, beingEdited: String? = nil) -> [SyncNote]? {
        guard exists else { return known.isEmpty ? [] : nil }
        guard look() else { return nil }
        var notes: [SyncNote] = []
        for (title, file) in seen {
            guard let text = file.text else {
                if known.contains(title) { return nil }
                continue
            }
            // The name in the letters it was sent in: macOS may write an accent in another way than the
            // phone did, and the same note must not look changed because of that.
            let name = known.firstIndex(of: title).map { known[$0] } ?? title
            notes.append(SyncNote(title: name, text: text, modified: SyncTime.milliseconds(file.modified), isBeingEdited: file.file.lastPathComponent == beingEdited))
        }
        return notes.sorted { $0.title < $1.title }
    }

    private func look() -> Bool {
        guard let files = try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil, options: .skipsHiddenFiles) else { return false }
        var now: [String: Seen] = [:]
        // The library knows a note by the folder's own path, and by nothing a link in it leads to.
        for file in files.map({ folder.appendingPathComponent($0.lastPathComponent) }) where file.pathExtension.lowercased() == "md" {
            let title = file.deletingPathExtension().lastPathComponent.precomposedStringWithCanonicalMapping
            guard let values = Self.values(of: file), let modified = values.contentModificationDate, let bytes = values.fileSize else {
                now[title] = Seen(file: file, modified: .distantPast, bytes: 0, text: nil)
                continue
            }
            if let before = seen[title], before.text != nil, before.modified == modified, before.bytes == bytes, before.file == file {
                now[title] = before
                continue
            }
            // A link is not followed: it could point at any file on this Mac.
            let isNote = values.isRegularFile == true && bytes <= Self.mostBytes
            now[title] = Seen(file: file, modified: modified, bytes: bytes, text: isNote ? (try? Data(contentsOf: file)).flatMap { String(data: $0, encoding: .utf8) } : nil)
        }
        seen = now
        return true
    }

    /// Asked anew each time: a URL remembers its values.
    private static func values(of file: URL) -> URLResourceValues? {
        var file = file
        file.removeAllCachedResourceValues()
        return try? file.resourceValues(forKeys: [.isRegularFileKey, .contentModificationDateKey, .fileSizeKey])
    }

    // MARK: - Changing

    /// What the last `perform` did, also when it could not do everything.
    private(set) var changes = Changes()

    /// Carries out the actions that are about notes, in their order. All new texts are on the disk before
    /// the first file changes. Gives back the names that could not be used, with the ones used instead.
    func perform(_ actions: [SyncAction]) throws -> [String: String] {
        changes = Changes()
        var ready: [Int: URL] = [:]
        defer { for file in ready.values { try? FileManager.default.removeItem(at: file) } }
        for (index, action) in actions.enumerated() {
            switch action {
            case .writeNote(let title, let text, let replacing):
                if let replacing { try checkUnchanged(replacing) }
                ready[index] = try prepare(text, title: title)
            case .keepCopy(let title, let text): ready[index] = try prepare(text, title: title)
            case .trashNote(let title): try checkUnchanged(title)
            case .putCard, .removeCard, .tick, .takeScan: break
            }
        }
        for (index, action) in actions.enumerated() {
            switch action {
            case .writeNote(let title, _, let replacing):
                if let replacing {
                    let before = file(replacing)
                    var target = before
                    if replacing != title {
                        if let moved = Self.rename(before, to: file(title)) { target = moved } else { changes.otherNames[title] = replacing }
                    }
                    changes.written.append(.init(file: target, before: before))
                    guard Darwin.rename(ready[index]!.path, target.path) == 0 else { throw Self.failure }
                } else {
                    let target = try put(ready[index]!, under: title)
                    let used = target.deletingPathExtension().lastPathComponent.precomposedStringWithCanonicalMapping
                    if used != title { changes.otherNames[title] = used }
                    changes.written.append(.init(file: target, before: nil))
                }
            case .keepCopy(let title, _):
                changes.written.append(.init(file: try put(ready[index]!, under: title), before: nil))
            case .trashNote(let title):
                let file = file(title)
                if FileManager.default.fileExists(atPath: file.path) { try moveToTrash(file) }
                changes.removed.append(file)
            case .putCard, .removeCard, .tick, .takeScan: continue
            }
            ready[index] = nil
        }
        return changes.otherNames
    }

    private func file(_ title: String) -> URL { seen[title]?.file ?? folder.appendingPathComponent("\(title).md") }

    private func checkUnchanged(_ title: String) throws {
        guard let before = seen[title] else { return }
        let now = Self.values(of: before.file)
        guard now?.contentModificationDate == before.modified, now?.fileSize == before.bytes else { throw ChangedMeanwhile() }
    }

    private func prepare(_ text: String, title: String) throws -> URL {
        // A note with nothing in it keeps its heading, so that it can be found and opened here. It is
        // sent in the same words either way.
        let text = SyncText.isBlank(text) ? SyncNotes.document(title: title, file: text) : text
        let file = folder.appendingPathComponent(Self.unfinished + UUID().uuidString)
        guard ThambiFiles.replace(file, with: Data(text.utf8)) else { throw Self.failure }
        return file
    }

    /// Puts a new file under this name, or under the next free one when something that is not a note of
    /// both sides has it. An existing file is never written over.
    private func put(_ ready: URL, under title: String) throws -> URL {
        for number in 1...200 {
            let target = folder.appendingPathComponent(number == 1 ? "\(title).md" : "\(title) \(number).md")
            if renamex_np(ready.path, target.path, UInt32(RENAME_EXCL)) == 0 { return target }
            guard errno == EEXIST else { throw Self.failure }
        }
        throw Self.failure
    }

    /// Nil when another file has the name. "cells" and "Cells" are one file on most Macs.
    private static func rename(_ old: URL, to new: URL) -> URL? {
        let isRespelled = ThambiFiles.isSameFile(old.path, new.path)
        return (isRespelled ? Darwin.rename(old.path, new.path) : renamex_np(old.path, new.path, UInt32(RENAME_EXCL))) == 0 ? new : nil
    }

    private static var failure: POSIXError { POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
}
