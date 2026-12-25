using System.Globalization;
using System.Text;

namespace Thambi.Core.Study;

/// <summary>
/// Counting, cutting and finding text the way a reader sees it. Swift counts characters, C# counts
/// UTF-16 units, so "the first 80 characters" of Tamil, Hindi or emoji would differ between the Mac
/// and this PC, or split a letter from its vowel sign.
/// </summary>
public static class ReadableText
{
    /// <summary>Characters as a reader counts them: a letter with its marks is one, and so is an emoji.</summary>
    public static int Count(string text) => new StringInfo(text).LengthInTextElements;

    /// <summary>At most this many characters from the start, never half of one.</summary>
    public static string Prefix(string text, int count)
    {
        // There are never more characters than UTF-16 units.
        if (text.Length <= count) return text;
        var end = 0;
        for (var taken = 0; taken < count && end < text.Length; taken++) end += StringInfo.GetNextTextElementLength(text, end);
        return text[..end];
    }

    /// <summary>At most this many characters from the end, never half of one.</summary>
    public static string Suffix(string text, int count)
    {
        if (text.Length <= count) return text;
        var starts = StringInfo.ParseCombiningCharacters(text);
        return starts.Length <= count ? text : count <= 0 ? "" : text[starts[^count]..];
    }

    /// <summary>For comparing and searching: small letters, and one way of writing each letter with its marks.</summary>
    public static string Comparable(string text) => Composed(text.ToLowerInvariant());

    /// <summary>
    /// True when the word is in the text as whole characters, as Swift finds it: "க" is not in "கா",
    /// because with its vowel sign it is another letter. Both sides come from <see cref="Comparable"/>.
    /// </summary>
    public static bool Contains(string text, string word) => PositionOf(text, word) >= 0;

    /// <summary>Where the word starts as whole characters, or -1.</summary>
    public static int PositionOf(string text, string word)
    {
        if (word.Length == 0) return -1;
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
            if (IsBetweenCharacters(text, at) && IsBetweenCharacters(text, at + word.Length)) return at;
        return -1;
    }

    public static bool HasPrefix(string text, string start) =>
        text.StartsWith(start, StringComparison.Ordinal) && IsBetweenCharacters(text, start.Length);

    /// <summary>A place in the text that does not split a letter from its marks, or an emoji in two.</summary>
    private static bool IsBetweenCharacters(string text, int index)
    {
        if (index <= 0 || index >= text.Length) return true;
        if (IsMark(text[index]) || char.IsLowSurrogate(text[index])) return false;
        return text[index] is not '\u200D' && text[index - 1] is not '\u200D';
    }

    /// <summary>Vowel signs, accents and the other marks that belong to the letter before them.</summary>
    internal static bool IsMark(char character) => CharUnicodeInfo.GetUnicodeCategory(character)
        is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>"é" written as one letter, however it was typed.</summary>
    internal static string Composed(string text) => Repaired(text).Normalize(NormalizationForm.FormC);

    /// <summary>
    /// <see cref="string.Normalize()"/> throws on half of an emoji and on the two codes that are never
    /// letters, and a file or a clipboard can hold either. They become U+FFFD.
    /// </summary>
    internal static string Repaired(string text)
    {
        if (!text.Any(c => char.IsSurrogate(c) || c >= '\uFFFE')) return text;
        var whole = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes()) whole.Append(rune.Value is 0xFFFE or 0xFFFF ? "\uFFFD" : rune.ToString());
        return whole.ToString();
    }
}
