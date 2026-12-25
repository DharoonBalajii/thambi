//
//  ThambiUsageLog.swift
//  leanring-buddy
//
//  Keeps ThambiUsage records in ~/Library/Application Support/Thambi/usage.jsonl: one line per
//  answer, counts only, mode 0600, never sent anywhere. Writing happens on a background queue so
//  an answer never waits for the disk.
//

import Foundation

nonisolated enum ThambiUsageLog {

    static let didChangeNotification = Notification.Name("ThambiUsageLogDidChange")

    static var fileURL: URL { StudyLibraryStore.baseDirectory.appendingPathComponent("usage.jsonl") }

    private static let queue = DispatchQueue(label: "com.dharoon.thambi.usage", qos: .utility)
    /// Rewritten (old lines dropped) once it passes this size.
    private static let compactAfterBytes = 1_000_000
    /// Used on `queue` only.
    private nonisolated(unsafe) static var isClosed = false

    /// "Erase everything": from here on nothing is written any more.
    static func close() { queue.sync { isClosed = true } }

    static func record(_ event: ThambiUsage.Event) {
        guard let line = ThambiUsage.line(for: event) else { return }
        queue.async {
            guard !isClosed else { return }
            let fileManager = FileManager.default
            let url = fileURL
            try? fileManager.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            if !fileManager.fileExists(atPath: url.path) {
                fileManager.createFile(atPath: url.path, contents: nil, attributes: [.posixPermissions: 0o600])
            }
            guard let handle = try? FileHandle(forWritingTo: url) else { return }
            defer { try? handle.close() }
            _ = try? handle.seekToEnd()
            try? handle.write(contentsOf: Data((line + "\n").utf8))
            if let size = try? handle.offset(), size > UInt64(compactAfterBytes) {
                rewrite(ThambiUsage.pruned(readAll(), now: Date()))
            }
            DispatchQueue.main.async { NotificationCenter.default.post(name: didChangeNotification, object: nil) }
        }
    }

    /// Everything kept, oldest first.
    static func load() async -> [ThambiUsage.Event] {
        await withCheckedContinuation { continuation in
            queue.async { continuation.resume(returning: ThambiUsage.pruned(readAll(), now: Date())) }
        }
    }

    static func clear() {
        queue.async {
            try? FileManager.default.removeItem(at: fileURL)
            DispatchQueue.main.async { NotificationCenter.default.post(name: didChangeNotification, object: nil) }
        }
    }

    private static func readAll() -> [ThambiUsage.Event] {
        guard let data = try? Data(contentsOf: fileURL, options: .mappedIfSafe), data.count < 20_000_000 else { return [] }
        return ThambiUsage.events(fromLines: String(decoding: data, as: UTF8.self))
    }

    private static func rewrite(_ events: [ThambiUsage.Event]) {
        let text = events.compactMap(ThambiUsage.line(for:)).joined(separator: "\n") + (events.isEmpty ? "" : "\n")
        guard (try? Data(text.utf8).write(to: fileURL, options: .atomic)) != nil else { return }
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: fileURL.path)
    }
}
