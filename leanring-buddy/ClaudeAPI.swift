//
//  ClaudeAPI.swift
//  Claude API Implementation with streaming support
//

import Foundation

/// Claude API helper with streaming for progressive text display.
class ClaudeAPI {

    var model: String
    /// What this helper answers, for the on-device usage counts on the Admin page.
    let purpose: ThambiUsage.Kind
    private let session: NetworkSession
    /// Token counts of the most recent answer (for the log and for cost checks). Counts only, no content.
    private(set) var lastTokenUsage = TokenUsage()
    /// When the server was last spoken to, on a clock that runs on while the Mac sleeps.
    private var lastContact: ContinuousClock.Instant?

    struct TokenUsage: Equatable {
        var inputTokens = 0
        var cachedInputTokens = 0
        var cacheWriteTokens = 0
        var outputTokens = 0
        /// The model that was asked, which sets the price.
        var model: String?
        /// Part of it was kept for an hour, which costs more to write.
        var isHourCache = false
        var rupees: Double {
            StudyCost.rupees(input: inputTokens, cached: cachedInputTokens, cacheWrite: cacheWriteTokens, output: outputTokens, model: model, isHourCache: isHourCache)
        }
        var summary: String {
            "input \(inputTokens), cached \(cachedInputTokens), cache-write \(cacheWriteTokens), output \(outputTokens)"
        }
    }

    init(model: String = "anthropic/claude-haiku-5.5", purpose: ThambiUsage.Kind = .spoken) {
        self.model = model
        self.purpose = purpose

        // Use .default instead of .ephemeral so TLS session tickets are cached.
        // Ephemeral sessions do a full TLS handshake on every request, which causes
        // transient -1200 (errSSLPeerHandshakeFail) errors with large image payloads.
        // Disable URL/cookie caching to avoid storing responses or credentials on disk.
        let config = URLSessionConfiguration.default
        config.timeoutIntervalForRequest = 120
        config.timeoutIntervalForResource = 300
        // Not waiting for a connection: offline, the request fails at once and the error is spoken,
        // instead of waiting silently for the 300 s resource timeout.
        config.waitsForConnectivity = false
        config.urlCache = nil
        config.httpCookieStorage = nil
        self.session = NetworkSession(for: .answers, configuration: config)
    }

    /// Where an answer goes and with which credential: Thambi Cloud with the student's access
    /// token, the only route. Read per request, so a new token applies to the next question.
    private struct Route {
        let url: URL
        let bearer: String
        let isCloud: Bool
    }

    private func currentRoute() throws -> Route {
        #if DEBUG
        // Test hook: -ThambiDebugCloudServer <address> with THAMBI_DEBUG_CLOUD_TOKEN in the
        // environment sends this run's answers to a Thambi server without touching the real
        // settings or Keychain.
        if let server = UserDefaults.standard.string(forKey: "ThambiDebugCloudServer"),
           let token = ProcessInfo.processInfo.environment["THAMBI_DEBUG_CLOUD_TOKEN"],
           let url = ThambiCloud.messagesURL(server: server) {
            return Route(url: url, bearer: token, isCloud: true)
        }
        #endif
        guard let url = ThambiCloud.messagesURL(server: ThambiCloud.serverAddress) else {
            throw NSError(domain: "ClaudeAPI", code: 401, userInfo: [NSLocalizedDescriptionKey: "Thambi Cloud has no valid server address"])
        }
        guard let token = ThambiKeychain.read(.thambiCloud) else {
            throw NSError(domain: "ClaudeAPI", code: 401, userInfo: [NSLocalizedDescriptionKey: "No Thambi Cloud access token in the Keychain"])
        }
        return Route(url: url, bearer: token, isCloud: true)
    }

    private func makeAPIRequest(route: Route) -> URLRequest {
        var request = URLRequest(url: route.url)
        request.httpMethod = "POST"
        request.timeoutInterval = 120
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        // The key or token comes from the macOS Keychain and is never logged.
        request.setValue("Bearer \(route.bearer)", forHTTPHeaderField: "Authorization")
        if !route.isCloud { request.setValue("Thambi", forHTTPHeaderField: "X-Title") }
        return request
    }

    /// Opens the connection while the student is still talking, so the question itself doesn't wait
    /// for it. Nothing of the student's goes along, not even who they are, and without a token there
    /// is nothing to prepare. At most once a minute.
    func warmUpConnection() {
        guard AheadOfTime.isConnectionDue(age: lastContact.map { $0.duration(to: .now) / .seconds(1) }),
              let route = try? currentRoute(), let address = ThambiCloud.endpointURL(server: route.url.absoluteString, path: "/healthz") else { return }
        lastContact = .now
        var request = URLRequest(url: address, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 10)
        request.httpMethod = "GET"
        Task { [session, request] in _ = try? await session.data(for: request, counts: false) }
    }

    /// Send a vision request to Claude with streaming.
    /// Calls `onTextChunk` on the main actor each time new text arrives so the UI updates progressively.
    /// Returns the full accumulated text and total duration when the stream completes, and whether
    /// the answer was cut off because it reached its longest length.
    /// Every call is counted on this Mac for the Admin page (counts and an error label, no text).
    func analyzeImageStreaming(
        images: [(data: Data, label: String)],
        systemPrompt: String,
        personalInstructions: String? = nil,
        subjectMemoryText: String? = nil,
        documentText: String? = nil,
        extraInstructions: String? = nil,
        passagesText: String? = nil,
        maximumOutputTokens: Int = AnthropicRequest.maximumOutputTokens,
        conversationHistory: [(userPlaceholder: String, assistantResponse: String)] = [],
        marksEndOfHistory: Bool = false,
        userPrompt: String,
        onTextChunk: @MainActor @Sendable (String) -> Void
    ) async throws -> (text: String, duration: TimeInterval, wasCutOff: Bool) {
        let startTime = Date()
        do {
            let result = try await streamAnswer(AnthropicRequest(
                model: model, systemPrompt: systemPrompt, personalInstructions: personalInstructions, subjectMemoryText: subjectMemoryText,
                documentText: documentText, extraInstructions: extraInstructions, passagesText: passagesText, maximumOutputTokens: maximumOutputTokens,
                images: images.map { AnthropicRequest.Picture(data: $0.data, label: $0.label) },
                history: conversationHistory.map { AnthropicRequest.Exchange(question: $0.userPlaceholder, answer: $0.assistantResponse) },
                marksEndOfHistory: marksEndOfHistory, userPrompt: userPrompt
            ), onTextChunk: onTextChunk)
            let usage = result.usage
            ThambiUsageLog.record(ThambiUsage.Event(
                at: startTime, kind: purpose, input: usage.inputTokens, cached: usage.cachedInputTokens,
                cacheWrite: usage.cacheWriteTokens, output: usage.outputTokens, rupees: usage.rupees, seconds: result.duration
            ))
            return (result.text, result.duration, result.wasCutOff)
        } catch {
            let nsError = error as NSError
            if !(error is CancellationError), !Task.isCancelled, let label = ThambiUsage.errorLabel(domain: nsError.domain, code: nsError.code) {
                ThambiUsageLog.record(ThambiUsage.Event(at: startTime, kind: purpose, seconds: Date().timeIntervalSince(startTime), error: label))
            }
            throw error
        }
    }

    private func streamAnswer(
        _ question: AnthropicRequest,
        onTextChunk: @MainActor @Sendable (String) -> Void
    ) async throws -> (text: String, duration: TimeInterval, usage: TokenUsage, wasCutOff: Bool) {
        let startTime = Date()
        // Fails early with a clear error when the chosen route has no key, token or address.
        let route = try currentRoute()
        // Read once: another request may change it while this one is running. The server offers
        // its own pair of models, so your-key choices are mapped onto them.
        var question = question
        if route.isCloud { question.model = ThambiCloud.serverModel(for: question.model) }

        var request = makeAPIRequest(route: route)
        // One to three megabytes with pictures: put together away from the main thread.
        let bodyData = try await Task.detached(priority: .userInitiated) { [question] in try question.makeRequestData() }.value
        try Task.checkCancellation()
        request.httpBody = bodyData
        let payloadMB = Double(bodyData.count) / 1_048_576.0
        print("🌐 Claude streaming request: \(String(format: "%.1f", payloadMB))MB, \(question.images.count) image(s)")

        // Use bytes streaming for SSE (Server-Sent Events)
        let (byteStream, response) = try await session.bytes(for: request)
        lastContact = .now
        // The server has them: the pictures are not held on to while the answer arrives.
        request.httpBody = nil
        question.images = []

        guard let httpResponse = response as? HTTPURLResponse else {
            throw NSError(
                domain: "ClaudeAPI",
                code: -1,
                userInfo: [NSLocalizedDescriptionKey: "Invalid HTTP response"]
            )
        }
        // Thambi Cloud says what is left of today's questions and pictures with every answer.
        if route.isCloud {
            ThambiCloud.recordAllowance(
                questionsLeft: ThambiCloud.headerCount(httpResponse.value(forHTTPHeaderField: ThambiCloud.questionsLeftHeader)),
                uploadsLeft: ThambiCloud.headerCount(httpResponse.value(forHTTPHeaderField: ThambiCloud.uploadsLeftHeader))
            )
        }

        // If non-2xx status, read the full body as error text
        guard (200...299).contains(httpResponse.statusCode) else {
            var errorBodyChunks: [String] = []
            for try await line in byteStream.lines {
                errorBodyChunks.append(line)
            }
            let errorBody = errorBodyChunks.joined(separator: "\n")
            throw NSError(
                domain: "ClaudeAPI",
                code: httpResponse.statusCode,
                userInfo: [NSLocalizedDescriptionKey: "API Error (\(httpResponse.statusCode)): \(errorBody)"]
            )
        }

        // Parse SSE stream — each event is "data: {json}\n\n"
        var accumulatedResponseText = ""
        var wasCutOff = false
        var tokenUsage = TokenUsage()
        // Thambi Cloud answers screenshot questions with Haiku even when DeepSeek was asked, and
        // says so in a header; the cost is worked out for the model that really answered.
        let answeredModel = route.isCloud ? httpResponse.value(forHTTPHeaderField: ThambiCloud.answeredModelHeader) : nil
        tokenUsage.model = answeredModel.flatMap { AnthropicRequest.allowedModels.contains($0) ? $0 : nil } ?? question.model
        tokenUsage.isHourCache = question.subjectMemoryText?.isEmpty == false

        for try await line in byteStream.lines {
            // SSE lines look like: "data: {...}"
            guard line.hasPrefix("data: ") else { continue }
            let jsonString = String(line.dropFirst(6)) // Drop "data: " prefix

            // End of stream marker
            guard jsonString != "[DONE]" else { break }

            guard let jsonData = jsonString.data(using: .utf8),
                  let eventPayload = try? JSONSerialization.jsonObject(with: jsonData) as? [String: Any],
                  let eventType = eventPayload["type"] as? String else {
                continue
            }

            // Token counts arrive at the start (input) and the end (output) of the stream.
            let usagePayload = (eventPayload["message"] as? [String: Any])?["usage"] as? [String: Any]
                ?? eventPayload["usage"] as? [String: Any]
            if let usagePayload {
                if let count = usagePayload["input_tokens"] as? Int { tokenUsage.inputTokens = count }
                if let count = usagePayload["cache_read_input_tokens"] as? Int { tokenUsage.cachedInputTokens = count }
                if let count = usagePayload["cache_creation_input_tokens"] as? Int { tokenUsage.cacheWriteTokens = count }
                if let count = usagePayload["output_tokens"] as? Int { tokenUsage.outputTokens = count }
            }

            if CutOffAnswer.isTold(by: eventPayload) { wasCutOff = true }

            // The AI service gave up before the first word. Without this the answer would be silence.
            if eventType == "error", accumulatedResponseText.isEmpty {
                throw NSError(domain: "ClaudeAPI", code: 503, userInfo: [NSLocalizedDescriptionKey: "The AI service stopped before it answered"])
            }

            // We care about content_block_delta events that contain text chunks
            if eventType == "content_block_delta",
               let delta = eventPayload["delta"] as? [String: Any],
               let deltaType = delta["type"] as? String,
               deltaType == "text_delta",
               let textChunk = delta["text"] as? String {
                accumulatedResponseText += textChunk
                // Send the accumulated text so far to the UI for progressive rendering
                let currentAccumulatedText = accumulatedResponseText
                await onTextChunk(currentAccumulatedText)
            }
        }

        let duration = Date().timeIntervalSince(startTime)
        lastTokenUsage = tokenUsage
        print("🧮 Tokens: \(tokenUsage.summary)")
        return (text: accumulatedResponseText, duration: duration, usage: tokenUsage, wasCutOff: wasCutOff)
    }

}
