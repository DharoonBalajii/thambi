using System.Text;
using Thambi.Core.Study;

namespace Thambi.Core.Notes;

/// <summary>On which side a part of a line begins: words of Urdu, Arabic and Hebrew on the right. A space or a full stop goes with its neighbours.</summary>
public enum TextSide { Left, Right, Either }

/// <summary>
/// The measures of a note on A4 paper, and the rules that need no drawing (NotePDF.swift, with the
/// same tests).
/// </summary>
public static class NotePdfRules
{
    public const float PageWidth = 595, PageHeight = 842;
    public const float Margin = 56;
    public const float BodySize = 11;
    /// <summary>With more columns than this a table can't be read on A4, and its rows are written as lines.</summary>
    public const int MaximumColumns = 10;

    public static float HeadingSize(int level) => level switch { <= 1 => 20, 2 => 16, 3 => 13, _ => BodySize };

    /// <summary>"$x^2$" becomes "x²" everywhere but in code.</summary>
    public static string WithReadableFormulas(string markdown)
    {
        var isCode = false;
        return string.Join('\n', markdown.Replace("\r\n", "\n").Split('\n').Select(line =>
        {
            if (!line.Trim().StartsWith("```", StringComparison.Ordinal)) return isCode ? line : StudyMath.WithInlineFormulas(line);
            isCode = !isCode;
            return line;
        }));
    }

    /// <summary>How wide each column is: a column that needs less than its share gives the rest to the others.</summary>
    public static IReadOnlyList<float> ColumnWidths(IReadOnlyList<float> needed, float available)
    {
        var widths = needed.ToArray();
        var open = Enumerable.Range(0, widths.Length).ToList();
        var left = available;
        while (open.Count > 0)
        {
            var share = left / open.Count;
            var small = open.Where(column => needed[column] <= share).ToList();
            if (small.Count == 0)
            {
                foreach (var column in open) widths[column] = share;
                break;
            }
            left -= small.Sum(column => needed[column]);
            open.RemoveAll(small.Contains);
        }
        return widths;
    }

    /// <summary>Urdu, Arabic and Hebrew start at the right edge.</summary>
    public static bool ReadsFromTheRight(string text) => SideOf(text) == TextSide.Right;

    /// <summary>The side of the first letter. Digits have none on their own.</summary>
    public static TextSide SideOf(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF) return TextSide.Right;
            if (Rune.IsLetter(rune)) return TextSide.Left;
        }
        return TextSide.Either;
    }

    /// <summary>
    /// In which order the parts of a line stand on the paper, from left to right. An Urdu sentence runs
    /// from the right, and an English term in it still from the left.
    /// </summary>
    public static IReadOnlyList<int> VisualOrder(IReadOnlyList<TextSide> parts, bool startsRight)
    {
        var line = startsRight ? TextSide.Right : TextSide.Left;
        var sides = parts.ToArray();
        for (var i = 0; i < sides.Length; i++)
        {
            if (parts[i] != TextSide.Either) continue;
            var before = i == 0 ? line : sides[i - 1];
            var after = parts.Skip(i + 1).FirstOrDefault(side => side != TextSide.Either, line);
            sides[i] = before == after ? before : line;
        }
        var groups = new List<List<int>>();
        for (var i = 0; i < sides.Length; i++)
        {
            if (i > 0 && sides[i] == sides[i - 1]) groups[^1].Add(i);
            else groups.Add([i]);
        }
        foreach (var group in groups.Where(group => sides[group[0]] == TextSide.Right)) group.Reverse();
        if (startsRight) groups.Reverse();
        return groups.SelectMany(group => group).ToList();
    }
}
