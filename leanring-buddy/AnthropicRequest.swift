//
//  AnthropicRequest.swift
//  leanring-buddy
//
//  Everything that goes into one question to the AI, and how it is put together: which text goes
//  into which block, and which blocks the AI service may keep between questions (a kept block is
//  read again at a tenth of the price). Pure, so it is unit-tested and can be built away from the
//  main thread: with pictures it is one to three megabytes.
//
//  The order of the system blocks is what makes keeping work: a kept block is only found again
//  when everything before it is letter for letter the same.
//
//    1. common      the app's own instructions, the same for every student. Kept.
//    2. personal    what differs between students or settings. Never kept on its own.
//    3. subject     a subject the student keeps in memory. Kept for an hour.
//    4. document    the PDF open in front. Kept.
//    5. extra       instructions only some questions need (a drawing, marks). Kept if there is room.
//    6. passages    picked from the library for this one question. Always last, never kept.
//
//  Core/Ai/AnthropicRequest.cs is the same for Windows.
//

import Foundation

nonisolated struct AnthropicRequest: Sendable {

    struct Picture: Sendable {
        var data: Data
        var label: String
    }

    /// An earlier question and its answer.
    struct Exchange: Equatable, Sendable {
        var question: String
        var answer: String
    }

    /// Only these can ever be billed.
    static let allowedModels: Set<String> = ["anthropic/claude-haiku-5.5", "anthropic/claude-sonnet-5.5", ThambiCloud.deepSeekModelID]
    static let defaultModel = "anthropic/claude-haiku-5.5"
    /// Long spoken answers fit comfortably; one bad request can't run up cost.
    static let maximumOutputTokens = 1500
    /// The most any request may ask for: a 16-mark answer or a full page read from its picture.
    static let hardMaximumOutputTokens = 3000

    var model: String
    /// Block 1. Nothing that differs between two students may be in here.
    var systemPrompt: String
    /// Block 2.
    var personalInstructions: String?
    /// Block 3.
    var subjectMemoryText: String?
    /// Block 4.
    var documentText: String?
    /// Block 5.
    var extraInstructions: String?
    /// Block 6.
    var passagesText: String?
    var maximumOutputTokens = AnthropicRequest.maximumOutputTokens
    var images: [Picture] = []
    /// Oldest first.
    var history: [Exchange] = []
    /// Lets the AI service keep the conversation up to here, for the next question.
    var marksEndOfHistory = false
    var userPrompt: String

    func makeRequestBody() -> [String: Any] {
        let model = Self.allowedModels.contains(self.model) ? self.model : Self.defaultModel
        // An exchange without an answer, or without a question, tells the AI nothing, and an empty
        // text is refused: it would make every later question fail.
        let history = self.history.filter { !Self.isBlank($0.question) && !Self.isBlank($0.answer) }

        let blocks: [(place: CacheMarks.Place?, text: String?)] = [
            (.common, systemPrompt), (nil, personalInstructions), (.subject, subjectMemoryText),
            (.document, documentText), (.extra, extraInstructions), (nil, passagesText)
        ]
        let present = blocks.compactMap { block in block.text.flatMap { Self.isBlank($0) ? nil : (place: block.place, text: $0) } }
        var wanted = Set(present.compactMap(\.place))
        if marksEndOfHistory, !history.isEmpty { wanted.insert(.history) }
        let marked = CacheMarks.kept(of: wanted)
        // Blocks kept for an hour must come before blocks kept for five minutes, so with a subject
        // in memory the instructions in front of it are kept for an hour too.
        let hourPlaces: Set<CacheMarks.Place> = marked.contains(.subject) ? [.common, .subject] : []

        func textBlock(_ text: String, _ place: CacheMarks.Place?) -> [String: Any] {
            var block: [String: Any] = ["type": "text", "text": text]
            if let place, marked.contains(place) {
                block["cache_control"] = hourPlaces.contains(place) ? ["type": "ephemeral", "ttl": "1h"] : ["type": "ephemeral"]
            }
            return block
        }

        var messages: [[String: Any]] = []
        for (index, exchange) in history.enumerated() {
            messages.append(["role": "user", "content": exchange.question])
            let isMarked = index == history.count - 1 && marked.contains(.history)
            messages.append(["role": "assistant", "content": isMarked ? [textBlock(exchange.answer, .history)] : exchange.answer])
        }
        var question: [[String: Any]] = []
        for image in images {
            question.append(["type": "image", "source": ["type": "base64", "media_type": Self.mediaType(of: image.data), "data": image.data.base64EncodedString()]])
            question.append(["type": "text", "text": image.label])
        }
        question.append(["type": "text", "text": userPrompt])
        messages.append(["role": "user", "content": question])

        var body: [String: Any] = [
            "model": model,
            "max_tokens": min(maximumOutputTokens, Self.hardMaximumOutputTokens),
            "stream": true,
            "system": present.map { textBlock($0.text, $0.place) },
            "messages": messages
        ]
        // Haiku's hidden reasoning only adds cost and delay to short spoken answers; DeepSeek
        // honours the same switch (measured: no extra tokens). Sonnet 5.5 rejects it.
        if model == Self.defaultModel || model == ThambiCloud.deepSeekModelID {
            body["thinking"] = ["type": "disabled"]
        }
        return body
    }

    /// The request as it is sent. Slow with pictures: call it away from the main thread.
    func makeRequestData() throws -> Data {
        try JSONSerialization.data(withJSONObject: makeRequestBody())
    }

    private static func isBlank(_ text: String) -> Bool { text.allSatisfy(\.isWhitespace) }

    /// Screen pictures are JPEG, pasted ones PNG. The API refuses a picture that is not what it
    /// says it is, so the first bytes decide.
    private static func mediaType(of image: Data) -> String {
        image.starts(with: [0x89, 0x50, 0x4E, 0x47]) ? "image/png" : "image/jpeg"
    }
}
