using System.Text.RegularExpressions;

namespace Thambi.Core.Memory;

/// <summary>
/// Port of ThambiDictionary.swift: a plain text file of terms and "heard -> written" corrections.
/// Terms are handed to the speech recogniser as words to expect and applied to transcripts.
/// Corrections are only added when the user asked out loud ("add ... to my dictionary").
/// </summary>
public static class DictionaryRules
{
    public const int MaximumEntries = 300;
    public const int MaximumTermLength = 40;
    public const int MaximumWordsPerTerm = 5;

    public const string FileHeader = """
        # Thambi dictionary: words and names to get right when you speak. One per line.
        #   Kerberos                 expect this word and fix its capital letters
        #   care boss -> Kerberos    when "care boss" is heard, write "Kerberos"
        # Edit freely. Lines starting with # are ignored.
        """;

    public sealed record Correction(string Heard, string Written);

    public sealed record Entries(IReadOnlyList<string> Terms, IReadOnlyList<Correction> Corrections)
    {
        public int Count => Terms.Count + Corrections.Count;
    }

    public static Entries Parse(string fileContents)
    {
        var terms = new List<string>();
        var corrections = new List<Correction>();
        foreach (var rawLine in fileContents.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("- ") || line.StartsWith("* ") || line.StartsWith("• ")) line = line[2..];
            var arrow = line.IndexOf("->", StringComparison.Ordinal);
            if (arrow >= 0)
            {
                if (SanitizedTerm(line[..arrow]) is { } heard && SanitizedTerm(line[(arrow + 2)..]) is { } written)
                    corrections.Add(new Correction(heard, written));
            }
            else if (SanitizedTerm(line) is { } term)
            {
                terms.Add(term);
            }
            if (terms.Count + corrections.Count >= MaximumEntries) break;
        }
        return new Entries(terms, corrections);
    }

    /// <summary>The words handed to the speech recogniser as "expect these".</summary>
    public static IReadOnlyList<string> Keyterms(string fileContents)
    {
        var parsed = Parse(fileContents);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return parsed.Terms.Concat(parsed.Corrections.Select(c => c.Written)).Where(seen.Add).ToList();
    }

    /// <summary>Fixes a transcript: corrections first (longest first), then the spelling of known terms.</summary>
    public static string Applying(string fileContents, string transcript)
    {
        var parsed = Parse(fileContents);
        var text = transcript;
        foreach (var correction in parsed.Corrections.OrderByDescending(c => c.Heard.Length))
            text = ReplacingWholeWords(correction.Heard, correction.Written, text);
        foreach (var term in parsed.Terms.Concat(parsed.Corrections.Select(c => c.Written)).OrderByDescending(t => t.Length))
            text = ReplacingWholeWords(term, term, text);
        return text;
    }

    private static string ReplacingWholeWords(string phrase, string replacement, string text)
    {
        var escaped = Regex.Escape(phrase).Replace(@"\ ", @"\s+");
        var pattern = @"(?<![\p{L}\p{N}])" + escaped + @"(?![\p{L}\p{N}])";
        return Regex.Replace(text, pattern, _ => replacement, RegexOptions.IgnoreCase);
    }

    private static readonly string[] SecretPatterns =
        [@"sk-[A-Za-z0-9_-]{6,}", @"[A-Za-z0-9_-]{24,}", @"(\d[ -]?){7,}", @"(?i)\b(password|passcode|otp|cvv)\b"];

    /// <summary>A term safe to keep: letters (any language), digits and the few signs real terms use.</summary>
    public static string? SanitizedTerm(string rawTerm)
    {
        var term = Regex.Replace(rawTerm, @"[\r\n\t]+", " ");
        term = Regex.Replace(term, @"^[\s""'“”‘’]+|[\s""'“”‘’.,;:!?]+$", "");
        term = Regex.Replace(term, " {2,}", " ");
        if (term.Length < 2 || term.Length > MaximumTermLength) return null;
        if (term.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MaximumWordsPerTerm) return null;
        // C++, C#, Wi-Fi, Next.js, O'Brien.
        if (!Regex.IsMatch(term, @"^[\p{L}\p{M}\p{N} .+#'/&-]+$")) return null;
        if (!Regex.IsMatch(term, @"\p{L}")) return null;
        if (SecretPatterns.Any(pattern => Regex.IsMatch(term, pattern))) return null;
        return term;
    }

    /// <summary>True when the user's own words ask for a spelling to be taught.</summary>
    public static bool UserAskedToTeach(string transcript) =>
        Regex.IsMatch(transcript, @"\b(dictionary|spell(ed|t|ing)?)\b", RegexOptions.IgnoreCase);

    private static readonly Regex LearnPattern = new(@"\[LEARN:\s*([^\]]*)\]", RegexOptions.IgnoreCase);

    /// <summary>Pulls [LEARN: ...] tags out of an answer. The returned text has no tags.</summary>
    public static (string Text, IReadOnlyList<string> Learn) ExtractTags(string responseText)
    {
        var learned = LearnPattern.Matches(responseText).Select(m => m.Groups[1].Value.Trim()).Where(v => v.Length > 0).ToList();
        var withoutTags = Regex.Replace(LearnPattern.Replace(responseText, ""), @"[ \t]{2,}", " ").Trim();
        return (withoutTags, learned);
    }

    /// <summary>
    /// File contents with the learned entries added. A "heard -> written" correction is only
    /// accepted when <paramref name="allowCorrections"/> is true (the user asked for it out loud).
    /// </summary>
    public static string Adding(IEnumerable<string> learnedEntries, string fileContents, bool allowCorrections)
    {
        var parsed = Parse(fileContents);
        var terms = parsed.Terms.ToList();
        var corrections = parsed.Corrections.ToList();
        foreach (var learned in learnedEntries)
        {
            var arrow = learned.IndexOf("->", StringComparison.Ordinal);
            if (arrow >= 0)
            {
                if (!allowCorrections || SanitizedTerm(learned[..arrow]) is not { } heard || SanitizedTerm(learned[(arrow + 2)..]) is not { } written
                    || string.Equals(heard, written, StringComparison.OrdinalIgnoreCase)) continue;
                corrections.RemoveAll(c => string.Equals(c.Heard, heard, StringComparison.OrdinalIgnoreCase));
                corrections.Add(new Correction(heard, written));
            }
            else if (SanitizedTerm(learned) is { } term)
            {
                // A newer spelling of the same word replaces the older one.
                terms.RemoveAll(t => string.Equals(t, term, StringComparison.OrdinalIgnoreCase));
                terms.Add(term);
            }
        }
        var overflow = terms.Count + corrections.Count - MaximumEntries;
        if (overflow > 0) terms.RemoveRange(0, Math.Min(overflow, terms.Count));
        return FileContents(new Entries(terms, corrections));
    }

    public static string FileContents(Entries entries)
    {
        var lines = entries.Terms.Concat(entries.Corrections.Select(c => c.Heard + " -> " + c.Written)).ToList();
        return FileHeader + "\n" + string.Join("\n", lines) + (lines.Count == 0 ? "" : "\n");
    }
}
