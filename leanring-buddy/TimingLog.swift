//
//  TimingLog.swift
//  leanring-buddy
//
//  How long the student waits, as a rule (Core/Usage/TimingLog.cs on Windows): for each question
//  asked aloud, the milliseconds from letting go of the keys to each step on the way to the first
//  spoken word; for each start, the milliseconds to the icon and to the window. Numbers and the
//  kind of question only, never a word of it. TimingStore.swift keeps them, on this Mac only.
//
//  Every time counts from the same moment, so the steps may come in any order: the pictures can be
//  ready before the words are, and the voice can start while the rest of the answer is arriving.
//
//  Pure, so both apps are held to the same table of tests (Tests/fixtures/timings.json).
//

import Foundation

nonisolated enum TimingLog {

    /// The raw values are the names in the file, so they never change.
    nonisolated enum Kind: String, CaseIterable, Sendable {
        /// Push-to-talk: the clock starts when the keys are let go.
        case spoken
        /// Typed in the menu bar panel, also answered aloud: the clock starts when it is sent.
        case typed
    }

    nonisolated enum Step: String, CaseIterable, Sendable {
        /// The words are final.
        case transcript
        /// The pictures of the screen that go with the question are ready. Left out when none are taken.
        case pictures
        /// The question is handed over to be sent. Putting the request together counts to the next step.
        case sent
        /// The first words of the answer are here.
        case firstText
        /// The voice starts.
        case firstSound
    }

    nonisolated struct Question: Equatable, Sendable {
        /// Whole seconds since 1970.
        var at: Int
        var kind: Kind
        var milliseconds: [Step: Int]
    }

    nonisolated struct Start: Equatable, Sendable {
        var at: Int
        var icon: Int?
        var window: Int?
    }

    /// How many questions, and how many starts, are kept.
    static let kept = 200
    /// Longer than this nobody waited: the Mac slept, or the clock was changed.
    static let longestMilliseconds = 120_000

    // MARK: - One question

    /// Times the question that is on its way. Only the newest one counts.
    nonisolated struct Stopwatch: Sendable {
        private var question: Question?
        private var beganAt = 0.0

        /// The student is done asking. `clock` is in seconds and only ever goes forward.
        mutating func began(_ kind: Kind, at: Int, clock: Double) {
            question = Question(at: at, kind: kind, milliseconds: [:])
            beganAt = clock
        }

        /// A step is reached. Returns the finished question when the voice starts.
        mutating func reached(_ step: Step, clock: Double) -> Question? {
            guard var timed = question else { return nil }
            guard let milliseconds = TimingLog.milliseconds(from: beganAt, to: clock) else {
                question = nil
                return nil
            }
            switch step {
            case .transcript, .firstText:
                if timed.milliseconds[step] == nil { timed.milliseconds[step] = milliseconds }
            case .pictures:
                // Taken again when the first ones were too old: the ones that are sent count.
                timed.milliseconds[step] = milliseconds
            case .sent:
                // Asked a second time (with other pictures, or none): the student waits for that answer.
                timed.milliseconds[step] = milliseconds
                timed.milliseconds[.firstText] = nil
            case .firstSound:
                // A sound without an answer is Thambi saying something else.
                guard timed.milliseconds[.firstText] != nil else { return nil }
                timed.milliseconds[step] = milliseconds
                question = nil
                return timed
            }
            question = timed
            return nil
        }

        /// Stopped, or failed: there is no answer to wait for.
        mutating func forget() { question = nil }
    }

    /// Whole milliseconds between two moments in seconds, or nil when that can't have been a wait.
    static func milliseconds(from start: Double, to end: Double) -> Int? {
        let milliseconds = ((end - start) * 1000).rounded()
        return milliseconds >= 0 && milliseconds <= Double(longestMilliseconds) ? Int(milliseconds) : nil
    }

    // MARK: - What is kept

    nonisolated struct Records: Equatable, Sendable {
        /// Oldest first.
        var questions: [Question] = []
        var starts: [Start] = []

        mutating func add(_ question: Question) {
            questions = Array((questions + [question]).suffix(TimingLog.kept))
        }

        /// The icon and the window of one start come one after the other, and are one record.
        mutating func add(_ start: Start) {
            if let last = starts.last, last.at == start.at {
                starts[starts.count - 1] = Start(at: last.at, icon: start.icon ?? last.icon, window: start.window ?? last.window)
            } else {
                starts = Array((starts + [start]).suffix(TimingLog.kept))
            }
        }
    }

    // MARK: - What the page shows

    /// The middle value: one very slow answer does not change it, as it would an average.
    static func median(_ values: [Int]) -> Int? {
        guard !values.isEmpty else { return nil }
        let sorted = values.sorted()
        let middle = sorted.count / 2
        return sorted.count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2
    }

    nonisolated struct Line: Equatable, Sendable {
        var title: String
        var value: String
    }

    nonisolated struct Summary: Equatable, Sendable {
        /// "Typical wait: 2.4 s to the first word"
        var title: String
        /// What was counted, and from when.
        var detail: String
        /// Each step on the way, in the usual order.
        var steps: [Line]
        var starts: [Line]
    }

    static let emptyTitle = "Typical wait: not measured yet"
    static let emptyDetail = "Ask a question out loud. How long Thambi takes to answer is counted here, on this Mac only."

    /// Spoken questions when there are any, otherwise the typed ones: their clocks start at different moments.
    static func summary(_ records: Records) -> Summary {
        let kind: Kind = records.questions.contains { $0.kind == .spoken } ? .spoken : .typed
        let questions = records.questions.filter { $0.kind == kind }
        func line(_ title: String, _ values: [Int]) -> Line? { median(values).map { Line(title: title, value: seconds($0)) } }
        let starts = [line("Menu bar icon after starting", records.starts.compactMap(\.icon)),
                      line("Window after starting", records.starts.compactMap(\.window))].compactMap { $0 }
        guard let wait = median(questions.compactMap { $0.milliseconds[.firstSound] }) else {
            return Summary(title: emptyTitle, detail: emptyDetail, steps: [], starts: starts)
        }
        let count = questions.count
        let detail = kind == .spoken
            ? "From letting go of the keys. The middle of your last \(count) spoken question\(count == 1 ? "" : "s")."
            : "From sending the question. The middle of your last \(count) typed question\(count == 1 ? "" : "s") about the screen."
        return Summary(
            title: "Typical wait: \(seconds(wait)) to the first word", detail: detail,
            steps: Step.allCases.compactMap { step in line(title(step), questions.compactMap { $0.milliseconds[step] }) },
            starts: starts
        )
    }

    static func title(_ step: Step) -> String {
        switch step {
        case .transcript: return "Your words are understood"
        case .pictures: return "The screen pictures are ready"
        case .sent: return "The question is sent"
        case .firstText: return "The answer starts to arrive"
        case .firstSound: return "Thambi starts to speak"
        }
    }

    /// "2.4 s", worked out in whole numbers so both apps round the same way.
    static func seconds(_ milliseconds: Int) -> String {
        let tenths = (milliseconds + 50) / 100
        return "\(tenths / 10).\(tenths % 10) s"
    }
}

// MARK: - The file
//
// {"questions":[{"at":1782630000,"kind":"spoken","transcript":812,"pictures":1010,"sent":1100,
//   "firstText":1900,"firstSound":2400}],"starts":[{"at":1782629000,"icon":600,"window":1200}]}
//
// What can't be right is left out when it is read; the rest is kept.

nonisolated extension TimingLog.Question: Codable {
    private struct Name: CodingKey {
        var stringValue: String
        var intValue: Int? { nil }
        init(stringValue: String) { self.stringValue = stringValue }
        init?(intValue: Int) { return nil }
    }

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: Name.self)
        at = try values.decode(Int.self, forKey: Name(stringValue: "at"))
        guard let kind = TimingLog.Kind(rawValue: try values.decode(String.self, forKey: Name(stringValue: "kind"))) else {
            throw DecodingError.dataCorrupted(.init(codingPath: values.codingPath, debugDescription: "unknown kind"))
        }
        self.kind = kind
        milliseconds = [:]
        for step in TimingLog.Step.allCases {
            let value = try? values.decode(Int.self, forKey: Name(stringValue: step.rawValue))
            if let value, (0...TimingLog.longestMilliseconds).contains(value) { milliseconds[step] = value }
        }
        guard milliseconds[.firstSound] != nil else {
            throw DecodingError.dataCorrupted(.init(codingPath: values.codingPath, debugDescription: "no wait"))
        }
    }

    func encode(to encoder: Encoder) throws {
        var values = encoder.container(keyedBy: Name.self)
        try values.encode(at, forKey: Name(stringValue: "at"))
        try values.encode(kind.rawValue, forKey: Name(stringValue: "kind"))
        for (step, value) in milliseconds { try values.encode(value, forKey: Name(stringValue: step.rawValue)) }
    }
}

nonisolated extension TimingLog.Start: Codable {
    private enum CodingKeys: String, CodingKey { case at, icon, window }

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        func time(_ key: CodingKeys) -> Int? {
            guard let value = try? values.decode(Int.self, forKey: key), (0...TimingLog.longestMilliseconds).contains(value) else { return nil }
            return value
        }
        self.init(at: try values.decode(Int.self, forKey: .at), icon: time(.icon), window: time(.window))
        guard icon != nil || window != nil else {
            throw DecodingError.dataCorrupted(.init(codingPath: values.codingPath, debugDescription: "no times"))
        }
    }
}

nonisolated extension TimingLog.Records: Codable {
    private enum CodingKeys: String, CodingKey { case questions, starts }

    /// One damaged entry costs that entry, not the list.
    private struct Entry<Value: Decodable>: Decodable {
        let value: Value?
        init(from decoder: Decoder) throws { value = try? Value(from: decoder) }
    }

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        func list<Value: Decodable>(_ type: Value.Type, _ key: CodingKeys) -> [Value] {
            let entries = (try? values.decode([Entry<Value>].self, forKey: key)) ?? []
            return Array(entries.compactMap(\.value).suffix(TimingLog.kept))
        }
        self.init(questions: list(TimingLog.Question.self, .questions), starts: list(TimingLog.Start.self, .starts))
    }

    func encode(to encoder: Encoder) throws {
        var values = encoder.container(keyedBy: CodingKeys.self)
        try values.encode(questions, forKey: .questions)
        try values.encode(starts, forKey: .starts)
    }
}
