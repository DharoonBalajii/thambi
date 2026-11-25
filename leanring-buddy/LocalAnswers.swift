//
//  LocalAnswers.swift
//  leanring-buddy
//
//  Answers made on this Mac, for when there is no internet or the student wants nothing sent:
//  Apple's own model (macOS 26 with Apple Intelligence on) or a model the student already has in
//  Ollama. Thambi never downloads a model and never starts Ollama by itself.
//

import Combine
import Foundation
import Network
#if canImport(FoundationModels)
import FoundationModels
#endif

/// Whether this Mac has a way to the internet. Cheap to ask; kept up to date by the system.
@MainActor
final class ThambiNetwork: ObservableObject {
    static let shared = ThambiNetwork()
    @Published private(set) var isOnline = true
    private let monitor = NWPathMonitor()

    private init() {
        monitor.pathUpdateHandler = { [weak self] path in
            let online = path.status != .unsatisfied
            Task { @MainActor in self?.isOnline = online }
        }
        monitor.start(queue: DispatchQueue(label: "com.dharoon.thambi.network", qos: .utility))
    }
}

@MainActor
final class LocalAnswers: ObservableObject {
    static let shared = LocalAnswers()

    enum Model: Equatable {
        case apple
        case ollama(String)
        var name: String {
            switch self {
            case .apple: return "Apple's on-device model"
            case .ollama(let name): return name
            }
        }
    }

    enum LocalError: LocalizedError {
        case none, failed(String)
        var errorDescription: String? {
            switch self {
            case .none: return "No model on this Mac can answer. Turn on Apple Intelligence, or open Ollama if you use it."
            case .failed(let reason): return reason
            }
        }
    }

    @Published private(set) var model: Model?
    @Published var engine: AnswerEngine = .current { didSet { AnswerEngine.current = engine } }
    /// Models the student has in Ollama, to choose from.
    @Published private(set) var ollamaModels: [String] = []
    /// Why Apple's model can't be used, for the settings line.
    @Published private(set) var appleStatus = ""

    private nonisolated static let ollama = URL(string: "http://127.0.0.1:11434")!
    /// Never follows a redirect off this Mac, never keeps anything on disk.
    private nonisolated static let session: URLSession = {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 120
        configuration.connectionProxyDictionary = [:]
        return URLSession(configuration: configuration, delegate: StayOnThisMac(), delegateQueue: nil)
    }()

    private nonisolated final class StayOnThisMac: NSObject, URLSessionTaskDelegate, Sendable {
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                        completionHandler: @escaping @Sendable (URLRequest?) -> Void) { completionHandler(nil) }
    }

    /// Looks for a model. Called when the Ask page or settings open, and before an offline answer.
    @discardableResult
    func refresh() async -> Model? {
        appleStatus = Self.appleAvailability() ?? "Ready"
        if Self.appleAvailability() == nil {
            model = .apple
        } else {
            var request = URLRequest(url: Self.ollama.appendingPathComponent("api/tags"))
            request.timeoutInterval = 1.5
            let data = (try? await Self.session.data(for: request))?.0 ?? Data()
            let installed = LocalAnswerRules.models(fromTags: data)
            ollamaModels = installed.map(\.name).filter(LocalAnswerRules.canAnswer)
            let name = LocalAnswerRules.bestModel(installed, chosen: UserDefaults.standard.string(forKey: "ollamaModel"),
                                                  memoryBytes: ProcessInfo.processInfo.physicalMemory)
            model = name.map { .ollama($0) }
        }
        return model
    }

    func choose(_ name: String) {
        UserDefaults.standard.set(name, forKey: "ollamaModel")
        Task { await refresh() }
    }

    /// Nil when Apple's model can be used.
    private static func appleAvailability() -> String? {
        #if canImport(FoundationModels)
        if #available(macOS 26.0, *) {
            switch SystemLanguageModel.default.availability {
            case .available: return nil
            case .unavailable(.appleIntelligenceNotEnabled): return "Apple Intelligence is off in System Settings"
            case .unavailable(.deviceNotEligible): return "This Mac can't run Apple Intelligence"
            case .unavailable(.modelNotReady): return "Apple's model is still downloading"
            case .unavailable: return "Apple's model isn't available"
            }
        }
        #endif
        return "Needs macOS 26"
    }

    /// Characters of passages that fit beside the question and the answer.
    var sourceCharacters: Int {
        switch model {
        case .apple, nil: return 4_200
        case .ollama: return 9_000
        }
    }

    /// Streams an answer; `onText` gets the whole text so far.
    func answer(system: String, history: [(userPlaceholder: String, assistantResponse: String)] = [], document: String?, prompt: String, maximumOutputTokens: Int,
                onText: @escaping @MainActor @Sendable (String) -> Void) async throws -> String {
        var current = model
        if current == nil { current = await refresh() }
        guard let current else { throw LocalError.none }
        let question = (document.map { $0 + "\n\n" } ?? "") + prompt
        switch current {
        case .apple: return try await answerWithApple(system: system, history: history, prompt: question, maximumOutputTokens: maximumOutputTokens, onText: onText)
        case .ollama(let name): return try await answerWithOllama(name, system: system, history: history, prompt: question, maximumOutputTokens: maximumOutputTokens, onText: onText)
        }
    }

    private func answerWithApple(system: String, history: [(userPlaceholder: String, assistantResponse: String)], prompt: String, maximumOutputTokens: Int,
                                 onText: @escaping @MainActor @Sendable (String) -> Void) async throws -> String {
        #if canImport(FoundationModels)
        if #available(macOS 26.0, *) {
            // Only the last turn fits beside the passages.
            var full = prompt
            if let last = history.last {
                full = "Earlier the student asked: \(last.userPlaceholder.prefix(300))\nYou answered: \(last.assistantResponse.prefix(600))\n\n" + prompt
            }
            return try await AppleModel.answer(system: system, prompt: String(full.prefix(LocalAnswerRules.smallContextCharacters)), tokens: min(maximumOutputTokens, 900), onText: onText)
        }
        #endif
        throw LocalError.none
    }

    private func answerWithOllama(_ name: String, system: String, history: [(userPlaceholder: String, assistantResponse: String)], prompt: String, maximumOutputTokens: Int,
                                  onText: @escaping @MainActor @Sendable (String) -> Void) async throws -> String {
        var messages: [[String: String]] = [["role": "system", "content": system]]
        for turn in history.suffix(2) {
            messages.append(["role": "user", "content": String(turn.userPlaceholder.prefix(400))])
            messages.append(["role": "assistant", "content": String(turn.assistantResponse.prefix(900))])
        }
        messages.append(["role": "user", "content": prompt])
        var request = URLRequest(url: Self.ollama.appendingPathComponent("api/chat"))
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject: [
            "model": name, "messages": messages, "stream": true, "think": false,
            "options": ["num_ctx": LocalAnswerRules.ollamaContextTokens, "num_predict": min(maximumOutputTokens, 1_500), "temperature": 0.3]
        ])
        do {
            let (bytes, response) = try await Self.session.bytes(for: request)
            guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw LocalError.failed("Ollama couldn't run \(name).") }
            var text = ""
            for try await line in bytes.lines {
                try Task.checkCancellation()
                guard let chunk = LocalAnswerRules.chunk(fromLine: line) else { continue }
                if let error = chunk.error { throw LocalError.failed("Ollama: \(error.prefix(140))") }
                text += chunk.text
                onText(LocalAnswerRules.withoutThinking(text))
                // A model stuck repeating itself.
                if chunk.isDone || text.count > 20_000 { break }
            }
            return LocalAnswerRules.withoutThinking(text)
        } catch let error as URLError where error.code != .cancelled {
            model = nil
            throw LocalError.failed("Ollama isn't answering. Is it open?")
        }
    }
}

#if canImport(FoundationModels)
@available(macOS 26.0, *)
@MainActor
private enum AppleModel {
    static func answer(system: String, prompt: String, tokens: Int, onText: @escaping @MainActor @Sendable (String) -> Void) async throws -> String {
        let session = LanguageModelSession(instructions: system)
        let stream = session.streamResponse(to: prompt, options: GenerationOptions(maximumResponseTokens: tokens))
        var latest = ""
        do {
            for try await snapshot in stream {
                latest = snapshot.content
                onText(latest)
            }
        } catch {
            if error is CancellationError { throw error }
            // What was written before it stopped is still worth showing.
            guard latest.count > 80 else {
                throw LocalAnswers.LocalError.failed("Apple's model couldn't answer that one. Try asking it differently, or use the cloud.")
            }
        }
        return latest
    }
}
#endif
