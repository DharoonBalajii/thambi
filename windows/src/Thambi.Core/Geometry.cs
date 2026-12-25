namespace Thambi.Core;

/// <summary>A point in pixels. Top-left origin, y grows downward (screen and screenshot space).</summary>
public readonly record struct PointD(double X, double Y)
{
    public static PointD operator +(PointD a, PointD b) => new(a.X + b.X, a.Y + b.Y);
    public static PointD operator -(PointD a, PointD b) => new(a.X - b.X, a.Y - b.Y);
    public static PointD operator *(PointD a, double factor) => new(a.X * factor, a.Y * factor);
    public double DistanceTo(PointD other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}

public readonly record struct SizeD(double Width, double Height);

/// <summary>An axis-aligned rectangle. Top-left origin.</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public PointD Center => new(X + Width / 2, Y + Height / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static RectD FromEdges(double left, double top, double right, double bottom) =>
        new(left, top, right - left, bottom - top);

    public bool Contains(PointD point) => point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;

    /// <summary>The overlap of two rectangles, or an empty rectangle when they do not meet.</summary>
    public RectD Intersect(RectD other)
    {
        var left = Math.Max(Left, other.Left);
        var top = Math.Max(Top, other.Top);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? new RectD(left, top, 0, 0) : FromEdges(left, top, right, bottom);
    }

    public RectD Union(RectD other) => FromEdges(
        Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public RectD Inflate(double amount) => new(X - amount, Y - amount, Width + 2 * amount, Height + 2 * amount);

    /// <summary>How far a point is outside this rectangle. 0 inside it and on its edges.</summary>
    public double DistanceTo(PointD point)
    {
        var x = Math.Max(0, Math.Max(Left - point.X, point.X - Right));
        var y = Math.Max(0, Math.Max(Top - point.Y, point.Y - Bottom));
        return Math.Sqrt(x * x + y * y);
    }

    /// <summary>Which of these rectangles a point is in, or else is nearest to. -1 when there are none.</summary>
    public static int IndexAt(IReadOnlyList<RectD> rects, PointD point)
    {
        var nearest = -1;
        var distance = double.PositiveInfinity;
        for (var index = 0; index < rects.Count; index++)
        {
            if (rects[index].Contains(point)) return index;
            var away = rects[index].DistanceTo(point);
            if (away >= distance) continue;
            (nearest, distance) = (index, away);
        }
        return nearest;
    }
}
