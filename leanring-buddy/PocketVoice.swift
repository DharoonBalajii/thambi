//
//  PocketVoice.swift
//  leanring-buddy
//
//  Thambi's voice, made on this Mac by Kyutai's Pocket TTS (weights CC BY 4.0) through sherpa-onnx
//  (Apache-2.0). It speaks like a short CC0 recording from Kyutai's voice-donation project that
//  ships inside the app. Nothing is installed by the student: the model (98 MB, once) is fetched by
//  Thambi from the sherpa-onnx releases on GitHub, checked against a fixed SHA-256, and unpacked
//  with the Mac's own tar into ~/Library/Application Support/Thambi Voice/Models.
//
//  Until the model is here, or if anything fails, the macOS voice speaks instead.
//

import CryptoKit
import Foundation
#if canImport(SherpaOnnxC)
import SherpaOnnxC
#endif

/// The voice model: where it comes from and how to recognise a complete copy.
nonisolated enum PocketVoiceModel {
    static let folderName = "sherpa-onnx-pocket-tts-int8-2026-01-26"
    static let source = URL(string: "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/sherpa-onnx-pocket-tts-int8-2026-01-26.tar.bz2")!
    static let sha256 = "f4da7c7bd465f7b91e89191487fe90504396a51d6f0bcf94d0787633e2657293"
    static let byteCount: Int64 = 98_337_865
    static let files = ["lm_flow.int8.onnx", "lm_main.int8.onnx", "encoder.onnx", "decoder.int8.onnx",
                        "text_conditioner.onnx", "vocab.json", "token_scores.json", "LICENSE"]

    /// Beside Thambi's data folder (which is made owner-only file by file at launch), and kept by
    /// "Erase everything" unless the voice is chosen too.
    static let voiceFolder = URL(fileURLWithPath: NSHomeDirectory() + "/Library/Application Support/Thambi Voice", isDirectory: true)
    static var modelsFolder: URL { voiceFolder.appendingPathComponent("Models", isDirectory: true) }
    static var modelFolder: URL { modelsFolder.appendingPathComponent(folderName, isDirectory: true) }

    /// The model's folder when every file is there; a half-finished download never counts.
    static var readyFolder: URL? {
        let folder = modelFolder
        return files.allSatisfy { FileManager.default.fileExists(atPath: folder.appendingPathComponent($0).path) } ? folder : nil
    }

    /// This build carries the voice engine (the sherpa-onnx libraries were present when it was built).
    static var isEngineBuiltIn: Bool {
        #if canImport(SherpaOnnxC)
        return true
        #else
        return false
        #endif
    }
}

/// Fetches the voice model once, in the background. Safe to call often.
actor PocketVoiceDownloader {
    static let shared = PocketVoiceDownloader()
    private var running: Task<URL?, Never>?
    /// After a failed try, wait this long before downloading 98 MB again (offline, or a bad copy).
    private static let retryAfter: TimeInterval = 15 * 60
    private var lastFailure: Date?

    func ensureModel() async -> URL? {
        if let ready = PocketVoiceModel.readyFolder { return ready }
        guard PocketVoiceModel.isEngineBuiltIn else { return nil }
        if let running { return await running.value }
        if let lastFailure, Date().timeIntervalSince(lastFailure) < Self.retryAfter { return nil }
        let task = Task { await Self.fetch() }
        running = task
        let result = await task.value
        running = nil
        lastFailure = result == nil ? Date() : nil
        return result
    }

    private static func fetch() async -> URL? {
        let fileManager = FileManager.default
        let work = PocketVoiceModel.modelsFolder.appendingPathComponent(".download", isDirectory: true)
        let staging = work.appendingPathComponent(UUID().uuidString, isDirectory: true)
        defer { try? fileManager.removeItem(at: work) }
        do {
            try fileManager.createDirectory(at: staging, withIntermediateDirectories: true)
            print("🔊 Getting Thambi's voice (98 MB, once)")
            let configuration = URLSessionConfiguration.ephemeral
            configuration.urlCache = nil
            configuration.timeoutIntervalForResource = 30 * 60
            let session = NetworkSession(for: .voiceModel, configuration: configuration)
            defer { session.finishTasksAndInvalidate() }
            let (downloaded, response) = try await session.download(from: PocketVoiceModel.source)
            guard let http = response as? HTTPURLResponse, http.statusCode == 200, http.url?.scheme == "https" else {
                throw CocoaError(.fileReadUnknown)
            }
            let archive = work.appendingPathComponent("voice.tar.bz2")
            try fileManager.moveItem(at: downloaded, to: archive)
            guard try fileSize(archive) == PocketVoiceModel.byteCount, try sha256(of: archive) == PocketVoiceModel.sha256 else {
                print("⚠️ The voice download did not match its checksum; not used")
                return nil
            }
            // The Mac's bsdtar never writes outside the folder it is given (no absolute paths, no "..").
            let tar = Process()
            tar.executableURL = URL(fileURLWithPath: "/usr/bin/tar")
            tar.arguments = ["-xjf", archive.path, "-C", staging.path]
            tar.standardOutput = FileHandle.nullDevice
            tar.standardError = FileHandle.nullDevice
            try tar.run()
            tar.waitUntilExit()
            guard tar.terminationStatus == 0 else { return nil }
            let unpacked = staging.appendingPathComponent(PocketVoiceModel.folderName, isDirectory: true)
            guard PocketVoiceModel.files.allSatisfy({ fileManager.fileExists(atPath: unpacked.appendingPathComponent($0).path) }) else { return nil }
            try? fileManager.removeItem(at: PocketVoiceModel.modelFolder)
            try fileManager.moveItem(at: unpacked, to: PocketVoiceModel.modelFolder)
            print("🔊 Thambi's voice is ready")
            return PocketVoiceModel.modelFolder
        } catch {
            print("⚠️ Couldn't get Thambi's voice (\(error.localizedDescription)); the macOS voice speaks for now")
            return nil
        }
    }

    private static func fileSize(_ url: URL) throws -> Int64 {
        (try FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?.int64Value ?? -1
    }

    private static func sha256(of url: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: url)
        defer { try? handle.close() }
        var hasher = SHA256()
        while let chunk = try handle.read(upToCount: 1 << 20), !chunk.isEmpty { hasher.update(data: chunk) }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }
}

/// Makes speech. One sentence at a time, off the main thread. The model loads on first use and leaves
/// the memory after ten minutes without one: most of the day nobody talks to Thambi.
nonisolated final class PocketVoiceEngine: @unchecked Sendable {
    nonisolated static let shared = PocketVoiceEngine()

    struct Unavailable: Error {}

    private let queue = DispatchQueue(label: "thambi.voice", qos: .userInitiated)
    /// Bumped when playback stops, so sentences queued for an answer that was cut off are skipped.
    private let generationLock = NSLock()
    private var generation = 0
    /// Only used under `ruleLock`, which is never held for longer than a moment.
    private var rule = IdleModelRule()
    private let ruleLock = NSLock()
    #if canImport(SherpaOnnxC)
    private var tts: OpaquePointer?
    private var reference: (samples: [Float], sampleRate: Int32)?
    #endif

    /// Loads the model now, so the first answer does not wait for it.
    nonisolated func warmUp() {
        beginUse()
        queue.async { [self] in
            defer { endUse() }
            _ = try? loadIfNeeded()
        }
    }

    /// The model stays until the matching `endUse`. An answer or a revision says so for as long as it is
    /// spoken, because only its next sentence is made ahead; the later ones wait outside this queue.
    nonisolated func beginUse() { ruleLock.withLock { rule.began() } }

    nonisolated func endUse() {
        if let seconds = ruleLock.withLock({ rule.ended(at: Self.now) }) { lookLater(inSeconds: seconds) }
    }

    /// Seconds that also pass while the Mac sleeps, and that setting the clock does not change.
    private static var now: Double { Double(clock_gettime_nsec_np(CLOCK_MONOTONIC)) / 1_000_000_000 }

    /// Looks on `queue`, where the model is loaded and used: so it is never taken away from under a sentence.
    private func lookLater(inSeconds seconds: Double) {
        queue.asyncAfter(wallDeadline: .now() + seconds) { [self] in
            switch ruleLock.withLock({ rule.look(at: Self.now) }) {
            case .letGo: letGo()
            case .again(let left): lookLater(inSeconds: left)
            case .nothing: break
            }
        }
    }

    private func letGo() {
        #if canImport(SherpaOnnxC)
        if let tts { SherpaOnnxDestroyOfflineTts(tts) }
        tts = nil
        reference = nil
        print("🔊 Thambi's voice left the memory after ten minutes without use")
        #endif
    }

    /// Drops every sentence still waiting to be made (the student stopped or asked something new).
    nonisolated func cancelPending() {
        generationLock.lock(); generation += 1; generationLock.unlock()
    }

    private func currentGeneration() -> Int {
        generationLock.lock(); defer { generationLock.unlock() }
        return generation
    }

    /// One sentence as a 16-bit mono WAV, ready for AVAudioPlayer.
    nonisolated func wav(for text: String) async throws -> Data {
        let requested = currentGeneration()
        beginUse()
        return try await withCheckedThrowingContinuation { continuation in
            queue.async { [self] in
                defer { endUse() }
                guard currentGeneration() == requested else { return continuation.resume(throwing: CancellationError()) }
                continuation.resume(with: Result { try synthesize(text) })
            }
        }
    }

    private func synthesize(_ text: String) throws -> Data {
        #if canImport(SherpaOnnxC)
        let tts = try loadIfNeeded()
        guard let reference else { throw Unavailable() }
        let extra = strdup("{\"max_reference_audio_len\": 12}")
        defer { free(extra) }
        let referenceText = strdup("")
        defer { free(referenceText) }
        let audioPointer: UnsafePointer<SherpaOnnxGeneratedAudio>? = reference.samples.withUnsafeBufferPointer { samples in
            var config = SherpaOnnxGenerationConfig()
            config.silence_scale = 0.2
            config.speed = 1.0
            config.reference_audio = samples.baseAddress
            config.reference_audio_len = Int32(samples.count)
            config.reference_sample_rate = reference.sampleRate
            config.reference_text = UnsafePointer(referenceText)
            config.num_steps = 5
            config.extra = UnsafePointer(extra)
            return text.withCString { SherpaOnnxOfflineTtsGenerateWithConfig(tts, $0, &config, nil, nil) }
        }
        guard let audioPointer else { throw Unavailable() }
        defer { SherpaOnnxDestroyOfflineTtsGeneratedAudio(audioPointer) }
        let audio = audioPointer.pointee
        guard audio.n > 0, let samples = audio.samples else { throw Unavailable() }
        let floats = Array(UnsafeBufferPointer(start: samples, count: Int(audio.n)))
        return PocketVoiceWav.wavData(PocketVoiceWav.leveled(floats, targetRMS: 0.1, peakLimit: 0.9), sampleRate: audio.sample_rate)
        #else
        throw Unavailable()
        #endif
    }

    #if canImport(SherpaOnnxC)
    private func loadIfNeeded() throws -> OpaquePointer {
        if let tts { return tts }
        guard let folder = PocketVoiceModel.readyFolder,
              let referenceURL = Bundle.main.url(forResource: "marius", withExtension: "wav"),
              let referenceData = try? Data(contentsOf: referenceURL),
              let decoded = PocketVoiceWav.monoSamples(fromWav: referenceData) else { throw Unavailable() }
        // Pocket TTS copies the loudness of the recording it imitates; a quiet one makes a faint voice.
        reference = (PocketVoiceWav.leveled(decoded.samples, targetRMS: 0.1, peakLimit: 0.95), decoded.sampleRate)

        var strings: [UnsafeMutablePointer<CChar>] = []
        defer { strings.forEach { free($0) } }
        func path(_ name: String) -> UnsafePointer<CChar> {
            let copy = strdup(folder.appendingPathComponent(name).path)!
            strings.append(copy)
            return UnsafePointer(copy)
        }
        func text(_ value: String) -> UnsafePointer<CChar> {
            let copy = strdup(value)!
            strings.append(copy)
            return UnsafePointer(copy)
        }
        var config = SherpaOnnxOfflineTtsConfig()
        config.model.pocket.lm_flow = path("lm_flow.int8.onnx")
        config.model.pocket.lm_main = path("lm_main.int8.onnx")
        config.model.pocket.encoder = path("encoder.onnx")
        config.model.pocket.decoder = path("decoder.int8.onnx")
        config.model.pocket.text_conditioner = path("text_conditioner.onnx")
        config.model.pocket.vocab_json = path("vocab.json")
        config.model.pocket.token_scores_json = path("token_scores.json")
        config.model.pocket.voice_embedding_cache_capacity = 50
        config.model.num_threads = Int32(max(1, min(4, ProcessInfo.processInfo.activeProcessorCount / 2)))
        config.model.provider = text("cpu")
        config.max_num_sentences = 1
        config.silence_scale = 0.2
        guard let handle = SherpaOnnxCreateOfflineTts(&config) else { throw Unavailable() }
        tts = handle
        ruleLock.withLock { rule.loaded() }
        print("🔊 Thambi's voice is loaded")
        return handle
    }
    #else
    private func loadIfNeeded() throws {
        throw Unavailable()
    }
    #endif
}

/// Plain 16-bit PCM WAV reading and writing, and loudness levelling. Pure, so it is unit-tested.
nonisolated enum PocketVoiceWav {
    static func leveled(_ samples: [Float], targetRMS: Float, peakLimit: Float) -> [Float] {
        guard !samples.isEmpty else { return samples }
        var sum: Double = 0
        var peak: Float = 0
        for sample in samples {
            sum += Double(sample) * Double(sample)
            peak = max(peak, abs(sample))
        }
        let rms = Float((sum / Double(samples.count)).squareRoot())
        guard rms > 1e-5, peak > 1e-5 else { return samples }
        let gain = min(targetRMS / rms, peakLimit / peak)
        return samples.map { $0 * gain }
    }

    static func wavData(_ samples: [Float], sampleRate: Int32) -> Data {
        var data = Data(capacity: 44 + samples.count * 2)
        func append<T: FixedWidthInteger>(_ value: T) { withUnsafeBytes(of: value.littleEndian) { data.append(contentsOf: $0) } }
        let byteCount = Int32(samples.count * 2)
        data.append(contentsOf: Array("RIFF".utf8)); append(36 + byteCount)
        data.append(contentsOf: Array("WAVEfmt ".utf8)); append(Int32(16))
        append(Int16(1)); append(Int16(1)); append(sampleRate); append(sampleRate * 2); append(Int16(2)); append(Int16(16))
        data.append(contentsOf: Array("data".utf8)); append(byteCount)
        for sample in samples { append(Int16((max(-1, min(1, sample)) * Float(Int16.max)).rounded())) }
        return data
    }

    /// A 16-bit PCM WAV as mono floats (stereo mixed down). Nil for anything else.
    static func monoSamples(fromWav wav: Data) -> (samples: [Float], sampleRate: Int32)? {
        let bytes = [UInt8](wav)
        guard bytes.count >= 44, Array(bytes[0..<4]) == Array("RIFF".utf8), Array(bytes[8..<12]) == Array("WAVE".utf8) else { return nil }
        func int16(_ at: Int) -> Int16 { Int16(bitPattern: UInt16(bytes[at]) | UInt16(bytes[at + 1]) << 8) }
        func int32(_ at: Int) -> Int32 { Int32(bitPattern: UInt32(bytes[at]) | UInt32(bytes[at + 1]) << 8 | UInt32(bytes[at + 2]) << 16 | UInt32(bytes[at + 3]) << 24) }
        var channels = 0, sampleRate: Int32 = 0, bits = 0
        var position = 12
        while position + 8 <= bytes.count {
            let id = String(decoding: bytes[position..<position + 4], as: UTF8.self)
            let size = Int(int32(position + 4))
            let body = position + 8
            guard size >= 0, body + size <= bytes.count else { return nil }
            if id == "fmt " {
                guard int16(body) == 1 else { return nil }
                channels = Int(int16(body + 2)); sampleRate = int32(body + 4); bits = Int(int16(body + 14))
            } else if id == "data" {
                guard bits == 16, (1...2).contains(channels) else { return nil }
                let frames = size / (2 * channels)
                var samples = [Float](repeating: 0, count: frames)
                for frame in 0..<frames {
                    var sum: Float = 0
                    for channel in 0..<channels { sum += Float(int16(body + (frame * channels + channel) * 2)) / 32768 }
                    samples[frame] = sum / Float(channels)
                }
                return (samples, sampleRate)
            }
            position = body + size + (size & 1)
        }
        return nil
    }
}
