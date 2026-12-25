namespace Thambi.Core.Sketch;

/// <summary>
/// Which part of a monitor's picture the student's strokes cover. While a stroke is drawn only that part is
/// drawn again and handed to Windows, sixty times a second, and not the whole screen around it.
/// Everything is in pixels from the monitor's top-left corner.
/// </summary>
public static class SketchPaint
{
    /// <summary>The box around a stroke, with the white edge outside the line. Null when there is nothing to draw.</summary>
    public static RectD? StrokeArea(IReadOnlyList<PointD> points, RectD monitor, double lineWidth)
    {
        if (points.Count < 2) return null;
        // The edge is a line twice as wide, so it reaches one line width out. Smoothing adds a pixel.
        return OnMonitor(points, monitor).Inflate(lineWidth + 2);
    }

    /// <summary>The same for a stroke that is kept, with its number when it has one.</summary>
    public static RectD? SketchArea(StudentSketch sketch, double lineWidth)
    {
        if (StrokeArea(sketch.Points, sketch.MonitorBounds, lineWidth) is not { } stroke) return null;
        return Badge(sketch) is { } badge ? stroke.Union(badge.Inflate(lineWidth / 2 + 2)) : stroke;
    }

    /// <summary>Where a stroke's number is drawn. Null when it has none.</summary>
    public static RectD? Badge(StudentSketch sketch) => sketch.Number is null || sketch.Points.Count == 0
        ? null
        : ScreenSketchRules.BadgeCircle(OnMonitor(sketch.Points, sketch.MonitorBounds), sketch.MonitorBounds.Width, sketch.MonitorBounds.Height);

    public static RectD? Together(RectD? one, RectD? other) => one is { } first && other is { } second ? first.Union(second) : one ?? other;

    /// <summary>The whole pixels an area touches, inside a picture of this size. Null when it touches none.</summary>
    public static (int Left, int Top, int Right, int Bottom)? WholePixels(RectD? area, int width, int height)
    {
        if (area is not { } rect) return null;
        var left = (int)Math.Clamp(Math.Floor(rect.Left), 0, width);
        var top = (int)Math.Clamp(Math.Floor(rect.Top), 0, height);
        var right = (int)Math.Clamp(Math.Ceiling(rect.Right), 0, width);
        var bottom = (int)Math.Clamp(Math.Ceiling(rect.Bottom), 0, height);
        return right <= left || bottom <= top ? null : (left, top, right, bottom);
    }

    private static RectD OnMonitor(IReadOnlyList<PointD> points, RectD monitor)
    {
        var box = ScreenSketchRules.BoundingRect(points);
        return box with { X = box.X - monitor.X, Y = box.Y - monitor.Y };
    }
}
