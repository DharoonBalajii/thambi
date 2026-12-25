using System.Globalization;
using Thambi.Core.Planner;

namespace Thambi.Core.Study;

/// <summary>One thing to do next: what it is, why, and the button that opens it.</summary>
public sealed record TodayStep(string Title, string Detail, string Button);

/// <summary>
/// The words of the Today page (TodayPage.swift). They count what was done and what is waiting,
/// and never say a word about what was missed.
/// </summary>
public static class TodayWords
{
    /// <summary>How many exams, and friends who are studying, the page names.</summary>
    public const int MostExams = 5;
    public const int MostFriends = 4;

    public static string Greeting(int hour) => hour switch
    {
        >= 4 and < 12 => "Good morning",
        >= 12 and < 17 => "Good afternoon",
        _ => "Good evening",
    };

    /// <summary>"Friday 25 December. 3 days in a row." A streak that ended, or has only begun, is not mentioned.</summary>
    public static string Subtitle(DateOnly today, int streak, CultureInfo? culture = null)
    {
        var date = today.ToString("dddd d MMMM", culture ?? CultureInfo.CurrentCulture);
        return streak > 1 ? $"{date}. {streak} days in a row." : date;
    }

    /// <summary>The quiz only opens here, so its price is said before anything is sent.</summary>
    public static TodayStep Step(StudySuggestion suggestion) => suggestion switch
    {
        StudySuggestion.Review review => new($"Review {review.Count} {(review.Count == 1 ? "card" : "cards")}", "Free. They are due just before you would forget them.", "Review"),
        StudySuggestion.WeakTopic weak => new($"Explain {weak.Topic} back", $"You miss questions on this most in {weak.Subject}. Teaching it shows the gap.", "Explain"),
        StudySuggestion.Quiz quiz => new($"Quiz yourself on {quiz.Subject}", "Five questions from your own materials, about ₹0.05.", "Open quiz"),
        _ => new("Add something you study", "Notes, slides, a textbook or photos of a page.", "Add"),
    };

    /// <summary>When an exam is.</summary>
    public static string In(int days) => days switch
    {
        <= 0 => "today",
        1 => "tomorrow",
        _ => $"{days} days",
    };

    /// <summary>When a subject was studied last.</summary>
    public static string Ago(int days) => days switch
    {
        <= 0 => "today",
        1 => "yesterday",
        _ => $"{days} days ago",
    };

    /// <summary>What the week came to; null when there is nothing to show yet.</summary>
    public static string? Week(int minutes, int answered, int right, int total)
    {
        if (minutes <= 0 && answered <= 0) return null;
        var quiz = total > 0 ? $", {right} of {total} quiz {(total == 1 ? "answer" : "answers")} right" : "";
        return $"{StudyTimerRules.DurationLabel(Math.Max(minutes, 0))} of focus, {answered} answered{quiz}.";
    }

    /// <summary>What a screen reader says for the ring and the clock in it.</summary>
    public static string TimeLeft(int seconds)
    {
        var minutes = (Math.Max(seconds, 0) + 59) / 60;
        return $"Focus session, {minutes} {(minutes == 1 ? "minute" : "minutes")} left";
    }

    public static string FocusDone(int minutes) => $"{minutes} {(minutes == 1 ? "minute" : "minutes")} done. Take a short break.";
}
