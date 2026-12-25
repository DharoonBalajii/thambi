//
//  AnswerParts.swift
//  leanring-buddy
//
//  A written answer cut into what is drawn: lines of text, formulas on their own and code. Reading
//  the markdown costs more than drawing it, so what was read is kept by its text and an answer that
//  scrolls back into view is not read again.
//

import Foundation

enum AnswerParts {
    enum Part: Equatable {
        case lines([NotesMarkdown.Line])
        case formula(String)
        case code(String)
    }

    private final class Read {
        let parts: [Part]
        init(_ parts: [Part]) { self.parts = parts }
    }

    private static let kept: NSCache<NSString, Read> = {
        let cache = NSCache<NSString, Read>()
        cache.countLimit = 60
        return cache
    }()

    /// `isGrowing`: more text is on its way, so this one is not worth keeping.
    static func of(_ text: String, isGrowing: Bool = false) -> [Part] {
        if let read = kept.object(forKey: text as NSString) { return read.parts }
        let parts = read(text)
        if !isGrowing { kept.setObject(Read(parts), forKey: text as NSString) }
        return parts
    }

    static func read(_ text: String) -> [Part] {
        var result: [Part] = []
        var buffer: [String] = []
        var isInCode = false
        func close() {
            let joined = buffer.joined(separator: "\n")
            buffer = []
            guard !joined.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
            if isInCode { result.append(.code(joined)) } else { result += withFormulas(joined) }
        }
        for line in text.components(separatedBy: "\n") {
            if line.trimmingCharacters(in: .whitespaces).hasPrefix("```") {
                close()
                isInCode.toggle()
            } else {
                buffer.append(line)
            }
        }
        close()
        return result
    }

    /// Text with its formulas set apart.
    private static func withFormulas(_ markdown: String) -> [Part] {
        StudyMath.pieces(of: markdown).map { piece in
            switch piece {
            case .text(let text): return .lines(NotesMarkdown.lines(from: text))
            case .formula(let latex): return .formula(latex)
            }
        }
    }
}
