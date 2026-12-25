using System.Globalization;
using Thambi.Core.Library;
using Thambi.Core.Planner;
using Thambi.Core.Study;

namespace Thambi.Core.Practice;

/// <summary>What the Practice page says about cards and mistakes (PracticePage.swift), and where in the materials they came from.</summary>
public static class PracticeText
{
    private const string PageMark = ", page ";

    /// <summary>"3 day streak. 5 cards due in Operating Systems. Reviewing is free."</summary>
    /// <param name="scope">A subject, or "all subjects".</param>
    public static string Subtitle(int due, string scope, int streakDays) =>
        (streakDays > 0 ? $"{streakDays} day streak. " : "") + (due == 0 ? $"Nothing due in {scope}." : $"{Number(due, "card")} due in {scope}.") + " Reviewing is free.";

    public static string ReviewTitle(int due) => due == 0 ? "No cards due" : $"Review {due} due";

    public static string MistakesTitle(int count) => count == 0 ? "Mistake notebook" : $"{Number(count, "mistake")} to put right";

    public static string Reviewed(int count) => count == 0 ? "Nothing is due." : $"Done. {Number(count, "card")} reviewed.";

    /// <summary>When a card comes back, in the student's own calendar days: "due now", "today", "tomorrow", "in 4 days".</summary>
    public static string Due(StudyCard card, DateTimeOffset now)
    {
        if (card.Due <= now) return "due now";
        var days = StudyDay.DaysBetween(DateOnly.FromDateTime(now.DateTime), DateOnly.FromDateTime(card.Due.ToOffset(now.Offset).DateTime));
        return days switch { 0 => "today", 1 => "tomorrow", _ => $"in {days} days" };
    }

    /// <summary>What stands below "3 of 5".</summary>
    public static string Score(int half) => half == 0 ? "right" : $"right, and {half} partly right";

    /// <summary>Null when every question was answered.</summary>
    public static string? AddedCards(int count) => count == 0 ? null
        : $"{(count == 1 ? "1 question you missed is" : $"{count} questions you missed are")} now in your flashcards and will come back for review.";

    /// <summary>The cards that have every word of the query on them or in their subject, the next one due first.</summary>
    public static IReadOnlyList<StudyCard> Search(IEnumerable<StudyCard> cards, string query)
    {
        var words = ReadableText.Comparable(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return cards.Where(card =>
            {
                if (words.Length == 0) return true;
                var text = ReadableText.Comparable($"{card.Front} {card.Back} {card.Subject}");
                return words.All(word => ReadableText.Contains(text, word));
            })
            .OrderBy(card => card.Due).ToArray();
    }

    /// <summary>The material and page that "Galvin, page 412" names (StudySource.PlaceLabel), or null when it is not in the library any more.</summary>
    public static (Guid MaterialId, int? Page)? PlaceOf(string? label, string subject, IEnumerable<StudyMaterial> materials)
    {
        if (string.IsNullOrEmpty(label)) return null;
        var at = label.LastIndexOf(PageMark, StringComparison.Ordinal);
        int? page = at > 0 && int.TryParse(label.AsSpan(at + PageMark.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;
        var known = materials.OrderByDescending(material => material.Subject == subject).ToArray();
        // A title can end like a page itself.
        if (known.FirstOrDefault(material => material.Title == label) is { } whole) return (whole.Id, null);
        return page is not null && known.FirstOrDefault(material => material.Title == label[..at]) is { } paged ? (paged.Id, page) : null;
    }

    /// <summary>Where to read a weak topic again: the place of the newest question missed in it, else the material that has its name.</summary>
    /// <param name="attempts">Oldest first.</param>
    public static (Guid MaterialId, int? Page)? SourceOf(WeakTopic topic, IEnumerable<StudyAttempt> attempts, IReadOnlyList<StudyMaterial> materials)
    {
        foreach (var attempt in attempts.Where(a => a.Subject == topic.Subject && a.Topic == topic.Topic && a.Verdict != AnswerVerdict.Correct).Reverse())
            if (PlaceOf(attempt.SourceLabel, topic.Subject, materials) is { } place) return place;
        return PlaceOf(topic.Topic, topic.Subject, materials);
    }

    private static string Number(int count, string thing) => count == 1 ? $"1 {thing}" : $"{count} {thing}s";
}
