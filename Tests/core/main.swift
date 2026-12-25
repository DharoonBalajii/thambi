// Tests for the pure rules: memory, dictionary, dictation text, computer-control safety,
// notes, speech helpers, settings and model routing. Run with scripts/run-tests.sh.
import Foundation

var failures = 0, passes = 0
func check(_ ok: Bool, _ name: String) { if ok { passes += 1 } else { failures += 1; print("FAIL:", name) } }

// MARK: Memory
check(ThambiMemory.userAskedToRemember("remember that I'm in second year CSE"), "remember gate")
check(!ThambiMemory.userAskedToRemember("what is a memory leak"), "memory word is not remember")
check(ThambiMemory.userAskedToForget("forget that I like short answers"), "forget gate")
let memoryTags = ThambiMemory.extractTags(from: "sure. [REMEMBER: keep answers short] done [FORGET: old thing]")
check(memoryTags.remember == ["keep answers short"] && memoryTags.forget == ["old thing"] && !memoryTags.text.contains("["), "memory tags extracted and removed")
check(ThambiMemory.sanitizedEntry("my password is hunter22") == nil, "password refused")
check(ThambiMemory.sanitizedEntry("my number is 98765 43210") == nil, "phone number refused")
check(ThambiMemory.sanitizedEntry("key sk-or-v1-abcdef123456") == nil, "API key refused")
check(ThambiMemory.sanitizedEntry("- keep answers short") == "keep answers short", "bullet stripped")
var memoryFile = ThambiMemory.adding(["keep answers short", "keep answers short", "I study DBMS"], to: "")
check(ThambiMemory.entries(in: memoryFile) == ["keep answers short", "I study DBMS"], "no duplicate memory entries")
memoryFile = ThambiMemory.removing(matching: ["DBMS"], from: memoryFile)
check(ThambiMemory.entries(in: memoryFile) == ["keep answers short"], "forget removes matching line")
check(ThambiMemory.promptSection(for: "").isEmpty, "empty memory sends nothing")
let many = ThambiMemory.adding((1...40).map { "preference number \($0) here" }, to: "")
check(ThambiMemory.entries(in: many).count == ThambiMemory.maximumEntries, "memory capped")

// MARK: Dictionary and dictation
let dictionaryFile = "# header\nKerberos\ncare boss -> Kerberos\nIPsec\n"
check(ThambiDictionary.entries(in: dictionaryFile).terms.contains("Kerberos"), "dictionary term read")
check(ThambiDictionary.applying(dictionaryFile, to: "the care boss protocol and ipsec") == "the Kerberos protocol and IPsec", "corrections and casing applied")
check(ThambiDictionary.applying(dictionaryFile, to: "carebossing") == "carebossing", "corrections only on whole words")
let learned = ThambiDictionary.adding(["Diffie Hellman", "dif e -> Diffie"], to: "", allowCorrections: false)
check(ThambiDictionary.entries(in: learned).corrections.isEmpty && ThambiDictionary.entries(in: learned).terms == ["Diffie Hellman"], "corrections need the user's words")
check(ThambiDictionary.sanitizedTerm("this is far too many words to be one term") == nil, "long phrase refused")
check(DictationText.prepared("hello world new line second line", dictionaryFileContents: "") == "Hello world\nSecond line ", "new line command")
check(DictationText.prepared("   ", dictionaryFileContents: "") == nil, "empty dictation types nothing")

// MARK: Computer control
check(ComputerControl.userAskedToOperate("open calculator"), "open is a task")
check(ComputerControl.userAskedToOperate("Hey Thambi. Could you please open Notes."), "polite lead-in")
check(!ComputerControl.userAskedToOperate("what does open source mean"), "question is not a task")
check(!ComputerControl.userAskedToOperate("explain how to open a file in C"), "explain is not a task")
check(ComputerControl.userAskedToOperate("the save button, click it for me"), "for me with action word")
check(!ComputerControl.userAskedToOperate("draft a reply to this email"), "draft is not a task")
check(ComputerControl.appNameToOpenDirectly("open calculator please") == "calculator", "direct open")
check(ComputerControl.appNameToOpenDirectly("open the notes app") == "notes", "direct open strips the/app")
check(ComputerControl.appNameToOpenDirectly("open safari and search for cats") == nil, "compound task needs AI")
check(ComputerControl.appNameToOpenDirectly("open the file on my desktop") == nil, "file needs AI")
check(ComputerControl.taskNeedsResultRead("work out 45*19 in calculator"), "sum needs a look")
check(!ComputerControl.taskNeedsResultRead("open notes"), "open needs no second look")
check(ComputerControl.isBlockedApp(bundleIdentifier: nil, name: "Terminal"), "terminal blocked")
check(ComputerControl.isBlockedApp(bundleIdentifier: nil, name: "1Password.app"), "password manager blocked")
check(!ComputerControl.isBlockedApp(bundleIdentifier: nil, name: "TextEdit"), "textedit allowed")
var target = ComputerControl.TargetContext(appName: "Safari", elementRole: "text field")
target.isSecureField = true
check(ComputerControl.blockReason(for: .type(text: "x"), target: target) != nil, "secure field blocked")
let ownApp = ComputerControl.TargetContext(appName: "Thambi", isOwnApp: true)
check(ComputerControl.blockReason(for: .click(x: 1, y: 1, target: "x", isDoubleClick: false), target: ownApp) != nil, "own window blocked")
let plain = ComputerControl.TargetContext(appName: "TextEdit")
check(ComputerControl.blockReason(for: .type(text: String(repeating: "a", count: 601)), target: plain) != nil, "too much typing blocked")
check(ComputerControl.blockReason(for: .key(combo: "cmd+q"), target: plain) == nil || ComputerControl.isRisky(.key(combo: "cmd+q"), target: plain), "quit is blocked or risky")
check(ComputerControl.blockReason(for: .key(combo: "banana"), target: plain) != nil, "unknown key blocked")
check(ComputerControl.blockReason(for: .openApp(name: "Terminal"), target: plain) != nil, "won't open terminal")
let sendClick = ControlAction.click(x: 1, y: 1, target: "Send", isDoubleClick: false)
check(ComputerControl.needsApproval(mode: .never, stepNumber: 3, hasApprovedThisTask: true, action: sendClick, target: plain), "risky step asks even in Never mode")
let safeClick = ControlAction.click(x: 1, y: 1, target: "Bold", isDoubleClick: false)
check(!ComputerControl.needsApproval(mode: .never, stepNumber: 1, hasApprovedThisTask: false, action: safeClick, target: plain), "Never mode skips safe steps")
check(!ComputerControl.needsApproval(mode: .oncePerTask, stepNumber: 2, hasApprovedThisTask: true, action: safeClick, target: plain), "Once mode asks once")
check(ComputerControl.needsApproval(mode: .everyStep, stepNumber: 2, hasApprovedThisTask: true, action: safeClick, target: plain), "Every step asks")
check(!ComputerControl.needsApproval(mode: .everyStep, stepNumber: 2, hasApprovedThisTask: false, action: .done(say: "ok"), target: plain), "finishing needs no approval")
check(ControlKeyCombo.parse("cmd+shift+4") != nil && ControlKeyCombo.parse("command+s")?.command == true, "key combos parse")

// MARK: Notes
let linkLine = NotesMarkdown.lines(from: "See [the slides](file:///Applications/Calculator.app), [share](smb://evil/x) and [docs](https://developer.apple.com).").first?.text
check(linkLine.map { line in line.runs.compactMap(\.link).map(\.absoluteString) } == ["https://developer.apple.com"], "only web links stay clickable in notes")
check(!NotesMarkdown.isSafeLink(URL(string: "x-apple.systempreferences:com.apple.preference.security")!) && !NotesMarkdown.isSafeLink(URL(string: "https:relative")!) && NotesMarkdown.isSafeLink(URL(string: "mailto:a@b.c")!), "link schemes")
check(NotesMarkdown.userAskedToWrite("write down the key points"), "write gate")
check(!NotesMarkdown.userAskedToWrite("what is write-ahead logging"), "write-ahead is not a write request")
check(!NotesMarkdown.userAskedToWrite("explain read/write locks"), "read/write is not a write request")
check(!NotesMarkdown.userAskedToWrite("what is a write back cache"), "write back is not a write request")
check(NotesMarkdown.userAskedToWrite("write a short note on deadlock"), "write a note")
check(NotesMarkdown.userAskedToWrite("make short notes on paging"), "make notes")
check(NotesMarkdown.userAskedToWrite("Write down the steps"), "write down")
let notes = NotesMarkdown.extractNotes(from: "here you go [NOTES]\n- one\n- two\n[/NOTES]")
check(notes.notes?.contains("- one") == true && !notes.spokenText.contains("one"), "notes extracted")
let table = NotesMarkdown.lines(from: "| a | b |\n|---|---|\n| 1 | 2 |")
if case .table(let hasHeader)? = table.first?.kind { check(hasHeader && table.first?.tableRows.count == 2, "table parsed") } else { check(false, "table parsed") }
check(NotesMarkdown.plainText(from: "- **bold** item").contains("• bold item"), "plain text bullets")
let shownNote = NotesMarkdown.lines(from: "\n# Paging\r\n\n\n- one\n  - two\n\t\t\t\t\t- deep\n12) twelve\n***\nplain | text\n\n")
check(shownNote.map(\.kind) == [.heading, .spacer, .bullet(level: 0), .bullet(level: 1), .bullet(level: 3), .numbered(number: "12", level: 0), .paragraph], "note lines, got \(shownNote.map(\.kind))")
let wideTable = NotesMarkdown.lines(from: "|a|b|c|d|e|f|g|\n|:-:|---|---|---|---|---|---|\n| 1 |\n|||\nend")
check(wideTable.count == 2 && wideTable[0].tableRows.map(\.count) == [6, 6] && wideTable[0].kind == .table(hasHeader: true), "a table has six columns, short rows are filled up, empty ones go")
check(NotesMarkdown.lines(from: "| only |\n|---|").first?.kind == .table(hasHeader: false) && NotesMarkdown.lines(from: "|---|").isEmpty && NotesMarkdown.lines(from: "").isEmpty, "a header alone is an ordinary row")
check(NotesMarkdown.plainText(from: "## Terms\n| a | **b** |\n|---|---|\n| 1 | 2 |\n  1. x") == "TERMS\na\tb\n1\t2\n  1. x", "copied as plain text")
// Windows has no Markdown reader of its own: InlineMarkdown.cs is tested with the same lines.
struct InlineExample: Decodable { struct Run: Decodable, Equatable { var text: String; var style: String?; var link: String? }; var line: String; var runs: [Run] }
if let data = FileManager.default.contents(atPath: "Tests/fixtures/notes/inline.json"), let examples = try? JSONDecoder().decode([InlineExample].self, from: data) {
    check(examples.count >= 160, "inline examples are all there")
    for example in examples {
        var runs: [InlineExample.Run] = []
        let text = NotesMarkdown.lines(from: example.line).first?.text ?? ""
        for run in text.runs {
            let intent = run.inlinePresentationIntent ?? []
            let style = (intent.contains(.stronglyEmphasized) ? "b" : "") + (intent.contains(.emphasized) ? "i" : "") + (intent.contains(.code) ? "c" : "") + (intent.contains(.strikethrough) ? "s" : "")
            let next = InlineExample.Run(text: String(text[run.range].characters), style: style.isEmpty ? nil : style, link: run.link?.absoluteString)
            if let last = runs.last, last.style == next.style, last.link == next.link { runs[runs.count - 1].text += next.text } else { runs.append(next) }
        }
        check(runs == example.runs, "\(example.line), got \(runs.map(\.text))")
    }
} else { check(false, "inline examples read") }

// MARK: Speech helpers
check(SpeechAcronymSpeller.spelledOut("ESP and IKE use TCP") .contains("E S P"), "acronym spelled")
check(!SpeechAcronymSpeller.spelledOut("Hello World").contains("H e"), "normal words untouched")
check(SpeechSentenceSplitter.sentences(in: "First one. Second one? Third!").count == 3, "sentences split")
check(SpeechSentenceSplitter.sentences(in: "Use e.g. this and Dr. Rao's 3.5 rule.").count == 1, "abbreviations and decimals don't split")

// MARK: Settings and routing
check(ThambiSettings.clampedVoiceSpeed(9) == ThambiSettings.maximumVoiceSpeed && ThambiSettings.clampedVoiceSpeed(.nan) == 1, "voice speed clamped")
check(ThambiSettings.voiceSpeedLabel(1.04) == "1.0x", "speed label")
check(ThambiSettings.shortenedForHistory(String(repeating: "a", count: 900)).count < 650, "history shortened")
check(ThambiSettings.preparedTypedQuestion("  ") == nil && ThambiSettings.preparedTypedQuestion(String(repeating: "q", count: 5000))?.count == 2000, "typed question capped")
// Highlighting choices, in a store of their own that is emptied again.
let markDefaults = UserDefaults(suiteName: "thambi-tests-marks")!
markDefaults.removePersistentDomain(forName: "thambi-tests-marks")
check(ThambiSettings.markOptions(in: markDefaults) == MarkOptions() && MarkOptions() == MarkOptions(color: .yellow, style: .clean, line: .normal, blinks: true, keep: .sevenSeconds, prefersMarks: false), "marks are yellow, clean, blink, and stay seven seconds until something else is chosen")
let chosenMarks = MarkOptions(color: .pink, style: .handDrawn, line: .thick, blinks: false, keep: .untilCleared, prefersMarks: true)
ThambiSettings.save(chosenMarks, in: markDefaults)
check(ThambiSettings.markOptions(in: markDefaults) == chosenMarks, "every highlighting choice is kept")
for key in ["highlightColor", "highlightStyle", "highlightLine", "highlightKeep"] { markDefaults.set("from a newer version", forKey: key) }
check(ThambiSettings.markOptions(in: markDefaults) == MarkOptions(blinks: false, prefersMarks: true), "a choice this version does not know is the usual one")
markDefaults.removePersistentDomain(forName: "thambi-tests-marks")
check(ThambiModelRouter.chooseModel(forTranscript: "what is this", selectedMode: ThambiModelRouter.autoModeIdentifier).modelID == ThambiModelRouter.haikuModelID, "simple question uses Haiku")
check(ThambiModelRouter.chooseModel(forTranscript: "anything", selectedMode: ThambiModelRouter.sonnetModelID).modelID == ThambiModelRouter.sonnetModelID, "fixed Sonnet respected")

// MARK: Whole document
let combined = OpenDocumentReader.combinedText(pageTexts: ["a  b", "", String(repeating: "x", count: 500)], maximumCharacters: 300)
check(combined.text == "[page 1]\na b" && combined.pagesRead == 2, "pdf: a page that does not fit (under 400 chars left) is left out")
let partial = OpenDocumentReader.combinedText(pageTexts: ["a", String(repeating: "x", count: 2000)], maximumCharacters: 1000)
check(partial.pagesRead == 2 && partial.text.count <= 1000, "pdf: a long page is cut to fit")
check(OpenDocumentReader.userAskedAboutDocument("summarise this whole PDF") && !OpenDocumentReader.userAskedAboutDocument("what is this button"), "document gate")

// MARK: Usage counts for the Admin page (ThambiUsage)
typealias TU = ThambiUsage
var utc = Calendar(identifier: .gregorian); utc.timeZone = TimeZone(identifier: "UTC")!
let usageNow = Date(timeIntervalSince1970: 1_800_000_000)   // a fixed moment, so the test never depends on today
let usageEvents: [TU.Event] = [
    TU.Event(at: usageNow.addingTimeInterval(-60), kind: .spoken, input: 1000, cached: 3000, cacheWrite: 0, output: 200, rupees: 0.5, seconds: 2),
    TU.Event(at: usageNow.addingTimeInterval(-120), kind: .typed, input: 500, cached: 0, cacheWrite: 1000, output: 300, rupees: 0.8, seconds: 4),
    TU.Event(at: usageNow.addingTimeInterval(-86_400 * 2), kind: .practice, input: 100, output: 900, rupees: 0.2, seconds: 6),
    TU.Event(at: usageNow.addingTimeInterval(-30), kind: .spoken, seconds: 1, error: "Rate limited"),
    TU.Event(at: usageNow.addingTimeInterval(-86_400 * 100), kind: .typed, rupees: 9, seconds: 1),
]
let usageLines = usageEvents.compactMap(TU.line(for:)).joined(separator: "\n") + "\nnot json\n{\"broken\": true}\n"
let usageRead = TU.events(fromLines: usageLines)
check(usageRead == usageEvents, "usage lines read back, damaged lines skipped")
check(!usageLines.contains("question") && TU.line(for: usageEvents[0])!.count < 200, "a usage line holds counts only")
let usageKept = TU.pruned(usageRead, now: usageNow)
check(usageKept.count == 4 && usageKept.first?.kind == .practice, "old usage dropped, oldest first")
check(TU.pruned((0..<6_000).map { TU.Event(at: usageNow.addingTimeInterval(-Double($0)), kind: .spoken) }, now: usageNow).count == TU.maximumEvents, "usage capped")
let usageDays = TU.days(usageKept, count: 7, now: usageNow, calendar: utc)
check(usageDays.count == 7 && usageDays.last?.answers == 2 && usageDays.last?.failures == 1 && usageDays[4].answers == 1 && usageDays.dropLast().dropLast(3).allSatisfy { $0.answers == 0 }, "usage per day, empty days included")
check(abs((usageDays.last?.rupees ?? 0) - 1.3) < 0.0001 && usageDays.last?.tokens == 6000, "day cost and tokens")
let usageTotals = TU.totals(usageKept, since: usageNow.addingTimeInterval(-86_400 * 30))
check(usageTotals.answers == 3 && usageTotals.failures == 1 && abs(usageTotals.rupees - 1.5) < 0.0001, "usage totals")
check(abs(usageTotals.cacheShare - 3000.0 / 5600.0) < 0.0001 && usageTotals.averageSeconds == 4 && abs(usageTotals.failureShare - 0.25) < 0.0001, "cache share, speed, failure share")
check(usageTotals.byKind[.spoken]?.answers == 1 && usageTotals.byKind[.typed]?.answers == 1 && usageTotals.byKind[.practice]?.answers == 1, "usage by kind")
check(TU.totals([], since: usageNow) == TU.Totals() && TU.Totals().cacheShare == 0 && TU.Totals().averageRupees == 0, "empty totals")
check(TU.errorCounts(usageKept + [TU.Event(at: usageNow, kind: .typed, error: "Offline"), TU.Event(at: usageNow, kind: .typed, error: "Offline")], since: .distantPast).map(\.label) == ["Offline", "Rate limited"], "errors grouped, most first")
check(TU.errorLabel(domain: "ClaudeAPI", code: 401) == "Key refused" && TU.errorLabel(domain: "ClaudeAPI", code: 402) == "Out of credit" && TU.errorLabel(domain: "ClaudeAPI", code: 503) == "Service error", "service error labels")
check(TU.errorLabel(domain: NSURLErrorDomain, code: NSURLErrorCancelled) == nil && TU.errorLabel(domain: "Swift.CancellationError", code: 1) == nil, "a cancel is not an error")
check(TU.errorLabel(domain: NSURLErrorDomain, code: NSURLErrorNotConnectedToInternet) == "Offline" && TU.errorLabel(domain: "Some.Domain", code: 7) == "Other error", "network and other labels")
check(TU.compactCount(980) == "980" && TU.compactCount(1_500) == "1.5k" && TU.compactCount(34_000) == "34k" && TU.compactCount(2_000_000) == "2M", "compact counts")
check(TU.compactCount(1_250) == "1.2k" && TU.compactCount(999_999) == "999k" && TU.compactCount(1_250_000) == "1.2M", "compact counts halfway")
check(TU.line(for: TU.Event(at: Date(timeIntervalSince1970: 1_799_999_940.25), kind: .spoken, input: 1000, cached: 3000, output: 200, rupees: 0.5, seconds: 2.5)) == #"{"at":1799999940.25,"cacheWrite":0,"cached":3000,"input":1000,"kind":"spoken","output":200,"rupees":0.5,"seconds":2.5}"#, "a usage line, as Windows writes it too")

// Web pages
check(ComputerControl.host(of: "https://www.Example.com/a?b") == "example.com" && ComputerControl.host(of: "vit.ac.in/x") == "vit.ac.in", "host of an address")
check(ComputerControl.host(of: "what is osmosis") == nil && ComputerControl.host(of: "about:blank") == nil && ComputerControl.host(of: nil) == nil, "not an address")
for blocked in ["https://netbanking.hdfcbank.com/x", "https://www.onlinesbi.sbi/", "paytm.com", "https://accounts.google.com/v3/signin", "https://login.microsoftonline.com/", "https://vtop.vit.ac.in/vtop/login", "https://shop.example.com/checkout?x=1", "https://eportal.incometax.gov.in/", "https://pay.somebank.in", "https://example.com/reset-password"] {
    check(ComputerControl.blockedPageReason(address: blocked) != nil, "kept off \(blocked)")
}
for open in ["https://en.wikipedia.org/wiki/Bank", "https://www.youtube.com/watch?v=x", "https://nptel.ac.in/courses", "https://example.com/blog/login-systems-explained", "https://riverbankstudio.com"] {
    check(ComputerControl.blockedPageReason(address: open) == nil, "allowed \(open)")
}
check(ComputerControl.needsWebApproval(mode: .never, host: "a.com", approvedHosts: [], action: safeClick), "a new site always asks")
check(!ComputerControl.needsWebApproval(mode: .never, host: "a.com", approvedHosts: ["a.com"], action: safeClick), "once a site")
check(ComputerControl.needsWebApproval(mode: .never, host: nil, approvedHosts: ["a.com"], action: safeClick), "an unknown page asks")
check(ComputerControl.isBrowser("com.apple.Safari") && !ComputerControl.isBrowser("com.apple.TextEdit") && !ComputerControl.isBrowser(nil), "browsers")
check(ComputerControl.userPrompt(task: "t", history: [], frontAppName: "Safari", stepNumber: 1, page: "a.com", maximumSteps: 30).contains("Safari on a.com") , "page in the prompt")

// MARK: Thambi Cloud
check(ThambiCloud.messagesURL(server: "api.example.com")?.absoluteString == "https://api.example.com/v1/messages", "bare host gets https and the endpoint")
check(ThambiCloud.messagesURL(server: " https://api.example.com/ ")?.absoluteString == "https://api.example.com/v1/messages", "trailing slash and spaces")
check(ThambiCloud.messagesURL(server: "https://api.example.com/v1/messages")?.absoluteString == "https://api.example.com/v1/messages", "pasted endpoint not doubled")
check(ThambiCloud.messagesURL(server: "http://127.0.0.1:8790")?.absoluteString == "http://127.0.0.1:8790/v1/messages", "plain http to this Mac allowed (tunnel)")
check(ThambiCloud.messagesURL(server: "http://localhost:8790") != nil, "localhost tunnel")
check(ThambiCloud.messagesURL(server: "http://api.example.com") == nil, "plain http over a network refused")
check(ThambiCloud.messagesURL(server: "http://127.0.0.1.evil.com") == nil, "look-alike of this Mac refused")
check(ThambiCloud.messagesURL(server: "https://user:pw@api.example.com") == nil, "credentials in the address refused")

// MARK: Thambi accounts (Clerk sign-in -> access token)
check(ThambiCloud.accountTokenURL(server: "api.example.com")?.absoluteString == "https://api.example.com/v1/account/token", "account endpoint")
check(ThambiCloud.accountTokenURL(server: "http://api.example.com") == nil, "account endpoint keeps the https rule")
check(ThambiCloud.meURL(server: "http://127.0.0.1:8790/")?.absoluteString == "http://127.0.0.1:8790/v1/me", "me endpoint on the tunnel")
let goodToken = "thb_" + String(repeating: "a", count: 43)
func reply(_ status: Int, _ json: String) -> ThambiCloud.AccountReply { ThambiCloud.accountReply(status: status, body: Data(json.utf8)) }
check(reply(200, #"{"name":"asha","token":"\#(goodToken)","new_account":true}"#) == .connected(name: "asha", token: goodToken, isNewAccount: true), "connected, new account")
check(reply(200, #"{"name":"asha","token":"\#(goodToken)"}"#) == .connected(name: "asha", token: goodToken, isNewAccount: false), "connected, returning")
check(reply(200, #"{"name":"asha","token":"sk-or-v1-xyz"}"#) == .problem("The server sent an answer Thambi can't read."), "a token that isn't thb_ is refused")
check(reply(200, #"{"name":"<script>","token":"\#(goodToken)"}"#) != .connected(name: "<script>", token: goodToken, isNewAccount: false), "odd usernames refused")
check(reply(403, #"{"type":"error","error":{"type":"invite_required","message":"Enter your invite code once"}}"#) == .needsInvite, "first time needs an invite")
check(reply(403, #"{"type":"error","error":{"type":"invalid_invite","message":"That invite code is not valid or is used up."}}"#) == .problem("That invite code is not valid or is used up."), "bad invite message shown")
check(reply(401, #"{"type":"error","error":{"type":"authentication_error","message":"x"}}"#) == .signInAgain, "ended sign-in")
check(reply(502, "<html>bad gateway</html>") == .problem("The server said no (502)."), "non-JSON error")
let meBody = #"{"name":"asha","limits":{"questions_per_day":50,"uploads_per_day":25},"left":{"questions":47,"uploads":22}}"#
let limits = ThambiCloud.dailyLimits(fromMe: Data(meBody.utf8))
check(limits == ThambiCloud.DailyLimits(questionsPerDay: 50, picturesPerDay: 25, questionsLeft: 47, picturesLeft: 22), "daily limits read from /v1/me")
check(limits.map(ThambiCloud.dailyLimitsText) == "50 questions and 25 pictures a day. 47 questions and 22 pictures left today.", "daily limits in words")
check(ThambiCloud.dailyLimitsText(.init(questionsPerDay: 1, picturesPerDay: 1, questionsLeft: 1, picturesLeft: 0)) == "1 question and 1 picture a day. 1 question and 0 pictures left today.", "singular and plural")
check(ThambiCloud.dailyLimits(fromMe: Data(#"{"limits":{"questions_per_day":-1,"uploads_per_day":25},"left":{"questions":1,"uploads":1}}"#.utf8)) == nil, "negative limits ignored")
check(ThambiCloud.messagesURL(server: "https://api.example.com/?x=1") == nil, "query refused")
check(ThambiCloud.messagesURL(server: "ftp://api.example.com") == nil && ThambiCloud.messagesURL(server: "") == nil, "other schemes and empty refused")
check(ThambiCloud.addressProblem("http://api.example.com")?.contains("https") == true && ThambiCloud.addressProblem("api.example.com") == nil, "address problem words")
check(ThambiCloud.isPlausibleToken("thb_" + String(repeating: "aB3-_", count: 8) + "xyz"), "token shape accepted")
check(!ThambiCloud.isPlausibleToken("sk-or-v1-" + String(repeating: "abcdef", count: 5)), "an OpenRouter key is not a cloud token")
check(!ThambiCloud.isPlausibleToken("thb_short") && !ThambiCloud.isPlausibleToken("thb_" + String(repeating: "a", count: 30) + " x"), "short or spaced tokens refused")
check(ThambiCloud.serverModel(for: "anthropic/claude-sonnet-5.5") == ThambiCloud.haikuModelID && ThambiCloud.serverModel(for: ThambiCloud.deepSeekModelID) == ThambiCloud.haikuModelID, "the app never picks the model: always the same placeholder")
check(ThambiCloud.builtInServer == "https://api.dhelix.site" && ThambiCloud.messagesURL(server: ThambiCloud.builtInServer)?.absoluteString == "https://api.dhelix.site/v1/messages", "built-in server needs no setup")
check(ThambiCloud.serverModel(for: "anthropic/claude-haiku-5.5") == ThambiCloud.haikuModelID && ThambiCloud.serverModel(for: "anything") == ThambiCloud.haikuModelID, "everything else is Haiku")
let limitDetail = #"API Error (429): {"type":"error","error":{"type":"rate_limit_error","message":"Daily limit of 100 questions reached. It resets at midnight IST."}}"#
check(ThambiCloud.errorText(code: 429, detail: limitDetail, isCloud: true).hasPrefix("Daily limit of 100"), "server limit message shown")
check(ThambiCloud.errorText(code: 401, detail: "", isCloud: true).contains("access token"), "cloud 401 talks about the token")
check(ThambiCloud.errorText(code: 401, detail: "", isCloud: false).contains("invite code"), "no OpenRouter key is ever asked for")
check(ThambiCloud.errorText(code: 429, detail: "API Error (429): not json", isCloud: true).contains("limiting"), "429 without a message")

// Today's allowance: questions and pictures left, kept for the server's day (India time).
check(ThambiCloud.headerCount("12") == 12 && ThambiCloud.headerCount(" 0 ") == 0, "header counts read")
check(ThambiCloud.headerCount(nil) == nil && ThambiCloud.headerCount("-1") == nil && ThambiCloud.headerCount("lots") == nil && ThambiCloud.headerCount("9999999") == nil, "odd header counts ignored")
let allowanceDefaults = UserDefaults(suiteName: "thambi-tests-allowance")!
allowanceDefaults.removePersistentDomain(forName: "thambi-tests-allowance")
let morningIST = Date(timeIntervalSince1970: 1_796_000_000)  // a moment on one IST day
check(ThambiCloud.allowanceToday(now: morningIST, defaults: allowanceDefaults) == nil, "nothing known before the first answer")
ThambiCloud.recordAllowance(questionsLeft: 49, uploadsLeft: 23, now: morningIST, defaults: allowanceDefaults)
check(ThambiCloud.allowanceToday(now: morningIST, defaults: allowanceDefaults) == .init(questionsLeft: 49, uploadsLeft: 23), "allowance kept")
ThambiCloud.recordAllowance(questionsLeft: nil, uploadsLeft: 0, now: morningIST, defaults: allowanceDefaults)
check(ThambiCloud.allowanceToday(now: morningIST, defaults: allowanceDefaults) == .init(questionsLeft: 49, uploadsLeft: 0), "a missing number keeps the last one")
check(ThambiCloud.allowanceToday(now: morningIST.addingTimeInterval(86_400), defaults: allowanceDefaults) == nil, "a new day starts fresh")
let isoDate = ISO8601DateFormatter()
check(ThambiCloud.serverDay(isoDate.date(from: "2026-12-01T18:29:59Z")!) == "2026-12-01" && ThambiCloud.serverDay(isoDate.date(from: "2026-12-01T18:30:01Z")!) == "2026-12-02", "the day turns at midnight India time")
allowanceDefaults.removePersistentDomain(forName: "thambi-tests-allowance")
check(ThambiCloud.allowanceText(.init(questionsLeft: 12, uploadsLeft: 1)) == "12 questions and 1 picture left today", "allowance line")
check(ThambiCloud.allowanceText(.init(questionsLeft: 1, uploadsLeft: nil)) == "1 question left today" && ThambiCloud.allowanceText(.init()) == nil, "allowance line, partial")
check(ThambiCloud.picturesToSend(available: 2, uploadsLeft: nil) == 2 && ThambiCloud.picturesToSend(available: 2, uploadsLeft: 25) == 2, "all screens while pictures are left")
check(ThambiCloud.picturesToSend(available: 2, uploadsLeft: 1) == 1 && ThambiCloud.picturesToSend(available: 2, uploadsLeft: 0) == 0, "only what is left, then none")
let uploadRefusal = NSError(domain: "ClaudeAPI", code: 429, userInfo: [NSLocalizedDescriptionKey: #"API Error (429): {"type":"error","error":{"type":"upload_allowance_error","message":"Daily limit of 25 screenshots and pages reached. Typed questions still work. It resets at midnight IST."}}"#])
let questionRefusal = NSError(domain: "ClaudeAPI", code: 429, userInfo: [NSLocalizedDescriptionKey: limitDetail])
check(ThambiCloud.isUploadAllowanceError(uploadRefusal) && !ThambiCloud.isUploadAllowanceError(questionRefusal), "picture refusals told apart from question limits")
check(ThambiCloud.spokenErrorText(for: questionRefusal) == "Daily limit of 100 questions reached. It resets at midnight, India time.", "limits are said in their own words")
check(ThambiCloud.spokenErrorText(for: NSError(domain: "ClaudeAPI", code: 401)).contains("access token"), "a refused token is said plainly")
check(ThambiCloud.spokenErrorText(for: URLError(.notConnectedToInternet)).hasPrefix("Sorry"), "other failures keep the apology")
check(!ThambiCloud.withoutScreenSpokenNote.contains("—") && !ThambiCloud.withoutScreenPromptNote.contains("—"), "no em dashes in what is said")

// Draw while talking: the student's circles and lines go with the screenshot.
import CoreGraphics
import ImageIO
let straightLine = (0...100).map { CGPoint(x: CGFloat($0), y: 50) }
check(ScreenSketchRules.simplified(straightLine).count == 2, "a straight line keeps only its ends")
let ring = (0...72).map { step -> CGPoint in let angle = Double(step) / 72 * 2 * .pi; return CGPoint(x: 500 + 80 * cos(angle), y: 400 + 60 * sin(angle)) }
check(ScreenSketchRules.isLoop(ring) && ScreenSketchRules.isMark(ring), "a drawn circle is a loop")
check(!ScreenSketchRules.isLoop(straightLine) && ScreenSketchRules.isMark(straightLine), "an underline is a line, not a loop")
check(!ScreenSketchRules.isMark([CGPoint(x: 1, y: 1), CGPoint(x: 2, y: 2), CGPoint(x: 3, y: 2)]), "a click is not a mark")
check(ScreenSketchRules.simplified(ring, tolerance: 0.01).count <= ScreenSketchRules.mostPoints, "points are capped")
let laptop = CGRect(x: 0, y: 0, width: 1440, height: 900)
let topLeft = ScreenSketchRules.pixelPoint(CGPoint(x: 0, y: 900), displayFrame: laptop, pixelSize: CGSize(width: 1152, height: 720))
let middle = ScreenSketchRules.pixelPoint(CGPoint(x: 720, y: 450), displayFrame: laptop, pixelSize: CGSize(width: 1152, height: 720))
check(topLeft == .zero && middle == CGPoint(x: 576, y: 360), "screen points map to screenshot pixels from the top left")
let secondScreen = CGRect(x: 1440, y: 0, width: 1920, height: 1080)
let circled = StudentSketch(points: ring.map { CGPoint(x: $0.x + 1440, y: $0.y) }, displayFrame: secondScreen)
let note = ScreenSketchRules.promptNote(sketches: [circled], screens: [(laptop, CGSize(width: 1152, height: 720)), (secondScreen, CGSize(width: 1152, height: 648))]) ?? ""
check(note.contains("- screen 2: a loop around the area") && note.contains("the user drew one mark") && note.contains("shown as the orange line") && !note.contains("screen 1:"), "the note names the right screen and shape")
let numbered = ScreenSketchRules.numbered([StudentSketch(points: ring, displayFrame: laptop, drawnAt: Date(timeIntervalSinceNow: -600)), circled, StudentSketch(points: straightLine, displayFrame: laptop)])
check(numbered.map(\.number) == [1, 2] && ScreenSketchRules.numbered([circled]).map(\.number) == [nil], "two marks of this question are numbered in the order they were drawn, one is not")
let numberedNote = ScreenSketchRules.promptNote(sketches: numbered, screens: [(laptop, CGSize(width: 1152, height: 720)), (secondScreen, CGSize(width: 1152, height: 648))]) ?? ""
check(numberedNote.contains("the user drew 2 marks") && numberedNote.contains("- mark 2, screen 1: a line over the area from (0,680) to (80,680)") && numberedNote.contains("- mark 1, screen 2: a loop") && numberedNote.contains("the numbered orange lines are theirs"), "the note says how many marks there are and where each is")
check(ScreenSketchRules.promptNote(sketches: [StudentSketch(points: ring, displayFrame: laptop, drawnAt: Date(timeIntervalSinceNow: -600))], screens: [(laptop, CGSize(width: 1152, height: 720))]) == nil, "old marks are not sent")
check(!note.contains("—"), "no em dashes in the sketch note")
// Draw a line into a plain white JPEG and look at the pixel under it.
let white = CGContext(data: nil, width: 200, height: 100, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
white.setFillColor(CGColor(red: 1, green: 1, blue: 1, alpha: 1)); white.fill(CGRect(x: 0, y: 0, width: 200, height: 100))
let whiteJPEG = NSMutableData(); let jpegOut = CGImageDestinationCreateWithData(whiteJPEG, "public.jpeg" as CFString, 1, nil)!
CGImageDestinationAddImage(jpegOut, white.makeImage()!, nil); _ = CGImageDestinationFinalize(jpegOut)
let smallScreen = CGRect(x: 0, y: 0, width: 200, height: 100)
let underline = StudentSketch(points: [CGPoint(x: 20, y: 70), CGPoint(x: 100, y: 70), CGPoint(x: 180, y: 70)], displayFrame: smallScreen)
if let markedData = ScreenSketchRules.drawing([underline], ontoJPEG: whiteJPEG as Data, displayFrame: smallScreen),
   let markedImage = CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithData(markedData as CFData, nil)!, 0, nil) {
    var pixel = [UInt8](repeating: 0, count: 4)
    let probe = CGContext(data: &pixel, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
    // Screen y 70 from the bottom is pixel row 30 from the top; Core Graphics draws from the bottom.
    probe.draw(markedImage, in: CGRect(x: -100, y: -70, width: 200, height: 100))
    check(pixel[0] > 225 && pixel[1] > 85 && pixel[1] < 130 && pixel[2] < 60, "the stroke is drawn in the orange pen where it was made")
    check(markedImage.width == 200 && markedImage.height == 100, "the picture keeps its size")
} else { check(false, "a marked JPEG is made") }

// Shipped builds: Thambi Cloud is the only route, "Do it for me" is not shipped.
check(ThambiCloud.isEnabled, "Thambi Cloud always on")
check(ThambiCloud.serverAddress == ThambiCloud.builtInServer || !ThambiCloud.serverAddress.isEmpty, "server falls back to the built-in one")
check(!ThambiCloud.allowsServerOverride, "these tests are built like a shipped app")
check(ThambiCloud.resolvedServer(saved: "https://elsewhere.example", builtIn: "https://api.example.com", allowsOverride: false) == "https://api.example.com", "a saved address can't redirect a shipped build")
check(ThambiCloud.resolvedServer(saved: " http://127.0.0.1:8790 ", builtIn: "https://api.example.com", allowsOverride: true) == "http://127.0.0.1:8790", "a test build can use a local server")
check(ThambiCloud.resolvedServer(saved: "https://mine.example", builtIn: "", allowsOverride: false) == "https://mine.example" && ThambiCloud.resolvedServer(saved: "  ", builtIn: "https://api.example.com", allowsOverride: true) == "https://api.example.com" && ThambiCloud.resolvedServer(saved: nil, builtIn: "https://api.example.com", allowsOverride: true) == "https://api.example.com", "a private server's own address counts, an empty one never does")
check(!ThambiFeatures.computerControl && !ThambiSettings.computerControlEnabled, "Do it for me not shipped, even if an old setting said on")

// Type by voice: looked at again before every few characters
check(DictationTextInserter.reasonToStop(startedInApp: 10, appNow: 10, isSecureField: false) == nil, "typing goes on in the same app")
check(DictationTextInserter.reasonToStop(startedInApp: 10, appNow: 10, isSecureField: true) == .passwordField, "typing stops when a password field takes the keyboard")
check(DictationTextInserter.reasonToStop(startedInApp: 10, appNow: 11, isSecureField: false) == .movedAway && DictationTextInserter.reasonToStop(startedInApp: 10, appNow: nil, isSecureField: false) == .movedAway, "typing stops when another app comes to the front")
check(DictationTextInserter.reasonToStop(startedInApp: 10, appNow: 11, isSecureField: true) == .passwordField, "a password field is the reason given first")
check(DictationTextInserter.chunks(of: String(repeating: "a", count: 40)).allSatisfy { $0.utf16.count <= 16 }, "never more than 16 units between two looks")

// Invite sign-up
check(ThambiCloud.signupURL(server: "https://thambi.example")?.absoluteString == "https://thambi.example/v1/signup", "sign-up address")
check(ThambiCloud.signupURL(server: "http://example.com") == nil, "no sign-up over plain http to other machines")
check(ThambiCloud.normalizedInvite("inv abcd efgh jkmn") == "INV-ABCD-EFGH-JKMN" && ThambiCloud.normalizedInvite("ABCDEFGHJKMN") == "INV-ABCD-EFGH-JKMN", "invite codes normalised")
check(ThambiCloud.normalizedInvite("INV-ABCD-EFGH-JKL0") == nil && ThambiCloud.normalizedInvite("hello") == nil, "bad invite codes refused")
check(ThambiCloud.isPlausibleUsername("asha.k") && !ThambiCloud.isPlausibleUsername("A") && !ThambiCloud.isPlausibleUsername("has space"), "usernames")

// Screen privacy
check(ScreenPrivacy.isLeftOut(bundleID: "com.1password.1password", userList: []) && ScreenPrivacy.isLeftOut(bundleID: "com.apple.Passwords", userList: []), "password apps always left out")
check(ScreenPrivacy.isLeftOut(bundleID: "com.hdfc.bank", userList: ["com.hdfc.bank"]) && !ScreenPrivacy.isLeftOut(bundleID: "com.apple.Safari", userList: ["com.hdfc.bank"]) && !ScreenPrivacy.isLeftOut(bundleID: nil, userList: []), "the student's list")
check(ScreenPrivacy.isPrivateBrowserWindow(bundleID: "org.mozilla.firefox", title: "Gmail — Mozilla Firefox Private Browsing") && ScreenPrivacy.isPrivateBrowserWindow(bundleID: "com.microsoft.edgemac", title: "New tab - [InPrivate]"), "private browser windows")
check(!ScreenPrivacy.isPrivateBrowserWindow(bundleID: "com.apple.TextEdit", title: "Private notes") && !ScreenPrivacy.isPrivateBrowserWindow(bundleID: "org.mozilla.firefox", title: "Lecture 4 slides"), "ordinary windows kept")
// Safari names its private windows for screen readers, in the language it runs in.
let safari = "com.apple.Safari"
for name in ["Start Page, Private Browsing", "Net Banking, private browsing", "Private Browsing", "Startseite, „Privates Surfen“", "Privates Surfen", "हिन्दी समाचार, गोपनीय ब्राउज़िंग",
             "Página de inicio con navegación privada", "スタートページ、プライベートブラウズ", "起始页，无痕浏览", "起始頁面，「私密瀏覽」", "私密瀏覽", "\u{200F}صفحة البداية، التصفح الخاص", "\u{200F}התחלה, בגלישה פרטית",
             "ท่องเว็บแบบส่วนตัวเรื่องหน้าเริ่มต้น", "Início, Navegação Privada", "\u{200F}تصفح خاص", "גלישה פרטית", "Start Page, Private Browsing\u{200E}"] {
    check(ScreenPrivacy.isPrivateBrowserWindow(bundleID: safari, title: name), "a private Safari window: \(name)")
}
for name in ["", "Start Page", "Private Browsing in Safari - Apple Support", "What is private browsing", "Private notes", "Privat, Wikipedia", "Browsing", ","] {
    check(!ScreenPrivacy.isPrivateBrowserWindow(bundleID: safari, title: name), "an ordinary Safari window: \(name)")
}
check(!ScreenPrivacy.isPrivateBrowserWindow(bundleID: "com.apple.Notes", title: "Tips, Private Browsing") && !ScreenPrivacy.isPrivateBrowserWindow(bundleID: safari, title: nil), "only Safari's own windows")
let left = CGRect(x: 0, y: 25, width: 700, height: 800), right = CGRect(x: 700, y: 25, width: 700, height: 800), list = CGRect(x: 800, y: 80, width: 400, height: 300)
func leftOut(_ windows: [(UInt32, String?, CGRect)], _ named: [CGRect]) -> Set<UInt32> { ScreenPrivacy.privateSafariWindows(windows.map { .init(id: $0.0, title: $0.1, frame: $0.2) }, named: named) }
check(leftOut([(1, "Lecture 4", left), (2, "My bank", right), (3, nil, list)], []).isEmpty, "without a sign nothing is left out")
check(leftOut([(1, "Lecture 4", left), (2, "My bank", right), (3, nil, list)], [right.offsetBy(dx: 1, dy: 0)]) == [2, 3], "the window with that name, and the list that belongs to it")
check(leftOut([(1, "Lecture 4", left), (2, "My bank, Private Browsing", right), (3, "", list), (4, "Notes", list)], []) == [2, 3], "a name in the title is enough, and another window over it stays")
for other in [right.offsetBy(dx: 30, dy: 0), right.offsetBy(dx: 0, dy: 30), CGRect(x: 700, y: 25, width: 600, height: 800), CGRect(x: 700, y: 25, width: 700, height: 600)] {
    check(leftOut([(1, "Lecture 4", left), (2, "My bank", right)], [other]).isEmpty, "a name at another place is not this window: \(other)")
}
check(ScreenPrivacy.leftOutNote(count: 0).isEmpty && ScreenPrivacy.leftOutNote(count: 2).contains("2 private windows were left out") && !ScreenPrivacy.leftOutNote(count: 1).contains("—"), "left-out note")

// Thambi's voice: the model is pinned, and WAV levelling and reading are exact
check(PocketVoiceModel.source.scheme == "https" && PocketVoiceModel.source.host == "github.com" && PocketVoiceModel.sha256.count == 64, "voice model pinned to GitHub over HTTPS with a checksum")
check(PocketVoiceModel.files.contains("LICENSE") && PocketVoiceModel.modelFolder.path.hasSuffix("Thambi Voice/Models/" + PocketVoiceModel.folderName), "voice model folder")
let voiceSamples: [Float] = [0, 0.5, -0.5, 1, -1]
let voiceRead = PocketVoiceWav.monoSamples(fromWav: PocketVoiceWav.wavData(voiceSamples, sampleRate: 24_000))
check(voiceRead?.sampleRate == 24_000 && voiceRead?.samples.count == 5 && zip(voiceRead!.samples, voiceSamples).allSatisfy { abs($0 - $1) < 0.001 }, "voice WAV round trip")
let quiet: [Float] = (0..<1000).map { Float(sin(Double($0) / 10)) * 0.02 }
let leveled = PocketVoiceWav.leveled(quiet, targetRMS: 0.1, peakLimit: 0.9)
let leveledRMS = (leveled.reduce(0) { $0 + Double($1 * $1) } / Double(leveled.count)).squareRoot()
check(abs(leveledRMS - 0.1) < 0.005 && leveled.map(abs).max()! <= 0.9, "quiet voice brought to a normal level")
check(PocketVoiceWav.leveled([0, 0, 0], targetRMS: 0.1, peakLimit: 0.9) == [0, 0, 0] && PocketVoiceWav.monoSamples(fromWav: Data(count: 100)) == nil, "silence stays silent, junk is refused")
check(ThambiCloud.speechTokenURL(server: "https://thambi.example")?.absoluteString == "https://thambi.example/v1/speech/token", "speech token address")


// MARK: Crash reports
check(ThambiCrashScrub.isPlausibleDSN("https://0123456789abcdef0123456789abcdef@o12345.ingest.example.io/678"), "a Sentry address is accepted")
check(!ThambiCrashScrub.isPlausibleDSN("http://0123456789abcdef@o1.ingest.example.io/1") && !ThambiCrashScrub.isPlausibleDSN("https://o1.example.io/1") && !ThambiCrashScrub.isPlausibleDSN(nil), "anything else is refused")
check(ThambiCrashScrub.scrub("/Users/asha/Library/Application Support/Thambi/x.json") == "/Users/~/Library/Application Support/Thambi/x.json", "home folder name scrubbed")
check(ThambiCrashScrub.scrub(#"C:\Users\Asha Rao\AppData"#) == #"C:\Users\~\AppData"#, "Windows home folder scrubbed")
check(ThambiCrashScrub.scrub(#"D:\users\asha\x"#) == #"D:\Users\~\x"#, "lowercase users folder scrubbed")
check(ThambiCrashScrub.scrub("mail asha.rao@college.edu") == "mail <email>", "email scrubbed")
check(ThambiCrashScrub.scrub("t thb_" + String(repeating: "a", count: 43)) == "t thb_<token>", "access token scrubbed")
check(ThambiCrashScrub.scrub("k sk-or-v1-abcdef123456") == "k <key>", "API key scrubbed")
check(ThambiCrashScrub.scrub("c INV-ABCD-EFGH-JKLM") == "c <invite>", "invite scrubbed")
check(ThambiCrashScrub.scrub(String(repeating: "x", count: 50), maxLength: 10).count == 10, "length capped")
check(ThambiCrashScrub.scrub("/Users/Asha Rao/Documents/x") == "/Users/~/Documents/x", "home folder with a space scrubbed whole")
check(ThambiCrashScrub.scrub("/Volumes/Asha USB/notes.pdf") == "/Volumes/~/notes.pdf", "drive name scrubbed")
check(ThambiCrashScrub.scrub(#"\\ASHA-PC\share\x"#) == #"\\~\~\x"#, "network share scrubbed")
check(ThambiCrashScrub.keptExceptionValue("Signal 6, Code 0", mechanism: "signal") != nil && ThambiCrashScrub.keptExceptionValue("App hanging for at least 2000 ms.", mechanism: "AppHang") != nil, "signal and hang words kept")
check(ThambiCrashScrub.keptExceptionValue("EXC_BREAKPOINT > Fatal error: the answer was osmosis", mechanism: "mach") == nil && ThambiCrashScrub.keptExceptionValue("SIGABRT\nFatal error: osmosis", mechanism: "signal") == nil, "extra words after a system crash dropped")
check(ThambiCrashScrub.keptExceptionValue("EXC_BAD_ACCESS > KERN_INVALID_ADDRESS at 0x10", mechanism: "mach") == "EXC_BAD_ACCESS > KERN_INVALID_ADDRESS at 0x10", "system crash words kept")
check(ThambiCrashScrub.keptExceptionValue("Fatal error: the answer was photosynthesis", mechanism: "NSException") == nil && ThambiCrashScrub.keptExceptionValue("x", mechanism: nil) == nil, "other crash words dropped")

// MARK: The voice leaves the memory (the same rules as IdleModelTests.cs)
let tenMinutes = IdleModelRule.idleSeconds
check(tenMinutes == 600, "ten minutes, as on Windows")
var idle = IdleModelRule()
idle.began()
check(idle.ended(at: 0) == nil && idle.look(at: 9_999) == .nothing, "nothing is planned for a model that never loaded")
idle.began(); idle.loaded()
check(idle.ended(at: 100) == tenMinutes, "ten minutes after its last use somebody looks")
idle.began()
check(idle.ended(at: 400) == nil, "one look at a time")
check(idle.look(at: 100 + tenMinutes) == .again(inSeconds: 300), "each use starts the ten minutes again, and so does a key press")
check(idle.look(at: 400 + tenMinutes - 1) == .again(inSeconds: 1) && idle.look(at: 400 + tenMinutes) == .letGo, "then it goes")
idle.began()
check(idle.ended(at: 2_000) == nil && idle.look(at: 9_999) == .nothing, "it is gone until it is loaded again")
idle.began(); idle.loaded()
check(idle.ended(at: 10_000) == tenMinutes, "and then the ten minutes count again")

var spoken = IdleModelRule()
spoken.began()                          // An answer or a revision with many sentences...
spoken.began(); spoken.loaded()         // ...of which the first is made.
check(spoken.ended(at: 0) == nil && spoken.look(at: 7_200) == .nothing, "never while more sentences wait, however long")
spoken.began()
check(spoken.ended(at: 7_300) == nil && spoken.ended(at: 7_400) == tenMinutes, "the ten minutes begin with the last word")
spoken.began()                          // A sentence that is being made when somebody looks.
check(spoken.look(at: 7_400 + tenMinutes) == .nothing, "never while a sentence is being made")
check(spoken.ended(at: 8_100) == tenMinutes && spoken.look(at: 8_100 + tenMinutes) == .letGo, "after it the ten minutes begin again")

// MARK: Saved files
let savedFolder = FileManager.default.temporaryDirectory.appendingPathComponent("thambi-files-\(UUID().uuidString)")
let savedFile = savedFolder.appendingPathComponent("cards.json")
ThambiFiles.write(["a", "b"], to: savedFile)
check(ThambiFiles.load([String].self, from: savedFile) == ["a", "b"], "queued write is read back")
try? Data("[\"half a fi".utf8).write(to: savedFile)
check(ThambiFiles.load([String].self, from: savedFile) == nil && !FileManager.default.fileExists(atPath: savedFile.path), "damaged file is not loaded and is moved away")
let asideFiles = (try? FileManager.default.contentsOfDirectory(atPath: savedFolder.path)) ?? []
check(asideFiles.count == 1 && asideFiles[0].hasPrefix("cards.json.corrupt-"), "damaged file kept beside it for recovery")
check(ThambiFiles.load([String].self, from: savedFolder.appendingPathComponent("missing.json")) == nil && ((try? FileManager.default.contentsOfDirectory(atPath: savedFolder.path)) ?? []).count == 1, "a missing file is just empty")
try? FileManager.default.removeItem(at: savedFolder)

// MARK: A disk that takes no more
let fullFolder = FileManager.default.temporaryDirectory.appendingPathComponent("thambi-full-\(UUID().uuidString)/Practice")
let fullCards = fullFolder.appendingPathComponent("cards.json"), fullPlans = fullFolder.appendingPathComponent("plans.json")
func fill(_ isFull: Bool) { try! FileManager.default.setAttributes([.posixPermissions: isFull ? 0o500 : 0o700], ofItemAtPath: fullFolder.path) }
func afterSecondTry() { RunLoop.main.run(until: Date().addingTimeInterval(1.3)) }
var toldKinds: [ThambiFiles.Kind?] = []
let teller = NotificationCenter.default.addObserver(forName: ThambiFiles.lastSaveErrorChanged, object: nil, queue: nil) { toldKinds.append($0.object as? ThambiFiles.Kind) }
try! FileManager.default.createDirectory(at: fullFolder, withIntermediateDirectories: true)
fill(true)
ThambiFiles.write(["1"], to: fullCards)
ThambiFiles.waitForWrites()
check(ThambiFiles.lastSaveError == nil, "one failed save says nothing yet")
fill(false)
afterSecondTry()
check(ThambiFiles.lastSaveError == nil && toldKinds.isEmpty && ThambiFiles.read([String].self, from: fullCards) == ["1"], "it is tried once more by itself")
fill(true)
ThambiFiles.write(["1", "2"], to: fullCards)
ThambiFiles.write(["p"], to: fullPlans)
afterSecondTry()
check(ThambiFiles.lastSaveError == .plans && toldKinds.contains(.cards), "then it is said which kind could not be saved")
check(!ThambiFiles.finishWrites() && ThambiFiles.lastSaveError != nil, "trying again on a full disk changes nothing")
fill(false)
ThambiFiles.write(["1", "2", "3"], to: fullCards)
ThambiFiles.waitForWrites()
check(ThambiFiles.lastSaveError == nil && ThambiFiles.read([String].self, from: fullPlans) == ["p"] && ThambiFiles.read([String].self, from: fullCards) == ["1", "2", "3"], "the next save that works brings the others along, and nothing is said any more")
RunLoop.main.run(until: Date().addingTimeInterval(0.05))
check(toldKinds.last == .some(nil), "and the window is told")
fill(true)
ThambiFiles.write(["back"], to: fullPlans)
ThambiFiles.forgetUnsaved()
fill(false)
afterSecondTry()
check(ThambiFiles.finishWrites() && ThambiFiles.read([String].self, from: fullPlans) == ["p"], "what is erased is not saved again")
NotificationCenter.default.removeObserver(teller)
try? FileManager.default.removeItem(at: fullFolder.deletingLastPathComponent())
let kindFolder = URL(fileURLWithPath: "/T")
check(["Library/materials.json", "Practice/cards.json", "Practice/attempts.json", "Revisions/revisions.json", "Notes/Cells.md"].map { ThambiFiles.Kind(of: kindFolder.appendingPathComponent($0)) }
    == [.library, .cards, .mistakes, .other, .other], "a kind of file, never its name")

// MARK: Quitting for good
// Only harmless commands are run here: never pkill or tccutil.
func harmless(_ path: String, _ arguments: [String] = []) -> ThambiShutdown.Command { .init(description: path, executablePath: path, arguments: arguments) }
var quitStart = Date()
let quitSteps = await ThambiShutdown.run([harmless("/usr/bin/true"), harmless("/usr/bin/false"), harmless("/nowhere/none")] + (0..<4).map { _ in harmless("/bin/sleep", ["0.2"]) }, within: 5)
check(quitSteps.map(\.outcome) == [.succeeded, .failed, .failed] + Array(repeating: .succeeded, count: 4), "each command says how it went")
check(Date().timeIntervalSince(quitStart) < 0.7, "they run side by side: four of 0.2 s don't take 0.8 s")
quitStart = Date()
let slowSteps = await ThambiShutdown.run([harmless("/bin/sleep", ["2"]), harmless("/usr/bin/true")])
check(slowSteps.map(\.outcome) == [.stillRunning, .succeeded], "a slow one is left to finish by itself")
check((0.45..<0.9).contains(Date().timeIntervalSince(quitStart)), "all together get half a second")
check(ThambiShutdown.permissionCommands(forBundleIdentifier: "a.b").allSatisfy { $0.executablePath == "/usr/bin/tccutil" && $0.arguments.count == 3 && $0.arguments[0] == "reset" && $0.arguments[2] == "a.b" }, "only Thambi's own permissions are removed")
check(ThambiShutdown.helperCommands(matching: ["/a b/(c)"]).map(\.arguments) == [["-TERM", "-f", #"\/a b\/\(c\)"#]], "a path is matched literally")

// MARK: Connect phone
check(ThambiPhone.pairCodeURL(server: "https://api.dhelix.site")?.absoluteString == "https://api.dhelix.site/v1/devices/pair-code", "pair-code address")
check(ThambiPhone.deviceURL(server: "https://api.dhelix.site", id: 7)?.absoluteString == "https://api.dhelix.site/v1/devices/7", "device address")
check(ThambiPhone.deviceURL(server: "https://api.dhelix.site", id: 0) == nil, "no address for a bad device id")
check(ThambiPhone.pairCodeURL(server: "http://evil.example") == nil, "plain http server refused for pairing")
check(ThambiPhone.normalizedCode("abcde fghjk") == "ABCDE-FGHJK", "pair code tidied")
check(ThambiPhone.normalizedCode("ABCDE-FGHJ0") == nil && ThambiPhone.normalizedCode("ABCD") == nil, "confusable or short code refused")
let pairNow = Date(timeIntervalSince1970: 1_000_000)
let pairCode = ThambiPhone.pairCode(from: Data(#"{"code":"ABCDE-FGHJK","expires_in":300}"#.utf8), now: pairNow)
check(pairCode?.code == "ABCDE-FGHJK" && pairCode?.qrText == "thambi-pair:ABCDE-FGHJK", "pair code and QR text read")
check(pairCode?.expiresAt == pairNow.addingTimeInterval(300), "pair code lasts 5 minutes")
check(ThambiPhone.pairCode(from: Data(#"{"code":"ABCDE-FGHJK","expires_in":86400}"#.utf8), now: pairNow)?.expiresAt == pairNow.addingTimeInterval(300), "a longer lifetime is not trusted")
check(ThambiPhone.pairCode(from: Data(#"{"code":"<script>","expires_in":300}"#.utf8)) == nil, "a strange code is not shown")
check(ThambiPhone.pairCode(from: Data("not json".utf8)) == nil, "a broken answer is not shown")
check(ThambiPhone.countdownText(until: pairNow.addingTimeInterval(299.2), now: pairNow) == "5:00", "countdown rounds up")
check(ThambiPhone.countdownText(until: pairNow.addingTimeInterval(7), now: pairNow) == "0:07", "countdown seconds padded")
check(ThambiPhone.countdownText(until: pairNow.addingTimeInterval(-5), now: pairNow) == "0:00", "countdown stops at zero")
let deviceList = ThambiPhone.devices(from: Data(#"{"devices":[{"id":3,"name":"Pixel 8","platform":"android","last_seen":"2026-12-10T04:00:00.000Z","notifications":1},{"id":"x"},{"id":4,"name":"  ","platform":"ios","last_seen":null,"notifications":0}]}"#.utf8)) ?? []
check(deviceList.map(\.id) == [3, 4], "device rows read, bad row skipped")
check(deviceList.first?.hasNotifications == true && deviceList.first?.lastSeen != nil, "device notifications and last seen read")
check(deviceList.last?.name == "iPhone", "unnamed iPhone gets a name")
check(ThambiPhone.devices(from: Data("{}".utf8)) == nil, "answer without devices is not a list")
check(ThambiPhone.newlyConnected(before: [deviceList[0]], after: deviceList).map(\.id) == [4], "new phone noticed")
check(ThambiPhone.lastSeenText(nil) == "Not seen yet", "never seen")
check(ThambiPhone.lastSeenText(pairNow.addingTimeInterval(-30), now: pairNow) == "Active now", "seen just now")
check(ThambiPhone.lastSeenText(pairNow.addingTimeInterval(-5 * 60), now: pairNow) == "Active 5 min ago", "seen minutes ago")
check(ThambiPhone.lastSeenText(pairNow.addingTimeInterval(-3 * 3600), now: pairNow) == "Active 3 h ago", "seen hours ago")
check(ThambiPhone.lastSeenText(pairNow.addingTimeInterval(-3 * 86400), now: pairNow) == "Active 3 days ago", "seen days ago")

// MARK: The switch "Thambi can see my screen"

// What the saved text means. The same table is in windows/tests/Thambi.Core.Tests/ScreenEyeTests.cs:
// change both together.
let eyeNow = 1_800_000_000
let eyeOn = ScreenEye.Reading(state: .on, write: nil), eyeOff = ScreenEye.Reading(state: .off, write: nil)
let eyeOverdue = ScreenEye.Reading(state: .on, write: "on"), eyeDamaged = ScreenEye.Reading(state: .off, write: "off")
let eyeTable: [(stored: ScreenEye.Stored, isIntroduced: Bool, expected: ScreenEye.Reading)] = [
    // As saved.
    (.text("on"), true, eyeOn),
    (.text("off"), true, eyeOff),
    (.text("off-until:1800003600"), true, .init(state: .offUntil(1_800_003_600), write: nil)),
    (.text("off-until:1800000001"), true, .init(state: .offUntil(1_800_000_001), write: nil)),
    // The hour is over: on again, and saved as on.
    (.text("off-until:1800000000"), true, eyeOverdue),
    (.text("off-until:1799999999"), true, eyeOverdue),
    (.text("off-until:0"), true, eyeOverdue),
    // A day ahead is the most that can be true. Further ahead, nobody knows when the hour ends.
    (.text("off-until:1800086400"), true, .init(state: .offUntil(1_800_086_400), write: nil)),
    (.text("off-until:1800086401"), true, eyeDamaged),
    (.text("off-until:999999999999"), true, eyeDamaged),
    // Damaged: always off, and saved as off.
    (.text("off-until:99999999999999999999999999"), true, eyeDamaged),
    (.text("off-until:-5"), true, eyeDamaged),
    (.text("off-until:+1800003600"), true, eyeDamaged),
    (.text("off-until:01800003600"), true, eyeDamaged),
    (.text("off-until:1800003600.5"), true, eyeDamaged),
    (.text("off-until: 1800003600"), true, eyeDamaged),
    (.text("off-until:1800003600 "), true, eyeDamaged),
    (.text("off-until:\u{0967}\u{096E}\u{0966}\u{0966}\u{0966}\u{0966}\u{0969}\u{096C}\u{0966}\u{0966}"), true, eyeDamaged),
    (.text("off-until:soon"), true, eyeDamaged),
    (.text("off-until:"), true, eyeDamaged),
    (.text("off-until"), true, eyeDamaged),
    (.text("Off-Until:1800000000"), true, eyeDamaged),
    (.text(""), true, eyeDamaged),
    (.text("On"), true, eyeDamaged),
    (.text("ON"), true, eyeDamaged),
    (.text(" on"), true, eyeDamaged),
    (.text("on\n"), true, eyeDamaged),
    (.text("on please"), true, eyeDamaged),
    (.text("OFF"), true, eyeDamaged),
    (.text("true"), true, eyeDamaged),
    (.text("1"), true, eyeDamaged),
    (.text(String(repeating: "on", count: 50_000)), true, eyeDamaged),
    // First start with the switch: on. Something that is saved already still counts.
    (.missing, false, .init(state: .on, write: "on", introduces: true)),
    (.text("on"), false, .init(state: .on, write: nil, introduces: true)),
    (.text("off"), false, .init(state: .off, write: nil, introduces: true)),
    (.text("gibberish"), false, .init(state: .off, write: "off", introduces: true)),
    // Known here before, and gone: something removed it.
    (.missing, true, eyeDamaged),
    // Could not be asked: off for now, and nothing is written over what is there.
    (.unavailable, true, .init(state: .off, write: nil, isForNow: true)),
    (.unavailable, false, .init(state: .off, write: nil, isForNow: true)),
]
for row in eyeTable {
    let name: String
    if case .text(let text) = row.stored { name = "\"\(text.prefix(40))\"" } else { name = "\(row.stored)" }
    check(ScreenEye.read(row.stored, now: eyeNow, isIntroduced: row.isIntroduced) == row.expected, "screen switch: \(name)\(row.isIntroduced ? "" : ", first start")")
}
for state in [ScreenEye.State.on, .off, .offUntil(1_800_003_600)] {
    check(ScreenEye.read(.text(ScreenEye.text(for: state)), now: eyeNow, isIntroduced: true) == .init(state: state, write: nil), "saved and read back: \(state)")
}
check(ScreenEye.text(for: ScreenEye.offForAnHour(now: eyeNow)) == "off-until:1800003600", "an hour from now")
check(ScreenEye.seconds(Date(timeIntervalSince1970: 1_800_000_000.9)) == eyeNow, "whole seconds, rounded down")

// The clock while Thambi runs, with an hour that ends at 1,800,003,600.
let eyeHour = ScreenEye.State.offUntil(1_800_003_600)
check(ScreenEye.refreshed(eyeHour, now: 1_800_003_599) == nil, "still off a second before the end")
check(ScreenEye.refreshed(eyeHour, now: 1_800_003_600) == eyeOverdue, "on at the end of the hour")
check(ScreenEye.refreshed(eyeHour, now: 1_800_090_000) == eyeOverdue, "on when the end was missed, asleep for a day")
check(ScreenEye.refreshed(eyeHour, now: 1_799_998_200) == nil, "clock back half an hour: still off")
check(ScreenEye.refreshed(eyeHour, now: 1_799_917_200) == nil, "clock back to a day before the end: still off")
check(ScreenEye.refreshed(eyeHour, now: 1_799_917_199) == eyeDamaged, "clock back further: off until turned on")
check(ScreenEye.refreshed(.on, now: 0) == nil && ScreenEye.refreshed(.off, now: 4_000_000_000) == nil, "on and off don't depend on the clock")

check(ScreenEye.statusText(until: nil) == "Thambi can't see your screen" && ScreenEye.statusText(until: "") == "Thambi can't see your screen", "status")
check(ScreenEye.statusText(until: "4:35 pm") == "Thambi can't see your screen until 4:35 pm", "status with the time")

// Answering without a picture. The same cases are in ScreenEyeTests.cs.
let plans: [(isOpen: Bool, taken: Int, left: Int?, send: Int, missing: MissingPicture?)] = [
    (true, 2, nil, 2, nil), (true, 2, 25, 2, nil), (true, 2, 1, 1, nil), (true, 2, 0, 0, .usedUp), (true, 2, -3, 0, .usedUp), (true, 1, nil, 1, nil),
    (false, 0, nil, 0, .eyeClosed), (false, 2, 25, 0, .eyeClosed), (false, 2, 0, 0, .eyeClosed),
]
for row in plans {
    check(MissingPicture.plan(isEyeOpen: row.isOpen, picturesTaken: row.taken, uploadsLeft: row.left) == .init(picturesToSend: row.send, missing: row.missing),
          "pictures to send: open \(row.isOpen), taken \(row.taken), left \(row.left.map(String.init) ?? "?")")
}
let closedNote = MissingPicture.eyeClosed.promptNote
check(closedNote == "\n\n(no screenshot this time: i switched off \"Thambi can see my screen\", so you can't see my screen at all. answer from my words alone. don't guess what is on the screen, and don't use [POINT] or [MARK] tags. if my question needs the screen, say so in one short sentence and tell me the switch \"Thambi can see my screen\" is in the menu bar. only i can turn it on.)", "what the AI is told while the eye is closed")
check(MissingPicture.usedUp.promptNote == ThambiCloud.withoutScreenPromptNote, "what the AI is told when today's pictures are used up")
check(MissingPicture.eyeClosed.spokenNote(isClosedLineSaid: false) == "I can't see your screen right now, so I'll answer from what you said. ", "said the first time")
check(MissingPicture.eyeClosed.spokenNote(isClosedLineSaid: true) == nil, "not said again")
check(MissingPicture.usedUp.spokenNote(isClosedLineSaid: true) == ThambiCloud.withoutScreenSpokenNote, "used-up pictures are said each time")
check(MissingPicture.note(forWords: "what is TCP", missing: nil, sketchNote: nil) == "", "an ordinary question gets no note")
check(MissingPicture.note(forWords: "what is this", missing: nil, sketchNote: "\n\n(marks)") == "\n\n(marks)", "the student's marks go with the picture")
check(MissingPicture.note(forWords: "what is this", missing: .usedUp, sketchNote: "\n\n(marks)") == ThambiCloud.withoutScreenPromptNote, "no picture, no marks")
check(MissingPicture.note(forWords: "what is this", missing: .eyeClosed, sketchNote: "\n\n(marks)") == closedNote, "closed eye, no marks")
check(MissingPicture.note(forWords: "turn off the screen eye", missing: nil, sketchNote: nil) == ScreenEye.switchPromptNote, "asked to switch off: only told where the switch is")
check(MissingPicture.note(forWords: "turn on the screen eye", missing: .eyeClosed, sketchNote: nil) == closedNote, "asked to switch on: the closed note says it already")
for words in ["turn off the screen eye", "Turn the screen eye off.", "switch off your eyes", "switch my screen sharing off", "turn off screen access", "please stop looking at my screen",
              "don't look at my screen", "don\u{2019}t read my screen", "do not watch the screen", "never capture my screen", "close your eyes", "Open your eyes"] {
    check(ScreenEye.asksAboutTheSwitch(words), "about the switch: \(words)")
}
for words in ["", "look at my screen", "what is on my screen", "can you see this", "turn off the stove", "how do i turn on dark mode", "turn screenshots into notes", "explain eye anatomy",
              "stop explaining", "what does the screen reader do", "read my screen to me"] {
    check(!ScreenEye.asksAboutTheSwitch(words), "not about the switch: \(words)")
}
for text in [ScreenEye.title, ScreenEye.closedStatus, ScreenEye.offForAnHourTitle, ScreenEye.offUntilTurnedOnTitle, ScreenEye.cannotOperateLine, ScreenEye.switchPromptNote, closedNote] {
    check(!text.contains("\u{2014}") && !text.contains("!"), "plain words: \(text.prefix(40))")
}

// The switch while Thambi runs. Kept in variables here, never in the real Keychain or settings.
@MainActor final class FakeEyeStorage: ScreenEyeStorage {
    var saved: ScreenEye.Stored = .missing
    var canSave = true
    var writes: [String] = []
    var isIntroduced = false
    var unsavedOff: String?
    var isClosedLineSaid = false
    func readText() -> ScreenEye.Stored { saved }
    func writeText(_ text: String) -> Bool {
        guard canSave else { return false }
        writes.append(text)
        saved = .text(text)
        return true
    }
}
/// OpenDocumentReader asks the app's own switch; here it is one that is closed.
extension ScreenEyeControl {
    static let shared: ScreenEyeControl = {
        let storage = FakeEyeStorage()
        storage.saved = .text("off")
        storage.isIntroduced = true
        return ScreenEyeControl(storage: storage)
    }()
}
MainActor.assumeIsolated {
    final class Clock { var seconds = 1_800_000_000 }
    @MainActor func start(_ storage: FakeEyeStorage, _ clock: Clock) -> ScreenEyeControl {
        ScreenEyeControl(storage: storage, now: { Date(timeIntervalSince1970: TimeInterval(clock.seconds)) })
    }
    @MainActor func isRefused(_ eye: ScreenEyeControl) -> Bool { do { try eye.requireOpen(); return false } catch { return error is ScreenEye.Closed } }

    let clock = Clock(), storage = FakeEyeStorage()
    var eye = start(storage, clock)
    check(eye.state == .on && eye.isOpenNow() && !isRefused(eye) && storage.writes == ["on"] && storage.isIntroduced, "first start: on, saved, known from now on")
    eye.studentTurnedOff(forAnHour: false)
    check(eye.state == .off && eye.isClosed && isRefused(eye) && storage.writes.last == "off", "switched off: refused at once and saved")
    clock.seconds += 10 * 86_400
    eye = start(storage, clock)
    check(eye.state == .off && isRefused(eye), "still off after a restart days later")
    eye.studentTurnedOn()
    check(eye.isOpenNow() && storage.writes.last == "on", "the student turned it on")

    eye.studentTurnedOff(forAnHour: true)
    let end = clock.seconds + 3_600
    check(eye.state == .offUntil(end) && storage.writes.last == "off-until:\(end)", "off for an hour")
    clock.seconds = end - 1
    eye = start(storage, clock)
    check(eye.state == .offUntil(end) && isRefused(eye), "the hour goes on after a restart")
    clock.seconds = end
    check(eye.isOpenNow() && eye.state == .on && storage.writes.last == "on", "on by itself when asked after the hour")
    clock.seconds = end - 1_800
    check(start(storage, clock).isOpenNow(), "setting the clock back doesn't close it again")
    eye.studentTurnedOff(forAnHour: true)
    clock.seconds += 3_600
    eye.timerTicked()
    check(eye.state == .on, "the eyes open by themselves, without a question")
    eye.studentTurnedOff(forAnHour: true)
    clock.seconds -= 3 * 86_400
    eye.timerTicked()
    check(eye.state == .off && storage.writes.last == "off", "clock set back by days: off until turned on")

    // Said once each time it is switched off.
    eye.studentTurnedOn()
    eye.closedLineWasSaid()
    check(!eye.isClosedLineSaid, "nothing to say while it is on")
    eye.studentTurnedOff(forAnHour: true)
    check(!eye.isClosedLineSaid, "said with the next answer")
    eye.closedLineWasSaid()
    check(eye.isClosedLineSaid && start(storage, clock).isClosedLineSaid, "not said again, also after a restart")
    eye.studentTurnedOff(forAnHour: false)
    check(eye.isClosedLineSaid, "another kind of off is not a new switch-off")
    eye.studentTurnedOn()
    eye.studentTurnedOff(forAnHour: false)
    check(!eye.isClosedLineSaid, "said again after on and off")

    // Removed or damaged behind the student's back.
    storage.saved = .missing
    eye = start(storage, clock)
    check(eye.state == .off && storage.saved == .text("off"), "removed: off, and saved as off")
    storage.saved = .text("ON")
    check(start(storage, clock).state == .off && storage.saved == .text("off"), "damaged: off, and saved as off")

    // A Keychain that can't be asked.
    storage.saved = .unavailable
    storage.writes = []
    eye = start(storage, clock)
    check(eye.state == .off && isRefused(eye) && storage.writes.isEmpty, "locked: off for now, nothing written")
    storage.saved = .text("on")
    check(isRefused(eye), "asking for a picture doesn't ask the Keychain")
    eye.timerTicked()
    check(eye.isOpenNow() && storage.writes.isEmpty, "open again once the Keychain answers")
    storage.saved = .unavailable
    eye = start(storage, clock)
    for _ in 0..<50 { eye.timerTicked() }
    storage.saved = .text("on")
    eye.timerTicked()
    check(eye.state == .off, "a Keychain that keeps saying no is not asked for ever")
    eye.studentTurnedOn()
    check(eye.isOpenNow(), "and the student can still turn it on")

    // A choice that can't be saved.
    storage.saved = .text("on")
    storage.canSave = false
    eye = start(storage, clock)
    eye.studentTurnedOff(forAnHour: false)
    check(eye.state == .off && storage.saved == .text("on") && storage.unsavedOff == "off", "an off that can't be saved is remembered")
    eye = start(storage, clock)
    check(eye.state == .off && isRefused(eye), "and still counts after a restart")
    storage.canSave = true
    eye.timerTicked()
    check(storage.saved == .text("off") && storage.unsavedOff == nil, "and is saved as soon as that works")
    for text in ["on", "off-until:\(clock.seconds - 1)"] {
        storage.saved = .text("off")
        storage.unsavedOff = text
        check(start(storage, clock).state == .off, "a setting can't open the eye: \(text)")
        check(storage.unsavedOff == nil, "and is dropped: \(text)")
    }
    storage.saved = .text("on")
    storage.unsavedOff = "nonsense"
    check(start(storage, clock).state == .off, "a strange setting closes it")
    storage.canSave = false
    storage.saved = .text("off")
    storage.unsavedOff = "off"
    eye = start(storage, clock)
    eye.studentTurnedOn()
    check(eye.isOpenNow() && storage.unsavedOff == nil, "turned on, but not saved")
    check(start(storage, clock).state == .off, "then the next start is off: the safe side")
    storage.canSave = true

    let fresh = FakeEyeStorage()
    fresh.canSave = false
    check(start(fresh, clock).state == .on && !fresh.isIntroduced, "first start that can't save: on, and still a first start next time")

    // Erase everything.
    storage.saved = .text("on")
    storage.unsavedOff = nil
    eye = start(storage, clock)
    eye.studentTurnedOff(forAnHour: true)
    eye.forget()
    storage.writes = []
    clock.seconds += 7_200
    eye.timerTicked()
    eye.studentTurnedOn()
    eye.closedLineWasSaid()
    check(!eye.isOpenNow() && storage.writes.isEmpty, "after Erase nothing is written any more")

    // The PDF in front is part of the screen.
    check(OpenDocumentReader.frontmostPDFFileURL() == nil, "no reading the PDF in front while it is off")
}

// A key file never brings the switch.
let keyFile = ThambiKeychain.keysInFile("ASSEMBLYAI_API_KEY=a\nTHAMBI_SCREEN_EYE=on\n THAMBI_SCREEN_EYE = on\nTHAMBI_CLOUD_TOKEN = t=1\nOPENROUTER_API_KEY=x\nnonsense\nASSEMBLYAI_API_KEY=")
check(keyFile.map(\.name) == [.assemblyAI, .thambiCloud] && keyFile.map(\.value) == ["a", "t=1"], "a key file brings keys, never the screen switch")
check(ThambiKeychain.KeyName.allCases.contains(.savedScreenEye), "Erase removes the switch with the keys")

// The source itself. Only one file may look at the screen, and only the panel may change the switch.
let sourceFolder = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("leanring-buddy")
let sources: [(file: String, code: String)] = ((try? FileManager.default.contentsOfDirectory(at: sourceFolder, includingPropertiesForKeys: nil)) ?? [])
    .filter { $0.pathExtension == "swift" }
    .map { url in
        let lines = ((try? String(contentsOf: url, encoding: .utf8)) ?? "").split(separator: "\n", omittingEmptySubsequences: false)
        // Without comments, which may well name these things.
        return (url.lastPathComponent, lines.map { $0.replacingOccurrences(of: #"(^|\s)//.*$"#, with: "", options: .regularExpression) }.joined(separator: "\n"))
    }
func files(using pattern: String) -> Set<String> {
    Set(sources.filter { $0.code.range(of: pattern, options: .regularExpression) != nil }.map(\.file))
}
check(sources.count > 80, "the source is there to read")
check(files(using: #"SCScreenshotManager|SCShareableContent|SCStream\(|SCContentSharingPicker|SCRecordingOutput|CGWindowListCreateImage|CGDisplayCreateImage|CGDisplayStream|AVCaptureScreenInput|screencapture\b"#)
      == ["CompanionScreenCaptureUtility.swift"], "only one file looks at the screen")
check(files(using: #"studentTurned(On|Off)"#) == ["ScreenEyeControl.swift", "CompanionPanelView.swift", "PrivateModeParts.swift"], "only the panel and private mode's own switch change it")
check(files(using: #"\.savedScreenEye\b"#) == ["ScreenEyeStorage.swift", "ThambiKeychain.swift"], "only its own storage touches the saved switch")
check(files(using: "kAXDocumentAttribute") == ["OpenDocumentReader.swift", "ComputerControlAgent.swift"], "only the PDF reader and computer control ask what is open in front")
let lookingFunctions = (sources.first { $0.file == "CompanionScreenCaptureUtility.swift" }?.code ?? "").components(separatedBy: "static func ").filter { $0.contains("SCShareableContent") }
check(lookingFunctions.count == 2, "taking the pictures, and checking the permission")
for function in lookingFunctions {
    let refusal = function.range(of: "try ScreenEyeControl.shared.requireOpen()"), look = function.range(of: "SCShareableContent")
    check(refusal != nil && look != nil && refusal!.lowerBound < look!.lowerBound, "\(function.prefix(while: { $0 != "(" })) asks the switch before it looks")
}

// MARK: What goes along with a question (Tests/core/ask.swift)
checkAnthropicRequest()
checkAskHistory()
checkAskScreens()
checkAskPassages()
checkCutOffAnswers()
checkAheadOfTime()
checkAnswerOpening()

checkLocalAnswers()

print(failures == 0 ? "ALL \(passes) PASSED" : "\(failures) FAILED, \(passes) passed")
exit(failures == 0 ? 0 : 1)
