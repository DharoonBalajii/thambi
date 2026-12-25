//
//  CompanionManager+SpokenAnswer.swift
//  leanring-buddy
//
//  From the text of an answer to what the voice says, and what appears on the screen on the way.
//  The opening of an answer and all the rest of it go through here in the same way, so they fit
//  together (`AnswerOpening` has the rules for both).
//

import CoreGraphics
import Foundation

/// Something that appears on the screen as the voice begins the words it belongs to.
enum ShownWithTheVoice: Equatable {
    case target(CompanionManager.PointTarget)
    case timed(SpeechTimedTags.Event)
}

typealias SpokenPiece = AnswerOpening.Piece<ShownWithTheVoice>

/// Listens to one answer as it arrives and catches its opening.
@MainActor
final class EarlyVoice {
    private var isListening: Bool
    /// What the voice was given before the whole answer was there.
    private(set) var pieces: [SpokenPiece] = []
    var hasSpoken: Bool { !pieces.isEmpty }

    init(isAllowed: Bool) { isListening = isAllowed }

    /// The opening, once. Nil until then, and for good when this answer has none.
    func opening(in textSoFar: String) -> [SpokenPiece]? {
        guard isListening else { return nil }
        switch AnswerOpening.look(at: textSoFar) {
        case .wait: return nil
        case .none:
            isListening = false
            return nil
        case .opening(let text):
            isListening = false
            let timedTags = SpeechTimedTags.extract(from: text)
            pieces = CompanionManager.spokenPieces(CompanionManager.parsePointingCoordinates(from: timedTags.text), events: timedTags.events)
            return pieces
        }
    }
}

extension CompanionManager {

    /// The answer cut wherever something appears on the screen, so each takes effect as the voice
    /// starts its own sentence.
    static func spokenPieces(_ parseResult: PointingParseResult, events: [SpeechTimedTags.Event]) -> [SpokenPiece] {
        AnswerOpening.withWords(parseResult.speechSegments.flatMap { segment -> [SpokenPiece] in
            var pieces = SpeechTimedTags.split(segment.text)
            if pieces.isEmpty { pieces = [(segment.text, [])] }
            return pieces.enumerated().map { index, piece in
                let target = index == 0 ? segment.target : nil
                return SpokenPiece(text: piece.text, shows: (target.map { [.target($0)] } ?? [])
                    + piece.eventIndexes.filter(events.indices.contains).map { .timed(events[$0]) })
            }
        })
    }

    /// LOCAL: pointing is synced to the voice. The cursor only moves when the voice reaches the
    /// sentence that mentions each target (so the arrow lands as you hear "...and the graph is here",
    /// not 2 seconds before you hear anything), and marks and parts of a drawing appear the same way.
    /// `captures` are the pictures that were sent; empty when Thambi may not draw on the screen.
    func spokenSegments(_ pieces: [SpokenPiece], on places: BusyPlaces, in captures: [CompanionScreenCapture]) -> [SpokenSegment] {
        let mayDrawOnScreen = !captures.isEmpty
        let things = pieces.flatMap(\.shows)
        let marksToDraw = things.compactMap { thing -> ScreenMark? in
            guard mayDrawOnScreen, case .timed(.mark(let tag)) = thing else { return nil }
            return MarkPlacing.place(tag, on: places.screens)
        }
        marks.expects(marks.marksToCome + marksToDraw.count)
        if !marksToDraw.isEmpty { print("🖍️ Marks: \(marksToDraw.count) synced to the voice") }
        // Reads where the lines of text are while the voice gets ready, so marks can fit them.
        let textLines = MarkTextLineReader(for: marksToDraw, in: captures)

        // Names of things on the screen are the student's business: only the count is logged.
        let targetCount = !mayDrawOnScreen ? 0 : things.count { if case .target = $0 { true } else { false } }
        pendingSpeechSyncedPointTargetCount += targetCount
        print("🎯 Element pointing: \(targetCount) target(s) synced to the voice")

        return pieces.map { piece in
            guard !piece.shows.isEmpty else { return SpokenSegment(text: piece.text, onSegmentStartedSpeaking: nil) }
            return SpokenSegment(text: piece.text, onSegmentStartedSpeaking: { [weak self] in
                self?.show(piece.shows, on: places, textLines: textLines, mayDrawOnScreen: mayDrawOnScreen)
            })
        }
    }

    /// The voice has reached these. Their places are worked out now: by this time it is known where
    /// the screen is busy.
    private func show(_ things: [ShownWithTheVoice], on places: BusyPlaces, textLines: MarkTextLineReader, mayDrawOnScreen: Bool) {
        var isBuddyFree = true
        for case .target(let target) in things where mayDrawOnScreen {
            guard let resolved = Self.resolvePointTarget(target, on: places.screens) else { continue }
            isBuddyFree = false
            pointAtTargetAsVoiceReachesIt(resolved)
        }
        for case .timed(let event) in things {
            switch event {
            case .revealStep: drawingPanelController.revealNextStep()
            case .mark(let tag):
                guard mayDrawOnScreen, ScreenEyeControl.shared.isOpenNow(), let mark = MarkPlacing.place(tag, on: places.screens) else { continue }
                // One buddy: when he points at something here, the marks draw themselves.
                marks.show(textLines.snapped(mark), layoutMap: places.map(on: mark.displayFrame), withBuddy: isBuddyFree)
            }
        }
    }

    // MARK: - The opening

    /// Called with every piece of the answer that arrives. Says its opening as soon as it is there.
    func sayOpening(of textSoFar: String, with early: EarlyVoice, on places: BusyPlaces, in captures: [CompanionScreenCapture]) {
        // A piece that was already on its way when the student stopped the answer.
        guard !Task.isCancelled, let pieces = early.opening(in: textSoFar) else { return }
        var segments = spokenSegments(pieces, on: places, in: captures)
        guard let first = segments.first else { return }
        segments[0] = SpokenSegment(text: first.text, onSegmentStartedSpeaking: { [weak self] in
            // The spinner stays until the voice is heard.
            self?.voiceState = .responding
            self?.startBargeInListeningIfEnabled()
            first.onSegmentStartedSpeaking?()
        })
        print("🔊 The opening is spoken while the rest arrives")
        systemSpeechTTSClient.speakOpening(segments)
    }

    /// Adds the rest of the answer to its opening, and returns once the voice is heard.
    func sayRest(_ segments: [SpokenSegment], onSpeechFinished: @escaping @MainActor () -> Void) async throws {
        if segments.allSatisfy({ $0.text.isEmpty }) {
            // Nothing more to say, but maybe something to show.
            for segment in segments { segment.onSegmentStartedSpeaking?() }
        }
        systemSpeechTTSClient.appendSegments(segments, isLast: true, onSpeechFinished: onSpeechFinished)
        while voiceState == .processing, systemSpeechTTSClient.isPlaying { try await Task.sleep(for: .milliseconds(40)) }
    }

    /// The rest of the answer never came. What was begun is finished, and the panel says what
    /// happened: a second voice in the middle of an answer would only confuse.
    func endAfterOpening(because error: Error) {
        answerProblem = ThambiCloud.spokenErrorText(for: error)
        systemSpeechTTSClient.appendSegments([], isLast: true, onSpeechFinished: { [weak self] in
            self?.bargeInMonitor.stop()
            self?.pendingSpeechSyncedPointTargetCount = 0
            self?.isAnswerInProgress = false
            self?.marks.answerEnded()
            self?.clearStudentSketchesSoon()
            // The voice may have begun after the answer was given up.
            if self?.voiceState == .responding { self?.voiceState = .idle }
        })
    }
}
