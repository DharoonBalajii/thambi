//
//  ThambiUsage.swift
//  leanring-buddy
//
//  What the Admin page shows: how Thambi has been used on this Mac. One small record per answer
//  with counts only (when, what kind, token counts, cost, how long, and a fixed label if it
//  failed). Never a question, an answer, a file name, a subject or the text of an error.
//
//  The records live in usage.jsonl next to the library, readable only by this macOS user, and
//  are never sent anywhere (see ThambiUsageLog.swift). The rules here are pure and unit-tested.
//

import Foundation

nonisolated enum ThambiUsage {

    enum Kind: String, Codable, CaseIterable, Sendable {
        /// Push-to-talk questions about the screen (and computer control).
        case spoken
        /// Questions typed on the Ask page.
        case typed
        /// Quizzes, flashcards and answer checking.
        case practice

        var title: String {
            switch self {
            case .spoken: return "Spoken"
            case .typed: return "Typed"
            case .practice: return "Practice"
            }
        }
    }

    struct Event: Codable, Equatable, Sendable {
        var at: Date
        var kind: Kind
        var input = 0
        var cached = 0
        var cacheWrite = 0
        var output = 0
        var rupees = 0.0
        var seconds = 0.0
        /// Nil when the answer arrived. Otherwise one of the fixed labels from `errorLabel`.
        var error: String?

        var totalTokens: Int { input + cached + cacheWrite + output }
    }

    /// How much history is kept: enough for a month's view, small enough to read in an instant.
    static let keptDays = 90
    static let maximumEvents = 5_000

    // MARK: Storing (one JSON object per line)

    static func line(for event: Event) -> String? {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .secondsSince1970
        encoder.outputFormatting = .sortedKeys
        guard let data = try? encoder.encode(event) else { return nil }
        return String(decoding: data, as: UTF8.self)
    }

    /// Reads the file's lines; a damaged line is skipped, not fatal.
    static func events(fromLines text: String) -> [Event] {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .secondsSince1970
        return text.split(separator: "\n").compactMap { line in
            guard line.count < 2_000 else { return nil }
            return try? decoder.decode(Event.self, from: Data(line.utf8))
        }
    }

    /// Drops what is older than `keptDays` and keeps at most `maximumEvents`, newest last.
    static func pruned(_ events: [Event], now: Date) -> [Event] {
        let cutoff = now.addingTimeInterval(-Double(keptDays) * 86_400)
        let recent = events.filter { $0.at >= cutoff && $0.at <= now.addingTimeInterval(86_400) }.sorted { $0.at < $1.at }
        return Array(recent.suffix(maximumEvents))
    }

    // MARK: Errors

    /// A short, fixed description of why an answer failed. Only the kind of failure is kept,
    /// never the message (a service's error text can quote the request). Nil for a cancel:
    /// stopping an answer is not an error.
    static func errorLabel(domain: String, code: Int) -> String? {
        switch domain {
        case "ClaudeAPI":
            switch code {
            case 401, 403: return "Key refused"
            case 402: return "Out of credit"
            case 408: return "Timed out"
            case 413: return "Request too large"
            case 429: return "Rate limited"
            case 500...599: return "Service error"
            case 400...499: return "Request refused (\(code))"
            default: return "Service error"
            }
        case NSURLErrorDomain:
            switch code {
            case NSURLErrorCancelled: return nil
            case NSURLErrorTimedOut: return "Timed out"
            case NSURLErrorNotConnectedToInternet, NSURLErrorNetworkConnectionLost, NSURLErrorDataNotAllowed: return "Offline"
            case NSURLErrorCannotFindHost, NSURLErrorDNSLookupFailed, NSURLErrorCannotConnectToHost: return "Can't reach the service"
            case NSURLErrorSecureConnectionFailed, NSURLErrorServerCertificateUntrusted, NSURLErrorServerCertificateHasBadDate,
                 NSURLErrorServerCertificateNotYetValid, NSURLErrorServerCertificateHasUnknownRoot: return "Secure connection failed"
            default: return "Network error"
            }
        case "Swift.CancellationError":
            return nil
        default:
            return "Other error"
        }
    }

    // MARK: Summaries for the Admin page

    struct Day: Equatable, Sendable {
        var start: Date
        var answers = 0
        var failures = 0
        var tokens = 0
        var rupees = 0.0
    }

    /// The last `count` days, oldest first, today last; days with nothing in them included.
    static func days(_ events: [Event], count: Int, now: Date, calendar: Calendar = .current) -> [Day] {
        let today = calendar.startOfDay(for: now)
        var days = (0..<max(count, 1)).reversed().compactMap { offset in
            calendar.date(byAdding: .day, value: -offset, to: today).map { Day(start: $0) }
        }
        let indexByDay = Dictionary(uniqueKeysWithValues: days.enumerated().map { ($0.element.start, $0.offset) })
        for event in events {
            guard let index = indexByDay[calendar.startOfDay(for: event.at)] else { continue }
            if event.error == nil {
                days[index].answers += 1
            } else {
                days[index].failures += 1
            }
            days[index].tokens += event.totalTokens
            days[index].rupees += event.rupees
        }
        return days
    }

    struct Totals: Equatable, Sendable {
        var answers = 0
        var failures = 0
        var rupees = 0.0
        var inputTokens = 0
        var cachedTokens = 0
        var outputTokens = 0
        var totalSeconds = 0.0
        var byKind: [Kind: (answers: Int, rupees: Double)] = [:]

        /// Share of the prompt that was read from the cache (cheaper), 0 to 1.
        var cacheShare: Double {
            let prompt = inputTokens + cachedTokens
            return prompt == 0 ? 0 : Double(cachedTokens) / Double(prompt)
        }
        var failureShare: Double {
            answers + failures == 0 ? 0 : Double(failures) / Double(answers + failures)
        }
        var averageSeconds: Double { answers == 0 ? 0 : totalSeconds / Double(answers) }
        var averageRupees: Double { answers == 0 ? 0 : rupees / Double(answers) }

        static func == (a: Totals, b: Totals) -> Bool {
            a.answers == b.answers && a.failures == b.failures && a.rupees == b.rupees && a.inputTokens == b.inputTokens
                && a.cachedTokens == b.cachedTokens && a.outputTokens == b.outputTokens && a.totalSeconds == b.totalSeconds
                && a.byKind.mapValues { $0.answers } == b.byKind.mapValues { $0.answers }
        }
    }

    static func totals(_ events: [Event], since start: Date) -> Totals {
        var totals = Totals()
        for event in events where event.at >= start {
            totals.rupees += event.rupees
            totals.inputTokens += event.input + event.cacheWrite
            totals.cachedTokens += event.cached
            totals.outputTokens += event.output
            if event.error == nil {
                totals.answers += 1
                totals.totalSeconds += event.seconds
                let previous = totals.byKind[event.kind] ?? (0, 0)
                totals.byKind[event.kind] = (previous.answers + 1, previous.rupees + event.rupees)
            } else {
                totals.failures += 1
            }
        }
        return totals
    }

    struct ErrorCount: Equatable, Sendable {
        var label: String
        var count: Int
        var last: Date
    }

    /// Failures grouped by label, most frequent first.
    static func errorCounts(_ events: [Event], since start: Date) -> [ErrorCount] {
        var grouped: [String: ErrorCount] = [:]
        for event in events where event.at >= start {
            guard let label = event.error else { continue }
            var entry = grouped[label] ?? ErrorCount(label: label, count: 0, last: event.at)
            entry.count += 1
            entry.last = max(entry.last, event.at)
            grouped[label] = entry
        }
        return grouped.values.sorted { $0.count != $1.count ? $0.count > $1.count : $0.last > $1.last }
    }

    /// "1.2M", "34k", "980".
    static func compactCount(_ value: Int) -> String {
        switch value {
        case 1_000_000...: return String(format: "%.1fM", Double(value) / 1_000_000).replacingOccurrences(of: ".0M", with: "M")
        case 10_000...: return "\(value / 1_000)k"
        case 1_000...: return String(format: "%.1fk", Double(value) / 1_000).replacingOccurrences(of: ".0k", with: "k")
        default: return "\(value)"
        }
    }
}
