using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Cloud;
using Thambi.Core.Drawing;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Core.Routing;
using Thambi.Core.Speech;
using Thambi.Core.Tags;

namespace Thambi.Core.Tests;

/// <summary>Fakes for every seam of the ask flow. Records what the overlay saw, in order.</summary>
internal sealed class Fakes
{
    public readonly List<string> Events = [];
    public readonly FakeCapturer Capturer = new();
    public readonly FakeModel Model = new();
    public readonly FakeSpeech Speech;
    public readonly FakeOverlay Overlay;
    public readonly FakeLibrary Library = new();
    public readonly MemoryStore Memory = new();
    public readonly MemoryStore Dictionary = new();
    public readonly FakeSettings Settings = new();
    public readonly FakeNotes Notes = new();
    public readonly AskPipeline Pipeline;

    public Fakes(IScreenEye? eye = null, DailyAllowance? allowance = null, IAnswerModel? typedModel = null, ITextLineFinder? textLines = null, TimeProvider? clock = null)
    {
        Speech = new FakeSpeech(Events);
        Overlay = new FakeOverlay(Events);
        Pipeline = new AskPipeline(Capturer, new NoMaps(), Model, Speech, Overlay, Library, Memory, Dictionary, Settings, Notes,
            drawings: Drawings, eye: eye, allowance: allowance, typedModel: typedModel, textLines: textLines, clock: clock);
        Drawings.Changed += isNew => Events.Add(isNew ? "draw" : $"part:{Drawings.PartsShown?.ToString() ?? "all"}");
    }

    public readonly DrawingBoard Drawings = new();

    internal sealed class FakeCapturer : IScreenCapturer
    {
        public IReadOnlyList<ScreenCapture> Captures { get; set; } =
            [new ScreenCapture([0xFF, 0xD8], "user's screen (cursor is here)", true, new RectD(0, 0, 2304, 1440), 2, 1152, 720)];
        /// <summary>How often somebody asked to see the screen.</summary>
        public int Looks { get; private set; }
        /// <summary>How often pictures were given back.</summary>
        public int Taken { get; private set; }
        /// <summary>Cancelled once nobody wants the last pictures any more.</summary>
        public CancellationToken LastToken { get; private set; }
        /// <summary>What happens on the PC while the pictures are being taken.</summary>
        public Action? Meanwhile { get; set; }
        /// <summary>The monitors somebody asked for, the last time.</summary>
        public IReadOnlyList<RectD> Asked { get; private set; } = [];

        public ScreenPlaces Places() => new(Captures.Select(capture => capture.MonitorBounds).ToArray(),
            Captures.Select((capture, i) => capture.IsCursorScreen ? i : (int?)null).FirstOrDefault(i => i is not null));

        public Task<IReadOnlyList<ScreenCapture>> CaptureAllAsync(int maxDimension, CancellationToken cancellationToken) =>
            CaptureAsync(Captures.Select(capture => capture.MonitorBounds).ToArray(), maxDimension, cancellationToken);

        public Task<IReadOnlyList<ScreenCapture>> CaptureAsync(IReadOnlyList<RectD> monitors, int maxDimension, CancellationToken cancellationToken)
        {
            Looks++;
            Asked = monitors;
            LastToken = cancellationToken;
            Meanwhile?.Invoke();
            var pictures = monitors.Select(monitor => Captures.First(capture => capture.MonitorBounds == monitor)).ToArray();
            Taken++;
            return Task.FromResult<IReadOnlyList<ScreenCapture>>(pictures);
        }
    }

    private sealed class NoMaps : IBusynessMapBuilder
    {
        public ScreenBusynessMap? Build(ScreenCapture capture) => throw new InvalidOperationException("maps may fail; pointing must not");
    }

    internal sealed class FakeModel : IAnswerModel
    {
        public string Answer { get; set; } = "Hello.";
        /// <summary>What is answered before <see cref="Answer"/>, one for each question.</summary>
        public readonly Queue<string> AnswersFirst = new();
        /// <summary>This much of the answer arrives, and the rest only once <see cref="Rest"/> is done.</summary>
        public string? Beginning { get; set; }
        public TaskCompletionSource? Rest { get; set; }
        public bool WasCutOff { get; set; }
        public Exception? Failure { get; set; }
        /// <summary>Thrown only for a question that comes with a picture.</summary>
        public Exception? PictureFailure { get; set; }
        /// <summary>What happens on the PC while the answer is being written.</summary>
        public Action? Meanwhile { get; set; }
        public TaskCompletionSource? Gate { get; set; }
        public readonly List<AnswerRequest> Requests = [];
        public async Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Gate is not null) await Gate.Task.WaitAsync(cancellationToken);
            Meanwhile?.Invoke();
            if (Failure is not null) throw Failure;
            if (PictureFailure is not null && request.Images.Count > 0) throw PictureFailure;
            if (Beginning is not null) onTextChunk?.Invoke(Beginning);
            if (Rest is not null) await Rest.Task.WaitAsync(cancellationToken);
            var answer = AnswersFirst.TryDequeue(out var next) ? next : Answer;
            onTextChunk?.Invoke(answer);
            return new AnswerResult(answer, new TokenUsage(10, 0, 0, 5)) { WasCutOff = WasCutOff };
        }
    }

    internal sealed class FakeSpeech(List<string> events) : ISpeechOutput
    {
        public readonly List<IReadOnlyList<SpeechChunk>> Spoken = [];
        public TaskCompletionSource? Gate { get; set; }
        public event Action<string?>? CaptionChanged;
        public async Task SpeakAsync(IReadOnlyList<SpeechChunk> chunks, CancellationToken cancellationToken)
        {
            Spoken.Add(chunks);
            foreach (var chunk in chunks)
            {
                chunk.OnStartedSpeaking?.Invoke();
                events.Add("say:" + chunk.Text);
                CaptionChanged?.Invoke(chunk.DisplayText);
                if (Gate is not null) await Gate.Task.WaitAsync(cancellationToken);
            }
        }
        /// <summary>Says each chunk as it comes, like the real voice.</summary>
        public async Task SpeakAsItComesAsync(IAsyncEnumerable<SpeechChunk> chunks, CancellationToken cancellationToken)
        {
            events.Add("early voice");
            await foreach (var chunk in chunks.WithCancellation(cancellationToken)) await SpeakAsync([chunk], cancellationToken);
        }

        public void Stop() => events.Add("speech-stop");
        public void WarmUp() => events.Add("warm");
    }

    internal sealed class FakeOverlay(List<string> events) : IOverlayPresenter
    {
        public BuddyStatus Status { get; private set; }
        public readonly List<ResolvedPointTarget> Points = [];
        public readonly List<ScreenMark> Marks = [];
        public void SetStatus(BuddyStatus status) { Status = status; events.Add("status:" + status); }
        public void SetListeningLevel(double level) { }
        /// <summary>The monitor of each of <see cref="Points"/>.</summary>
        public readonly List<RectD> PointedOn = [];
        public void PointAt(ResolvedPointTarget target, ScreenCapture capture)
        {
            Points.Add(target);
            PointedOn.Add(capture.MonitorBounds);
            events.Add("point:" + target.Label);
        }
        public void ReturnToCursor() => events.Add("return");

        public bool IsShowingMarks { get; set; }
        public MarkPage? Page { get; set; }
        /// <summary>What the overlay says about the marks of earlier answers.</summary>
        public string? KeptMarksNote { get; set; }
        /// <summary>What happens when the overlay is asked about them.</summary>
        public Action? Meanwhile { get; set; }
        public MarkPage? PageInFront() => Page;
        public Task<string?> MarksForQuestionAsync(IReadOnlyList<ScreenCapture> captures, IReadOnlyList<ScreenBusynessMap?> maps, MarkPage? page, bool looksAgain = false)
        {
            events.Add($"question:{captures.Count},{maps.Count}{(page is null ? "" : ",page")}{(looksAgain ? ",again" : "")}");
            Meanwhile?.Invoke();
            return Task.FromResult(KeptMarksNote);
        }
        public void ExpectMarks(int count) => events.Add($"expect:{count}");
        public void ShowMark(ScreenMark mark, ScreenBusynessMap? layoutMap, bool withBuddy)
        {
            Marks.Add(mark);
            events.Add((withBuddy ? "mark:" : "mark-alone:") + mark.Label);
        }
        public void AnswerEnded() => events.Add("marks-ended");
        public void AnswerStopped() => events.Add("marks-stopped");
        public void AnswerInterrupted() => events.Add("marks-interrupted");
        public void ClearMarks() { IsShowingMarks = false; events.Add("clear-marks"); }
    }

    internal sealed class FakeLibrary : IStudyLibrarySearch
    {
        public bool IsEmpty { get; set; } = true;
        public IReadOnlyList<StudySource> Sources { get; set; } = [];
        public bool IsRelevant { get; set; }
        public string? LastSearch { get; private set; }
        public bool DroppedWeakOnes { get; private set; }
        public Task<(IReadOnlyList<StudySource> Sources, bool IsRelevant)> FindSourcesAsync(string question, string? subject, int limit, CancellationToken cancellationToken, bool dropsWeakOnes = false)
        {
            LastSearch = question;
            DroppedWeakOnes = dropsWeakOnes;
            return Task.FromResult((Sources, IsRelevant));
        }
        public string? SubjectMemoryFor(string? scope, IReadOnlyList<StudySource> sources) => null;
    }

    internal sealed class MemoryStore : ITextFileStore
    {
        public string Contents { get; set; } = "";
        public int Saves { get; private set; }
        public string Load() => Contents;
        public void Save(string contents) { Contents = contents; Saves++; }
    }

    internal sealed class FakeSettings : IAskSettings
    {
        public StudyMode StudyMode { get; set; } = StudyMode.Write;
        public string SelectedModel { get; set; } = ModelRouter.AutoModeIdentifier;
        public PushToTalkShortcutOption Shortcut => PushToTalkShortcut.Default;
        public MarkOptions MarkOptions { get; set; } = MarkOptions.Usual;
    }

    internal sealed class FakeNotes : INotesPresenter
    {
        public readonly List<string> Shown = [];
        public void ShowNotes(string markdown) => Shown.Add(markdown);
    }
}

public class AskPipelineTests
{
    [Fact]
    public async Task Points_AndMarks_FireWhenTheVoiceReachesTheirSentence()
    {
        var f = new Fakes();
        f.Model.Answer = "Open the File menu. [POINT:100,50:file] Then look at the title. [MARK:box:10,10,300,40:title] Done.";
        var outcome = await f.Pipeline.AskAsync("how do i save this");

        Assert.NotNull(outcome);
        Assert.Equal("Open the File menu. Then look at the title. Done.", outcome.SpokenText);
        Assert.Equal(1, outcome.PointTargetCount);
        Assert.Equal(1, outcome.MarkCount);
        var order = f.Events.Where(e => e.StartsWith("point") || e.StartsWith("mark") || e.StartsWith("say")).ToList();
        Assert.Equal("point:file", order[0]);
        Assert.StartsWith("say:Open the File menu", order[1]);
        Assert.Equal("mark:title", order[2]);
        Assert.StartsWith("say:Done", order[^1]);
        // 2x monitor: screenshot pixels are halved into logical units.
        Assert.Equal(new PointD(100, 50), f.Overlay.Points[0].LocalPoint);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
        Assert.Equal("return", f.Events[^1]);
    }

    [Fact]
    public async Task AMarkAfterTheLastWords_IsShownWithThem()
    {
        var f = new Fakes();
        f.Model.Answer = "one sentence. [POINT:1,2:a] [MARK:box:1,2,30,40:b]";
        var outcome = await f.Pipeline.AskAsync("where is it");
        Assert.Equal(1, outcome!.MarkCount);
        Assert.Single(f.Overlay.Marks);
        // The buddy points, so the mark draws itself.
        Assert.Equal(["point:a", "mark-alone:b", "say:one sentence."],
            f.Events.Where(e => e.StartsWith("point:") || e.StartsWith("mark:") || e.StartsWith("mark-alone:") || e.StartsWith("say:")));
    }

    [Fact]
    public async Task Request_CarriesScreensLabelsHistoryAndRouting()
    {
        var f = new Fakes();
        await f.Pipeline.AskAsync("what is this");
        f.Model.Answer = string.Concat(Enumerable.Repeat("long answer ", 100));
        await f.Pipeline.AskAsync("solve this step by step");

        var first = f.Model.Requests[0];
        Assert.Equal(ModelRouter.HaikuModelId, first.Model);
        Assert.Equal("user's screen (cursor is here) (image dimensions: 1152x720 pixels)", first.Images[0].Label);
        Assert.Empty(first.History);
        var second = f.Model.Requests[1];
        Assert.Equal(ModelRouter.HaikuModelId, second.Model);   // the server chooses; the app always sends the placeholder
        Assert.Equal([new ConversationTurn("what is this", "Hello.")], second.History);
        // A long answer is remembered whole, and goes along with its beginning.
        Assert.Equal(f.Model.Answer.Trim(), f.Pipeline.History[^1].AssistantText);
        await f.Pipeline.AskAsync("and why");
        Assert.EndsWith("(shortened)", f.Model.Requests[2].History[^1].AssistantText);
        // "Do it for me" is not shipped, so the prompt doesn't mention it.
        Assert.DoesNotContain("do it for me", first.SystemPrompt + first.PersonalInstructions, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task History_IsCapped()
    {
        var f = new Fakes();
        for (var i = 0; i < HistoryWindow.Most + 3; i++) await f.Pipeline.AskAsync($"question {i}");
        // Four go at once, so the start of the conversation stays the same for the next questions.
        Assert.Equal(9, f.Pipeline.History.Count);
        Assert.Equal("question 4", f.Pipeline.History[0].UserText);
    }

    [Fact]
    public async Task Memory_ChangesOnlyWhenTheUserAsked()
    {
        var f = new Fakes();
        f.Model.Answer = "Sure. [REMEMBER: likes short answers]";
        var notAsked = await f.Pipeline.AskAsync("what is paging");
        Assert.False(notAsked!.MemoryChanged);
        Assert.Equal(0, f.Memory.Saves);
        Assert.Equal("Sure.", notAsked.SpokenText);

        var asked = await f.Pipeline.AskAsync("remember that i like short answers");
        Assert.True(asked!.MemoryChanged);
        Assert.Contains("likes short answers", f.Memory.Contents);
    }

    [Fact]
    public async Task Dictionary_LearnsTermsButCorrectionsNeedTheUsersWords()
    {
        var f = new Fakes();
        f.Model.Answer = "Got it. [LEARN: care boss -> Kerberos] [LEARN: IPsec]";
        var outcome = await f.Pipeline.AskAsync("what is ipsec");
        Assert.True(outcome!.DictionaryChanged);
        Assert.Contains("IPsec", f.Dictionary.Contents);
        Assert.Empty(Thambi.Core.Memory.DictionaryRules.Parse(f.Dictionary.Contents).Corrections); // "what is ipsec" did not teach
    }

    [Theory]
    [InlineData("write down the key points", StudyMode.Write, true)]
    [InlineData("what are the key points", StudyMode.Write, false)]
    [InlineData("write down the key points", StudyMode.Read, false)]
    [InlineData("write down the key points", StudyMode.Restricted, false)]
    public async Task Notes_ShowOnlyWhenAskedAndAllowed(string question, StudyMode mode, bool shown)
    {
        var f = new Fakes();
        f.Settings.StudyMode = mode;
        f.Model.Answer = "Here you go. [NOTES]\n- point one\n- point two\n[/NOTES]";
        var outcome = await f.Pipeline.AskAsync(question);
        Assert.Equal("Here you go.", outcome!.SpokenText); // notes are never spoken
        Assert.Equal(shown, f.Notes.Shown.Count == 1);
        Assert.Equal(shown, outcome.Notes is not null);
    }

    [Fact]
    public async Task Library_IsUsedWhenRelevantOrRestricted()
    {
        var f = new Fakes();
        f.Library.IsEmpty = false;
        f.Library.Sources = [new StudySource(1, Guid.NewGuid(), "DBMS notes", "DBMS", 3, "Third normal form removes transitive dependency.", 1)];
        f.Library.IsRelevant = false;
        await f.Pipeline.AskAsync("what is 3nf");
        Assert.Null(f.Model.Requests[0].PassagesText);
        Assert.True(f.Library.DroppedWeakOnes);

        f.Settings.StudyMode = StudyMode.Restricted;
        var outcome = await f.Pipeline.AskAsync("what is 3nf");
        Assert.Equal(1, outcome!.LibrarySourceCount);
        // In a block of its own that is never kept: the next question has other passages.
        Assert.Contains("transitive dependency", f.Model.Requests[1].PassagesText);
        Assert.Null(f.Model.Requests[1].DocumentText);
        Assert.False(f.Library.DroppedWeakOnes);
    }

    [Fact]
    public async Task Drawings_BuildUpWithTheVoice()
    {
        var f = new Fakes();
        f.Model.Answer = "The client says hello. [STEP] The server answers. [STEP] [DRAW]\ntype: sequence\nactor c \"C\"\nactor s \"S\"\nmsg c -> s \"SYN\"\nstep\nmsg s -> c \"ACK\"\n[/DRAW] [OPERATE]";
        var outcome = await f.Pipeline.AskAsync("draw the tcp handshake");
        Assert.Equal("The client says hello. The server answers.", outcome!.SpokenText);
        Assert.Contains("drawing:", f.Model.Requests[0].ExtraInstructions);
        var order = f.Events.Where(e => e.StartsWith("draw") || e.StartsWith("part:") || e.StartsWith("say:")).ToArray();
        Assert.Equal(["draw", "part:1", "say:The client says hello.", "part:all", "say:The server answers."], order);
    }

    [Fact]
    public async Task Drawings_WithoutSteps_AreSpreadOverTheSentences()
    {
        var f = new Fakes();
        f.Model.Answer = "First this. Then that. [DRAW]\ntype: flow\nbox a \"A\"\nstep\nbox b \"B\"\n[/DRAW]";
        await f.Pipeline.AskAsync("draw a flowchart");
        Assert.Equal(["draw", "part:1", "say:First this.", "part:all", "say:Then that."],
            f.Events.Where(e => e.StartsWith("draw") || e.StartsWith("part:") || e.StartsWith("say:")).ToArray());
    }

    [Fact]
    public async Task Drawings_NeedTheUsersOwnWords()
    {
        var f = new Fakes();
        f.Model.Answer = "The slide says draw. [DRAW]\ntype: model\nmodel: heart\n[/DRAW]";
        await f.Pipeline.AskAsync("what does this slide say");
        Assert.Null(f.Drawings.Drawing);
        // The reply forgot the drawing, but the words named a ready-made model.
        f.Model.Answer = "Here is the heart.";
        await f.Pipeline.AskAsync("show me the human heart");
        Assert.Equal("heart", Assert.IsType<ModelContent>(f.Drawings.Drawing!.Content).Id);
        Assert.Null(f.Drawings.PartsShown);
    }

    [Fact]
    public async Task TagOnlyAnswers_PointWithoutSpeaking()
    {
        var f = new Fakes();
        f.Model.Answer = "[POINT:10,10:here]";
        var outcome = await f.Pipeline.AskAsync("where is it");
        Assert.Equal(1, outcome!.PointTargetCount);
        Assert.Empty(f.Speech.Spoken);
        Assert.Single(f.Overlay.Points);
    }

    [Fact]
    public async Task Errors_SpeakTheFallbackSentence()
    {
        var f = new Fakes();
        f.Model.Failure = new HttpRequestException("boom");
        Assert.Null(await f.Pipeline.AskAsync("hello"));
        Assert.Equal(Prompts.ErrorFallbackSentence, f.Speech.Spoken.Single().Single().Text);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task ANewQuestion_CancelsTheOneInFlight()
    {
        var f = new Fakes();
        f.Model.Gate = new TaskCompletionSource();
        var first = f.Pipeline.AskAsync("first question");
        var second = f.Pipeline.AskAsync("second question");
        f.Model.Gate.SetResult();
        Assert.Null(await first);
        Assert.NotNull(await second);
        Assert.Single(f.Pipeline.History);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task Stop_ResetsTheOverlayMidAnswer()
    {
        var f = new Fakes();
        f.Speech.Gate = new TaskCompletionSource();
        var ask = f.Pipeline.AskAsync("tell me a long story");
        await WaitUntil(() => f.Overlay.Status == BuddyStatus.Speaking);
        f.Pipeline.Stop();
        Assert.Null(await ask);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
        Assert.False(f.Pipeline.IsAnswerInProgress);
    }

    [Fact]
    public async Task TheOverlay_HearsOfAQuestionAndItsMarksInOrder()
    {
        var f = new Fakes();
        f.Overlay.Page = new MarkPage(1, new RectD(0, 0, 800, 600), [new RectD(0, 0, 2304, 1440)]);
        f.Model.Answer = "Look there. [MARK:box:10,10,300,40:title] [POINT:300,200:file] And here. [MARK:circle:100,100,40:spot] Done.";
        await f.Pipeline.AskAsync("mark the spot");
        var heard = f.Events.Where(e => e.StartsWith("question") || e.StartsWith("expect") || e.StartsWith("mark") || e.StartsWith("point")).ToList();
        // The buddy points at the file, so the box beside it draws itself.
        Assert.Equal(["marks-interrupted", "question:1,0,page", "expect:2", "point:file", "mark-alone:title", "mark:spot", "marks-ended"], heard);
        // How long marks stay is decided by the overlay. The next question does not wipe them.
        Assert.DoesNotContain("clear-marks", f.Events);
    }

    [Fact]
    public async Task KeptMarks_AreLookedAtAndNamedInTheQuestion()
    {
        var f = new Fakes { Settings = { MarkOptions = new MarkOptions { PrefersMarks = true } } };
        f.Overlay.IsShowingMarks = true;
        f.Overlay.KeptMarksNote = " (kept)";
        await f.Pipeline.AskAsync("what about number 2");
        // With marks on the screen the page under them is compared, so the map of the picture is needed first.
        Assert.Contains("question:1,1", f.Events);
        Assert.Equal("what about number 2 (kept)" + TimedTags.PreferMarksNote, f.Model.Requests[0].UserPrompt);
    }

    [Fact]
    public async Task StoppedWhileTheQuestionIsPrepared_NoMarkComesLater()
    {
        var f = new Fakes();
        f.Model.Answer = "Here. [MARK:circle:100,100,40:spot]";
        f.Overlay.Meanwhile = f.Pipeline.Stop;
        Assert.Null(await f.Pipeline.AskAsync("mark the spot"));
        Assert.Empty(f.Overlay.Marks);
        Assert.Equal("marks-stopped", f.Events.Last(e => e.StartsWith("marks") || e.StartsWith("question")));
        Assert.Empty(f.Model.Requests);
    }

    private sealed class Lines(Func<Task<IReadOnlyList<RectD>>> find) : ITextLineFinder
    {
        public int Reads { get; private set; }
        public Task<IReadOnlyList<RectD>> FindAsync(ScreenCapture capture, CancellationToken cancellationToken)
        {
            Reads++;
            return find();
        }
    }

    [Fact]
    public async Task Marks_FitTheLineOfTextThatIsThere()
    {
        // One line, a little beside the box the AI gave.
        var lines = new Lines(() => Task.FromResult<IReadOnlyList<RectD>>([new RectD(14, 16, 280, 24)]));
        var f = new Fakes(textLines: lines);
        f.Model.Answer = "Look at the title. [MARK:box:10,10,300,40:title] Done.";
        await f.Pipeline.AskAsync("where is the title");
        Assert.Equal(1, lines.Reads);
        Assert.Equal(new RectD(11, 13, 286, 30), Assert.Single(f.Overlay.Marks).LocalRect);
    }

    [Fact]
    public async Task Lines_ThatComeTooLateOrNotAtAll_ChangeNothing()
    {
        foreach (var find in new Func<Task<IReadOnlyList<RectD>>>[] { () => new TaskCompletionSource<IReadOnlyList<RectD>>().Task, () => throw new InvalidOperationException("unreadable") })
        {
            var f = new Fakes(textLines: new Lines(find));
            f.Model.Answer = "Look at the title. [MARK:box:10,10,300,40:title] Done.";
            await f.Pipeline.AskAsync("where is the title");
            Assert.False(Assert.Single(f.Overlay.Marks).FitsExactly);
        }
    }

    [Fact]
    public async Task Lines_AreOnlyReadForMarksThatCanFitThem()
    {
        var lines = new Lines(() => Task.FromResult<IReadOnlyList<RectD>>([]));
        var f = new Fakes(textLines: lines);
        f.Model.Answer = "Here. [MARK:circle:100,100,40:spot]";
        await f.Pipeline.AskAsync("where is it");
        Assert.Equal(0, lines.Reads);
        Assert.Single(f.Overlay.Marks);
    }

    [Fact]
    public async Task PreferringMarks_IsSaidWithTheQuestion_NotInTheCachedInstructions()
    {
        var f = new Fakes();
        await f.Pipeline.AskAsync("explain this slide");
        f.Settings.MarkOptions = new MarkOptions { PrefersMarks = true };
        await f.Pipeline.AskAsync("explain this slide");
        Assert.Equal("explain this slide", f.Model.Requests[0].UserPrompt);
        Assert.Equal("explain this slide" + TimedTags.PreferMarksNote, f.Model.Requests[1].UserPrompt);
        Assert.Equal(f.Model.Requests[0].SystemPrompt, f.Model.Requests[1].SystemPrompt);
    }

    [Fact]
    public async Task DrawingAroundSomethingOnTheScreen_IsAMark_NotADrawing()
    {
        var f = new Fakes();
        await f.Pipeline.AskAsync("draw a circle around the mistake");
        Assert.Equal(TimedTags.MarkRequestSection, f.Model.Requests[0].ExtraInstructions);
    }

    [Fact]
    public async Task StudyChat_KeepsOnlyRealCitations()
    {
        var f = new Fakes();
        f.Library.Sources = [new StudySource(1, Guid.NewGuid(), "DBMS notes", "DBMS", 3, "3NF text", 1)];
        f.Model.Answer = "3NF removes transitive dependency [1] [4].";
        var outcome = await f.Pipeline.StudyChatAsync("what is 3nf", null);
        Assert.Equal([1], outcome.CitedNumbers);
        Assert.DoesNotContain("[4]", outcome.AnswerMarkdown);
        Assert.Null(f.Model.Requests[0].Images.FirstOrDefault());
    }

    [Fact]
    public async Task TypedQuestions_GoToTheModelThatCountsThem()
    {
        var typed = new Fakes.FakeModel();
        var f = new Fakes(typedModel: typed);
        await f.Pipeline.StudyChatAsync("what is 3nf", null);
        Assert.Single(typed.Requests);
        Assert.Empty(f.Model.Requests);
    }

    internal static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), "condition not reached in 2 s");
    }
}

public class PushToTalkSessionTests
{
    private sealed class FakeMicrophone : IMicrophone
    {
        public event Action<byte[]>? AudioAvailable;
        public event Action<double>? LevelChanged;
        public bool IsRunning { get; private set; }
        public void Start() => IsRunning = true;
        public void Stop() => IsRunning = false;
        public void Emit(byte[] pcm) { AudioAvailable?.Invoke(pcm); LevelChanged?.Invoke(0.5); }
    }

    private sealed class FakeTranscriber : ITranscriber
    {
        public string Transcript { get; set; } = "the care boss protocol";
        public IReadOnlyList<string>? Keyterms { get; private set; }
        public FakeSession? Session { get; private set; }
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
        {
            Keyterms = keyterms;
            Session = new FakeSession(Transcript);
            return Task.FromResult<ITranscriptionSession>(Session);
        }
    }

    private sealed class FakeSession(string transcript) : ITranscriptionSession
    {
        public readonly List<byte> Audio = [];
        public bool Disposed { get; private set; }
        public void SendAudio(byte[] pcm) => Audio.AddRange(pcm);
        public Task<string> FinishAsync(CancellationToken cancellationToken) => Task.FromResult(transcript);
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    private static (Fakes F, FakeMicrophone Mic, FakeTranscriber Stt, PushToTalkSession Session) Make()
    {
        var f = new Fakes();
        f.Dictionary.Contents = "Kerberos\ncare boss -> Kerberos\n";
        var mic = new FakeMicrophone();
        var stt = new FakeTranscriber();
        return (f, mic, stt, new PushToTalkSession(mic, stt, f.Pipeline, f.Speech, f.Overlay, f.Dictionary));
    }

    [Fact]
    public async Task HoldThenRelease_AsksTheCorrectedTranscript()
    {
        var (f, mic, stt, session) = Make();
        string? heard = null;
        session.TranscriptReady += t => heard = t;

        await session.Handle(ShortcutSignal.Pressed);
        Assert.True(mic.IsRunning);
        Assert.Equal(BuddyStatus.Listening, f.Overlay.Status);
        Assert.Equal(["Kerberos"], stt.Keyterms);
        mic.Emit([1, 2, 3]);
        await session.Handle(ShortcutSignal.Released);

        Assert.False(mic.IsRunning);
        Assert.Equal([1, 2, 3], stt.Session!.Audio);
        Assert.True(stt.Session.Disposed);
        Assert.Equal("the Kerberos protocol", heard);
        Assert.Equal("the Kerberos protocol", f.Model.Requests.Single().UserPrompt);
    }

    [Fact]
    public async Task WhatIsAnsweredOnThisPc_IsNotAsked()
    {
        var (f, _, stt, _) = Make();
        var heard = new List<string>();
        var session = new PushToTalkSession(new FakeMicrophone(), stt, f.Pipeline, f.Speech, f.Overlay, f.Dictionary, answerHere: words =>
        {
            heard.Add(words);
            return Task.FromResult(words == "stop");
        });
        foreach (var said in new[] { "stop", "stop words" })
        {
            stt.Transcript = said;
            await session.Handle(ShortcutSignal.Pressed);
            await session.Handle(ShortcutSignal.Released);
        }
        Assert.Equal(["stop", "stop words"], heard);
        Assert.Equal("stop words", f.Model.Requests.Single().UserPrompt);
        Assert.Equal(1, f.Capturer.Looks);
    }

    private sealed class DeafTranscriber(Exception error) : ITranscriber
    {
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken) => Task.FromException<ITranscriptionSession>(error);
    }

    private sealed class SaidError(string message) : Exception(message), IUserFacingError
    {
        public string UserMessage => Message;
    }

    [Fact]
    public async Task WhenNothingCanListen_TheStudentIsToldWhy()
    {
        var said = new List<string>();
        foreach (var error in new Exception[] { new SaidError("Type your question instead."), new InvalidOperationException("for the log only") })
        {
            var f = new Fakes();
            var session = new PushToTalkSession(new FakeMicrophone(), new DeafTranscriber(error), f.Pipeline, f.Speech, f.Overlay, f.Dictionary);
            session.CannotListen += said.Add;
            await session.Handle(ShortcutSignal.Pressed);
            await session.Handle(ShortcutSignal.Released);
            Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
            Assert.Empty(f.Model.Requests);
        }
        Assert.Equal(["Type your question instead."], said);
    }

    private sealed class SlowFinishTranscriber : ITranscriber
    {
        public readonly List<SlowSession> Sessions = [];
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
        {
            var session = new SlowSession(Sessions.Count == 0 ? "first question" : "second question");
            Sessions.Add(session);
            return Task.FromResult<ITranscriptionSession>(session);
        }
    }

    private sealed class SlowSession(string transcript) : ITranscriptionSession
    {
        public readonly List<byte> Audio = [];
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void SendAudio(byte[] pcm) => Audio.AddRange(pcm);
        public async Task<string> FinishAsync(CancellationToken cancellationToken) { await Release.Task; return transcript; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task PressingAgainQuickly_KeepsTheNewQuestionWholeAndDropsTheOld()
    {
        var f = new Fakes();
        var mic = new FakeMicrophone();
        var stt = new SlowFinishTranscriber();
        var session = new PushToTalkSession(mic, stt, f.Pipeline, f.Speech, f.Overlay, f.Dictionary);

        await session.Handle(ShortcutSignal.Pressed);
        mic.Emit([1]);
        var firstFinish = session.Handle(ShortcutSignal.Released); // still waiting for its last words
        await session.Handle(ShortcutSignal.Pressed);
        mic.Emit([2]);
        stt.Sessions[0].Release.SetResult(); // the old finish completes mid-recording
        await firstFinish;
        mic.Emit([3]);

        Assert.Equal([1], stt.Sessions[0].Audio);
        Assert.Equal([2, 3], stt.Sessions[1].Audio); // nothing reset or stolen by the old finish
        Assert.Empty(f.Model.Requests);              // the old question doesn't answer over the new one
        Assert.Equal(BuddyStatus.Listening, f.Overlay.Status);

        stt.Sessions[1].Release.SetResult();
        await session.Handle(ShortcutSignal.Released);
        Assert.Equal("second question", f.Model.Requests.Single().UserPrompt);
    }

    [Fact]
    public async Task AudioBeforeTheSocketOpens_IsNotLost()
    {
        var (_, mic, stt, session) = Make();
        mic.Emit([9]); // before the press: dropped by the reset on press
        var press = session.Handle(ShortcutSignal.Pressed);
        await press;
        mic.Emit([7]);
        await session.Handle(ShortcutSignal.Released);
        Assert.Equal([7], stt.Session!.Audio);
    }

    [Fact]
    public async Task Cancel_DropsTheRecording()
    {
        var (f, mic, stt, session) = Make();
        await session.Handle(ShortcutSignal.Pressed);
        await session.Handle(ShortcutSignal.Cancelled);
        Assert.False(mic.IsRunning);
        Assert.True(stt.Session!.Disposed);
        Assert.Empty(f.Model.Requests);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
        await session.Handle(ShortcutSignal.Released); // a late release does nothing
        Assert.Empty(f.Model.Requests);
    }

    [Fact]
    public async Task SilentHold_AsksNothing()
    {
        var (f, _, stt, session) = Make();
        stt.Transcript = "  ";
        await session.Handle(ShortcutSignal.Pressed);
        await session.Handle(ShortcutSignal.Released);
        Assert.Empty(f.Model.Requests);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task TypeQuestion_AndEscape()
    {
        var (f, _, _, session) = Make();
        var opened = false;
        session.TypeQuestionRequested += () => opened = true;
        await session.Handle(ShortcutSignal.TypeQuestion);
        Assert.True(opened);

        f.Speech.Gate = new TaskCompletionSource();
        var ask = f.Pipeline.AskAsync("tell me a story");
        await AskPipelineTests.WaitUntil(() => f.Pipeline.IsAnswerInProgress && f.Overlay.Status == BuddyStatus.Speaking);
        await session.Handle(ShortcutSignal.Escape);
        Assert.Null(await ask);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task Escape_StopsTheAnswerFirst_AndClearsTheMarksNext()
    {
        var (f, _, _, session) = Make();
        f.Overlay.IsShowingMarks = true;
        f.Speech.Gate = new TaskCompletionSource();
        var ask = f.Pipeline.AskAsync("tell me a story");
        await AskPipelineTests.WaitUntil(() => f.Overlay.Status == BuddyStatus.Speaking);
        await session.Handle(ShortcutSignal.Escape);
        Assert.Null(await ask);
        Assert.Contains("marks-stopped", f.Events);
        Assert.DoesNotContain("clear-marks", f.Events);
        await session.Handle(ShortcutSignal.Escape);
        await session.Handle(ShortcutSignal.Escape); // nothing left to clear
        Assert.Single(f.Events, "clear-marks");
    }

    [Fact]
    public async Task HoldingTheKeys_LeavesTheMarks_SoTheShortcutCanClearThem()
    {
        var (f, _, _, session) = Make();
        f.Overlay.IsShowingMarks = true;
        foreach (var signal in new[] { ShortcutSignal.Pressed, ShortcutSignal.Cancelled, ShortcutSignal.ClearMarks }) await session.Handle(signal);
        Assert.Contains("marks-interrupted", f.Events);
        Assert.DoesNotContain("marks-stopped", f.Events);
        Assert.Single(f.Events, "clear-marks");
        Assert.Empty(f.Model.Requests);
    }
}
