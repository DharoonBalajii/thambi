using System.Globalization;
using System.Text;
using Thambi.Core.Pointing;

namespace Thambi.Core.Sketch;

/// <summary>One stroke the student drew while holding the talk keys, in physical virtual-screen
/// pixels (top-left origin), on the monitor at <see cref="MonitorBounds"/>.</summary>
public sealed record StudentSketch(Guid Id, IReadOnlyList<PointD> Points, RectD MonitorBounds, DateTimeOffset DrawnAt)
{
    public StudentSketch(IReadOnlyList<PointD> points, RectD monitorBounds, DateTimeOffset? drawnAt = null)
        : this(Guid.NewGuid(), points, monitorBounds, drawnAt ?? DateTimeOffset.Now) { }

    /// <summary>Its place in the question, from 1, when the student made two or more marks.</summary>
    public int? Number { get; init; }
}

/// <summary>The strokes drawn for the question being asked (the platform's drawing surface).</summary>
public interface IStudentSketches
{
    IReadOnlyList<StudentSketch> Snapshot();
    /// <summary>The answer is over: the marks fade a few seconds later, like Thambi's own.</summary>
    void ClearSoon();
    /// <summary>The answer was stopped, or the screen was switched off: the marks go at once.</summary>
    void Drop();
}

/// <summary>Draws the strokes into a screenshot (Services, with Skia).</summary>
public interface ISketchStamper
{
    /// <summary>The JPEG with the strokes on it, or null if it can't be read (then it goes as it was).</summary>
    byte[]? Stamp(IReadOnlyList<StudentSketch> sketches, byte[] jpeg, RectD monitorBounds);
}

/// <summary>
/// Draw while talking (ScreenSketch.swift on the Mac): while the talk keys are held the student can
/// drag the mouse to circle, underline or scribble over what they mean. The strokes are drawn into
/// that screen's picture in orange with a white edge (the student's pen; Thambi's own marks are
/// yellow) and the question says where they are, so "what is this?" means the part they circled. Two
/// or more are numbered. Nothing is stored: strokes live in memory until the answer has been spoken.
/// </summary>
public static class ScreenSketchRules
{
    /// <summary>Strokes older than this belong to an earlier question and are not sent.</summary>
    public static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(120);
    /// <summary>A stroke shorter than this (in pixels) was a click, not a mark.</summary>
    public const double ShortestStroke = 12;
    /// <summary>At most this many points per stroke are kept.</summary>
    public const int MostPoints = 300;

    /// <summary>Drops points that add nothing to the shape (Ramer-Douglas-Peucker), then thins evenly
    /// if still too many. The first and last points are always kept.</summary>
    public static IReadOnlyList<PointD> Simplified(IReadOnlyList<PointD> points, double tolerance = 1.5)
    {
        if (points.Count <= 2) return points.ToArray();
        var keep = new bool[points.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int Start, int End)>();
        stack.Push((0, points.Count - 1));
        while (stack.Count > 0)
        {
            var (start, end) = stack.Pop();
            if (end <= start + 1) continue;
            var farthest = start;
            var farthestDistance = 0.0;
            for (var index = start + 1; index < end; index++)
            {
                var distance = DistanceFromLine(points[index], points[start], points[end]);
                if (distance > farthestDistance) { farthestDistance = distance; farthest = index; }
            }
            if (farthestDistance > tolerance)
            {
                keep[farthest] = true;
                stack.Push((start, farthest));
                stack.Push((farthest, end));
            }
        }
        var result = points.Where((_, i) => keep[i]).ToList();
        if (result.Count > MostPoints)
        {
            var step = (double)(result.Count - 1) / (MostPoints - 1);
            result = Enumerable.Range(0, MostPoints).Select(i => result[(int)Math.Round(i * step)]).ToList();
        }
        return result;
    }

    private static double DistanceFromLine(PointD point, PointD lineStart, PointD lineEnd)
    {
        var dx = lineEnd.X - lineStart.X;
        var dy = lineEnd.Y - lineStart.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) return Math.Sqrt(Math.Pow(point.X - lineStart.X, 2) + Math.Pow(point.Y - lineStart.Y, 2));
        return Math.Abs(dy * point.X - dx * point.Y + lineEnd.X * lineStart.Y - lineEnd.Y * lineStart.X) / length;
    }

    public static double Length(IReadOnlyList<PointD> points)
    {
        var total = 0.0;
        for (var i = 1; i < points.Count; i++) total += Math.Sqrt(Math.Pow(points[i].X - points[i - 1].X, 2) + Math.Pow(points[i].Y - points[i - 1].Y, 2));
        return total;
    }

    /// <summary>True when the stroke is worth keeping: long enough to be a mark, not a click.</summary>
    public static bool IsMark(IReadOnlyList<PointD> points) => points.Count >= 3 && Length(points) >= ShortestStroke;

    /// <summary>A stroke as it is kept: straight when Shift was held, a clean circle or box when it is
    /// roughly one, otherwise as it was drawn with needless points dropped. Null for a click.</summary>
    public static IReadOnlyList<PointD>? Finished(IReadOnlyList<PointD> points, bool isStraight = false)
    {
        if (!IsMark(points)) return null;
        if (!isStraight) return SketchShapes.Cleaned(Simplified(points));
        var line = SketchShapes.Straightened(points);
        return Length(line) >= ShortestStroke ? line : null;
    }

    /// <summary>The strokes of this question in the order they were drawn, numbered when there are two or more.</summary>
    public static IReadOnlyList<StudentSketch> Numbered(IReadOnlyList<StudentSketch> sketches, DateTimeOffset now)
    {
        var fresh = sketches.Where(s => now - s.DrawnAt <= FreshFor).ToList();
        return fresh.Select((sketch, index) => sketch with { Number = fresh.Count > 1 ? index + 1 : null }).ToList();
    }

    /// <summary>Where a stroke's number goes: on the top-left corner of the box around it, which a loop
    /// leaves empty, and always whole on the picture. Pixels, from the top left.</summary>
    public static RectD BadgeCircle(RectD stroke, double pixelWidth, double pixelHeight)
    {
        var radius = Math.Max(11, pixelWidth / 96);
        var margin = radius + 3;
        var x = Math.Min(Math.Max(stroke.Left, margin), Math.Max(margin, pixelWidth - margin));
        var y = Math.Min(Math.Max(stroke.Top, margin), Math.Max(margin, pixelHeight - margin));
        return new RectD(x - radius, y - radius, radius * 2, radius * 2);
    }

    /// <summary>A loop (circle, lasso) when the ends meet again; otherwise a line (underline, arrow, scribble).</summary>
    public static bool IsLoop(IReadOnlyList<PointD> points)
    {
        if (points.Count < 4) return false;
        var bounds = BoundingRect(points);
        var diagonal = Math.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height);
        if (diagonal < 20) return false;
        var gap = Math.Sqrt(Math.Pow(points[^1].X - points[0].X, 2) + Math.Pow(points[^1].Y - points[0].Y, 2));
        return gap <= Math.Max(30, diagonal * 0.3) && Length(points) >= diagonal * 1.5;
    }

    public static RectD BoundingRect(IReadOnlyList<PointD> points)
    {
        if (points.Count == 0) return default;
        double minX = points[0].X, maxX = minX, minY = points[0].Y, maxY = minY;
        foreach (var point in points)
        {
            minX = Math.Min(minX, point.X); maxX = Math.Max(maxX, point.X);
            minY = Math.Min(minY, point.Y); maxY = Math.Max(maxY, point.Y);
        }
        return RectD.FromEdges(minX, minY, maxX, maxY);
    }

    /// <summary>A virtual-screen point as a pixel in that monitor's screenshot.</summary>
    public static PointD PixelPoint(PointD point, RectD monitor, double pixelWidth, double pixelHeight)
    {
        if (monitor.Width <= 0 || monitor.Height <= 0) return new PointD(0, 0);
        var x = (point.X - monitor.X) / monitor.Width * pixelWidth;
        var y = (point.Y - monitor.Y) / monitor.Height * pixelHeight;
        return new PointD(Math.Clamp(x, 0, pixelWidth), Math.Clamp(y, 0, pixelHeight));
    }

    /// <summary>The strokes that belong to a monitor and to this question.</summary>
    public static IReadOnlyList<StudentSketch> On(IReadOnlyList<StudentSketch> sketches, RectD monitor, DateTimeOffset now) =>
        sketches.Where(s => s.MonitorBounds == monitor && now - s.DrawnAt <= FreshFor).ToList();

    /// <summary>What the AI is told about the strokes, or null when there are none. The captures are
    /// in the order they are sent, so "screen 2" matches the second picture.</summary>
    public static string? PromptNote(IReadOnlyList<StudentSketch> sketches, IReadOnlyList<ScreenCapture> captures, DateTimeOffset now)
    {
        var lines = new List<string>();
        for (var index = 0; index < captures.Count; index++)
        {
            var capture = captures[index];
            foreach (var sketch in On(sketches, capture.MonitorBounds, now))
            {
                var pixels = sketch.Points.Select(p => PixelPoint(p, capture.MonitorBounds, capture.ScreenshotWidth, capture.ScreenshotHeight)).ToList();
                var rect = BoundingRect(pixels);
                var place = string.Create(CultureInfo.InvariantCulture,
                    $"from ({(int)Math.Floor(rect.Left)},{(int)Math.Floor(rect.Top)}) to ({(int)Math.Ceiling(rect.Right)},{(int)Math.Ceiling(rect.Bottom)}) in screenshot pixels");
                var shape = IsLoop(sketch.Points) ? "a loop around the area" : "a line over the area";
                lines.Add($"- {(sketch.Number is { } number ? $"mark {number}, " : "")}screen {index + 1}: {shape} {place}");
            }
        }
        if (lines.Count == 0) return null;
        var count = lines.Count == 1 ? "one mark" : $"{lines.Count} marks";
        var shown = lines.Count == 1 ? "the orange line" : "the numbered orange lines";
        var note = new StringBuilder();
        note.Append("\n\n(while asking, the user drew ").Append(count).Append(" on the screen with the mouse, shown as ").Append(shown).Append(" in the screenshot:\n");
        note.Append(string.Join("\n", lines)).Append('\n');
        note.Append("\"this\", \"here\" and \"that\" mean what they marked. answer about it first, and point at it if pointing helps. ")
            .Append(shown).Append(lines.Count == 1 ? " is" : " are").Append(" theirs, not part of the page.)");
        return note.ToString();
    }
}
