using System.Globalization;
using Thambi.Core.Ai;

namespace Thambi.Core.Study;

/// <summary>
/// What the Skills page says about a routine and about a longer job (SkillsPage.swift): when it runs,
/// how many questions it uses, what that costs. Apart from the page, so that it can be tested.
/// </summary>
public static class SkillWords
{
    /// <summary>So many parts of a job are named before it starts; the rest are counted.</summary>
    public const int NamedParts = 6;

    public static string Questions(int count) => count == 1 ? "1 question" : $"{count} questions";

    /// <summary>"Every day at 7:00 pm, Physics, next today, ₹0.12 so far", or why it is paused.</summary>
    public static string Detail(StudyRoutine routine, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        if (routine.PausedBecause is { } reason) return reason;
        var parts = new List<string> { routine.WhenText };
        if (routine.Subject is { } subject) parts.Add(subject);
        if (routine.IsOn && routine.NextRun(now, zone) is { } next) parts.Add($"next {Day(next, now, zone ?? TimeZoneInfo.Local)}");
        if (routine.SpentRupees > 0) parts.Add($"{StudyCost.Label(routine.SpentRupees)} so far");
        if (routine.FailuresInARow > 0) parts.Add("last run failed");
        return string.Join(", ", parts);
    }

    private static string Day(DateTimeOffset moment, DateTimeOffset now, TimeZoneInfo zone)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
        return (day.DayNumber - DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime).DayNumber) switch
        {
            0 => "today",
            1 => "tomorrow",
            // Thambi speaks English, whatever language Windows is set to.
            _ => $"on {CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(day.DayOfWeek)}",
        };
    }

    /// <summary>How far a job is and what it has cost; for one that stands still also what is left, so that nobody carries on without knowing.</summary>
    public static string Detail(StudyJob job)
    {
        var words = $"{job.DoneCount} of {job.Parts.Count} parts, {(job.SpentRupees > 0 ? StudyCost.Label(job.SpentRupees) : "nothing")} spent.";
        if (job.Message is { Length: > 0 } message) words += $" {message}";
        if (job.State is StudyJobState.Running or StudyJobState.Finished) return words;
        var left = job.Parts.Where(part => part.Result is null).ToArray();
        return left.Length == 0 ? words : $"{words} {Questions(left.Length)} left, about {StudyCost.Label(StudyJob.EstimatedRupees(left))}.";
    }

    // ---- Before a job starts ----

    public static string WhatItDoes(StudyJob job)
    {
        var one = job.Parts.Count == 1;
        return job.Kind == StudyJobKind.RevisionPack
            ? one
                ? "Thambi reads the material and asks the AI for revision notes on it. They become a note."
                : $"Thambi reads the material in {job.Parts.Count} parts and asks the AI for revision notes on each. Everything goes into one note."
            : one
                ? "Thambi asks the AI this question. The answer becomes a note."
                : $"Thambi asks the AI these {job.Parts.Count} questions, one after the other. The answers go into one note.";
    }

    public static string WhatItCosts(StudyJob job) =>
        $"That uses {Questions(job.Parts.Count)} and costs about {StudyCost.Label(StudyJob.EstimatedRupees(job.Parts))}. It stops before passing ₹{job.LimitRupees.ToString("0", CultureInfo.InvariantCulture)}.";

    public static string WhatIsSent(StudyJob job) => job.Kind == StudyJobKind.RevisionPack
        ? "The text of these materials goes to the AI service, part by part."
        : "Each question and the passages found for it go to the AI service.";

    /// <summary>The first parts by name, one on each line, and how many more there are.</summary>
    public static string PartTitles(StudyJob job)
    {
        var titles = job.Parts.Take(NamedParts).Select(part => part.Title).ToList();
        if (job.Parts.Count > NamedParts) titles.Add($"and {job.Parts.Count - NamedParts} more");
        return string.Join('\n', titles);
    }
}
