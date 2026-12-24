//
//  StudySkills.swift
//  leanring-buddy
//
//  The rules behind skills, routines and longer jobs. Pure Foundation, no UI, so they can be
//  unit-tested on their own.
//
//  • A skill is a saved request ("quiz me on …") with gaps to fill in.
//  • A routine runs a request by itself at a time you chose, while Thambi is open, and pauses
//    after three failures.
//  • A job is a request too big for one answer, done in parts with a cost shown first and a limit.
//

import Foundation

// MARK: - Skills

nonisolated struct StudySkill: Codable, Identifiable, Equatable, Sendable {
    var id: UUID
    var name: String
    /// May hold {topic} and {subject}, filled in when the skill is used.
    var prompt: String

    static let maximumNameCharacters = 40
    static let maximumPromptCharacters = 2_000
    static let maximumSkills = 60

    var needsTopic: Bool { prompt.contains("{topic}") }

    /// The request with its gaps filled. A missing subject reads as "my materials".
    func filled(topic: String?, subject: String?) -> String {
        let topicText = topic?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return prompt
            .replacingOccurrences(of: "{topic}", with: topicText.isEmpty ? "the main ideas" : topicText)
            .replacingOccurrences(of: "{subject}", with: subject ?? "my materials")
    }

    /// A usable skill from what the student typed, or nil.
    static func make(id: UUID = UUID(), name: String, prompt: String) -> StudySkill? {
        let cleanName = name.components(separatedBy: .newlines).joined(separator: " ").trimmingCharacters(in: .whitespaces)
        let cleanPrompt = prompt.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !cleanName.isEmpty, !cleanPrompt.isEmpty else { return nil }
        return StudySkill(id: id, name: String(cleanName.prefix(maximumNameCharacters)), prompt: String(cleanPrompt.prefix(maximumPromptCharacters)))
    }

    private static func builtIn(_ number: Int, _ name: String, _ prompt: String) -> StudySkill {
        StudySkill(id: UUID(uuidString: "7A000000-0000-4000-8000-0000000000\(String(format: "%02d", number))")!, name: name, prompt: prompt)
    }

    /// The ones Thambi comes with. They can be edited or removed like any other.
    static let starters: [StudySkill] = [
        builtIn(1, "Quiz me", "Ask me five short questions about {topic} from {subject}, one at a time. Wait for my answer before the next one, tell me what I missed, and cite where the answer is."),
        builtIn(2, "Explain simply", "Explain {topic} as if I am seeing it for the first time: an everyday example first, then the proper definition from {subject}, then the one mistake students make."),
        builtIn(3, "One-page summary", "Summarise {topic} from {subject} on one page: key terms, the main points in order, formulas, and three likely exam questions."),
        builtIn(4, "Compare in a table", "Compare {topic} in a table of at most four columns using {subject}, then one line on when each is used."),
        builtIn(5, "Two-mark answers", "Write eight 2-mark questions with answers on {topic} from {subject}, in the wording of my notes."),
        builtIn(6, "Find the gaps", "Looking at {subject}, what would someone need to know about {topic} that my notes do not cover? List the gaps only."),
        builtIn(7, "Mnemonic", "Give me one memorable mnemonic for {topic} from {subject} and what each part stands for.")
    ]

    /// "/qui photosynthesis" → the skills whose name starts like that, and the rest of the words.
    static func matches(typed text: String, in skills: [StudySkill]) -> [StudySkill]? {
        guard text.hasPrefix("/"), !text.contains("\n") else { return nil }
        let wanted = text.dropFirst().lowercased()
        guard !wanted.isEmpty else { return skills }
        return skills.filter { skill in
            let name = skill.name.lowercased()
            return name.hasPrefix(wanted) || name.split(separator: " ").contains { $0.hasPrefix(wanted) } || wanted.hasPrefix(name + " ") || wanted == name
        }
    }

    /// What was typed after the skill's name, the topic.
    func topic(inTyped text: String) -> String? {
        let typed = text.hasPrefix("/") ? String(text.dropFirst()) : text
        guard typed.lowercased().hasPrefix(name.lowercased()) else { return nil }
        let rest = typed.dropFirst(name.count).trimmingCharacters(in: .whitespacesAndNewlines)
        return rest.isEmpty ? nil : rest
    }

    /// A shared skill file: names and prompts only, checked before anything is kept.
    static func importing(_ data: Data) -> [StudySkill] {
        struct Shared: Decodable { var name: String; var prompt: String }
        guard data.count <= 300_000, let shared = try? JSONDecoder().decode([Shared].self, from: data) else { return [] }
        return shared.prefix(maximumSkills).compactMap { make(name: $0.name, prompt: $0.prompt) }
    }

    static func exporting(_ skills: [StudySkill]) -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        return (try? encoder.encode(skills.map { ["name": $0.name, "prompt": $0.prompt] })) ?? Data()
    }
}

// MARK: - Routines

nonisolated struct StudyRoutine: Codable, Identifiable, Equatable, Sendable {
    enum Repeats: String, Codable, CaseIterable, Sendable {
        case daily, weekdays, weekly

        var title: String {
            switch self {
            case .daily: return "Every day"
            case .weekdays: return "Monday to Friday"
            case .weekly: return "Once a week"
            }
        }
    }

    var id = UUID()
    var request: String
    var subject: String?
    var repeats: Repeats
    /// 1 is Sunday, as in Calendar. Only used when it repeats weekly.
    var weekday = 2
    var minutesOfDay: Int
    var isOn = true
    var createdAt: Date
    var lastRunAt: Date?
    var failuresInARow = 0
    /// Why it is paused, when it paused itself.
    var pausedBecause: String?
    /// Paise-accurate total of what it has cost.
    var spentRupees = 0.0

    static let maximumRoutines = 10
    static let failuresBeforePausing = 3
    /// A run missed by longer than this (Mac asleep, Thambi closed) is skipped, not made up later.
    static let latestHours = 12.0

    var timeText: String { String(format: "%d:%02d %@", (minutesOfDay / 60 + 11) % 12 + 1, minutesOfDay % 60, minutesOfDay < 720 ? "am" : "pm") }

    func whenText(calendar: Calendar = .current) -> String {
        switch repeats {
        case .daily: return "Every day at \(timeText)"
        case .weekdays: return "Monday to Friday at \(timeText)"
        case .weekly: return "Every \(calendar.weekdaySymbols[max(0, min(6, weekday - 1))]) at \(timeText)"
        }
    }

    private func runs(on day: Date, calendar: Calendar) -> Bool {
        let dayOfWeek = calendar.component(.weekday, from: day)
        switch repeats {
        case .daily: return true
        case .weekdays: return (2...6).contains(dayOfWeek)
        case .weekly: return dayOfWeek == weekday
        }
    }

    /// The time it should last have run at or before `now`.
    private func latestSlot(before now: Date, calendar: Calendar) -> Date? {
        for offset in 0...7 {
            guard let day = calendar.date(byAdding: .day, value: -offset, to: calendar.startOfDay(for: now)), runs(on: day, calendar: calendar),
                  let slot = calendar.date(bySettingHour: minutesOfDay / 60, minute: minutesOfDay % 60, second: 0, of: day), slot <= now else { continue }
            return slot
        }
        return nil
    }

    func nextRun(after now: Date, calendar: Calendar = .current) -> Date? {
        for offset in 0...8 {
            guard let day = calendar.date(byAdding: .day, value: offset, to: calendar.startOfDay(for: now)), runs(on: day, calendar: calendar),
                  let slot = calendar.date(bySettingHour: minutesOfDay / 60, minute: minutesOfDay % 60, second: 0, of: day), slot > now else { continue }
            return slot
        }
        return nil
    }

    /// True once per slot: not before it, not twice, and not long after it.
    func isDue(at now: Date, calendar: Calendar = .current) -> Bool {
        guard isOn, let slot = latestSlot(before: now, calendar: calendar), slot >= createdAt else { return false }
        if let lastRunAt, lastRunAt >= slot { return false }
        return now.timeIntervalSince(slot) <= Self.latestHours * 3600
    }

    mutating func finished(at date: Date, rupees: Double) {
        lastRunAt = date
        failuresInARow = 0
        pausedBecause = nil
        spentRupees += rupees
    }

    mutating func failed(at date: Date, reason: String) {
        lastRunAt = date
        failuresInARow += 1
        if failuresInARow >= Self.failuresBeforePausing {
            isOn = false
            pausedBecause = "Paused after \(failuresInARow) failures. \(reason)"
        }
    }

    mutating func turn(on: Bool, now: Date) {
        isOn = on
        pausedBecause = nil
        failuresInARow = 0
        // Turning it on must not run a slot from earlier today.
        if on { lastRunAt = max(lastRunAt ?? now, now) }
    }
}

/// Reads "every evening at 7, summarise today's notes" on this Mac, free. Nil when it isn't one.
nonisolated enum StudyRoutineParser {

    static func parse(_ text: String, now: Date) -> StudyRoutine? {
        var rest = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard rest.count >= 8, rest.count <= StudySkill.maximumPromptCharacters else { return nil }

        let weekdays = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"]
        var repeats: StudyRoutine.Repeats?
        var weekday = 2
        var partOfDay: String?

        func take(_ pattern: String) -> [String]? {
            guard let expression = try? NSRegularExpression(pattern: pattern, options: .caseInsensitive),
                  let match = expression.firstMatch(in: rest, range: NSRange(rest.startIndex..., in: rest)),
                  let whole = Range(match.range, in: rest) else { return nil }
            let groups = (0..<match.numberOfRanges).map { Range(match.range(at: $0), in: rest).map { String(rest[$0]) } ?? "" }
            rest.replaceSubrange(whole, with: " ")
            return groups
        }

        if let found = take(#"\b(?:every|each|on)\s+(sunday|monday|tuesday|wednesday|thursday|friday|saturday)s?(?:\s+(morning|afternoon|evening|night))?\b"#) {
            repeats = .weekly
            weekday = (weekdays.firstIndex(of: found[1].lowercased()) ?? 1) + 1
            partOfDay = found[2].lowercased()
        } else if take(#"\b(?:every|each)\s+(?:week\s?day|working day)s?\b|\bon\s+weekdays\b|\bmonday\s+to\s+friday\b"#) != nil {
            repeats = .weekdays
        } else if take(#"\b(?:every|each)\s+week\b|\bweekly\b|\bonce a week\b"#) != nil {
            repeats = .weekly
            weekday = Calendar.current.component(.weekday, from: now)
        } else if let found = take(#"\b(?:every|each)\s+(day|morning|afternoon|evening|night)\b|\bdaily\b"#) {
            repeats = .daily
            partOfDay = found[1].lowercased()
        }
        guard let repeats else { return nil }

        var minutes: Int?
        if let found = take(#"\b(?:at|by|around)\s+(\d{1,2})(?:[:.](\d{2}))?\s*(a\.?m\.?|p\.?m\.?)?(?=[\s,.;]|$)(?:\s*(?:in the\s+)?(morning|afternoon|evening|night))?"#),
           let hour = Int(found[1]), hour <= 23 {
            let minute = Int(found[2]) ?? 0
            let half = found[3].lowercased().replacingOccurrences(of: ".", with: "")
            let part = found[4].isEmpty ? (partOfDay ?? "") : found[4].lowercased()
            var hour24 = hour
            if half == "pm" { hour24 = hour % 12 + 12 }
            else if half == "am" { hour24 = hour % 12 }
            else if hour < 12, ["afternoon", "evening"].contains(part) || (part == "night" && hour >= 6) { hour24 = hour + 12 }
            else if hour == 12, part == "night" { hour24 = 0 }
            // "at 7" with nothing else: study hours are evenings more often than dawn.
            else if part.isEmpty, (1...6).contains(hour) { hour24 = hour + 12 }
            if minute < 60 { minutes = hour24 * 60 + minute }
        } else if take(#"\bat\s+noon\b"#) != nil { minutes = 12 * 60 }
        else if take(#"\bat\s+midnight\b"#) != nil { minutes = 0 }
        if minutes == nil {
            switch partOfDay ?? "" {
            case "morning": minutes = 8 * 60
            case "afternoon": minutes = 15 * 60
            case "night": minutes = 21 * 60
            default: minutes = 19 * 60
            }
        }

        // What is left is the request itself.
        var request = rest.replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression)
        request = request.replacingOccurrences(of: #"^[\s,.;:]*(?:(?:please|can you|could you|i want you to|and|then)\s+)*"#, with: "", options: [.regularExpression, .caseInsensitive])
        request = request.replacingOccurrences(of: #"[\s,;:]+$"#, with: "", options: .regularExpression).trimmingCharacters(in: .whitespaces)
        request = request.replacingOccurrences(of: #"\s+([,.])"#, with: "$1", options: .regularExpression)
        guard request.split(separator: " ").count >= 2, let first = request.first else { return nil }
        request = first.uppercased() + request.dropFirst()
        return StudyRoutine(request: request, subject: nil, repeats: repeats, weekday: weekday, minutesOfDay: minutes!, createdAt: now)
    }
}

// MARK: - Longer jobs

nonisolated struct StudyJob: Codable, Identifiable, Equatable, Sendable {
    enum Kind: String, Codable, Sendable { case revisionPack, answerBank }

    enum State: String, Codable, Sendable { case ready, running, stopped, finished, failed }

    struct Part: Codable, Equatable, Sendable {
        var title: String
        /// What is asked of the AI for this part.
        var request: String
        /// Text read for a revision pack; nil when the passages are searched for.
        var document: String?
        var result: String?
        var rupees = 0.0
        var failures = 0
    }

    var id = UUID()
    var kind: Kind
    var title: String
    var subject: String?
    var parts: [Part]
    var state: State = .ready
    var limitRupees: Double
    var createdAt: Date
    var message: String?
    var notePath: String?

    static let maximumParts = 40
    static let maximumPartCharacters = 9_000
    static let outputTokensPerPart = 900
    static let failuresPerPart = 2

    var doneCount: Int { parts.filter { $0.result != nil }.count }
    var spentRupees: Double { parts.reduce(0) { $0 + $1.rupees } }
    var nextPart: Int? { parts.firstIndex { $0.result == nil && $0.failures < Self.failuresPerPart } }
    var progress: Double { parts.isEmpty ? 0 : Double(doneCount) / Double(parts.count) }

    /// Would doing one more part go over the limit? Judged by the dearest part so far.
    var wouldPassLimit: Bool {
        let dearest = parts.map(\.rupees).max() ?? 0
        return spentRupees + dearest > limitRupees
    }

    /// Roughly what the job costs in the cloud: about four letters to a token, Haiku's prices.
    static func estimatedRupees(parts: [Part], rupeesPerDollar: Double = 94) -> Double {
        parts.reduce(0) { total, part in
            let input = Double((part.document?.count ?? 5_000) + part.request.count + 1_500) / 4
            return total + (input * 0.10 + Double(outputTokensPerPart) * 0.8 * 0.50) / 1_000_000 * rupeesPerDollar
        }
    }

    /// The whole job as one note. Parts that were not done are named, never left out silently.
    var markdown: String {
        var lines = ["# \(title)", ""]
        let missing = parts.filter { $0.result == nil }.map(\.title)
        for part in parts {
            guard let result = part.result else { continue }
            lines += ["## \(part.title)", "", result.trimmingCharacters(in: .whitespacesAndNewlines), ""]
        }
        if !missing.isEmpty { lines += ["## Not done", "", "These parts were not finished: " + missing.joined(separator: "; ") + "."] }
        return lines.joined(separator: "\n")
    }

    /// Splits a subject's passages into parts of one sitting each, in reading order, never mixing materials.
    static func revisionPack(subject: String, passages: [(material: String, page: Int?, text: String)], now: Date) -> StudyJob? {
        var parts: [Part] = []
        var material = "", text = "", firstPage: Int?, lastPage: Int?
        func flush() {
            let body = text.trimmingCharacters(in: .whitespacesAndNewlines)
            text = ""
            guard body.count >= 80 else { return }
            let pages = firstPage.map { first in lastPage.map { $0 > first ? ", pages \(first) to \($0)" : ", page \(first)" } ?? "" } ?? ""
            parts.append(Part(title: material + pages, request: revisionRequest, document: body))
        }
        for passage in passages {
            let piece = passage.text.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !piece.isEmpty else { continue }
            if passage.material != material || text.count + piece.count > maximumPartCharacters {
                flush()
                material = passage.material
                firstPage = passage.page
                lastPage = nil
            }
            lastPage = passage.page ?? lastPage
            text += (passage.page.map { "[page \($0)] " } ?? "") + String(piece.prefix(maximumPartCharacters)) + "\n\n"
        }
        flush()
        guard !parts.isEmpty else { return nil }
        // A library too big for one job is cut at the limit and the title says so.
        let wasCut = parts.count > maximumParts
        let kept = Array(parts.prefix(maximumParts))
        let cost = estimatedRupees(parts: kept)
        return StudyJob(kind: .revisionPack, title: "\(subject) revision pack\(wasCut ? " (first \(maximumParts) of \(parts.count) parts)" : "")", subject: subject,
                        parts: kept, limitRupees: max(1, (cost * 2).rounded(.up)), createdAt: now)
    }

    /// One part for each question in a pasted question bank.
    static func answerBank(subject: String?, questions: [String], marks: String?, now: Date) -> StudyJob? {
        let kept = questions.prefix(maximumParts)
        guard !kept.isEmpty else { return nil }
        let parts = kept.map { question in
            Part(title: String(question.prefix(160)), request: question + (marks.map { "\n\n(\($0))" } ?? ""), document: nil)
        }
        let cost = estimatedRupees(parts: parts)
        return StudyJob(kind: .answerBank, title: "\(subject.map { "\($0) " } ?? "")answer bank\(questions.count > maximumParts ? " (first \(maximumParts) of \(questions.count))" : "")",
                        subject: subject, parts: parts, limitRupees: max(1, (cost * 2).rounded(.up)), createdAt: now)
    }

    static let revisionRequest = "Make revision notes for this part: the key terms with one-line definitions, the main points in order, formulas in LaTeX, and three likely exam questions with short answers. Give page numbers where the text marks them. Use only this text."

    /// Questions out of a pasted bank: one per line or numbered, with wrapped lines joined.
    static func questions(in text: String) -> [String] {
        var questions: [String] = []
        // Windows ends a line with two signs; read as two line breaks they would keep a wrapped line apart.
        for rawLine in text.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.isEmpty { questions.append(""); continue }
            let isNumbered = line.range(of: #"^(?:q(?:uestion)?\s*)?\(?\d{1,3}\s*[.):\]]|^[-•*]\s|^q\d{1,3}\b|^\(?[a-h]\)\s"#, options: [.regularExpression, .caseInsensitive]) != nil
            let words = line.replacingOccurrences(of: #"^(?:(?:q(?:uestion)?\s*)?\(?\d{1,3}\s*[.):\]]|[-•*]|q\d{1,3}\b[.:)]?|\(?[a-h]\))\s*"#, with: "", options: [.regularExpression, .caseInsensitive])
            // A wrapped line carries on from the one above when that one has no end yet.
            if !isNumbered, let last = questions.last, !last.isEmpty, last.range(of: #"[.?!)\]]$"#, options: .regularExpression) == nil,
               words.first?.isLowercase == true {
                questions[questions.count - 1] = last + " " + words
            } else {
                questions.append(words)
            }
        }
        var seen = Set<String>()
        return questions.map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { $0.split(separator: " ").count >= 2 && $0.count <= 1_500 && seen.insert($0.lowercased()).inserted }
    }
}
