using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Input;
using Thambi.Core.Pointing;
using Thambi.Core.Usage;

namespace Thambi.Core.Tests;

/// <summary>The ask flow reports each step to the clock at the right moment (TimingLog counts them).</summary>
public class AskTimingTests
{
    private sealed class Notebook(List<string> events) : IQuestionTimes
    {
        public void Began(TimedKind kind) => events.Add("began " + kind);
        public void Reached(TimedStep step) => events.Add(step.ToString());
        public void Forget() => events.Add("forget");
    }

    private sealed class QuietMicrophone : IMicrophone
    {
        public event Action<byte[]>? AudioAvailable { add { } remove { } }
        public event Action<double>? LevelChanged { add { } remove { } }
        public void Start() { }
        public void Stop() { }
    }

    private sealed class Hears(string words) : ITranscriber, ITranscriptionSession
    {
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken) => Task.FromResult<ITranscriptionSession>(this);
        public void SendAudio(byte[] pcm) { }
        public Task<string> FinishAsync(CancellationToken cancellationToken) => Task.FromResult(words);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NoMaps : IBusynessMapBuilder
    {
        public ScreenBusynessMap? Build(ScreenCapture capture) => null;
    }

    private sealed class PicturesRefused : Exception, IRefusedQuestion
    {
        public bool IsOnlyThePictures => true;
    }

    /// <summary>What the clock was told, with the first spoken sentence in its place.</summary>
    private static async Task<List<string>> Ask(Action<Fakes>? prepare = null, string words = "what is a mutex")
    {
        var f = new Fakes();
        prepare?.Invoke(f);
        var times = new Notebook(f.Events);
        var pipeline = new AskPipeline(f.Capturer, new NoMaps(), f.Model, f.Speech, f.Overlay, f.Library, f.Memory, f.Dictionary, f.Settings, f.Notes, times: times);
        var session = new PushToTalkSession(new QuietMicrophone(), new Hears(words), pipeline, f.Speech, f.Overlay, f.Dictionary, times: times);
        await session.Handle(ShortcutSignal.Pressed);
        f.Events.Clear();
        await session.Handle(ShortcutSignal.Released);
        return f.Events.Where(e => e == "forget" || e.StartsWith("began", StringComparison.Ordinal) || Enum.TryParse<TimedStep>(e, out _) || e.StartsWith("say:", StringComparison.Ordinal))
            .Select(e => e.StartsWith("say:", StringComparison.Ordinal) ? "voice" : e).ToList();
    }

    [Fact]
    public async Task ASpokenQuestion_PassesEveryStep() =>
        Assert.Equal(["began Spoken", "Transcript", "Pictures", "Sent", "FirstText", "voice"], await Ask());

    [Fact]
    public async Task AskedAgainWithoutPictures_IsSentTwice() =>
        Assert.Equal(["began Spoken", "Transcript", "Pictures", "Sent", "Sent", "FirstText", "voice"],
            (await Ask(f => f.Model.PictureFailure = new PicturesRefused())).Take(7));

    [Fact]
    public async Task AskedAgainWithTheOtherMonitors_IsSentTwice() =>
        Assert.Equal(["began Spoken", "Transcript", "Pictures", "Sent", "FirstText", "Sent", "FirstText", "voice"], await Ask(f =>
        {
            f.Capturer.Captures = [f.Capturer.Captures[0], f.Capturer.Captures[0] with { IsCursorScreen = false, MonitorBounds = new RectD(2304, 0, 1920, 1080) }];
            f.Model.AnswersFirst.Enqueue("[OTHER SCREENS]");
        }));

    [Fact]
    public async Task AnAnswerThatBreaksOffAfterItsOpening_IsForgotten() =>
        Assert.Equal(["began Spoken", "Transcript", "Pictures", "Sent", "FirstText", "voice", "forget"], await Ask(f =>
        {
            f.Model.Beginning = "A mutex lets only one thread in at any one time. Anoth";
            f.Model.Rest = new TaskCompletionSource();
            f.Model.Rest.SetException(new InvalidOperationException());
        }));

    [Fact]
    public async Task AFailedQuestion_IsForgottenBeforeTheApology() =>
        Assert.Equal(["began Spoken", "Transcript", "Pictures", "Sent", "forget", "voice"], await Ask(f => f.Model.Failure = new InvalidOperationException()));

    [Fact]
    public async Task AnAnswerWithoutWords_IsNotAWait() =>
        Assert.Equal(["began Spoken", "Transcript", "Pictures", "Sent", "FirstText", "forget"], await Ask(f => f.Model.Answer = "[POINT:100,50:file]"));

    [Fact]
    public async Task NothingHeard_NothingReached() => Assert.Equal(["began Spoken"], await Ask(words: "  "));
}
