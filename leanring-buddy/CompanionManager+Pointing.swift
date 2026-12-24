//
//  CompanionManager+Pointing.swift
//  leanring-buddy
//
//  Reading the pointing tags out of an answer and working out where on screen they are.
//

import AVFoundation
import Combine
import Foundation
import ScreenCaptureKit
import SwiftUI

extension CompanionManager {

    // MARK: - Point Tag Parsing

    /// One element Claude wants to point at (LOCAL: Claude may now return several, in order).
    struct PointTarget {
        let coordinate: CGPoint
        let label: String?
        /// Which screen the coordinate refers to (1-based), or nil to default to cursor screen.
        let screenNumber: Int?
    }

    /// A piece of the spoken answer, optionally carrying a target to point at the moment the
    /// voice starts saying it (LOCAL: this is what keeps the cursor and the voice in sync).
    struct SpeechSegment {
        let text: String
        let target: PointTarget?
    }

    /// Result of parsing the [POINT:...] tag(s) from Claude's response.
    struct PointingParseResult {
        /// The response text with every [POINT:...] tag removed — this is what gets spoken.
        let spokenText: String
        /// The FIRST target's pixel coordinate, or nil if Claude said "none" or no tag was found.
        let coordinate: CGPoint?
        /// The FIRST target's label (e.g. "run button"), or "none".
        let elementLabel: String?
        /// The FIRST target's screen (1-based), or nil to default to cursor screen.
        let screenNumber: Int?
        /// LOCAL: any further targets, in the order Claude mentioned them.
        let additionalTargets: [PointTarget]
        /// LOCAL: the answer cut into voice-ordered pieces; each piece's target fires when the voice reaches it.
        let speechSegments: [SpeechSegment]
    }

    /// Maximum number of elements Thambi will point at for one answer.
    /// Fifteen covers a full step-by-step walkthrough, one arrow per step.
    static let maximumPointTargetsPerAnswer = 15

    /// Parses every [POINT:x,y:label:screenN] / [POINT:none] tag in Claude's response, wherever it
    /// appears. Returns the spoken text (all tags removed), the targets, and the answer cut into
    /// segments so each target can be pointed at exactly when the voice reaches its sentence.
    static func parsePointingCoordinates(from responseText: String) -> PointingParseResult {
        func resultWithoutTargets(spokenText: String, elementLabel: String?) -> PointingParseResult {
            PointingParseResult(
                spokenText: spokenText, coordinate: nil, elementLabel: elementLabel, screenNumber: nil,
                additionalTargets: [],
                speechSegments: spokenText.isEmpty ? [] : [SpeechSegment(text: spokenText, target: nil)]
            )
        }

        // Match [POINT:none] or [POINT:123,456:label] or [POINT:123,456:label:screen2].
        // Groups: 2 = x, 3 = y, 4 = label, 5 = screen number (group 1 is the whole alternative).
        let pattern = #"\[POINT:(none|(\d+)\s*,\s*(\d+)(?::([^\]:\s][^\]:]*?))?(?::screen(\d+))?)\]"#

        guard let regex = try? NSRegularExpression(pattern: pattern, options: []) else {
            return resultWithoutTargets(spokenText: responseText, elementLabel: nil)
        }
        let fullRange = NSRange(responseText.startIndex..., in: responseText)
        let tagMatches = regex.matches(in: responseText, options: [], range: fullRange)

        guard !tagMatches.isEmpty else {
            // No tag found at all
            return resultWithoutTargets(spokenText: responseText, elementLabel: nil)
        }

        func tidied(_ text: String) -> String {
            text.replacingOccurrences(of: #"[ \t]{2,}"#, with: " ", options: .regularExpression)
                .trimmingCharacters(in: .whitespacesAndNewlines)
        }

        // 1. Walk the tags, cutting the text into (text before the tag, that tag's target) pieces.
        struct RawPiece {
            var text: String
            var target: PointTarget?
        }
        var rawPieces: [RawPiece] = []
        var pieceStart = responseText.startIndex
        var acceptedTargetCount = 0
        for tagMatch in tagMatches {
            guard let tagRange = Range(tagMatch.range, in: responseText) else { continue }
            let textBeforeTag = tidied(String(responseText[pieceStart..<tagRange.lowerBound]))
            pieceStart = tagRange.upperBound

            var target: PointTarget? = nil
            if acceptedTargetCount < maximumPointTargetsPerAnswer,
               let xRange = Range(tagMatch.range(at: 2), in: responseText),
               let yRange = Range(tagMatch.range(at: 3), in: responseText),
               let x = Double(responseText[xRange]),
               let y = Double(responseText[yRange]) {
                var elementLabel: String? = nil
                if let labelRange = Range(tagMatch.range(at: 4), in: responseText) {
                    elementLabel = String(responseText[labelRange]).trimmingCharacters(in: .whitespaces)
                }
                var screenNumber: Int? = nil
                if let screenRange = Range(tagMatch.range(at: 5), in: responseText) {
                    screenNumber = Int(responseText[screenRange])
                }
                target = PointTarget(coordinate: CGPoint(x: x, y: y), label: elementLabel, screenNumber: screenNumber)
                acceptedTargetCount += 1
            }
            rawPieces.append(RawPiece(text: textBeforeTag, target: target))
        }
        let trailingText = tidied(String(responseText[pieceStart...]))
        if !trailingText.isEmpty {
            rawPieces.append(RawPiece(text: trailingText, target: nil))
        }

        // 2. A tag with no sentence of its own (e.g. several tags stacked at the end) joins the
        //    previous piece; those stacked targets are then spread across that piece's sentences
        //    so the cursor still moves as the voice goes.
        struct Block {
            var text: String
            var targets: [PointTarget]
        }
        var blocks: [Block] = []
        for piece in rawPieces {
            if piece.text.isEmpty {
                guard let target = piece.target else { continue }
                if blocks.isEmpty {
                    blocks.append(Block(text: "", targets: [target]))
                } else {
                    blocks[blocks.count - 1].targets.append(target)
                }
            } else {
                blocks.append(Block(text: piece.text, targets: piece.target.map { [$0] } ?? []))
            }
        }

        var speechSegments: [SpeechSegment] = []
        for block in blocks {
            if block.targets.count <= 1 || block.text.isEmpty {
                speechSegments.append(SpeechSegment(text: block.text, target: block.targets.first))
                continue
            }
            var sentences = SpeechSentenceSplitter.sentences(in: block.text)
            if sentences.isEmpty { sentences = [block.text] }

            var targetBySentenceIndex: [Int: PointTarget] = [:]
            var nextFreeSentenceIndex = 0
            for (targetOffset, target) in block.targets.enumerated() {
                let evenlySpreadIndex = targetOffset * sentences.count / block.targets.count
                let chosenIndex = max(evenlySpreadIndex, nextFreeSentenceIndex)
                guard chosenIndex < sentences.count else {
                    print("⚠️ Pointing: more targets than sentences; one dropped")
                    continue
                }
                targetBySentenceIndex[chosenIndex] = target
                nextFreeSentenceIndex = chosenIndex + 1
            }
            for (sentenceIndex, sentence) in sentences.enumerated() {
                speechSegments.append(SpeechSegment(text: sentence, target: targetBySentenceIndex[sentenceIndex]))
            }
        }

        let pointTargets = speechSegments.compactMap { $0.target }
        let spokenText = tidied(speechSegments.map(\.text).filter { !$0.isEmpty }.joined(separator: " "))

        guard let firstTarget = pointTargets.first else {
            return PointingParseResult(
                spokenText: spokenText, coordinate: nil, elementLabel: "none", screenNumber: nil,
                additionalTargets: [], speechSegments: spokenText.isEmpty ? [] : [SpeechSegment(text: spokenText, target: nil)]
            )
        }
        return PointingParseResult(
            spokenText: spokenText,
            coordinate: firstTarget.coordinate,
            elementLabel: firstTarget.label,
            screenNumber: firstTarget.screenNumber,
            additionalTargets: Array(pointTargets.dropFirst()),
            speechSegments: speechSegments
        )
    }

    // MARK: - Multi-target pointing (LOCAL ADDITION)

    /// A point target already converted to real screen coordinates, ready for the overlay.
    struct ResolvedPointTarget {
        let globalLocation: CGPoint
        let displayFrame: CGRect
        let label: String?
        /// Where the busy parts of that screen are, for content-aware arrow placement (may be nil).
        let layoutMap: ScreenBusynessMap?
    }

    var hasPendingSpeechSyncedPointTargets: Bool { pendingSpeechSyncedPointTargetCount > 0 }

    /// Called by the voice the moment it starts saying the sentence that mentions this target.
    func pointAtTargetAsVoiceReachesIt(_ target: ResolvedPointTarget) {
        // Switched off while the answer is being spoken: it is no longer looking at the screen.
        guard ScreenEyeControl.shared.isOpenNow() else { return }
        pendingSpeechSyncedPointTargetCount = max(0, pendingSpeechSyncedPointTargetCount - 1)
        detectedElementBubbleText = target.label
        detectedElementLayoutMap = target.layoutMap
        detectedElementScreenLocation = target.globalLocation
        detectedElementDisplayFrame = target.displayFrame
    }

    /// Converts a point target (screenshot pixel space, top-left origin) into global AppKit screen
    /// coordinates, picking the screen Claude named or falling back to the cursor's screen.
    static func resolvePointTarget(
        _ pointTarget: PointTarget,
        screenCaptures: [CompanionScreenCapture],
        busynessMaps: [ScreenBusynessMap?]
    ) -> ResolvedPointTarget? {
        let targetScreenIndex: Int? = {
            if let screenNumber = pointTarget.screenNumber,
               screenNumber >= 1 && screenNumber <= screenCaptures.count {
                return screenNumber - 1
            }
            return screenCaptures.firstIndex(where: { $0.isCursorScreen })
        }()
        guard let targetScreenIndex else { return nil }
        let targetScreenCapture = screenCaptures[targetScreenIndex]
        let layoutMap = targetScreenIndex < busynessMaps.count ? busynessMaps[targetScreenIndex] : nil

        // Claude's coordinates are in the screenshot's pixel space (top-left origin, e.g. 1280x831).
        // Scale to the display's point space (e.g. 1512x982), then convert to AppKit global coords.
        let screenshotWidth = CGFloat(targetScreenCapture.screenshotWidthInPixels)
        let screenshotHeight = CGFloat(targetScreenCapture.screenshotHeightInPixels)
        let displayWidth = CGFloat(targetScreenCapture.displayWidthInPoints)
        let displayHeight = CGFloat(targetScreenCapture.displayHeightInPoints)
        let displayFrame = targetScreenCapture.displayFrame

        // Clamp to screenshot coordinate space
        let clampedX = max(0, min(pointTarget.coordinate.x, screenshotWidth))
        let clampedY = max(0, min(pointTarget.coordinate.y, screenshotHeight))

        // Scale from screenshot pixels to display points
        let displayLocalX = clampedX * (displayWidth / screenshotWidth)
        let displayLocalY = clampedY * (displayHeight / screenshotHeight)

        // Convert from top-left origin (screenshot) to bottom-left origin (AppKit)
        let appKitY = displayHeight - displayLocalY

        return ResolvedPointTarget(
            globalLocation: CGPoint(x: displayLocalX + displayFrame.origin.x, y: appKitY + displayFrame.origin.y),
            displayFrame: displayFrame,
            label: pointTarget.label,
            layoutMap: layoutMap
        )
    }
}
