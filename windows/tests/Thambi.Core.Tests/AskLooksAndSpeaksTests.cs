using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Input;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;

namespace Thambi.Core.Tests;

/// <summary>The ask flow keeps to the rules of <see cref="AskCostTests"/>: which monitors go along, when their
/// pictures are taken, how much of the conversation goes, and what is said before the whole answer is there.</summary>
public class AskLooksAndSpeaksTests
{
    private static readonly RectD First = new(0, 0, 2304, 1440), Second = new(2304, 0, 1920, 1080);

    /// <summary>One sentence long enough to be said early, the start of the next, and the whole answer.</summary>
    private const string Opening = "Paging cuts memory into pieces of one size.";
    private const string Beginning = Opening + " A fr";
    private const string Whole = Opening + " A frame holds one page.";

    private static Fakes TwoMonitors(int withPointer = 1)
    {
        var f = new Fakes();
        f.Capturer.Captures =
        [
            new ScreenCapture([0xFF, 0xD8, 1], "", withPointer == 1, First, 2, 1152, 720),
            new ScreenCapture([0xFF, 0xD8, 2], "", withPointer == 2, Second, 1, 1152, 648),
        ];
        return f;
    }

    /// <summary>What the pictures of the only monitor hold from now on.</summary>
    private static void ShowsNow(Fakes f, byte content) => f.Capturer.Captures = [f.Capturer.Captures[0] with { ImageData = [0xFF, 0xD8, content] }];

    private static List<string> Said(Fakes f) => f.Events.Where(e => e.StartsWith("say:", StringComparison.Ordinal)).Select(e => e[4..]).ToList();

    // ---------------------------------------------------------------- which monitors

    [Fact]
    public async Task OnlyTheMonitorThatMatters_IsSent_AndTheAiMayAskForTheOthers()
    {
        var f = TwoMonitors();
        await f.Pipeline.AskAsync("what is this");
        Assert.Equal(First, Assert.Single(f.Capturer.Asked));
        var request = Assert.Single(f.Model.Requests);
        Assert.StartsWith("user's screen (cursor is here)", Assert.Single(request.Images).Label);
        Assert.Equal("what is this" + ScreenChoice.LeftOutNote(2), request.UserPrompt);
    }

    [Fact]
    public async Task TheAiAsksForTheOthers_AndTheQuestionGoesOnceMoreWithAll()
    {
        var f = TwoMonitors();
        f.Model.AnswersFirst.Enqueue("[OTHER SCREENS]");
        f.Model.Answer = "That is the graph. [POINT:100,50:graph:screen2]";
        var outcome = await f.Pipeline.AskAsync("what is this");

        Assert.Equal(2, f.Model.Requests.Count);
        Assert.Equal([First, Second], f.Capturer.Asked);
        var second = f.Model.Requests[1];
        Assert.Equal(["screen 1 of 2 — cursor is on this screen (primary focus)", "screen 2 of 2 — secondary screen"], second.Images.Select(image => image.Label.Split(" (image")[0]));
        Assert.Equal("what is this", second.UserPrompt);
        Assert.Equal(["That is the graph."], Said(f));
        Assert.Equal(1, outcome!.PointTargetCount);
        Assert.Equal(Second, Assert.Single(f.Overlay.PointedOn));
        // The overlay hears that it is the same question, so kept marks are named once more.
        Assert.Equal(["question:1,0", "question:2,0,again"], f.Events.Where(e => e.StartsWith("question", StringComparison.Ordinal)));
        Assert.Equal([new ConversationTurn("what is this", "That is the graph.")], f.Pipeline.History);
    }

    [Fact]
    public async Task Places_CountTheMonitorsInTheOrderTheyWereSent()
    {
        // The pointer is on the second monitor, and the window in front on the first: both go, the second one first.
        var f = TwoMonitors(withPointer: 2);
        f.Overlay.Page = new MarkPage(1, new RectD(100, 100, 800, 600), [First, Second]);
        f.Model.Answer = "Here. [POINT:100,50:here] And there. [MARK:box:10,10,300,40:there:screen2] Done.";
        await f.Pipeline.AskAsync("what is this");
        Assert.Equal([Second, First], f.Capturer.Asked);
        Assert.Equal([(byte)2, (byte)1], f.Model.Requests[0].Images.Select(image => image.Data[2]));
        Assert.Equal(Second, Assert.Single(f.Overlay.PointedOn));
        Assert.Equal(100 * 1920.0 / 1152, f.Overlay.Points[0].LocalPoint.X, 3);
        Assert.Equal(50 * 1080.0 / 648, f.Overlay.Points[0].LocalPoint.Y, 3);
        Assert.Equal(First, Assert.Single(f.Overlay.Marks).Monitor);
    }

    [Fact]
    public async Task AGreeting_TakesNoPicture_AndNothingIsMissing()
    {
        var f = new Fakes();
        var outcome = await f.Pipeline.AskAsync("hi thambi");
        Assert.Equal(0, f.Capturer.Looks);
        Assert.Empty(f.Model.Requests[0].Images);
        Assert.Equal("hi thambi", f.Model.Requests[0].UserPrompt);
        Assert.Null(outcome!.WentWithoutPicture);
    }

    // ---------------------------------------------------------------- ahead of the words

    /// <summary>Pictures that show 1 are taken ahead. After that the monitor shows 2.</summary>
    private static async Task<(Fakes F, HandClock Clock)> LookedAhead(string heard = "what is", Fakes? fakes = null, HandClock? clock = null)
    {
        clock ??= new HandClock();
        var f = fakes ?? new Fakes(clock: clock);
        ShowsNow(f, 1);
        f.Pipeline.LookAhead(heard);
        await AskPipelineTests.WaitUntil(() => f.Capturer.Taken == 1);
        ShowsNow(f, 2);
        return (f, clock);
    }

    private static byte Seen(Fakes f) => Assert.Single(f.Model.Requests[^1].Images).Data[2];

    [Fact]
    public async Task PicturesTakenAhead_AreUsed()
    {
        var (f, _) = await LookedAhead();
        await f.Pipeline.AskAsync("what is this");
        Assert.Equal(1, Seen(f));
        Assert.Equal(1, f.Capturer.Looks);
        // Only once: the next question looks again.
        await f.Pipeline.AskAsync("and this");
        Assert.Equal(2, Seen(f));
    }

    [Fact]
    public async Task PicturesTakenAhead_AreDropped()
    {
        // The words took too long.
        var (late, clock) = await LookedAhead();
        clock.Seconds += 3;
        await late.Pipeline.AskAsync("what is this");
        Assert.Equal(2, Seen(late));
        // The three seconds were over before there was a question.
        var (forgotten, timer) = await LookedAhead();
        Assert.Equal(1, timer.RunningTimers);
        timer.Tick();
        await AskPipelineTests.WaitUntil(() => forgotten.Capturer.LastToken.IsCancellationRequested);
        await forgotten.Pipeline.AskAsync("what is this");
        Assert.Equal(2, Seen(forgotten));
        // Nothing was said after all, or the screen was switched off in between, even for a moment.
        var (dropped, _) = await LookedAhead();
        dropped.Pipeline.DropEarlyLook();
        await dropped.Pipeline.AskAsync("what is this");
        Assert.Equal(2, Seen(dropped));
        // The student holds the keys again.
        var (again, _) = await LookedAhead();
        again.Pipeline.Interrupt();
        await again.Pipeline.AskAsync("what is this");
        Assert.Equal(2, Seen(again));
    }

    [Fact]
    public async Task SwitchedOffAfterLookingAhead_ThePictureStaysHere()
    {
        using var eye = new ScreenEyeControl(FakeEyeStorage.Saying("on"), new HandClock());
        var (f, _) = await LookedAhead(fakes: new Fakes(eye));
        eye.StudentTurnedOff(forAnHour: false);
        await f.Pipeline.AskAsync("what is this");
        Assert.Empty(Assert.Single(f.Model.Requests).Images);
        // While it is off nothing is looked at ahead either.
        f.Pipeline.LookAhead("what is");
        await f.Pipeline.AskAsync("what is this");
        Assert.Equal(1, f.Capturer.Looks);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("thank you")]
    public async Task NothingIsLookedAtAhead_WhenNoPictureIsNeeded(string heard)
    {
        var f = new Fakes();
        f.Pipeline.LookAhead(heard);
        await f.Pipeline.AskAsync("thank you");
        Assert.Equal(0, f.Capturer.Looks);
    }

    [Fact]
    public async Task TheLastWordsNameMoreMonitors_SoAllAreTakenAnew()
    {
        var f = TwoMonitors();
        f.Pipeline.LookAhead("compare");
        await AskPipelineTests.WaitUntil(() => f.Capturer.Taken == 1);
        await f.Pipeline.AskAsync("compare both screens");
        Assert.Equal([First, Second], f.Capturer.Asked);
        Assert.Equal(2, f.Model.Requests[0].Images.Count);
    }

    // ---------------------------------------------------------------- the talk keys

    private sealed class QuietMicrophone : IMicrophone
    {
        public event Action<byte[]>? AudioAvailable { add { } remove { } }
        public event Action<double>? LevelChanged { add { } remove { } }
        public void Start() { }
        public void Stop() { }
    }

    /// <summary>Has heard the beginning when the keys are let go. The last words come once they are set.</summary>
    private sealed class HearsAsItGoes(string soFar) : ITranscriber, ITranscriptionSession
    {
        public readonly TaskCompletionSource<string> LastWords = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string HeardSoFar => soFar;
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken) => Task.FromResult<ITranscriptionSession>(this);
        public void SendAudio(byte[] pcm) { }
        public Task<string> FinishAsync(CancellationToken cancellationToken) => LastWords.Task;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task LettingGoOfTheKeys_LooksWhileTheLastWordsAreComing()
    {
        var f = new Fakes(clock: new HandClock());
        ShowsNow(f, 1);
        var hears = new HearsAsItGoes("what is");
        var session = new PushToTalkSession(new QuietMicrophone(), hears, f.Pipeline, f.Speech, f.Overlay, f.Dictionary);
        await session.Handle(ShortcutSignal.Pressed);
        Assert.Equal(0, f.Capturer.Looks); // not while the student is still talking
        var asking = session.Handle(ShortcutSignal.Released);
        await AskPipelineTests.WaitUntil(() => f.Capturer.Taken == 1);
        Assert.Empty(f.Model.Requests);
        ShowsNow(f, 2);
        hears.LastWords.SetResult("what is this");
        await asking;
        Assert.Equal(1, Seen(f));
    }

    [Fact]
    public async Task WhatIsAnsweredOnThisPc_IsNotLookedAtAhead()
    {
        var f = new Fakes();
        var hears = new HearsAsItGoes("stop");
        hears.LastWords.SetResult("stop");
        var session = new PushToTalkSession(new QuietMicrophone(), hears, f.Pipeline, f.Speech, f.Overlay, f.Dictionary,
            answerHere: words => Task.FromResult(words == "stop"), isAnsweredHere: words => words == "stop");
        await session.Handle(ShortcutSignal.Pressed);
        await session.Handle(ShortcutSignal.Released);
        Assert.Equal(0, f.Capturer.Looks);
        Assert.Empty(f.Model.Requests);
    }

    [Fact]
    public async Task NothingHeardInTheEnd_DropsThePicture()
    {
        var f = new Fakes(clock: new HandClock());
        ShowsNow(f, 1);
        var hears = new HearsAsItGoes("um");
        var session = new PushToTalkSession(new QuietMicrophone(), hears, f.Pipeline, f.Speech, f.Overlay, f.Dictionary);
        await session.Handle(ShortcutSignal.Pressed);
        var asking = session.Handle(ShortcutSignal.Released);
        await AskPipelineTests.WaitUntil(() => f.Capturer.Taken == 1);
        ShowsNow(f, 2);
        hears.LastWords.SetResult(" ");
        await asking;
        await f.Pipeline.AskAsync("what is this");
        Assert.Equal(2, Seen(f));
    }

    // ---------------------------------------------------------------- the conversation

    [Fact]
    public async Task AfterALongPause_OnlyTheLastFewGoAlong()
    {
        var clock = new HandClock();
        var f = new Fakes(clock: clock);
        for (var i = 0; i < 5; i++) await f.Pipeline.AskAsync($"question {i}");
        Assert.False(f.Model.Requests[1].MarksEndOfHistory); // one exchange is not worth keeping
        Assert.True(f.Model.Requests[2].MarksEndOfHistory);
        clock.Seconds += 601;
        await f.Pipeline.AskAsync("why is that");
        Assert.Equal(["question 2", "question 3", "question 4"], f.Model.Requests[^1].History.Select(turn => turn.UserText));
        Assert.False(f.Model.Requests[^1].MarksEndOfHistory);
        Assert.Equal(4, f.Pipeline.History.Count); // the older ones are forgotten for good
    }

    [Fact]
    public async Task GoOn_TakesTheEndOfTheAnswer_AndTheSamePassages()
    {
        var f = new Fakes();
        f.Library.IsEmpty = false;
        f.Model.Answer = string.Concat(Enumerable.Repeat("word ", 900)) + "the end.";
        await f.Pipeline.AskAsync("explain paging");
        await f.Pipeline.AskAsync("go on please");
        Assert.Equal("explain paging", f.Library.LastSearch);
        var last = Assert.Single(f.Model.Requests[1].History).AssistantText;
        Assert.StartsWith("(shortened) ... ", last);
        Assert.EndsWith("the end.", last);
    }

    [Fact]
    public async Task AnAnswerWithoutWords_IsNotRemembered()
    {
        var f = new Fakes();
        f.Model.Answer = "[POINT:10,10:here]";
        await f.Pipeline.AskAsync("where is it");
        await f.Pipeline.AskAsync("and that");
        Assert.Empty(f.Model.Requests[1].History);
        Assert.Empty(f.Pipeline.History);
    }

    // ---------------------------------------------------------------- an answer that was cut off

    [Fact]
    public async Task AnAnswerThatWasCutOff_EndsWithAWholeSentence_AndSaysThereIsMore()
    {
        var f = new Fakes();
        f.Model.WasCutOff = true;
        f.Model.Answer = "Paging is simple. It cuts memory up. When one is";
        var outcome = await f.Pipeline.AskAsync("explain paging");
        Assert.True(outcome!.WasCutOff);
        Assert.Equal("Paging is simple. It cuts memory up.", outcome.SpokenText);
        Assert.Equal("Paging is simple. It cuts memory up. " + CutOffAnswer.SpokenNote, string.Join(' ', Said(f)));
        // The AI is told what it said, not what the app added.
        Assert.Equal(outcome.SpokenText, f.Pipeline.History[0].AssistantText);
    }

    [Fact]
    public async Task NotesThatWereCutOff_AreShownAsFarAsTheyGo()
    {
        var f = new Fakes();
        f.Model.WasCutOff = true;
        f.Model.Answer = "Here you go. [NOTES]\n- one\n- tw";
        var outcome = await f.Pipeline.AskAsync("write down the key points");
        Assert.False(outcome!.WasCutOff);
        Assert.Equal(["Here you go."], Said(f));
    }

    // ---------------------------------------------------------------- the first sentence early

    [Fact]
    public async Task TheFirstSentence_IsSaidWhileTheRestArrives()
    {
        var f = new Fakes();
        f.Model.Beginning = Beginning;
        f.Model.Rest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Model.Answer = Whole;
        var asking = f.Pipeline.AskAsync("explain paging");
        await AskPipelineTests.WaitUntil(() => f.Events.Contains("say:" + Opening));
        Assert.Equal(BuddyStatus.Speaking, f.Overlay.Status);
        Assert.True(f.Pipeline.IsAnswerInProgress);
        f.Model.Rest.SetResult();
        var outcome = await asking;
        Assert.Equal([Opening, "A frame holds one page."], Said(f)); // each once
        Assert.Equal(Whole, outcome!.SpokenText);
        Assert.Equal(Whole, f.Pipeline.History[0].AssistantText);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task APlaceInTheOpening_IsPointedAtOnce()
    {
        var f = new Fakes();
        f.Model.Answer = "The title at the top says what this page is about. [POINT:100,50:title] The graph is below. [POINT:200,300:graph]";
        f.Model.Beginning = "The title at the top says what this page is about. [POINT:100,50:title] The gr";
        var outcome = await f.Pipeline.AskAsync("explain this page");
        Assert.Equal(2, outcome!.PointTargetCount);
        Assert.Equal(["point:title", "say:The title at the top says what this page is about.", "point:graph", "say:The graph is below."],
            f.Events.Where(e => e.StartsWith("point:", StringComparison.Ordinal) || e.StartsWith("say:", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("explain paging", true)]
    [InlineData("draw paging as a diagram", false)]
    [InlineData("write down what paging is", false)]
    public async Task OnlyAPlainAnswer_BeginsEarly(string question, bool isEarly)
    {
        var f = new Fakes();
        f.Model.Answer = Whole;
        await f.Pipeline.AskAsync(question);
        Assert.Equal(isEarly, f.Events.Contains("early voice"));
        Assert.Equal([Opening, "A frame holds one page."], Said(f));
    }

    [Fact]
    public async Task WithAMonitorLeftOut_NothingIsSaidEarly()
    {
        // The whole answer may be that it needs to see the other one.
        var f = TwoMonitors();
        f.Model.Answer = Whole;
        await f.Pipeline.AskAsync("explain this");
        Assert.DoesNotContain("early voice", f.Events);
    }

    [Fact]
    public async Task WhenTheRestNeverComes_TheReasonIsShown_NotSaid()
    {
        var f = new Fakes();
        f.Model.Beginning = Beginning;
        f.Model.Rest = new TaskCompletionSource();
        f.Model.Rest.SetException(new HttpRequestException("secret detail"));
        var shown = new List<string>();
        f.Pipeline.AnswerBrokeOff += shown.Add;
        string? reason = null;
        Assert.Null(await f.Pipeline.AskAsync("explain paging", failed: sentence => reason = sentence));
        Assert.Equal([Prompts.ErrorFallbackSentence], shown);
        Assert.Equal(Prompts.ErrorFallbackSentence, reason);
        Assert.Equal([Opening], Said(f));
        Assert.Empty(f.Pipeline.History);
        Assert.False(f.Pipeline.IsAnswerInProgress);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task Stop_EndsAnAnswerThatIsStillArriving()
    {
        var f = new Fakes();
        f.Model.Beginning = Beginning;
        f.Model.Rest = new TaskCompletionSource();
        var shown = new List<string>();
        f.Pipeline.AnswerBrokeOff += shown.Add;
        var asking = f.Pipeline.AskAsync("explain paging");
        await AskPipelineTests.WaitUntil(() => f.Events.Contains("say:" + Opening));
        f.Pipeline.Stop();
        Assert.Null(await asking.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal([Opening], Said(f));
        Assert.Empty(shown);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }
}
