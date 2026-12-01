//
//  ClaudeAPI.swift
//  Claude API Implementation with streaming support
//

import Foundation

/// Claude API helper with streaming for progressive text display.
class ClaudeAPI {
    private static let tlsWarmupLock = NSLock()
    private static var hasStartedTLSWarmup = false

    private let apiURL: URL
    var model: String
    /// What this helper answers, for the on-device usage counts on the Admin page.
    let purpose: ThambiUsage.Kind
    private let session: URLSession
    /// Token counts of the most recent answer (for the log and for cost checks). Counts only, no content.
    private(set) var lastTokenUsage = TokenUsage()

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

    init(proxyURL: String, model: String = "anthropic/claude-haiku-5.5", purpose: ThambiUsage.Kind = .spoken) {
        self.apiURL = URL(string: proxyURL)!
        self.model = model
        self.purpose = purpose

        // Use .default instead of .ephemeral so TLS session tickets are cached.
        // Ephemeral sessions do a full TLS handshake on every request, which causes
        // transient -1200 (errSSLPeerHandshakeFail) errors with large image payloads.
        // Disable URL/cookie caching to avoid storing responses or credentials on disk.
        let config = URLSessionConfiguration.default
        config.timeoutIntervalForRequest = 120
        config.timeoutIntervalForResource = 300
        config.waitsForConnectivity = true
        config.urlCache = nil
        config.httpCookieStorage = nil
        self.session = URLSession(configuration: config)

        // Fire a lightweight HEAD request in the background to pre-establish the TLS
        // connection. This caches the TLS session ticket so the first real API call
        // (which carries a large image payload) doesn't need a cold TLS handshake.
        warmUpTLSConnectionIfNeeded()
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

    // MARK: - Request rules (LOCAL: these used to live in the local proxy)

    static let allowedModels: Set<String> = ["anthropic/claude-haiku-5.5", "anthropic/claude-sonnet-5.5", ThambiCloud.deepSeekModelID]
    static let defaultModel = "anthropic/claude-haiku-5.5"
    /// Long spoken answers fit comfortably; one bad request can't run up cost.
    static let maximumOutputTokens = 1500
    /// The most any request may ask for: a 16-mark answer or a full page read from its picture.
    static let hardMaximumOutputTokens = 3000

    static func makeRequestBody(
        model requestedModel: String,
        systemPrompt: String,
        subjectMemoryText: String? = nil,
        documentText: String? = nil,
        cachesDocumentText: Bool = true,
        extraInstructions: String? = nil,
        maximumOutputTokens: Int = ClaudeAPI.maximumOutputTokens,
        messages: [[String: Any]]
    ) -> [String: Any] {
        // Only the two approved models can ever be billed.
        let model = allowedModels.contains(requestedModel) ? requestedModel : defaultModel
        // Prompt caching: the long, unchanging instructions are billed at ~10% when re-sent
        // within a few minutes (measured: about half the cost of a Haiku question).
        var systemBlocks: [[String: Any]] = [["type": "text", "text": systemPrompt, "cache_control": ["type": "ephemeral"]]]
        // A subject the student keeps in memory: the same text for every question about it, so it
        // stays cached for an hour and is re-read at a tenth of the price. It sits before anything
        // that changes per question, or the cache would miss.
        if let subjectMemoryText, !subjectMemoryText.isEmpty {
            // Blocks cached for an hour must come before blocks cached for five minutes, so the
            // instructions in front of it are kept for an hour too.
            systemBlocks[0]["cache_control"] = ["type": "ephemeral", "ttl": "1h"]
            systemBlocks.append(["type": "text", "text": subjectMemoryText, "cache_control": ["type": "ephemeral", "ttl": "1h"]])
        }
        // An open PDF's text rides in its own cached block, so follow-up questions about the same
        // document are billed at the cheap cached rate too.
        if let documentText, !documentText.isEmpty {
            // Passages picked for one question change every time; caching them would only add the
            // cache-write surcharge, so they are sent as plain text.
            systemBlocks.append(cachesDocumentText
                ? ["type": "text", "text": documentText, "cache_control": ["type": "ephemeral"]]
                : ["type": "text", "text": documentText])
        }
        // Instructions only some questions need (how to describe a drawing) go last, in their own
        // block, so the big cached blocks before them stay byte-for-byte the same.
        if let extraInstructions, !extraInstructions.isEmpty {
            systemBlocks.append(["type": "text", "text": extraInstructions, "cache_control": ["type": "ephemeral"]])
        }
        var body: [String: Any] = [
            "model": model,
            "max_tokens": min(maximumOutputTokens, ClaudeAPI.hardMaximumOutputTokens),
            "stream": true,
            "system": systemBlocks,
            "messages": messages
        ]
        // Haiku's hidden reasoning only adds cost and delay to short spoken answers; DeepSeek
        // honours the same switch (measured: no extra tokens). Sonnet 5.5 rejects it.
        if model == defaultModel || model == ThambiCloud.deepSeekModelID {
            body["thinking"] = ["type": "disabled"]
        }
        return body
    }

    /// Detects the MIME type of image data by inspecting the first bytes.
    /// Screen captures from ScreenCaptureKit are JPEG, but pasted images from the
    /// clipboard are PNG. The API rejects requests where the declared media_type
    /// doesn't match the actual image format.
    private func detectImageMediaType(for imageData: Data) -> String {
        // PNG files start with the 8-byte signature: 89 50 4E 47 0D 0A 1A 0A
        if imageData.count >= 4 {
            let pngSignature: [UInt8] = [0x89, 0x50, 0x4E, 0x47]
            let firstFourBytes = [UInt8](imageData.prefix(4))
            if firstFourBytes == pngSignature {
                return "image/png"
            }
        }
        // Default to JPEG — screen captures use JPEG compression
        return "image/jpeg"
    }

    /// Sends a no-op HEAD request to the API host to establish and cache a TLS session.
    /// Failures are silently ignored — this is purely an optimization.
    private func warmUpTLSConnectionIfNeeded() {
        Self.tlsWarmupLock.lock()
        let shouldStartTLSWarmup = !Self.hasStartedTLSWarmup
        if shouldStartTLSWarmup {
            Self.hasStartedTLSWarmup = true
        }
        Self.tlsWarmupLock.unlock()

        // Answers go through Thambi Cloud, so OpenRouter is never contacted, not even to warm up.
        guard shouldStartTLSWarmup, !ThambiCloud.isEnabled else { return }

        guard var warmupURLComponents = URLComponents(url: apiURL, resolvingAgainstBaseURL: false) else {
            return
        }

        // The TLS session ticket is host-scoped, so warming the root host is enough.
        // Hitting the host instead of `/v1/messages` avoids extra endpoint-specific noise.
        warmupURLComponents.path = "/"
        warmupURLComponents.query = nil
        warmupURLComponents.fragment = nil

        guard let warmupURL = warmupURLComponents.url else {
            return
        }

        var warmupRequest = URLRequest(url: warmupURL)
        warmupRequest.httpMethod = "HEAD"
        warmupRequest.timeoutInterval = 10
        session.dataTask(with: warmupRequest) { _, _, _ in
            // Response doesn't matter — the TLS handshake is the goal
        }.resume()
    }

    /// Send a vision request to Claude with streaming.
    /// Calls `onTextChunk` on the main actor each time new text arrives so the UI updates progressively.
    /// Returns the full accumulated text and total duration when the stream completes.
    /// Every call is counted on this Mac for the Admin page (counts and an error label, no text).
    func analyzeImageStreaming(
        images: [(data: Data, label: String)],
        systemPrompt: String,
        subjectMemoryText: String? = nil,
        documentText: String? = nil,
        cachesDocumentText: Bool = true,
        extraInstructions: String? = nil,
        maximumOutputTokens: Int = ClaudeAPI.maximumOutputTokens,
        conversationHistory: [(userPlaceholder: String, assistantResponse: String)] = [],
        userPrompt: String,
        onTextChunk: @MainActor @Sendable (String) -> Void
    ) async throws -> (text: String, duration: TimeInterval) {
        let startTime = Date()
        do {
            let result = try await streamAnswer(
                images: images, systemPrompt: systemPrompt, subjectMemoryText: subjectMemoryText, documentText: documentText,
                cachesDocumentText: cachesDocumentText, extraInstructions: extraInstructions, maximumOutputTokens: maximumOutputTokens,
                conversationHistory: conversationHistory, userPrompt: userPrompt, onTextChunk: onTextChunk
            )
            let usage = result.usage
            ThambiUsageLog.record(ThambiUsage.Event(
                at: startTime, kind: purpose, input: usage.inputTokens, cached: usage.cachedInputTokens,
                cacheWrite: usage.cacheWriteTokens, output: usage.outputTokens, rupees: usage.rupees, seconds: result.duration
            ))
            return (result.text, result.duration)
        } catch {
            let nsError = error as NSError
            if !(error is CancellationError), !Task.isCancelled, let label = ThambiUsage.errorLabel(domain: nsError.domain, code: nsError.code) {
                ThambiUsageLog.record(ThambiUsage.Event(at: startTime, kind: purpose, seconds: Date().timeIntervalSince(startTime), error: label))
            }
            throw error
        }
    }

    private func streamAnswer(
        images: [(data: Data, label: String)],
        systemPrompt: String,
        subjectMemoryText: String?,
        documentText: String?,
        cachesDocumentText: Bool,
        extraInstructions: String?,
        maximumOutputTokens: Int,
        conversationHistory: [(userPlaceholder: String, assistantResponse: String)],
        userPrompt: String,
        onTextChunk: @MainActor @Sendable (String) -> Void
    ) async throws -> (text: String, duration: TimeInterval, usage: TokenUsage) {
        let startTime = Date()
        // Fails early with a clear error when the chosen route has no key, token or address.
        let route = try currentRoute()
        // Read once: another request may change it while this one is running. The server offers
        // its own pair of models, so your-key choices are mapped onto them.
        let modelAsked = route.isCloud ? ThambiCloud.serverModel(for: model) : model

        var request = makeAPIRequest(route: route)

        // Build messages array
        var messages: [[String: Any]] = []

        for (userPlaceholder, assistantResponse) in conversationHistory {
            messages.append(["role": "user", "content": userPlaceholder])
            messages.append(["role": "assistant", "content": assistantResponse])
        }

        // Build current message with all labeled images + prompt
        var contentBlocks: [[String: Any]] = []
        for image in images {
            contentBlocks.append([
                "type": "image",
                "source": [
                    "type": "base64",
                    "media_type": detectImageMediaType(for: image.data),
                    "data": image.data.base64EncodedString()
                ]
            ])
            contentBlocks.append([
                "type": "text",
                "text": image.label
            ])
        }
        contentBlocks.append([
            "type": "text",
            "text": userPrompt
        ])
        messages.append(["role": "user", "content": contentBlocks])

        let body = Self.makeRequestBody(
            model: modelAsked, systemPrompt: systemPrompt, subjectMemoryText: subjectMemoryText, documentText: documentText, cachesDocumentText: cachesDocumentText, extraInstructions: extraInstructions,
            maximumOutputTokens: maximumOutputTokens, messages: messages
        )
        let bodyData = try JSONSerialization.data(withJSONObject: body)
        request.httpBody = bodyData
        let payloadMB = Double(bodyData.count) / 1_048_576.0
        print("🌐 Claude streaming request: \(String(format: "%.1f", payloadMB))MB, \(images.count) image(s)")

        // Use bytes streaming for SSE (Server-Sent Events)
        let (byteStream, response) = try await session.bytes(for: request)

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
        var tokenUsage = TokenUsage()
        // Thambi Cloud answers screenshot questions with Haiku even when DeepSeek was asked, and
        // says so in a header; the cost is worked out for the model that really answered.
        let answeredModel = route.isCloud ? httpResponse.value(forHTTPHeaderField: ThambiCloud.answeredModelHeader) : nil
        tokenUsage.model = answeredModel.flatMap { Self.allowedModels.contains($0) ? $0 : nil } ?? modelAsked
        tokenUsage.isHourCache = subjectMemoryText?.isEmpty == false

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
        return (text: accumulatedResponseText, duration: duration, usage: tokenUsage)
    }

}
