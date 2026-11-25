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

    /// Runs after every write queued so far (before quitting, and in tests).
    static func waitForWrites() { queue.sync {} }

    static func delete(_ file: URL) {
        queue.async { try? FileManager.default.removeItem(at: file) }
    }
}
