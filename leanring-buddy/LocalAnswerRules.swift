//
//  LocalAnswerRules.swift
//  leanring-buddy
//
//  The rules for answers made on this Mac: when to use them, what fits in a small model's memory,
//  and how to read what Ollama sends back.
//
//  Pure Foundation, no UI, so it can be unit-tested on its own.
//

import Foundation

nonisolated enum AnswerEngine: String, CaseIterable, Sendable {
    /// The cloud when there is internet, this Mac when there isn't.
    case automatic
    case cloud
    case onThisMac

    var title: String {
        switch self {
        case .automatic: return "Cloud, or this Mac offline"
        case .cloud: return "Cloud only"
        case .onThisMac: return "On this Mac only (free)"
        }
    }

    private static let key = "answerEngine"
    static var current: AnswerEngine {
        get {
            guard ThambiFeatures.answersOnThisMac else { return .cloud }
            return UserDefaults.standard.string(forKey: key).flatMap(AnswerEngine.init(rawValue:)) ?? .automatic
        }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: key) }
    }

    /// Where this question goes. Nil: nowhere can answer it.
    func place(isOnline: Bool, hasLocalModel: Bool) -> Place? {
        switch self {
        case .cloud: return isOnline ? .cloud : nil
        case .onThisMac: return hasLocalModel ? .thisMac : nil
        case .automatic: return isOnline ? .cloud : (hasLocalModel ? .thisMac : nil)
        }
    }

    enum Place: Equatable, Sendable { case cloud, thisMac }
}

nonisolated enum LocalAnswerRules {
    /// Apple's model has 4,096 tokens for everything; Ollama is asked for twice that.
    static let smallContextCharacters = 7_200
    static let ollamaContextTokens = 8_192

    static let systemPrompt = """
    You are Thambi, a study buddy for college students. Answer the question in clear, simple markdown. Start with the direct answer, then explain why. Keep it short unless asked for detail. Never invent page numbers, sources or quotes. If you are not sure, say so.
    """

    /// As many passages as fit, best first, each cut rather than dropped when little room is left.
    static func fitting(_ sources: [StudySource], characters: Int) -> [StudySource] {
        var left = characters
        var kept: [StudySource] = []
        for source in sources {
            guard left >= 300 else { break }
            var source = source
            source.text = String(source.text.prefix(min(left, 1_400)))
            left -= source.text.count + 120
            kept.append(source)
        }
        return kept
    }

    /// Which installed Ollama model to use: one the student named, else a general one that isn't
    /// too big for a laptop. Embedding and vision-only models can't answer.
    static func canAnswer(_ name: String) -> Bool {
        !["embed", "bge", "minilm", "whisper", "clip", "rerank"].contains { name.lowercased().contains($0) }
    }

    static func bestModel(_ installed: [(name: String, bytes: Int)], chosen: String?, memoryBytes: UInt64) -> String? {
        let usable = installed.filter { canAnswer($0.name) }
        if let chosen, usable.contains(where: { $0.name == chosen }) { return chosen }
        // A model needs about its file size in memory, and the Mac needs the rest.
        let limit = Int(Double(memoryBytes) * 0.55)
        let fits = usable.filter { $0.bytes <= limit }
        // Ollama's own library before other people's uploads, whose behaviour nobody has checked.
        let trusted = fits.filter { !$0.name.contains("/") }
        let general = (trusted.isEmpty ? fits : trusted).filter { !$0.name.lowercased().contains("code") }
        return (general.isEmpty ? fits : general).max { $0.bytes < $1.bytes }?.name
    }

    static func models(fromTags data: Data) -> [(name: String, bytes: Int)] {
        guard let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any], let models = json["models"] as? [[String: Any]] else { return [] }
        return models.compactMap { model in (model["name"] as? String).map { ($0, model["size"] as? Int ?? 0) } }
    }

    /// One line of Ollama's streamed reply.
    static func chunk(fromLine line: String) -> (text: String, isDone: Bool, error: String?)? {
        guard let data = line.data(using: .utf8), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        if let error = json["error"] as? String { return ("", true, error) }
        return ((json["message"] as? [String: Any])?["content"] as? String ?? "", json["done"] as? Bool ?? false, nil)
    }

    /// Small models sometimes think aloud; that part isn't the answer.
    static func withoutThinking(_ text: String) -> String {
        var result = text.replacingOccurrences(of: #"<think>[\s\S]*?</think>"#, with: "", options: .regularExpression)
        if let open = result.range(of: "<think>") { result = String(result[..<open.lowerBound]) }
        return result.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
