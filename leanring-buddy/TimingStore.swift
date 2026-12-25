//
//  TimingStore.swift
//  leanring-buddy
//
//  Measures how long the student waits and keeps the last 200 waits in timings.json, beside the
//  usage counts: milliseconds and the kind of question, never a word of it, readable only by this
//  macOS user, never sent anywhere. The rules are in TimingLog.swift.
//
//  The answer flow only reports: `began` when the student is done asking, `reached` at each step.
//  Reporting costs a clock reading; the file is written in the background once the voice speaks.
//

import Foundation

@MainActor
enum TimingStore {

    // MARK: Questions

    private static var stopwatch = TimingLog.Stopwatch()
    /// Seconds since the Mac started: this clock never goes back, whatever happens to the time of day.
    private static var clock: Double { ProcessInfo.processInfo.systemUptime }

    /// The student is done asking: the keys were let go, or a typed question was sent.
    static func began(_ kind: TimingLog.Kind) {
        stopwatch.began(kind, at: Int(Date().timeIntervalSince1970), clock: clock)
    }

    static func reached(_ step: TimingLog.Step) {
        guard let question = stopwatch.reached(step, clock: clock) else { return }
        change { $0.add(question) }
    }

    /// Stopped: nobody is waiting any more.
    static func forget() { stopwatch.forget() }

    // MARK: Starts

    enum StartStep { case icon, window }

    /// Counted from the moment macOS started the process, before the first line of Thambi's code.
    static func startReached(_ step: StartStep) {
        guard let began = processStart,
              let milliseconds = TimingLog.milliseconds(from: began.timeIntervalSince1970, to: Date().timeIntervalSince1970) else { return }
        let at = Int(began.timeIntervalSince1970)
        change { $0.add(TimingLog.Start(at: at, icon: step == .icon ? milliseconds : nil, window: step == .window ? milliseconds : nil)) }
    }

    private static var processStart: Date? {
        var info = kinfo_proc()
        var size = MemoryLayout<kinfo_proc>.stride
        var name = [CTL_KERN, KERN_PROC, KERN_PROC_PID, getpid()]
        guard sysctl(&name, UInt32(name.count), &info, &size, nil, 0) == 0, size > 0 else { return nil }
        let time = info.kp_proc.p_starttime
        return Date(timeIntervalSince1970: Double(time.tv_sec) + Double(time.tv_usec) / 1_000_000)
    }

    // MARK: The file

    nonisolated static let didChangeNotification = Notification.Name("ThambiTimingsDidChange")
    nonisolated static var fileURL: URL { StudyLibraryStore.baseDirectory.appendingPathComponent("timings.json") }

    /// Reading, adding and saving happen here one after the other, away from the main thread.
    nonisolated private static let queue = DispatchQueue(label: "com.dharoon.thambi.timings", qos: .utility)
    /// Only touched on `queue`.
    private nonisolated(unsafe) static var isClosed = false

    nonisolated static func load() async -> TimingLog.Records {
        await withCheckedContinuation { continuation in
            queue.async { continuation.resume(returning: saved()) }
        }
    }

    nonisolated static func clear() {
        queue.async {
            ThambiFiles.delete(fileURL)
            ThambiFiles.waitForWrites()
            tellThePage()
        }
    }

    /// "Erase everything" is running: nothing may write the file again after it is deleted.
    nonisolated static func close() { queue.sync { isClosed = true } }

    nonisolated private static func change(_ add: @escaping @Sendable (inout TimingLog.Records) -> Void) {
        queue.async {
            guard !isClosed else { return }
            var records = saved()
            add(&records)
            ThambiFiles.write(records, to: fileURL)
            tellThePage()
        }
    }

    /// Waits for what is still being written, and moves a file that can't be read aside.
    nonisolated private static func saved() -> TimingLog.Records {
        ThambiFiles.load(TimingLog.Records.self, from: fileURL) ?? TimingLog.Records()
    }

    nonisolated private static func tellThePage() {
        DispatchQueue.main.async { NotificationCenter.default.post(name: didChangeNotification, object: nil) }
    }
}
