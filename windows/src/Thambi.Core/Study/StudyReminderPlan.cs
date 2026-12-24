using Thambi.Core.Planner;

namespace Thambi.Core.Study;

/// <summary>One reminder: when it shows and what it says under <see cref="StudyReminderPlan.Title"/>.</summary>
public readonly record struct StudyReminderNote(DateTimeOffset At, string Body);

/// <summary>
/// The daily reminder (StudyReminderPlan in StudyReminder.swift): one a day at the time the student
/// chose, saying how many cards will be due. Off until turned on. A day with nothing due stays quiet.
/// </summary>
public static class StudyReminderPlan
{
    public const string Title = "Time to study";
    /// <summary>Seven in the evening, until the student picks another time.</summary>
    public const int DefaultMinutesOfDay = 19 * 60;
    public const int DaysAhead = 7;

    /// <summary>
    /// The reminders for the next <paramref name="days"/> days: one a day at hour:minute, only when
    /// something is due by then, never in the past.
    /// </summary>
    /// <param name="planTasks">Tasks still to do for each day key ("2026-12-24"), see <see cref="OpenTasks"/>.</param>
    /// <param name="zone">The PC's own time zone unless a test says otherwise.</param>
    public static IReadOnlyList<StudyReminderNote> Upcoming(IReadOnlyList<DateTimeOffset> dueDates, IReadOnlyDictionary<string, int> planTasks,
        int hour, int minute, DateTimeOffset now, int days = DaysAhead, TimeZoneInfo? zone = null)
    {
        var here = zone ?? TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, here).DateTime);
        var reminders = new List<StudyReminderNote>();
        for (var offset = 0; offset < days; offset++)
        {
            var day = today.AddDays(offset);
            var at = TimeOn(day, Math.Clamp(hour, 0, 23), Math.Clamp(minute, 0, 59), here);
            if (at <= now) continue;
            var cards = dueDates.Count(due => due <= at);
            var tasks = planTasks.TryGetValue(StudyDay.Key(day), out var open) ? open : 0;
            var parts = new List<string>();
            if (cards > 0) parts.Add($"{cards} {(cards == 1 ? "card" : "cards")} to review");
            if (tasks > 0) parts.Add($"{tasks} {(tasks == 1 ? "task" : "tasks")} on today's plan");
            if (parts.Count > 0) reminders.Add(new StudyReminderNote(at, string.Join(" and ", parts) + "."));
        }
        return reminders;
    }

    /// <summary>Tasks not ticked yet, for each day, over every plan.</summary>
    public static IReadOnlyDictionary<string, int> OpenTasks(IEnumerable<(IReadOnlyList<PlanDay> Days, IReadOnlySet<string> Done)> plans)
    {
        var tasks = new Dictionary<string, int>();
        foreach (var (days, done) in plans)
            foreach (var day in days)
                tasks[day.Key] = tasks.GetValueOrDefault(day.Key) + day.Tasks.Count(task => !done.Contains(task.IdOn(day.Key)));
        return tasks;
    }

    /// <summary>That time on that day. On the night the clocks change, the first moment that exists.</summary>
    private static DateTimeOffset TimeOn(DateOnly day, int hour, int minute, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(new TimeOnly(hour, minute));
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        // An hour that comes twice: the first one, as on the Mac.
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }
}
