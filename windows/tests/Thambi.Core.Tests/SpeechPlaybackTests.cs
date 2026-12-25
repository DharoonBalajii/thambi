using System.Threading.Channels;
using Thambi.Core.Speech;

namespace Thambi.Core.Tests;

/// <summary>An answer that is spoken while it still arrives: how it is cut, played and remembered.</summary>
public class SpeechPlaybackTests
{
    private sealed class Sound(string words) : IDisposable
    {
        public string Words { get; } = words;
        public bool IsDropped { get; private set; }
        public void Dispose() => IsDropped = true;
    }

    private readonly List<string> _log = [];
    private readonly List<Sound> _sounds = [];

    private Task<Sound> MakeAsync(string words, CancellationToken token)
    {
        _log.Add("make " + words);
        var sound = new Sound(words);
        _sounds.Add(sound);
        return Task.FromResult(sound);
    }

    private Task PlayAsync(Sound sound, CancellationToken token)
    {
        Assert.False(sound.IsDropped);
        _log.Add("play " + sound.Words);
        return Task.CompletedTask;
    }

    private SpeechChunk Chunk(string words) => new(words, words, 0, () => _log.Add("reached " + words));

    [Fact]
    public async Task TheNextSound_IsMadeWhileThisOnePlays()
    {
        await SpeechPlayback.RunAsync(SpeechPlayback.Whole([Chunk("a"), Chunk("b")]), MakeAsync, PlayAsync, chunk => _log.Add("began " + chunk.Text), CancellationToken.None);
        Assert.Equal(["make a", "make b", "reached a", "began a", "play a", "reached b", "began b", "play b"], _log);
        Assert.All(_sounds, sound => Assert.True(sound.IsDropped));
    }

    [Fact]
    public async Task ALateChunk_IsWaitedFor()
    {
        var coming = Channel.CreateUnbounded<SpeechChunk>();
        coming.Writer.TryWrite(Chunk("a"));
        var speaking = SpeechPlayback.RunAsync(coming.Reader.ReadAllAsync(), MakeAsync, PlayAsync, _ => { }, CancellationToken.None);
        Assert.Contains("play a", _log);
        Assert.False(speaking.IsCompleted);
        coming.Writer.TryWrite(Chunk("b"));
        coming.Writer.Complete();
        await speaking.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("play b", _log[^1]);
    }

    [Fact]
    public async Task Stopped_NothingMoreIsHeard_AndNoSoundIsLeftBehind()
    {
        using var stop = new CancellationTokenSource();
        var speaking = SpeechPlayback.RunAsync(SpeechPlayback.Whole([Chunk("a"), Chunk("b")]), MakeAsync, (_, token) => Task.Delay(Timeout.Infinite, token), _ => { }, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => speaking);
        Assert.DoesNotContain("reached b", _log);
        await AskPipelineTests.WaitUntil(() => _sounds.Count == 2 && _sounds.All(sound => sound.IsDropped));
    }

    [Fact]
    public async Task AVoiceThatFails_SaysSo() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => SpeechPlayback.RunAsync<Sound>(SpeechPlayback.Whole([Chunk("a")]),
            (_, _) => throw new InvalidOperationException(), PlayAsync, _ => { }, CancellationToken.None));

    [Fact]
    public void TheParts_FitTogether()
    {
        const string longSentence = "this is a rather long opening phrase, and it goes on for quite a while after the comma too.";
        // Cut at its comma so the voice starts sooner, but not when it is speaking already.
        Assert.Equal(2, SpeechChunker.MakeChunks([new SpokenSegment(longSentence)]).Count);
        Assert.Single(SpeechChunker.MakeChunks([new SpokenSegment(longSentence)], isFirstPart: false));
        // The pause after the last sentence is there when more is to come.
        Assert.Equal(0, SpeechChunker.MakeChunks([new SpokenSegment("One. Two.")])[^1].GapAfterSeconds);
        Assert.Equal(SpeechChunker.GapAfterSentenceSeconds, SpeechChunker.MakeChunks([new SpokenSegment("One. Two.")], isLastPart: false)[^1].GapAfterSeconds);
    }

    [Fact]
    public async Task SayThatAgain_HasTheWholeAnswer_AlsoWhenItCameInParts()
    {
        var voice = new Fakes.FakeSpeech([]);
        var speech = new RememberingSpeech(voice);
        var coming = Channel.CreateUnbounded<SpeechChunk>();
        coming.Writer.TryWrite(Chunk("One."));
        var speaking = speech.SpeakAsItComesAsync(coming.Reader.ReadAllAsync(), CancellationToken.None);
        Assert.Equal("One.", speech.LastSaid.Whole());
        coming.Writer.TryWrite(Chunk("Two."));
        coming.Writer.Complete();
        await speaking.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("One. Two.", speech.LastSaid.Whole());
        Assert.Equal(["One.", "Two."], voice.Spoken.SelectMany(chunks => chunks).Select(chunk => chunk.DisplayText));
        Assert.Equal(1, speech.Pace);
    }

    /// <summary>A voice that only knows how to say a whole answer.</summary>
    private sealed class PlainVoice : ISpeechOutput
    {
        public readonly List<int> Counts = [];
        public Task SpeakAsync(IReadOnlyList<SpeechChunk> chunks, CancellationToken cancellationToken)
        {
            Counts.Add(chunks.Count);
            return Task.CompletedTask;
        }
        public void Stop() { }
        public void WarmUp() { }
        public event Action<string?>? CaptionChanged { add { } remove { } }
    }

    [Fact]
    public async Task AVoiceThatCannotBeginEarly_SaysItAllAtOnce()
    {
        var voice = new PlainVoice();
        ISpeechOutput speech = voice;
        await speech.SpeakAsItComesAsync(SpeechPlayback.Whole([Chunk("a"), Chunk("b")]), CancellationToken.None);
        Assert.Equal(2, Assert.Single(voice.Counts));
    }
}
