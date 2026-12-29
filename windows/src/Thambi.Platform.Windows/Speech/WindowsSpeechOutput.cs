using Thambi.Core;
using Thambi.Core.Speech;
using Thambi.Core.Practice;
using Thambi.Services.Speech;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace Thambi.Platform.Windows.Speech;

/// <summary>
/// Local Windows speech with continuous playback for English. Pocket remains selectable.
/// Chunks play one after another; each chunk's action (point, mark) fires as it starts, and the
/// next chunk is synthesised while the current one plays so there is no gap.
/// </summary>
public sealed class WindowsSpeechOutput : ISpeechOutput, IDisposable
{
    private readonly Func<PocketVoice?> _voice;
    private readonly Func<double> _speed;
    private readonly Func<AnswerLanguage> _language;
    private readonly IThambiLog _log;
    private readonly SpeechSynthesizer _synthesizer = new();
    private readonly MediaPlayer _player = new() { AutoPlay = false };
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private bool _voiceFailed;

    private readonly Func<string> _english;

    public WindowsSpeechOutput(Func<PocketVoice?> voice, Func<double> speed, IThambiLog? log = null,
        Func<AnswerLanguage>? language = null, Func<string>? english = null)
    {
        _english = english ?? (() => ContinuousVoice.Pocket);
        _language = language ?? (() => AnswerLanguage.Automatic);
        _voice = voice;
        _speed = speed;
        _log = log ?? NullLog.Instance;
        _player.CommandManager.IsEnabled = false; // not a media session: no media keys, no lock-screen tile
    }

    public event Action<string?>? CaptionChanged;

    /// <summary>Loads the voice while the student is still talking.</summary>
    public void WarmUp()
    {
        var choice = _english();
        if (choice != ContinuousVoice.Pocket)
        {
            if (Interlocked.Exchange(ref _warming, 1) == 0)
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var synth = ContinuousVoice.Create(choice, _speed());
                        await ContinuousVoice.RenderAsync(synth, "Ready.", false, default).ConfigureAwait(false);
                    }
                    catch (Exception) { Interlocked.Exchange(ref _warming, 0); }
                });
            return;
        }
        if (_voice() is not { } voice || _voiceFailed) return;
        _ = Task.Run(() =>
        {
            try { voice.WarmUp(); }
            catch (Exception error) { _voiceFailed = true; _log.Warn($"Thambi's voice could not load, using the Windows voice: {error.GetType().Name}"); }
        });
    }

    private int _warming;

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
        Task<IRandomAccessStream>? next = null;
        try
        {
            var choice = _english();
            if (choice != ContinuousVoice.Pocket && _language() is AnswerLanguage.Automatic or AnswerLanguage.English)
            {
                var started = false;
                try
                {
                    await ContinuousVoice.PlayAsync(Sequence(chunks), choice, _speed(), caption =>
                    {
                        started = true;
                        CaptionChanged?.Invoke(caption);
                    }, token).ConfigureAwait(false);
                    return;
                }
                catch (Exception error) when (!started && !token.IsCancellationRequested)
                {
                    _log.Warn($"Continuous voice unavailable, using fallback: {error.GetType().Name}");
                }
            }
            next = SynthesizeAsync(chunks[0].Text, token);
            for (var i = 0; i < chunks.Count; i++)
            {
                var pending = next ?? throw new InvalidOperationException("Missing speech chunk.");
                next = null;
                using var stream = await pending.ConfigureAwait(false);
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
            // An interruption can strand the prefetched stream or finish after a newer caption.
            if (next is not null) _ = DisposePrefetchAsync(next);
            lock (_gate)
            {
                if (_current == source)
                {
                    _current = null;
                    CaptionChanged?.Invoke(null);
                }
            }
            source.Dispose();
        }
    }

    private static async IAsyncEnumerable<SpeechChunk> Sequence(IReadOnlyList<SpeechChunk> chunks)
    {
        await Task.CompletedTask;
        foreach (var chunk in chunks) yield return chunk;
    }

    private static async Task DisposePrefetchAsync(Task<IRandomAccessStream> pending)
    {
        try { (await pending.ConfigureAwait(false)).Dispose(); }
        catch (Exception) { /* Playback has already stopped. */ }
    }

    private async Task<IRandomAccessStream> SynthesizeAsync(string text, CancellationToken token)
    {
        var locale = _language() switch
        {
            AnswerLanguage.Tamil or AnswerLanguage.TamilEnglish => "ta-",
            AnswerLanguage.Hindi or AnswerLanguage.HindiEnglish => "hi-",
            _ => null
        };
        if (locale is not null && SpeechSynthesizer.AllVoices.FirstOrDefault(v =>
            v.Language.StartsWith(locale, StringComparison.OrdinalIgnoreCase)) is { } installed)
        {
            using var local = new SpeechSynthesizer { Voice = installed };
            return await local.SynthesizeTextToStreamAsync(text).AsTask(token).ConfigureAwait(false);
        }
        if (!_voiceFailed && _voice() is { } voice)
        {
            try
            {
                // Speed is applied when playing (pitch kept), the same for both voices.
                var wav = await Task.Run(() => voice.SpeakWav(text, 1.0), token).ConfigureAwait(false);
                return await ToStreamAsync(wav).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                _voiceFailed = true; // the rest of this run uses the Windows voice
                _log.Warn($"Thambi's voice failed, using the Windows voice: {error.GetType().Name}");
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

        }
    }

    public void Dispose()
    {
        Stop();
        _player.Dispose();
        _synthesizer.Dispose();
    }
}
