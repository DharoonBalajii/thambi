//
//  MarkTextLines.swift
//  leanring-buddy
//
//  Where the lines of text are in a question's own picture, so that a box, a band or an underline
//  can be moved onto the line it means (`MarkSnapping`). Read on this Mac, only when an answer has
//  such a mark, and only the places are kept: the words are thrown away unread.
//

import CoreGraphics
import Foundation
import Vision

nonisolated enum MarkTextLines {
    /// The lines in a picture, in the points of the screen it was taken of. The quick reader is used:
    /// it finds the places as well as the careful one, in a few hundredths of a second.
    static func read(jpeg: Data, screen: CGSize) -> [CGRect] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .fast
        request.usesLanguageCorrection = false
        do { try VNImageRequestHandler(data: jpeg).perform([request]) } catch { return [] }
        return (request.results ?? []).map { line in
            let box = line.boundingBox // parts of the picture, from its lower left
            return CGRect(x: box.minX * screen.width, y: (1 - box.maxY) * screen.height, width: box.width * screen.width, height: box.height * screen.height)
        }
    }
}

/// The lines of the pictures of one answer, read while the voice gets ready. A mark the voice
/// reaches before they are there is drawn where the AI said: nothing ever waits for them.
@MainActor
final class MarkTextLineReader {
    private var lines: [(displayFrame: CGRect, rects: [CGRect])] = []

    init(for marks: [ScreenMark], in captures: [CompanionScreenCapture]) {
        let wanted = captures.filter { capture in marks.contains { MarkSnapping.canSnap($0.kind) && $0.displayFrame == capture.displayFrame } }
        guard !wanted.isEmpty else { return }
        let pictures = wanted.map { (jpeg: $0.imageData, displayFrame: $0.displayFrame) }, startedAt = MarkClock.now
        Task { [weak self] in
            for picture in pictures {
                let rects = await Task.detached(priority: .userInitiated) { MarkTextLines.read(jpeg: picture.jpeg, screen: picture.displayFrame.size) }.value
                // Later than this the voice is well on its way: marks of one answer should not
                // be placed in two different ways.
                guard let self, MarkClock.now - startedAt <= MarkSnapping.timeLimit else { return }
                lines.append((picture.displayFrame, rects))
            }
        }
    }

    func snapped(_ mark: ScreenMark) -> ScreenMark {
        guard let found = lines.first(where: { $0.displayFrame == mark.displayFrame }) else { return mark }
        return MarkSnapping.snapped(mark, to: found.rects)
    }
}
