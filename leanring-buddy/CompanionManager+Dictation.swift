//
//  CompanionManager+Dictation.swift
//  leanring-buddy
//
//  Typing by voice into any app, and tidying the words first.
//

import AVFoundation
import Combine
import Foundation
import ScreenCaptureKit
import SwiftUI

extension CompanionManager {

    // MARK: - Type anywhere by voice

    /// How long the keys must be held before Thambi starts listening, so ordinary shortcuts that
    /// pass through the same keys (Option + Command + V) never start a recording.
    static let typeAnywhereHoldDelayNanoseconds: UInt64 = 250_000_000

    func handleDictationShortcutTransition(_ transition: BuddyPushToTalkShortcut.ShortcutTransition) {
        switch transition {
        case .pressed:
            guard hasCompletedOnboarding, allPermissionsGranted,
                  !buddyDictationManager.isDictationInProgress, pendingKeyboardShortcutStartTask == nil else { return }
            pendingTypeAnywhereStartTask?.cancel()
            pendingTypeAnywhereStartTask = Task {
                try? await Task.sleep(nanoseconds: Self.typeAnywhereHoldDelayNanoseconds)
                guard !Task.isCancelled, !buddyDictationManager.isDictationInProgress else { return }

                // The microphone would only hear Thambi's own voice: stop any answer first.
                if isAnswerInProgress { stopAnswer() }
                isTypingByVoice = true
                dictationStatusText = nil
                let chosenLanguage = dictationLanguageIdentifier.isEmpty ? nil : dictationLanguageIdentifier
                await buddyDictationManager.startPushToTalkFromKeyboardShortcut(
                    currentDraftText: "",
                    // Always recognised on this Mac: what you dictate into other apps never leaves it.
                    transcriptionProviderOverride: AppleSpeechTranscriptionProvider(localeIdentifier: chosenLanguage),
                    updateDraftText: { _ in },
                    submitDraftText: { [weak self] finalTranscript in
                        self?.typeDictatedText(finalTranscript)
                    }
                )
                if let startError = buddyDictationManager.lastErrorMessage, !buddyDictationManager.isDictationInProgress {
                    isTypingByVoice = false
                    dictationStatusText = startError
                }
            }
        case .released:
            pendingTypeAnywhereStartTask?.cancel()
            pendingTypeAnywhereStartTask = nil
            guard isTypingByVoice else { return }
            buddyDictationManager.stopPushToTalkFromKeyboardShortcut()
            // If nothing was heard, no text arrives: clear the flag once the recogniser has given up.
            Task { [weak self] in
                try? await Task.sleep(nanoseconds: 4_000_000_000)
                guard let self, !self.buddyDictationManager.isDictationInProgress else { return }
                self.isTypingByVoice = false
            }
        case .none:
            // Another key was pressed while the keys were held: it was a normal shortcut, not dictation.
            cancelTypeAnywhereDictation()
        }
    }

    func cancelTypeAnywhereDictation() {
        pendingTypeAnywhereStartTask?.cancel()
        pendingTypeAnywhereStartTask = nil
        guard isTypingByVoice else { return }
        buddyDictationManager.cancelCurrentDictation(preserveDraftText: false)
        isTypingByVoice = false
    }

    /// The final dictated sentence: fix it with the dictionary and type it into the app in front.
    func typeDictatedText(_ transcript: String) {
        isTypingByVoice = false
        guard let textToType = DictationText.prepared(transcript, dictionaryFileContents: ThambiDictionary.load()) else { return }
        Task {
            let textToType = await tidied(textToType)
            let outcome = await DictationTextInserter.type(textToType)
            let wordCount = textToType.split(whereSeparator: \.isWhitespace).count
            // The words themselves are never logged.
            print("⌨️ Type by voice: \(outcome == .typed ? "typed" : "did not finish typing") \(wordCount) word(s)")
            switch outcome {
            case .typed: dictationStatusText = "Typed \(wordCount) word\(wordCount == 1 ? "" : "s")"
            case .passwordField: dictationStatusText = "Stopped typing: that is a password field"
            case .movedAway: dictationStatusText = "Stopped typing: you moved to another app"
            case .couldNotType: dictationStatusText = "Couldn't type there"
            }
        }
    }

    /// The dictated words at the tidying level you chose. Never holds them back for long: when the
    /// AI is slow, unreachable or changes what you said, your own words are typed.
    func tidied(_ text: String) async -> String {
        guard dictationCleanup != .off else { return text }
        let simple = DictationCleanup.simple(text)
        guard dictationCleanup == .ai, DictationCleanup.wantsAI(simple) else { return simple.isEmpty ? text : simple }
        dictationStatusText = "Tidying…"
        let request = Task { @MainActor in
            try await StudyAI.complete(system: DictationCleanup.systemPrompt, document: nil, prompt: DictationCleanup.prompt(simple),
                                       maximumOutputTokens: min(1_200, 60 + simple.count / 2)).text
        }
        let timer = Task {
            try? await Task.sleep(nanoseconds: UInt64(DictationCleanup.longestWaitSeconds * 1_000_000_000))
            request.cancel()
        }
        defer { timer.cancel() }
        guard let reply = try? await request.value else { return simple }
        return DictationCleanup.accepted(reply, for: simple) ?? simple
    }
}
