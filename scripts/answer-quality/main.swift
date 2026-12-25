//  Asks the fifty questions of Tests/fixtures/answers the way Thambi asks them, and writes down how
//  good the answers were and what they cost. Started by scripts/answer-quality.sh, for the owner
//  only: it sends real questions to the Thambi server and spends real money and the day's questions.
//
//  The instructions, the request, the prices and the reading of the tags are the app's own files, so
//  a change there is measured without a change here. Nothing is sent without --ask-for-real and a
//  typed "yes", and nothing more once the limit in rupees could be passed.

import Foundation

// MARK: - What was asked for on the command line

struct Options {
    var asksForReal = false, startsAgain = false
    var first = 50, limit = 3.0
    var byHand: [Int: Bool] = [:]
}

func stop(_ words: String, code: Int32 = 1) -> Never {
    print(words)
    exit(code)
}

func readOptions() -> Options {
    var options = Options(), arguments = Array(CommandLine.arguments.dropFirst())
    func value(_ name: String) -> String {
        guard !arguments.isEmpty else { stop("\(name) needs a value.", code: 2) }
        return arguments.removeFirst()
    }
    while !arguments.isEmpty {
        let argument = arguments.removeFirst()
        switch argument {
        case "--ask-for-real": options.asksForReal = true
        case "--again": options.startsAgain = true
        case "--first":
            guard let first = Int(value(argument)), (1...50).contains(first) else { stop("--first takes a number from 1 to 50.", code: 2) }
            options.first = first
        case "--limit":
            guard let limit = Double(value(argument)), limit > 0, limit <= 50 else { stop("--limit takes an amount in rupees, 50 at most.", code: 2) }
            options.limit = limit
        case "--right", "--wrong":
            for part in value(argument).split(separator: ",") {
                guard let id = Int(part), (1...50).contains(id) else { stop("\(argument) takes question numbers, like 12,31.", code: 2) }
                options.byHand[id] = argument == "--right"
            }
        #if DEBUG
        case "-ThambiDebugCloudServer": _ = value(argument) // read by the app's own code
        #endif
        default: stop("I don't know \"\(argument)\". scripts/answer-quality.sh explains what there is.", code: 2)
        }
    }
    return options
}

// MARK: - The questions, and what is kept of a run

struct QuestionFile: Decodable { var questions: [AnswerQuestion] }

let fixtures = "Tests/fixtures/answers"
let options = readOptions()

func read<Value: Decodable>(_ type: Value.Type, _ name: String) -> Value {
    guard let data = FileManager.default.contents(atPath: "\(fixtures)/\(name)"), let value = try? JSONDecoder().decode(type, from: data) else {
        stop("\(fixtures)/\(name) can't be read.")
    }
    return value
}
let questions = read(QuestionFile.self, "questions.json").questions
let places = read([String: [String: [Int]]].self, "places.json")

/// One run has a folder of its own, named after what is asked: the app's instructions and request
/// code, the questions and the pictures. After a change to one of them the answers can't be mixed
/// with the older ones, so a new run begins. Changing only the key facts judges the same answers again.
struct Run {
    let folder: String
    var answersPath: String { folder + "/answers.jsonl" }
    var byHandPath: String { folder + "/by-hand.json" }

    init(startsAgain: Bool) {
        guard let base = ProcessInfo.processInfo.environment["THAMBI_ANSWERS_FOLDER"], let mark = ProcessInfo.processInfo.environment["THAMBI_ANSWERS_MARK"], !mark.isEmpty else {
            stop("Start this with scripts/answer-quality.sh.", code: 2)
        }
        var number = 1
        while FileManager.default.fileExists(atPath: "\(base)/\(mark)-\(number + 1)") { number += 1 }
        if startsAgain, FileManager.default.fileExists(atPath: "\(base)/\(mark)-\(number)/answers.jsonl") { number += 1 }
        folder = "\(base)/\(mark)-\(number)"
    }

    func answers() -> [Int: AnswerJudge.Answer] {
        let lines = (try? String(contentsOfFile: answersPath, encoding: .utf8)) ?? ""
        let answers = lines.split(separator: "\n").compactMap { try? JSONDecoder().decode(AnswerJudge.Answer.self, from: Data($0.utf8)) }
        return Dictionary(answers.map { ($0.id, $0) }) { _, newer in newer }
    }

    func keep(_ answer: AnswerJudge.Answer) {
        guard let line = try? JSONEncoder().encode(answer) else { return }
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        if !FileManager.default.fileExists(atPath: answersPath) { FileManager.default.createFile(atPath: answersPath, contents: nil) }
        // Paid for: if it can't be kept, nothing more is asked.
        guard let handle = FileHandle(forWritingAtPath: answersPath), (try? handle.seekToEnd()) != nil, (try? handle.write(contentsOf: line + Data("\n".utf8))) != nil else {
            stop("The answer could not be written to \(answersPath), so I stopped.")
        }
        try? handle.close()
    }

    func byHand() -> [Int: Bool] {
        FileManager.default.contents(atPath: byHandPath).flatMap { try? JSONDecoder().decode([Int: Bool].self, from: $0) } ?? [:]
    }

    func decide(_ verdicts: [Int: Bool]) {
        let all = byHand().merging(verdicts) { _, new in new }
        try? JSONEncoder().encode(all).write(to: URL(fileURLWithPath: byHandPath))
    }

    /// Writes the table and prints what a person wants to see: the sums, the wrong ones, earlier runs.
    func report() {
        let answers = answers(), byHand = byHand()
        guard !answers.isEmpty else { return }
        let table = AnswerJudge.table(questions, answers, places: places, byHand: byHand), wrong = AnswerJudge.wrongOnes(questions, answers, byHand: byHand)
        try? Data((table + (wrong.isEmpty ? "" : "\nCounted as wrong:\n\n\(wrong)\n")).utf8).write(to: URL(fileURLWithPath: folder + "/table.md"))
        print("\n\(table)")
        if !wrong.isEmpty { print("Counted as wrong. If one is right after all: scripts/answer-quality.sh --right 12,31\n\n\(wrong)\n") }
        print("Table: \(folder)/table.md")
        let base = (folder as NSString).deletingLastPathComponent, own = (folder as NSString).lastPathComponent
        let others = ((try? FileManager.default.contentsOfDirectory(atPath: base)) ?? []).filter { $0 != own }.compactMap { name -> (Date, String)? in
            let path = "\(base)/\(name)/table.md"
            guard let first = (try? String(contentsOfFile: path, encoding: .utf8))?.split(separator: "\n").first,
                  let date = (try? FileManager.default.attributesOfItem(atPath: path))?[.modificationDate] as? Date else { return nil }
            return (date, "  \(date.formatted(date: .abbreviated, time: .omitted)) \(name): \(first)")
        }
        if !others.isEmpty { print("Earlier runs:\n" + others.sorted { $0.0 < $1.0 }.map(\.1).joined(separator: "\n")) }
    }
}

// MARK: - Asking

/// The instructions as the app puts them together for a student without memory notes and with "Do it
/// for me" off (CompanionManager+Answers.swift). The script checks that the app still builds them this way.
let instructions = CompanionManager.companionVoiceResponseSystemPrompt + SpeechTimedTags.markPromptSection

/// The app leaves the screen out when the words plainly have nothing to do with it. If it does so for
/// one of these questions, the answer is as wrong here as it would be there.
func needsPicture(_ question: AnswerQuestion) -> Bool { !ScreenChoice.isPlainlyNotAboutTheScreen(question.ask, somethingWasDrawn: false) }

@MainActor
func ask(_ question: AnswerQuestion, with api: ClaudeAPI) async throws -> AnswerJudge.Answer {
    guard let picture = FileManager.default.contents(atPath: "\(fixtures)/\(question.picture).jpg") else { stop("\(question.picture).jpg is missing.") }
    let began = Date()
    var firstText: Double?
    let text = try await api.analyzeImageStreaming(
        images: needsPicture(question) ? [(data: picture, label: ScreenChoice.label(position: 0, of: 1, hasPointer: true) + " (image dimensions: 1152x720 pixels)")] : [],
        systemPrompt: instructions,
        extraInstructions: SpeechTimedTags.userAskedToMark(question.ask) ? SpeechTimedTags.markRequestSection : nil,
        userPrompt: question.ask + MissingPicture.note(forWords: question.ask, missing: nil, sketchNote: nil),
        onTextChunk: { _ in if firstText == nil { firstText = Date().timeIntervalSince(began) } }
    ).text
    let usage = api.lastTokenUsage
    // The tags are read as the app reads them.
    let timed = SpeechTimedTags.extract(from: SpeechTimedTags.withoutLeakedReasoning(ScreenChoice.withoutTag(text))), pointing = CompanionManager.parsePointingCoordinates(from: timed.text)
    var spots = ([pointing.coordinate].compactMap { $0 } + pointing.additionalTargets.map(\.coordinate)).map { AnswerJudge.Spot(x: $0.x, y: $0.y) }
    for case .mark(let mark) in timed.events {
        let n = mark.numbers
        switch n.count {
        // An arrow ends at what it shows; everything else with four numbers goes around it.
        case 4: spots.append(mark.kind == .arrow ? .init(x: n[2], y: n[3]) : .init(x: (n[0] + n[2]) / 2, y: (n[1] + n[3]) / 2))
        case 2, 3: spots.append(.init(x: n[0], y: n[1]))
        default: break
        }
    }
    return AnswerJudge.Answer(id: question.id, text: text, spoken: SpeechTimedTags.stripped(pointing.spokenText), spots: spots,
                              fresh: usage.inputTokens, cached: usage.cachedInputTokens, written: usage.cacheWriteTokens, output: usage.outputTokens,
                              rupees: usage.rupees, firstTextSeconds: firstText, seconds: Date().timeIntervalSince(began), model: usage.model)
}

@MainActor
func askAll(_ waiting: [AnswerQuestion], run: Run, worst: Double, pause: Double) async {
    let api = ClaudeAPI(model: ThambiModelRouter.haikuModelID)
    var spent = 0.0, failures = 0
    for (index, question) in waiting.enumerated() {
        guard AnswerJudge.mayAsk(spent: spent, worst: worst, limit: options.limit) else {
            print("Stopped: \(AnswerJudge.money(spent)) spent, and the next answer could pass the limit of \(AnswerJudge.money(options.limit)). Start again to go on.")
            return
        }
        let began = Date()
        do {
            let answer = try await ask(question, with: api)
            run.keep(answer)
            spent += answer.rupees
            failures = 0
            let verdict = AnswerJudge.verdict(question, answer: answer.spoken)
            print("\(index + 1) of \(waiting.count). \(question.ask): \(verdict.isRight ? "right" : "wrong"), \(AnswerJudge.money(answer.rupees)), \(AnswerJudge.money(spent)) so far")
        } catch {
            // It may have been answered and paid for all the same.
            spent += worst
            failures += 1
            let problem = error as NSError
            print("\(index + 1) of \(waiting.count). \(question.ask): no answer. \(ThambiCloud.errorText(code: problem.code, detail: problem.localizedDescription, isCloud: true))")
            if problem.code == 429 || problem.code == 401 || failures == 2 {
                print("Stopped. What was answered is kept: start again to go on, tomorrow if today's questions or pictures are used up.")
                return
            }
        }
        // The server takes twelve questions a minute from one student.
        if index + 1 < waiting.count { try? await Task.sleep(for: .seconds(max(0, pause - Date().timeIntervalSince(began)))) }
    }
    print("All done.")
}

// MARK: - The plan, the question before the questions, and the run

#if DEBUG
// For scripts/test-answer-quality.sh: a server of our own on this Mac, never a real one.
let standIn = UserDefaults.standard.string(forKey: "ThambiDebugCloudServer")
if standIn?.hasPrefix("http://127.0.0.1:") != true { stop("A test build only talks to a stand-in server on this Mac.", code: 2) }
#else
let standIn: String? = nil
// The app's own settings, only read: private mode keeps its door shut for this too.
UserDefaults.standard.addSuite(named: "com.dharoon.thambi")
#endif
// Nothing of this goes into the "last used" list of the app.
NetworkUseLog.close()

let run = Run(startsAgain: options.startsAgain)
if !options.byHand.isEmpty {
    guard !run.answers().isEmpty else { stop("There are no answers to decide about yet.") }
    run.decide(options.byHand)
    run.report()
    exit(0)
}

let answered = run.answers()
let waiting = Array(questions.prefix(options.first).filter { answered[$0.id] == nil })
let cost = AnswerJudge.Cost(instructionCharacters: instructions.count, pictureWidth: 1152, pictureHeight: 720)
let most = min(options.limit, cost.worstRupees * Double(waiting.count))
print("""
Questions: \(waiting.count) to ask now, \(answered.count) of 50 answered so far.
Money: \(AnswerJudge.money(most)) at most, usually about \(AnswerJudge.money(min(most, cost.usualRupees(questions: waiting.count)))). It stops before \(AnswerJudge.money(options.limit)) can be passed (--limit).
Today's allowance: this uses \(waiting.count) of your questions and \(waiting.filter(needsPicture).count) of your pictures. A student usually has 50 questions and 25 pictures a day.
Server: \(standIn.map { "a stand-in at \($0)" } ?? ThambiCloud.serverAddress)
""")
guard options.asksForReal else {
    run.report()
    stop("\nNothing was sent. To ask them: scripts/answer-quality.sh --ask-for-real --first 25", code: 0)
}
guard !waiting.isEmpty else {
    run.report()
    stop("\nAll of these are answered. To ask them again: --again", code: 0)
}
// Typed by a person: a script or a pipe can't say yes to the real server.
guard standIn != nil || isatty(STDIN_FILENO) == 1 else { stop("\nNothing was sent. Start this in a Terminal window: the \"yes\" has to be typed.") }
print("\nType yes to send them: ", terminator: "")
fflush(stdout)
guard readLine()?.trimmingCharacters(in: .whitespaces).lowercased() == "yes" else { stop("Nothing was sent.", code: 0) }

Task { @MainActor in
    await askAll(waiting, run: run, worst: cost.worstRupees, pause: standIn == nil ? 6 : 0)
    run.report()
    exit(0)
}
RunLoop.main.run()
