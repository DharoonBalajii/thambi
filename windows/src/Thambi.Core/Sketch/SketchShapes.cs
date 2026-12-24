namespace Thambi.Core.Sketch;

/// <summary>What a stroke of the student's pen looks like.</summary>
public enum SketchForm { AsDrawn, Circle, Box }

/// <summary>
/// Port of SketchShapes.swift, tested with the same strokes. What the student drew with the mouse
/// while talking: a rough loop becomes a clean circle, a rough rectangle a clean box, and with Shift
/// held the stroke is a straight line. Anything else stays exactly as it was drawn. Only about the
/// form of a stroke, so it works in logical units and in pixels alike.
/// </summary>
public static class SketchShapes
{
    /// <summary>A stroke is closed when its ends are this near each other, as a part of its size.</summary>
    public const double ClosedWithin = 0.2;
    /// <summary>A side of a box may lean this many degrees.</summary>
    public const double Leaning = 20;
    /// <summary>Most of a box's outline runs level or upright. Of a circle it is less than half.</summary>
    public const double BoxShare = 0.5;
    /// <summary>How far the outline may stray from the clean shape on average, as a part of half its size.</summary>
    public const double Straying = 0.16;
    /// <summary>A line held with Shift that leans less than this is made level or upright.</summary>
    public const double Levelling = 5;

    public static SketchForm Form(IReadOnlyList<PointD> points)
    {
        var bounds = ScreenSketchRules.BoundingRect(points);
        double size = Math.Max(bounds.Width, bounds.Height), narrow = Math.Min(bounds.Width, bounds.Height);
        // Going back and forth along a line of text is not a loop around it.
        if (points.Count < 4 || narrow < 12 || narrow < size * 0.04 || !IsClosed(points, size)) return SketchForm.AsDrawn;
        // Stretched to a square, so a flat loop around a line of text is judged like a round one.
        var center = bounds.Center;
        var outline = Evenly(points.Select(point => new PointD((point.X - center.X) / bounds.Width * 2, (point.Y - center.Y) / bounds.Height * 2)).ToArray());

        // Over a longer piece at a time, so the tremble of a hand does not count as a direction.
        const int piece = 6;
        if (outline.Count <= piece) return SketchForm.AsDrawn;
        double straight = 0, all = 0;
        for (var index = piece; index < outline.Count; index++)
        {
            double dx = outline[index].X - outline[index - piece].X, dy = outline[index].Y - outline[index - piece].Y;
            var step = Math.Sqrt(dx * dx + dy * dy);
            all += step;
            if (Math.Min(Math.Abs(dx), Math.Abs(dy)) <= step * Math.Sin(Leaning * Math.PI / 180)) straight += step;
        }
        var fromBox = outline.Average(point => Math.Abs(Math.Max(Math.Abs(point.X), Math.Abs(point.Y)) - 1));
        var fromCircle = outline.Average(point => Math.Abs(Math.Sqrt(point.X * point.X + point.Y * point.Y) - 1));
        if (fromBox < fromCircle) return fromBox <= Straying && straight >= all * BoxShare ? SketchForm.Box : SketchForm.AsDrawn;
        return fromCircle <= Straying ? SketchForm.Circle : SketchForm.AsDrawn;
    }

    /// <summary>The stroke redrawn cleanly, or unchanged when it is no shape we know.</summary>
    public static IReadOnlyList<PointD> Cleaned(IReadOnlyList<PointD> points)
    {
        var bounds = ScreenSketchRules.BoundingRect(points);
        switch (Form(points))
        {
            case SketchForm.Box:
                return [new(bounds.Left, bounds.Top), new(bounds.Right, bounds.Top), new(bounds.Right, bounds.Bottom), new(bounds.Left, bounds.Bottom), new(bounds.Left, bounds.Top)];
            case SketchForm.Circle:
            {
                var clean = new PointD[73];
                for (var step = 0; step < clean.Length; step++)
                {
                    var angle = step * 5 * Math.PI / 180;
                    clean[step] = new PointD(bounds.Center.X + bounds.Width / 2 * Math.Sin(angle), bounds.Center.Y + bounds.Height / 2 * Math.Cos(angle));
                }
                return clean;
            }
            default:
                return points;
        }
    }

    /// <summary>A straight line from the first point to the last, exactly level or upright when it nearly is.</summary>
    public static IReadOnlyList<PointD> Straightened(IReadOnlyList<PointD> points)
    {
        if (points.Count < 2) return points;
        PointD first = points[0], last = points[^1];
        double dx = Math.Abs(last.X - first.X), dy = Math.Abs(last.Y - first.Y), slope = Math.Tan(Levelling * Math.PI / 180);
        if (dy <= dx * slope) last = last with { Y = first.Y };
        else if (dx <= dy * slope) last = last with { X = first.X };
        return [first, last];
    }

    /// <summary>The ends meet, or the pen ran on a little past its start.</summary>
    private static bool IsClosed(IReadOnlyList<PointD> points, double size)
    {
        PointD first = points[0], last = points[^1];
        var part = Math.Max(1, points.Count / 5);
        if (ScreenSketchRules.Length(points) < size * 1.8) return false;
        return first.DistanceTo(last) <= size * ClosedWithin
            || points.Take(part).Any(point => point.DistanceTo(last) <= size * ClosedWithin / 2)
            || points.Skip(points.Count - part).Any(point => point.DistanceTo(first) <= size * ClosedWithin / 2);
    }

    /// <summary>The same line as 64 points at equal distances: a slow hand leaves many points close together.</summary>
    private static IReadOnlyList<PointD> Evenly(IReadOnlyList<PointD> points)
    {
        const int count = 64;
        var step = ScreenSketchRules.Length(points) / (count - 1);
        if (!(step > 0)) return points;
        var result = new List<PointD> { points[0] };
        var travelled = 0.0;
        for (var i = 1; i < points.Count; i++)
        {
            PointD from = points[i - 1], to = points[i];
            var length = from.DistanceTo(to);
            while (result.Count < count - 1 && length > 0 && travelled + length >= step * result.Count)
            {
                var part = (step * result.Count - travelled) / length;
                result.Add(new PointD(from.X + (to.X - from.X) * part, from.Y + (to.Y - from.Y) * part));
            }
            travelled += length;
        }
        result.Add(points[^1]);
        return result;
    }
}
