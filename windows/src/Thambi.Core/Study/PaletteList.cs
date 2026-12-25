using Thambi.Core.Library;

namespace Thambi.Core.Study;

/// <summary>What the quick search finds, in the order of PaletteItem.Group in CommandPalette.swift.</summary>
public enum PaletteGroup { Actions, Materials, Notes, Conversations, Cards, Passages }

/// <summary>One thing the quick search can go to or do.</summary>
/// <param name="Keywords">Extra words it can be found by.</param>
public sealed record PaletteEntry(PaletteGroup Group, string Title, Action Run, string Detail = "", string Keywords = "");

/// <summary>Which results Ctrl + K shows and in which order (CommandPalette.swift).</summary>
public static class PaletteList
{
    /// <summary>At most this many of each kind, so one kind can't hide the rest.</summary>
    public const int MaximumOfAGroup = 5;
    /// <summary>Shorter words are not looked for inside the materials.</summary>
    public const int MinimumPassageQuery = 3;

    public static string Title(this PaletteGroup group) => group switch
    {
        PaletteGroup.Actions => "Go to",
        PaletteGroup.Materials => "Library",
        PaletteGroup.Notes => "Notes",
        PaletteGroup.Conversations => "Conversations",
        PaletteGroup.Cards => "Flashcards",
        _ => "In your materials",
    };

    /// <summary>What is found by name: the group with the best match first. With nothing typed, the pages and actions.</summary>
    public static IReadOnlyList<PaletteEntry> Named(string query, IReadOnlyList<PaletteEntry> entries)
    {
        var wanted = query.Trim();
        if (wanted.Length == 0) return entries.Where(entry => entry.Group == PaletteGroup.Actions).ToArray();
        return entries.Select(entry => (Entry: entry, Score: Score(wanted, entry)))
            .Where(found => found.Score > 0)
            .GroupBy(found => found.Entry.Group)
            .OrderByDescending(group => group.Max(found => found.Score)).ThenBy(group => group.Key)
            .SelectMany(group => group.OrderByDescending(found => found.Score).Take(MaximumOfAGroup))
            .Select(found => found.Entry)
            .ToArray();
    }

    /// <summary>The title counts whole, the extra words and the detail less.</summary>
    internal static double Score(string wanted, PaletteEntry entry) => Math.Max(StudyPalette.Score(wanted, entry.Title),
        Math.Max(StudyPalette.Score(wanted, entry.Keywords) * 0.7, StudyPalette.Score(wanted, entry.Detail) * 0.4));

    /// <summary>The passages worth showing. Looser than for an answer, because showing one is free.</summary>
    public static IReadOnlyList<StudySource> Passages(string query, IReadOnlyList<StudySource> sources, bool isRelevant)
    {
        if (isRelevant) return sources.Where(source => source.Score > 0.3).ToArray();
        var words = ReadableText.Comparable(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return sources.Where(source =>
        {
            var text = ReadableText.Comparable(source.Text);
            return words.All(word => ReadableText.Contains(text, word));
        }).ToArray();
    }
}
