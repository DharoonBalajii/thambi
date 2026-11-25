using System.Globalization;

namespace Thambi.Core.Practice;

public enum CardOrigin { Material, Quiz, Note, Typed }

public enum CardState { New, Learning, Review, Relearning }

public enum StudyRating { Again = 1, Hard = 2, Good = 3, Easy = 4 }

/// <summary>A flashcard and its place in the schedule (StudyCard in StudyPractice.swift).</summary>
public sealed record StudyCard
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Front { get; init; }
    public required string Back { get; init; }
    public required string Subject { get; init; }
    public Guid? MaterialId { get; init; }
    public string? SourceLabel { get; init; }
    public int? Page { get; init; }
    public CardOrigin Origin { get; init; } = CardOrigin.Material;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

    public CardState State { get; init; } = CardState.New;
    public double Stability { get; init; }
    public double Difficulty { get; init; }
    public DateTimeOffset Due { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? LastReview { get; init; }
    public int ReviewCount { get; init; }
    public int LapseCount { get; init; }
}

/// <summary>
/// FSRS-4.5 with its published default weights, the same schedule as the Mac app: each card keeps a
/// stability (days until recall falls to 90%) and a difficulty (1 to 10). Reviewing never calls the
/// AI service, so it is free.
/// </summary>
public static class Fsrs
{
    private static readonly double[] W =
    [
        0.4872, 1.4003, 3.7145, 13.8206, 5.1618, 1.2298, 0.8975, 0.031,
        1.6474, 0.1367, 1.0461, 2.1072, 0.0793, 0.3246, 1.587, 0.2272, 2.8755,
    ];

    public const double Decay = -0.5;
    public const double Factor = 19.0 / 81.0;
    public const double DesiredRetention = 0.9;
    public const int MaximumIntervalDays = 3 * 365;
    /// <summary>A card you got wrong comes back in the same sitting.</summary>
    public static readonly TimeSpan RelearnDelay = TimeSpan.FromMinutes(10);

    public static string Title(this StudyRating rating) => rating.ToString();

    /// <summary>Chance of recalling a card this many days after the last review.</summary>
    public static double Retrievability(double elapsedDays, double stability) =>
        stability > 0 ? Math.Pow(1 + Factor * Math.Max(0, elapsedDays) / stability, Decay) : 0;

    /// <summary>Days until recall falls to the desired retention. At 90% this equals the stability.</summary>
    public static double IntervalDays(double stability, double retention = DesiredRetention) =>
        stability / Factor * (Math.Pow(retention, 1 / Decay) - 1);

    public static double InitialStability(StudyRating rating) => W[(int)rating - 1];

    public static double InitialDifficulty(StudyRating rating) => ClampDifficulty(W[4] - ((int)rating - 3) * W[5]);

    public static double NextDifficulty(double difficulty, StudyRating rating)
    {
        var changed = difficulty - W[6] * ((int)rating - 3);
        return ClampDifficulty(W[7] * InitialDifficulty(StudyRating.Good) + (1 - W[7]) * changed);
    }

    public static double StabilityAfterRecall(double d, double s, double r, StudyRating rating)
    {
        var hardPenalty = rating == StudyRating.Hard ? W[15] : 1;
        var easyBonus = rating == StudyRating.Easy ? W[16] : 1;
        return s * (Math.Exp(W[8]) * (11 - d) * Math.Pow(s, -W[9]) * (Math.Exp(W[10] * (1 - r)) - 1) * hardPenalty * easyBonus + 1);
    }

    public static double StabilityAfterForgetting(double d, double s, double r) =>
        Math.Min(W[11] * Math.Pow(d, -W[12]) * (Math.Pow(s + 1, W[13]) - 1) * Math.Exp(W[14] * (1 - r)), s);

    private static double ClampDifficulty(double d) => Math.Clamp(d, 1, 10);

    /// <summary>The card after one review.</summary>
    public static StudyCard Review(StudyCard card, StudyRating rating, DateTimeOffset now)
    {
        double stability, difficulty;
        if (card.State == CardState.New || card.Stability <= 0)
        {
            stability = InitialStability(rating);
            difficulty = InitialDifficulty(rating);
        }
        else
        {
            var r = Retrievability(ElapsedDays(card, now), card.Stability);
            difficulty = NextDifficulty(card.Difficulty, rating);
            stability = rating == StudyRating.Again
                ? StabilityAfterForgetting(card.Difficulty, card.Stability, r)
                : StabilityAfterRecall(card.Difficulty, card.Stability, r, rating);
        }
        var next = card with { Stability = Math.Max(0.1, stability), Difficulty = difficulty, LastReview = now, ReviewCount = card.ReviewCount + 1 };
        if (rating == StudyRating.Again)
        {
            return next with
            {
                LapseCount = card.State == CardState.Review ? card.LapseCount + 1 : card.LapseCount,
                State = card.State is CardState.Review or CardState.Relearning ? CardState.Relearning : CardState.Learning,
                Due = now + RelearnDelay,
            };
        }
        return next with { State = CardState.Review, Due = now.AddDays(ScheduledDays(card, rating, now)) };
    }

    /// <summary>Whole days until the next review for each answer, kept in order (Hard, then Good, then Easy).</summary>
    public static int ScheduledDays(StudyCard card, StudyRating rating, DateTimeOffset now)
    {
        int Raw(StudyRating r)
        {
            var stability = card.State == CardState.New || card.Stability <= 0
                ? InitialStability(r)
                : StabilityAfterRecall(card.Difficulty, card.Stability, Retrievability(ElapsedDays(card, now), card.Stability), r);
            return (int)Math.Clamp(Math.Round(IntervalDays(stability), MidpointRounding.AwayFromZero), 1, MaximumIntervalDays);
        }
        var good = Raw(StudyRating.Good);
        return rating switch
        {
            StudyRating.Again => 0,
            StudyRating.Hard => Math.Min(Raw(StudyRating.Hard), good),
            StudyRating.Good => good,
            _ => Math.Max(Raw(StudyRating.Easy), good + 1),
        };
    }

    /// <summary>"10 min", "1 day", "4 days", "3 mo" for the buttons.</summary>
    public static string Label(StudyCard card, StudyRating rating, DateTimeOffset now)
    {
        if (rating == StudyRating.Again) return $"{(int)RelearnDelay.TotalMinutes} min";
        var days = ScheduledDays(card, rating, now);
        if (days < 31) return days == 1 ? "1 day" : $"{days} days";
        if (days < 365) return $"{(int)Math.Round(days / 30.0, MidpointRounding.AwayFromZero)} mo";
        return (days / 365.0).ToString("0.0", CultureInfo.InvariantCulture) + " yr";
    }

    private static double ElapsedDays(StudyCard card, DateTimeOffset now) =>
        card.LastReview is { } last ? (now - last).TotalDays : 0;
}
