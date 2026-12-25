using Thambi.Core;
using Thambi.Services.Transcription;

namespace Thambi.Platform.Windows.Speech;

/// <summary>
/// Speech to text that stays on this PC: Moonshine once its model is here. Until then (the first
/// minutes after installing, while it is fetched) Windows' own recogniser is tried, which needs
/// "Online speech recognition" on; once Moonshine is ready no Windows setting is needed.
/// </summary>
public sealed class OnDeviceTranscriber(MoonshineTranscriber moonshine, ITranscriber windows, IMicrophone? microphone = null, IThambiLog? log = null) : ITranscriber
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;

    public async Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
    {
        if (!moonshine.IsReady) return await windows.OpenAsync(keyterms, cancellationToken).ConfigureAwait(false);
        var session = await moonshine.OpenAsync(keyterms, cancellationToken).ConfigureAwait(false);
        // Dictation has no one feeding it sound (Windows' recogniser used to listen by itself), so it gets its own microphone.
        if (microphone is null) return session;
        try { return new MicrophoneFedSession(session, microphone, _log); }
        catch
        {
            // Without this the speech model would be kept in memory for a session that never was.
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class MicrophoneFedSession : ITranscriptionSession
    {
        private readonly ITranscriptionSession _inner;
        private readonly IMicrophone _microphone;
        private int _stopped;

        public MicrophoneFedSession(ITranscriptionSession inner, IMicrophone microphone, IThambiLog log)
        {
            _inner = inner;
            _microphone = microphone;
            microphone.AudioAvailable += inner.SendAudio;
            try { microphone.Start(); }
            catch
            {
                microphone.AudioAvailable -= inner.SendAudio;
                throw;
            }
            log.Info("Dictation is listening on this PC.");
        }

        public void SendAudio(byte[] pcm) => _inner.SendAudio(pcm);
        public string HeardSoFar => _inner.HeardSoFar;

        public async Task<string> FinishAsync(CancellationToken cancellationToken)
        {
            Stop();
            return await _inner.FinishAsync(cancellationToken).ConfigureAwait(false);
        }

        private void Stop()
        {
            if (Interlocked.Exchange(ref _stopped, 1) == 1) return;
            _microphone.AudioAvailable -= _inner.SendAudio;
            try { _microphone.Stop(); } catch (Exception) { /* already stopped */ }
        }

        public async ValueTask DisposeAsync()
        {
            Stop();
            await _inner.DisposeAsync().ConfigureAwait(false);
        }
    }
}
