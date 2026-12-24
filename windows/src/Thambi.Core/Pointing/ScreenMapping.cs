using Thambi.Core.Marks;
using Thambi.Core.Tags;

namespace Thambi.Core.Pointing;

/// <summary>
/// One monitor's screenshot, taken for a question.
/// </summary>
/// <param name="ImageData">JPEG bytes sent to the model.</param>
/// <param name="Label">"user's screen (cursor is here)" etc. The pixel size is appended when sent.</param>
/// <param name="MonitorBounds">The monitor in physical virtual-screen pixels (top-left origin).</param>
/// <param name="Scale">The monitor's DPI / 96 (1.0, 1.25, 1.5 ...).</param>
/// <param name="ScreenshotWidth">Width of <paramref name="ImageData"/> in pixels (the model's coordinate space).</param>
public sealed record ScreenCapture(
    byte[] ImageData,
    string Label,
    bool IsCursorScreen,
    RectD MonitorBounds,
    double Scale,
    int ScreenshotWidth,
    int ScreenshotHeight)
{
    /// <summary>The monitor's size in logical units (DIPs): what layout constants are measured in.</summary>
    public SizeD LogicalSize => new(MonitorBounds.Width / Scale, MonitorBounds.Height / Scale);

    /// <summary>" (1 private window was left out of this picture)", or empty. Tells the AI the
    /// painted-over part is on purpose.</summary>
    public string LeftOutNote { get; init; } = "";

    /// <summary>The label the model sees, with the pixel size it must use for coordinates.</summary>
    public string LabelForModel => $"{Label}{LeftOutNote} (image dimensions: {ScreenshotWidth}x{ScreenshotHeight} pixels)";
}

/// <summary>A point target placed on a real monitor, ready for the overlay.</summary>
/// <param name="LocalPoint">On the monitor, in logical units from its top-left corner.</param>
public sealed record ResolvedPointTarget(int MonitorIndex, PointD LocalPoint, string? Label, ScreenBusynessMap? LayoutMap);

/// <summary>An arrow's two ends, and how it gets from one to the other.</summary>
/// <param name="Bend">How far the middle bows out, as a part of the length. 0 is straight. Above 0 is to
/// the left of the way it travels, so an arrow going right bows upward.</param>
public readonly record struct MarkArrow(PointD From, PointD To, double Bend = 0);

/// <summary>
/// One mark placed on a real monitor (ScreenMark.swift). All places are in that monitor's logical
/// units, from its top-left corner.
/// </summary>
/// <param name="MonitorIndex">Which of the question's screenshots it belongs to. The order changes from
/// question to question; <see cref="Monitor"/> does not.</param>
/// <param name="LocalRect">The region it marks. An underline has no height and lies at its lower end; a
/// circle's is the square around it; a number, a tick and a cross have no size; an arrow's holds both
/// its ends.</param>
public sealed record ScreenMark(int MonitorIndex, MarkKind Kind, RectD LocalRect, string Label)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>The monitor it is on, in physical virtual-screen pixels.</summary>
    public RectD Monitor { get; init; }
    /// <summary>That monitor's size in logical units. Empty when it is not known.</summary>
    public SizeD ScreenSize { get; init; }
    /// <summary>The region as the AI wrote it, kept when <see cref="LocalRect"/> is moved to fit what is under it.</summary>
    public RectD SaidRect { get; init; } = LocalRect;
    public MarkArrow? Arrow { get; init; }
    /// <summary>The region already lies closely around its text or control (<see cref="MarkSnapping"/>), so
    /// the shape adds no more air.</summary>
    public bool FitsExactly { get; init; }
    /// <summary>The page under it is light, so it is drawn in the deeper colour.</summary>
    public bool IsOnLight { get; init; } = true;
    /// <summary>What was under it when it was placed (<see cref="ScreenBrightness.Fingerprint"/>). Empty when not known.</summary>
    public IReadOnlyList<byte> Fingerprint { get; init; } = [];
    /// <summary>Which of the possible places for its label hides the least (<see cref="MarkShape.CalmestLabelPlace"/>).</summary>
    public int LabelPlace { get; init; }

    /// <summary>True when the voice has come back to a mark that is already there: the same kind on the
    /// same monitor, with every edge (or both ends of an arrow) within 12 units.</summary>
    public bool IsSamePlace(ScreenMark other)
    {
        if (Kind != other.Kind || Monitor != other.Monitor) return false;
        if (Arrow is { } arrow && other.Arrow is { } otherArrow)
            return MarkPlacing.IsNear(arrow.From, otherArrow.From) && MarkPlacing.IsNear(arrow.To, otherArrow.To);
        return MarkPlacing.IsNear(LocalRect, other.LocalRect) || MarkPlacing.IsNear(SaidRect, other.SaidRect);
    }
}

/// <summary>
/// Port of CompanionManager.resolvePointTarget and MarkPlacing.place (Mac): screenshot pixels to the
/// monitor they came from. Windows needs no y-flip (both spaces are top-left), but does need the
/// monitor's scale: the screenshot is about 1152 px wide, the monitor may be 3840 physical pixels
/// at 150 %, which is 2560 logical units.
/// </summary>
public static class ScreenMapping
{
    /// <summary>Labels for the screenshots, the same words as the Mac so the prompt stays valid.</summary>
    public static string LabelFor(int index, int count, bool isCursorScreen) =>
        count == 1 ? "user's screen (cursor is here)"
        : isCursorScreen ? $"screen {index + 1} of {count} — cursor is on this screen (primary focus)"
        : $"screen {index + 1} of {count} — secondary screen";

    /// <summary>The screenshot size for a monitor: longest side <paramref name="maxDimension"/>, aspect kept.</summary>
    public static (int Width, int Height) ScreenshotSize(int monitorWidth, int monitorHeight, int maxDimension)
    {
        if (monitorWidth <= 0 || monitorHeight <= 0) return (maxDimension, maxDimension);
        var aspect = (double)monitorWidth / monitorHeight;
        return monitorWidth >= monitorHeight
            ? (maxDimension, Math.Max(1, (int)(maxDimension / aspect)))
            : (Math.Max(1, (int)(maxDimension * aspect)), maxDimension);
    }

    /// <summary>The monitor a tag names (1-based screen number), or the cursor's monitor.</summary>
    public static int? MonitorIndexFor(int? screenNumber, IReadOnlyList<ScreenCapture> captures)
    {
        if (screenNumber is { } number && number >= 1 && number <= captures.Count) return number - 1;
        for (var i = 0; i < captures.Count; i++) if (captures[i].IsCursorScreen) return i;
        return captures.Count > 0 ? 0 : null;
    }

    public static PointD ToLocal(double x, double y, ScreenCapture capture)
    {
        var clampedX = Math.Clamp(x, 0, capture.ScreenshotWidth);
        var clampedY = Math.Clamp(y, 0, capture.ScreenshotHeight);
        var logical = capture.LogicalSize;
        return new PointD(clampedX * logical.Width / capture.ScreenshotWidth, clampedY * logical.Height / capture.ScreenshotHeight);
    }

    public static ResolvedPointTarget? Resolve(PointTarget target, IReadOnlyList<ScreenCapture> captures, IReadOnlyList<ScreenBusynessMap?> maps)
    {
        if (MonitorIndexFor(target.ScreenNumber, captures) is not { } index) return null;
        var capture = captures[index];
        if (capture.ScreenshotWidth <= 0 || capture.ScreenshotHeight <= 0) return null;
        return new ResolvedPointTarget(index, ToLocal(target.Coordinate.X, target.Coordinate.Y, capture), target.Label,
            index < maps.Count ? maps[index] : null);
    }

    /// <summary>Where a mark goes, or null when it cannot be drawn (too small, no such monitor). A place
    /// off the picture is moved to its edge. <paramref name="maps"/> are the busy-areas maps of the same
    /// screenshots, in the same order, as far as they could be made.</summary>
    public static ScreenMark? Resolve(MarkTag tag, IReadOnlyList<ScreenCapture> captures, IReadOnlyList<ScreenBusynessMap?>? maps = null)
    {
        if (MonitorIndexFor(tag.ScreenNumber, captures) is not { } index) return null;
        var capture = captures[index];
        if (capture.ScreenshotWidth <= 0 || capture.ScreenshotHeight <= 0 || tag.Numbers.Count != tag.Kind.NumberCount()) return null;
        var map = maps is not null && index < maps.Count ? maps[index] : null;
        var size = capture.LogicalSize;

        var first = ToLocal(tag.Numbers[0], tag.Numbers[1], capture);
        var rect = new RectD(first.X, first.Y, 0, 0);
        MarkArrow? arrow = null;
        if (tag.Kind == MarkKind.Circle)
        {
            var radius = Math.Clamp(tag.Numbers[2] * size.Width / capture.ScreenshotWidth, 8, 400);
            rect = new RectD(first.X - radius, first.Y - radius, radius * 2, radius * 2);
        }
        else if (tag.Kind.NumberCount() == 4)
        {
            var second = ToLocal(tag.Numbers[2], tag.Numbers[3], capture);
            rect = new RectD(Math.Min(first.X, second.X), Math.Min(first.Y, second.Y), Math.Abs(second.X - first.X), Math.Abs(second.Y - first.Y));
            switch (tag.Kind)
            {
                case MarkKind.Arrow:
                    if (first.DistanceTo(second) < MarkPlacing.ShortestArrow) return null;
                    arrow = new MarkArrow(first, second, MarkPlacing.Bend(first, second, map));
                    break;
                case MarkKind.Bracket:
                    // It stands beside its lines, so its height is what counts.
                    if (rect.Height < MarkPlacing.SmallestWidth) return null;
                    break;
                case MarkKind.Spotlight:
                    // Dimming the whole screen around nothing would only hide it.
                    if (rect.Width < MarkPlacing.SmallestWidth || rect.Height < MarkPlacing.SmallestWidth) return null;
                    break;
                default:
                    if (rect.Width < MarkPlacing.SmallestWidth) return null;
                    // A line: no height, at the lower of the two ends.
                    if (tag.Kind == MarkKind.Underline) rect = new RectD(rect.X, rect.Bottom, rect.Width, 0);
                    break;
            }
        }

        var mark = new ScreenMark(index, tag.Kind, rect, tag.Label) { Monitor = capture.MonitorBounds, ScreenSize = size, Arrow = arrow };
        if (map is null) return mark;
        if (mark.Label.Length > 0) mark = mark with { LabelPlace = new MarkShape(mark).CalmestLabelPlace(mark.Label, size, map) };
        if (map.Brightness is not { } brightness) return mark;
        return mark with
        {
            IsOnLight = MarkPalette.IsLight(MarkPlacing.BrightnessUnder(mark, brightness)),
            Fingerprint = brightness.Fingerprint(MarkPlacing.LookedAt(mark)),
        };
    }
}

/// <summary>The rules that place a mark well (MarkPlacing in ScreenMark.swift): which way an arrow bends,
/// whether the page under it is light or dark, and what part of the screen it is about.</summary>
public static class MarkPlacing
{
    /// <summary>A box, band, underline or spotlight narrower than this marks nothing. In logical units.</summary>
    public const double SmallestWidth = 4;
    public const double ShortestArrow = 12;
    /// <summary>Two marks this close are the same mark.</summary>
    public const double SamePlace = 12;
    /// <summary>An arrow shorter than this is always straight.</summary>
    public const double ShortestBentArrow = 120;
    /// <summary>How far the middle of a bent arrow bows out, as a part of its length.</summary>
    public const double ArrowBend = 0.1;
    /// <summary>An arrow whose way is busier than this crosses something.</summary>
    public const double CrossesSomething = 0.05;

    /// <summary>Which way an arrow bends. A short one, or one with a clear way, is straight. One that would
    /// cross something bows out to the calmer side, unless both sides are as busy as the straight way.</summary>
    public static double Bend(PointD start, PointD end, ScreenBusynessMap? map)
    {
        if (map is null || start.DistanceTo(end) < ShortestBentArrow) return 0;
        ScreenBusynessMap known = map;
        double Busyness(double bend)
        {
            // The two ends lie on the things the arrow connects, so only the way between them counts.
            var arrow = new MarkArrow(start, end, bend);
            const int firstStep = 3, lastStep = 17;
            var total = 0.0;
            for (var step = firstStep; step < lastStep; step++)
                total += known.BusynessAlongSegment(MarkShape.PointOn(arrow, step / 20.0), MarkShape.PointOn(arrow, (step + 1) / 20.0));
            return total / (lastStep - firstStep);
        }
        double straight = Busyness(0), left = Busyness(ArrowBend), right = Busyness(-ArrowBend);
        if (!(straight > CrossesSomething && Math.Min(left, right) < straight)) return 0;
        return left <= right ? ArrowBend : -ArrowBend;
    }

    /// <summary>The average brightness where the mark's own ink will lie.</summary>
    public static double? BrightnessUnder(ScreenMark mark, ScreenBrightness brightness) =>
        mark.Kind == MarkKind.Highlight ? brightness.Mean(mark.LocalRect) : brightness.MeanAlong(new MarkShape(mark).Strokes);

    /// <summary>The part of the screen a mark is about, to compare with the same part later: its region
    /// with a little around it, the words above an underline, what an arrow points at.</summary>
    public static RectD LookedAt(ScreenMark mark)
    {
        var region = mark.LocalRect;
        switch (mark.Kind)
        {
            case MarkKind.Number or MarkKind.Tick or MarkKind.Cross or MarkKind.Arrow:
                var spot = mark.Arrow?.To ?? new PointD(region.X, region.Y);
                region = new RectD(spot.X - 100, spot.Y - 24, 200, 48);
                break;
            case MarkKind.Underline:
                region = new RectD(region.X, region.Y - 24, region.Width, 24);
                break;
        }
        return region.Inflate(8);
    }

    public static bool IsNear(PointD one, PointD other) => Math.Abs(one.X - other.X) <= SamePlace && Math.Abs(one.Y - other.Y) <= SamePlace;

    public static bool IsNear(RectD one, RectD other) =>
        IsNear(new PointD(one.Left, one.Top), new PointD(other.Left, other.Top)) && IsNear(new PointD(one.Right, one.Bottom), new PointD(other.Right, other.Bottom));
}
