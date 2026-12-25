using System.Net;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Practice;

namespace Thambi.Services.Tests;

public class PracticeStoreTests
{
    private sealed class ScriptedModel : IAnswerModel
    {
        public string Answer { get; set; } = "";
        public int Calls { get; private set; }
        public Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new AnswerResult(Answer, new TokenUsage(100, 0, 0, 50)));
        }
    }

    private static (PracticeStore Store, ScriptedModel Model, StudyLibraryStore Library) Open(TempFolder folder)
    {
        var library = new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);
        var model = new ScriptedModel();
        return (new PracticeStore(folder.File("Practice"), model, library), model, library);
    }

    private static StudyCard Card(string front, string subject = "Physics") => new() { Front = front, Back = "b", Subject = subject };

    [Fact]
    public void SameFrontInSameSubjectIsOneCard()
    {
        using var folder = new TempFolder();
        var (store, _, _) = Open(folder);
        Assert.True(store.Add(Card("What is inertia?")));
        Assert.False(store.Add(Card("what is INERTIA?")));
        Assert.True(store.Add(Card("What is inertia?", "Maths")));
        Assert.Equal(2, store.Cards().Count);
    }

    [Fact]
    public void CardsSurviveReopeningAndReviewMovesTheDueDate()
    {
        using var folder = new TempFolder();
        var (store, _, _) = Open(folder);
        store.Add(Card("Define work"));
        var now = DateTimeOffset.Now;
        store.Review(store.Cards()[0].Id, StudyRating.Good, now);

        var (reopened, _, _) = Open(folder);
        var card = Assert.Single(reopened.Cards());
        Assert.Equal("Define work", card.Front);
        Assert.Equal(1, card.ReviewCount);
        Assert.True(card.Due > now.AddHours(12));
        Assert.Empty(reopened.DueCards(null, now));
    }

    [Fact]
    public void AFullDisk_IsSaidAndTheCardsStay()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("Practice"), "a file where the folder should be");
        var (store, _, _) = Open(folder);
        var changes = 0;
        store.Changed += () => changes++;
        Assert.True(store.Add(Card("Define work")));
        store.Review(store.Cards()[0].Id, StudyRating.Good, DateTimeOffset.Now);
        Assert.Equal(PracticeStore.CouldNotSave, store.ErrorText);
        Assert.Equal(1, store.Cards()[0].ReviewCount);
        Assert.Equal(2, changes);

        File.Delete(folder.File("Practice"));
        Assert.True(store.Add(Card("Define power")));
        Assert.Null(store.ErrorText);
        Assert.Equal(2, Open(folder).Store.Cards().Count);
    }

    [Fact]
    public async Task NothingToQuizOnCostsNothing()
    {
        using var folder = new TempFolder();
        var (store, model, _) = Open(folder);
        await store.StartQuizAsync("Physics");
        Assert.Equal(0, model.Calls);
        Assert.Contains("nothing to quiz", store.ErrorText);
    }

    [Fact]
    public async Task WrongAnswersBecomeCardsAndBlankIsFree()
    {
        using var folder = new TempFolder();
        var (store, model, library) = Open(folder);
        library.SaveNote("Motion", string.Join("\n\n", Enumerable.Range(1, 6).Select(i =>
            $"Newton's law number {i} explains how a force changes the motion of a body, and why momentum is conserved when no outside force acts on it.")));
        model.Answer = "Q: What does a force change?\nA: The motion of a body.\nS: 1";
        await store.StartQuizAsync(null, count: 1);
        var quiz = Assert.IsType<QuizSession>(store.Quiz);
        var question = Assert.Single(quiz.Questions);

        var callsBefore = model.Calls;
        await store.CheckAnswerAsync(question.Id, "   ");
        Assert.Equal(callsBefore, model.Calls);
        Assert.Equal(AnswerVerdict.Wrong, quiz.Results[question.Id].Verdict);
        var card = Assert.Single(store.Cards());
        Assert.Equal(CardOrigin.Quiz, card.Origin);
        Assert.Equal("Notes", card.Subject);
    }

    // ---------------------------------------------------------------- the notebook

    private sealed class Notebook : IPracticeInsights
    {
        public List<PracticeAttempt> Attempts { get; } = [];
        public List<Guid> Resolved { get; } = [];
        public void Record(PracticeAttempt attempt) => Attempts.Add(attempt);
        public void Resolve(Guid mistakeId) => Resolved.Add(mistakeId);
    }

    private static PracticeStore OpenWith(TempFolder folder, IAnswerModel model, Notebook notebook, StudyLibraryStore? library = null, Func<bool, string>? language = null) =>
        new(folder.File("Practice"), model, library ?? new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []),
            insights: notebook, language: language);

    private static MissedQuestion Mistake(string question) => new(Guid.NewGuid(), "OS", "Deadlock", question, "It breaks circular wait.", "Unit 3, page 4");

    [Fact]
    public async Task AnAnsweredQuestionGoesToTheNotebookWithWhatWasWrittenAndHowSure()
    {
        using var folder = new TempFolder();
        var library = new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);
        library.SaveNote("Motion", "Newton's second law explains how a force changes the motion of a body, and why its acceleration grows with that force. "
            + "Momentum is conserved when no outside force acts on the body, which explains how a rocket moves in empty space.");
        var notebook = new Notebook();
        var model = new AnsweringModel((request, _) => request.PassagesText is null ? "VERDICT: PARTLY\nFEEDBACK: Name the body too." : "Q: What does a force change?\nA: The motion of a body.\nS: 1");
        var store = OpenWith(folder, model, notebook, library, answering => answering ? " in the student's language" : " in tamil");
        var answered = 0;
        store.QuizAnswered += () => answered++;

        await store.StartQuizAsync(null, count: 1);
        var quiz = Assert.IsType<QuizSession>(store.Quiz);
        var question = Assert.Single(quiz.Questions);
        store.SetSure(question.Id, true);
        await store.CheckAnswerAsync(question.Id, "the motion");

        var attempt = Assert.Single(notebook.Attempts);
        Assert.Equal("the motion", attempt.StudentAnswer);
        Assert.Equal(AnswerVerdict.Partly, attempt.Verdict);
        Assert.True(attempt.WasSure);
        Assert.Equal("Notes", attempt.Subject);
        Assert.Equal("Motion", attempt.MaterialTitle);
        Assert.Equal("Motion", attempt.SourceLabel);
        Assert.Equal(1, answered);
        Assert.True(quiz.Results[question.Id].AddedCard);
        // Questions and marks are Thambi's own writing: the chosen language, never "the one you wrote in".
        Assert.All(model.Requests, request => Assert.EndsWith(" in tamil", request.SystemPrompt));

        // The same question is not counted twice.
        store.MarkMyself(question.Id, AnswerVerdict.Correct);
        Assert.Single(notebook.Attempts);
        Assert.Equal(AnswerVerdict.Partly, quiz.Results[question.Id].Verdict);
    }

    [Fact]
    public void ARetriedMistakeAnsweredRightLeavesTheNotebook()
    {
        using var folder = new TempFolder();
        var notebook = new Notebook();
        var model = new ScriptedModel();
        var store = OpenWith(folder, model, notebook);
        MissedQuestion[] mistakes = [Mistake("Why does ordering resources help?"), Mistake("What is hold and wait?")];
        store.StartMistakeQuiz([]);
        Assert.Null(store.Quiz);

        store.StartMistakeQuiz(mistakes);
        var quiz = Assert.IsType<QuizSession>(store.Quiz);
        Assert.Equal("Your mistakes", quiz.Title);
        Assert.Equal(mistakes.Select(m => m.Question), quiz.Questions.Select(q => q.Question));

        store.MarkMyself(quiz.Questions[0].Id, AnswerVerdict.Correct, "it breaks the circle");
        store.MarkMyself(quiz.Questions[1].Id, AnswerVerdict.Wrong);
        Assert.Equal([mistakes[0].Id], notebook.Resolved);
        // It keeps the subject, topic and place it had, though no passage is there to say them.
        Assert.All(notebook.Attempts, attempt => Assert.Equal(("OS", "Deadlock", "Unit 3, page 4"), (attempt.Subject, attempt.MaterialTitle, attempt.SourceLabel)));
        Assert.Equal(["it breaks the circle", ""], notebook.Attempts.Select(attempt => attempt.StudentAnswer));
        var card = Assert.Single(store.Cards());
        Assert.Equal("OS", card.Subject);
        Assert.Equal("Unit 3, page 4", card.SourceLabel);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task AQuizEndedWhileItIsCheckedIsNotMarked()
    {
        using var folder = new TempFolder();
        var notebook = new Notebook();
        PracticeStore? store = null;
        store = OpenWith(folder, new AnsweringModel((_, _) => { store!.EndQuiz(); return "VERDICT: WRONG\nFEEDBACK: No."; }), notebook);
        store.StartMistakeQuiz([Mistake("What is hold and wait?")]);
        await store.CheckAnswerAsync(store.Quiz!.Questions[0].Id, "holding");
        Assert.Null(store.Quiz);
        Assert.Empty(notebook.Attempts);
        Assert.Empty(store.Cards());
    }

    [Fact]
    public async Task TheServersOwnSentenceIsShown()
    {
        using var folder = new TempFolder();
        var store = OpenWith(folder, new AnsweringModel((_, _) => throw new CloudAnswerException(HttpStatusCode.TooManyRequests, "Today's limit is used up.")), new Notebook());
        store.StartMistakeQuiz([Mistake("What is hold and wait?")]);
        await store.CheckAnswerAsync(store.Quiz!.Questions[0].Id, "holding");
        Assert.Equal("Today's limit is used up.", store.ErrorText);
        Assert.False(store.IsWorking);
    }

    // ---------------------------------------------------------------- teach-back

    private const string Review = "RIGHT: They wait on each other.\nMISSING: Hold and wait.\nWRONG: It is not a crash.\nASK: Why order resources? || It breaks circular wait.\nASK: What if one is freed? || The cycle breaks.";
    private const string Explanation = "Two processes wait on each other and nothing moves any more.";

    [Fact]
    public async Task TeachBackShowsTheGapsAndKeepsThem()
    {
        using var folder = new TempFolder();
        var library = new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);
        library.SaveNote("Unit 3", "A deadlock needs mutual exclusion, hold and wait, no preemption and circular wait.");
        var notebook = new Notebook();
        var model = new AnsweringModel((_, _) => Review);
        var store = OpenWith(folder, model, notebook, library, answering => answering ? " as they wrote" : "");

        store.StartTeachBack("", null);
        await store.ReviewExplanationAsync();
        Assert.Equal("Name the topic first.", store.ErrorText);
        store.EditTeachBack("deadlock", "too short");
        await store.ReviewExplanationAsync();
        Assert.StartsWith("Write a little more", store.ErrorText);
        Assert.Empty(model.Requests); // free until there is something to compare

        store.EditTeachBack(" deadlock ", Explanation);
        await store.ReviewExplanationAsync();
        Assert.Null(store.ErrorText);
        var request = Assert.Single(model.Requests);
        Assert.Equal(TeachBackRules.SystemPrompt + " as they wrote", request.SystemPrompt);
        Assert.Contains("hold and wait", request.PassagesText);
        Assert.Equal(TeachBackRules.MaximumOutputTokens, request.MaximumOutputTokens);
        var session = Assert.IsType<TeachBackSession>(store.TeachBack);
        Assert.Equal(["Hold and wait."], session.Review!.Missing);
        Assert.True(session.CostRupees > 0);
        var attempt = Assert.Single(notebook.Attempts);
        Assert.Equal("Explain deadlock", attempt.Question);
        Assert.Equal("Hold and wait. It is not a crash.", attempt.Expected);
        Assert.Equal(Explanation, attempt.StudentAnswer);
        Assert.Equal(AnswerVerdict.Partly, attempt.Verdict);
        Assert.Equal(("Notes", "Unit 3"), (attempt.Subject, attempt.MaterialTitle));
    }

    [Fact]
    public async Task FollowUpsAreMarkedOnceAndAMissedOneBecomesACard()
    {
        using var folder = new TempFolder();
        var notebook = new Notebook();
        var store = OpenWith(folder, new AnsweringModel((_, _) => Review), notebook);
        store.MarkFollowUp(0, AnswerVerdict.Wrong); // nothing to mark yet
        store.StartTeachBack("deadlock", "OS");
        store.EditTeachBack("deadlock", Explanation);
        await store.ReviewExplanationAsync();
        Assert.Empty(store.TeachBack!.Sources); // an empty library is no reason not to compare
        store.SetFollowUpAnswer(0, "no idea");
        store.MarkFollowUp(0, AnswerVerdict.Wrong);
        store.MarkFollowUp(0, AnswerVerdict.Correct);
        store.MarkFollowUp(1, AnswerVerdict.Correct);
        store.MarkFollowUp(2, AnswerVerdict.Correct); // there are only two
        store.MarkFollowUp(-1, AnswerVerdict.Correct);

        Assert.Equal(AnswerVerdict.Wrong, store.TeachBack!.FollowUpMarks[0]);
        Assert.Equal(["Explain deadlock", "Why order resources?", "What if one is freed?"], notebook.Attempts.Select(a => a.Question));
        Assert.Equal("no idea", notebook.Attempts[1].StudentAnswer);
        var card = Assert.Single(store.Cards());
        Assert.Equal(("Why order resources?", "It breaks circular wait.", "OS"), (card.Front, card.Back, card.Subject));

        // Explaining it again starts from an empty page.
        store.StartTeachBack("deadlock", "OS");
        Assert.Null(store.TeachBack!.Review);
        Assert.Equal("", store.TeachBack.Explanation);
        store.EndTeachBack();
        Assert.Null(store.TeachBack);
    }

    [Fact]
    public async Task AReplyForAnEarlierTopicIsLeftOut()
    {
        using var folder = new TempFolder();
        var notebook = new Notebook();
        PracticeStore? store = null;
        store = OpenWith(folder, new AnsweringModel((_, _) => { store!.StartTeachBack("deadlock", null); return Review; }), notebook);
        store.StartTeachBack("deadlock", null);
        store.EditTeachBack("deadlock", Explanation);
        await store.ReviewExplanationAsync();
        Assert.Null(store.TeachBack!.Review);
        Assert.Empty(notebook.Attempts);

        var unclear = OpenWith(folder, new AnsweringModel((_, _) => "Looks fine to me."), notebook);
        unclear.StartTeachBack("deadlock", null);
        unclear.EditTeachBack("deadlock", Explanation);
        await unclear.ReviewExplanationAsync();
        Assert.Equal("Thambi's reply couldn't be read. Try once more.", unclear.ErrorText);
        Assert.Equal(Explanation, unclear.TeachBack!.Explanation); // nothing has to be typed again
        Assert.True(unclear.TeachBack.CostRupees > 0);
    }
}
