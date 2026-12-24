//
//  BuddyTranscriptionProvider.swift
//  leanring-buddy
//
//  Shared protocol surface for voice transcription backends.
//

import AVFoundation
import Foundation

protocol BuddyStreamingTranscriptionSession: AnyObject {
    var finalTranscriptFallbackDelaySeconds: TimeInterval { get }
    func appendAudioBuffer(_ audioBuffer: AVAudioPCMBuffer)
    func requestFinalTranscript()
    func cancel()
}

protocol BuddyTranscriptionProvider {
    var displayName: String { get }
    var requiresSpeechRecognitionPermission: Bool { get }
    var isConfigured: Bool { get }
    var unavailableExplanation: String? { get }

    func startStreamingSession(
        keyterms: [String],
        onTranscriptUpdate: @escaping (String) -> Void,
        onFinalTranscriptReady: @escaping (String) -> Void,
        onError: @escaping (Error) -> Void
    ) async throws -> any BuddyStreamingTranscriptionSession
}

enum BuddyTranscriptionProviderFactory {
    private enum PreferredProvider: String {
        case assemblyAI = "assemblyai"
        case appleSpeech = "apple"
    }

    static func makeDefaultProvider() -> any BuddyTranscriptionProvider {
        let provider = resolveProvider()
        print("🎙️ Transcription: using \(provider.displayName)")
        return provider
    }

    /// AssemblyAI by default, with tokens from Thambi Cloud (or your own key). Apple's on-device
    /// speech (nothing leaves the Mac) when chosen, or when neither Thambi Cloud nor a key is set up.
    private static func resolveProvider() -> any BuddyTranscriptionProvider {
        let preferredProvider = AppBundleConfiguration
            .stringValue(forKey: "VoiceTranscriptionProvider")
            .flatMap { PreferredProvider(rawValue: $0.lowercased()) }

        // The door says no when the student chose to be heard on this Mac, or private mode is on.
        if preferredProvider == .appleSpeech || !NetworkGate.app.isOpen(.speech) || AssemblyAIStreamingTranscriptionProvider.currentTokenSource() == nil {
            return AppleSpeechTranscriptionProvider()
        }
        return AssemblyAIStreamingTranscriptionProvider()
    }
}
