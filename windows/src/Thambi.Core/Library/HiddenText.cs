using Thambi.Core.Marks;

namespace Thambi.Core.Library;

/// <summary>
/// Which letters of a PDF page are left out when it is added to the library (HiddenText.swift): those
/// a student could not see on the page, but the AI would read. Tiny letters, letters outside the page,
/// and letters in the colour of what is behind them. Only the rule, tested on both sides with
/// Tests/fixtures/hidden-text/cases.json.
/// </summary>
public static class HiddenText
{
    /// <summary>Letters smaller than this, in points as they stand on the page, can't be read.</summary>
    public const double SmallestSize = 3;
    /// <summary>Below this the text is as light, or as dark, as what is behind it. The faintest grey people really use on white is above it.</summary>
    public const double LeastContrast = 1.15;
    /// <summary>Red on a grey that is just as dark can still be read. It has to be the same colour too: no
    /// part of it (red, green, blue, from 0 to 255) further away than this.</summary>
    public const double SameColor = 64;
    /// <summary>A picture over at least this much of the page is the page.</summary>
    public const double WholePageShare = 0.8;

    public readonly record struct Area(double Left, double Bottom, double Right, double Top);

    /// <summary>Some letters that stand together and look the same.</summary>
    /// <param name="Letters">How many, without spaces.</param>
    /// <param name="Color">"#RRGGBB", or null when it isn't one colour or isn't known. Then it is not judged.</param>
    public sealed record Run(int Letters, double Size, Area Area, string? Color = null, string? Behind = null);

    public static bool IsHidden(Run run, Area page) =>
        run.Size < SmallestSize
        || run.Area.Right <= page.Left || run.Area.Left >= page.Right || run.Area.Top <= page.Bottom || run.Area.Bottom >= page.Top
        || (run.Color is { } color && run.Behind is { } behind && LooksTheSame(color, behind));

    public static bool LooksTheSame(string color, string behind)
    {
        var one = MarkPalette.Rgb(color);
        var other = MarkPalette.Rgb(behind);
        var distance = Math.Max(Math.Abs(one.Red - other.Red), Math.Max(Math.Abs(one.Green - other.Green), Math.Abs(one.Blue - other.Blue)));
        return distance <= SameColor && MarkPalette.Contrast(color, behind) < LeastContrast;
    }

    /// <summary>The places in <paramref name="runs"/> of those to leave out. None when it would be more than
    /// half of the letters: then it is the page that is unusual, and losing its words would be worse.</summary>
    public static IReadOnlyList<int> LeftOut(IReadOnlyList<Run> runs, Area page)
    {
        var hidden = Enumerable.Range(0, runs.Count).Where(place => IsHidden(runs[place], page)).ToArray();
        return hidden.Sum(place => runs[place].Letters) * 2 > runs.Sum(run => run.Letters) ? [] : hidden;
    }

    /// <summary>A scanned page carries its words as letters nobody sees, laid over or under the picture of
    /// the page. Nothing is ever left out of one.</summary>
    /// <param name="pictureShare">How much of the page is covered by pictures, 0 to 1.</param>
    /// <param name="unseen">How many of the letters are written without being painted, or are covered by the picture.</param>
    public static bool IsScan(double pictureShare, int unseen, int letters) => pictureShare >= WholePageShare && unseen > 0 && unseen * 2 >= letters;
}
