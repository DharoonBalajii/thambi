using System.Globalization;
using System.Text;

namespace Thambi.Core.Planner;

public enum PlanTaskKind { Learn, Revise, Papers, FullRevision }

public sealed record PlanTask(PlanTaskKind Kind, string? Unit = null)
{
    public string Title => Kind switch
    {
        PlanTaskKind.Learn => $"Learn {Unit}",
        PlanTaskKind.Revise => $"Revise {Unit}",
        PlanTaskKind.Papers => "Previous-year questions",
        _ => "Revise everything",
    };

    /// <summary>Stable per day, so ticks survive a rebuilt plan with the same tasks. Same text as the Mac ("2026-11-20|learn|Unit 1").</summary>
    public string IdOn(string dayKey) => $"{dayKey}|{RawKind(Kind)}|{Unit}";

    /// <summary>The Mac's raw values: learn, revise, papers, fullRevision.</summary>
    public static string RawKind(PlanTaskKind kind) => kind switch
    {
        PlanTaskKind.Learn => "learn",
        PlanTaskKind.Revise => "revise",
        PlanTaskKind.Papers => "papers",
        _ => "fullRevision",
    };

    public static PlanTaskKind? KindFromRaw(string raw) => raw switch
    {
        "learn" => PlanTaskKind.Learn,
        "revise" => PlanTaskKind.Revise,
        "papers" => PlanTaskKind.Papers,
        "fullRevision" => PlanTaskKind.FullRevision,
        _ => null,
    };
}

public sealed record PlanDay(DateOnly Date, IReadOnlyList<PlanTask> Tasks)
{
    public string Key => StudyDay.Key(Date);
}

public readonly record struct WeightedUnit(string Name, int Weight);

/// <summary>
/// A plan from today to the day before the exam (StudyPlanBuilder in StudyPlanner.swift): units
/// learned in order over about 60% of the days with heavier ones given more, each revised 1, 3 and
/// 7 days later, and the last 15% of days for full revision with papers.
/// </summary>
public static class StudyPlanBuilder
{
    private static readonly int[] RevisionGaps = [1, 3, 7];

    public static IReadOnlyList<PlanDay> Plan(IReadOnlyList<WeightedUnit> units, DateOnly today, DateOnly examDate)
    {
        var dayCount = StudyDay.DaysBetween(today, examDate);
        if (dayCount < 1 || units.Count == 0) return [];
        var tasks = Enumerable.Range(0, dayCount).Select(_ => new List<PlanTask>()).ToArray();

        var finalDays = dayCount >= 4 ? FinalDays(dayCount) : dayCount >= 2 ? 1 : 0;
        var learningDays = Math.Max(1, Math.Min(dayCount - finalDays, (int)Math.Ceiling(dayCount * 0.6)));

        var maxWeight = Math.Max(1, units.Max(u => u.Weight));
        var anyWeight = units.Any(u => u.Weight > 0) ? 1 : 0;
        var shares = units.Select(u => 1.0 + 2.0 * u.Weight / maxWeight * anyWeight).ToArray();
        var total = shares.Sum();
        var cursor = 0.0;
        var learnedOn = new List<(string Unit, int Day)>();
        for (var i = 0; i < units.Count; i++)
        {
            var startDay = (int)(cursor / total * learningDays);
            cursor += shares[i];
            var endDay = Math.Max(startDay + 1, (int)Math.Round(cursor / total * learningDays, MidpointRounding.AwayFromZero));
            for (var day = startDay; day < Math.Min(endDay, learningDays); day++)
            {
                var task = new PlanTask(PlanTaskKind.Learn, units[i].Name);
                if (!tasks[day].Contains(task)) tasks[day].Add(task);
            }
            learnedOn.Add((units[i].Name, Math.Min(endDay, learningDays) - 1));
        }

        var lastRevisionDay = dayCount - finalDays - 1;
        foreach (var (unit, day) in learnedOn)
            foreach (var gap in RevisionGaps)
                if (day + gap <= lastRevisionDay) tasks[day + gap].Add(new PlanTask(PlanTaskKind.Revise, unit));

        for (var day = dayCount - finalDays; day < dayCount; day++)
            tasks[day] = [new PlanTask(PlanTaskKind.FullRevision), new PlanTask(PlanTaskKind.Papers)];
        // With one day left there is no final stretch; revise what there is.
        if (finalDays == 0 && dayCount == 1) tasks[0].Add(new PlanTask(PlanTaskKind.Papers));

        return tasks.Select((list, offset) => new PlanDay(today.AddDays(offset), list)).ToArray();
    }

    internal static int FinalDays(int dayCount) => Math.Max(1, (int)Math.Round(dayCount * 0.15, MidpointRounding.AwayFromZero));
}

/// <summary>Keeping to a plan (StudyPlanProgress in StudyPlanner.swift).</summary>
public static class StudyPlanProgress
{
    public static IReadOnlyList<(PlanDay Day, PlanTask Task)> Missed(IReadOnlyList<PlanDay> days, IReadOnlySet<string> done, DateOnly today) =>
        days.Where(d => d.Date < today).SelectMany(d => d.Tasks.Where(t => !done.Contains(t.IdOn(d.Key))).Select(t => (d, t))).ToArray();

    /// <summary>Units whose every "learn" task was ticked.</summary>
    public static IReadOnlySet<string> LearnedUnits(IReadOnlyList<PlanDay> days, IReadOnlySet<string> done) =>
        days.SelectMany(d => d.Tasks.Where(t => t.Kind == PlanTaskKind.Learn && t.Unit is not null).Select(t => (t.Unit, Done: done.Contains(t.IdOn(d.Key)))))
            .GroupBy(x => x.Unit!).Where(g => g.All(x => x.Done)).Select(g => g.Key).ToHashSet();

    /// <summary>A new plan from today for what is left. Units already learned are revised once, on the lightest days.</summary>
    public static IReadOnlyList<PlanDay> CatchUp(IReadOnlyList<WeightedUnit> units, IReadOnlySet<string> learned, DateOnly today, DateOnly examDate)
    {
        var dayCount = StudyDay.DaysBetween(today, examDate);
        if (dayCount < 1 || units.Count == 0) return [];
        var left = units.Where(u => !learned.Contains(u.Name)).ToArray();
        var days = (left.Length > 0
            ? StudyPlanBuilder.Plan(left, today, examDate)
            : Enumerable.Range(0, dayCount).Select(offset => new PlanDay(today.AddDays(offset),
                offset >= dayCount - StudyPlanBuilder.FinalDays(dayCount) ? [new PlanTask(PlanTaskKind.FullRevision), new PlanTask(PlanTaskKind.Papers)] : [])))
            .ToArray();
        var open = Enumerable.Range(0, days.Length).Where(i => days[i].Tasks.All(t => t.Kind != PlanTaskKind.FullRevision)).ToArray();
        var slots = open.Length > 0 ? open : Enumerable.Range(0, days.Length).ToArray();
        foreach (var unit in units.Where(u => learned.Contains(u.Name)))
        {
            var index = slots.MinBy(i => (days[i].Tasks.Count, i));
            var task = new PlanTask(PlanTaskKind.Revise, unit.Name);
            if (!days[index].Tasks.Contains(task)) days[index] = days[index] with { Tasks = [.. days[index].Tasks, task] };
        }
        return days;
    }

    /// <summary>The plan as a calendar file (.ics): one all-day event per study day, and the exam.</summary>
    public static string CalendarFile(string subject, IReadOnlyList<PlanDay> days, DateOnly examDate, DateTimeOffset stamp)
    {
        var lines = new List<string> { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//Thambi//Study plan//EN", "CALSCALE:GREGORIAN" };
        var slug = new string(subject.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).Take(30).ToArray());
        void Event(string id, DateOnly date, string title) => lines.AddRange(
        [
            "BEGIN:VEVENT", $"UID:{id}@thambi.local", $"DTSTAMP:{stamp.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}",
            $"DTSTART;VALUE=DATE:{Compact(date)}", $"DTEND;VALUE=DATE:{Compact(date.AddDays(1))}", $"SUMMARY:{Escaped(title)}", "END:VEVENT",
        ]);
        foreach (var day in days.Where(d => d.Tasks.Count > 0))
            Event($"plan-{slug}-{day.Key}", day.Date, $"{subject}: " + string.Join(", ", day.Tasks.Select(t => t.Title)));
        Event($"exam-{slug}-{StudyDay.Key(examDate)}", examDate, $"{subject} exam");
        lines.Add("END:VCALENDAR");
        return string.Join("\r\n", lines.Select(Folded)) + "\r\n";
    }

    private static string Compact(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Escaped(string text) =>
        text.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");

    /// <summary>Lines in a calendar file are at most 75 bytes; longer ones continue after a space.</summary>
    private static string Folded(string line)
    {
        var result = new StringBuilder();
        var width = 0;
        var elements = StringInfo.GetTextElementEnumerator(line);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            var bytes = Encoding.UTF8.GetByteCount(element);
            if (width + bytes > 73) { result.Append("\r\n "); width = 1; }
            result.Append(element);
            width += bytes;
        }
        return result.ToString();
    }
}
