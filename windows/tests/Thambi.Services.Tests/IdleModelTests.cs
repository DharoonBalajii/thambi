using Thambi.Services.Speech;
using Thambi.Services.Transcription;

namespace Thambi.Services.Tests;

/// <summary>When a speech model is in memory: loaded at its first use, let go after ten minutes without one.</summary>
public class IdleModelTests
{
    private sealed class FakeModel : IDisposable
    {
        public bool IsGone { get; private set; }
        public void Dispose() => IsGone = true;
    }

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private readonly StepClock _clock = new(new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero));
    private readonly List<FakeModel> _loaded = [];

    private IdleModel<FakeModel> Open() => new("test", () =>
    {
        var model = new FakeModel();
        lock (_loaded) _loaded.Add(model);
        return model;
    }, _clock);

    [Fact]
    public void NothingIsLoadedUntilSomebodyNeedsIt()
    {
        using var model = Open();
        model.Keep().Dispose();
        Assert.Empty(_loaded);
        Assert.Equal(0, _clock.RunningTimers);
        Assert.Equal(7, model.Use(_ => 7));
        Assert.True(model.IsLoaded);
        model.Use(_ => 7);
        Assert.Single(_loaded);
    }

    [Fact]
    public void TenMinutesAfterItsLastUseItGoesAndTheNextUseLoadsItAgain()
    {
        using var model = Open();
        model.WarmUp();
        _clock.Pass(IdleModel<FakeModel>.IdleTime - OneSecond);
        // Each use starts the ten minutes again, and so does a key press.
        model.Use(_ => true);
        _clock.Pass(IdleModel<FakeModel>.IdleTime - OneSecond);
        model.WarmUp();
        _clock.Pass(IdleModel<FakeModel>.IdleTime - OneSecond);
        Assert.False(_loaded.Single().IsGone);
        Assert.Equal(1, _clock.RunningTimers);

        _clock.Pass(OneSecond);
        Assert.True(_loaded.Single().IsGone);
        Assert.False(model.IsLoaded);
        Assert.Equal(0, _clock.RunningTimers);

        Assert.False(model.Use(loaded => loaded.IsGone));
        Assert.Equal(2, _loaded.Count);
    }

    [Fact]
    public void ItNeverGoesUnderSomebody()
    {
        using var model = Open();
        var lecture = model.Keep();
        model.Use(_ => true);
        _clock.Pass(TimeSpan.FromHours(2));
        Assert.True(model.IsLoaded);

        // Not while it works either, however long that takes.
        var isGoneMeanwhile = model.Use(loaded =>
        {
            _clock.Pass(TimeSpan.FromHours(1));
            return loaded.IsGone;
        });
        Assert.False(isGoneMeanwhile);

        var question = model.Keep();
        lecture.Dispose();
        lecture.Dispose();   // twice counts once
        _clock.Pass(TimeSpan.FromHours(1));
        Assert.True(model.IsLoaded);

        question.Dispose();
        _clock.Pass(IdleModel<FakeModel>.IdleTime);
        Assert.True(_loaded.Single().IsGone);
    }

    [Fact]
    public void AModelThatCouldNotLoadIsTriedAgain()
    {
        var tries = 0;
        using var model = new IdleModel<FakeModel>("test", () => ++tries == 1 ? throw new IOException("busy") : new FakeModel(), _clock);
        Assert.Throws<IOException>(model.WarmUp);
        Assert.Equal(0, _clock.RunningTimers);
        model.WarmUp();
        Assert.True(model.IsLoaded);
    }

    [Fact]
    public async Task QuittingWaitsHalfASecondAtTheMostAndNeverTakesTheModelAwayFromWork()
    {
        var model = Open();
        using var isWorking = new ManualResetEventSlim();
        using var mayFinish = new ManualResetEventSlim();
        var work = Task.Run(() => model.Use(loaded =>
        {
            isWorking.Set();
            mayFinish.Wait(TimeSpan.FromSeconds(20));
            return loaded.IsGone;
        }));
        Assert.True(isWorking.Wait(TimeSpan.FromSeconds(20)));

        var started = Environment.TickCount64;
        await Task.Run(model.Dispose);
        Assert.InRange(Environment.TickCount64 - started, 400, 10_000);
        Assert.True(model.IsClosed);
        mayFinish.Set();
        Assert.False(await work);
        Assert.Throws<ObjectDisposedException>(() => model.Use(_ => true));
    }

    [Fact]
    public void QuittingLetsTheModelGoAtOnceWhenNobodyWorksWithIt()
    {
        var model = Open();
        // A question is being heard: it holds the model, but nothing runs in it.
        using var question = model.Keep();
        model.WarmUp();
        model.Dispose();
        Assert.True(_loaded.Single().IsGone);
        model.Dispose();
    }
}

/// <summary>The voice, with an engine that only pretends.</summary>
public class PocketVoiceTests
{
    private sealed class FakeVoice : IVoiceEngine
    {
        public List<string> Said { get; } = [];
        public int Pieces { get; private set; }
        /// <summary>Called after every piece, with its number from 1.</summary>
        public Action<int>? Spoke { get; set; }

        public (float[] Samples, int SampleRate) Speak(string text, float speed, Func<bool> goesOn)
        {
            Said.Add(text);
            for (var piece = 1; piece <= 10; piece++)
            {
                Pieces++;
                Spoke?.Invoke(piece);
                if (!goesOn()) break;
            }
            return ([0.5f, -0.5f], 24_000);
        }

        public void Dispose() { }
    }

    private readonly FakeVoice _engine = new();
    private PocketVoice Open() => new(() => _engine, TimeProvider.System);

    [Fact]
    public void ASentenceBecomesAWavFile()
    {
        using var voice = Open();
        var (samples, rate) = Wav.ReadMono(voice.SpeakWav("Paging splits memory.", 1.0));
        Assert.Equal(24_000, rate);
        Assert.Equal(2, samples.Length);
        Assert.Equal(10, _engine.Pieces);
    }

    [Fact]
    public void ACancelledSentenceStopsAtItsNextPiece()
    {
        using var voice = Open();
        using var cancel = new CancellationTokenSource();
        _engine.Spoke = piece => { if (piece == 3) cancel.Cancel(); };
        Assert.Throws<OperationCanceledException>(() => voice.SpeakWav("Paging splits memory.", 1.0, cancel.Token));
        Assert.Equal(3, _engine.Pieces);
    }

    [Fact]
    public async Task ASentenceThatIsCancelledWhileItWaitsIsNeverMade()
    {
        using var voice = Open();
        using var cancel = new CancellationTokenSource();
        using var isSpeaking = new ManualResetEventSlim();
        using var mayGoOn = new ManualResetEventSlim();
        _engine.Spoke = piece =>
        {
            if (piece > 1) return;
            isSpeaking.Set();
            mayGoOn.Wait(TimeSpan.FromSeconds(20));
        };
        var first = Task.Run(() => voice.SpeakWav("One.", 1.0));
        Assert.True(isSpeaking.Wait(TimeSpan.FromSeconds(20)));
        var second = Task.Run(() => voice.SpeakWav("Two.", 1.0, cancel.Token));
        await cancel.CancelAsync();
        mayGoOn.Set();
        await first;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(["One."], _engine.Said);
    }

    [Fact]
    public async Task QuittingStopsTheSentenceThatIsBeingMade()
    {
        var voice = Open();
        using var isSpeaking = new ManualResetEventSlim();
        _engine.Spoke = piece =>
        {
            isSpeaking.Set();
            Thread.Sleep(20);
        };
        var speaking = Task.Run(() => voice.SpeakWav("Paging splits memory.", 1.0));
        Assert.True(isSpeaking.Wait(TimeSpan.FromSeconds(20)));
        voice.Dispose();
        await speaking;
        Assert.InRange(_engine.Pieces, 1, 9);
    }
}

/// <summary>Hearing on this PC, with ears that only pretend.</summary>
public class MoonshineMemoryTests
{
    private sealed class FakeEars : IHearingEngine
    {
        public bool IsGone { get; private set; }
        public string Read(float[] samples) => IsGone ? throw new ObjectDisposedException(nameof(FakeEars)) : $" {samples.Length} ";
        public void Dispose() => IsGone = true;
    }

    private readonly StepClock _clock = new(new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero));
    private readonly List<FakeEars> _loaded = [];
    private bool _isBroken;

    private MoonshineTranscriber Open(string? folder = "models") => new(() => folder, _ =>
    {
        if (_isBroken) throw new FileNotFoundException("gone");
        var ears = new FakeEars();
        lock (_loaded) _loaded.Add(ears);
        return ears;
    }, _clock);

    private int Loaded { get { lock (_loaded) return _loaded.Count; } }

    [Fact]
    public async Task TheModelLoadsWhileTheStudentStillTalksAndStaysUntilTheyAreDone()
    {
        using var ears = Open();
        var session = await ears.OpenAsync([], CancellationToken.None);
        Assert.True(SpinWait.SpinUntil(() => Loaded == 1, TimeSpan.FromSeconds(20)));
        // Typing by voice can go on for minutes; whatever the clock says, the model is there at the end.
        session.SendAudio(new byte[8_000]);
        _clock.Pass(TimeSpan.FromMinutes(30));
        Assert.Equal("4000", await session.FinishAsync(CancellationToken.None));
        Assert.Equal(1, Loaded);

        await session.DisposeAsync();
        // The task that loaded it may only just be leaving.
        Assert.True(SpinWait.SpinUntil(() =>
        {
            _clock.Pass(IdleModel<IHearingEngine>.IdleTime);
            return _loaded.Single().IsGone;
        }, TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void ALectureKeepsTheModelThroughALongPause()
    {
        using var ears = Open();
        var lecture = ears.Keep();
        Assert.Equal("4000", ears.Transcribe(new float[4_000]));
        _clock.Pass(TimeSpan.FromHours(1.5));
        Assert.Equal("4000", ears.Transcribe(new float[4_000]));
        Assert.Equal(1, Loaded);
        lecture.Dispose();
        _clock.Pass(IdleModel<IHearingEngine>.IdleTime);
        Assert.True(_loaded.Single().IsGone);
    }

    [Fact]
    public async Task AModelThatWontLoadIsToldWhenTheWordsAreWanted()
    {
        _isBroken = true;
        using var ears = Open();
        await using var session = await ears.OpenAsync([], CancellationToken.None);
        session.SendAudio(new byte[8_000]);
        await Assert.ThrowsAsync<FileNotFoundException>(() => session.FinishAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WithoutTheModelNothingOpens()
    {
        using var ears = Open(folder: null);
        Assert.False(ears.IsReady);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ears.OpenAsync([], CancellationToken.None));
    }
}
