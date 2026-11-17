using Thambi.Core;
using Thambi.Core.Speech;
using Thambi.Services.Speech;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace Thambi.Platform.Windows.Speech;

/// <summary>
/// Thambi's voice. The local voice server on 127.0.0.1:8789 when it is running (the same server
/// the Mac uses), otherwise the Windows voice (SpeechSynthesizer, free, on-device). Chunks play one
/// after another; each chunk's action (point, mark) fires as it starts, and the next chunk is
/// synthesised while the current one plays so there is no gap.
/// </summary>
public sealed class WindowsSpeechOutput : ISpeechOutput, IDisposable
{
    private readonly LocalVoiceServerClient _server;
    private readonly Func<double> _speed;
    private readonly IThambiLog _log;
    private readonly SpeechSynthesizer _synthesizer = new();
    private readonly MediaPlayer _player = new() { AutoPlay = false };
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private bool? _serverAvailable;
    private DateTimeOffset _serverCheckedAt;

    public WindowsSpeechOutput(LocalVoiceServerClient server, Func<double> speed, IThambiLog? log = null)
    {
        _server = server;
        _speed = speed;
        _log = log ?? NullLog.Instance;
        _player.CommandManager.IsEnabled = false; // not a media session: no media keys, no lock-screen tile
    }

    public event Action<string?>? CaptionChanged;

    public void WarmUp()
    {
        // Re-check the server at most once a minute; warming it loads the voice while the user talks.
        if (DateTimeOffset.UtcNow - _serverCheckedAt < TimeSpan.FromMinutes(1) && _serverAvailable is not null)
        {
            if (_serverAvailable == true) _ = _server.WarmAsync();
            return;
        }
        _serverCheckedAt = DateTimeOffset.UtcNow;
        _ = Task.Run(async () => _serverAvailable = await _server.IsAvailableAsync().ConfigureAwait(false));
    }

    public void Stop()
    {
        lock (_gate)
        {
            _current?.Cancel();
            _current = null;
        }
        try { _player.Pause(); } catch (Exception) { }
        CaptionChanged?.Invoke(null);
    }

    public async Task SpeakAsync(IReadOnlyList<SpeechChunk> chunks, CancellationToken cancellationToken)
    {
        if (chunks.Count == 0) return;
        CancellationTokenSource source;
        lock (_gate)
        {
            _current?.Cancel();
            _current = source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        }
        var token = source.Token;
        try
        {
            var next = SynthesizeAsync(chunks[0].Text, token);
            for (var i = 0; i < chunks.Count; i++)
            {
                var stream = await next.ConfigureAwait(false);
                if (i + 1 < chunks.Count) next = SynthesizeAsync(chunks[i + 1].Text, token);
                token.ThrowIfCancellationRequested();

                chunks[i].OnStartedSpeaking?.Invoke();
                CaptionChanged?.Invoke(chunks[i].DisplayText);
                await PlayAsync(stream, token).ConfigureAwait(false);
                if (chunks[i].GapAfterSeconds > 0) await Task.Delay(TimeSpan.FromSeconds(chunks[i].GapAfterSeconds), token).ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_gate)
            {
                if (_current == source) _current = null;
            }
            source.Dispose();
            CaptionChanged?.Invoke(null);
        }
    }

    private async Task<IRandomAccessStream> SynthesizeAsync(string text, CancellationToken token)
    {
        if (_serverAvailable == true)
        {
            try
            {
                var wav = await _server.SpeakAsync(text, token).ConfigureAwait(false);
                return await ToStreamAsync(wav).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                _serverAvailable = false; // finish this answer with the Windows voice
                _log.Warn($"Local voice server failed, using the Windows voice: {error.GetType().Name}");
            }
        }
        return await _synthesizer.SynthesizeTextToStreamAsync(text).AsTask(token).ConfigureAwait(false);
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
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnEnded(MediaPlayer sender, object args) => finished.TrySetResult();
        void OnFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) => finished.TrySetException(new InvalidOperationException($"Playback failed: {args.Error}"));
        _player.MediaEnded += OnEnded;
        _player.MediaFailed += OnFailed;
        try
        {
            var contentType = stream is SpeechSynthesisStream synthesized ? synthesized.ContentType : "audio/wav";
            _player.Source = MediaSource.CreateFromStream(stream, contentType);
            _player.PlaybackSession.PlaybackRate = Math.Clamp(_speed(), 0.5, 1.5);
            _player.Play();
            using (token.Register(() => finished.TrySetCanceled(token)))
                await finished.Task.ConfigureAwait(false);
        }
        finally
        {
            _player.MediaEnded -= OnEnded;
            _player.MediaFailed -= OnFailed;
            stream.Dispose();
        }
    }

    public void Dispose()
    {
        Stop();
        _player.Dispose();
        _synthesizer.Dispose();
    }
}
