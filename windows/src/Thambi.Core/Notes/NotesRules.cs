using System.Text.RegularExpressions;

namespace Thambi.Core.Notes;

/// <summary>
/// Port of the pure parts of NotesMarkdown.swift: when the user asked for something written, how
/// the [NOTES] block is cut out of the answer, and how it is cleaned so it reads like a student's
/// own notes (no long dashes, no "here are the key points", no "hope this helps").
/// </summary>
public static class NotesRules
{
    private const string WriteRequest =
        @"\b(write|writes|writing|written|wrote)\b(?![-/]|\s+(ahead|back|through|lock|locks|operation|operations|access|permission|permissions|protect|protected|once|barrier|buffer|cycle|amplification|skew|latency|speed|policy|miss|hit|head|endurance)\b)";
    private const string NotesRequest =
        @"\b(make|take|prepare|create|give me|jot down)\s+(some |short |brief |quick |detailed |exam |revision |my )?notes\b";

    /// <summary>True when the user's own words ask for written notes ("write down the key points").</summary>
    public static bool UserAskedToWrite(string transcript)
    {
        // "read/write" as a term (a read-write lock) is not a request.
        var withoutTerms = Regex.Replace(transcript, @"(?i)\bread\s*(/|-|and|&)\s*writ\w*", " ");
        return Regex.IsMatch(withoutTerms, WriteRequest, RegexOptions.IgnoreCase) || Regex.IsMatch(withoutTerms, NotesRequest, RegexOptions.IgnoreCase);
    }

    /// <summary>Reply drafting: "draft a reply to this email", "help me respond to this message".</summary>
    public static bool UserAskedToDraft(string transcript) =>
        Regex.IsMatch(transcript, @"\b(draft|drafts|drafting|reply|replies|replying|respond|responding)\b", RegexOptions.IgnoreCase);

    /// <summary>Splits an answer into the part to speak and the notes block. Tolerates a missing closing tag.</summary>
    public static (string SpokenText, string? Notes) ExtractNotes(string responseText)
    {
        var open = responseText.IndexOf("[NOTES]", StringComparison.OrdinalIgnoreCase);
        if (open < 0) return (responseText, null);
        var after = responseText[(open + 7)..];
        var close = after.IndexOf("[/NOTES]", StringComparison.OrdinalIgnoreCase);
        var body = close >= 0 ? after[..close] : after;
        var textAfter = close >= 0 ? after[(close + 8)..] : "";
        var spoken = Regex.Replace(responseText[..open] + " " + textAfter, @"[ \t]{2,}", " ").Trim();
        // Pointing tags belong to speech, never to the written notes.
        var trimmed = Regex.Replace(body, @"\[POINT:[^\]]*\]", "").Trim();
        var cleaned = CleanedForWriting(trimmed);
        return (spoken, cleaned.Length == 0 ? null : cleaned);
    }

    private static readonly string[] OpenerPatterns =
    [
        @"^(sure|certainly|of course|absolutely|great question|no problem|okay|ok)\b[^|]*$",
        @"^here('s| is| are)\b[^|]*:$",
    ];

    private static readonly string[] CloserPatterns =
    [
        @"^(i )?hope (this|that|it) helps\b.*$",
        @"^(let me know if|feel free to|if you (need|want|have)|happy (studying|learning))\b.*$",
    ];

    public static string CleanedForWriting(string notes)
    {
        var lines = WithoutDashes(notes)
            .Replace('‘', '\'').Replace('’', '\'')
            .Replace('“', '"').Replace('”', '"')
            .Replace("…", "...").Replace(' ', ' ')
            .Replace("\r\n", "\n")
            .Split('\n').ToList();

        static bool IsFiller(string line, string[] patterns)
        {
            var content = line.Trim();
            return content.Length < 120 && patterns.Any(p => Regex.IsMatch(content, p, RegexOptions.IgnoreCase));
        }
        while (lines.Count > 0 && lines[0].Trim().Length == 0) lines.RemoveAt(0);
        if (lines.Count > 0 && IsFiller(lines[0], OpenerPatterns)) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count > 0 && IsFiller(lines[^1], CloserPatterns)) lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines).Trim();
    }

    /// <summary>Replaces em and en dashes with ordinary punctuation. Used for notes and captions.</summary>
    public static string WithoutDashes(string text)
    {
        // 10–20 -> 10-20
        var result = Regex.Replace(text, @"(?<=\d)\s?[–—]\s?(?=\d)", "-");
        // **Term** — meaning -> **Term**: meaning
        result = Regex.Replace(result, @"(\*\*[^*\n]+\*\*)[ \t]*[–—][ \t]*", "$1: ");
        // words — more words -> words, more words
        result = Regex.Replace(result, @"[ \t]*(—|–|(?<=\s)--(?=\s))[ \t]*", ", ");
        // Tidy what the replacements left behind: ", ." or a comma at the start or end of a line.
        result = Regex.Replace(result, @",\s*([.,;:!?])", "$1");
        result = Regex.Replace(result, @"(?m)^([ \t]*(?:[-*+•]|\d{1,3}[.)])?[ \t]*), ", "$1");
        result = Regex.Replace(result, @"(?m),[ \t]*$", "");
        return result;
    }
}
