using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Practice;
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
}
