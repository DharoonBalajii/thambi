using System.Globalization;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

public class TodayWordsTests
{
    [Theory]
    [InlineData(0, "Good evening")]
    [InlineData(3, "Good evening")]
    [InlineData(4, "Good morning")]
    [InlineData(11, "Good morning")]
    [InlineData(12, "Good afternoon")]
    [InlineData(16, "Good afternoon")]
    [InlineData(17, "Good evening")]
    [InlineData(23, "Good evening")]
    public void TheGreeting_GoesByTheHour(int hour, string greeting) => Assert.Equal(greeting, TodayWords.Greeting(hour));

    [Theory]
    [InlineData(0, "Friday 25 December")]
    [InlineData(1, "Friday 25 December")]
    [InlineData(2, "Friday 25 December. 2 days in a row.")]
    public void AStreak_IsNamedFromTheSecondDay_AndItsEndNever(int streak, string line) =>
        Assert.Equal(line, TodayWords.Subtitle(new DateOnly(2026, 12, 25), streak, CultureInfo.InvariantCulture));

    [Fact]
    public void EachSuggestion_HasItsWordsAndItsPrice()
    {
        Assert.Equal(new TodayStep("Review 1 card", "Free. They are due just before you would forget them.", "Review"), TodayWords.Step(new StudySuggestion.Review(1)));
        Assert.Equal("Review 12 cards", TodayWords.Step(new StudySuggestion.Review(12)).Title);
        Assert.Equal("Explain Paging back", TodayWords.Step(new StudySuggestion.WeakTopic("OS", "Paging")).Title);
        Assert.Contains("₹0.05", TodayWords.Step(new StudySuggestion.Quiz("OS")).Detail);
        Assert.Equal("Add", TodayWords.Step(new StudySuggestion.AddMaterials()).Button);
    }

    [Fact]
    public void Days_AreSaidAsPeopleSayThem()
    {
        Assert.Equal(["today", "tomorrow", "2 days"], new[] { 0, 1, 2 }.Select(TodayWords.In));
        Assert.Equal(["today", "yesterday", "2 days ago"], new[] { 0, 1, 2 }.Select(TodayWords.Ago));
    }

    [Fact]
    public void TheWeek_IsLeftOutUntilThereIsSomething()
    {
        Assert.Null(TodayWords.Week(0, 0, 0, 0));
        Assert.Equal("1 h 15 min of focus, 0 answered.", TodayWords.Week(75, 0, 0, 0));
        Assert.Equal("0 min of focus, 9 answered, 3 of 4 quiz answers right.", TodayWords.Week(0, 9, 3, 4));
    }

    [Theory]
    [InlineData(1500, "Focus session, 25 minutes left")]
    [InlineData(61, "Focus session, 2 minutes left")]
    [InlineData(60, "Focus session, 1 minute left")]
    [InlineData(0, "Focus session, 0 minutes left")]
    public void TheClock_IsReadInMinutes(int seconds, string words) => Assert.Equal(words, TodayWords.TimeLeft(seconds));

    [Fact]
    public void TheEndOfASession_AsksForABreak() => Assert.Equal("25 minutes done. Take a short break.", TodayWords.FocusDone(25));
}
