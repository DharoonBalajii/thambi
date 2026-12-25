using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Design;
using Thambi.Core.Library;
using Thambi.Core.Privacy;
using Thambi.Core.Study;
using Thambi.Services.Ask;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>The conversation of the Ask page, with an AI that is a function of the test.</summary>
public sealed class StudyChatSessionTests : IDisposable
{
    private sealed class UsedUp : Exception, IUserFacingError { public string UserMessage => "That was today's last question. New ones come at midnight."; }

    private sealed class Pictures : IPagePictures
    {
        public byte[]? Photo { get; set; } = [0xFF, 0xD8];
        public Task<byte[]?> PdfPageAsync(string path, int pageNumber, CancellationToken cancellationToken) => Task.FromResult<byte[]?>(null);
        public Task<byte[]?> PhotoAsync(string path, CancellationToken cancellationToken) => Task.FromResult(Photo);
    }

    private readonly StudyFiles _files = new();
    private readonly ConversationStore _kept;
    private readonly Pictures _pictures = new();
    private readonly List<(string Question, string? Subject, StudyChatContext Context)> _asked = [];
    private readonly StudyChatSession _chat;
    private Func<StudyChatContext, CancellationToken, Task<StudyChatOutcome>> _answer;
    private Func<Action<string>, Task<AskOutcome?>> _screenAnswer = _ => Task.FromResult<AskOutcome?>(null);
    private int _screenStops;

    public StudyChatSessionTests()
    {
        _kept = _files.OpenConversations();
        _answer = (_, _) => Task.FromResult(Outcome("It is a normal form [1]."));
        _chat = new StudyChatSession((question, subject, context, token) =>
        {
            _asked.Add((question, subject, context));
            return _answer(context, token);
        }, (_, failed) => _screenAnswer(failed), () => _screenStops++, _files.Settings, _files.Library, _kept, new MaterialReader(), _pictures);
    }

    public void Dispose()
    {
        _chat.Dispose();
        _files.Dispose();
    }

    private static StudyChatOutcome Outcome(string text) =>
        new(text, [new StudySource(1, Guid.NewGuid(), "DBMS notes", "DBMS", 3, "3NF text", 1)], StudyLibrary.CitedSourceNumbers(text, 1), new TokenUsage(100, 0, 0, 50));

    private static AskOutcome Spoken(string text) => new(text, null, 0, 0, 0, "model", new TokenUsage(10, 0, 0, 5), false, false);

    [Fact]
    public async Task AFollowUp_TakesTheConversationSoFarAlong_AndItIsKeptAfterEachAnswer()
    {
        await _chat.AskAsync("  what is 3nf\r");
        await _chat.AskAsync("give an example");

        Assert.Equal("what is 3nf", _asked[0].Question);
        Assert.Empty(_asked[0].Context.History);
        Assert.Equal([new ConversationTurn("what is 3nf", "It is a normal form .")], _asked[1].Context.History);
        Assert.Equal(4, _chat.Messages.Count);
        Assert.False(_chat.IsAnswering);
        Assert.True(_chat.Messages[1].CostRupees > 0);
        Assert.True(_files.Settings.Current.GuideDidAsk);
        var kept = Assert.Single(_kept.Conversations);
        Assert.Equal(_chat.ConversationId, kept.Id);
        Assert.Equal(4, kept.Messages.Count);
    }

    [Fact]
    public async Task TheAnswerGrowsHere_WhetherOrNotAPageIsOpen()
    {
        var whole = new TaskCompletionSource<StudyChatOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _answer = (context, _) =>
        {
            context.OnSources?.Invoke(Outcome("").Sources);
            context.OnText?.Invoke("It is");
            began.SetResult();
            return whole.Task;
        };
        var asking = _chat.AskAsync("what is 3nf");
        await began.Task;
        Assert.True(_chat.IsAnswering);
        Assert.Equal("It is", _chat.Messages[1].Text);
        Assert.Single(_chat.Messages[1].Sources);
        Assert.Empty(_kept.Conversations);
        // A second question waits for the first.
        await _chat.AskAsync("and this");
        Assert.Equal(2, _chat.Messages.Count);

        whole.SetResult(Outcome("It is a normal form."));
        await asking;
        Assert.Equal("It is a normal form.", _chat.Messages[1].Text);
    }

    [Fact]
    public async Task Stop_KeepsWhatIsWritten_AndALateAnswerChangesNothing()
    {
        var whole = new TaskCompletionSource<StudyChatOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var began = new TaskCompletionSource<StudyChatContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answer = (context, _) =>
        {
            context.OnText?.Invoke("It is");
            began.SetResult(context);
            return whole.Task;
        };
        var asking = _chat.AskAsync("what is 3nf");
        var context = await began.Task;
        _chat.Stop();
        Assert.False(_chat.IsAnswering);
        context.OnText?.Invoke("It is too late");
        whole.SetResult(Outcome("It is too late."));
        await asking;
        Assert.Equal("It is", _chat.Messages[1].Text);
        Assert.Null(_chat.Messages[1].ErrorText);
        Assert.False(_chat.Messages[1].IsStreaming);
        Assert.Equal(0, _screenStops);
    }

    [Fact]
    public async Task ARefusal_IsShownInItsOwnWords()
    {
        _answer = (_, _) => throw new UsedUp();
        await _chat.AskAsync("what is 3nf");
        Assert.Equal(new UsedUp().UserMessage, _chat.Messages[1].ErrorText);
        _answer = (_, _) => throw new HttpRequestException("secret detail");
        await _chat.AskAsync("what is 3nf");
        Assert.DoesNotContain("secret", _chat.Messages[3].ErrorText);
        _answer = (_, _) => Task.FromResult(Outcome(" "));
        await _chat.AskAsync("what is 3nf");
        Assert.Equal(StudyChatSession.NoAnswerText, _chat.Messages[5].ErrorText);
        // Failed answers are not history, and a conversation without an answer is not kept.
        Assert.Empty(_asked[2].Context.History);
        Assert.Empty(_kept.Conversations);
    }

    [Fact]
    public async Task AQuestionAboutTheScreen_ShowsWhatWasSaid_OrWhyNot()
    {
        _screenAnswer = _ => Task.FromResult<AskOutcome?>(Spoken("That is the File menu."));
        await _chat.AskAboutScreenAsync("what is this");
        Assert.Equal("That is the File menu.", _chat.Messages[1].Text);
        Assert.False(_chat.MayAskAgain(_chat.Messages[1].Id));

        _screenAnswer = failed =>
        {
            failed("Set up Thambi first.");
            return Task.FromResult<AskOutcome?>(null);
        };
        await _chat.AskAboutScreenAsync("what is this");
        Assert.Equal("Set up Thambi first.", _chat.Messages[3].ErrorText);

        _screenAnswer = _ => Task.FromResult<AskOutcome?>(Spoken(""));
        await _chat.AskAboutScreenAsync("where is it");
        Assert.Equal(StudyChatSession.PointedText, _chat.Messages[5].Text);

        var spoken = new TaskCompletionSource<AskOutcome?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _screenAnswer = _ => spoken.Task;
        var asking = _chat.AskAboutScreenAsync("and this");
        _chat.Stop();
        Assert.Equal(1, _screenStops);
        spoken.SetResult(null);
        await asking;
        Assert.Null(_chat.Messages[7].ErrorText);
    }

    [Fact]
    public async Task AnAnswerThatWasCutOff_GoesOn_AboutTheSameThing()
    {
        Agree();
        _chat.Subject = "DBMS";
        _chat.Format = StudyAnswerFormat.SixteenMarks;
        _answer = (_, _) => Task.FromResult(Outcome("A long answer [1] that") with { WasCutOff = true });
        await _chat.AskAsync("what is 3nf");
        var first = _chat.Messages[1];
        Assert.True(first.WasCutOff);
        Assert.Null(first.AskedWith); // half an answer is not one to show again another day
        Assert.True(_chat.MayGoOn(first.Id));

        _chat.Subject = null;
        _chat.Format = StudyAnswerFormat.TwoMarks;
        _answer = (_, _) => Task.FromResult(Outcome("stops here."));
        await _chat.GoOnAsync(first.Id);
        Assert.Equal(GoOn.Question, _asked[1].Question);
        Assert.Equal("DBMS", _asked[1].Subject);
        Assert.Equal(StudyAnswerFormat.SixteenMarks, _asked[1].Context.Format); // as much room as before
        Assert.Equal(["what is 3nf"], _asked[1].Context.EarlierQuestions);
        Assert.Single(_asked[1].Context.History);
        Assert.False(_chat.MayGoOn(first.Id)); // only the last answer can be continued
        Assert.False(_chat.MayGoOn(_chat.Messages[3].Id)); // and this one is whole

        // The rest is filed under what was asked, not under "go on".
        Assert.True(await _chat.SaveAsNoteAsync(_chat.Messages[3].Id));
        Assert.StartsWith("# what is 3nf", File.ReadAllText(_chat.Messages[3].SavedNotePath!));
    }

    [Fact]
    public async Task ASpokenAnswerThatWasCutOff_GoesOnAboutTheScreen()
    {
        _screenAnswer = _ => Task.FromResult<AskOutcome?>(Spoken("That is the File menu.") with { WasCutOff = true });
        await _chat.AskAboutScreenAsync("what is this");
        Assert.True(_chat.MayGoOn(_chat.Messages[1].Id));
        await _chat.GoOnAsync(_chat.Messages[1].Id);
        Assert.Empty(_asked); // not answered from the notes
        Assert.Equal(GoOn.Question, _chat.Messages[2].Text);
        Assert.True(_chat.Messages[3].IsAboutScreen);
    }

    [Fact]
    public async Task Again_AsksTheLastQuestionAnew_WithTheMarksChosenNow()
    {
        _chat.Subject = "DBMS";
        await _chat.AskAsync("what is 3nf");
        var first = _chat.Messages[1].Id;
        _chat.Subject = null;
        _chat.Format = StudyAnswerFormat.FiveMarks;
        Assert.True(_chat.MayAskAgain(first));
        await _chat.AskAgainAsync(first);
        Assert.Equal(2, _chat.Messages.Count);
        Assert.Equal("what is 3nf", _asked[1].Question);
        Assert.Equal("DBMS", _asked[1].Subject);
        Assert.Equal(StudyAnswerFormat.FiveMarks, _asked[1].Context.Format);
        Assert.Empty(_asked[1].Context.History);
        Assert.Equal(StudyAnswerFormat.FiveMarks, _chat.Messages[1].Format);
        Assert.False(_chat.MayAskAgain(first));
    }

    [Fact]
    public async Task AnAnswer_BecomesANote_OnlyInWriteMode()
    {
        await _chat.AskAsync("what is 3nf");
        Assert.Null(_chat.Messages[1].SavedNotePath);
        Assert.True(await _chat.SaveAsNoteAsync(_chat.Messages[1].Id));
        var path = _chat.Messages[1].SavedNotePath;
        Assert.NotNull(path);
        Assert.EndsWith("## Sources\n- [1] DBMS notes, page 3", File.ReadAllText(path));
        // Saved again, it is the same note.
        Assert.True(await _chat.SaveAsNoteAsync(_chat.Messages[1].Id));
        Assert.Single(_files.Library.Materials);

        await _chat.AskAsync("make notes on 3nf");
        Assert.NotNull(_chat.Messages[3].SavedNotePath);

        _files.Settings.Update(s => s with { StudyMode = StudyMode.Read });
        await _chat.AskAsync("make notes on 2nf");
        Assert.Null(_chat.Messages[5].SavedNotePath);
        Assert.False(await _chat.SaveAsNoteAsync(_chat.Messages[5].Id));
        Assert.False(await _chat.SaveAsNoteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task AKeptConversation_OpensAgain_AndCarriesOn()
    {
        await _chat.AskAsync("what is 3nf");
        var first = _chat.ConversationId;
        _chat.StartNew();
        Assert.Empty(_chat.Messages);
        await _chat.AskAsync("what is a lock");
        Assert.Equal(2, _kept.Conversations.Count);

        _chat.Open(Assert.IsType<SavedConversation>(_kept.Find(first)));
        Assert.Equal(first, _chat.ConversationId);
        Assert.Equal("what is 3nf", _chat.Messages[0].Text);
        await _chat.AskAsync("give an example");
        Assert.Single(_asked[2].Context.History);
        Assert.Equal(2, _kept.Conversations.Count);

        // Deleted while it is on the page: the next answer must not bring it back.
        Assert.True(_chat.Delete(first));
        Assert.Empty(_chat.Messages);
        await _chat.AskAsync("something new");
        Assert.Null(_kept.Find(first));
    }

    [Fact]
    public async Task OneThatWasDeleted_CanBePutBack_AlsoWhenNothingNewIsKept()
    {
        await _chat.AskAsync("what is 3nf");
        var kept = Assert.Single(_kept.Conversations);
        _kept.SetKeeping(false);
        Assert.True(_chat.Delete(kept.Id));
        _kept.PutBack(kept);
        Assert.Equal(kept.Id, Assert.Single(_kept.Conversations).Id);
    }

    [Fact]
    public async Task DeletingAll_AlsoClearsThePage()
    {
        await _chat.AskAsync("what is 3nf");
        Assert.True(_chat.DeleteAll());
        Assert.Empty(_chat.Messages);
        Assert.Empty(_kept.Conversations);
        await _chat.AskAsync("something new");
        Assert.Equal(2, Assert.Single(_kept.Conversations).Messages.Count);
    }

    [Fact]
    public async Task AnAddedPicture_GoesWithEachQuestion_UntilItIsTakenOff()
    {
        var file = _files.Folder("graph.png");
        await _chat.AttachAsync(file);
        Assert.Equal("graph.png", _chat.Attachment?.Name);
        Assert.Equal("picture", _chat.Attachment?.Detail);
        Assert.Equal([file], _files.Settings.Current.RecentAskFiles);
        await _chat.AskAsync("what does it show");
        Assert.Single(_asked[0].Context.Pictures);
        _chat.RemoveAttachment();
        await _chat.AskAsync("and in words");
        Assert.Empty(_asked[1].Context.Pictures);
        Assert.Null(_asked[1].Context.AttachedText);
    }

    [Fact]
    public async Task AFileThatCantBeRead_SaysSo_AndTheOneBeforeStays()
    {
        await _chat.AttachAsync(_files.Folder("graph.png"));
        _pictures.Photo = null;
        await _chat.AttachAsync(_files.Folder("broken.jpg"));
        Assert.Contains("broken.jpg", _chat.AttachmentProblem);
        Assert.Equal("graph.png", _chat.Attachment?.Name);
        await _chat.AttachAsync(_files.Folder("gone.pdf"));
        Assert.Contains("not there any more", _chat.AttachmentProblem);
        await _chat.AttachAsync(_files.Folder("slides.pptx"));
        Assert.Contains("library", _chat.AttachmentProblem);
        Assert.Null(_chat.ReadingName);
        Assert.Equal([_files.Folder("graph.png")], _files.Settings.Current.RecentAskFiles);
        Assert.True(StudyChatSession.CanAttach("C:\\a\\B.PDF"));
        Assert.False(StudyChatSession.CanAttach("notes.docx"));
    }

    // ---- What needs no AI ----

    private void Agree() => _files.Settings.Update(s => s with { AcceptedLegalVersion = ThambiPrivacy.CurrentVersion });

    [Fact]
    public async Task ASum_IsWorkedOutHere_AndIsNotAConversationOfItsOwn()
    {
        Agree();
        await _chat.AskAsync("what is 12 times 8?");
        Assert.Empty(_asked);
        Assert.Equal("12 × 8 = 96", _chat.Messages[1].Text);
        Assert.Equal("Worked out on this PC.", _chat.Messages[1].HereLine);
        Assert.Null(_chat.Messages[1].CostRupees);
        Assert.False(_chat.MayAskAgain(_chat.Messages[1].Id));
        Assert.Empty(_kept.Conversations);

        // With an answer from the AI it is kept, and the AI is told what was worked out.
        await _chat.AskAsync("why is that");
        Assert.Equal([new ConversationTurn("what is 12 times 8?", "12 × 8 = 96")], _asked[0].Context.History);
        var kept = Assert.Single(_kept.Conversations);
        Assert.Equal(4, kept.Messages.Count);
        _chat.StartNew();
        _chat.Open(kept);
        Assert.True(_chat.Messages[1].IsSum);
        Assert.Null(_chat.Messages[3].HereLine);
    }

    [Fact]
    public async Task ASum_GoesToTheAi_BeforeTheAgreement_AndInRestricted()
    {
        await _chat.AskAsync("12 times 8");
        Assert.Single(_asked);
        Agree();
        _files.Settings.Update(s => s with { StudyMode = StudyMode.Restricted });
        await _chat.AskAsync("12 times 8");
        Assert.Equal(2, _asked.Count);
        // In every other language the page can show it.
        _files.Settings.Update(s => s with { StudyMode = StudyMode.Read, AnswerLanguage = StudyLanguage.Tamil });
        await _chat.AskAsync("12 times 8");
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public async Task TheSameQuestionAgain_ShowsTheAnswerFromBefore()
    {
        Agree();
        await _chat.AskAsync("What is 3NF in DBMS?");
        var first = _chat.ConversationId;
        _chat.StartNew();
        await _chat.AskAsync("hey thambi, what is 3nf in dbms");
        Assert.Single(_asked);
        var answer = _chat.Messages[1];
        Assert.Equal("It is a normal form [1].", answer.Text);
        Assert.Equal("DBMS notes, page 3", Assert.Single(answer.CitedSources).PlaceLabel);
        Assert.StartsWith("From your conversation on ", answer.HereLine);
        Assert.Null(answer.CostRupees);
        // It is in the list already.
        Assert.Equal(first, Assert.Single(_kept.Conversations).Id);

        // "Ask again" is a new question, and its answer is the one shown the next time.
        _answer = (_, _) => Task.FromResult(Outcome("Third normal form [1]."));
        Assert.True(_chat.MayAskAgain(answer.Id));
        await _chat.AskAgainAsync(answer.Id);
        Assert.Equal(2, _asked.Count);
        Assert.Equal("Third normal form [1].", _chat.Messages[1].Text);
        Assert.Null(_chat.Messages[1].HereLine);
        Assert.Equal(2, _kept.Conversations.Count);
        _chat.StartNew();
        await _chat.AskAsync("what is 3nf in dbms");
        Assert.Equal(2, _asked.Count);
        Assert.Equal("Third normal form [1].", _chat.Messages[1].Text);
    }

    [Fact]
    public async Task TheSameQuestion_GoesToTheAi_WhenSomethingHasChanged()
    {
        Agree();
        const string question = "what is 3nf in dbms";
        async Task AskedNow(int times)
        {
            _chat.StartNew();
            await _chat.AskAsync(question);
            Assert.Equal(times, _asked.Count);
        }
        await AskedNow(1);
        await AskedNow(1);
        // A later question means something only after the ones before it.
        await _chat.AskAsync("give an example of it");
        await _chat.AskAsync(question);
        Assert.Equal(3, _asked.Count);

        _chat.Format = StudyAnswerFormat.FiveMarks;
        await AskedNow(4);
        await AskedNow(4);
        _chat.Format = StudyAnswerFormat.Normal;
        _chat.Subject = "DBMS";
        await AskedNow(5);
        _chat.Subject = null;
        _files.Settings.Update(s => s with { StudyMode = StudyMode.Read });
        await AskedNow(6);
        _files.Settings.Update(s => s with { StudyMode = StudyMode.Write, AnswerLanguage = StudyLanguage.Tamil });
        await AskedNow(7);
        _files.Settings.Update(s => s with { AnswerLanguage = StudyLanguage.SameAsQuestion });
        await AskedNow(7);
        _files.Library.SaveNote("Locks", "# Locks", null);
        await AskedNow(8);
    }

    [Fact]
    public async Task AnAnswerThatDependedOnAFile_OrWasNoAnswer_IsNotShownAgain()
    {
        Agree();
        await _chat.AttachAsync(_files.Folder("graph.png"));
        await _chat.AskAsync("what does it show");
        _chat.StartNew();
        await _chat.AskAsync("what does it show");
        Assert.Equal(2, _asked.Count);
        // Nor is one shown while a file is there.
        _chat.StartNew();
        await _chat.AttachAsync(_files.Folder("graph.png"));
        await _chat.AskAsync("what does it show");
        Assert.Equal(3, _asked.Count);

        _chat.StartNew();
        _answer = (_, _) => Task.FromResult(Outcome(" "));
        await _chat.AskAsync("what is a lock");
        _chat.StartNew();
        await _chat.AskAsync("what is a lock");
        Assert.Equal(5, _asked.Count);
    }

    [Fact]
    public async Task ACommandTypedAboutTheScreen_IsDone_AndLeavesNothingInTheConversation()
    {
        var commands = new List<string>();
        var isDone = true;
        var screens = 0;
        using var chat = new StudyChatSession((_, _, _, _) => Task.FromResult(Outcome("no")), (_, _) =>
        {
            screens++;
            return Task.FromResult<AskOutcome?>(Spoken("That is the File menu."));
        }, () => { }, _files.Settings, _files.Library, _kept, new MaterialReader(), _pictures, command: words =>
        {
            commands.Add(words);
            return Task.FromResult(isDone);
        });

        await chat.AskAboutScreenAsync("open my notes");
        Assert.Empty(commands);
        Assert.Equal(1, screens);

        Agree();
        chat.StartNew();
        await chat.AskAboutScreenAsync("open my notes");
        Assert.Equal(["open my notes"], commands);
        Assert.Empty(chat.Messages);
        Assert.Equal(1, screens);

        // "Say that again" with nothing to say again.
        isDone = false;
        await chat.AskAboutScreenAsync("say that again");
        Assert.Equal(2, screens);
        Assert.Equal("That is the File menu.", chat.Messages[1].Text);

        // A sum is shown on the page, and is no command.
        await chat.AskAboutScreenAsync("12 times 8");
        Assert.Equal("12 × 8 = 96", chat.Messages[3].Text);
        await chat.AskAboutScreenAsync("what is this");
        Assert.Equal(2, commands.Count);
        Assert.Equal(3, screens);
        // For the notes, "open ..." may be a question.
        await chat.AskAsync("open my notes");
        Assert.Equal("no", chat.Messages[^1].Text);
        Assert.Equal(2, commands.Count);
    }
}

public class WelcomeSettingsTests
{
    [Fact]
    public void ANewPc_BeginsWithTheWelcome_AndAnEarlierOneDoesNot()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        Assert.Equal(WelcomeStep.About, new SettingsStore(path).Current.WelcomeStep);
        new SettingsStore(path).Update(s => s with { WelcomeStep = WelcomeStep.Shortcut, Appearance = ThambiAppearance.Dark });
        var reopened = new SettingsStore(path).Current;
        Assert.Equal(WelcomeStep.Shortcut, reopened.WelcomeStep);
        Assert.Equal(ThambiAppearance.Dark, reopened.Appearance);

        File.WriteAllText(path, """{ "studyMode": "read" }""");
        var earlier = new SettingsStore(path).Current;
        Assert.Null(earlier.WelcomeStep);
        Assert.Equal(0, earlier.AcceptedLegalVersion);
        Assert.Equal(ThambiAppearance.Auto, earlier.Appearance);
    }

    [Fact]
    public void OddValues_DoNotStopThambi()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        File.WriteAllText(path, """{ "welcomeStep": 77, "appearance": 9, "recentAskFiles": [null, "a.pdf", "A.pdf"] }""");
        var settings = new SettingsStore(path).Current;
        Assert.Equal(WelcomeStep.About, settings.WelcomeStep);
        Assert.Equal(ThambiAppearance.Auto, settings.Appearance);
        Assert.Equal(["a.pdf"], settings.RecentAskFiles);
    }
}
