//
//  AssemblyAIStreamingTranscriptionProvider.swift
//  leanring-buddy
//
//  Streaming AI transcription provider backed by AssemblyAI's websocket API.
//

import AVFoundation
import Foundation

struct AssemblyAIStreamingTranscriptionProviderError: LocalizedError {
    let message: String
    /// AssemblyAI turned the stream away for the account (no credit left, turned off), not for a
    /// passing reason such as a rate limit. With Thambi Cloud tokens the server then moves to its next key.
    var isRefusedAccount = false

    /// Words AssemblyAI uses when the account itself is the problem.
    static func looksLikeRefusedAccount(_ text: String) -> Bool {
        let lowered = text.lowercased()
        if lowered.contains("rate") || lowered.contains("concurren") || lowered.contains("too many") { return false }
        return ["balance", "funds", "credit", "disabled", "unauthori", "invalid api key"].contains { lowered.contains($0) }
    }

    var errorDescription: String? {
        message
    }
}

final class AssemblyAIStreamingTranscriptionProvider: BuddyTranscriptionProvider {
    /// With an AssemblyAI key of your own (developers): a short-lived token straight from AssemblyAI.
    /// Everyone else gets one from Thambi Cloud, which keeps the keys, so no student needs one.
    private static let tokenURL = "https://streaming.assemblyai.com/v3/token?expires_in_seconds=480&max_session_duration_seconds=180"

    /// Where tokens come from right now. Nil when neither is set up (Apple's speech is used then).
    enum TokenSource: Equatable {
        case ownKey
        case thambiCloud(URL)
    }

    static func currentTokenSource() -> TokenSource? {
        if ThambiKeychain.read(.assemblyAI) != nil { return .ownKey }
        if ThambiKeychain.read(.thambiCloud) != nil, let url = ThambiCloud.speechTokenURL(server: ThambiCloud.serverAddress) {
            return .thambiCloud(url)
        }
        return nil
    }
    /// Never cache token responses on disk. A pass carries no voice, and one is often fetched ahead
    /// of time, so it does not count as use on the "What leaves this Mac" page. The stream does.
    private static let tokenSession: NetworkSession = {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.timeoutIntervalForRequest = 15
        return NetworkSession(for: .speech, configuration: configuration)
    }()

    let displayName = "AssemblyAI"
    let requiresSpeechRecognitionPermission = false

    var isConfigured: Bool { true }
    var unavailableExplanation: String? { nil }

    /// Single long-lived URLSession shared across all streaming sessions.
    /// Creating and invalidating a URLSession per session corrupts the OS
    /// connection pool and causes "Socket is not connected" errors after
    /// a few rapid reconnections to the same host.
    private let sharedWebSocketSession = NetworkSession(for: .speech, configuration: .default)

    // MARK: - Token prefetch (LOCAL FIX)

    private struct FetchedToken {
        let value: String
        /// Which of Thambi Cloud's keys made it (nil with your own key).
        let slot: Int?
        let fetchedAt: Date
    }

    private let prefetchedTokenLock = NSLock()
    private var prefetchedToken: FetchedToken?
    /// A key Thambi Cloud should set aside: AssemblyAI refused a token it made.
    private var refusedSlot: Int?
    /// When the student last asked out loud. Thambi Cloud tokens count against a daily allowance,
    /// so one is only kept ready while the student is actually talking to Thambi.
    private var lastUsedAt: Date?
    /// Tokens are valid for 480 s (own key) or 600 s (Thambi Cloud); refresh well before that.
    private static let maximumPrefetchedTokenAgeSeconds: TimeInterval = 300
    private static let keepReadyAfterUseSeconds: TimeInterval = 20 * 60
    /// Two of these pass before a ready token is replaced (`AheadOfTime.speechPassLasts`), which is
    /// still before it gets too old.
    private static let lookAgainSeconds: TimeInterval = 140

    init() {
        Task { [weak self] in
            // Keep one warm token ready for the next key press, refreshed every few minutes.
            while let self {
                if self.shouldKeepTokenReady() { await self.prefetchTemporaryToken() }
                try? await Task.sleep(for: .seconds(Self.lookAgainSeconds))
            }
        }
    }

    private func shouldKeepTokenReady() -> Bool {
        switch Self.currentTokenSource() {
        case .ownKey: return true
        case .thambiCloud:
            prefetchedTokenLock.lock()
            defer { prefetchedTokenLock.unlock() }
            return lastUsedAt.map { Date().timeIntervalSince($0) < Self.keepReadyAfterUseSeconds } ?? false
        case nil: return false
        }
    }

    private func takeFreshPrefetchedToken() -> FetchedToken? {
        prefetchedTokenLock.lock()
        defer { prefetchedTokenLock.unlock() }
        lastUsedAt = Date()
        guard let prefetchedToken,
              Date().timeIntervalSince(prefetchedToken.fetchedAt) < Self.maximumPrefetchedTokenAgeSeconds else {
            self.prefetchedToken = nil
            return nil
        }
        self.prefetchedToken = nil // tokens are single-use
        return prefetchedToken
    }

    private func storePrefetchedToken(_ token: FetchedToken) {
        prefetchedTokenLock.lock()
        prefetchedToken = token
        prefetchedTokenLock.unlock()
    }

    /// AssemblyAI refused the account behind this token: tell Thambi Cloud on the next request,
    /// and drop a ready token made with the same key.
    private func noteRefused(slot: Int?) {
        guard let slot else { return }
        prefetchedTokenLock.lock()
        refusedSlot = slot
        if prefetchedToken?.slot == slot { prefetchedToken = nil }
        prefetchedTokenLock.unlock()
    }

    private func takeRefusedSlot() -> Int? {
        prefetchedTokenLock.lock()
        defer { prefetchedTokenLock.unlock() }
        let slot = refusedSlot
        refusedSlot = nil
        return slot
    }

    private func ageOfReadyToken() -> Double? {
        prefetchedTokenLock.lock()
        defer { prefetchedTokenLock.unlock() }
        return prefetchedToken.map { Date().timeIntervalSince($0.fetchedAt) }
    }

    /// Each token counts against a daily allowance, so one that is still good is not replaced.
    private func prefetchTemporaryToken() async {
        guard AheadOfTime.isSpeechPassDue(age: ageOfReadyToken()) else { return }
        if let token = try? await fetchTemporaryToken() {
            storePrefetchedToken(token)
        }
    }

    func startStreamingSession(
        keyterms: [String],
        onTranscriptUpdate: @escaping (String) -> Void,
        onFinalTranscriptReady: @escaping (String) -> Void,
        onError: @escaping (Error) -> Void
    ) async throws -> any BuddyStreamingTranscriptionSession {
        // LOCAL FIX: use a token fetched ahead of time (saves a network round trip on every key press),
        // then immediately prefetch the replacement. Falls back to fetching live if none is cached.
        let token: FetchedToken
        if let prefetchedToken = takeFreshPrefetchedToken() {
            token = prefetchedToken
            print("🎙️ AssemblyAI: using prefetched temporary token")
        } else {
            token = try await fetchTemporaryToken()
            print("🎙️ AssemblyAI: fetched temporary token live")
        }
        Task { await self.prefetchTemporaryToken() }

        let session = AssemblyAIStreamingTranscriptionSession(
            apiKey: nil,
            temporaryToken: token.value,
            networkSession: sharedWebSocketSession,
            keyterms: keyterms,
            onTranscriptUpdate: onTranscriptUpdate,
            onFinalTranscriptReady: onFinalTranscriptReady,
            onError: { [weak self] error in
                if (error as? AssemblyAIStreamingTranscriptionProviderError)?.isRefusedAccount == true {
                    self?.noteRefused(slot: token.slot)
                }
                onError(error)
            }
        )

        do {
            try await session.open()
        } catch let error as AssemblyAIStreamingTranscriptionProviderError where error.isRefusedAccount {
            noteRefused(slot: token.slot)
            throw error
        }
        return session
    }

    /// Gets a short-lived AssemblyAI streaming token: from AssemblyAI with your own key, or from
    /// Thambi Cloud, which holds the keys. Only the token is used for the audio stream.
    private func fetchTemporaryToken() async throws -> FetchedToken {
        switch Self.currentTokenSource() {
        case .ownKey:
            return try await fetchTokenWithOwnKey()
        case .thambiCloud(let url):
            return try await fetchTokenFromThambiCloud(url)
        case nil:
            throw AssemblyAIStreamingTranscriptionProviderError(message: "Set up Thambi Cloud to ask out loud.")
        }
    }

    private func fetchTokenWithOwnKey() async throws -> FetchedToken {
        guard let assemblyAIKey = ThambiKeychain.read(.assemblyAI) else {
            throw AssemblyAIStreamingTranscriptionProviderError(message: "No AssemblyAI key in the Keychain.")
        }
        var request = URLRequest(url: URL(string: Self.tokenURL)!)
        request.httpMethod = "GET"
        request.setValue(assemblyAIKey, forHTTPHeaderField: "Authorization")
        let (data, response) = try await Self.tokenSession.data(for: request, counts: false)
        let statusCode = (response as? HTTPURLResponse)?.statusCode ?? -1
        guard (200...299).contains(statusCode) else {
            throw AssemblyAIStreamingTranscriptionProviderError(message: "Couldn't get a speech token (HTTP \(statusCode)).")
        }
        guard let token = Self.parseToken(data)?.token else {
            throw AssemblyAIStreamingTranscriptionProviderError(message: "The speech token answer was not readable.")
        }
        return FetchedToken(value: token, slot: nil, fetchedAt: Date())
    }

    private func fetchTokenFromThambiCloud(_ url: URL) async throws -> FetchedToken {
        guard let accessToken = ThambiKeychain.read(.thambiCloud) else {
            throw AssemblyAIStreamingTranscriptionProviderError(message: "Set up Thambi Cloud to ask out loud.")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("Bearer \(accessToken)", forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        var body: [String: Any] = [:]
        if let refused = takeRefusedSlot() { body["failed_slot"] = refused }
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (data, response) = try await Self.tokenSession.data(for: request, counts: false)
        let statusCode = (response as? HTTPURLResponse)?.statusCode ?? -1
        guard (200...299).contains(statusCode) else {
            // The server's message is a fixed sentence written for the student ("...type your question instead").
            let detail = String(data: data.prefix(2000), encoding: .utf8) ?? ""
            let message = ThambiCloud.serverMessage(in: detail) ?? "Couldn't get ready to listen (HTTP \(statusCode))."
            throw AssemblyAIStreamingTranscriptionProviderError(message: message)
        }
        guard let parsed = Self.parseToken(data) else {
            throw AssemblyAIStreamingTranscriptionProviderError(message: "The speech token answer was not readable.")
        }
        return FetchedToken(value: parsed.token, slot: parsed.slot, fetchedAt: Date())
    }

    static func parseToken(_ data: Data) -> (token: String, slot: Int?)? {
        guard let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let token = json["token"] as? String, !token.isEmpty, token.count < 4096 else { return nil }
        return (token, json["slot"] as? Int)
    }
}

private final class AssemblyAIStreamingTranscriptionSession: NSObject, BuddyStreamingTranscriptionSession {
    private struct MessageEnvelope: Decodable {
        let type: String
    }

    private struct TurnMessage: Decodable {
        let type: String
        let transcript: String?
        let turn_order: Int?
        let end_of_turn: Bool?
        let turn_is_formatted: Bool?
    }

    private struct ErrorMessage: Decodable {
        let type: String
        let error: String?
        let message: String?
    }

    private struct StoredTurnTranscript {
        var transcriptText: String
        var isFormatted: Bool
    }

    private static let websocketBaseURLString = "wss://streaming.assemblyai.com/v3/ws"
    private static let targetSampleRate = 16_000.0
    private static let explicitFinalTranscriptGracePeriodSeconds = 1.4

    let finalTranscriptFallbackDelaySeconds: TimeInterval = 2.8

    private let apiKey: String?
    private let temporaryToken: String?
    private let keyterms: [String]
    private let onTranscriptUpdate: (String) -> Void
    private let onFinalTranscriptReady: (String) -> Void
    private let onError: (Error) -> Void

    private let stateQueue = DispatchQueue(label: "com.learningbuddy.assemblyai.state")
    private let sendQueue = DispatchQueue(label: "com.learningbuddy.assemblyai.send")
    private let audioPCM16Converter = BuddyPCM16AudioConverter(targetSampleRate: targetSampleRate)
    private let networkSession: NetworkSession

    private var webSocketTask: URLSessionWebSocketTask?
    private var readyContinuation: CheckedContinuation<Void, Error>?
    /// The ready/failed result when it arrives before `open()` has stored its continuation.
    private var earlyReadyResult: Result<Void, Error>?
    /// A server that upgrades the socket and then says nothing must not leave `open()` waiting forever.
    private static let openTimeoutSeconds: TimeInterval = 8
    private var hasResolvedReadyContinuation = false
    /// The service took the connection. Until then `open()` throws what goes wrong, and only that: the
    /// question is then heard on this Mac, which a second report of the same error would end.
    private var isOpen = false
    private var hasDeliveredFinalTranscript = false
    private var isAwaitingExplicitFinalTranscript = false
    private var latestTranscriptText = ""
    private var activeTurnOrder: Int?
    private var activeTurnTranscriptText = ""
    private var storedTurnTranscriptsByOrder: [Int: StoredTurnTranscript] = [:]
    private var explicitFinalTranscriptDeadlineWorkItem: DispatchWorkItem?
    /// Nobody is waiting for this session any more: whatever still arrives is dropped. Closing the
    /// socket itself comes back as an error.
    private var isCancelled = false

    init(
        apiKey: String?,
        temporaryToken: String?,
        networkSession: NetworkSession,
        keyterms: [String],
        onTranscriptUpdate: @escaping (String) -> Void,
        onFinalTranscriptReady: @escaping (String) -> Void,
        onError: @escaping (Error) -> Void
    ) {
        self.apiKey = apiKey
        self.temporaryToken = temporaryToken
        self.networkSession = networkSession
        self.keyterms = keyterms
        self.onTranscriptUpdate = onTranscriptUpdate
        self.onFinalTranscriptReady = onFinalTranscriptReady
        self.onError = onError
    }

    func open() async throws {
        let websocketURL = try Self.makeWebsocketURL(
            temporaryToken: temporaryToken,
            keyterms: keyterms
        )

        var websocketRequest = URLRequest(url: websocketURL)
        if let apiKey {
            websocketRequest.setValue(apiKey, forHTTPHeaderField: "Authorization")
        }

        let webSocketTask = try networkSession.openWebSocket(with: websocketRequest)
        self.webSocketTask = webSocketTask
        webSocketTask.resume()

        receiveNextMessage()

        try await withCheckedThrowingContinuation { continuation in
            stateQueue.async {
                if let earlyReadyResult = self.earlyReadyResult {
                    self.earlyReadyResult = nil
                    continuation.resume(with: earlyReadyResult)
                } else {
                    self.readyContinuation = continuation
                }
            }
            stateQueue.asyncAfter(deadline: .now() + Self.openTimeoutSeconds) { [weak self] in
                guard let self, !self.hasResolvedReadyContinuation else { return }
                webSocketTask.cancel(with: .goingAway, reason: nil)
                self.resolveReadyContinuationIfNeeded(with: .failure(AssemblyAIStreamingTranscriptionProviderError(message: "The speech service didn't answer in time.")))
            }
        }
    }

    func appendAudioBuffer(_ audioBuffer: AVAudioPCMBuffer) {
        guard let audioPCM16Data = audioPCM16Converter.convertToPCM16Data(from: audioBuffer),
              !audioPCM16Data.isEmpty else {
            return
        }

        sendQueue.async { [weak self] in
            guard let self, let webSocketTask = self.webSocketTask else { return }
            webSocketTask.send(.data(audioPCM16Data)) { [weak self] error in
                if let error {
                    self?.failSession(with: error)
                }
            }
        }
    }

    func requestFinalTranscript() {
        stateQueue.async {
            guard !self.hasDeliveredFinalTranscript else { return }
            self.isAwaitingExplicitFinalTranscript = true
            self.scheduleExplicitFinalTranscriptDeadline()
        }

        sendJSONMessage(["type": "ForceEndpoint"])
    }

    func cancel() {
        stateQueue.async {
            self.isCancelled = true
            self.explicitFinalTranscriptDeadlineWorkItem?.cancel()
            self.explicitFinalTranscriptDeadlineWorkItem = nil
        }

        sendJSONMessage(["type": "Terminate"])
        webSocketTask?.cancel(with: .goingAway, reason: nil)
    }

    private func receiveNextMessage() {
        webSocketTask?.receive { [weak self] result in
            guard let self else { return }

            switch result {
            case .success(let message):
                switch message {
                case .string(let text):
                    self.handleIncomingTextMessage(text)
                case .data(let data):
                    if let text = String(data: data, encoding: .utf8) {
                        self.handleIncomingTextMessage(text)
                    }
                @unknown default:
                    break
                }

                self.receiveNextMessage()
            case .failure(let error):
                // 1008 is how AssemblyAI closes a stream it won't serve (no credit, account off, rate limit).
                if let task = self.webSocketTask, task.closeCode == .policyViolation {
                    let reason = task.closeReason.flatMap { String(data: $0, encoding: .utf8) } ?? ""
                    self.failSession(with: AssemblyAIStreamingTranscriptionProviderError(
                        message: "The speech service turned the connection away.",
                        isRefusedAccount: AssemblyAIStreamingTranscriptionProviderError.looksLikeRefusedAccount(reason)
                    ))
                } else {
                    self.failSession(with: error)
                }
            }
        }
    }

    private func handleIncomingTextMessage(_ text: String) {
        guard let messageData = text.data(using: .utf8) else { return }

        do {
            let envelope = try JSONDecoder().decode(MessageEnvelope.self, from: messageData)

            switch envelope.type.lowercased() {
            case "begin":
                resolveReadyContinuationIfNeeded(with: .success(()))
            case "turn":
                let turnMessage = try JSONDecoder().decode(TurnMessage.self, from: messageData)
                handleTurnMessage(turnMessage)
            case "termination":
                resolveReadyContinuationIfNeeded(with: .success(()))
                stateQueue.async {
                    if self.isAwaitingExplicitFinalTranscript && !self.hasDeliveredFinalTranscript {
                        self.deliverFinalTranscriptIfNeeded(self.bestAvailableTranscriptText())
                    }
                }
            case "error":
                let errorMessage = try JSONDecoder().decode(ErrorMessage.self, from: messageData)
                let messageText = errorMessage.error ?? errorMessage.message ?? "AssemblyAI returned an error."
                failSession(with: AssemblyAIStreamingTranscriptionProviderError(
                    message: messageText,
                    isRefusedAccount: AssemblyAIStreamingTranscriptionProviderError.looksLikeRefusedAccount(messageText)
                ))
            default:
                break
            }
        } catch {
            failSession(with: error)
        }
    }

    private func handleTurnMessage(_ turnMessage: TurnMessage) {
        let transcriptText = turnMessage.transcript?
            .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""

        stateQueue.async {
            guard !self.isCancelled else { return }
            let turnOrder = turnMessage.turn_order
                ?? self.activeTurnOrder
                ?? ((self.storedTurnTranscriptsByOrder.keys.max() ?? -1) + 1)

            if turnMessage.end_of_turn == true || turnMessage.turn_is_formatted == true {
                self.activeTurnOrder = nil
                self.activeTurnTranscriptText = ""
                self.storeTurnTranscript(
                    transcriptText,
                    forTurnOrder: turnOrder,
                    isFormatted: turnMessage.turn_is_formatted == true
                )
            } else {
                self.activeTurnOrder = turnOrder
                self.activeTurnTranscriptText = transcriptText
            }

            let fullTranscriptText = self.composeFullTranscript()
            self.latestTranscriptText = fullTranscriptText

            if !fullTranscriptText.isEmpty {
                self.onTranscriptUpdate(fullTranscriptText)
            }

            guard self.isAwaitingExplicitFinalTranscript else { return }

            if turnMessage.end_of_turn == true || turnMessage.turn_is_formatted == true {
                self.explicitFinalTranscriptDeadlineWorkItem?.cancel()
                self.explicitFinalTranscriptDeadlineWorkItem = nil
                self.deliverFinalTranscriptIfNeeded(self.bestAvailableTranscriptText())
            }
        }
    }

    private func storeTurnTranscript(
        _ transcriptText: String,
        forTurnOrder turnOrder: Int,
        isFormatted: Bool
    ) {
        guard !transcriptText.isEmpty else { return }

        if let existingTurnTranscript = storedTurnTranscriptsByOrder[turnOrder] {
            if existingTurnTranscript.isFormatted && !isFormatted {
                return
            }
        }

        storedTurnTranscriptsByOrder[turnOrder] = StoredTurnTranscript(
            transcriptText: transcriptText,
            isFormatted: isFormatted
        )
    }

    private func composeFullTranscript() -> String {
        let committedTranscriptSegments = storedTurnTranscriptsByOrder
            .sorted(by: { $0.key < $1.key })
            .map(\.value.transcriptText)
            .filter { !$0.isEmpty }

        var transcriptSegments = committedTranscriptSegments

        let trimmedActiveTurnTranscriptText = activeTurnTranscriptText
            .trimmingCharacters(in: .whitespacesAndNewlines)

        if !trimmedActiveTurnTranscriptText.isEmpty {
            transcriptSegments.append(trimmedActiveTurnTranscriptText)
        }

        return transcriptSegments.joined(separator: " ")
    }

    private func scheduleExplicitFinalTranscriptDeadline() {
        explicitFinalTranscriptDeadlineWorkItem?.cancel()

        let deadlineWorkItem = DispatchWorkItem { [weak self] in
            self?.stateQueue.async {
                guard let self else { return }
                self.deliverFinalTranscriptIfNeeded(self.bestAvailableTranscriptText())
            }
        }

        explicitFinalTranscriptDeadlineWorkItem = deadlineWorkItem

        DispatchQueue.main.asyncAfter(
            deadline: .now() + Self.explicitFinalTranscriptGracePeriodSeconds,
            execute: deadlineWorkItem
        )
    }

    private func deliverFinalTranscriptIfNeeded(_ transcriptText: String) {
        guard !hasDeliveredFinalTranscript, !isCancelled else { return }
        hasDeliveredFinalTranscript = true
        explicitFinalTranscriptDeadlineWorkItem?.cancel()
        explicitFinalTranscriptDeadlineWorkItem = nil
        onFinalTranscriptReady(transcriptText)
        sendJSONMessage(["type": "Terminate"])
    }

    private func sendJSONMessage(_ payload: [String: Any]) {
        guard let jsonData = try? JSONSerialization.data(withJSONObject: payload),
              let jsonString = String(data: jsonData, encoding: .utf8) else {
            return
        }

        sendQueue.async { [weak self] in
            guard let self, let webSocketTask = self.webSocketTask else { return }
            webSocketTask.send(.string(jsonString)) { [weak self] error in
                if let error {
                    self?.failSession(with: error)
                }
            }
        }
    }

    private func failSession(with error: Error) {
        resolveReadyContinuationIfNeeded(with: .failure(error))
        stateQueue.async {
            guard !self.isCancelled, self.isOpen else { return }
            let latestTranscriptText = self.bestAvailableTranscriptText()

            if self.isAwaitingExplicitFinalTranscript
                && !self.hasDeliveredFinalTranscript
                && !latestTranscriptText.isEmpty {
                print("[AssemblyAI] ⚠️ WebSocket error during active session, delivering partial transcript as fallback: \(error.localizedDescription)")
                self.deliverFinalTranscriptIfNeeded(latestTranscriptText)
                return
            }
            print("[AssemblyAI] ❌ Session failed with error: \(error.localizedDescription)")

            self.onError(error)
        }
    }

    private func bestAvailableTranscriptText() -> String {
        let composedTranscriptText = composeFullTranscript()
            .trimmingCharacters(in: .whitespacesAndNewlines)

        if !composedTranscriptText.isEmpty {
            return composedTranscriptText
        }

        return latestTranscriptText.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private func resolveReadyContinuationIfNeeded(with result: Result<Void, Error>) {
        stateQueue.async {
            guard !self.hasResolvedReadyContinuation else { return }
            self.hasResolvedReadyContinuation = true
            if case .success = result { self.isOpen = true }
            guard let readyContinuation = self.readyContinuation else {
                // open() hasn't stored its continuation yet; it picks this up when it does.
                self.earlyReadyResult = result
                return
            }
            readyContinuation.resume(with: result)
            self.readyContinuation = nil
        }
    }

    private static func makeWebsocketURL(
        temporaryToken: String?,
        keyterms: [String]
    ) throws -> URL {
        guard var websocketURLComponents = URLComponents(string: websocketBaseURLString) else {
            throw AssemblyAIStreamingTranscriptionProviderError(
                message: "AssemblyAI websocket URL is invalid."
            )
        }

        var queryItems = [
            URLQueryItem(name: "sample_rate", value: "16000"),
            URLQueryItem(name: "encoding", value: "pcm_s16le"),
            URLQueryItem(name: "format_turns", value: "true"),
            URLQueryItem(name: "speech_model", value: "u3-rt-pro")
        ]

        let normalizedKeyterms = keyterms
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }

        if !normalizedKeyterms.isEmpty,
           let keytermsData = try? JSONSerialization.data(withJSONObject: normalizedKeyterms),
           let keytermsJSONString = String(data: keytermsData, encoding: .utf8) {
            queryItems.append(URLQueryItem(name: "keyterms_prompt", value: keytermsJSONString))
        }

        if let temporaryToken {
            queryItems.append(URLQueryItem(name: "token", value: temporaryToken))
        }

        websocketURLComponents.queryItems = queryItems

        guard let websocketURL = websocketURLComponents.url else {
            throw AssemblyAIStreamingTranscriptionProviderError(
                message: "AssemblyAI websocket URL could not be created."
            )
        }

        return websocketURL
    }
}
