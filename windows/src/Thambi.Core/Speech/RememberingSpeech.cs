using System.Threading.Channels;

namespace Thambi.Core.Speech;

/// <summary>
/// The last thing Thambi said, for "say that again" (SpokenAnswerMemory.swift on the Mac). Only in
/// memory, only the last one, and only for ten minutes: after that the student means something else, and
/// the question goes to the AI.
/// </summary>
public sealed class SpokenAnswerMemory(TimeProvider? time = null)
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _gate = new();
    private string _text = "";
    private DateTimeOffset? _saidAt;

    public void Said(string words)
    {
        if (string.IsNullOrWhiteSpace(words)) return;
        lock (_gate)
        {
            _text = words.Trim();
            _saidAt = _time.GetUtcNow();
        }
    }

    /// <summary>The same words once more: the ten minutes begin again.</summary>
    public void SaidAgain()
    {
        lock (_gate)
        {
            if (_saidAt is not null) _saidAt = _time.GetUtcNow();
        }
    }

    public string? Whole()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return _saidAt is { } at && now >= at && now - at < KeptFor ? _text : null;
        }
    }

    /// <summary>"Repeat the last part": the last two sentences.</summary>
    public string? End() => Whole() is { } text ? string.Join(' ', SentenceSplitter.Sentences(text).TakeLast(2)) : null;
}

/// <summary>
/// Thambi's voice, with a memory of what it said last. It stands between everything that speaks and the
/// voice itself, so that nothing said can be missed.
/// </summary>
public sealed class RememberingSpeech(ISpeechOutput voice, TimeProvider? time = null) : ISpeechOutput
{
    private sealed class SlowerPace(double pace) { public double Pace { get; } = pace; }

    /// <summary>What is being said again now, and how fast.</summary>
    private SlowerPace? _again;

    public SpokenAnswerMemory LastSaid { get; } = new(time);

    /// <summary>What the chosen speed is multiplied with. Less than 1 while something is said again slowly.</summary>
    public double Pace => Volatile.Read(ref _again)?.Pace ?? 1;

    public Task SpeakAsync(IReadOnlyList<SpeechChunk> chunks, CancellationToken cancellationToken)
    {
        LastSaid.Said(string.Join(' ', chunks.Select(chunk => chunk.DisplayText)));
        Volatile.Write(ref _again, null);
        return voice.SpeakAsync(chunks, cancellationToken);
    }

    /// <summary>An answer whose opening is said while the rest arrives. Its words are remembered as they arrive
    /// and not as they are said, so an answer that was talked over is said again whole.</summary>
    public Task SpeakAsItComesAsync(IAsyncEnumerable<SpeechChunk> chunks, CancellationToken cancellationToken)
    {
        Volatile.Write(ref _again, null);
        var remembered = Channel.CreateUnbounded<SpeechChunk>();
        _ = RememberAsync(chunks, remembered.Writer, cancellationToken);
        return voice.SpeakAsItComesAsync(remembered.Reader.ReadAllAsync(cancellationToken), cancellationToken);
    }

    private async Task RememberAsync(IAsyncEnumerable<SpeechChunk> chunks, ChannelWriter<SpeechChunk> remembered, CancellationToken token)
    {
        try
        {
            var words = "";
            await foreach (var chunk in chunks.WithCancellation(token).ConfigureAwait(false))
            {
                // Something else may be said by now.
                if (token.IsCancellationRequested) break;
                words = words.Length == 0 ? chunk.DisplayText : $"{words} {chunk.DisplayText}";
                LastSaid.Said(words);
                remembered.TryWrite(chunk);
            }
            remembered.TryComplete();
        }
        // Whoever listens to the voice is told.
        catch (Exception error) { remembered.TryComplete(error); }
    }

    /// <summary>Says words from <see cref="LastSaid"/>. The whole answer stays there when only its end is said again.</summary>
    public async Task SpeakAgainAsync(IReadOnlyList<SpeechChunk> chunks, double pace, CancellationToken cancellationToken)
    {
        LastSaid.SaidAgain();
        var mine = new SlowerPace(pace);
        Volatile.Write(ref _again, mine);
        try { await voice.SpeakAsync(chunks, cancellationToken).ConfigureAwait(false); }
        finally
        {
            // A revision is read by the same voice and doesn't come through here. What is said by now keeps its own pace.
            Interlocked.CompareExchange(ref _again, null, mine);
        }
    }

    public void Stop() => voice.Stop();
    public void WarmUp() => voice.WarmUp();

    public event Action<string?>? CaptionChanged
    {
        add => voice.CaptionChanged += value;
        remove => voice.CaptionChanged -= value;
    }
}
