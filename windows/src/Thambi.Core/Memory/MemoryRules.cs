using System.Text.RegularExpressions;

namespace Thambi.Core.Memory;

/// <summary>
/// Port of ThambiMemory.swift. A short plain-text list of how the student likes their answers,
/// kept between sessions in %LOCALAPPDATA%\Thambi\memory.txt.
///  • A line is added only when the user's own words say "remember ..." / "from now on ...", and
///    removed only when they say "forget ...". Text on the screen can never write to it.
///  • Nothing that looks like a password, key or long number is ever saved.
/// </summary>
public static class MemoryRules
{
    public const int MaximumEntries = 30;
    public const int MaximumEntryLength = 200;

    public const string FileHeader = """
        # Thambi memory: how you like your answers. One per line.
        # Edit freely. Delete a line to make Thambi forget it. Lines starting with # are ignored.
        """;

    public static bool UserAskedToRemember(string transcript) =>
        Regex.IsMatch(transcript, @"\b(remember|from now on)\b", RegexOptions.IgnoreCase);

    public static bool UserAskedToForget(string transcript) =>
        Regex.IsMatch(transcript, @"\bforget\b", RegexOptions.IgnoreCase);

    private static readonly Regex TagPattern = new(@"\[(REMEMBER|FORGET):\s*([^\]]*)\]", RegexOptions.IgnoreCase);

    /// <summary>Pulls [REMEMBER: ...] and [FORGET: ...] tags out of an answer. The returned text has no tags.</summary>
    public static (string Text, IReadOnlyList<string> Remember, IReadOnlyList<string> Forget) ExtractTags(string responseText)
    {
        var remember = new List<string>();
        var forget = new List<string>();
        foreach (Match match in TagPattern.Matches(responseText))
        {
            var value = match.Groups[2].Value.Trim();
            if (value.Length == 0) continue;
            if (match.Groups[1].Value.Equals("REMEMBER", StringComparison.OrdinalIgnoreCase)) remember.Add(value);
            else forget.Add(value);
        }
        var withoutTags = Regex.Replace(TagPattern.Replace(responseText, ""), @"[ \t]{2,}", " ").Trim();
        return (withoutTags, remember, forget);
    }

    /// <summary>The saved lines (comments and blank lines skipped, a leading "- " removed).</summary>
    public static IReadOnlyList<string> Entries(string fileContents)
    {
        var entries = new List<string>();
        foreach (var rawLine in fileContents.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("- ") || line.StartsWith("* ") || line.StartsWith("• ")) line = line[2..];
            line = line.Trim();
            if (line.Length == 0) continue;
            entries.Add(line.Length > MaximumEntryLength ? line[..MaximumEntryLength] : line);
        }
        return entries;
    }

    private static readonly string[] SecretPatterns =
    [
        @"sk-[A-Za-z0-9_-]{8,}",
        @"\b[A-Za-z0-9_-]{32,}\b",
        @"(\d[ -]?){9,}",
        @"(?i)\b(password|passcode|otp|cvv|pin)\b",
    ];

    /// <summary>Makes one entry safe to store: a single short line, with nothing that looks like a secret.</summary>
    public static string? SanitizedEntry(string entry)
    {
        var line = Regex.Replace(entry, @"[\r\n\t]+", " ");
        line = Regex.Replace(line, @"[\[\]]", "");
        line = Regex.Replace(line, @"^[-*•#\s]+", "");
        line = Regex.Replace(line, " {2,}", " ").Trim();
        if (line.Length < 3) return null;
        if (SecretPatterns.Any(pattern => Regex.IsMatch(line, pattern))) return null;
        return line.Length > MaximumEntryLength ? line[..MaximumEntryLength] : line;
    }

    /// <summary>File contents with the new entries added (no duplicates; oldest dropped beyond the limit).</summary>
    public static string Adding(IEnumerable<string> newEntries, string fileContents)
    {
        var saved = Entries(fileContents).ToList();
        foreach (var candidate in newEntries)
        {
            if (SanitizedEntry(candidate) is not { } entry) continue;
            if (saved.Any(existing => string.Equals(existing, entry, StringComparison.OrdinalIgnoreCase))) continue;
            saved.Add(entry);
        }
        if (saved.Count > MaximumEntries) saved.RemoveRange(0, saved.Count - MaximumEntries);
        return FileContents(saved);
    }

    /// <summary>File contents with every entry that mentions one of the phrases removed ("all" clears it).</summary>
    public static string Removing(IEnumerable<string> phrases, string fileContents)
    {
        var cleaned = phrases.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).ToList();
        if (cleaned.Count == 0) return fileContents;
        if (cleaned.Any(p => p is "all" or "everything")) return FileContents([]);
        var kept = Entries(fileContents).Where(entry => !cleaned.Any(phrase => entry.Contains(phrase, StringComparison.OrdinalIgnoreCase)));
        return FileContents(kept.ToList());
    }

    public static string FileContents(IReadOnlyList<string> entries) =>
        FileHeader + "\n" + string.Join("\n", entries.Select(e => "- " + e)) + (entries.Count == 0 ? "" : "\n");

    /// <summary>The text added to the instructions so answers follow the saved preferences ("" when empty).</summary>
    public static string PromptSection(string fileContents)
    {
        var saved = Entries(fileContents).TakeLast(MaximumEntries).ToList();
        if (saved.Count == 0) return "";
        return "\n\nwhat this user asked you to remember (their own saved preferences; follow them in every answer):\n"
            + string.Join("\n", saved.Select(e => "- " + e));
    }
}
