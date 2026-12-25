import Foundation

/// How long the student waits: the table both apps are held to, and the rules around it.
func checkTimings() {
    let table = jsonObject("Tests/fixtures/timings.json")

    func question(_ json: Any?) -> TimingLog.Question? {
        guard let json = json as? [String: Any] else { return nil }
        let milliseconds = TimingLog.Step.allCases.compactMap { step in (json[step.rawValue] as? Int).map { (step, $0) } }
        return TimingLog.Question(at: json["at"] as! Int, kind: TimingLog.Kind(rawValue: json["kind"] as! String)!, milliseconds: Dictionary(uniqueKeysWithValues: milliseconds))
    }

    let rows = table["questions"] as? [[String: Any]] ?? []
    check(rows.count >= 12, "the timing table is there")
    for row in rows {
        let name = row["name"] as! String
        var stopwatch = TimingLog.Stopwatch()
        var finished: [TimingLog.Question] = []
        for event in row["events"] as! [[Any]] {
            switch event[0] as! String {
            case "began": stopwatch.began(TimingLog.Kind(rawValue: event[1] as! String)!, at: event[2] as! Int, clock: event[3] as! Double)
            case "forget": stopwatch.forget()
            case let step: if let done = stopwatch.reached(TimingLog.Step(rawValue: step)!, clock: event[1] as! Double) { finished.append(done) }
            }
        }
        check(finished == (question(row["finished"]).map { [$0] } ?? []), "timing: \(name) (\(finished))")
        check(stopwatch.reached(.firstSound, clock: 200) == nil, "timing: \(name), and it is over")
    }
    for row in table["medians"] as! [[String: Any]] {
        check(TimingLog.median(row["values"] as! [Int]) == row["median"] as? Int, "median of \(row["values"]!)")
    }
    for row in table["seconds"] as! [[Any]] {
        check(TimingLog.seconds(row[0] as! Int) == row[1] as! String, "\(row[0]) ms is written \(row[1])")
    }

    let decoder = JSONDecoder()
    for row in table["files"] as! [[String: Any]] {
        let name = row["name"] as! String
        guard let records = try? decoder.decode(TimingLog.Records.self, from: Data((row["text"] as! String).utf8)) else {
            check(false, "timings file: \(name) can be read")
            continue
        }
        check(records.questions.count == row["questions"] as! Int && records.starts.count == row["starts"] as! Int, "timings file: \(name)")
        let summary = TimingLog.summary(records)
        check(summary.title == row["title"] as! String && summary.detail == row["detail"] as! String, "timings page: \(name) (\(summary.title) \(summary.detail))")
        check(summary.steps.map(\.value) == row["steps"] as! [String] && summary.starts.map(\.value) == row["startValues"] as! [String], "timings page: \(name), the steps \(summary.steps)")
        let copy = try? decoder.decode(TimingLog.Records.self, from: JSONEncoder().encode(records))
        check(copy == records, "timings file: \(name) is the same after saving")
    }
    for text in table["unreadable"] as! [String] {
        check((try? decoder.decode(TimingLog.Records.self, from: Data(text.utf8))) == nil, "no timings file: \(text)")
    }

    // The last 200, and one record for the icon and the window of one start.
    var records = TimingLog.Records()
    for at in 1...250 {
        records.add(TimingLog.Question(at: at, kind: .spoken, milliseconds: [.firstSound: at]))
        records.add(TimingLog.Start(at: at, icon: 5, window: nil))
        records.add(TimingLog.Start(at: at, icon: nil, window: 9))
    }
    check(records.questions.count == 200 && records.questions.first?.at == 51 && records.questions.last?.at == 250, "the last 200 questions are kept")
    check(records.starts.count == 200 && records.starts.last == TimingLog.Start(at: 250, icon: 5, window: 9), "the last 200 starts, icon and window together")

    // Nothing but numbers and the kind of question reaches the file.
    let saved = (try? JSONEncoder().encode(records)).flatMap { try? JSONSerialization.jsonObject(with: $0) } as? [String: [[String: Any]]] ?? [:]
    let names = Set(saved.values.flatMap { $0 }.flatMap(\.keys))
    check(names == ["at", "kind", "firstSound", "icon", "window"] && Set(saved.keys) == ["questions", "starts"], "only numbers and the kind are kept (\(names))")

    check(TimingLog.Step.allCases.allSatisfy { !TimingLog.title($0).contains("!") && !TimingLog.title($0).contains("\u{2014}") }, "plain words")
}
