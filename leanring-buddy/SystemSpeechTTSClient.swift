//
//  SystemSpeechTTSClient.swift
//  leanring-buddy
//
//  LOCAL PATCH: replaces the ElevenLabs text-to-speech client. Speech now comes from Thambi's own
//  voice, made on this Mac by Pocket TTS (see PocketVoice.swift), played sentence by sentence with a
//  short natural gap between them. Until that voice is downloaded, or if it fails, the built-in
//  macOS voice speaks, so Thambi never goes silent.
//
//  Voice/cursor sync: the answer is passed in as segments. Each segment can carry a callback
//  that fires at the exact moment the voice starts saying that segment, which is how the
//  cursor points at an element just as the voice names it.
//
//  An answer may come in parts: `speakOpening` says its first sentence, `appendSegments` adds the
//  rest once it is there. Between the two the voice may be quiet, but it counts as speaking.
//

import AVFoundation
import Foundation

/// A piece of the spoken answer, with an optional callback fired when the voice starts saying it.
struct SpokenSegment {
    let text: String
    let onSegmentStartedSpeaking: (@MainActor () -> Void)?
}

@MainActor
final class SystemSpeechTTSClient: NSObject, AVSpeechSynthesizerDelegate {

    // MARK: - Thambi's voice

    /// Gets the voice ready in the background: fetches the model the first time (98 MB, once) and
    /// loads it, so it is ready by the time an answer arrives. Called at launch and when a question starts.
    static func warmUpNeuralVoice() {
        Task.detached(priority: .utility) {
            guard await PocketVoiceDownloader.shared.ensureModel() != nil else { return }
            PocketVoiceEngine.shared.warmUp()
        }
    }

    /// Pause after a finished sentence, and after a comma-split phrase (shorter, as in real speech).
    private static let gapAfterSentenceSeconds: TimeInterval = 0.28
    private static let gapAfterPhraseSeconds: TimeInterval = 0.12
    /// A long first sentence is split at a comma so the first audio starts sooner.
    private static let longFirstSentenceCharacterThreshold = 80
    private static let earliestFirstSentenceSplitCharacterOffset = 28

    private struct SpeechChunk {
        /// What the voice says (abbreviations spelled out: "E S P").
        let text: String
        /// What captions show for this chunk (the sentence as written: "ESP").
        let displayText: String
        let gapAfterSeconds: TimeInterval
        /// Fired the moment this chunk starts being spoken (only set on the first chunk of a segment).
        let onStartedSpeaking: (@MainActor () -> Void)?
    }

    private var neuralPlaybackTask: Task<Void, Never>?
    private var activeAudioPlayer: AVAudioPlayer?
    private var isNeuralPlaybackActive = false
    /// What Thambi's voice has not begun yet, and the sound of the first of these, made ahead.
    private var upcomingChunks: [SpeechChunk] = []
    private var upcomingAudio: Task<Data?, Never>?
    /// False while more of the answer is to be added.
    private var isAnswerComplete = true
    /// Thambi's voice failed for this answer: the macOS voice says all that is left.
    private var usesMacOSVoice = false
    /// Bumped on every stop, so an older playback task that is still winding down can never
    /// clear the "playing" flag or swap the audio player of a newer one.
    private var neuralPlaybackGeneration = 0
    /// Called once when the whole answer has been spoken (not when it is interrupted).
    private var speechFinishedHandler: (@MainActor () -> Void)?

    /// Captions: called with the sentence the voice has just started saying, and with nil when
    /// speech ends or is stopped.
    var onCaptionChanged: (@MainActor (String?) -> Void)?

    /// The speed chosen in the panel (0.5x–1.5x), read live so a change applies mid-answer.
    private var playbackSpeed: Double { max(ThambiSettings.minimumVoiceSpeed, ThambiSettings.voiceSpeed * pace) }
    /// Less than 1 while something is said again slowly.
    private var pace = 1.0
    /// What was said last, for "say that again".
    var lastSaid = SpokenAnswerMemory()

    // MARK: - macOS voice (fallback)

    private let speechSynthesizer = AVSpeechSynthesizer()
    private var utteranceStartCallbacks: [ObjectIdentifier: @MainActor () -> Void] = [:]

    /// Identity of the LAST utterance queued on the macOS voice, so a late "cancelled"
    /// callback from an interrupted older utterance can't clear the new one.
    private var activeUtteranceIdentifier: ObjectIdentifier?

    /// Best installed English voice: Premium > Enhanced > default quality.
    private let selectedVoice: AVSpeechSynthesisVoice? = {
        let preferredVoiceNamesInOrder = ["Ava", "Zoe", "Evan", "Nicky", "Samantha", "Daniel", "Tara", "Rishi"]
        let installedEnglishVoices = AVSpeechSynthesisVoice.speechVoices().filter { $0.language.hasPrefix("en") }
        return installedEnglishVoices.max { firstVoice, secondVoice in
            if firstVoice.quality.rawValue != secondVoice.quality.rawValue {
                return firstVoice.quality.rawValue < secondVoice.quality.rawValue
            }
            let firstVoiceRank = preferredVoiceNamesInOrder.firstIndex(of: firstVoice.name) ?? Int.max
            let secondVoiceRank = preferredVoiceNamesInOrder.firstIndex(of: secondVoice.name) ?? Int.max
            return firstVoiceRank > secondVoiceRank
        }
    }()

    override init() {
        super.init()
        speechSynthesizer.delegate = self
    }

    // MARK: - Public interface

    /// Starts speaking the segments in order and returns once audio has begun (or the fallback
    /// voice has started); callers poll `isPlaying` to know when speech has finished.
    /// Each segment's callback fires at the moment the voice starts saying it.
    /// `isRepeat`: words from `lastSaid`, which keeps the whole answer when only its end is said again.
    func speakSegments(
        _ segments: [SpokenSegment],
        pace: Double = 1,
        isRepeat: Bool = false,
        onSpeechFinished: (@MainActor () -> Void)? = nil
    ) async throws {
        try Task.checkCancellation()
        stopPlayback()
        speechFinishedHandler = onSpeechFinished
        self.pace = pace
        if isRepeat { lastSaid.saidAgain() } else { lastSaid.said(Self.words(of: segments)) }

        upcomingChunks = Self.makeSpeechChunks(from: segments)
        prepareUpcomingAudio()
        guard let firstAudio = upcomingAudio else {
            finishSpeaking()
            return
        }
        let playbackGeneration = neuralPlaybackGeneration
        _ = await firstAudio.value
        try Task.checkCancellation()
        guard neuralPlaybackGeneration == playbackGeneration else { throw CancellationError() }
        startNeuralPlayback()
    }

    private static func words(of segments: [SpokenSegment]) -> String { segments.map(\.text).joined(separator: " ") }

    /// Starts saying the beginning of an answer whose rest is still arriving. It returns at once, so
    /// a stop that comes right after it always finds it. `appendSegments` has to follow.
    func speakOpening(_ segments: [SpokenSegment]) {
        stopPlayback()
        isAnswerComplete = false
        pace = 1
        lastSaid.said(Self.words(of: segments))
        upcomingChunks = Self.makeSpeechChunks(from: segments, isLastPart: false)
        prepareUpcomingAudio()
        startNeuralPlayback()
    }

    /// Adds to the answer that is being spoken. "Finished" is only reported after the last part. When
    /// the answer was stopped in the meantime, nothing happens.
    func appendSegments(_ segments: [SpokenSegment], isLast: Bool, onSpeechFinished: (@MainActor () -> Void)? = nil) {
        guard !isAnswerComplete else { return }
        isAnswerComplete = isLast
        lastSaid.wentOn(Self.words(of: segments))
        if let onSpeechFinished { speechFinishedHandler = onSpeechFinished }
        let chunks = Self.makeSpeechChunks(from: segments, isFirstPart: false, isLastPart: isLast)
        if !usesMacOSVoice {
            upcomingChunks += chunks
            prepareUpcomingAudio()
        } else if !chunks.isEmpty {
            speakWithMacOSVoice(chunks: chunks)
        } else if isLast, activeUtteranceIdentifier == nil {
            finishSpeaking()
        }
    }

    /// Whether an answer is currently being spoken, also while the voice waits for the rest of it.
    var isPlaying: Bool {
        !isAnswerComplete || isNeuralPlaybackActive || activeUtteranceIdentifier != nil || speechSynthesizer.isSpeaking
    }

    /// Stops any in-progress speech immediately (an interrupted answer does not fire the finished handler).
    func stopPlayback() {
        neuralPlaybackGeneration += 1
        PocketVoiceEngine.shared.cancelPending()
        neuralPlaybackTask?.cancel()
        neuralPlaybackTask = nil
        activeAudioPlayer?.stop()
        activeAudioPlayer = nil
        isNeuralPlaybackActive = false
        upcomingChunks = []
        upcomingAudio?.cancel()
        upcomingAudio = nil
        isAnswerComplete = true
        usesMacOSVoice = false
        speechFinishedHandler = nil

        activeUtteranceIdentifier = nil
        utteranceStartCallbacks.removeAll()
        if speechSynthesizer.isSpeaking {
            speechSynthesizer.stopSpeaking(at: .immediate)
        }
        onCaptionChanged?(nil)
    }

    // MARK: - Neural voice playback

    private func startNeuralPlayback() {
        isNeuralPlaybackActive = true
        let playbackGeneration = neuralPlaybackGeneration
        neuralPlaybackTask = Task { [weak self] in await self?.playUpcomingChunks(playbackGeneration: playbackGeneration) }
        print("🔊 Neural voice: speaking \(upcomingChunks.count) chunk(s)\(isAnswerComplete ? "" : ", the rest is still arriving")")
    }

    /// Plays one chunk after the other, and meanwhile generates the next one, so speech flows
    /// with only the intended gap between chunks instead of waiting on the model each time.
    private func playUpcomingChunks(playbackGeneration: Int) async {
        // From the first word to the last, also while the rest of an answer is still arriving.
        PocketVoiceEngine.shared.beginUse()
        defer {
            PocketVoiceEngine.shared.endUse()
            if neuralPlaybackGeneration == playbackGeneration { isNeuralPlaybackActive = false }
        }
        func isStopped() -> Bool { Task.isCancelled || neuralPlaybackGeneration != playbackGeneration }

        while !isStopped() {
            guard let audioTask = upcomingAudio else {
                if isAnswerComplete {
                    // That was the last chunk: the whole answer has been spoken.
                    finishSpeaking()
                    return
                }
                // The rest of the answer is late: quiet until it is there.
                try? await Task.sleep(nanoseconds: 40_000_000)
                continue
            }
            let audioData = await audioTask.value
            guard !isStopped() else { return }
            guard let audioData, let audioPlayer = try? AVAudioPlayer(data: audioData) else {
                // Say what is left with the macOS voice rather than going quiet.
                print("⚠️ Neural voice unavailable; using the macOS voice instead")
                let chunksLeft = upcomingChunks
                upcomingChunks = []
                upcomingAudio = nil
                speakWithMacOSVoice(chunks: chunksLeft)
                return
            }
            let chunk = upcomingChunks.removeFirst()
            upcomingAudio = nil
            prepareUpcomingAudio()

            activeAudioPlayer = audioPlayer
            // Speed is applied here, as the audio plays, so the pitch stays natural and a change
            // in the panel takes effect straight away.
            audioPlayer.enableRate = true
            audioPlayer.rate = Float(playbackSpeed)
            audioPlayer.play()
            // The voice has just started this chunk: this is the moment the cursor should move.
            chunk.onStartedSpeaking?()
            onCaptionChanged?(chunk.displayText)

            while audioPlayer.isPlaying && !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 40_000_000)
                let wantedRate = Float(playbackSpeed)
                if audioPlayer.rate != wantedRate { audioPlayer.rate = wantedRate }
            }
            guard !isStopped() else { return }

            // Pauses shrink or stretch with the speed, like the speech itself.
            if chunk.gapAfterSeconds > 0 {
                try? await Task.sleep(nanoseconds: UInt64(chunk.gapAfterSeconds / playbackSpeed * 1_000_000_000))
            }
        }
    }

    /// Makes the sound of the next chunk, one ahead of the voice.
    private func prepareUpcomingAudio() {
        guard upcomingAudio == nil, let next = upcomingChunks.first else { return }
        upcomingAudio = Task { [weak self] in try? await self?.fetchNeuralVoiceAudio(for: next.text) }
    }

    private func finishSpeaking() {
        let finishedHandler = speechFinishedHandler
        speechFinishedHandler = nil
        onCaptionChanged?(nil)
        finishedHandler?()
    }

    private func fetchNeuralVoiceAudio(for text: String) async throws -> Data {
        // The download is started at launch and when a question starts, never per sentence.
        guard PocketVoiceModel.readyFolder != nil else {
            throw NSError(domain: "NeuralVoice", code: -1,
                          userInfo: [NSLocalizedDescriptionKey: "Thambi's voice is still downloading"])
        }
        return try await PocketVoiceEngine.shared.wav(for: text)
    }

    // MARK: - Text splitting

    /// Turns segments into speakable chunks. Each segment's callback rides on its first chunk;
    /// a segment with no text carries its callback over to the next chunk so it still fires.
    private static func makeSpeechChunks(from segments: [SpokenSegment], isFirstPart: Bool = true, isLastPart: Bool = true) -> [SpeechChunk] {
        var speechChunks: [SpeechChunk] = []
        var carriedStartCallbacks: [@MainActor () -> Void] = []

        for (segmentIndex, segment) in segments.enumerated() {
            if let segmentCallback = segment.onSegmentStartedSpeaking {
                carriedStartCallbacks.append(segmentCallback)
            }

            let isFirstSegment = isFirstPart && segmentIndex == 0
            var segmentChunks = splitIntoSpeechChunks(segment.text, splitLongFirstSentence: isFirstSegment)
            guard !segmentChunks.isEmpty else { continue }

            // The first chunk of this segment fires every callback waiting to be fired.
            let callbacksToFire = carriedStartCallbacks
            carriedStartCallbacks.removeAll()
            if !callbacksToFire.isEmpty {
                let firstSegmentChunk = segmentChunks[0]
                segmentChunks[0] = SpeechChunk(
                    text: firstSegmentChunk.text,
                    displayText: firstSegmentChunk.displayText,
                    gapAfterSeconds: firstSegmentChunk.gapAfterSeconds,
                    onStartedSpeaking: { callbacksToFire.forEach { $0() } }
                )
            }
            speechChunks.append(contentsOf: segmentChunks)
        }

        // Pause between segments like between sentences; nothing after the very last chunk.
        for chunkIndex in speechChunks.indices {
            let chunk = speechChunks[chunkIndex]
            let isLastChunk = isLastPart && chunkIndex == speechChunks.count - 1
            if isLastChunk {
                speechChunks[chunkIndex] = SpeechChunk(text: chunk.text, displayText: chunk.displayText, gapAfterSeconds: 0, onStartedSpeaking: chunk.onStartedSpeaking)
            } else if chunk.gapAfterSeconds == 0 {
                speechChunks[chunkIndex] = SpeechChunk(text: chunk.text, displayText: chunk.displayText, gapAfterSeconds: gapAfterSentenceSeconds, onStartedSpeaking: chunk.onStartedSpeaking)
            }
        }
        return speechChunks
    }

    /// Splits text into sentences (even lowercase ones). If asked, a long first sentence is cut at
    /// its first comma so audio can start sooner; commas are natural pause points, so it doesn't
    /// sound chopped.
    private static func splitIntoSpeechChunks(_ text: String, splitLongFirstSentence: Bool) -> [SpeechChunk] {
        // LOCAL: abbreviations are spoken letter by letter ("ESP" -> "E S P"); only the audio text changes.
        // Captions keep the sentence as written.
        func chunk(_ writtenText: String, gap: TimeInterval) -> SpeechChunk {
            SpeechChunk(text: SpeechAcronymSpeller.spelledOut(writtenText), displayText: writtenText, gapAfterSeconds: gap, onStartedSpeaking: nil)
        }
        let sentences = SpeechSentenceSplitter.sentences(in: text)
        var speechChunks: [SpeechChunk] = []

        for (sentenceIndex, sentence) in sentences.enumerated() {
            let gapAfterThisSentence = gapAfterSentenceSeconds

            if splitLongFirstSentence,
               sentenceIndex == 0,
               sentence.count > longFirstSentenceCharacterThreshold,
               let splitRange = commaSplitRange(in: sentence) {
                let leadingPhrase = String(sentence[..<splitRange.upperBound])
                    .trimmingCharacters(in: .whitespaces)
                let trailingPhrase = String(sentence[splitRange.upperBound...])
                    .trimmingCharacters(in: .whitespaces)
                if !leadingPhrase.isEmpty && !trailingPhrase.isEmpty {
                    speechChunks.append(chunk(leadingPhrase, gap: gapAfterPhraseSeconds))
                    speechChunks.append(chunk(trailingPhrase, gap: gapAfterThisSentence))
                    continue
                }
            }
            speechChunks.append(chunk(sentence, gap: gapAfterThisSentence))
        }
        return speechChunks
    }

    private static func commaSplitRange(in sentence: String) -> Range<String.Index>? {
        guard sentence.count > earliestFirstSentenceSplitCharacterOffset else { return nil }
        let searchStart = sentence.index(sentence.startIndex, offsetBy: earliestFirstSentenceSplitCharacterOffset)
        return sentence.range(of: ",", range: searchStart..<sentence.endIndex)
    }

    // MARK: - macOS voice fallback

    private func speakWithMacOSVoice(chunks: [SpeechChunk]) {
        usesMacOSVoice = true
        var lastQueuedUtterance: AVSpeechUtterance?
        for chunk in chunks {
            let utterance = AVSpeechUtterance(string: chunk.text)
            utterance.voice = selectedVoice
            let speed = playbackSpeed
            utterance.rate = min(AVSpeechUtteranceMaximumSpeechRate,
                                 max(AVSpeechUtteranceMinimumSpeechRate, AVSpeechUtteranceDefaultSpeechRate * Float(speed)))
            utterance.postUtteranceDelay = chunk.gapAfterSeconds / speed
            let chunkStartCallback = chunk.onStartedSpeaking
            let captionText = chunk.displayText
            utteranceStartCallbacks[ObjectIdentifier(utterance)] = { [weak self] in
                chunkStartCallback?()
                self?.onCaptionChanged?(captionText)
            }
            speechSynthesizer.speak(utterance)
            lastQueuedUtterance = utterance
        }
        activeUtteranceIdentifier = lastQueuedUtterance.map { ObjectIdentifier($0) }
        print("🔊 macOS speech fallback: speaking \(chunks.count) chunk(s) with \(selectedVoice?.name ?? "default voice")")
    }

    // MARK: - AVSpeechSynthesizerDelegate

    nonisolated func speechSynthesizer(_ synthesizer: AVSpeechSynthesizer, didStart utterance: AVSpeechUtterance) {
        let startedUtteranceIdentifier = ObjectIdentifier(utterance)
        Task { @MainActor in
            if let startCallback = self.utteranceStartCallbacks.removeValue(forKey: startedUtteranceIdentifier) {
                startCallback()
            }
        }
    }

    nonisolated func speechSynthesizer(_ synthesizer: AVSpeechSynthesizer, didFinish utterance: AVSpeechUtterance) {
        let finishedUtteranceIdentifier = ObjectIdentifier(utterance)
        Task { @MainActor in
            guard self.activeUtteranceIdentifier == finishedUtteranceIdentifier else { return }
            self.activeUtteranceIdentifier = nil
            // More of the answer may still come (`appendSegments`).
            if self.isAnswerComplete { self.finishSpeaking() }
        }
    }

    nonisolated func speechSynthesizer(_ synthesizer: AVSpeechSynthesizer, didCancel utterance: AVSpeechUtterance) {
        let cancelledUtteranceIdentifier = ObjectIdentifier(utterance)
        Task { @MainActor in
            self.utteranceStartCallbacks.removeValue(forKey: cancelledUtteranceIdentifier)
            if self.activeUtteranceIdentifier == cancelledUtteranceIdentifier {
                self.activeUtteranceIdentifier = nil
            }
        }
    }
}
