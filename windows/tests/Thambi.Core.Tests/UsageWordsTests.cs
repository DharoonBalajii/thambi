using Thambi.Core.Usage;

namespace Thambi.Core.Tests;

public class UsageWordsTests
{
    private static UsageDay Day(int answers, int failures, double rupees) => new(new DateOnly(2026, 12, 25), answers, failures, 0, rupees);

    [Fact]
    public void ADay_IsSaidInOneLine()
    {
        Assert.Equal("5 answers, 1 failed, ₹0.12", UsageWords.Day(Day(5, 1, 0.12)));
        Assert.Equal("1 answer, under ₹0.01", UsageWords.Day(Day(1, 0, 0.002)));
        Assert.Equal("0 answers, 2 failed, ₹0", UsageWords.Day(Day(0, 2, 0)));
        Assert.Equal("Today: 5 answers, ₹0.12.", UsageWords.Today(Day(5, 0, 0.12)));
        Assert.Equal("Nothing asked yet today.", UsageWords.Today(Day(0, 0, 0)));
    }

    [Theory]
    [InlineData(0.0, 0, "₹0")]
    [InlineData(0.0, 3, "under ₹0.01")]
    [InlineData(1.2, 3, "₹1.20")]
    [InlineData(0.5, 0, "₹0.50")] // a failed answer can cost something too
    public void TheCost_IsNoughtOnlyWhenNothingWasAsked(double rupees, int answers, string label) => Assert.Equal(label, UsageWords.Cost(rupees, answers));

    [Fact]
    public void TheSum_SaysWhatItIsOf()
    {
        Assert.Equal("spent on 1 answer in the last 7 days", UsageWords.Spent(1, 7));
        Assert.Equal("83%", UsageWords.Percent(0.826));
        Assert.Equal("2.3 s", UsageWords.Seconds(2.3));
        Assert.Contains(UsageWords.UsualPeriod, UsageWords.Periods);
        Assert.All(UsageWords.Periods, days => Assert.True(days <= ThambiUsage.KeptDays));
    }

    [Theory]
    [InlineData(0L, "0 KB")]
    [InlineData(1L, "1 KB")]
    [InlineData(12_288L, "12 KB")]
    [InlineData(1_048_576L, "1.0 MB")]
    [InlineData(220_200_960L, "210.0 MB")]
    [InlineData(1_610_612_736L, "1.5 GB")]
    public void Sizes_AreShort(long bytes, string label) => Assert.Equal(label, UsageWords.Size(bytes));
}
