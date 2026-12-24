using Thambi.Core.Planner;
using Thambi.Core.Practice;

namespace Thambi.Core.Study;

/// <summary>One answered question (StudyAttempt in StudyInsights.swift).</summary>
public sealed record StudyAttempt
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public required string Subject { get; init; }
    /// <summary>The unit of the student's plan it belongs to, else the material it came from.</summary>
    public required string Topic { get; init; }
    public required string Question { get; init; }
    public required string Expected { get; init; }
    public required string StudentAnswer { get; init; }
    public required AnswerVerdict Verdict { get; init; }
    public string? SourceLabel { get; init; }
    /// <summary>"I'm sure" before checking: a confident miss is worth the most attention.</summary>
    public bool WasSure { get; init; }
    /// <summary>Set when the student answered it correctly later, or ticked it off in the notebook.</summary>
    public bool IsResolved { get; init; }
}

/// <summary>A topic with misses. <see cref="Weakness"/> goes from 0 (strong) to 1 (weak).</summary>
public sealed record WeakTopic(string Subject, string Topic, int Attempts, double Misses, double Weakness)
{
    public int PercentRight => Attempts == 0 ? 100 : (int)Math.Round((1 - Misses / Attempts) * 100, MidpointRounding.AwayFromZero);
}

/// <summary>Flashcards of one topic forgotten in review.</summary>
public readonly record struct TopicLapses(string Subject, string Topic, int Count);

/// <summary>What to do next on the Today page.</summary>
public abstract record StudySuggestion
{
    public sealed record Review(int Count) : StudySuggestion;
    public sealed record WeakTopic(string Subject, string Topic) : StudySuggestion;
    public sealed record Quiz(string Subject) : StudySuggestion;
    public sealed record AddMaterials : StudySuggestion;
}

/// <summary>
/// What the student's own answers say (StudyInsights.swift): which topics go wrong most, the
/// mistakes worth looking at again, what to study today. All of it is worked out on this PC from
/// quiz, teach-back and flashcard history.
/// </summary>
public static class StudyInsights
{
    public const int MaximumAttempts = 2_000;
    /// <summary>An answer from three weeks ago counts half as much as one from today.</summary>
    public const double HalfLifeDays = 21;
    public const int MinimumAttempts = 2;

    /// <summary>How much of a miss an answer was: 0, a half or 1.</summary>
    public static double Miss(this AnswerVerdict verdict) => verdict switch
    {
        AnswerVerdict.Correct => 0,
        AnswerVerdict.Partly => 0.5,
        _ => 1,
    };

    private sealed class Tally
    {
        public int Attempts;
        public double Misses, Weight, WeightedMisses;
    }

    /// <summary>Topics ordered weakest first. Cards forgotten in review count as misses of their material.</summary>
    public static IReadOnlyList<WeakTopic> WeakTopics(IReadOnlyList<StudyAttempt> attempts, DateTimeOffset now,
        IReadOnlyList<TopicLapses>? lapses = null, string? subject = null)
    {
        var tallies = new Dictionary<(string Subject, string Topic), Tally>();
        Tally Of(string inSubject, string topic)
        {
            if (!tallies.TryGetValue((inSubject, topic), out var tally)) tallies[(inSubject, topic)] = tally = new Tally();
            return tally;
        }
        foreach (var attempt in attempts.Where(a => subject is null || a.Subject == subject))
        {
            // A clock that was set back leaves answers in the future; they count as today's.
            var age = Math.Max(0, (now - attempt.At).TotalDays);
            var weight = Math.Pow(0.5, age / HalfLifeDays);
            var miss = attempt.Verdict.Miss();
            var tally = Of(attempt.Subject, attempt.Topic);
            tally.Attempts++;
            tally.Misses += miss;
            tally.Weight += weight;
            tally.WeightedMisses += weight * miss * (attempt.WasSure && miss > 0 ? 1.25 : 1);
        }
        foreach (var lapse in (lapses ?? []).Where(l => l.Count > 0 && (subject is null || l.Subject == subject)))
        {
            var tally = Of(lapse.Subject, lapse.Topic);
            tally.Attempts += lapse.Count;
            tally.Misses += lapse.Count;
            tally.Weight += lapse.Count;
            tally.WeightedMisses += lapse.Count;
        }
        return tallies
            .Where(entry => entry.Value.Attempts >= MinimumAttempts && entry.Value.Misses > 0)
            // One gentle prior answer each way, so two unlucky answers don't outrank twenty.
            .Select(entry => new WeakTopic(entry.Key.Subject, entry.Key.Topic, entry.Value.Attempts, entry.Value.Misses,
                Math.Min(1, (entry.Value.WeightedMisses + 0.5) / (entry.Value.Weight + 1))))
            .OrderByDescending(t => t.Weakness).ThenByDescending(t => t.Attempts)
            .ThenBy(t => t.Topic, StringComparer.Ordinal).ThenBy(t => t.Subject, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Wrong and half-right answers not yet put right, newest first; the same question once.</summary>
    public static IReadOnlyList<StudyAttempt> Mistakes(IReadOnlyList<StudyAttempt> attempts, string? subject = null)
    {
        var seen = new HashSet<(string, string)>();
        return attempts.OrderByDescending(a => a.At)
            .Where(a => subject is null || a.Subject == subject)
            // The newest answer decides: answered right since, it is no longer a mistake.
            .Where(a => seen.Add((a.Subject, ReadableText.Comparable(a.Question))))
            .Where(a => a.Verdict != AnswerVerdict.Correct && !a.IsResolved)
            .ToArray();
    }

    /// <summary>The same question of the same subject, however its letters are written.</summary>
    public static bool IsSameQuestion(StudyAttempt a, StudyAttempt b) =>
        a.Subject == b.Subject && ReadableText.Comparable(a.Question) == ReadableText.Comparable(b.Question);

    /// <summary>The plan unit a question belongs to, by shared words; else the fallback (its material).</summary>
    public static string TopicOf(string question, IReadOnlyList<string> units, string fallback) =>
        units.Count == 0 ? fallback : StudyUnits.MatchByWords([new RepeatedQuestion { Text = question, AskedCount = 1 }], units)[0].Unit ?? fallback;

    /// <summary>What to do next, most useful first.</summary>
    public static IReadOnlyList<StudySuggestion> Suggestions(int dueCards, IReadOnlyList<WeakTopic> weak, IReadOnlyList<string> subjects,
        IReadOnlyDictionary<string, DateTimeOffset> lastPractised)
    {
        if (subjects.Count == 0 && dueCards <= 0) return [new StudySuggestion.AddMaterials()];
        var result = new List<StudySuggestion>();
        if (dueCards > 0) result.Add(new StudySuggestion.Review(dueCards));
        if (weak.Count > 0 && weak[0].Weakness >= 0.35) result.Add(new StudySuggestion.WeakTopic(weak[0].Subject, weak[0].Topic));
        // The subject practised longest ago (or never) gets the quiz.
        var stale = subjects.OrderBy(s => lastPractised.TryGetValue(s, out var at) ? at : DateTimeOffset.MinValue)
            .ThenBy(s => s, StringComparer.Ordinal).FirstOrDefault();
        if (stale is not null) result.Add(new StudySuggestion.Quiz(stale));
        return result;
    }

    /// <summary>Right answers out of all, over the last <paramref name="days"/> days.</summary>
    public static (int Right, int Total) Accuracy(IReadOnlyList<StudyAttempt> attempts, int days, DateTimeOffset now)
    {
        var recent = attempts.Where(a => (now - a.At).TotalDays < days).ToArray();
        return (recent.Count(a => a.Verdict == AnswerVerdict.Correct), recent.Length);
    }
}
