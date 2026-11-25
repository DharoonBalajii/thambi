//
//  LectureRecorder.swift
//  leanring-buddy
//
//  Writes down a lecture, live from the microphone or from a recording, with Apple's speech
//  recognition on this Mac. The sound is never kept and never leaves the Mac; only when the
//  student asks for notes does the text go to the AI.
//

import AVFoundation
import Combine
import Foundation
import Speech

/// The microphone's sound, handed to whichever recognition request is current. Called on the
/// audio thread; the request is swapped on the main thread without losing a buffer.
private nonisolated final class LectureFeed: @unchecked Sendable {
    private let lock = NSLock()
    private var request: SFSpeechAudioBufferRecognitionRequest?
    private var chunker = LectureChunker()
    private var wantsCut = false

    func append(_ buffer: AVAudioPCMBuffer) {
        let seconds = buffer.format.sampleRate > 0 ? Double(buffer.frameLength) / buffer.format.sampleRate : 0
        let level = Self.level(buffer)
        lock.lock()
        defer { lock.unlock() }
        request?.append(buffer)
        if chunker.add(seconds: seconds, level: level) { wantsCut = true }
    }

    var shouldCut: Bool { lock.lock(); defer { lock.unlock() }; return wantsCut }

    /// Swaps in the next request and ends the last one.
    func swap(_ next: SFSpeechAudioBufferRecognitionRequest?) {
        lock.lock()
        let last = request
        request = next
        wantsCut = false
        chunker.startNextPiece()
        lock.unlock()
        last?.endAudio()
    }

    static func level(_ buffer: AVAudioPCMBuffer) -> Double {
        guard let samples = buffer.floatChannelData?[0], buffer.frameLength > 0 else { return 0 }
        var sum: Float = 0
        for index in 0..<Int(buffer.frameLength) { sum += samples[index] * samples[index] }
        return Double((sum / Float(buffer.frameLength)).squareRoot())
    }
}

@MainActor
final class LectureRecorder: ObservableObject {
    static let shared = LectureRecorder()

    enum Phase: Equatable { case idle, recording, readingFile, finishing }

    private nonisolated struct Draft: Codable, Sendable {
        var title: String
        var segments: [LectureSegment]
        var notes: String?
    }

    @Published private(set) var phase: Phase = .idle
    @Published private(set) var segments: [LectureSegment] = []
    /// What is being said right now, not settled yet.
    @Published private(set) var partial = ""
    @Published private(set) var elapsed = 0.0
    @Published var title = ""
    @Published private(set) var notes: String?
    @Published private(set) var isMakingNotes = false
    @Published private(set) var costRupees = 0.0
    @Published var errorText: String?
    @Published var localeIdentifier: String = UserDefaults.standard.string(forKey: "lectureLanguage") ?? "en-IN" {
        didSet { UserDefaults.standard.set(localeIdentifier, forKey: "lectureLanguage") }
    }

    var isEmpty: Bool { segments.isEmpty && partial.isEmpty && notes == nil }
    var isBusy: Bool { phase != .idle }

    private let audioEngine = AVAudioEngine()
    private let feed = LectureFeed()
    private var recognizer: SFSpeechRecognizer?
    private var tasks: [SFSpeechRecognitionTask] = []
    private var openPieces: [Int: (start: Double, committed: String, current: String)] = [:]
    private var pieceCount = 0
    private var startedAt = Date()
    private var clock: Timer?
    private var activity: NSObjectProtocol?
    private var fileTask: Task<Void, Never>?
    private var didLoadDraft = false

    private static var draftFile: URL {
        StudyLibraryStore.baseDirectory.appendingPathComponent("Practice", isDirectory: true).appendingPathComponent("lecture-draft.json")
    }

    /// A lecture not saved yet comes back after a crash or a restart.
    func loadDraftIfNeeded() {
        guard !didLoadDraft else { return }
        didLoadDraft = true
        guard isEmpty, let draft = ThambiFiles.read(Draft.self, from: Self.draftFile) else { return }
        (title, segments, notes) = (draft.title, draft.segments, draft.notes)
    }

    private func saveDraft() { ThambiFiles.write(Draft(title: title, segments: segments, notes: notes), to: Self.draftFile) }

    /// Languages this Mac can recognise without sending the sound anywhere.
    static let languages: [String] = AppleSpeechTranscriptionProvider.selectableDictationLocaleIdentifiers()
        .filter { SFSpeechRecognizer(locale: Locale(identifier: $0))?.supportsOnDeviceRecognition == true }

    // MARK: Permissions

    static var isAllowedAlready: Bool { SFSpeechRecognizer.authorizationStatus() == .authorized }

    private nonisolated static func speechIsAllowed() async -> Bool {
        await withCheckedContinuation { continuation in
            SFSpeechRecognizer.requestAuthorization { continuation.resume(returning: $0 == .authorized) }
        }
    }

    private func prepareRecognizer(needsMicrophone: Bool) async -> Bool {
        guard await Self.speechIsAllowed() else {
            errorText = "Allow speech recognition for Thambi in System Settings, Privacy & Security."
            return false
        }
        if needsMicrophone, !(await AVCaptureDevice.requestAccess(for: .audio)) {
            errorText = "Allow the microphone for Thambi in System Settings, Privacy & Security."
            return false
        }
        // Only a recogniser that works on this Mac: a whole lecture must never be sent away.
        for identifier in [localeIdentifier, "en-IN", "en-US"] {
            if let found = SFSpeechRecognizer(locale: Locale(identifier: identifier)), found.supportsOnDeviceRecognition, found.isAvailable {
                recognizer = found
                return true
            }
        }
        errorText = "This Mac has no on-device speech recognition for that language. Turn on Dictation in System Settings, Keyboard."
        return false
    }

    private func makeRequest() -> SFSpeechAudioBufferRecognitionRequest {
        let request = SFSpeechAudioBufferRecognitionRequest()
        request.requiresOnDeviceRecognition = true
        request.shouldReportPartialResults = true
        request.addsPunctuation = true
        request.taskHint = .dictation
        request.contextualStrings = Array(ThambiDictionary.keyterms(in: ThambiDictionary.load()).prefix(100))
        return request
    }

    // MARK: Live

    func startRecording() {
        guard phase == .idle else { return }
        errorText = nil
        phase = .finishing
        Task {
            guard await prepareRecognizer(needsMicrophone: true) else { phase = .idle; return }
            reset()
            MicrophoneRouter.route(audioEngine, avoidingSystemDefault: false)
            let input = audioEngine.inputNode
            let format = input.outputFormat(forBus: 0)
            guard format.sampleRate > 0, format.channelCount > 0 else {
                errorText = "No microphone was found."
                phase = .idle
                return
            }
            startedAt = Date()
            startPiece(at: 0)
            Self.installTap(on: input, format: format, feed: feed)
            audioEngine.prepare()
            do { try audioEngine.start() } catch {
                errorText = "The microphone couldn't be started."
                stopEngine()
                phase = .idle
                return
            }
            phase = .recording
            activity = ProcessInfo.processInfo.beginActivity(options: [.idleSystemSleepDisabled, .userInitiated], reason: "Writing down a lecture")
            clock = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
                Task { @MainActor in self?.tick() }
            }
        }
    }

    /// Outside the main actor: the tap runs on the audio thread.
    private nonisolated static func installTap(on input: AVAudioInputNode, format: AVAudioFormat, feed: LectureFeed) {
        input.installTap(onBus: 0, bufferSize: 4_096, format: format) { buffer, _ in feed.append(buffer) }
    }

    private func tick() {
        guard phase == .recording else { return }
        elapsed = Date().timeIntervalSince(startedAt)
        if !audioEngine.isRunning {
            // A headset was unplugged: carry on with whatever microphone is there now.
            let input = audioEngine.inputNode
            input.removeTap(onBus: 0)
            MicrophoneRouter.route(audioEngine, avoidingSystemDefault: true)
            let format = input.outputFormat(forBus: 0)
            if format.sampleRate > 0, format.channelCount > 0 {
                startPiece(at: elapsed)
                Self.installTap(on: input, format: format, feed: feed)
                try? audioEngine.start()
            }
            if !audioEngine.isRunning {
                stop()
                errorText = "The microphone stopped. What was said until then is kept."
                return
            }
        }
        if feed.shouldCut { startPiece(at: elapsed) }
    }

    private func startPiece(at start: Double) {
        guard let recognizer else { return }
        let number = pieceCount
        pieceCount += 1
        openPieces[number] = (start, "", "")
        let request = makeRequest()
        tasks.removeAll { $0.state == .completed || $0.state == .canceling }
        tasks.append(recognizer.recognitionTask(with: request) { [weak self] result, error in
            let text = result?.bestTranscription.formattedString
            let isFinal = result?.isFinal == true
            let failed = error != nil
            Task { @MainActor in self?.heard(text, isFinal: isFinal || failed, in: number) }
        })
        feed.swap(request)
    }

    private func heard(_ text: String?, isFinal: Bool, in number: Int) {
        guard var piece = openPieces[number] else { return }
        if let text, !text.isEmpty {
            if LectureText.startedOver(previous: piece.current, next: text) { piece.committed = LectureText.joined(piece.committed, piece.current) }
            piece.current = text
            openPieces[number] = piece
        }
        if isFinal { close(number) }
        partial = openPieces.keys.max().flatMap { openPieces[$0] }.map { LectureText.joined($0.committed, $0.current) } ?? ""
    }

    private func close(_ number: Int) {
        guard let piece = openPieces.removeValue(forKey: number) else { return }
        let text = LectureText.joined(piece.committed, piece.current)
        guard !text.isEmpty else { return }
        segments.append(LectureSegment(start: piece.start, text: text))
        segments.sort { $0.start < $1.start }
        saveDraft()
    }

    private func stopEngine() {
        audioEngine.stop()
        audioEngine.inputNode.removeTap(onBus: 0)
        feed.swap(nil)
        clock?.invalidate()
        clock = nil
        if let activity { ProcessInfo.processInfo.endActivity(activity) }
        activity = nil
    }

    func stop() {
        if phase == .readingFile { fileTask?.cancel(); return }
        guard phase == .recording else { return }
        phase = .finishing
        stopEngine()
        Task {
            // The recogniser finishes the last sentence; then whatever it has is kept.
            for _ in 0..<40 where !openPieces.isEmpty { try? await Task.sleep(nanoseconds: 100_000_000) }
            for number in openPieces.keys.sorted() { close(number) }
            partial = ""
            phase = .idle
            saveDraft()
        }
    }

    // MARK: A recording

    func read(_ file: URL) {
        guard phase == .idle else { return }
        errorText = nil
        phase = .finishing
        fileTask = Task {
            guard await prepareRecognizer(needsMicrophone: false) else { phase = .idle; return }
            reset()
            title = StudyLibrary.displayTitle(forFileName: file.lastPathComponent)
            phase = .readingFile
            do {
                let source = try await LectureFileSource(file)
                while !Task.isCancelled {
                    let request = makeRequest()
                    guard let piece = try await source.fill(request) else { break }
                    elapsed = piece.start
                    let text = await recognise(request)
                    if !text.isEmpty {
                        segments.append(LectureSegment(start: piece.start, text: text))
                        saveDraft()
                    }
                }
                if segments.isEmpty, !Task.isCancelled { errorText = "No speech was recognised in that recording." }
            } catch {
                errorText = segments.isEmpty ? "That recording couldn't be opened." : "The recording stopped being readable. What was recognised until then is kept."
            }
            partial = ""
            phase = .idle
        }
    }

    /// The text of one piece of a recording, once the recogniser is done with it.
    private func recognise(_ request: SFSpeechAudioBufferRecognitionRequest) async -> String {
        guard let recognizer else { return "" }
        let number = pieceCount
        pieceCount += 1
        openPieces[number] = (0, "", "")
        let task = recognizer.recognitionTask(with: request) { [weak self] result, error in
            let text = result?.bestTranscription.formattedString
            let isFinal = result?.isFinal == true || error != nil
            Task { @MainActor in
                guard let self, var piece = self.openPieces[number] else { return }
                if let text, !text.isEmpty {
                    if LectureText.startedOver(previous: piece.current, next: text) { piece.committed = LectureText.joined(piece.committed, piece.current) }
                    piece.current = text
                    self.openPieces[number] = piece
                    self.partial = LectureText.joined(piece.committed, piece.current)
                }
                if isFinal { self.finishedPieces.insert(number) }
            }
        }
        // A minute of sound takes a few seconds; a stuck recogniser must not hold up the rest.
        for _ in 0..<600 where !finishedPieces.contains(number) && !Task.isCancelled { try? await Task.sleep(nanoseconds: 100_000_000) }
        if !finishedPieces.contains(number) { task.cancel() }
        finishedPieces.remove(number)
        let piece = openPieces.removeValue(forKey: number)
        return piece.map { LectureText.joined($0.committed, $0.current) } ?? ""
    }

    private var finishedPieces = Set<Int>()

    // MARK: Notes

    func makeNotes() {
        guard !isMakingNotes, !segments.isEmpty else { return }
        isMakingNotes = true
        errorText = nil
        Task {
            defer { isMakingNotes = false }
            let parts = LectureText.parts(segments)
            var written: [String] = []
            for (index, part) in parts.enumerated() {
                do {
                    let reply = try await StudyAI.complete(
                        system: LectureText.notesSystemPrompt + StudyLanguage.current.instruction(answeringStudent: false),
                        document: LectureText.transcriptBlock(part),
                        prompt: LectureText.notesPrompt(title: title.isEmpty ? "lecture" : title, part: index + 1, of: parts.count), maximumOutputTokens: 2_000)
                    written.append(NotesMarkdown.cleanedForWriting(reply.text))
                    costRupees += reply.rupees
                } catch {
                    errorText = StudyAI.friendlyError(error)
                    break
                }
            }
            if !written.isEmpty { notes = written.joined(separator: "\n\n") }
            saveDraft()
        }
    }

    /// Saved by the student: a note in their library, found by later questions.
    func save(to library: StudyLibraryStore) -> Bool {
        let name = title.trimmingCharacters(in: .whitespaces).isEmpty ? "Lecture \(Date().formatted(.dateTime.day().month(.abbreviated).hour().minute()))" : title
        guard library.saveNote(title: name, markdown: LectureText.document(title: name, notes: notes, segments: segments)) != nil else {
            errorText = "The note couldn't be saved."
            return false
        }
        discard()
        return true
    }

    func discard() {
        reset()
        ThambiFiles.delete(Self.draftFile)
    }

    private func reset() {
        for task in tasks { task.cancel() }
        tasks = []
        openPieces = [:]
        segments = []
        partial = ""
        notes = nil
        elapsed = 0
        costRupees = 0
        title = ""
    }
}

/// The sound of a recording, a piece at a time.
private actor LectureFileSource {
    private let reader: AVAssetReader
    private let output: AVAssetReaderTrackOutput
    private var chunker = LectureChunker()
    private var position = 0.0

    init(_ file: URL) async throws {
        let asset = AVURLAsset(url: file)
        guard let track = try await asset.loadTracks(withMediaType: .audio).first else { throw CocoaError(.fileReadUnsupportedScheme) }
        reader = try AVAssetReader(asset: asset)
        output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: 16_000, AVNumberOfChannelsKey: 1,
            AVLinearPCMBitDepthKey: 16, AVLinearPCMIsFloatKey: false, AVLinearPCMIsBigEndianKey: false, AVLinearPCMIsNonInterleaved: false
        ])
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? CocoaError(.fileReadUnknown) }
    }

    /// Fills a request with the next piece and ends it. Nil at the end of the recording.
    func fill(_ request: sending SFSpeechAudioBufferRecognitionRequest) throws -> (start: Double, seconds: Double)? {
        let start = position
        chunker.startNextPiece()
        var added = 0.0
        while let sample = output.copyNextSampleBuffer() {
            let seconds = Double(CMSampleBufferGetNumSamples(sample)) / 16_000
            request.appendAudioSampleBuffer(sample)
            added += seconds
            if chunker.add(seconds: seconds, level: Self.level(sample)) { break }
        }
        if reader.status == .failed { throw reader.error ?? CocoaError(.fileReadUnknown) }
        request.endAudio()
        position += added
        return added > 0.2 ? (start, added) : nil
    }

    private static func level(_ sample: CMSampleBuffer) -> Double {
        guard let block = CMSampleBufferGetDataBuffer(sample) else { return 0 }
        let length = CMBlockBufferGetDataLength(block)
        guard length >= 2 else { return 0 }
        var samples = [Int16](repeating: 0, count: length / 2)
        guard CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: (length / 2) * 2, destination: &samples) == noErr else { return 0 }
        // Only the end of the buffer matters for finding a pause.
        let tail = samples.suffix(3_200)
        let sum = tail.reduce(0.0) { $0 + pow(Double($1) / 32_768, 2) }
        return (sum / Double(max(1, tail.count))).squareRoot()
    }
}
