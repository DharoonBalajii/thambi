//
//  ThambiShutdown.swift
//  leanring-buddy
//
//  LOCAL ADDITION: the logic behind the "Shut down & remove permissions" button.
//
//  1. Stops the local voice server older versions of Thambi ran, if one is still running.
//  2. Removes Thambi's macOS permissions (Screen Recording, Accessibility, Microphone, Input
//     Monitoring) with Apple's own `tccutil reset`, scoped to Thambi's bundle identifier only.
//  3. The caller then quits the app.
//
//  Nothing here takes user-supplied input: every command and argument is fixed (or a parameter
//  chosen by the app itself), and nothing is run through a shell.
//

import Foundation

nonisolated enum ThambiShutdown {
    /// macOS privacy services Thambi uses. "All" is a final sweep for anything else granted to this app.
    static let permissionServicesToRemove = ["ScreenCapture", "Accessibility", "Microphone", "ListenEvent", "All"]

    /// How long quitting waits for all commands together. One that is not done by then goes on by
    /// itself after Thambi has quit.
    static let secondsForAll = 0.5

    struct Command: Sendable {
        let description: String
        let executablePath: String
        let arguments: [String]
        /// The exit codes that mean it worked.
        var goodStatuses: Set<Int32> = [0]
    }

    struct StepResult: Sendable, Equatable {
        enum Outcome: String, Sendable { case succeeded = "ok", failed = "FAILED", stillRunning = "still running" }
        let description: String
        let outcome: Outcome
    }

    /// Command-line fragment that identifies the voice server older versions of Thambi started from
    /// ~/Library/Application Support/Thambi Voice. The voice now runs inside the app.
    /// Matching on this path means no other program on the Mac is touched.
    static func defaultHelperProcessPatterns() -> [String] {
        let voiceFolder = NSHomeDirectory() + "/Library/Application Support/Thambi Voice"
        return [voiceFolder + "/venv"]
    }

    /// Asks every process whose command line contains one of the patterns to terminate.
    static func helperCommands(matching patterns: [String] = defaultHelperProcessPatterns()) -> [Command] {
        patterns.map { pattern in
            // pkill treats the pattern as a regular expression: escape it so paths match literally.
            // It exits 0 if something was stopped, 1 if nothing matched (both are fine).
            Command(description: "stop helper processes matching \(pattern)", executablePath: "/usr/bin/pkill",
                    arguments: ["-TERM", "-f", NSRegularExpression.escapedPattern(for: pattern)], goodStatuses: [0, 1])
        }
    }

    /// Removes Thambi's permissions. Only this bundle identifier is affected.
    static func permissionCommands(forBundleIdentifier bundleIdentifier: String) -> [Command] {
        permissionServicesToRemove.map { service in
            Command(description: "remove \(service) permission", executablePath: "/usr/bin/tccutil", arguments: ["reset", service, bundleIdentifier])
        }
    }

    /// Runs programs directly (no shell), side by side and off the main thread: none needs another to
    /// be done first. Returns when all have finished, at the latest after `seconds`.
    static func run(_ commands: [Command], within seconds: Double = secondsForAll) async -> [StepResult] {
        await withCheckedContinuation { continuation in
            DispatchQueue.global(qos: .userInitiated).async {
                let deadline = DispatchTime.now() + seconds
                let outcomes = Outcomes(), group = DispatchGroup()
                for (index, command) in commands.enumerated() {
                    let process = Process()
                    process.executableURL = URL(fileURLWithPath: command.executablePath)
                    process.arguments = command.arguments
                    // Not a pipe: a command that outlives Thambi would be ended for writing to it.
                    process.standardOutput = FileHandle.nullDevice
                    process.standardError = FileHandle.nullDevice
                    group.enter()
                    process.terminationHandler = { ended in
                        outcomes.set(index, command.goodStatuses.contains(ended.terminationStatus) ? .succeeded : .failed)
                        group.leave()
                    }
                    do {
                        try process.run()
                    } catch {
                        outcomes.set(index, .failed)
                        group.leave()
                    }
                }
                _ = group.wait(timeout: deadline)
                continuation.resume(returning: commands.enumerated().map { StepResult(description: $1.description, outcome: outcomes.get($0)) })
            }
        }
    }

    /// Written by whichever command ends, read once at the deadline.
    private final class Outcomes: @unchecked Sendable {
        private let lock = NSLock()
        private var known: [Int: StepResult.Outcome] = [:]
        func set(_ index: Int, _ outcome: StepResult.Outcome) { lock.withLock { known[index] = outcome } }
        func get(_ index: Int) -> StepResult.Outcome { lock.withLock { known[index] ?? .stillRunning } }
    }
}
