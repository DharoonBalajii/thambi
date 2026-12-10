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

    /// Writes happen one after another, so a quick second save can never be overtaken by the first.
    static func write<Value: Encodable & Sendable>(_ value: Value, to file: URL) {
        queue.async {
            let fileManager = FileManager.default
            try? fileManager.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            guard let data = try? JSONEncoder().encode(value), (try? data.write(to: file, options: .atomic)) != nil else {
                print("⚠️ Couldn't save \(file.lastPathComponent)")
                return
            }
            try? fileManager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        }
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
        guard let data = try? Data(contentsOf: file) else { return nil }
        if let value = try? JSONDecoder().decode(type, from: data) { return value }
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

    static func delete(_ file: URL) {
        queue.async { try? FileManager.default.removeItem(at: file) }
    }
}
