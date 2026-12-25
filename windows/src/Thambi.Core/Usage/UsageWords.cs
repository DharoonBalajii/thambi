using System.Globalization;
using Thambi.Core.Ai;

namespace Thambi.Core.Usage;

/// <summary>The words and numbers of the Usage page (AdminPage.swift), so that the picture, the table and Narrator say the same.</summary>
public static class UsageWords
{
    /// <summary>The periods to choose from, in days. More than <see cref="ThambiUsage.KeptDays"/> is not kept.</summary>
    public static readonly IReadOnlyList<int> Periods = [7, 30, ThambiUsage.KeptDays];
    public const int UsualPeriod = 30;

    public static string Answers(int count) => $"{count} {(count == 1 ? "answer" : "answers")}";

    /// <summary>"₹0" when nothing was asked, where the usual label would say "less than".</summary>
    public static string Cost(double rupees, int answers) => answers == 0 && rupees < 0.01 ? "₹0" : StudyCost.Label(rupees);

    /// <summary>Follows the sum: "₹1.20" "spent on 12 answers in the last 30 days".</summary>
    public static string Spent(int answers, int days) => $"spent on {Answers(answers)} in the last {days} days";

    public static string Today(UsageDay today) => today.Answers == 0 && today.Failures == 0 ? "Nothing asked yet today." : $"Today: {Day(today)}.";

    /// <summary>"5 answers, 1 failed, ₹0.12".</summary>
    public static string Day(UsageDay day) =>
        $"{Answers(day.Answers)}{(day.Failures > 0 ? $", {day.Failures} failed" : "")}, {Cost(day.Rupees, day.Answers)}";

    public static string Percent(double share) => Math.Round(share * 100, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";

    public static string Seconds(double seconds) => seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    /// <summary>"0 KB", "12 KB", "3.4 MB", "1.2 GB", counted as the Explorer does.</summary>
    public static string Size(long bytes)
    {
        const long Kilo = 1024, Mega = Kilo * 1024, Giga = Mega * 1024;
        return bytes switch
        {
            <= 0 => "0 KB",
            < Mega => $"{(bytes + Kilo - 1) / Kilo} KB",
            < Giga => ((double)bytes / Mega).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
            _ => ((double)bytes / Giga).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
        };
    }
}
