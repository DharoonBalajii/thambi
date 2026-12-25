using Thambi.Core.Library;
using Thambi.Core.Planner;
using Thambi.Core.Study;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

/// <summary>
/// Everything the Today page shows, read from the stores in one go and away from the window
/// (TodayPage.swift). Reading it asks nobody anything: the AI is not involved.
/// </summary>
public sealed record TodayOverview
{
    public required DateOnly Day { get; init; }
    public required int Streak { get; init; }
    public required int MinutesToday { get; init; }
    /// <summary>The subjects with files of the student's own. Notes alone are not something to be quizzed on.</summary>
    public required IReadOnlyList<string> Subjects { get; init; }
    public required bool HasSample { get; init; }
    public required bool ShowsGuide { get; init; }
    public required bool DidAsk { get; init; }
    public required bool DidQuiz { get; init; }
    public required int DueCards { get; init; }
    /// <summary>What to do next, most useful first.</summary>
    public required IReadOnlyList<StudySuggestion> Suggestions { get; init; }
    public required IReadOnlyList<TodayTask> Tasks { get; init; }
    /// <summary>The next exams, soonest first.</summary>
    public required IReadOnlyList<(string Subject, int Days)> Exams { get; init; }
    public required (string Subject, int DaysAgo)? LastStudied { get; init; }
    /// <summary>The last seven days, today last.</summary>
    public required IReadOnlyList<StudyDayCount> Week { get; init; }
    public required (int Right, int Total) QuizAnswers { get; init; }

    public bool HasMaterials => Subjects.Count > 0;
    public bool HasAnythingToDo => HasMaterials || DueCards > 0 || Tasks.Count > 0 || Exams.Count > 0;

    public static TodayOverview Read(StudyLibraryStore library, PracticeStore practice, PlanStore plans, InsightsStore insights,
        StudyProgressStore progress, ThambiSettings settings, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var subjects = library.Materials.Where(m => m.Kind != MaterialKind.Note).Select(m => m.Subject).Distinct().Order().ToArray();
        var cards = practice.Cards();
        var due = cards.Count(card => card.Due <= now);
        var lastPractised = insights.LastPractised;
        return new TodayOverview
        {
            Day = today,
            Streak = progress.Streak.Current,
            MinutesToday = progress.MinutesToday,
            Subjects = subjects,
            HasSample = subjects.Contains(StudySample.Subject),
            ShowsGuide = StudyGuide.ShouldShow(settings.GuideHidden, subjects.Length > 0, settings.GuideDidAsk, settings.GuideDidQuiz),
            DidAsk = settings.GuideDidAsk,
            DidQuiz = settings.GuideDidQuiz,
            DueCards = due,
            Suggestions = StudyInsights.Suggestions(due, insights.WeakTopics(cards), subjects, lastPractised),
            Tasks = plans.TodaysTasks(),
            Exams = plans.Plans.Where(plan => plan.ExamDate >= today).OrderBy(plan => plan.ExamDate).ThenBy(plan => plan.Subject, StringComparer.CurrentCulture)
                .Take(TodayWords.MostExams).Select(plan => (plan.Subject, StudyDay.DaysBetween(today, plan.ExamDate))).ToArray(),
            LastStudied = Last(cards.Where(card => card.LastReview is not null).Select(card => (card.Subject, At: card.LastReview!.Value))
                .Concat(lastPractised.Select(entry => (entry.Key, entry.Value))), today),
            Week = progress.Days(7),
            QuizAnswers = StudyInsights.Accuracy(insights.Attempts, 7, now),
        };
    }

    private static (string Subject, int DaysAgo)? Last(IEnumerable<(string Subject, DateTimeOffset At)> studied, DateOnly today)
    {
        var last = studied.OrderByDescending(entry => entry.At).Take(1).ToArray();
        return last.Length == 0 ? null : (last[0].Subject, Math.Max(0, StudyDay.DaysBetween(DateOnly.FromDateTime(last[0].At.LocalDateTime), today)));
    }
}
