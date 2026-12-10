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
check(!ThambiCloud.isPlausibleToken("sk-or-v1-abcdefabcdefabcdefabcdefabcdef"), "an OpenRouter key is not a cloud token")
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
check(note.contains("screen 2: a loop around the area") && note.contains("amber") && !note.contains("screen 1:"), "the note names the right screen and shape")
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
    check(pixel[0] > 200 && pixel[1] > 120 && pixel[1] < 210 && pixel[2] < 90, "the stroke is drawn in amber where it was made")
    check(markedImage.width == 200 && markedImage.height == 100, "the picture keeps its size")
} else { check(false, "a marked JPEG is made") }

// Shipped builds: Thambi Cloud is the only route, "Do it for me" is not shipped.
check(ThambiCloud.isEnabled, "Thambi Cloud always on")
check(ThambiCloud.serverAddress == ThambiCloud.builtInServer || !ThambiCloud.serverAddress.isEmpty, "server falls back to the built-in one")
check(!ThambiFeatures.computerControl && !ThambiSettings.computerControlEnabled, "Do it for me not shipped, even if an old setting said on")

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

print(failures == 0 ? "ALL \(passes) PASSED" : "\(failures) FAILED, \(passes) passed")
exit(failures == 0 ? 0 : 1)
