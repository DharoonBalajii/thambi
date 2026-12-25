using System.Globalization;
using System.Text;
using Thambi.Core.Study;

namespace Thambi.Core.Library;

/// <summary>A word on a page and where it stands, in whatever unit the page is measured in. Top is above bottom, and which of the two is the larger number doesn't matter here.</summary>
public sealed record PageWord(string Text, double Left, double Top, double Right, double Bottom);

/// <summary>One stretch of a line to mark, in the unit of the words it came from.</summary>
public sealed record PageBox(double Left, double Top, double Right, double Bottom);

/// <summary>A piece of a longer text, and which part of it is the passage. No length means nothing is marked in it.</summary>
public sealed record MarkedText(string Text, int MarkStart = 0, int MarkLength = 0);

/// <summary>
/// Where a passage stands on its page (passageRange in StudyLibrary.swift). Only letters and digits
/// are compared, so other line ends, hyphens, ligatures and spacing don't matter. When the passage is
/// not there as a whole, its longest stretch counts, if that is long enough to be no accident.
/// Nothing found means no mark: a wrong one would be worse than none.
/// </summary>
public static class PassageFinder
{
    /// <summary>A passage with fewer letters could stand anywhere.</summary>
    public const int MinimumLetters = 10;
    /// <summary>A stretch of a longer passage: about eight words. "the following table shows" is not enough.</summary>
    public const int MinimumStretchLetters = 40;
    /// <summary>Comparing takes the one length times the other, so a crafted page can't hold up the app.</summary>
    private const int MaximumPassageLetters = 3_000;
    private const int MaximumPageLetters = 60_000;

    /// <summary>The passage in the text as (start, length), whole words only, or null.</summary>
    public static (int Start, int Length)? Find(string passage, string text)
    {
        var page = Letters(text);
        var wanted = Letters(passage).Text;
        if (wanted.Length < MinimumLetters || page.Text.Length < MinimumLetters) return null;

        var (start, length) = (page.Text.IndexOf(wanted, StringComparison.Ordinal), wanted.Length);
        if (start < 0)
        {
            (start, length) = LongestStretch(wanted, page.Text);
            if (length < MinimumStretchLetters) return null;
        }
        // A stretch can begin or end inside a word by chance. Such a word counts when at least half of it belongs.
        var (first, last) = (start, start + length - 1);
        while (first <= last && WordOf(page, first) is var (head, tail) && (first - head) * 2 > tail - head + 1) first = tail + 1;
        while (first <= last && WordOf(page, last) is var (head, tail) && (tail - last) * 2 > tail - head + 1) last = head - 1;
        if (first > last) return null;
        var (begin, end) = (page.Offsets[WordOf(page, first).First], page.Ends[WordOf(page, last).Last]);
        // The full stop or the bracket that belongs to the last word.
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && (char.IsPunctuation(text[end]) || char.IsSymbol(text[end]))) end++;
        return (begin, end - begin);
    }

    /// <summary>The boxes to mark on the page, one for each stretch of a line. Empty when the passage is not there.</summary>
    public static IReadOnlyList<PageBox> Boxes(string passage, IReadOnlyList<PageWord> words)
    {
        var text = new StringBuilder();
        var starts = new int[words.Count];
        for (var i = 0; i < words.Count; i++)
        {
            starts[i] = text.Length;
            text.Append(words[i].Text).Append(' ');
        }
        if (Find(passage, text.ToString()) is not { } found) return [];

        var boxes = new List<PageBox>();
        for (var i = 0; i < words.Count; i++)
        {
            if (starts[i] + words[i].Text.Length <= found.Start || starts[i] >= found.Start + found.Length) continue;
            var word = words[i];
            if (boxes.Count > 0 && IsNext(boxes[^1], word)) boxes[^1] = Union(boxes[^1], word);
            else boxes.Add(new PageBox(word.Left, word.Top, word.Right, word.Bottom));
        }
        return boxes;
    }

    /// <summary>
    /// The text in paragraphs, with the passage marked, to show a document or a slide. Of a very long
    /// text only the part around the passage: showing a whole book at once would stop the page.
    /// </summary>
    public static IReadOnlyList<MarkedText> Paragraphs(string text, string passage, int maximumCharacters = 60_000)
    {
        var plain = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var found = Find(passage, plain);
        var begin = 0;
        if (plain.Length > maximumCharacters)
        {
            begin = Math.Clamp((found?.Start ?? 0) - maximumCharacters / 4, 0, plain.Length - maximumCharacters);
            // From the start of a line, so that nothing begins in the middle of a word.
            if (begin > 0 && plain.IndexOf('\n', begin) is var line && line >= 0 && line < (found?.Start ?? plain.Length)) begin = line + 1;
        }
        var to = Math.Min(plain.Length, begin + maximumCharacters);

        var paragraphs = new List<MarkedText>();
        for (var start = begin; start < to;)
        {
            var end = plain.IndexOf('\n', start, to - start);
            if (end < 0) end = to;
            var paragraph = plain[start..end].TrimEnd();
            if (paragraph.Trim().Length > 0)
            {
                var markStart = Math.Max(0, (found?.Start ?? 0) - start);
                var markEnd = Math.Min(paragraph.Length, found is { } mark ? mark.Start + mark.Length - start : 0);
                paragraphs.Add(markEnd > markStart ? new MarkedText(paragraph, markStart, markEnd - markStart) : new MarkedText(paragraph));
            }
            start = end + 1;
        }
        return paragraphs;
    }

    // ---------------------------------------------------------------- letters

    /// <summary>The letters and digits of a text in small form. For each: where its character begins and ends in the text, and which word it is in.</summary>
    private sealed record LetterText(string Text, IReadOnlyList<int> Offsets, IReadOnlyList<int> Ends, IReadOnlyList<int> Words);

    private static LetterText Letters(string text)
    {
        var letters = new StringBuilder();
        var offsets = new List<int>();
        var ends = new List<int>();
        var words = new List<int>();
        var (at, word) = (0, 0);
        foreach (var rune in text.EnumerateRunes())
        {
            var end = at + rune.Utf16SequenceLength;
            if (Rune.IsWhiteSpace(rune)) word++;
            else if (rune.IsAscii)
            {
                if (Rune.IsLetterOrDigit(rune)) Keep(char.ToLowerInvariant((char)rune.Value));
            }
            else
            {
                // "ﬁ" is two letters here, and "é" is an e and its accent, whichever way it is written.
                foreach (var part in ReadableText.Repaired(rune.ToString()).Normalize(NormalizationForm.FormKD).ToLowerInvariant().EnumerateRunes())
                    if (Rune.IsLetterOrDigit(part) || IsMark(part))
                        foreach (var letter in part.ToString()) Keep(letter);
            }
            at = end;

            void Keep(char letter)
            {
                letters.Append(letter);
                offsets.Add(at);
                ends.Add(end);
                words.Add(word);
            }
        }
        return new LetterText(letters.ToString(), offsets, ends, words);
    }

    /// <summary>A Tamil or Hindi vowel sign is a mark, and as much a part of the word as a letter.</summary>
    private static bool IsMark(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    /// <summary>The first and the last letter of the word that a letter is in.</summary>
    private static (int First, int Last) WordOf(LetterText text, int letter)
    {
        var (first, last) = (letter, letter);
        while (first > 0 && text.Words[first - 1] == text.Words[letter]) first--;
        while (last + 1 < text.Words.Count && text.Words[last + 1] == text.Words[letter]) last++;
        return (first, last);
    }

    /// <summary>The longest stretch of the passage that stands on the page, as its place on the page.</summary>
    private static (int Start, int Length) LongestStretch(string wanted, string page)
    {
        var (width, height) = (Math.Min(wanted.Length, MaximumPassageLetters), Math.Min(page.Length, MaximumPageLetters));
        var (bestEnd, best) = (0, 0);
        // For the letter of the page looked at: how many letters up to it are the ones up to each letter of the passage.
        var lengths = new int[width + 1];
        for (var i = 0; i < height; i++)
        {
            for (var j = width; j >= 1; j--)
            {
                lengths[j] = page[i] == wanted[j - 1] ? lengths[j - 1] + 1 : 0;
                if (lengths[j] > best) (bestEnd, best) = (i + 1, lengths[j]);
            }
        }
        return (bestEnd - best, best);
    }

    // ---------------------------------------------------------------- boxes

    /// <summary>The word goes on where the box ends: the same line, and no gap as wide as the one between two columns.</summary>
    private static bool IsNext(PageBox box, PageWord word)
    {
        var height = Math.Min(Math.Abs(box.Top - box.Bottom), Math.Abs(word.Top - word.Bottom));
        var shared = Math.Min(Math.Max(box.Top, box.Bottom), Math.Max(word.Top, word.Bottom)) - Math.Max(Math.Min(box.Top, box.Bottom), Math.Min(word.Top, word.Bottom));
        if (shared < height / 2) return false;
        return word.Right > box.Left && word.Left - box.Right < Math.Max(height, 1e-9) * 2.5;
    }

    private static PageBox Union(PageBox box, PageWord word) => box.Top >= box.Bottom
        ? new PageBox(Math.Min(box.Left, word.Left), Math.Max(box.Top, word.Top), Math.Max(box.Right, word.Right), Math.Min(box.Bottom, word.Bottom))
        : new PageBox(Math.Min(box.Left, word.Left), Math.Min(box.Top, word.Top), Math.Max(box.Right, word.Right), Math.Max(box.Bottom, word.Bottom));
}
