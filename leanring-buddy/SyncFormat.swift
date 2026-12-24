//
//  SyncFormat.swift
//  leanring-buddy
//
//  How everything that goes between this computer and the phone is written: docs/SYNC-FORMAT.md
//  as code. The same rules are in SyncFormat.cs (Windows) and sync_format.dart (phone), and all
//  three are tested against the files in Tests/fixtures/sync.
//
//  • One type per kind. `encode()` always gives the same text for the same content, so a hash of
//    the text tells whether something changed. `decode` is nil when the text does not fit.
//  • What is decoded was written by another device: types, lengths and ranges are checked, fields
//    from a later version are ignored, and an item that does not fit is left alone, never shown
//    as an error.
//  • Times are whole milliseconds and lengths are counted in UTF-16 units, because that is what
//    JavaScript, C# and Dart count in, and every side must agree on what fits.
//
//  Pure Foundation, no files, no network, so it can be unit-tested on its own.
//

import CryptoKit
import Foundation

// MARK: - Kinds and limits

nonisolated enum SyncKind: String, CaseIterable, Sendable {
    // In the order they are sent: small and urgent first, long notes last.
    case exam, plan, tick, card, day, document
    case scanPage = "scan_page"
    case readingPlace = "reading_pos"
}

nonisolated enum SyncLimits {
    /// One body, as UTF-8.
    static let bodyBytes = 256 * 1024
    /// Plans get less on the server, so likely questions are left out until a plan fits.
    static let planBytes = 128 * 1024
    static let itemsPerPush = 200
    static let bytesPerPush = 1_200_000
}

// MARK: - Times and days

nonisolated enum SyncTime {
    /// The years 1 to 9999, which every side can hold.
    static let earliest: Int64 = -62_135_596_800_000
    static let latest: Int64 = 253_402_300_799_999
    private static let day: Int64 = 86_400_000

    /// "2026-12-24T10:04:31.123Z": UTC, exactly three decimals.
    static func text(_ milliseconds: Int64) -> String {
        let time = min(latest, max(earliest, milliseconds))
        let days = SyncDate.floorDivided(time, by: day)
        let rest = Int(time - days * day)
        let date = SyncDate.parts(ofDay: days)
        return String(format: "%04d-%02d-%02dT%02d:%02d:%02d.%03dZ", date.year, date.month, date.day,
                      rest / 3_600_000, rest / 60_000 % 60, rest / 1000 % 60, rest % 1000)
    }

    /// Reads what any device writes: no decimals or many (cut to the millisecond), "Z" or an offset
    /// such as "+05:30". Nil for anything else, and for days that do not exist.
    static func milliseconds(_ text: String) -> Int64? {
        let bytes = Array(text.utf8)
        guard bytes.count >= 20, bytes.count <= 40, bytes[10] == UInt8(ascii: "T"), bytes[13] == UInt8(ascii: ":"), bytes[16] == UInt8(ascii: ":"),
              let days = SyncDate.dayNumber(bytes[0..<10]),
              let hour = digits(bytes[11..<13]), hour <= 23, let minute = digits(bytes[14..<16]), minute <= 59,
              let second = digits(bytes[17..<19]), second <= 59 else { return nil }
        var index = 19
        var fraction = 0
        if bytes[index] == UInt8(ascii: ".") {
            let start = index + 1
            index = start
            while index < bytes.count, isDigit(bytes[index]) { index += 1 }
            guard index > start, let first = digits((bytes[start..<index] + Array("00".utf8)).prefix(3)) else { return nil }
            fraction = first
        }
        var offset = 0
        let zone = bytes[index...]
        if zone.count == 6, let sign = zone.first, sign == UInt8(ascii: "+") || sign == UInt8(ascii: "-"), zone[index + 3] == UInt8(ascii: ":"),
           let hours = digits(zone[(index + 1)..<(index + 3)]), hours <= 23, let minutes = digits(zone[(index + 4)..<(index + 6)]), minutes <= 59 {
            offset = (hours * 60 + minutes) * (sign == UInt8(ascii: "+") ? 1 : -1)
        } else if !zone.elementsEqual([UInt8(ascii: "Z")]) {
            return nil
        }
        let time = days * day + Int64(((hour * 60 + minute - offset) * 60 + second) * 1000 + fraction)
        return time >= earliest && time <= latest ? time : nil
    }

    /// To the nearest millisecond: a date read back from a file can be a hair below it.
    static func milliseconds(_ date: Date) -> Int64 {
        let time = (date.timeIntervalSince1970 * 1000).rounded()
        return Int64(min(Double(latest), max(Double(earliest), time)))
    }

    static func date(_ milliseconds: Int64) -> Date { Date(timeIntervalSince1970: Double(milliseconds) / 1000) }

    private static func isDigit(_ byte: UInt8) -> Bool { byte >= 48 && byte <= 57 }

    fileprivate static func digits(_ bytes: some Sequence<UInt8>) -> Int? {
        var value = 0
        for byte in bytes {
            guard isDigit(byte) else { return nil }
            value = value * 10 + Int(byte - 48)
        }
        return value
    }
}

/// Calendar days as text, "2026-12-24", with no time zone: the day where the student was.
nonisolated enum SyncDate {
    /// A day that exists, from 2000 to 2100 like the exam dates on the phone and the server.
    static func isReal(_ text: String) -> Bool { number(of: text) != nil }

    /// Days since 1 January 1970, so two days in a row differ by one.
    static func number(of text: String) -> Int? {
        let bytes = Array(text.utf8)
        guard let year = SyncTime.digits(bytes.prefix(4)), year >= 2000, year <= 2100 else { return nil }
        return dayNumber(bytes[...]).map(Int.init)
    }

    fileprivate static func dayNumber(_ bytes: ArraySlice<UInt8>) -> Int64? {
        let start = bytes.startIndex
        guard bytes.count == 10, bytes[start + 4] == UInt8(ascii: "-"), bytes[start + 7] == UInt8(ascii: "-"),
              let year = SyncTime.digits(bytes[start..<(start + 4)]), year >= 1,
              let month = SyncTime.digits(bytes[(start + 5)..<(start + 7)]), (1...12).contains(month),
              let day = SyncTime.digits(bytes[(start + 8)..<(start + 10)]), day >= 1 else { return nil }
        // Counted in years that begin in March, so a leap day is the last day of its year.
        let shifted = Int64(month <= 2 ? year - 1 : year)
        let era = floorDivided(shifted, by: 400)
        let yearOfEra = shifted - era * 400
        let dayOfYear = Int64((153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1)
        let number = era * 146_097 + yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear - 719_468
        // 30 February would have become 2 March.
        let back = parts(ofDay: number)
        return back.month == month && back.day == day ? number : nil
    }

    fileprivate static func parts(ofDay number: Int64) -> (year: Int, month: Int, day: Int) {
        let shifted = number + 719_468
        let era = floorDivided(shifted, by: 146_097)
        let dayOfEra = shifted - era * 146_097
        let yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36_524 - dayOfEra / 146_096) / 365
        let dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100)
        let part = (5 * dayOfYear + 2) / 153
        let month = part < 10 ? part + 3 : part - 9
        return (Int(yearOfEra + era * 400 + (month <= 2 ? 1 : 0)), Int(month), Int(dayOfYear - (153 * part + 2) / 5 + 1))
    }

    fileprivate static func floorDivided(_ value: Int64, by divisor: Int64) -> Int64 {
        let quotient = value / divisor
        return value % divisor < 0 ? quotient - 1 : quotient
    }
}

// MARK: - Ids

nonisolated enum SyncID {
    static func isValid(_ id: String) -> Bool {
        (1...64).contains(id.utf8.count) && id.utf8.allSatisfy { isLetterOrDigit($0) || $0 == UInt8(ascii: "_") || $0 == UInt8(ascii: "-") }
    }

    /// A UUID in lower case, the way ids are written. The same UUID in capitals would be another item.
    static func isUUID(_ id: String) -> Bool { id.utf8.count == 36 && UUID(uuidString: id).map(text) == id }

    static func text(_ id: UUID) -> String { id.uuidString.lowercased() }
    static func new() -> String { text(UUID()) }

    static func exam(ofPlan plan: String) -> String { "plan-" + plan }
    static func tick(plan: String, task: String) -> String { "t-" + SyncText.hash("\(plan)|\(task)") }
    static func day(_ day: String, device: String) -> String { "d-\(day.replacingOccurrences(of: "-", with: ""))-\(device)" }
    static func page(_ page: Int, ofScan scan: String) -> String { scan + (page < 10 ? "-0\(page)" : "-\(page)") }

    /// 8 letters and digits made once on each device. They name nothing.
    static func newDevice() -> String {
        String((0..<8).map { _ in "abcdefghijklmnopqrstuvwxyz0123456789".randomElement()! })
    }

    static func isDevice(_ text: String) -> Bool {
        text.utf8.count == 8 && text.utf8.allSatisfy { ($0 >= 48 && $0 <= 57) || ($0 >= 97 && $0 <= 122) }
    }

    fileprivate static func isLetterOrDigit(_ byte: UInt8) -> Bool {
        (byte >= 48 && byte <= 57) || (byte >= 65 && byte <= 90) || (byte >= 97 && byte <= 122)
    }
}

// MARK: - Writing and reading the text

nonisolated enum SyncText {
    /// Text in quotes, the way JavaScript writes it: only what must be escaped is escaped, so the
    /// same words give the same bytes on every device.
    static func quoted(_ text: String) -> String {
        var bytes: [UInt8] = [UInt8(ascii: "\"")]
        bytes.reserveCapacity(text.utf8.count + 2)
        for byte in text.utf8 {
            if let short = shortEscape(byte) {
                bytes.append(UInt8(ascii: "\\"))
                bytes.append(short)
            } else if byte < 0x20 {
                bytes.append(contentsOf: Array("\\u00".utf8))
                bytes.append(hexDigits[Int(byte >> 4)])
                bytes.append(hexDigits[Int(byte & 15)])
            } else {
                bytes.append(byte)
            }
        }
        bytes.append(UInt8(ascii: "\""))
        return String(decoding: bytes, as: UTF8.self)
    }

    /// How many bytes `quoted` gives, without making the text.
    static func quotedBytes(_ text: String) -> Int {
        text.utf8.reduce(2) { $0 + (shortEscape($1) != nil ? 2 : $1 < 0x20 ? 6 : 1) }
    }

    /// At most six decimals, no exponent and no zeros at the end: "3.7145", "0", "14.808101".
    static func number(_ value: Double) -> String {
        guard value.isFinite, abs(value) < 1e12 else { return "0" }
        let millionths = Int64((abs(value) * 1_000_000).rounded())
        let rest = Int(millionths % 1_000_000)
        var text = String(millionths / 1_000_000)
        if rest > 0 {
            var decimals = String(String(rest + 1_000_000).dropFirst())
            while decimals.hasSuffix("0") { decimals.removeLast() }
            text += "." + decimals
        }
        return value < 0 && millionths > 0 ? "-" + text : text
    }

    /// The first 40 hex characters of SHA-256 of the text in UTF-8.
    static func hash(_ text: String) -> String {
        var hex: [UInt8] = []
        for byte in SHA256.hash(data: Data(text.utf8)).prefix(20) {
            hex.append(hexDigits[Int(byte >> 4)])
            hex.append(hexDigits[Int(byte & 15)])
        }
        return String(decoding: hex, as: UTF8.self)
    }

    /// The first `limit` UTF-16 units, never half of an emoji.
    static func cut(_ text: String, to limit: Int) -> String {
        let units = text.utf16
        guard units.count > limit else { return text }
        var kept = Array(units.prefix(limit))
        if let last = kept.last, UTF16.isLeadSurrogate(last) { kept.removeLast() }
        return String(decoding: kept, as: UTF16.self)
    }

    static func isBlank(_ text: String) -> Bool { text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

    /// Any JSON value with its names in alphabetical order, for fields this version only passes on.
    static func canonical(_ value: Any) -> String {
        if let text = value as? String { return quoted(text) }
        if let list = value as? [Any] { return "[" + list.map(canonical).joined(separator: ",") + "]" }
        if let object = value as? [String: Any] {
            return "{" + object.keys.sorted().map { quoted($0) + ":" + canonical(object[$0]!) }.joined(separator: ",") + "}"
        }
        if let flag = SyncFields.flag(value) { return flag ? "true" : "false" }
        if let number = SyncFields.number(value) { return SyncText.number(number) }
        return "null"
    }

    private static let hexDigits = Array("0123456789abcdef".utf8)

    private static func shortEscape(_ byte: UInt8) -> UInt8? {
        switch byte {
        case 0x22, 0x5C: return byte
        case 0x08: return UInt8(ascii: "b")
        case 0x09: return UInt8(ascii: "t")
        case 0x0A: return UInt8(ascii: "n")
        case 0x0C: return UInt8(ascii: "f")
        case 0x0D: return UInt8(ascii: "r")
        default: return nil
        }
    }
}

/// One JSON object, read strictly: a number is never taken for text, nor `true` for 1.
nonisolated struct SyncFields {
    let values: [String: Any]

    init?(_ value: Any?) {
        guard let values = value as? [String: Any] else { return nil }
        self.values = values
    }

    init?(text: String) {
        self.init(try? JSONSerialization.jsonObject(with: Data(text.utf8)))
    }

    /// An item of the only version there is. A later one may mean something else by the same names.
    init?(item text: String) {
        self.init(text: text)
        guard whole("v", 1...1) != nil else { return nil }
    }

    /// True when the field is not there, or is `null`.
    func isMissing(_ name: String) -> Bool { values[name] == nil || values[name] is NSNull }

    func text(_ name: String, _ lengths: ClosedRange<Int>) -> String? { Self.text(values[name], lengths) }
    func number(_ name: String, _ range: ClosedRange<Double>) -> Double? { Self.number(values[name]).flatMap { range.contains($0) ? $0 : nil } }
    func whole(_ name: String, _ range: ClosedRange<Int>) -> Int? { Self.whole(values[name], range) }
    func flag(_ name: String) -> Bool? { Self.flag(values[name]) }
    func time(_ name: String) -> Int64? { (values[name] as? String).flatMap(SyncTime.milliseconds) }
    func list(_ name: String, atMost limit: Int) -> [Any]? { (values[name] as? [Any]).flatMap { $0.count <= limit ? $0 : nil } }

    /// A field that may be missing: nil inside when it is (or is blank), nil outside when it does not fit.
    func optionalText(_ name: String, atMost limit: Int) -> String?? {
        isMissing(name) ? .some(nil) : text(name, 0...limit).map { text -> String? in SyncText.isBlank(text) ? nil : text }
    }
    func optionalWhole(_ name: String, _ range: ClosedRange<Int>) -> Int?? { isMissing(name) ? .some(nil) : whole(name, range).map { .some($0) } }
    func optionalTime(_ name: String) -> Int64?? { isMissing(name) ? .some(nil) : time(name).map { .some($0) } }

    static func text(_ value: Any?, _ lengths: ClosedRange<Int>) -> String? {
        guard let text = value as? String, lengths.contains(text.utf16.count) else { return nil }
        // Text that has to be there must say something.
        return lengths.lowerBound > 0 && SyncText.isBlank(text) ? nil : text
    }

    static func number(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() else { return nil }
        return number.doubleValue
    }

    static func whole(_ value: Any?, _ range: ClosedRange<Int>) -> Int? {
        guard let number = number(value), number.rounded() == number, number >= Double(range.lowerBound), number <= Double(range.upperBound) else { return nil }
        return Int(number)
    }

    static func flag(_ value: Any?) -> Bool? {
        guard let number = value as? NSNumber, CFGetTypeID(number) == CFBooleanGetTypeID() else { return nil }
        return number.boolValue
    }
}

// MARK: - Cards

/// One flashcard with its schedule.
nonisolated struct SyncCard: Equatable, Sendable {
    static let frontLengths = 1...2000, backLengths = 1...4000
    static let subjectLength = 80, sourceLength = 160

    var id: String
    var front: String
    var back: String
    var subject: String
    var source: String?
    var origin: StudyCard.Origin
    var created: Int64
    var state: StudyCard.State
    var stability: Double
    var difficulty: Double
    var due: Int64
    var lastReview: Int64?
    var reviews: Int
    var lapses: Int

    func encode() -> String { "{\(words),\(schedule)}" }

    /// Two halves, what the card says and where it is in the schedule: when only the second half
    /// is new the card was reviewed, not edited.
    var hash: String { String(SyncText.hash(words).prefix(20)) + String(SyncText.hash(schedule).prefix(20)) }

    /// An empty card, or one that is too long, stays on the device it is on: a shortened card would
    /// come back and overwrite the whole one. The other fields always fit once `init(_:)` made them.
    var fits: Bool { SyncFields.text(front, Self.frontLengths) != nil && SyncFields.text(back, Self.backLengths) != nil }

    private var words: String {
        "\"v\":1,\"front\":\(SyncText.quoted(front)),\"back\":\(SyncText.quoted(back)),\"subject\":\(SyncText.quoted(subject))"
            + (source.map { ",\"source\":\(SyncText.quoted($0))" } ?? "")
            + ",\"origin\":\"\(origin.rawValue)\",\"created\":\"\(SyncTime.text(created))\""
    }

    private var schedule: String {
        "\"state\":\"\(state.rawValue)\",\"stability\":\(SyncText.number(stability)),\"difficulty\":\(SyncText.number(difficulty)),\"due\":\"\(SyncTime.text(due))\""
            + (lastReview.map { ",\"last_review\":\"\(SyncTime.text($0))\"" } ?? "")
            + ",\"reviews\":\(reviews),\"lapses\":\(lapses)"
    }

    static func decode(id: String, body: String) -> SyncCard? {
        guard SyncID.isUUID(id), let fields = SyncFields(item: body),
              let front = fields.text("front", frontLengths), let back = fields.text("back", backLengths), let subject = fields.text("subject", 0...subjectLength),
              let source = fields.optionalText("source", atMost: sourceLength),
              let origin = fields.text("origin", 1...20).flatMap(StudyCard.Origin.init(rawValue:)), let created = fields.time("created"),
              let state = fields.text("state", 1...20).flatMap(StudyCard.State.init(rawValue:)),
              let stability = fields.number("stability", 0...40_000), let difficulty = fields.number("difficulty", 0...10),
              let due = fields.time("due"), let lastReview = fields.optionalTime("last_review"),
              let reviews = fields.whole("reviews", 0...100_000), let lapses = fields.whole("lapses", 0...100_000) else { return nil }
        return SyncCard(id: id, front: front, back: back, subject: subject, source: source, origin: origin, created: created, state: state,
                        stability: stability, difficulty: difficulty, due: due, lastReview: lastReview, reviews: reviews, lapses: lapses)
    }
}

nonisolated extension SyncCard {
    init(_ card: StudyCard) {
        self.init(id: SyncID.text(card.id), front: card.front, back: card.back, subject: SyncText.cut(card.subject, to: Self.subjectLength),
                  source: Self.source(of: card), origin: card.origin, created: SyncTime.milliseconds(card.createdAt), state: card.state,
                  stability: min(40_000, max(0, card.stability)), difficulty: min(10, max(0, card.difficulty)),
                  due: SyncTime.milliseconds(card.due), lastReview: card.lastReview.map(SyncTime.milliseconds),
                  reviews: min(100_000, max(0, card.reviewCount)), lapses: min(100_000, max(0, card.lapseCount)))
    }

    /// The card for this computer's own store. What the phone does not know stays as it was: the
    /// material and the page behind "Show page", and a subject or source too long to be sent whole.
    func studyCard(replacing existing: StudyCard?) -> StudyCard? {
        guard let uuid = UUID(uuidString: id) else { return nil }
        var card = existing ?? StudyCard(id: uuid, front: front, back: back, subject: subject, sourceLabel: source, origin: origin, createdAt: SyncTime.date(created))
        card.id = uuid
        card.front = front
        card.back = back
        if SyncText.cut(card.subject, to: Self.subjectLength) != subject { card.subject = subject }
        if Self.source(of: card) != source {
            card.sourceLabel = source
            card.materialID = nil
            card.page = nil
        }
        card.origin = origin
        if SyncTime.milliseconds(card.createdAt) != created { card.createdAt = SyncTime.date(created) }
        card.state = state
        card.stability = stability
        card.difficulty = difficulty
        card.due = SyncTime.date(due)
        card.lastReview = lastReview.map(SyncTime.date)
        card.reviewCount = reviews
        card.lapseCount = lapses
        return card
    }

    private static func source(of card: StudyCard) -> String? {
        card.sourceLabel.flatMap { SyncText.isBlank($0) ? nil : SyncText.cut($0, to: sourceLength) }
    }
}

// MARK: - Exam plans and ticks

/// One exam plan, for the phone to follow. Only a computer writes it.
nonisolated struct SyncPlan: Equatable, Sendable {
    struct Day: Equatable, Sendable {
        var day: String
        var tasks: [StudyPlanTask]
    }

    static let unitsKept = 20, daysKept = 400, tasksKept = 12, questionsKept = 60
    static let subjectLength = 80, unitLength = 80, questionLength = 900, topicLength = 80
    static let yearsKept = 40, yearLength = 20

    var id: String
    var subject: String
    var examDate: String
    var units: [String]
    var days: [Day]
    var questions: [RepeatedQuestion]

    func encode() -> String {
        var text = "{\"v\":1,\"subject\":\(SyncText.quoted(subject)),\"exam_date\":\(SyncText.quoted(examDate))"
        text += ",\"units\":[\(units.map(SyncText.quoted).joined(separator: ","))]"
        text += ",\"days\":[\(days.map(Self.encode).joined(separator: ","))]"
        if !questions.isEmpty { text += ",\"questions\":[\(questions.map(Self.encode).joined(separator: ","))]" }
        return text + "}"
    }

    private static func encode(_ day: Day) -> String {
        let tasks = day.tasks.map { task in
            "{\"kind\":\"\(task.kind.rawValue)\"" + (task.unit.map { ",\"unit\":\(SyncText.quoted($0))" } ?? "") + "}"
        }
        return "{\"day\":\(SyncText.quoted(day.day)),\"tasks\":[\(tasks.joined(separator: ","))]}"
    }

    private static func encode(_ question: RepeatedQuestion) -> String {
        "{\"text\":\(SyncText.quoted(question.text)),\"asked\":\(question.askedCount),\"years\":[\(question.years.map(SyncText.quoted).joined(separator: ","))]"
            + (question.marks.map { ",\"marks\":\($0)" } ?? "")
            + (question.unit.map { ",\"unit\":\(SyncText.quoted($0))" } ?? "")
            + (question.topic.map { ",\"topic\":\(SyncText.quoted($0))" } ?? "") + "}"
    }

    static func decode(id: String, body: String) -> SyncPlan? {
        guard SyncID.isUUID(id), let fields = SyncFields(item: body), let subject = fields.text("subject", 1...subjectLength),
              let examDate = fields.text("exam_date", 10...10), SyncDate.isReal(examDate),
              let units = fields.list("units", atMost: unitsKept).flatMap({ all($0) { SyncFields.text($0, 1...unitLength) } }),
              let days = fields.list("days", atMost: daysKept).flatMap({ all($0, decodeDay) }) else { return nil }
        var questions: [RepeatedQuestion] = []
        if !fields.isMissing("questions") {
            guard let read = fields.list("questions", atMost: questionsKept).flatMap({ all($0, decodeQuestion) }) else { return nil }
            questions = read
        }
        return SyncPlan(id: id, subject: subject, examDate: examDate, units: units, days: days, questions: questions)
    }

    private static func decodeDay(_ value: Any) -> Day? {
        guard let fields = SyncFields(value), let day = fields.text("day", 10...10), SyncDate.isReal(day),
              let tasks = fields.list("tasks", atMost: tasksKept).flatMap({ all($0, decodeTask) }) else { return nil }
        return Day(day: day, tasks: tasks)
    }

    private static func decodeTask(_ value: Any) -> StudyPlanTask? {
        guard let fields = SyncFields(value), let kind = fields.text("kind", 1...20).flatMap(StudyPlanTask.Kind.init(rawValue:)),
              let unit = fields.optionalText("unit", atMost: unitLength) else { return nil }
        return StudyPlanTask(kind: kind, unit: unit)
    }

    private static func decodeQuestion(_ value: Any) -> RepeatedQuestion? {
        guard let fields = SyncFields(value), let text = fields.text("text", 1...questionLength), let asked = fields.whole("asked", 0...100_000),
              let years = fields.list("years", atMost: yearsKept).flatMap({ all($0) { SyncFields.text($0, 1...yearLength) } }),
              let marks = fields.optionalWhole("marks", 0...1000), let unit = fields.optionalText("unit", atMost: unitLength),
              let topic = fields.optionalText("topic", atMost: topicLength) else { return nil }
        return RepeatedQuestion(text: text, askedCount: asked, years: years, marks: marks, unit: unit, topic: topic)
    }

    /// Every element read, or nil when one does not fit.
    private static func all<Value>(_ list: [Any], _ read: (Any) -> Value?) -> [Value]? {
        let values = list.compactMap(read)
        return values.count == list.count ? values : nil
    }
}

nonisolated extension SyncPlan {
    /// A plan of this computer, cut to what fits: only names are shortened, never the plan itself
    /// refused. Nil without a subject or a real exam date.
    init?(id: UUID, subject: String, examDate: String, units: [String], days: [(day: String, tasks: [StudyPlanTask])], questions: [RepeatedQuestion]) {
        guard let subject = Self.name(subject, Self.subjectLength), SyncDate.isReal(examDate) else { return nil }
        self.init(id: SyncID.text(id), subject: subject, examDate: examDate,
                  units: Array(units.compactMap { Self.name($0, Self.unitLength) }.prefix(Self.unitsKept)),
                  days: days.filter { SyncDate.isReal($0.day) }.prefix(Self.daysKept).map { day in
                      Day(day: day.day, tasks: day.tasks.prefix(Self.tasksKept).map { StudyPlanTask(kind: $0.kind, unit: $0.unit.flatMap { Self.name($0, Self.unitLength) }) })
                  },
                  questions: Array(questions.compactMap(Self.shortened).prefix(Self.questionsKept)))
        // A Tamil or Hindi letter is three bytes, so a long plan can be too large although every part
        // fits. Likely questions go before days do, the last ones first.
        var over = encode().utf8.count - SyncLimits.planBytes
        while over > 0, let last = self.questions.popLast() { over -= Self.encode(last).utf8.count + 1 }
        while over > 0, let last = self.days.popLast() { over -= Self.encode(last).utf8.count + 1 }
    }

    /// A name as it is sent; nil when there is none.
    static func name(_ text: String, _ limit: Int) -> String? { SyncText.isBlank(text) ? nil : SyncText.cut(text, to: limit) }

    private static func shortened(_ question: RepeatedQuestion) -> RepeatedQuestion? {
        guard let text = name(question.text, questionLength) else { return nil }
        return RepeatedQuestion(text: text, askedCount: min(100_000, max(0, question.askedCount)),
                                years: Array(question.years.compactMap { name($0, yearLength) }.prefix(yearsKept)),
                                marks: question.marks.flatMap { (0...1000).contains($0) ? $0 : nil },
                                unit: question.unit.flatMap { name($0, unitLength) }, topic: question.topic.flatMap { name($0, topicLength) })
    }
}

/// One task of a plan ticked, or a tick taken back.
nonisolated struct SyncTick: Equatable, Sendable {
    var plan: String
    /// "<day>|<kind>|<unit>", as `StudyPlanTask.id(on:)` writes it.
    var task: String
    var done: Bool

    var id: String { SyncID.tick(plan: plan, task: task) }

    func encode() -> String { "{\"v\":1,\"plan\":\(SyncText.quoted(plan)),\"task\":\(SyncText.quoted(task)),\"done\":\(done)}" }

    static func decode(id: String, body: String) -> SyncTick? {
        guard let fields = SyncFields(item: body), let plan = fields.text("plan", 36...36), SyncID.isUUID(plan),
              let task = fields.text("task", 1...200), self.task(task) == task, let done = fields.flag("done"),
              id == SyncID.tick(plan: plan, task: task) else { return nil }
        return SyncTick(plan: plan, task: task, done: done)
    }

    /// A task's text with its unit's name as it is sent (`SyncPlan` shortens long ones). Nil when it
    /// is not a task: no real day, or a kind that does not exist. A unit may have a "|" in it.
    static func task(_ text: String) -> String? {
        let parts = text.split(separator: "|", maxSplits: 2, omittingEmptySubsequences: false).map(String.init)
        guard parts.count == 3, SyncDate.isReal(parts[0]), StudyPlanTask.Kind(rawValue: parts[1]) != nil else { return nil }
        return "\(parts[0])|\(parts[1])|\(SyncPlan.name(parts[2], SyncPlan.unitLength) ?? "")"
    }
}

// MARK: - Study days

/// Reviews and focus minutes of one day on one device. A device writes only its own rows.
nonisolated struct SyncDay: Equatable, Sendable {
    var day: String
    var device: String
    var reviews: Int
    var minutes: Int

    var id: String { SyncID.day(day, device: device) }
    /// A row of zeros is not a study day.
    var isActive: Bool { reviews > 0 || minutes > 0 }

    func encode() -> String { "{\"v\":1,\"day\":\(SyncText.quoted(day)),\"device\":\(SyncText.quoted(device)),\"reviews\":\(reviews),\"minutes\":\(minutes)}" }

    static func decode(id: String, body: String) -> SyncDay? {
        guard let fields = SyncFields(item: body), let day = fields.text("day", 10...10), SyncDate.isReal(day),
              let device = fields.text("device", 8...8), SyncID.isDevice(device),
              let reviews = fields.whole("reviews", 0...100_000), let minutes = fields.whole("minutes", 0...1440) else { return nil }
        let row = SyncDay(day: day, device: device, reviews: reviews, minutes: minutes)
        return row.id == id ? row : nil
    }

    /// This computer's rows, from its counts by day. Older days than the last 400 stay here.
    static func own(device: String, reviews: [String: Int], minutes: [String: Int]) -> [SyncDay] {
        Set(reviews.keys).union(minutes.keys).filter(SyncDate.isReal).sorted().suffix(400).map { day in
            SyncDay(day: day, device: device, reviews: min(100_000, max(0, reviews[day] ?? 0)), minutes: min(1440, max(0, minutes[day] ?? 0)))
        }
        .filter(\.isActive)
    }

    struct Totals: Equatable, Sendable {
        var reviewsToday = 0
        var minutesToday = 0
        var streak = 0
        var longest = 0
    }

    /// The rows of every device added up. The streak counts back from today, or from yesterday
    /// while today has nothing yet.
    static func totals(_ rows: [SyncDay], today: String) -> Totals {
        var totals = Totals()
        for row in rows where row.day == today {
            totals.reviewsToday += row.reviews
            totals.minutesToday += row.minutes
        }
        let days = Set(rows.filter(\.isActive).compactMap { SyncDate.number(of: $0.day) })
        guard let now = SyncDate.number(of: today) else { return totals }
        var day = days.contains(now) ? now : now - 1
        while days.contains(day) {
            totals.streak += 1
            day -= 1
        }
        for first in days where !days.contains(first - 1) {
            var length = 1
            while days.contains(first + length) { length += 1 }
            totals.longest = max(totals.longest, length)
        }
        return totals
    }
}

// MARK: - Scanned pages

/// One photographed page on its way from the phone to the library.
nonisolated struct SyncScanPage: Equatable, Sendable {
    static let mostPages = 30

    var scan: String
    var page: Int
    var pages: Int
    var title: String
    var subject: String?
    var jpeg: Data

    var id: String { SyncID.page(page, ofScan: scan) }

    func encode() -> String {
        "{\"v\":1,\"scan\":\(SyncText.quoted(scan)),\"page\":\(page),\"pages\":\(pages),\"title\":\(SyncText.quoted(title))"
            + (subject.map { ",\"subject\":\(SyncText.quoted($0))" } ?? "")
            + ",\"type\":\"image/jpeg\",\"data\":\"\(jpeg.base64EncodedString())\"}"
    }

    static func decode(id: String, body: String) -> SyncScanPage? {
        guard let fields = SyncFields(item: body), let scan = fields.text("scan", 32...32), scan.utf8.allSatisfy({ ($0 >= 48 && $0 <= 57) || ($0 >= 97 && $0 <= 102) }),
              let pages = fields.whole("pages", 1...mostPages), let page = fields.whole("page", 1...pages),
              let title = fields.text("title", 1...80), let subject = fields.optionalText("subject", atMost: 80),
              fields.text("type", 1...20) == "image/jpeg", let data = fields.text("data", 4...SyncLimits.bodyBytes),
              let jpeg = Data(base64Encoded: data), jpeg.starts(with: [0xFF, 0xD8, 0xFF]) else { return nil }
        let read = SyncScanPage(scan: scan, page: page, pages: pages, title: title, subject: subject, jpeg: jpeg)
        return read.id == id ? read : nil
    }
}

// MARK: - Exams

/// The exam a plan is for. The computer writes only its subject and its date; whatever else the
/// phone or a later version put in (`topics`, and `others`: the time, the hall) is passed on as it is.
nonisolated struct SyncExam: Equatable, Sendable {
    /// One line of the syllabus, ticked off on the phone.
    struct Topic: Equatable, Sendable {
        var text: String
        var done: Bool
    }

    static let topicsKept = 60, topicLength = 120

    var id: String
    var subject: String
    var date: String
    var topics: [Topic] = []
    /// The other fields by name, each already written as JSON.
    var others: [String: String] = [:]

    /// The student added something on the phone: a time, a hall, a syllabus.
    var hasMore: Bool { !topics.isEmpty || !others.isEmpty }

    func encode() -> String {
        let topics = Self.kept(topics).map { "{\"text\":\(SyncText.quoted($0.text)),\"done\":\($0.done)}" }
        return "{\"subject\":\(SyncText.quoted(subject)),\"date\":\(SyncText.quoted(date))"
            + others.keys.sorted().map { ",\(SyncText.quoted($0)):\(others[$0]!)" }.joined()
            + (topics.isEmpty ? "" : ",\"topics\":[\(topics.joined(separator: ","))]") + "}"
    }

    static func decode(id: String, body: String) -> SyncExam? {
        guard SyncID.isValid(id), let fields = SyncFields(text: body), let subject = fields.text("subject", 1...80),
              let date = fields.text("date", 10...10), SyncDate.isReal(date) else { return nil }
        // A topic that does not fit is left out. It never costs the student the whole exam.
        let topics = (fields.values["topics"] as? [Any] ?? []).compactMap { value in
            SyncFields(value).flatMap { topic in (topic.values["text"] as? String).map { Topic(text: $0, done: topic.flag("done") ?? false) } }
        }
        let others = fields.values.filter { !["subject", "date", "topics"].contains($0.key) && !($0.value is NSNull) }
        return SyncExam(id: id, subject: subject, date: date, topics: kept(topics), others: others.mapValues(SyncText.canonical))
    }

    /// The first 60 topics with words in them, long ones cut.
    static func kept(_ topics: [Topic]) -> [Topic] {
        let written = topics.map { Topic(text: SyncText.cut($0.text.trimmingCharacters(in: .whitespacesAndNewlines), to: topicLength), done: $0.done) }
        return Array(written.filter { !$0.text.isEmpty }.prefix(topicsKept))
    }
}

nonisolated extension SyncExam {
    init(of plan: SyncPlan) { self.init(id: SyncID.exam(ofPlan: plan.id), subject: plan.subject, date: plan.examDate) }
}

// MARK: - Notes

/// A note on the computer is a Markdown file whose name is its title. On the phone the title is the
/// note's first heading.
nonisolated enum SyncNotes {
    /// The note as it is sent: with its title as a heading, unless it starts with a heading.
    static func document(title: String, file: String) -> String { heading(of: file) == nil ? "# \(title)\n\n\(file)" : file }

    /// The note as the computer keeps it. The heading is taken off only when `document` would put
    /// the very same text back, so nothing is lost on the way.
    static func file(title: String, document: String) -> String {
        let added = "# \(title)\n\n"
        guard document.utf8.starts(with: added.utf8) else { return document }
        let rest = String(decoding: document.utf8.dropFirst(added.utf8.count), as: UTF8.self)
        return heading(of: rest) == nil ? rest : document
    }

    /// The heading a note starts with: its first line that is not blank, when that is one.
    static func heading(of text: String) -> String? {
        // Byte by byte: Swift would take a space and an accent after it for one character.
        guard let line = firstLine(of: text)?.utf8 else { return nil }
        let marks = line.prefix { $0 == UInt8(ascii: "#") }.count
        let rest = line.dropFirst(marks)
        guard (1...6).contains(marks), rest.first == UInt8(ascii: " ") || rest.first == UInt8(ascii: "\t") else { return nil }
        let heading = String(decoding: rest, as: UTF8.self).trimmingCharacters(in: .whitespaces)
        return heading.isEmpty ? nil : heading
    }

    /// What to call a note that has no file yet: its heading, else its first words.
    static func title(of document: String) -> String {
        fileTitle(heading(of: document) ?? firstLine(of: document).map { String($0.drop { "#>-+* \t".contains($0) }) } ?? "")
    }

    /// A title as a file name every computer accepts, at most 60 long.
    static func fileTitle(_ text: String) -> String {
        var name = ""
        for scalar in text.unicodeScalars {
            switch scalar.value {
            case 0x2A, 0x60: continue                                              // the stars and ticks of **bold** and `code`
            case 0x202A...0x202E, 0x2066...0x2069, 0xFEFF: continue                // characters that turn the writing direction round
            case 0x20, 0x09, 0x0A, 0x0D, 0xA0: if !name.isEmpty, name.last != " " { name += " " }
            case 0x2F, 0x5C, 0x3A, 0x3F, 0x25, 0x7C, 0x22, 0x3C, 0x3E, 0...0x1F, 0x7F...0x9F: name += "-"
            default: name.unicodeScalars.append(scalar)
            }
        }
        // A name that starts with a dot is hidden, and Windows drops dots and spaces at the end.
        name = String(name.drop { $0 == "." || $0 == " " })
        name = SyncText.cut(name, to: 60)
        while let last = name.last, last == "." || last == " " { name.removeLast() }
        if name.isEmpty { return "Note" }
        let device = name.prefix { $0 != "." }.uppercased()
        let isDevice = ["CON", "PRN", "AUX", "NUL"].contains(device)
            || (device.utf8.count == 4 && (device.hasPrefix("COM") || device.hasPrefix("LPT")) && "0123456789".contains(device.suffix(1)))
        return isDevice ? "Note \(name)" : name
    }

    /// The first name nobody has: "Cells", "Cells 2", "Cells 3". Capitals do not make another name.
    static func freeTitle(_ title: String, taken: Set<String>) -> String {
        var name = title
        var number = 2
        while taken.contains(name.lowercased()) {
            name = "\(title) \(number)"
            number += 1
        }
        return name
    }

    /// The same note with "(copy)" after its heading, so the student can tell the two apart.
    static func copied(_ document: String) -> String {
        guard let line = firstLineRange(of: document) else { return document }
        let heading = document[line].trimmingCharacters(in: .whitespaces)
        return document[..<line.lowerBound] + heading + " (copy)" + document[line.upperBound...]
    }

    /// Two halves again: the whole note, and what is under its heading. When only the first half is
    /// new the note got another name. Notes with nothing under the heading are all alike: zeros.
    static func hash(_ document: String) -> String {
        let under = underHeading(document)
        return String(SyncText.hash(document).prefix(20)) + (under.isEmpty ? noText : String(SyncText.hash(under).prefix(20)))
    }

    static let noText = String(repeating: "0", count: 20)

    private static func underHeading(_ document: String) -> String {
        guard heading(of: document) != nil, let line = firstLineRange(of: document) else { return document }
        return document[line.upperBound...].trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private static func firstLine(of text: String) -> String? {
        firstLineRange(of: text).map { text[$0].trimmingCharacters(in: .whitespaces) }
    }

    /// The first line that is not blank, without its line break.
    private static func firstLineRange(of text: String) -> Range<String.Index>? {
        let bytes = text.utf8
        guard let first = bytes.firstIndex(where: { $0 != 0x20 && $0 != 0x09 && $0 != 0x0A && $0 != 0x0D }) else { return nil }
        let end = bytes[first...].firstIndex { $0 == 0x0A || $0 == 0x0D } ?? bytes.endIndex
        return first..<end
    }
}

// MARK: - Items on their way

/// One item as it travels: a kind, an id, when the student changed it, and its text.
nonisolated struct SyncItem: Equatable, Sendable {
    var kind: SyncKind
    var id: String
    var updatedAt: Int64
    /// The server's number for this change. 0 on the way out.
    var rev = 0
    /// Nil when it was deleted.
    var body: String?

    /// "card/3f2504e0-…": one name for an item across all kinds.
    var key: String { Self.key(kind, id) }

    static func key(_ kind: SyncKind, _ id: String) -> String { "\(kind.rawValue)/\(id)" }

    /// The two parts of a key. No kind and no id has a "/" in it.
    static func parts(ofKey key: String) -> (kind: SyncKind, id: String)? {
        let parts = key.split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard parts.count == 2, let kind = SyncKind(rawValue: parts[0]), SyncID.isValid(parts[1]) else { return nil }
        return (kind, parts[1])
    }

    /// The later change wins, whichever arrives first. At the very same millisecond the copy that is
    /// already there stays, unless this is the same change sent twice.
    func wins(over current: SyncItem) -> Bool {
        updatedAt > current.updatedAt || (updatedAt == current.updatedAt && body.map(Self.bytes) == current.body.map(Self.bytes))
    }

    /// Swift calls two spellings of one accented letter equal; the server compares bytes.
    private static func bytes(_ text: String) -> [UInt8] { Array(text.utf8) }

    /// The body of `POST /v1/sync`.
    static func push(_ items: [SyncItem], epoch: Int) -> String {
        "{\"epoch\":\(epoch),\"items\":[\(items.map(\.pushed).joined(separator: ","))]}"
    }

    var pushed: String {
        "{\"kind\":\"\(kind.rawValue)\",\"id\":\(SyncText.quoted(id)),\"updated_at\":\"\(SyncTime.text(updatedAt))\","
            + (body.map { "\"body\":\(SyncText.quoted($0))}" } ?? "\"deleted\":true}")
    }

    /// Nil for a kind this version does not know and for anything out of shape.
    static func decode(_ value: Any?) -> SyncItem? {
        guard let fields = SyncFields(value), let kind = fields.text("kind", 1...64).flatMap(SyncKind.init(rawValue:)),
              let id = fields.text("id", 1...64), SyncID.isValid(id), let updatedAt = fields.time("updated_at") else { return nil }
        let item = SyncItem(kind: kind, id: id, updatedAt: updatedAt, rev: fields.whole("rev", 0...Int(Int32.max)) ?? 0)
        if fields.flag("deleted") == true { return item }
        guard let body = fields.values["body"] as? String, body.utf8.count <= SyncLimits.bodyBytes else { return nil }
        return SyncItem(kind: kind, id: id, updatedAt: updatedAt, rev: item.rev, body: body)
    }
}

/// The answer to `GET /v1/sync?since=<rev>`: what changed after that number.
nonisolated struct SyncPullReply: Equatable, Sendable {
    var rev: Int
    var more: Bool
    /// 0 from a server that has no such number yet.
    var epoch: Int
    var usedBytes: Int?
    var limitBytes: Int?
    var items: [SyncItem]

    static func decode(_ text: String) -> SyncPullReply? {
        guard let fields = SyncFields(text: text), let rev = fields.whole("rev", 0...Int(Int32.max)), let list = fields.values["items"] as? [Any] else { return nil }
        return SyncPullReply(rev: rev, more: fields.flag("more") ?? false, epoch: fields.whole("epoch", 0...Int(Int32.max)) ?? 0,
                             usedBytes: fields.whole("used_bytes", 0...Int(Int32.max)), limitBytes: fields.whole("limit_bytes", 0...Int(Int32.max)),
                             items: list.compactMap(SyncItem.decode))
    }
}

/// What the server did with one item.
nonisolated struct SyncResult: Equatable, Sendable {
    enum Status: String, Sendable {
        case ok, stale, quota
        case tooLarge = "too_large"
        case invalid
    }

    var key: String
    var status: Status
    var rev = 0
    /// The server's own copy, when it has a later one.
    var current: SyncItem?

    static func decode(_ value: Any?) -> SyncResult? {
        guard let fields = SyncFields(value), let kind = fields.text("kind", 1...64).flatMap(SyncKind.init(rawValue:)),
              let id = fields.text("id", 1...64), let status = fields.text("status", 1...20).flatMap(Status.init(rawValue:)) else { return nil }
        return SyncResult(key: SyncItem.key(kind, id), status: status, rev: fields.whole("rev", 0...Int(Int32.max)) ?? 0, current: SyncItem.decode(fields.values["current"]))
    }
}

/// The answer to `POST /v1/sync`.
nonisolated struct SyncPushReply: Equatable, Sendable {
    var rev: Int
    var epoch: Int
    var results: [SyncResult]

    static func decode(_ text: String) -> SyncPushReply? {
        guard let fields = SyncFields(text: text), let rev = fields.whole("rev", 0...Int(Int32.max)), let list = fields.values["results"] as? [Any] else { return nil }
        return SyncPushReply(rev: rev, epoch: fields.whole("epoch", 0...Int(Int32.max)) ?? 0, results: list.compactMap(SyncResult.decode))
    }
}
