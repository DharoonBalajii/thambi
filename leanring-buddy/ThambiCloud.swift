//
//  ThambiCloud.swift
//  leanring-buddy
//
//  Thambi Cloud: instead of the student's own OpenRouter key, answers go through the Thambi
//  server (thambi-proxy), which holds the key, checks a personal access token and a daily
//  allowance, and keeps only token counts. It is the only way Thambi answers: shipped builds have
//  no own-key mode and no on-device mode. Nothing is sent until the student has entered the
//  access token they were given.
//
//  The server offers Haiku 5.5 and DeepSeek V4 Flash 0731. DeepSeek takes the place the stronger
//  model has with your own key, and reads text only: the server answers anything with a
//  screenshot or PDF with Haiku and names the model that answered in `x-thambi-model`.
//
//  Pure Foundation, no UI, so it can be unit-tested on its own.
//

import Foundation

nonisolated enum ThambiCloud {
    static let haikuModelID = "anthropic/claude-haiku-5.5"
    static let deepSeekModelID = "deepseek/deepseek-v4-flash-0731"
    /// The response header the server uses to say which model answered.
    static let answeredModelHeader = "x-thambi-model"

    // MARK: - Settings (UserDefaults; the token itself lives in the Keychain)

    private static let serverKey = "thambiCloudServer"
    static let changedNotification = Notification.Name("ThambiCloudChanged")

    /// Thambi Cloud is the only route for answers. Kept as a name so callers read clearly.
    static let isEnabled = true

    /// The Thambi server's address, built into the app, so students never type one. To move the
    /// server to another domain, change this one line and ship a new build.
    static let builtInServer = "https://api.dhelix.site"

    static var serverAddress: String {
        get {
            resolvedServer(saved: UserDefaults.standard.string(forKey: serverKey), builtIn: builtInServer, allowsOverride: allowsServerOverride)
        }
        set {
            UserDefaults.standard.set(newValue, forKey: serverKey)
            NotificationCenter.default.post(name: changedNotification, object: nil)
        }
    }

    /// Only a build made for testing can be pointed at another server. A shipped build ignores a
    /// saved address, so another app on this Mac can't send the access token and the screenshots
    /// somewhere else by changing Thambi's settings.
    #if DEBUG
    static let allowsServerOverride = true
    #else
    static let allowsServerOverride = false
    #endif

    /// The server to talk to. Without a built-in address (a privately run server) the saved one is
    /// the only one there is, so it counts in every build.
    static func resolvedServer(saved: String?, builtIn: String, allowsOverride: Bool) -> String {
        let saved = saved?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        guard !saved.isEmpty, allowsOverride || builtIn.isEmpty else { return builtIn }
        return saved
    }

    // MARK: - Rules

    /// The messages endpoint for a server address, or nil if the address is not acceptable.
    /// Only https is allowed, except plain http to this Mac itself (an SSH tunnel while testing),
    /// so a token is never sent unencrypted over a network.
    static func messagesURL(server: String) -> URL? {
        var text = server.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty, text.count <= 200 else { return nil }
        if !text.contains("://") { text = "https://" + text }
        while text.hasSuffix("/") { text.removeLast() }
        guard var components = URLComponents(string: text),
              let scheme = components.scheme?.lowercased(),
              let host = components.host?.lowercased(), !host.isEmpty,
              components.user == nil, components.password == nil,
              components.query == nil, components.fragment == nil else { return nil }
        let isThisMac = host == "localhost" || host == "127.0.0.1" || host == "::1"
        guard scheme == "https" || (scheme == "http" && isThisMac) else { return nil }
        // Accept the bare server, or the full endpoint pasted by mistake.
        var path = components.path
        if path.hasSuffix("/v1/messages") { path.removeLast("/v1/messages".count) }
        components.path = path + "/v1/messages"
        return components.url
    }

    /// The sign-up endpoint (invite codes) for a server address.
    static func signupURL(server: String) -> URL? { endpointURL(server: server, path: "/v1/signup") }

    /// Signing in with a Thambi account: the app trades its account sign-in for an access token.
    static func accountTokenURL(server: String) -> URL? { endpointURL(server: server, path: "/v1/account/token") }

    /// The student's own limits and what is left today (no AI call, nothing counted).
    static func meURL(server: String) -> URL? { endpointURL(server: server, path: "/v1/me") }

    /// Another endpoint on the same server, with the same address rules as `messagesURL`.
    static func endpointURL(server: String, path: String) -> URL? {
        guard let messages = messagesURL(server: server) else { return nil }
        return URL(string: String(messages.absoluteString.dropLast("/v1/messages".count)) + path)
    }

    // MARK: - Thambi accounts

    /// What the server said to an account sign-in.
    enum AccountReply: Equatable {
        /// Connected: the access token goes to the Keychain, the username is shown.
        case connected(name: String, token: String, isNewAccount: Bool)
        /// First time for this account: it needs an invite code (and a username) once.
        case needsInvite
        /// The account sign-in has ended; sign in again.
        case signInAgain
        /// Anything else, in words for the student.
        case problem(String)
    }

    static func accountReply(status: Int, body: Data) -> AccountReply {
        let json = try? JSONSerialization.jsonObject(with: body) as? [String: Any]
        if status == 200 {
            guard let name = json?["name"] as? String, isPlausibleUsername(name),
                  let token = json?["token"] as? String, isPlausibleToken(token) else {
                return .problem("The server sent an answer Thambi can't read.")
            }
            return .connected(name: name, token: token, isNewAccount: json?["new_account"] as? Bool ?? false)
        }
        let error = json?["error"] as? [String: Any]
        let type = error?["type"] as? String
        if status == 403, type == "invite_required" { return .needsInvite }
        if status == 401 { return .signInAgain }
        if let message = error?["message"] as? String, !message.isEmpty { return .problem(String(message.prefix(160))) }
        return .problem("The server said no (\(status)).")
    }

    /// A student's daily limits, from `GET /v1/me`.
    struct DailyLimits: Equatable {
        var questionsPerDay: Int
        var picturesPerDay: Int
        var questionsLeft: Int
        var picturesLeft: Int
    }

    static func dailyLimits(fromMe body: Data) -> DailyLimits? {
        guard let json = try? JSONSerialization.jsonObject(with: body) as? [String: Any],
              let limits = json["limits"] as? [String: Any], let left = json["left"] as? [String: Any],
              let questions = limits["questions_per_day"] as? Int, let pictures = limits["uploads_per_day"] as? Int,
              let questionsLeft = left["questions"] as? Int, let picturesLeft = left["uploads"] as? Int,
              [questions, pictures, questionsLeft, picturesLeft].allSatisfy({ (0...100_000).contains($0) }) else { return nil }
        return DailyLimits(questionsPerDay: questions, picturesPerDay: pictures, questionsLeft: questionsLeft, picturesLeft: picturesLeft)
    }

    /// "50 questions and 25 pictures a day. 47 questions and 22 pictures left today."
    static func dailyLimitsText(_ limits: DailyLimits) -> String {
        func count(_ n: Int, _ one: String, _ many: String) -> String { "\(n) \(n == 1 ? one : many)" }
        return "\(count(limits.questionsPerDay, "question", "questions")) and \(count(limits.picturesPerDay, "picture", "pictures")) a day. "
            + "\(count(limits.questionsLeft, "question", "questions")) and \(count(limits.picturesLeft, "picture", "pictures")) left today."
    }

    /// The spoken-question token endpoint (AssemblyAI tokens handed out by the server).
    static func speechTokenURL(server: String) -> URL? {
        guard let messages = messagesURL(server: server) else { return nil }
        return URL(string: String(messages.absoluteString.dropLast("/v1/messages".count)) + "/v1/speech/token")
    }

    /// "inv abcd efgh jklm" and "INV-ABCD-EFGH-JKLM" both become the latter. Nil when it can't be one.
    static func normalizedInvite(_ raw: String) -> String? {
        var plain = raw.uppercased().filter { !$0.isWhitespace && $0 != "-" }
        if plain.hasPrefix("INV") { plain.removeFirst(3) }
        let allowed = Set("ABCDEFGHJKLMNPQRSTUVWXYZ23456789")
        guard plain.count == 12, plain.allSatisfy({ allowed.contains($0) }) else { return nil }
        let chars = Array(plain)
        return "INV-" + String(chars[0..<4]) + "-" + String(chars[4..<8]) + "-" + String(chars[8..<12])
    }

    static func isPlausibleUsername(_ name: String) -> Bool {
        name.range(of: #"^[a-z0-9._-]{2,30}$"#, options: .regularExpression) != nil
    }

    /// Why an address is refused, in words for the settings row; nil when it is fine.
    static func addressProblem(_ server: String) -> String? {
        let text = server.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.isEmpty { return "Enter the server's address." }
        if messagesURL(server: text) != nil { return nil }
        if text.lowercased().hasPrefix("http://") { return "Use https. Plain http is allowed only for this Mac (localhost)." }
        return "That isn't a server address."
    }

    /// Access tokens made by `thambi-admin add` look like "thb_" and 43 URL-safe characters.
    static func isPlausibleToken(_ token: String) -> Bool {
        guard token.hasPrefix("thb_"), (30...100).contains(token.count) else { return false }
        let allowed = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_")
        return token.dropFirst(4).unicodeScalars.allSatisfy { allowed.contains($0) }
    }

    /// The model field sent to the server. Only the server's owner chooses which model answers
    /// (`thambi-admin model`); the server ignores this field, and `x-thambi-model` says who answered.
    static func serverModel(for requestedModel: String) -> String { haikuModelID }

    /// What to tell the student when an answer failed. `detail` is the error's description,
    /// "API Error (429): {json}"; the server's own limit messages are fixed sentences, so they are
    /// shown as they are (capped). Nothing here comes from the AI's answer.
    static func errorText(code: Int, detail: String, isCloud: Bool) -> String {
        if isCloud {
            if code == 401 { return "Thambi Cloud isn't set up, or didn't accept your access token. Check it in the menu bar panel." }
            if code == 429 || code == 503 || code == 413, let message = serverMessage(in: detail) { return message }
            if code == 429 { return "Thambi Cloud is limiting questions right now. Try again in a minute." }
        } else if code == 401 {
            return "Thambi Cloud isn't set up yet. Add your invite code in the menu bar panel."
        }
        return "Couldn't reach the AI service. Check your internet and try again."
    }

    static func serverMessage(in detail: String) -> String? {
        guard let start = detail.firstIndex(of: "{"),
              let data = String(detail[start...]).data(using: .utf8),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let error = json["error"] as? [String: Any],
              let message = error["message"] as? String,
              !message.isEmpty else { return nil }
        return String(message.prefix(160))
    }

    /// A short name for the model picker.
    static func strongModelName(isCloud: Bool) -> String { isCloud ? "DeepSeek" : "Sonnet" }

    // MARK: - Today's allowance
    //
    // Each student may ask a set number of questions a day and send a set number of pictures
    // (screenshots and PDF pages). Every answer's headers say what is left; the app keeps the last
    // numbers for the server's day, which ends at midnight in India.

    static let questionsLeftHeader = "x-thambi-questions-left"
    static let uploadsLeftHeader = "x-thambi-uploads-left"
    static let allowanceChangedNotification = Notification.Name("ThambiCloudAllowanceChanged")
    private static let allowanceKey = "thambiCloudAllowance"

    struct Allowance: Equatable {
        var questionsLeft: Int?
        var uploadsLeft: Int?
    }

    /// The server's day, "2026-12-02", in India time.
    static func serverDay(_ date: Date = Date()) -> String {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "Asia/Kolkata") ?? TimeZone(secondsFromGMT: 19_800)!
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", parts.year ?? 0, parts.month ?? 0, parts.day ?? 0)
    }

    /// A count from a header: a whole number from 0 to 100,000, anything else is ignored.
    static func headerCount(_ text: String?) -> Int? {
        guard let text, let value = Int(text.trimmingCharacters(in: .whitespaces)), (0...100_000).contains(value) else { return nil }
        return value
    }

    /// What the server last said is left today; nil before the first answer of the day.
    static func allowanceToday(now: Date = Date(), defaults: UserDefaults = .standard) -> Allowance? {
        guard let saved = defaults.dictionary(forKey: allowanceKey), saved["day"] as? String == serverDay(now) else { return nil }
        let allowance = Allowance(questionsLeft: saved["questions"] as? Int, uploadsLeft: saved["uploads"] as? Int)
        return allowance.questionsLeft == nil && allowance.uploadsLeft == nil ? nil : allowance
    }

    /// Keeps what an answer's headers said is left. A number missing from these headers keeps the
    /// last one heard today.
    static func recordAllowance(questionsLeft: Int?, uploadsLeft: Int?, now: Date = Date(), defaults: UserDefaults = .standard) {
        guard questionsLeft != nil || uploadsLeft != nil else { return }
        let previous = allowanceToday(now: now, defaults: defaults)
        var saved: [String: Any] = ["day": serverDay(now)]
        if let questions = questionsLeft ?? previous?.questionsLeft { saved["questions"] = questions }
        if let uploads = uploadsLeft ?? previous?.uploadsLeft { saved["uploads"] = uploads }
        defaults.set(saved, forKey: allowanceKey)
        DispatchQueue.main.async { NotificationCenter.default.post(name: allowanceChangedNotification, object: nil) }
    }

    /// For the panel: "12 questions and 4 pictures left today".
    static func allowanceText(_ allowance: Allowance) -> String? {
        func count(_ n: Int, _ one: String, _ many: String) -> String { "\(n) \(n == 1 ? one : many)" }
        switch (allowance.questionsLeft, allowance.uploadsLeft) {
        case let (questions?, uploads?): return "\(count(questions, "question", "questions")) and \(count(uploads, "picture", "pictures")) left today"
        case let (questions?, nil): return "\(count(questions, "question", "questions")) left today"
        case let (nil, uploads?): return "\(count(uploads, "picture", "pictures")) left today"
        default: return nil
        }
    }

    /// How many screenshots to send with a spoken question: all while enough pictures are left,
    /// otherwise as many as are left (the screen with the pointer comes first), none once used up.
    static func picturesToSend(available: Int, uploadsLeft: Int?) -> Int {
        guard let uploadsLeft else { return available }
        return max(0, min(available, uploadsLeft))
    }

    /// The server refused only because of today's pictures, so the same question without them works.
    static func isUploadAllowanceError(_ error: Error) -> Bool {
        let error = error as NSError
        return error.code == 429 && error.localizedDescription.contains("upload_allowance_error")
    }

    /// Added to a spoken question that goes without the screen.
    static let withoutScreenPromptNote = "\n\n(no screenshot this time: today's screenshots are used up. answer from my words alone, and don't point at anything on the screen.)"
    /// Said before that answer, so the student knows why Thambi can't see the screen.
    static let withoutScreenSpokenNote = "Today's screenshots are used up, so I can't see your screen. "

    /// What to say aloud when a spoken question failed. The server's limit messages are fixed
    /// sentences and are read as they are; anything else gets the usual apology.
    static func spokenErrorText(for error: Error) -> String {
        let error = error as NSError
        if error.domain == "ClaudeAPI", error.code == 401 {
            return "Thambi Cloud didn't accept your access token. Check it in the menu bar panel."
        }
        if error.domain == "ClaudeAPI", [413, 429, 503].contains(error.code), let message = serverMessage(in: error.localizedDescription) {
            return message.replacingOccurrences(of: "midnight IST", with: "midnight, India time")
        }
        return "Sorry, I couldn't get an answer just now. Please try again."
    }
}
