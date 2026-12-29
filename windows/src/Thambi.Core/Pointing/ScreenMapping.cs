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

/// <summary>A box, underline or circle placed on a real monitor, in logical units from its top-left corner.</summary>
public sealed record ScreenMark(int MonitorIndex, MarkKind Kind, RectD LocalRect, string Label)
{
    public PointD? Start { get; init; }
    public PointD? End { get; init; }
    public double Progress { get; init; } = 1;
    public RectD? LabelRect { get; init; }
}

/// <summary>
/// Port of CompanionManager.resolvePointTarget / resolveScreenMark (Mac): screenshot pixels to the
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

    public static ScreenMark? Resolve(MarkTag tag, IReadOnlyList<ScreenCapture> captures)
    {
        if (MonitorIndexFor(tag.ScreenNumber, captures) is not { } index) return null;
        var capture = captures[index];
        if (capture.ScreenshotWidth <= 0 || capture.ScreenshotHeight <= 0) return null;
        RectD rect;
        if (tag.Numbers.Count != (tag.Kind == MarkKind.Circle ? 3 : 4) || !Enum.IsDefined(tag.Kind) ||
            tag.Numbers.Any(n => !double.IsFinite(n))) return null;
        switch (tag.Kind)
        {
            case MarkKind.Arrow:
            case MarkKind.Compare:
            case MarkKind.Dashed:
            case MarkKind.Curve:
            {
                var start = ToLocal(tag.Numbers[0], tag.Numbers[1], capture);
                var end = ToLocal(tag.Numbers[2], tag.Numbers[3], capture);
                if (start.DistanceTo(end) < 8) return null;
                return new ScreenMark(index, tag.Kind, RectD.FromEdges(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                    Math.Max(start.X, end.X), Math.Max(start.Y, end.Y)), tag.Label) { Start = start, End = end };
            }
            case MarkKind.Highlight:
            case MarkKind.Bracket:
            case MarkKind.Box:
            case MarkKind.Underline:
            {
                var first = ToLocal(tag.Numbers[0], tag.Numbers[1], capture);
                var second = ToLocal(tag.Numbers[2], tag.Numbers[3], capture);
                var left = Math.Min(first.X, second.X);
                var width = Math.Abs(second.X - first.X);
                rect = tag.Kind == MarkKind.Underline
                    // A line: no height, at the lower of the two ends.
                    ? new RectD(left, Math.Max(first.Y, second.Y), width, 0)
                    : new RectD(left, Math.Min(first.Y, second.Y), width, Math.Abs(second.Y - first.Y));
                if (rect.Width < 4) return null;
                break;
            }
            default:
            {
                var center = ToLocal(tag.Numbers[0], tag.Numbers[1], capture);
                var scaleX = capture.LogicalSize.Width / capture.ScreenshotWidth;
                var radius = Math.Clamp(tag.Numbers[2] * scaleX, 8, 400);
                rect = new RectD(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                break;
            }
        }
        return new ScreenMark(index, tag.Kind, rect, tag.Label);
    }
}
