using Thambi.Core.Pointing;
using Thambi.Core.Tags;

namespace Thambi.Core.Marks;

/// <summary>
/// Port of MarkSnapping.swift. Marks that fit what they mark. The AI's boxes are often a little off,
/// so a box, a band or an underline is moved onto the text line or control that is really there, when
/// exactly one fits. The candidates come from what is already at hand: names from UI Automation, or
/// text lines read on this PC from the screenshot that was taken anyway.
/// </summary>
public static class MarkSnapping
{
    /// <summary>The two must share at least this much of the smaller one.</summary>
    public const double SmallestOverlap = 0.6;
    /// <summary>The candidate must be between half and twice the size of the mark.</summary>
    public const double SmallestSize = 0.5;
    public const double LargestSize = 2;
    /// <summary>Air left around the candidate, in logical units.</summary>
    public const double Air = 3;
    /// <summary>Candidates this close are the same thing, found in two ways.</summary>
    public const double SameThing = 4;
    /// <summary>Reading the text lines may take this long. After that the mark is drawn where the AI said.</summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(0.4);

    public static bool CanSnap(MarkKind kind) => kind is MarkKind.Box or MarkKind.Highlight or MarkKind.Underline;

    /// <summary>The mark moved onto the one candidate that fits, or unchanged. Never a place that is not a
    /// candidate: with none, or with two to choose from, the AI's own place is kept.</summary>
    public static ScreenMark Snapped(ScreenMark mark, IEnumerable<RectD> candidates)
    {
        if (!CanSnap(mark.Kind) || mark.FitsExactly) return mark;
        var fitting = new List<RectD>();
        foreach (var candidate in candidates)
            if (Fits(candidate, mark) && !fitting.Any(known => IsSameThing(known, candidate))) fitting.Add(candidate);
        if (fitting.Count != 1) return mark;
        var place = fitting[0].Inflate(Air);
        return mark with
        {
            LocalRect = mark.Kind == MarkKind.Underline ? new RectD(place.Left, place.Bottom, place.Width, 0) : place,
            FitsExactly = true,
        };
    }

    private static bool Fits(RectD candidate, ScreenMark mark)
    {
        var region = mark.LocalRect;
        if (candidate.IsEmpty) return false;
        var across = Math.Min(candidate.Right, region.Right) - Math.Max(candidate.Left, region.Left);
        if (mark.Kind == MarkKind.Underline)
        {
            // A line has no area: it belongs to the text it runs under, from the middle of the letters
            // to half a line below them, and only its width can be compared.
            if (!(region.Width > 0) || region.Top < candidate.Center.Y || region.Top > candidate.Bottom + candidate.Height / 2) return false;
            return across >= SmallestOverlap * Math.Min(candidate.Width, region.Width) && IsAboutAsLarge(candidate.Width, region.Width);
        }
        var down = Math.Min(candidate.Bottom, region.Bottom) - Math.Max(candidate.Top, region.Top);
        if (region.IsEmpty || across <= 0 || down <= 0) return false;
        double area = candidate.Width * candidate.Height, marked = region.Width * region.Height;
        return across * down >= SmallestOverlap * Math.Min(area, marked) && IsAboutAsLarge(area, marked);
    }

    private static bool IsAboutAsLarge(double candidate, double marked) => candidate >= SmallestSize * marked && candidate <= LargestSize * marked;

    private static bool IsSameThing(RectD one, RectD other) =>
        Math.Abs(one.Left - other.Left) <= SameThing && Math.Abs(one.Top - other.Top) <= SameThing
        && Math.Abs(one.Right - other.Right) <= SameThing && Math.Abs(one.Bottom - other.Bottom) <= SameThing;
}
