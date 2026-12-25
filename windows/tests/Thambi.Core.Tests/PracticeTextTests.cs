using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

public class PracticeTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 21, 0, 0, TimeSpan.FromHours(5.5));

    private static StudyCard Card(string front, string back = "answer", string subject = "Operating Systems", TimeSpan due = default) =>
        new() { Front = front, Back = back, Subject = subject, Due = Now + due };

    private static StudyMaterial Material(string title, string subject = "Operating Systems") =>
        new() { Id = Guid.NewGuid(), Title = title, Subject = subject, Kind = MaterialKind.Pdf, SourcePath = $@"C:\Study\{title}.pdf" };

    private static StudyAttempt Attempt(string topic, string? label, AnswerVerdict verdict = AnswerVerdict.Wrong) =>
        new() { Subject = "Operating Systems", Topic = topic, Question = "q", Expected = "a", StudentAnswer = "", Verdict = verdict, SourceLabel = label };

    private static (Guid, int?)? Place(StudyMaterial material, int? page) => (material.Id, page);

    [Fact]
    public void TheSentences_CountInWords()
    {
        Assert.Equal("3 day streak. 1 card due in all subjects. Reviewing is free.", PracticeText.Subtitle(1, "all subjects", 3));
        Assert.Equal("Nothing due in Physics. Reviewing is free.", PracticeText.Subtitle(0, "Physics", 0));
        Assert.Equal(["No cards due", "Review 5 due"], new[] { 0, 5 }.Select(PracticeText.ReviewTitle));
        Assert.Equal(["Mistake notebook", "1 mistake to put right", "2 mistakes to put right"], new[] { 0, 1, 2 }.Select(PracticeText.MistakesTitle));
        Assert.Equal(["Nothing is due.", "Done. 1 card reviewed.", "Done. 4 cards reviewed."], new[] { 0, 1, 4 }.Select(PracticeText.Reviewed));
        Assert.Equal(["right", "right, and 1 partly right"], new[] { 0, 1 }.Select(PracticeText.Score));
        Assert.Null(PracticeText.AddedCards(0));
        Assert.StartsWith("1 question you missed is now", PracticeText.AddedCards(1));
        Assert.StartsWith("2 questions you missed are now", PracticeText.AddedCards(2));
    }

    [Theory]
    [InlineData(0, "due now")]
    [InlineData(-50, "due now")]
    [InlineData(2, "today")]
    [InlineData(4, "tomorrow")] // past midnight, though only four hours away
    [InlineData(27, "in 2 days")]
    [InlineData(96, "in 4 days")]
    public void WhenACardComesBack_IsSaidInCalendarDays(int hours, string label)
    {
        Assert.Equal(label, PracticeText.Due(Card("q", due: TimeSpan.FromHours(hours)), Now));
        // Files keep the time in UTC. The day is still the student's.
        var stored = Card("q") with { Due = (Now + TimeSpan.FromHours(hours)).ToUniversalTime() };
        Assert.Equal(label, PracticeText.Due(stored, Now));
    }

    [Fact]
    public void Searching_FindsEveryWordOnEitherSide()
    {
        var cards = new[] { Card("What is a deadlock?", "A cycle of waiting", due: TimeSpan.FromDays(3)), Card("What is a page fault?", "A page that is not in memory"), Card("Ohm's law", "V = IR", "Physics") };
        Assert.Equal(["What is a deadlock?"], PracticeText.Search(cards, "waiting DEADLOCK").Select(c => c.Front));
        Assert.Equal(["Ohm's law"], PracticeText.Search(cards, "physics").Select(c => c.Front));
        Assert.Empty(PracticeText.Search(cards, "deadlock memory"));
        Assert.Equal("What is a deadlock?", PracticeText.Search(cards, " ").Last().Front); // the last one due
    }

    [Fact]
    public void ALabel_LeadsBackToItsPage()
    {
        var galvin = Material("Galvin");
        var odd = Material("Notes, page 2");
        StudyMaterial[] materials = [Material("Galvin", "Physics"), galvin, odd];
        Assert.Equal(Place(galvin, 412), PracticeText.PlaceOf("Galvin, page 412", "Operating Systems", materials));
        Assert.Equal(Place(galvin, null), PracticeText.PlaceOf("Galvin", "Operating Systems", materials));
        Assert.Equal(Place(odd, null), PracticeText.PlaceOf("Notes, page 2", "Operating Systems", materials));
        Assert.Equal(Place(odd, 7), PracticeText.PlaceOf("Notes, page 2, page 7", "Operating Systems", materials));
        Assert.Null(PracticeText.PlaceOf("Silberschatz, page 3", "Operating Systems", materials));
        Assert.Null(PracticeText.PlaceOf("Galvin, page 0", "Operating Systems", materials));
        Assert.Null(PracticeText.PlaceOf(null, "Operating Systems", materials));
    }

    [Fact]
    public void AWeakTopic_IsReadAgainWhereItWasMissedLast()
    {
        var galvin = Material("Galvin");
        var topic = new WeakTopic("Operating Systems", "Deadlock", 3, 2, 0.7);
        StudyAttempt[] attempts =
        [
            Attempt("Deadlock", "Galvin, page 10"), Attempt("Deadlock", "Galvin, page 12"), Attempt("Deadlock", "Gone, page 1"),
            Attempt("Paging", "Galvin, page 50"), Attempt("Deadlock", "Galvin, page 99", AnswerVerdict.Correct),
        ];
        Assert.Equal(Place(galvin, 12), PracticeText.SourceOf(topic, attempts, [galvin]));
        Assert.Null(PracticeText.SourceOf(topic, [], [galvin]));
        Assert.Equal(Place(galvin, null), PracticeText.SourceOf(topic with { Topic = "Galvin" }, [], [galvin]));
    }
}
