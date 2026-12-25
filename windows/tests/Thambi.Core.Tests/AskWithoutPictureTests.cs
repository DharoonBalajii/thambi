using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Cloud;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Core.Sketch;

namespace Thambi.Core.Tests;

/// <summary>Questions that go without a picture: the student switched "Thambi can see my screen" off,
/// or today's pictures are used up.</summary>
public class AskWithoutPictureTests
{
    private const string ClosedLine = "say:I can't see your screen right now, so I'll answer from what you said.";
    private const string UsedUpLine = "say:Today's screenshots are used up, so I can't see your screen.";

    private static ScreenEyeControl Eye(string saved) => new(FakeEyeStorage.Saying(saved), new HandClock());

    /// <summary>The server's refusal, as the answer model reports it.</summary>
    private sealed class Refusal(bool isOnlyThePictures) : Exception("limit"), IRefusedQuestion, IUserFacingError
    {
        public bool IsOnlyThePictures { get; } = isOnlyThePictures;
        public string UserMessage => "That is all for today.";
    }

    private static List<string> Said(Fakes f) => f.Events.Where(e => e.StartsWith("say:", StringComparison.Ordinal)).ToList();

    private static ScreenCapture Screen(int number) =>
        new([0xFF, 0xD8, (byte)number], $"screen {number}", number == 1, new RectD((number - 1) * 2304, 0, 2304, 1440), 2, 1152, 720);

    [Fact]
    public async Task SwitchedOff_TheScreenIsNotLookedAt_AndTheQuestionIsStillAnswered()
    {
        using var eye = Eye("off");
        var f = new Fakes(eye);
        var outcome = await f.Pipeline.AskAsync("what is a semaphore");

        Assert.Equal(0, f.Capturer.Looks);
        var request = Assert.Single(f.Model.Requests);
        Assert.Empty(request.Images);
        Assert.Equal("what is a semaphore" + MissingPicture.EyeClosed.PromptNote(), request.UserPrompt);
        Assert.Equal("Hello.", outcome!.SpokenText);
        Assert.Equal(MissingPicture.EyeClosed, outcome.WentWithoutPicture);
        Assert.Equal([ClosedLine, "say:Hello."], Said(f));
        // What is remembered is what the student said and heard, without Thambi's notes.
        Assert.Equal([new ConversationTurn("what is a semaphore", "Hello.")], f.Pipeline.History);
    }

    [Fact]
    public async Task SwitchedOff_TheInstructionsStayTheSame()
    {
        // The AI service keeps them between questions: one changed letter would cost them again.
        using var open = Eye("on");
        using var closed = Eye("off");
        Fakes seeing = new(open), blind = new(closed);
        await seeing.Pipeline.AskAsync("mark the title");
        await blind.Pipeline.AskAsync("mark the title");
        Assert.Equal(seeing.Model.Requests[0].SystemPrompt, blind.Model.Requests[0].SystemPrompt);
        // Nothing can be marked in a picture that isn't there.
        Assert.NotNull(seeing.Model.Requests[0].ExtraInstructions);
        Assert.Null(blind.Model.Requests[0].ExtraInstructions);
    }

    [Fact]
    public async Task SwitchedOff_NothingIsPointedAtOrMarked()
    {
        using var eye = Eye("off");
        var f = new Fakes(eye);
        f.Model.Answer = "Open the File menu. [POINT:100,50:file] Then look at the title. [MARK:box:10,10,300,40:title] Done.";
        var outcome = await f.Pipeline.AskAsync("how do i save this");
        Assert.Equal("Open the File menu. Then look at the title. Done.", outcome!.SpokenText);
        Assert.Equal(0, outcome.PointTargetCount);
        Assert.Equal(0, outcome.MarkCount);
        Assert.Empty(f.Overlay.Points);
        Assert.Empty(f.Overlay.Marks);
    }

    [Fact]
    public async Task TheReason_IsSaidOnceForEachSwitchOff()
    {
        using var eye = Eye("off");
        var f = new Fakes(eye);
        await f.Pipeline.AskAsync("first");
        await f.Pipeline.AskAsync("second");
        Assert.Equal([ClosedLine, "say:Hello.", "say:Hello."], Said(f));
        // Not said again, but the AI is told with every question.
        Assert.EndsWith(MissingPicture.EyeClosed.PromptNote(), f.Model.Requests[1].UserPrompt);

        eye.StudentTurnedOn();
        await f.Pipeline.AskAsync("third");
        Assert.Single(f.Model.Requests[2].Images);
        Assert.Equal("third", f.Model.Requests[2].UserPrompt);

        f.Events.Clear();
        eye.StudentTurnedOff(forAnHour: true);
        await f.Pipeline.AskAsync("fourth");
        Assert.Equal([ClosedLine, "say:Hello."], Said(f));
    }

    [Fact]
    public async Task SwitchedOff_WhileThePicturesAreTaken_TheyStayHere()
    {
        using var eye = Eye("on");
        var f = new Fakes(eye);
        f.Capturer.Meanwhile = () => eye.StudentTurnedOff(forAnHour: false);
        await f.Pipeline.AskAsync("what is this");
        Assert.Equal(1, f.Capturer.Looks);
        Assert.Empty(Assert.Single(f.Model.Requests).Images);

        // The real capturer notices it by itself.
        eye.StudentTurnedOn();
        f.Capturer.Meanwhile = () => throw new ScreenEyeClosedException();
        await f.Pipeline.AskAsync("and this");
        Assert.Empty(f.Model.Requests[1].Images);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task SwitchedOff_WhileTheAnswerIsWritten_ItIsSpokenWithoutPointing()
    {
        using var eye = Eye("on");
        var f = new Fakes(eye);
        f.Model.Answer = "Open the File menu. [POINT:100,50:file] Then look at the title. [MARK:box:10,10,300,40:title] Done.";
        f.Model.Meanwhile = () => eye.StudentTurnedOff(forAnHour: false);
        var outcome = await f.Pipeline.AskAsync("how do i save this");
        Assert.Equal("Open the File menu. Then look at the title. Done.", outcome!.SpokenText);
        Assert.Null(outcome.WentWithoutPicture);   // it did have the picture
        Assert.DoesNotContain(ClosedLine, Said(f));
        Assert.Empty(f.Overlay.Points);
        Assert.Empty(f.Overlay.Marks);
    }

    private sealed class Board(StudentSketch sketch) : IStudentSketches
    {
        public IReadOnlyList<StudentSketch> Snapshot() => [sketch];
        public void ClearSoon() { }
        public void Drop() { }
    }

    private sealed class Stamper : ISketchStamper
    {
        public byte[]? Stamp(IReadOnlyList<StudentSketch> sketches, byte[] jpeg, RectD monitorBounds) => [0xAB];
    }

    private sealed class NoMaps : IBusynessMapBuilder
    {
        public ScreenBusynessMap? Build(ScreenCapture capture) => null;
    }

    [Theory]
    [InlineData("on", 0)]
    [InlineData("off", null)]
    public async Task WhatTheStudentDrew_GoesOnlyWithThePicture(string saved, int? picturesLeft)
    {
        using var eye = Eye(saved);
        var allowance = new DailyAllowance(new HandClock());
        allowance.Record(null, picturesLeft);
        var f = new Fakes();
        var board = new Board(new StudentSketch([new(100, 100), new(500, 100), new(900, 104)], f.Capturer.Captures[0].MonitorBounds));
        var pipeline = new AskPipeline(f.Capturer, new NoMaps(), f.Model, f.Speech, f.Overlay, f.Library, f.Memory, f.Dictionary, f.Settings, f.Notes,
            sketches: board, stamper: new Stamper(), eye: eye, allowance: allowance);
        await pipeline.AskAsync("what is this");
        var request = Assert.Single(f.Model.Requests);
        Assert.Empty(request.Images);
        Assert.DoesNotContain("the user drew", request.UserPrompt);
    }

    [Fact]
    public async Task AskedToSwitchItOff_TheAiOnlyTellsWhereTheSwitchIs()
    {
        using var eye = Eye("on");
        var f = new Fakes(eye);
        await f.Pipeline.AskAsync("stop looking at my screen");
        Assert.Equal("stop looking at my screen" + ScreenEye.SwitchPromptNote, f.Model.Requests[0].UserPrompt);
        await f.Pipeline.StudyChatAsync("turn off the screen eye", null);
        Assert.EndsWith(ScreenEye.SwitchPromptNote, f.Model.Requests[1].UserPrompt);
        // Words can't move it, whatever the answer says.
        f.Model.Answer = "Done, I switched it off. [EYE:off]";
        await f.Pipeline.AskAsync("close your eyes");
        Assert.Equal(EyeState.On, eye.State);
    }

    [Fact]
    public async Task PicturesUsedUp_TheQuestionGoesWithoutThem_AndSaysSoEachTime()
    {
        var allowance = new DailyAllowance(new HandClock());
        allowance.Record(30, 0);
        var f = new Fakes(allowance: allowance);
        f.Model.Answer = "It is a menu. [POINT:100,50:file]";
        var outcome = await f.Pipeline.AskAsync("what is this");
        await f.Pipeline.AskAsync("and this");
        Assert.All(f.Model.Requests, request => Assert.Empty(request.Images));
        Assert.Equal(0, f.Capturer.Looks);
        Assert.Equal("what is this" + ThambiCloud.WithoutScreenPromptNote, f.Model.Requests[0].UserPrompt);
        Assert.Equal(MissingPicture.UsedUp, outcome!.WentWithoutPicture);
        Assert.Equal([UsedUpLine, "say:It is a menu.", UsedUpLine, "say:It is a menu."], Said(f));
        Assert.Empty(f.Overlay.Points);
    }

    [Fact]
    public async Task NearTheEndOfTheDay_AsManyPicturesGoAsAreLeft()
    {
        var allowance = new DailyAllowance(new HandClock());
        allowance.Record(30, 1);
        var f = new Fakes(allowance: allowance);
        f.Capturer.Captures = [Screen(1), Screen(2)];
        var outcome = await f.Pipeline.AskAsync("compare both screens");
        // The monitor with the pointer comes first, and is the only one the AI hears of.
        Assert.Equal(f.Capturer.Captures[0].MonitorBounds, Assert.Single(f.Capturer.Asked));
        Assert.StartsWith("user's screen (cursor is here)", Assert.Single(f.Model.Requests[0].Images).Label);
        // It can't ask for the other one: there is no picture left for that.
        Assert.Equal("compare both screens", f.Model.Requests[0].UserPrompt);
        Assert.Null(outcome!.WentWithoutPicture);
        Assert.Equal(["say:Hello."], Said(f));
    }

    [Fact]
    public async Task RefusedOnlyForThePictures_IsAskedAgainWithoutThem()
    {
        var f = new Fakes();
        f.Model.PictureFailure = new Refusal(isOnlyThePictures: true);
        var outcome = await f.Pipeline.AskAsync("what is this");
        Assert.Equal(2, f.Model.Requests.Count);
        Assert.Single(f.Model.Requests[0].Images);
        Assert.Empty(f.Model.Requests[1].Images);
        Assert.Equal("what is this" + ThambiCloud.WithoutScreenPromptNote, f.Model.Requests[1].UserPrompt);
        Assert.Equal(MissingPicture.UsedUp, outcome!.WentWithoutPicture);
        Assert.Equal([UsedUpLine, "say:Hello."], Said(f));
    }

    [Fact]
    public async Task RefusedForTheQuestions_IsNotAskedAgain()
    {
        var f = new Fakes();
        f.Model.PictureFailure = new Refusal(isOnlyThePictures: false);
        Assert.Null(await f.Pipeline.AskAsync("what is this"));
        Assert.Single(f.Model.Requests);
        Assert.Equal(["say:That is all for today."], Said(f));
    }
}
