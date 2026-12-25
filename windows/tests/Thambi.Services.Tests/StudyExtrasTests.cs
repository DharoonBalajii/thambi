using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Drawing;
using Thambi.Core.Library;
using Thambi.Core.Speech;
using Thambi.Core.Study;
using Thambi.Services.Library;
using Thambi.Services.Practice;

namespace Thambi.Services.Tests;

/// <summary>The concept map of a subject and the spoken revision of a file: both cost one question once, and are kept.</summary>
public class StudyExtrasTests
{
    /// <summary>Replies with what the test says, when the test says so, also after it was told to stop.</summary>
    private sealed class Model : IAnswerModel
    {
        public string Answer { get; set; } = "";
        /// <summary>The reply waits for this.</summary>
        public Task Ready { get; set; } = Task.CompletedTask;
        public bool ObeysStop { get; set; } = true;
        public bool IsOffline { get; set; }
        public List<AnswerRequest> Requests { get; } = [];

        public async Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            await Ready.WaitAsync(ObeysStop ? cancellationToken : CancellationToken.None);
            if (IsOffline) throw new HttpRequestException("no network");
            return new AnswerResult(Answer, new TokenUsage(100, 0, 0, 50));
        }
    }

    /// <summary>The one voice: each sentence lasts until the test ends it, and whoever speaks next ends the one before.</summary>
    private sealed class Voice : ISpeechOutput
    {
        private readonly object _gate = new();
        private readonly List<string> _said = [];
        private CancellationTokenSource? _current;
        private TaskCompletionSource _sentence = new();

        public IReadOnlyList<string> Said { get { lock (_gate) return _said.ToArray(); } }
        public int Stops { get; private set; }
        public event Action<string?>? CaptionChanged;

        public async Task SpeakAsync(IReadOnlyList<SpeechChunk> chunks, CancellationToken cancellationToken)
        {
            CancellationTokenSource mine;
            lock (_gate)
            {
                _current?.Cancel();
                _current = mine = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            }
            foreach (var chunk in chunks)
            {
                TaskCompletionSource sentence;
                lock (_gate)
                {
                    mine.Token.ThrowIfCancellationRequested();
                    _sentence = sentence = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                chunk.OnStartedSpeaking?.Invoke();
                CaptionChanged?.Invoke(chunk.DisplayText);
                lock (_gate) _said.Add(chunk.DisplayText);
                await sentence.Task.WaitAsync(mine.Token);
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                Stops++;
                _current?.Cancel();
                _current = null;
            }
        }

        public void WarmUp() { }

        public void EndSentence() { lock (_gate) _sentence.TrySetResult(); }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static string Paragraphs(string about) => string.Join("\n\n", Enumerable.Range(1, 6).Select(i =>
        $"Rule number {i} about {about} explains how water moves through a membrane of the cell. It also says why the cell swells when there is too much of it, and when it stops doing that."));

    private const string Map = "[DRAW]\ntype: flow\ntitle: Cells\nbox a \"Cell\"\nbox b \"Nucleus\"\narrow a -> b \"has a\"\nstep\nbox c \"DNA\"\narrow b -> c \"holds\"\n[/DRAW]";
    private const string Script = "Osmosis moves water. It needs no energy.\n\nDiffusion spreads particles out.";

    private sealed class Desk : IDisposable
    {
        private readonly StudyFiles _files = new();

        public Desk()
        {
            Practice = new PracticeStore(_files.Folder("Practice"), Model, _files.Library);
            Notes = new NotesStore(_files.Library);
            Maps = OpenMaps();
            Revisions = OpenRevisions();
            Revisions.SetWindowOpen(true);
        }

        public Model Model { get; } = new();
        public Voice Voice { get; } = new();
        public DrawingBoard Board { get; } = new();
        public PracticeStore Practice { get; }
        public NotesStore Notes { get; }
        public ConceptMapStore Maps { get; }
        public RevisionStore Revisions { get; }
        public StudyLibraryStore Library => _files.Library;
        public bool ShowsAllAtOnce { get; set; }
        public Task PartIsSeen { get; set; } = Task.CompletedTask;
        public bool IsBusy { get; set; }
        public string? WhyNot { get; set; }
        public int EndedAnswers { get; private set; }

        public string Path(string name) => _files.Folder(name);
        public string MapFile(string subject) => System.IO.Path.Combine(Path("ConceptMaps"), ConceptMap.FileName(subject));

        public ConceptMapStore OpenMaps() => new(Path("ConceptMaps"), Model, Library, Practice, Board, () => ShowsAllAtOnce, delay: _ => PartIsSeen);

        public RevisionStore OpenRevisions() => new(Path("Revisions/revisions.json"), Model, Library, Notes, Practice, Voice,
            new RevisionSurroundings { EndAnswer = () => EndedAnswers++, IsBusy = () => IsBusy, WhyNot = () => WhyNot });

        public async Task<StudyMaterial> AddAsync(string title, string? text = null, string subject = "Biology")
        {
            var file = Path(title + ".txt");
            File.WriteAllText(file, text ?? Paragraphs(title));
            return Assert.Single((await Library.AddFilesAsync([file], subject, null, CancellationToken.None)).Added);
        }

        /// <summary>With a revision that is written and is being read.</summary>
        public async Task<StudyMaterial> ListenAsync()
        {
            var material = await AddAsync("Unit 1");
            Model.Answer = Script;
            await Revisions.WriteAsync(material);
            await Until(() => Voice.Said.Count == 1);
            return material;
        }

        public (int Part, int Sentence, bool IsPaused)? Place =>
            Revisions.Playing is { Reading: { } reading } ? (reading.Part, reading.Sentence, reading.IsPaused) : null;

        public void Dispose()
        {
            Maps.Dispose();
            Revisions.Dispose();
            _files.Dispose();
        }
    }

    // ---------------------------------------------------------------- concept maps

    [Fact]
    public async Task AMap_IsOneQuestion_AndOpeningItAgainIsFree()
    {
        using var desk = new Desk();
        await desk.AddAsync("Cells");
        Assert.True(desk.Maps.CanDraw("Biology"));
        Assert.False(desk.Maps.CanDraw("Physics"));
        Assert.False(desk.Maps.HasMap("Biology"));
        desk.Model.Answer = Map;
        await desk.Maps.DrawAsync("Biology");
        Assert.Null(desk.Maps.ErrorText);
        Assert.Null(desk.Maps.SubjectBeingDrawn);
        Assert.Equal("Cells", desk.Board.Drawing?.Title);
        var request = Assert.Single(desk.Model.Requests);
        Assert.StartsWith(ConceptMap.SystemPrompt, request.SystemPrompt);
        Assert.Equal(ConceptMap.Prompt("Biology"), request.UserPrompt);
        Assert.Equal(ConceptMap.MaximumOutputTokens, request.MaximumOutputTokens);
        Assert.Contains("through a membrane", request.DocumentText);

        // After the next start it is still there.
        using var reopened = desk.OpenMaps();
        Assert.True(reopened.HasMap("Biology"));
        desk.Board.Show(new DrawingDescription("Something else", new FlowContent([], [], false)), buildsUp: false);
        reopened.Open("Biology");
        Assert.Equal("Cells", desk.Board.Drawing?.Title);
        Assert.Null(desk.Board.PartsShown);
        Assert.Null(reopened.ErrorText);
        Assert.Single(desk.Model.Requests);
    }

    [Fact]
    public async Task AReplyThatIsNoMap_SavesNothing_AndKeepsTheOldMap()
    {
        using var desk = new Desk();
        await desk.AddAsync("Cells");
        desk.Model.Answer = "I can't draw that.";
        await desk.Maps.DrawAsync("Biology");
        Assert.Equal(ConceptMap.Unreadable, desk.Maps.ErrorText);
        Assert.False(desk.Maps.HasMap("Biology"));
        Assert.False(File.Exists(desk.MapFile("Biology")));
        Assert.Null(desk.Board.Drawing);

        desk.Model.Answer = Map;
        await desk.Maps.DrawAsync("Biology");
        Assert.Null(desk.Maps.ErrorText);
        var kept = File.ReadAllText(desk.MapFile("Biology"));
        desk.Model.Answer = "";
        await desk.Maps.DrawAsync("Biology");
        Assert.Equal(ConceptMap.Unreadable, desk.Maps.ErrorText);
        Assert.Equal(kept, File.ReadAllText(desk.MapFile("Biology")));
        desk.Maps.DismissError();
        Assert.Null(desk.Maps.ErrorText);
    }

    [Fact]
    public async Task ASubjectWithTooLittleText_CostsNoQuestion()
    {
        using var desk = new Desk();
        await desk.AddAsync("Short", "Only a few words.");
        await desk.Maps.DrawAsync("Biology");
        Assert.Empty(desk.Model.Requests);
        Assert.Contains("too little text in Biology", desk.Maps.ErrorText);
    }

    [Fact]
    public async Task OnlyOneMapIsDrawnAtATime_AndItCanBeStopped()
    {
        using var desk = new Desk();
        await desk.AddAsync("Cells");
        desk.Model.Answer = Map;
        desk.Model.Ready = new TaskCompletionSource().Task;
        var drawing = desk.Maps.DrawAsync("Biology");
        await Until(() => desk.Model.Requests.Count == 1);
        Assert.Equal("Biology", desk.Maps.SubjectBeingDrawn);
        await desk.Maps.DrawAsync("Biology");
        Assert.Single(desk.Model.Requests);
        desk.Maps.Stop();
        await drawing;
        Assert.Null(desk.Maps.SubjectBeingDrawn);
        Assert.Null(desk.Maps.ErrorText);
        Assert.False(desk.Maps.HasMap("Biology"));
    }

    [Fact]
    public async Task ANewMap_BuildsUpByItself_UntilAnotherDrawingTakesItsPlace()
    {
        using var desk = new Desk();
        await desk.AddAsync("Cells");
        desk.Model.Answer = Map;
        await desk.Maps.DrawAsync("Biology");
        Assert.Null(desk.Board.PartsShown); // every part was given its time, and the map is whole

        var time = new TaskCompletionSource();
        desk.PartIsSeen = time.Task;
        await desk.Maps.DrawAsync("Biology");
        Assert.Equal(1, desk.Board.PartsShown);
        var other = DrawingParser.Parse("type: flow\nbox a \"A\"\nbox b \"B\"\nstep\nbox c \"C\"\narrow a -> b \"x\"")!;
        desk.Board.Show(other, buildsUp: true);
        time.SetResult();
        await Task.Delay(50);
        Assert.Equal(0, desk.Board.PartsShown);
    }

    [Fact]
    public async Task WithoutAnimations_AMapIsThereWhole()
    {
        using var desk = new Desk { ShowsAllAtOnce = true, PartIsSeen = new TaskCompletionSource().Task };
        await desk.AddAsync("Cells");
        desk.Model.Answer = Map;
        await desk.Maps.DrawAsync("Biology");
        Assert.NotNull(desk.Board.Drawing);
        Assert.Null(desk.Board.PartsShown);
    }

    [Fact]
    public async Task AFullDisk_IsSaid_AndTheMapIsThereUntilThambiCloses()
    {
        using var desk = new Desk();
        await desk.AddAsync("Cells");
        File.WriteAllText(desk.Path("ConceptMaps"), "a file where the folder should be");
        desk.Model.Answer = Map;
        await desk.Maps.DrawAsync("Biology");
        Assert.Equal(ConceptMapStore.CouldNotSave, desk.Maps.ErrorText);
        Assert.True(desk.Maps.HasMap("Biology"));
        Assert.Equal("Cells", desk.Board.Drawing?.Title);
    }

    [Fact]
    public async Task OnceThambiCloses_NoMapIsWrittenAnyMore()
    {
        using var desk = new Desk();
        await desk.AddAsync("Cells");
        var ready = new TaskCompletionSource();
        (desk.Model.Answer, desk.Model.Ready, desk.Model.ObeysStop) = (Map, ready.Task, false);
        var drawing = desk.Maps.DrawAsync("Biology");
        await Until(() => desk.Model.Requests.Count == 1);
        desk.Maps.Dispose();
        ready.SetResult();
        await drawing;
        Assert.False(Directory.Exists(desk.Path("ConceptMaps")));
        await desk.Maps.DrawAsync("Biology");
        Assert.Single(desk.Model.Requests);
    }

    [Fact]
    public void AMapFromAMac_IsRead_AndADamagedOneIsNotShown()
    {
        using var desk = new Desk();
        Directory.CreateDirectory(desk.Path("ConceptMaps"));
        void Write(string file, string subject, string source) =>
            File.WriteAllText(file, new JsonObject { ["madeAt"] = 785000000.5, ["source"] = source, ["subject"] = subject }.ToJsonString());
        Write(desk.MapFile("Biology"), "Biology", "type: flow\ntitle: Cells\nbox a \"Cell\"\nbox b \"Nucleus\"\narrow a -> b \"has a\"");
        Write(desk.MapFile("Physics"), "Physics", "nothing that can be drawn");
        Write(desk.MapFile("Maths"), "Chemistry", "type: flow\nbox a \"A\"\nbox b \"B\"\narrow a -> b \"x\"");
        File.WriteAllText(desk.MapFile("History"), "{ not json");

        using var maps = desk.OpenMaps();
        maps.Open("Biology");
        Assert.Equal("Cells", desk.Board.Drawing?.Title);
        Assert.Null(maps.ErrorText);
        Assert.False(maps.HasMap("Chemistry")); // in the file of another subject
        Assert.False(maps.HasMap("History"));
        Assert.False(File.Exists(desk.MapFile("History"))); // moved aside, not written over

        maps.Open("Physics");
        Assert.Contains("You can draw it again", maps.ErrorText);
        Assert.False(maps.HasMap("Physics"));
        Assert.Equal("Cells", desk.Board.Drawing?.Title);
        Assert.Empty(desk.Model.Requests);
    }

    [Fact]
    public async Task WithoutInternet_TheReasonIsSaid_AndItCanBeTriedAgain()
    {
        using var desk = new Desk();
        var material = await desk.AddAsync("Unit 1");
        desk.Model.IsOffline = true;
        await desk.Maps.DrawAsync("Biology");
        await desk.Revisions.WriteAsync(material);
        Assert.Contains("Check your internet", desk.Maps.ErrorText);
        Assert.Contains("Check your internet", desk.Revisions.ErrorText);
        Assert.False(desk.Maps.HasMap("Biology"));
        Assert.Empty(desk.Notes.List());

        (desk.Model.IsOffline, desk.Model.Answer) = (false, Map);
        await desk.Maps.DrawAsync("Biology");
        Assert.Null(desk.Maps.ErrorText);
        Assert.True(desk.Maps.HasMap("Biology"));
    }

    // ---------------------------------------------------------------- revisions

    [Fact]
    public async Task ARevision_IsOneQuestion_IsKeptAsANote_AndIsReadAgainForFree()
    {
        using var desk = new Desk();
        var material = await desk.ListenAsync();
        var request = Assert.Single(desk.Model.Requests);
        Assert.Equal(StudyRevision.Instructions, request.SystemPrompt);
        Assert.Equal(StudyRevision.Prompt("Unit 1"), request.UserPrompt);
        Assert.Equal(StudyRevision.MaximumOutputTokens, request.MaximumOutputTokens);
        Assert.Equal("Revision: Unit 1", desk.Revisions.Playing?.Title);
        Assert.Equal((0, 0, false), desk.Place);
        Assert.Equal(1, desk.EndedAnswers);
        var note = Assert.Single(desk.Notes.List());
        Assert.Equal(note.Id, desk.Revisions.NoteFor(material));
        Assert.Contains(Script, desk.Notes.Document(note.Id));

        desk.Revisions.Stop();
        Assert.Null(desk.Revisions.Playing);
        using var reopened = desk.OpenRevisions();
        Assert.Equal(note.Id, reopened.NoteFor(material));
        reopened.Read(note.Id);
        await Until(() => desk.Voice.Said.Count == 2);
        Assert.Equal("Osmosis moves water.", desk.Voice.Said[1]);
        Assert.Single(desk.Model.Requests);
    }

    [Fact]
    public async Task TheRevisionOfAFile_IsFoundUnderANewName_ButNotWhenTheFileHasChanged()
    {
        using var desk = new Desk();
        var material = await desk.ListenAsync();
        var id = desk.Revisions.NoteFor(material);
        Assert.NotNull(id);
        Assert.Equal(id, desk.Notes.Save("Before the test", "My own words. And more.", id));
        Assert.Equal(id, desk.Revisions.NoteFor(material));
        Assert.Null(desk.Revisions.NoteFor(material with { PageCount = material.PageCount + 1 }));
        Assert.Null(desk.Revisions.NoteFor(material with { CharacterCount = material.CharacterCount + 1 }));
        Assert.True(desk.Notes.Delete(id!.Value));
        Assert.Null(desk.Revisions.NoteFor(material));
    }

    [Fact]
    public async Task ANewRevision_LeavesTheOldNote()
    {
        using var desk = new Desk();
        var material = await desk.ListenAsync();
        var old = desk.Revisions.NoteFor(material);
        await desk.Revisions.WriteAsync(material);
        Assert.Equal(2, desk.Notes.List().Count);
        Assert.NotEqual(old, desk.Revisions.NoteFor(material));
        Assert.Equal(2, desk.Model.Requests.Count);
    }

    [Fact]
    public async Task AReplyThatIsTooShort_OrTooLittleText_LeavesNoNote()
    {
        using var desk = new Desk();
        var material = await desk.AddAsync("Unit 1");
        desk.Model.Answer = "Only one sentence.";
        await desk.Revisions.WriteAsync(material);
        Assert.Equal(StudyRevision.Unreadable, desk.Revisions.ErrorText);
        Assert.Empty(desk.Notes.List());
        Assert.Null(desk.Revisions.NoteFor(material));
        Assert.Null(desk.Revisions.Playing);

        await desk.Revisions.WriteAsync(await desk.AddAsync("Short", "Only a few words."));
        Assert.Contains("too little text in Short", desk.Revisions.ErrorText);
        Assert.Single(desk.Model.Requests);
    }

    [Fact]
    public async Task AFullDisk_IsSaid_AndNothingIsRead()
    {
        using var desk = new Desk();
        var material = await desk.AddAsync("Unit 1");
        File.WriteAllText(desk.Path("Notes"), "a file where the folder should be");
        desk.Model.Answer = Script;
        await desk.Revisions.WriteAsync(material);
        Assert.Equal(RevisionStore.CouldNotSave, desk.Revisions.ErrorText);
        Assert.Null(desk.Revisions.Playing);
        Assert.Null(desk.Revisions.NoteFor(material));
        Assert.Null(desk.Revisions.TitleBeingWritten);
    }

    [Fact]
    public async Task Writing_CanBeStopped_AndNothingIsSavedOnceThambiCloses()
    {
        using var desk = new Desk();
        var material = await desk.AddAsync("Unit 1");
        var ready = new TaskCompletionSource();
        (desk.Model.Answer, desk.Model.Ready) = (Script, ready.Task);
        var writing = desk.Revisions.WriteAsync(material);
        await Until(() => desk.Model.Requests.Count == 1);
        Assert.Equal("Unit 1", desk.Revisions.TitleBeingWritten);
        desk.Revisions.StopWriting();
        await writing;
        Assert.Null(desk.Revisions.ErrorText);
        Assert.Null(desk.Revisions.TitleBeingWritten);

        desk.Model.ObeysStop = false;
        writing = desk.Revisions.WriteAsync(material);
        await Until(() => desk.Model.Requests.Count == 2);
        desk.Revisions.Dispose();
        ready.SetResult();
        await writing;
        Assert.Empty(desk.Notes.List());
        Assert.False(File.Exists(desk.Path("Revisions/revisions.json")));
    }

    [Fact]
    public async Task WithoutTheStudyWindow_ARevisionOnlyBecomesANote()
    {
        using var desk = new Desk();
        var material = await desk.AddAsync("Unit 1");
        desk.Revisions.SetWindowOpen(false);
        desk.Model.Answer = Script;
        await desk.Revisions.WriteAsync(material);
        Assert.NotNull(desk.Revisions.NoteFor(material));
        Assert.Null(desk.Revisions.Playing);
        Assert.Empty(desk.Voice.Said);
    }

    [Fact]
    public async Task ClosingTheWindow_EndsTheReading()
    {
        using var desk = new Desk();
        await desk.ListenAsync();
        desk.Revisions.SetWindowOpen(false);
        Assert.Null(desk.Revisions.Playing);
        Assert.Equal(1, desk.Voice.Stops);
    }

    [Fact]
    public async Task TheVoice_GoesThroughEverySentence_AndThenItIsOver()
    {
        using var desk = new Desk();
        await desk.ListenAsync();
        desk.Voice.EndSentence();
        await Until(() => desk.Voice.Said.Count == 2);
        Assert.Equal((0, 1, false), desk.Place);
        desk.Voice.EndSentence();
        await Until(() => desk.Voice.Said.Count == 3);
        Assert.Equal((1, 0, false), desk.Place);
        desk.Voice.EndSentence();
        await Until(() => desk.Revisions.Playing is null);
        Assert.Equal(["Osmosis moves water.", "It needs no energy.", "Diffusion spreads particles out."], desk.Voice.Said);
        Assert.Null(desk.Revisions.ErrorText);
    }

    [Fact]
    public async Task WhenSomethingElseTakesTheVoice_TheRevisionWaitsAtItsSentence()
    {
        using var desk = new Desk();
        await desk.ListenAsync();
        desk.Voice.EndSentence();
        await Until(() => desk.Voice.Said.Count == 2);
        desk.Voice.Stop(); // the student holds the keys to ask, or talks over it
        await Until(() => desk.Place == (0, 1, true));
        Assert.Null(desk.Revisions.ErrorText);
        desk.Revisions.GoOn();
        await Until(() => desk.Voice.Said.Count == 3);
        Assert.Equal("It needs no energy.", desk.Voice.Said[2]);
        Assert.Equal((0, 1, false), desk.Place);
    }

    [Fact]
    public async Task SkippingWhilePaused_SaysNothing_UntilItGoesOn()
    {
        using var desk = new Desk();
        await desk.ListenAsync();
        desk.Revisions.Pause();
        Assert.Equal((0, 0, true), desk.Place);
        desk.Revisions.Next();
        Assert.Equal((1, 0, true), desk.Place);
        await Task.Delay(50);
        Assert.Single(desk.Voice.Said);
        desk.Revisions.GoOn();
        await Until(() => desk.Voice.Said.Count == 2);
        Assert.Equal("Diffusion spreads particles out.", desk.Voice.Said[1]);
        desk.Revisions.Back();
        await Until(() => desk.Voice.Said.Count == 3);
        Assert.Equal((0, 0, false), desk.Place);
        Assert.Equal("Osmosis moves water.", desk.Voice.Said[2]);
    }

    [Fact]
    public async Task StoppingAPausedRevision_LeavesTheVoiceToTheAnswer()
    {
        using var desk = new Desk();
        await desk.ListenAsync();
        desk.Revisions.Pause();
        var stops = desk.Voice.Stops;
        desk.Revisions.Stop();
        Assert.Null(desk.Revisions.Playing);
        Assert.Equal(stops, desk.Voice.Stops);
    }

    [Fact]
    public async Task WhileTheStudentAsks_ARevisionThatIsReadyWaits()
    {
        using var desk = new Desk { IsBusy = true };
        var material = await desk.AddAsync("Unit 1");
        desk.Model.Answer = Script;
        await desk.Revisions.WriteAsync(material);
        Assert.Equal((0, 0, true), desk.Place);
        Assert.Equal((0, 0), (desk.EndedAnswers, desk.Voice.Stops));
        Assert.Empty(desk.Voice.Said);
        desk.Revisions.GoOn();
        await Until(() => desk.Voice.Said.Count == 1);
        Assert.Equal(1, desk.EndedAnswers);
    }

    [Fact]
    public async Task DuringALecture_NothingIsReadAloud()
    {
        using var desk = new Desk();
        var material = await desk.ListenAsync();
        desk.Revisions.Pause();
        desk.WhyNot = RevisionStore.NotInALecture;
        desk.Revisions.GoOn();
        Assert.Equal((0, 0, true), desk.Place);
        Assert.Equal(RevisionStore.NotInALecture, desk.Revisions.ErrorText);
        desk.Revisions.Stop();
        desk.Revisions.DismissError();
        desk.Revisions.Read(desk.Revisions.NoteFor(material)!.Value);
        Assert.Null(desk.Revisions.Playing);
        Assert.Equal(RevisionStore.NotInALecture, desk.Revisions.ErrorText);
        Assert.Single(desk.Voice.Said);
    }

    [Fact]
    public async Task ADeletedNote_IsNoLongerRead_AndAnEmptyOneHasNothingToRead()
    {
        using var desk = new Desk();
        var material = await desk.ListenAsync();
        Assert.True(desk.Notes.Delete(desk.Revisions.NoteFor(material)!.Value));
        Assert.Null(desk.Revisions.Playing);

        var empty = desk.Notes.Save("Empty", "");
        Assert.NotNull(empty);
        desk.Revisions.Read(empty!.Value);
        Assert.Null(desk.Revisions.Playing);
        Assert.Equal(RevisionStore.NothingToRead, desk.Revisions.ErrorText);
    }

    [Fact]
    public async Task ADamagedListOfRevisions_IsMovedAside()
    {
        using var desk = new Desk();
        var material = await desk.ListenAsync();
        File.WriteAllText(desk.Path("Revisions/revisions.json"), "[{");
        using var reopened = desk.OpenRevisions();
        Assert.Null(reopened.NoteFor(material));
        Assert.False(File.Exists(desk.Path("Revisions/revisions.json")));
    }
}
