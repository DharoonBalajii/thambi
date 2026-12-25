using Thambi.Core;
using Thambi.Core.Speech;
using Thambi.Services.Speech;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace Thambi.Platform.Windows.Speech;

/// <summary>
/// Thambi's voice: Pocket TTS on this PC once its model has been fetched (it is fetched by itself
/// the first time Thambi runs), otherwise the Windows voice (SpeechSynthesizer, free, on-device).
/// Chunks play one after another; each chunk's action (point, mark) fires as it starts, and the
/// next chunk is synthesised while the current one plays so there is no gap (<see cref="SpeechPlayback"/>).
/// </summary>
public sealed class WindowsSpeechOutput : ISpeechOutput, IDisposable
{
    private readonly Func<PocketVoice?> _voice;
    private readonly Func<double> _speed;
    private readonly IThambiLog _log;
    /// <summary>Made when they are first needed, so that Thambi starts without waiting for them.</summary>
    private readonly Lazy<SpeechSynthesizer> _synthesizer = new(() => new SpeechSynthesizer());
    private readonly Lazy<MediaPlayer> _player = new(() =>
    {
        var player = new MediaPlayer { AutoPlay = false };
        player.CommandManager.IsEnabled = false; // not a media session: no media keys, no lock-screen tile
        return player;
    });
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private bool _voiceFailed;

    public WindowsSpeechOutput(Func<PocketVoice?> voice, Func<double> speed, IThambiLog? log = null)
    {
        _voice = voice;
        _speed = speed;
        _log = log ?? NullLog.Instance;
    }

    public event Action<string?>? CaptionChanged;

    /// <summary>Loads the voice while the student is still talking.</summary>
    public void WarmUp()
    {
        if (_voiceFailed) return;
        _ = Task.Run(() =>
        {
            // Asking for the voice looks at files, and the first time at the engine, so not on the caller's thread.
            try { _voice()?.WarmUp(); }
            catch (Exception error) { _voiceFailed = true; _log.Warn($"Thambi's voice could not load, using the Windows voice: {error.GetType().Name}"); }
        });
    }

    public void Stop()
    {
        lock (_gate)
        {
            _current?.Cancel();
            _current = null;
        }
        try { if (_player.IsValueCreated) _player.Value.Pause(); } catch (Exception) { }
        CaptionChanged?.Invoke(null);
    }

    public Task SpeakAsync(IReadOnlyList<SpeechChunk> chunks, CancellationToken cancellationToken) =>
        chunks.Count == 0 ? Task.CompletedTask : SpeakAsItComesAsync(SpeechPlayback.Whole(chunks), cancellationToken);

    public async Task SpeakAsItComesAsync(IAsyncEnumerable<SpeechChunk> chunks, CancellationToken cancellationToken)
    {
        CancellationTokenSource source;
        lock (_gate)
        {
            _current?.Cancel();
            _current = source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        }
        try
        {
            await SpeechPlayback.RunAsync(chunks, SynthesizeAsync, PlayAsync, chunk => CaptionChanged?.Invoke(chunk.DisplayText), source.Token).ConfigureAwait(false);
        }
        finally
        {
            bool isReplaced;
            lock (_gate)
            {
                isReplaced = _current is not null && _current != source;
                if (_current == source) _current = null;
            }
            source.Dispose();
            // A newer answer shows its own sentences, and must not lose them because an older one ended.
            if (!isReplaced) CaptionChanged?.Invoke(null);
        }
    }

    private async Task<IRandomAccessStream> SynthesizeAsync(string text, CancellationToken token)
    {
        if (!_voiceFailed && _voice() is { } voice)
        {
            try
            {
                // Speed is applied when playing (pitch kept), the same for both voices.
                var wav = await Task.Run(() => voice.SpeakWav(text, 1.0, token), token).ConfigureAwait(false);
                return await ToStreamAsync(wav).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                _voiceFailed = true; // the rest of this run uses the Windows voice
                _log.Warn($"Thambi's voice failed, using the Windows voice: {error.GetType().Name}");
            }
        }
        return await _synthesizer.Value.SynthesizeTextToStreamAsync(text).AsTask(token).ConfigureAwait(false);
    }

    private static async Task<IRandomAccessStream> ToStreamAsync(byte[] bytes)
    {
        var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        return stream;
    }

    private async Task PlayAsync(IRandomAccessStream stream, CancellationToken token)
    {
        var player = _player.Value;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnEnded(MediaPlayer sender, object args) => finished.TrySetResult();
        void OnFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) => finished.TrySetException(new InvalidOperationException($"Playback failed: {args.Error}"));
        player.MediaEnded += OnEnded;
        player.MediaFailed += OnFailed;
        try
        {
            var contentType = stream is SpeechSynthesisStream synthesized ? synthesized.ContentType : "audio/wav";
            player.Source = MediaSource.CreateFromStream(stream, contentType);
            player.PlaybackSession.PlaybackRate = Math.Clamp(_speed(), 0.5, 1.5);
            player.Play();
            using (token.Register(() => finished.TrySetCanceled(token)))
                await finished.Task.ConfigureAwait(false);
        }
        finally
        {
            player.MediaEnded -= OnEnded;
            player.MediaFailed -= OnFailed;
        }
    }

    public void Dispose()
    {
        Stop();
        if (_player.IsValueCreated) _player.Value.Dispose();
        if (_synthesizer.IsValueCreated) _synthesizer.Value.Dispose();
    }
}
