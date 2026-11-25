using System.Globalization;

namespace Thambi.Core.Planner;

/// <summary>One key per calendar day ("2026-11-17"), in the PC's own time zone.</summary>
public static class StudyDay
{
    public static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly? FromKey(string key) =>
        DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    public static int DaysBetween(DateOnly from, DateOnly to) => to.DayNumber - from.DayNumber;
}

public static class StudyStreak
{
    /// <summary>
    /// Days in a row with some study, counting back from today (or from yesterday, so a streak
    /// isn't lost before today's study is done), and the longest run ever.
    /// </summary>
    public static (int Current, int Longest) Compute(IReadOnlySet<string> activeDays, DateOnly today)
    {
        var current = 0;
        var offset = activeDays.Contains(StudyDay.Key(today)) ? 0 : 1;
        while (activeDays.Contains(StudyDay.Key(today.AddDays(-offset)))) { current++; offset++; }

        int longest = 0, run = 0;
        DateOnly? previous = null;
        foreach (var day in activeDays.Select(StudyDay.FromKey).OfType<DateOnly>().Order())
        {
            run = previous is { } last && StudyDay.DaysBetween(last, day) == 1 ? run + 1 : 1;
            longest = Math.Max(longest, run);
            previous = day;
        }
        return (current, Math.Max(longest, current));
    }
}

public static class StudyTimerRules
{
    public static readonly IReadOnlyList<int> FocusChoices = [15, 25, 45, 60];

    /// <summary>"24:59", "1:00:00".</summary>
    public static string ClockLabel(int seconds)
    {
        var s = Math.Max(0, seconds);
        return s >= 3600 ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    /// <summary>"45 min", "1 h 20 min".</summary>
    public static string DurationLabel(int minutes) =>
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
}
