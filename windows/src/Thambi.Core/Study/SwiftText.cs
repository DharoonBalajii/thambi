using System.Globalization;
using System.Text;

namespace Thambi.Core.Study;

/// <summary>
/// Counting, cutting and trimming the way Swift does, so a rule ported from the Mac gives the same
/// answer here. One character is what a reader sees as one ("é", "கி"), not one UTF-16 unit, so a
/// cut never lands inside a letter and its vowel sign.
/// </summary>
internal static class SwiftText
{
    /// <summary>The characters of a text, or the first <paramref name="maximum"/> of them.</summary>
    public static List<string> Characters(string text, int maximum = int.MaxValue)
    {
        var characters = new List<string>();
        for (var at = 0; at < text.Length && characters.Count < maximum;)
        {
            var length = StringInfo.GetNextTextElementLength(text, at);
            characters.Add(text.Substring(at, length));
            at += length;
        }
        return characters;
    }

    public static int Count(string text) => new StringInfo(text).LengthInTextElements;

    public static string Prefix(string text, int maximum)
    {
        // A text has at least as many UTF-16 units as characters, so a short one needs no counting.
        if (text.Length <= maximum) return text;
        var end = 0;
        for (var count = 0; count < maximum && end < text.Length; count++) end += StringInfo.GetNextTextElementLength(text, end);
        return text[..end];
    }

    /// <summary>Without spaces and tabs at the ends. Line breaks stay (Swift's <c>.whitespaces</c>).</summary>
    public static string TrimSpaces(string text)
    {
        static bool IsSpace(char character) => character == '\t' || char.GetUnicodeCategory(character) == UnicodeCategory.SpaceSeparator;
        var start = 0;
        var end = text.Length;
        while (start < end && IsSpace(text[start])) start++;
        while (end > start && IsSpace(text[end - 1])) end--;
        return text[start..end];
    }

    public static bool IsLetter(string character) => Rune.IsLetter(First(character));
    public static bool IsNumber(string character) => Rune.IsNumber(First(character));
    public static bool IsWhiteSpace(string character) => Rune.IsWhiteSpace(First(character));

    private static Rune First(string character)
    {
        // Half a pair from a damaged file reads as the replacement sign, which is none of the above.
        Rune.DecodeFromUtf16(character, out var first, out _);
        return first;
    }
}
