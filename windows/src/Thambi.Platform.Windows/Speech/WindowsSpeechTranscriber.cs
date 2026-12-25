using System.Text;
using Thambi.Core;
using Thambi.Core.Privacy;
using Thambi.Services.Transcription;
using Windows.Media.SpeechRecognition;

namespace Thambi.Platform.Windows.Speech;

/// <summary>
/// Free speech to text with Windows' own dictation (the Mac's Apple Speech fallback). The recogniser
/// listens to the default microphone itself, so the PCM Thambi sends is not needed. Not on-device:
/// the dictation grammar uses Microsoft's online speech service, and needs Settings → Privacy →
/// Speech → "Online speech recognition" on. Settings, "What leaves this PC" and PRIVACY.md say so.
/// </summary>
/// <param name="mayListen">False in private mode, which promises that no voice leaves the PC.</param>
/// <param name="listening">Called when Windows is about to listen, for "Last used" on "What leaves this PC".</param>
public sealed class WindowsSpeechTranscriber(Func<bool> mayListen, Action listening, IThambiLog? log = null) : ITranscriber
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;

    public async Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
    {
        if (!mayListen()) throw new SpeechUnavailableException(HearingOnDevice.NotInPrivateMode);
        var recognizer = new SpeechRecognizer();
        try
        {
            recognizer.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "dictation"));
            if (keyterms.Count > 0) recognizer.Constraints.Add(new SpeechRecognitionListConstraint(keyterms, "keyterms"));
            var compiled = await recognizer.CompileConstraintsAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (compiled.Status != SpeechRecognitionResultStatus.Success)
                throw new InvalidOperationException($"Windows speech recognition is not available ({compiled.Status})");
            var session = new Session(recognizer, _log);
            listening();
            await recognizer.ContinuousRecognitionSession.StartAsync().AsTask(cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            recognizer.Dispose();
            throw;
        }
    }

    private sealed class Session : ITranscriptionSession
    {
        private readonly SpeechRecognizer _recognizer;
        private readonly IThambiLog _log;
        private readonly StringBuilder _text = new();
        private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Session(SpeechRecognizer recognizer, IThambiLog log)
        {
            _recognizer = recognizer;
            _log = log;
            recognizer.ContinuousRecognitionSession.ResultGenerated += (_, args) =>
            {
                if (args.Result.Status != SpeechRecognitionResultStatus.Success || args.Result.Text.Length == 0) return;
                lock (_text) _text.Append(_text.Length == 0 ? "" : " ").Append(args.Result.Text);
            };
            recognizer.ContinuousRecognitionSession.Completed += (_, args) =>
            {
                if (args.Status != SpeechRecognitionResultStatus.Success) _log.Info($"Windows recognition ended: {args.Status}");
                _completed.TrySetResult();
            };
        }

        public void SendAudio(byte[] pcm) { } // the recogniser reads the microphone itself

        public string HeardSoFar { get { lock (_text) return _text.ToString(); } }

        public async Task<string> FinishAsync(CancellationToken cancellationToken)
        {
            // StopAsync lets the last phrase finish; Completed fires after its result.
            try { await _recognizer.ContinuousRecognitionSession.StopAsync().AsTask(cancellationToken).ConfigureAwait(false); }
            catch (InvalidOperationException) { /* already stopped (silence timeout) */ }
            try { await _completed.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                // Completed never came; what was already heard is still the question.
                _log.Info("Windows recognition didn't finish in time; using the words heard so far");
            }
            lock (_text) return _text.ToString();
        }

        public ValueTask DisposeAsync()
        {
            _recognizer.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// AssemblyAI when a key is saved and the user has not chosen Windows recognition; Windows
/// dictation otherwise, and whenever AssemblyAI cannot be reached, so a question is never lost.
/// </summary>
public sealed class TranscriberSelector(ITranscriber cloud, Func<bool> cloudIsUsable, ITranscriber onDevice, IThambiLog? log = null) : ITranscriber
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;

    public async Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
    {
        if (cloudIsUsable())
        {
            try { return await cloud.OpenAsync(keyterms, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error) { _log.Warn($"AssemblyAI unavailable, using Windows speech recognition: {error.GetType().Name}"); }
        }
        return await onDevice.OpenAsync(keyterms, cancellationToken).ConfigureAwait(false);
    }
}
