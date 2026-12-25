//
//  StudyPlanner.swift
//  leanring-buddy
//
//  Planning to an exam date: what previous-year papers ask again and again, a day-by-day plan
//  that learns each unit and comes back to it on a spaced schedule, and the study streak.
//
//  • Previous-year papers are split into questions and repeated questions are found on this Mac,
//    by the words they share (free). Mapping each question to a unit is an optional AI step.
//  • The plan learns units in order across the first part of the time left, revisits each one
//    1, 3 and 7 days later, and keeps the last days for full revision and papers.
//
//  Pure Foundation, no UI, so it can be unit-tested on its own.
//

import Foundation

// MARK: - Days

nonisolated enum StudyDay {
    /// "2026-11-17" in the Mac's own time zone: one key per calendar day.
    static func key(for date: Date, calendar: Calendar = .current) -> String {
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", parts.year ?? 0, parts.month ?? 0, parts.day ?? 0)
    }

    static func date(fromKey key: String, calendar: Calendar = .current) -> Date? {
        let parts = key.split(separator: "-").compactMap { Int($0) }
        guard parts.count == 3 else { return nil }
        return calendar.date(from: DateComponents(year: parts[0], month: parts[1], day: parts[2]))
    }

    static func daysBetween(_ from: Date, _ to: Date, calendar: Calendar = .current) -> Int {
        calendar.dateComponents([.day], from: calendar.startOfDay(for: from), to: calendar.startOfDay(for: to)).day ?? 0
    }
}

// MARK: - Streak

nonisolated enum StudyStreak {
    /// Days in a row with some study, counting back from today (or from yesterday, so a streak
    /// isn't lost before today's study is done), and the longest run ever.
    static func compute(activeDays: Set<String>, today: Date, calendar: Calendar = .current) -> (current: Int, longest: Int) {
        func key(_ offset: Int) -> String {
            StudyDay.key(for: calendar.date(byAdding: .day, value: -offset, to: today)!, calendar: calendar)
        }
        var current = 0
        var offset = activeDays.contains(key(0)) ? 0 : 1
        while activeDays.contains(key(offset)) { current += 1; offset += 1 }

        let sorted = activeDays.compactMap { StudyDay.date(fromKey: $0, calendar: calendar) }.sorted()
        var longest = 0
        var run = 0
        var previous: Date?
        for day in sorted {
            if let previous, StudyDay.daysBetween(previous, day, calendar: calendar) == 1 { run += 1 } else { run = 1 }
            longest = max(longest, run)
            previous = day
        }
        return (current, max(longest, current))
    }
}

// MARK: - Focus timer

nonisolated enum StudyTimerRules {
    static let focusChoices = [15, 25, 45, 60]
    static let defaultFocusMinutes = 25
    static let breakMinutes = 5

    /// "24:59", "1:00:00".
    static func clockLabel(seconds: Int) -> String {
        let s = max(0, seconds)
        if s >= 3600 { return String(format: "%d:%02d:%02d", s / 3600, (s % 3600) / 60, s % 60) }
        return String(format: "%d:%02d", s / 60, s % 60)
    }

    /// Whole seconds left on the clock. A clock drawn once a second lands a hair before or after the
    /// second, and must not show the same one twice.
    static func remainingSeconds(until end: Date, at now: Date) -> Int {
        max(0, Int((end.timeIntervalSince(now) - 0.01).rounded(.up)))
    }

    /// The minutes a session adds to each day it touched. Only the time this Mac was awake counts, so
    /// closing the lid is not studying, and never more than was planned. A session over midnight is
    /// split there; time slept is taken off the end, which is where a closed lid usually falls.
    static func credit(from start: Date, to end: Date, awakeSeconds: Double, plannedMinutes: Int, calendar: Calendar = .current) -> [(day: String, minutes: Int)] {
        // The two clocks drift apart by a second or so in an hour: that must not cost a minute.
        let isWhole = awakeSeconds >= Double(plannedMinutes) * 60 - 5
        var left = isWhole ? plannedMinutes : max(0, Int(awakeSeconds / 60))
        var credit: [(day: String, minutes: Int)] = []
        var from = start
        while left > 0 {
            let midnight = calendar.date(byAdding: .day, value: 1, to: calendar.startOfDay(for: from)) ?? end
            let isLastDay = midnight >= end
            let minutes = isLastDay ? left : min(left, Int((midnight.timeIntervalSince(from) / 60).rounded()))
            if minutes > 0 { credit.append((StudyDay.key(for: from, calendar: calendar), minutes)) }
            left -= minutes
            if isLastDay { break }
            from = midnight
        }
        return credit
    }

    /// "45 min", "1 h 20 min".
    static func durationLabel(minutes: Int) -> String {
        if minutes < 60 { return "\(minutes) min" }
        return minutes % 60 == 0 ? "\(minutes / 60) h" : "\(minutes / 60) h \(minutes % 60) min"
    }
}

// MARK: - Previous-year papers

nonisolated struct PaperQuestion: Equatable, Sendable {
    var text: String
    var marks: Int?
    var year: String?
    var paperTitle: String
}

nonisolated struct RepeatedQuestion: Codable, Equatable, Sendable {
    /// The clearest wording (the longest).
    var text: String
    var askedCount: Int
    var years: [String]
    var marks: Int?
    var unit: String?
    var topic: String?

    /// How much it is worth preparing: how often it comes times what it carries.
    var weight: Int { askedCount * max(2, marks ?? 2) }
}

nonisolated enum StudyPapers {

    /// "2023", "Nov/Dec 2022" and similar in a file name or the first lines of a paper.
    static func year(in text: String) -> String? {
        guard let regex = try? NSRegularExpression(pattern: #"\b(19[89]\d|20[0-4]\d)\b"#),
              let match = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)),
              let range = Range(match.range(at: 1), in: text) else { return nil }
        return String(text[range])
    }

    /// Splits a paper's text into questions. A question starts at a number like "1.", "Q2",
    /// "11)", "12 (a)" or a sub-part "(b)"; marks like "(16)", "[5 marks]" or "(2 M)" are read off.
    static func questions(inPaperText text: String, paperTitle: String) -> [PaperQuestion] {
        let year = year(in: paperTitle) ?? year(in: String(text.prefix(400)))
        let startPattern = #"^\s*(?:q\.?\s*)?(?:\d{1,2}\s*[\.\)]|\d{1,2}\s*\(?[a-h]\)|\(?[a-h]\)|\(?(?:i|ii|iii|iv|v|vi)\))\s+"#
        guard let startRegex = try? NSRegularExpression(pattern: startPattern, options: [.caseInsensitive]) else { return [] }
        var pieces: [String] = []
        var current = ""
        for rawLine in text.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            guard !line.isEmpty else { continue }
            let range = NSRange(line.startIndex..., in: line)
            if let match = startRegex.firstMatch(in: line, range: range), let matchRange = Range(match.range, in: line) {
                if !current.isEmpty { pieces.append(current) }
                current = String(line[matchRange.upperBound...])
            } else if !current.isEmpty {
                current += " " + line
            }
        }
        if !current.isEmpty { pieces.append(current) }

        return pieces.compactMap { piece in
            let (cleaned, marks) = removingMarks(from: piece)
            let words = cleaned.split(separator: " ")
            guard words.count >= 2, cleaned.count >= 12, cleaned.count <= 900 else { return nil }
            // "Or", "Part B", instructions to candidates are not questions.
            let lower = cleaned.lowercased()
            if lower.hasPrefix("answer all") || lower.hasPrefix("answer any") || lower.contains("time:") && lower.contains("marks") && words.count < 12 { return nil }
            return PaperQuestion(text: cleaned, marks: marks, year: year, paperTitle: paperTitle)
        }
    }

    static func removingMarks(from text: String) -> (String, Int?) {
        let pattern = #"[\(\[]\s*(\d{1,2})\s*(?:marks?|m)?\s*[\)\]]\s*$|\b(\d{1,2})\s*marks?\s*$"#
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return (text, nil) }
        let trimmed = text.trimmingCharacters(in: .whitespaces)
        let range = NSRange(trimmed.startIndex..., in: trimmed)
        guard let match = regex.firstMatch(in: trimmed, range: range) else { return (trimmed, nil) }
        var marks: Int?
        for group in 1...2 {
            if let r = Range(match.range(at: group), in: trimmed) { marks = Int(trimmed[r]) }
        }
        let withoutMarks = (trimmed as NSString).replacingCharacters(in: match.range, with: "").trimmingCharacters(in: .whitespaces)
        return (withoutMarks.replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression), marks)
    }

    /// The words that carry a question's meaning (no "explain", "with neat diagram").
    static func meaningWords(_ text: String) -> Set<String> {
        let taskWords: Set<String> = ["explain", "describe", "discuss", "define", "write", "short", "note", "notes", "brief", "briefly",
                                      "detail", "neat", "diagram", "sketch", "suitable", "example", "examples", "differentiate",
                                      "distinguish", "compare", "list", "state", "give", "derive", "illustrate", "elaborate", "mention", "draw", "with", "help"]
        return Set(StudyLibrary.searchWords(in: text).filter { !taskWords.contains($0) && $0.count > 1 })
    }

    /// Questions asked more than once across papers (or within one), grouped by shared words.
    /// Two questions are the same when most of their meaning words match (Jaccard 0.5 or more).
    static func repeatedQuestions(_ questions: [PaperQuestion], threshold: Double = 0.5) -> [RepeatedQuestion] {
        var groups: [(words: Set<String>, members: [PaperQuestion])] = []
        for question in questions {
            let words = meaningWords(question.text)
            guard words.count >= 2 else { continue }
            if let index = groups.firstIndex(where: { group in
                let shared = Double(group.words.intersection(words).count)
                return shared / Double(group.words.union(words).count) >= threshold
            }) {
                groups[index].members.append(question)
                groups[index].words.formUnion(words)
            } else {
                groups.append((words, [question]))
            }
        }
        return groups.map { group in
            let years = Array(Set(group.members.compactMap(\.year))).sorted()
            let marks = group.members.compactMap(\.marks).max()
            let clearest = group.members.max { $0.text.count < $1.text.count }!.text
            return RepeatedQuestion(text: clearest, askedCount: group.members.count, years: years, marks: marks)
        }
        .sorted { ($0.weight, $0.askedCount, $1.text) > ($1.weight, $1.askedCount, $0.text) }
    }

    // MARK: Units, with the AI

    static let unitMappingSystemPrompt = """
    you sort a college student's previous-year exam questions into the units of their syllabus.

    reply with one line per question, in the same order, nothing else:
    number | unit name exactly as listed (or "other") | a topic of two to five words
    """

    static func unitMappingPrompt(questions: [RepeatedQuestion], units: [String]) -> String {
        var prompt = "units:\n" + units.enumerated().map { "- \($0.element)" }.joined(separator: "\n") + "\n\nquestions:\n"
        for (offset, question) in questions.enumerated() {
            prompt += "\(offset + 1). \(question.text.prefix(300))\n"
        }
        return prompt
    }

    /// Reads "3 | Unit 2 Transactions | deadlock handling" lines back onto the questions.
    static func applyUnitMapping(_ reply: String, to questions: [RepeatedQuestion], units: [String]) -> [RepeatedQuestion] {
        var result = questions
        for line in reply.components(separatedBy: .newlines) {
            let parts = line.split(separator: "|").map { $0.trimmingCharacters(in: .whitespaces) }
            guard parts.count >= 2, let number = Int(parts[0].filter(\.isNumber)), number >= 1, number <= result.count else { continue }
            let unit = units.first { $0.caseInsensitiveCompare(parts[1]) == .orderedSame }
                ?? units.first { parts[1].localizedCaseInsensitiveContains($0) || $0.localizedCaseInsensitiveContains(parts[1]) }
            result[number - 1].unit = unit
            if parts.count >= 3, !parts[2].isEmpty { result[number - 1].topic = parts[2] }
        }
        return result
    }

    /// Marks each unit carries across the papers, highest first. Units no question touched are 0.
    static func unitWeights(_ questions: [RepeatedQuestion], units: [String]) -> [(unit: String, marks: Int)] {
        units.map { unit in
            (unit, questions.filter { $0.unit == unit }.reduce(0) { $0 + $1.askedCount * ($1.marks ?? 2) })
        }
        .sorted { $0.marks > $1.marks }
    }
}

// MARK: - Plan

nonisolated struct StudyPlanTask: Codable, Equatable, Hashable, Sendable {
    enum Kind: String, Codable, Sendable { case learn, revise, papers, fullRevision }
    var kind: Kind
    var unit: String?

    var title: String {
        switch kind {
        case .learn: return "Learn \(unit ?? "")"
        case .revise: return "Revise \(unit ?? "")"
        case .papers: return "Previous-year questions"
        case .fullRevision: return "Revise everything"
        }
    }

    /// A stable id per day, so ticks survive a rebuilt plan with the same tasks.
    func id(on dayKey: String) -> String { "\(dayKey)|\(kind.rawValue)|\(unit ?? "")" }
}

nonisolated struct StudyPlanDay: Equatable, Sendable {
    var date: Date
    var dayKey: String
    var tasks: [StudyPlanTask]
}

nonisolated enum StudyPlanBuilder {
    static let revisionGaps = [1, 3, 7]

    /// A plan from today to the day before the exam.
    /// • Units are learned in syllabus order; a heavier unit (more marks in past papers) gets more
    ///   days. Learning takes about 60% of the days, at most one unit a day unless time is short.
    /// • Each unit is revised 1, 3 and 7 days after it is learned, when there is room before the end.
    /// • The last 15% of days (at least one) are full revision with past papers.
    static func plan(units: [(name: String, weight: Int)], today: Date, examDate: Date, calendar: Calendar = .current) -> [StudyPlanDay] {
        let dayCount = StudyDay.daysBetween(today, examDate, calendar: calendar)
        guard dayCount >= 1, !units.isEmpty else { return [] }
        let days = (0..<dayCount).map { calendar.date(byAdding: .day, value: $0, to: calendar.startOfDay(for: today))! }
        var tasksByDay = Array(repeating: [StudyPlanTask](), count: dayCount)

        let finalDays = dayCount >= 4 ? max(1, Int((Double(dayCount) * 0.15).rounded())) : (dayCount >= 2 ? 1 : 0)
        let learningDays = max(1, min(dayCount - finalDays, Int((Double(dayCount) * 0.6).rounded(.up))))

        // Days per unit by weight: every unit at least one share, heavier units up to two more.
        let maxWeight = max(1, units.map(\.weight).max() ?? 1)
        let shares = units.map { 1.0 + 2.0 * Double($0.weight) / Double(maxWeight) * (units.contains { $0.weight > 0 } ? 1 : 0) }
        let totalShares = shares.reduce(0, +)
        var cursor = 0.0
        var learnedOn: [(unit: String, day: Int)] = []
        for (index, unit) in units.enumerated() {
            let startDay = Int(cursor / totalShares * Double(learningDays))
            cursor += shares[index]
            let endDay = max(startDay + 1, Int((cursor / totalShares * Double(learningDays)).rounded()))
            for day in startDay..<min(endDay, learningDays) {
                if !tasksByDay[day].contains(StudyPlanTask(kind: .learn, unit: unit.name)) {
                    tasksByDay[day].append(StudyPlanTask(kind: .learn, unit: unit.name))
                }
            }
            learnedOn.append((unit.name, min(endDay, learningDays) - 1))
        }

        let lastRevisionDay = dayCount - finalDays - 1
        for learned in learnedOn {
            for gap in revisionGaps {
                let day = learned.day + gap
                if day <= lastRevisionDay { tasksByDay[day].append(StudyPlanTask(kind: .revise, unit: learned.unit)) }
            }
        }
        for day in (dayCount - finalDays)..<dayCount where day >= 0 {
            tasksByDay[day] = [StudyPlanTask(kind: .fullRevision), StudyPlanTask(kind: .papers)]
        }
        // With one day left there is no final stretch; revise what there is.
        if finalDays == 0, dayCount == 1 { tasksByDay[0].append(StudyPlanTask(kind: .papers)) }

        return days.enumerated().map { offset, date in
            StudyPlanDay(date: date, dayKey: StudyDay.key(for: date, calendar: calendar), tasks: tasksByDay[offset])
        }
    }
}

// MARK: - Units

nonisolated enum StudyUnits {
    static let maximumUnits = 20

    /// Reads the units out of a pasted syllabus. Lines such as "Unit 2: Transactions", "UNIT III -
    /// Memory" or "Module 4 Networks" are units; if there are none, every short line is one.
    static func parse(_ syllabus: String) -> [String] {
        let lines = syllabus.components(separatedBy: .newlines)
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty }
        let unitPattern = #"^(?:unit|module|chapter)\s*[-:.]?\s*(?:\d{1,2}|[ivx]{1,5})\b"#
        let named = lines.filter { $0.range(of: unitPattern, options: [.regularExpression, .caseInsensitive]) != nil }
        let chosen = named.isEmpty
            ? lines.map { $0.replacingOccurrences(of: #"^(?:[-*•]|\d{1,2}[.)])\s*"#, with: "", options: .regularExpression) }
            : named
        var seen = Set<String>()
        return Array(chosen
            .map { String($0.replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression).prefix(80)).trimmingCharacters(in: .whitespaces) }
            .filter { $0.count >= 2 && seen.insert($0.lowercased()).inserted }
            .prefix(maximumUnits))
    }

    /// Gives each question the unit whose name shares the most words with it, for free on this
    /// Mac. Questions no unit name matches are left alone (the optional AI step can place them).
    static func matchByWords(_ questions: [RepeatedQuestion], units: [String]) -> [RepeatedQuestion] {
        let generic: Set<String> = ["unit", "module", "chapter", "introduction", "basic", "concept"]
        let unitWords = units.map { Set(StudyLibrary.searchWords(in: $0)).subtracting(generic) }
        return questions.map { question in
            guard question.unit == nil else { return question }
            let words = StudyPapers.meaningWords(question.text)
            let scores = unitWords.map { $0.intersection(words).count }
            guard let best = scores.max(), best > 0, let index = scores.firstIndex(of: best) else { return question }
            var placed = question
            placed.unit = units[index]
            return placed
        }
    }
}

// MARK: - Keeping to a plan

nonisolated enum StudyPlanProgress {

    /// Ticks a task, or takes the tick back. True when it counts as one review: the first time a task
    /// is ticked, on this Mac or on the phone, and never again, the same as on the phone.
    static func tick(_ task: String, isDone: Bool, done: inout Set<String>, everTicked: inout Set<String>?) -> Bool {
        // Plans saved before this was kept only know what is ticked now.
        var seen = (everTicked ?? []).union(done)
        let isFirst = isDone && seen.insert(task).inserted
        everTicked = seen
        if isDone { done.insert(task) } else { done.remove(task) }
        return isFirst
    }

    /// Tasks from days before today that were never ticked.
    static func missed(in days: [StudyPlanDay], done: Set<String>, todayKey: String) -> [(day: StudyPlanDay, task: StudyPlanTask)] {
        days.filter { $0.dayKey < todayKey }.flatMap { day in
            day.tasks.filter { !done.contains($0.id(on: day.dayKey)) }.map { (day, $0) }
        }
    }

    /// Units whose every "learn" task was ticked.
    static func learnedUnits(in days: [StudyPlanDay], done: Set<String>) -> Set<String> {
        var total: [String: Int] = [:]
        var ticked: [String: Int] = [:]
        for day in days {
            for task in day.tasks where task.kind == .learn {
                guard let unit = task.unit else { continue }
                total[unit, default: 0] += 1
                if done.contains(task.id(on: day.dayKey)) { ticked[unit, default: 0] += 1 }
            }
        }
        return Set(total.filter { ticked[$0.key] == $0.value }.keys)
    }

    /// A new plan from today for what is left. Units already learned are not learned again; each
    /// is revised once on the lightest days. Nothing is scolded, the rest is simply re-spread.
    static func catchUp(units: [(name: String, weight: Int)], learned: Set<String>, today: Date, examDate: Date, calendar: Calendar = .current) -> [StudyPlanDay] {
        let left = units.filter { !learned.contains($0.name) }
        let known = units.filter { learned.contains($0.name) }
        let dayCount = StudyDay.daysBetween(today, examDate, calendar: calendar)
        guard dayCount >= 1, !units.isEmpty else { return [] }
        var days: [StudyPlanDay]
        if left.isEmpty {
            days = (0..<dayCount).map { offset in
                let date = calendar.date(byAdding: .day, value: offset, to: calendar.startOfDay(for: today))!
                let isLast = offset >= dayCount - max(1, Int((Double(dayCount) * 0.15).rounded()))
                return StudyPlanDay(date: date, dayKey: StudyDay.key(for: date, calendar: calendar),
                                    tasks: isLast ? [StudyPlanTask(kind: .fullRevision), StudyPlanTask(kind: .papers)] : [])
            }
        } else {
            days = StudyPlanBuilder.plan(units: left, today: today, examDate: examDate, calendar: calendar)
        }
        let open = days.indices.filter { index in !days[index].tasks.contains { $0.kind == .fullRevision } }
        let slots = open.isEmpty ? Array(days.indices) : open
        for unit in known {
            guard let index = slots.min(by: { (days[$0].tasks.count, $0) < (days[$1].tasks.count, $1) }) else { break }
            let task = StudyPlanTask(kind: .revise, unit: unit.name)
            if !days[index].tasks.contains(task) { days[index].tasks.append(task) }
        }
        return days
    }

    /// The plan as a calendar file (.ics): one all-day event per study day.
    static func calendarFile(subject: String, days: [StudyPlanDay], examDate: Date, calendar: Calendar = .current, stamp: Date = Date()) -> String {
        func compact(_ date: Date) -> String { StudyDay.key(for: date, calendar: calendar).replacingOccurrences(of: "-", with: "") }
        func escaped(_ text: String) -> String {
            text.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: ";", with: "\\;")
                .replacingOccurrences(of: ",", with: "\\,").replacingOccurrences(of: "\n", with: "\\n")
        }
        /// Lines in a calendar file are at most 75 bytes; longer ones continue after a space.
        func folded(_ line: String) -> String {
            var result = "", width = 0
            for character in line {
                let bytes = String(character).utf8.count
                if width + bytes > 73 { result += "\r\n "; width = 1 }
                result.append(character)
                width += bytes
            }
            return result
        }
        let utc = DateFormatter()
        utc.locale = Locale(identifier: "en_US_POSIX")
        utc.timeZone = TimeZone(identifier: "UTC")
        utc.dateFormat = "yyyyMMdd'T'HHmmss'Z'"
        var lines = ["BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//Thambi//Study plan//EN", "CALSCALE:GREGORIAN"]
        func event(id: String, date: Date, title: String) {
            let next = calendar.date(byAdding: .day, value: 1, to: date) ?? date
            lines += ["BEGIN:VEVENT", "UID:\(id)@thambi.local", "DTSTAMP:\(utc.string(from: stamp))",
                      "DTSTART;VALUE=DATE:\(compact(date))", "DTEND;VALUE=DATE:\(compact(next))",
                      "SUMMARY:\(escaped(title))", "END:VEVENT"]
        }
        let slug = String(subject.lowercased().filter { $0.isASCII && ($0.isLetter || $0.isNumber) }.prefix(30))
        for day in days where !day.tasks.isEmpty {
            event(id: "plan-\(slug)-\(day.dayKey)", date: day.date, title: "\(subject): " + day.tasks.map(\.title).joined(separator: ", "))
        }
        event(id: "exam-\(slug)-\(StudyDay.key(for: examDate, calendar: calendar))", date: calendar.startOfDay(for: examDate), title: "\(subject) exam")
        lines.append("END:VCALENDAR")
        return lines.map(folded).joined(separator: "\r\n") + "\r\n"
    }
}
