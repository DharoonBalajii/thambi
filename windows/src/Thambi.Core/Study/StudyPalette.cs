using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Thambi.Core.Study;

/// <summary>How the quick search ranks what it finds (StudyPalette.swift: ⌘K on the Mac, Ctrl + K here).</summary>
public static class StudyPalette
{
    /// <summary>
    /// How well a title answers a query: 0 is no match. The start of the title beats the start of a
    /// word, which beats the middle; letters in order ("opsy" for "Operating systems") come last.
    /// </summary>
    public static double Score(string query, string title)
    {
        string wanted = Fold(query), text = Fold(title);
        if (wanted.Length == 0 || text.Length == 0) return 0;
        // A shorter title is a closer match.
        int wantedCount = ReadableText.Count(wanted), textCount = ReadableText.Count(text);
        var closeness = (double)Math.Min(wantedCount, textCount) / textCount;
        if (text == wanted) return 100;
        if (ReadableText.HasPrefix(text, wanted)) return 80 + closeness * 10;
        var words = Words(text);
        if (words.Any(word => ReadableText.HasPrefix(word, wanted))) return 60 + closeness * 10;
        var parts = wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && parts.All(part => words.Any(word => ReadableText.HasPrefix(word, part)))) return 55 + closeness * 10;
        if (ReadableText.Contains(text, wanted)) return 40 + closeness * 10;
        if (parts.Length > 1 && parts.All(part => ReadableText.Contains(text, part))) return 35;

        // Letters in order, only worth it when they start words.
        if (wantedCount is < 2 or > 12 || wanted.Contains(' ')) return 0;
        var remaining = new Queue<string>(Characters(wanted));
        var hits = 0;
        var previous = " ";
        foreach (var character in Characters(text))
        {
            if (character == remaining.Peek())
            {
                if (previous == " ") hits++;
                remaining.Dequeue();
                if (remaining.Count == 0) break;
            }
            previous = character;
        }
        return remaining.Count == 0 && hits >= 2 ? 15 + hits : 0;
    }

    /// <summary>The part of a passage around the first word it shares with the query.</summary>
    public static string Snippet(string query, string passage, int length = 110)
    {
        var text = Regex.Replace(ReadableText.Repaired(passage), @"\s+", " ").Trim();
        var (folded, origins) = Folded(text);
        var found = Words(ReadableText.Repaired(query)).Where(word => ReadableText.Count(word) >= 3)
            .Select(word => ReadableText.PositionOf(folded, Folded(word).Text)).Where(at => at >= 0)
            .Select(at => origins[at]).DefaultIfEmpty(-1).Min();
        if (found < 0) return ReadableText.Prefix(text, length);
        // 24 characters before the word, begun at a whole word.
        var characters = StringInfo.ParseCombiningCharacters(text);
        var foundCharacter = characters.Count(at => at <= found) - 1;
        var start = characters[Math.Max(0, foundCharacter - 24)];
        if (start > 0 && text.IndexOf(' ', start, found - start) is >= 0 and var space) start = space + 1;
        return (start > 0 ? "…" : "") + ReadableText.Prefix(text[start..], length);
    }

    /// <summary>Runs of letters, numbers and their marks: a Tamil or Hindi vowel sign belongs to its word.</summary>
    private static string[] Words(string text)
    {
        var words = new List<string>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            // The second half of a pair goes with the first.
            if (i < text.Length && char.IsLowSurrogate(text[i])) continue;
            var isInWord = i < text.Length && (char.IsLetter(text, i) || char.IsNumber(text, i) || ReadableText.IsMark(text[i]) || text[i] is '\u200C' or '\u200D');
            if (isInWord && start < 0) start = i;
            else if (!isInWord && start >= 0)
            {
                words.Add(text[start..i]);
                start = -1;
            }
        }
        return [.. words];
    }

    private static IEnumerable<string> Characters(string text)
    {
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext()) yield return elements.GetTextElement();
    }

    /// <summary>Capitals, accents and wide letters don't matter.</summary>
    internal static string Fold(string text) =>
        Folded(ReadableText.Repaired(text)).Text.Normalize(NormalizationForm.FormC).Trim();

    /// <summary>
    /// The folded text, and for each of its letters the place it came from. As the Mac folds text:
    /// accents go ("é" is "e"), while the vowel signs of Tamil, Hindi and other scripts stay,
    /// because without them it is another word.
    /// </summary>
    private static (string Text, List<int> Origins) Folded(string text)
    {
        var folded = new StringBuilder(text.Length);
        var origins = new List<int>(text.Length);
        void Add(string letters, int origin)
        {
            folded.Append(letters);
            for (var i = 0; i < letters.Length; i++) origins.Add(origin);
        }
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsAscii(text[i]))
            {
                folded.Append(char.ToLowerInvariant(text[i]));
                origins.Add(i);
                continue;
            }
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length)
            {
                Add(text.Substring(i, 2).ToLowerInvariant(), i);
                i++;
                continue;
            }
            // Wide letters ("ＡＢＣ") and joined ones ("ﬁ") are written out; other letters are only split from their marks.
            var isWide = text[i] is (>= '\uFB00' and <= '\uFB06') or (>= '\uFF01' and <= '\uFFEE') or '\u3000';
            foreach (var letter in text[i].ToString().Normalize(isWide ? NormalizationForm.FormKD : NormalizationForm.FormD))
            {
                if (IsAccent(letter)) continue;
                // Up, then down: "ſ" and "s", and the two Greek sigmas, are the same letter.
                Add(letter is 'ß' or 'ẞ' ? "ss" : char.ToLowerInvariant(char.ToUpperInvariant(letter)).ToString(), i);
            }
        }
        return (folded.ToString(), origins);
    }

    /// <summary>The common accents (U+0300 and its extensions), not the vowel signs of a script.</summary>
    private static bool IsAccent(char letter) => letter is (>= '\u0300' and <= '\u036F') or (>= '\u0483' and <= '\u0489')
        or (>= '\u1AB0' and <= '\u1AFF') or (>= '\u1DC0' and <= '\u1DFF') or (>= '\u20D0' and <= '\u20FF') or (>= '\uFE20' and <= '\uFE2F');
}
