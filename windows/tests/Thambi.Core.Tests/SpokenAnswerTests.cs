using Thambi.Core.Dictation;

namespace Thambi.Core.Tests;

public class SpokenAnswerTests
{
    private sealed class Microphone(bool isMissing = false) : IMicrophone
    {
        public event Action<byte[]>? AudioAvailable;
        public event Action<double>? LevelChanged;
        public bool IsRunning { get; private set; }
        public void Start() => IsRunning = isMissing ? throw new InvalidOperationException("no microphone") : true;
        public void Stop() => IsRunning = false;
        public void Emit(byte[] pcm) { AudioAvailable?.Invoke(pcm); LevelChanged?.Invoke(0.5); }
    }

    private sealed class SaidError() : Exception("Turn it on in Windows Settings."), IUserFacingError { public string UserMessage => Message; }

    /// <summary>Hears what a test says, once <see cref="Ready"/> lets it open.</summary>
    private sealed class Recogniser(string text, Exception? failure = null) : ITranscriber, ITranscriptionSession
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<byte> Audio { get; } = [];
        public int Closed { get; private set; }

        public async Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
        {
            await Ready.Task.WaitAsync(cancellationToken);
            return failure is null ? this : throw failure;
        }

        public void SendAudio(byte[] pcm) => Audio.AddRange(pcm);
        public Task<string> FinishAsync(CancellationToken cancellationToken) => Task.FromResult(text);
        public ValueTask DisposeAsync() { Closed++; return ValueTask.CompletedTask; }
    }

    private readonly List<string> _heard = [];
    private readonly Fakes.MemoryStore _dictionary = new() { Contents = "care boss -> Kerberos" };

    private SpokenAnswer Voice(IMicrophone microphone, Recogniser recogniser, Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        new(microphone, recogniser, _dictionary, () => { }, delay: delay ?? ((_, token) => Task.Delay(Timeout.Infinite, token)));

    [Fact]
    public async Task WhatIsSaidWhileItOpens_IsHeardToo()
    {
        var microphone = new Microphone();
        var recogniser = new Recogniser(" care boss gives out tickets ");
        var voice = Voice(microphone, recogniser);
        var turn = voice.StartAsync(_heard.Add);
        Assert.True(voice.IsListening);
        await WaitFor(() => microphone.IsRunning);
        microphone.Emit([1, 2]);
        recogniser.Ready.SetResult();
        await voice.StopAsync();
        await turn;
        Assert.Equal(["Kerberos gives out tickets"], _heard);
        Assert.Equal([1, 2], recogniser.Audio);
        Assert.False(voice.IsListening || voice.IsFinishing || microphone.IsRunning);
        Assert.Null(voice.Problem);
        Assert.Equal(1, recogniser.Closed);
    }

    [Fact]
    public async Task DuringALecture_ItSaysWhyAndLeavesTheMicrophoneAlone()
    {
        var microphone = new Microphone();
        string? reason = "A lecture is being recorded.";
        var recogniser = new Recogniser("a page");
        recogniser.Ready.SetResult();
        var voice = new SpokenAnswer(microphone, recogniser, _dictionary, () => { }, delay: (_, _) => Task.CompletedTask, whyNot: () => reason);
        await voice.StartAsync(_heard.Add);
        Assert.Equal(reason, voice.Problem);
        Assert.False(voice.IsListening || microphone.IsRunning);
        Assert.Empty(_heard);

        reason = null;
        await voice.StartAsync(_heard.Add);
        Assert.Null(voice.Problem);
        Assert.Equal(["a page"], _heard);
    }

    [Fact]
    public async Task ALongTurn_EndsByItselfAndKeepsTheWords()
    {
        var recogniser = new Recogniser("a deadlock needs four conditions");
        recogniser.Ready.SetResult();
        TimeSpan? waited = null;
        var voice = Voice(new Microphone(), recogniser, (time, _) => { waited = time; return Task.CompletedTask; });
        await voice.StartAsync(_heard.Add);
        Assert.Equal(SpokenAnswer.LongestTurn, waited);
        Assert.Equal(["a deadlock needs four conditions"], _heard);
        Assert.False(voice.IsListening);
        await voice.StopAsync(); // too late, and harmless
        Assert.Single(_heard);
    }

    [Fact]
    public async Task Cancelled_NothingIsHandedOver()
    {
        var recogniser = new Recogniser("never mind");
        var voice = Voice(new Microphone(), recogniser);
        var turn = voice.StartAsync(_heard.Add);
        await voice.CancelAsync();
        await turn;
        Assert.Empty(_heard);
        Assert.Null(voice.Problem);
        Assert.False(voice.IsFinishing);
    }

    [Fact]
    public async Task EndedBeforeTheMicrophoneIsOpen_ItIsClosedAgain()
    {
        var microphone = new Microphone();
        using var isSilent = new ManualResetEventSlim();
        var voice = new SpokenAnswer(microphone, new Recogniser("never mind"), _dictionary, () => isSilent.Wait());
        var turn = voice.StartAsync(_heard.Add);
        var ending = voice.CancelAsync();
        isSilent.Set();
        await ending;
        await turn;
        Assert.False(microphone.IsRunning || voice.IsListening || voice.IsFinishing);
        Assert.Empty(_heard);
    }

    [Fact]
    public async Task WhenItCanNotListen_ItSaysWhyAndCanBeTriedAgain()
    {
        var refusing = new Recogniser("", new SaidError());
        refusing.Ready.SetResult();
        var voice = Voice(new Microphone(), refusing);
        await voice.StartAsync(_heard.Add);
        Assert.Equal("Turn it on in Windows Settings.", voice.Problem);
        Assert.False(voice.IsListening);

        var without = Voice(new Microphone(isMissing: true), new Recogniser("x"));
        await without.StartAsync(_heard.Add);
        Assert.Contains("microphone", without.Problem);

        var silent = new Recogniser("  ");
        silent.Ready.SetResult();
        var quiet = Voice(new Microphone(), silent);
        var turn = quiet.StartAsync(_heard.Add);
        await quiet.StopAsync();
        await turn;
        Assert.Contains("Nothing was heard", quiet.Problem);
        Assert.Empty(_heard);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
