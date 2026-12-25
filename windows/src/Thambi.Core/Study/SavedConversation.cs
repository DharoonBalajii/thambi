using System.Text.RegularExpressions;
using Thambi.Core.Library;

namespace Thambi.Core.Study;

/// <summary>One question or answer of a kept conversation.</summary>
public sealed record ConversationMessage
{
    public required bool IsStudent { get; init; }
    public required string Text { get; init; }
    public IReadOnlyList<StudySource> Sources { get; init; } = [];
    public IReadOnlyList<int> CitedNumbers { get; init; } = [];
    /// <summary>The subject the question was limited to, or null for all of them.</summary>
    public string? Subject { get; init; }
    public StudyAnswerFormat? Format { get; init; }
    public double? CostRupees { get; init; }
    /// <summary>The note this answer was saved to, so saving it again replaces that note.</summary>
    public string? SavedNotePath { get; init; }
    /// <summary>The model on a Mac that answered without the internet. Kept so a conversation from a Mac is written back whole.</summary>
    public string? LocalModel { get; init; }
    /// <summary>With an answer that may be shown again when the same question is asked (<see cref="EarlierAnswer"/>).</summary>
    public AskedWith? AskedWith { get; init; }
    /// <summary>Shown again from an earlier conversation: when it was written.</summary>
    public DateTimeOffset? WrittenAt { get; init; }
    /// <summary>A sum that was worked out here.</summary>
    public bool IsSum { get; init; }
}

/// <summary>
/// An Ask conversation kept on this PC, so an explanation can be found again (SavedConversation in
/// StudyConversations.swift). Only the passages an answer cited are kept with it.
/// </summary>
public sealed record SavedConversation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string? Subject { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
    public required IReadOnlyList<ConversationMessage> Messages { get; init; }

    /// <summary>The first question on one line.</summary>
    public string Title => ReadableText.Prefix(
        Regex.Replace(Messages.FirstOrDefault(m => m.IsStudent)?.Text ?? "Conversation", @"\s+", " "), ConversationRules.MaximumTitleCharacters);
}

/// <summary>What is kept of a conversation, and how the list is searched and grouped (StudyConversationRules on the Mac).</summary>
public static class ConversationRules
{
    public const int MaximumKept = 300;
    public const int MaximumMessages = 60;
    public const int MaximumPassageCharacters = 1_200;
    public const int MaximumTitleCharacters = 80;

    /// <summary>Smaller to keep: the latest messages, with only the passages their answers cited.</summary>
    public static SavedConversation Prepared(SavedConversation conversation) => conversation with
    {
        Messages = conversation.Messages.TakeLast(MaximumMessages).Select(message => message with
        {
            Sources = message.Sources.Where(s => message.CitedNumbers.Contains(s.Number))
                .Select(s => s with { Text = ReadableText.Prefix(s.Text, MaximumPassageCharacters) }).ToArray(),
        }).ToArray(),
    };

    /// <summary>Conversations holding every word, newest first.</summary>
    public static IReadOnlyList<SavedConversation> Search(string query, IReadOnlyList<SavedConversation> conversations)
    {
        var words = Regex.Split(ReadableText.Comparable(query), @"\s+").Where(word => word.Length > 0).ToArray();
        return conversations.OrderByDescending(c => c.UpdatedAt)
            .Where(c =>
            {
                if (words.Length == 0) return true;
                var text = ReadableText.Comparable(string.Join(' ', c.Messages.Select(m => m.Text)) + " " + c.Subject);
                return words.All(word => ReadableText.Contains(text, word));
            })
            .ToArray();
    }

    /// <summary>"Today", "Yesterday", "This week", "Earlier", in that order, empty ones left out.</summary>
    public static IReadOnlyList<(string Title, IReadOnlyList<SavedConversation> Items)> Grouped(
        IReadOnlyList<SavedConversation> conversations, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var here = zone ?? TimeZoneInfo.Local;
        DateOnly DayOf(DateTimeOffset time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, here).DateTime);
        var today = DayOf(now);
        string TitleOf(SavedConversation conversation) => (today.DayNumber - DayOf(conversation.UpdatedAt).DayNumber) switch
        {
            // A clock that was set back must not hide the newest ones.
            <= 0 => "Today",
            1 => "Yesterday",
            < 7 => "This week",
            _ => "Earlier",
        };
        var groups = conversations.ToLookup(c => TitleOf(c));
        return new[] { "Today", "Yesterday", "This week", "Earlier" }
            .Where(title => groups.Contains(title))
            .Select(title => (Title: title, Items: (IReadOnlyList<SavedConversation>)groups[title].ToArray()))
            .ToArray();
    }

    /// <summary>Those past the limit: they are deleted.</summary>
    public static IReadOnlyList<SavedConversation> Overflow(IReadOnlyList<SavedConversation> conversations) =>
        conversations.OrderByDescending(c => c.UpdatedAt).Skip(MaximumKept).ToArray();
}
