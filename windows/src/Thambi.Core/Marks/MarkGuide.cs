using Thambi.Core.Design;
using Thambi.Core.Pointing;

namespace Thambi.Core.Marks;

/// <summary>
/// Port of MarkGuide.swift. Where the buddy goes when he draws a mark, and where the small "Clear"
/// chip stands: he flies to where the line begins, follows it with the tip of his head, and steps
/// aside to a calm spot that covers nothing of the mark. The chip goes close to the newest mark, and
/// never onto one. Places are the monitor's logical units, from its top left.
/// </summary>
public static class MarkGuide
{
    /// <summary>The buddy's head on the overlay. Its sharp corner, at the top left, is the tip of his pen.</summary>
    public const double BuddySize = PointerScene.BuddySize;
    /// <summary>Air between a mark and the buddy resting beside it, or the chip.</summary>
    public const double Air = 10;
    /// <summary>Nothing is placed nearer to the edge of the screen than this.</summary>
    public const double ScreenEdge = 8;

    /// <summary>He is quick on his way to a mark: the voice is already talking about it. In seconds.</summary>
    public static double FlightDuration(double distance) => Math.Min(Math.Max(distance / 1600, 0.15), 0.55);

    /// <summary>Where the middle of his head is while its tip is on the pen.</summary>
    public static PointD HoldingPen(PointD tip) => new(tip.X + BuddySize / 2, tip.Y + BuddySize / 2);

    /// <summary>Where he waits after drawing: close to the end of the line, off everything in
    /// <paramref name="taken"/>, where the page is calmest. When there is no such place he goes to the
    /// freest corner of the screen.</summary>
    public static PointD RestingSpot(PointD end, RectD mark, IReadOnlyList<RectD> taken, SizeD screen, ScreenBusynessMap? layoutMap = null)
    {
        var size = new SizeD(BuddySize, BuddySize);
        RectD? best = null;
        var least = double.PositiveInfinity;
        foreach (var spot in Places(size, mark, screen))
        {
            if (taken.Any(region => Meet(region.Inflate(Air / 2), spot))) continue;
            var cost = (layoutMap?.MeanBusyness(spot.Inflate(4)) ?? 0) * 4.0 + spot.Center.DistanceTo(end) / 400;
            if (cost >= least) continue;
            least = cost;
            best = spot;
        }
        return (best ?? FreestCorner(size, taken, screen)).Center;
    }

    /// <summary>Where the chip goes: under the newest mark by preference, off every mark in
    /// <paramref name="taken"/> when that can be done, and never on the newest one unless that fills the screen.</summary>
    public static RectD ChipRect(SizeD size, RectD newest, IReadOnlyList<RectD> taken, SizeD screen)
    {
        var around = Places(size, newest, screen).Where(place => !Meet(place, newest)).ToList();
        foreach (var place in around)
            if (!taken.Any(region => Meet(region, place))) return place;
        return around.Count > 0 ? around[0] : FreestCorner(size, taken, screen);
    }

    /// <summary>Places just outside a region, whole on the screen: below, above, right and left of it, first
    /// at its near end, then its middle, then its far end.</summary>
    private static List<RectD> Places(SizeD size, RectD region, SizeD screen)
    {
        double[] columns = [region.Left, region.Center.X - size.Width / 2, region.Right - size.Width];
        double[] rows = [region.Top, region.Center.Y - size.Height / 2, region.Bottom - size.Height];
        var corners = new List<PointD>();
        foreach (var y in new[] { region.Bottom + Air, region.Top - Air - size.Height }) corners.AddRange(columns.Select(x => new PointD(x, y)));
        foreach (var x in new[] { region.Right + Air, region.Left - Air - size.Width }) corners.AddRange(rows.Select(y => new PointD(x, y)));

        double left = ScreenEdge, top = ScreenEdge, right = screen.Width - ScreenEdge, bottom = screen.Height - ScreenEdge;
        var result = new List<RectD>();
        foreach (var corner in corners)
        {
            // A place that only sticks out along the region is moved along it: a mark at the edge.
            var place = new RectD(Math.Min(Math.Max(corner.X, left), right - size.Width), Math.Min(Math.Max(corner.Y, top), bottom - size.Height), size.Width, size.Height);
            var isOnScreen = place.Left >= left && place.Top >= top && place.Right <= right + 0.001 && place.Bottom <= bottom + 0.001;
            if (isOnScreen && !Meet(place, region.Inflate(Air / 2))) result.Add(place);
        }
        return result;
    }

    /// <summary>The corner of the screen that covers the least of what is taken, the lower right one first.</summary>
    private static RectD FreestCorner(SizeD size, IReadOnlyList<RectD> taken, SizeD screen)
    {
        double right = screen.Width - ScreenEdge - size.Width, bottom = screen.Height - ScreenEdge - size.Height;
        RectD[] corners = [new(right, bottom, size.Width, size.Height), new(ScreenEdge, bottom, size.Width, size.Height), new(right, ScreenEdge, size.Width, size.Height), new(ScreenEdge, ScreenEdge, size.Width, size.Height)];
        double Covered(RectD corner) => taken.Sum(region =>
        {
            var shared = region.Intersect(corner);
            return shared.Width * shared.Height;
        });
        return corners.MinBy(Covered); // the first of equals
    }

    /// <summary>True when two places share something. An underline has no height, and still takes its place.</summary>
    private static bool Meet(RectD one, RectD other) =>
        one.Left < other.Right && other.Left < one.Right && one.Top < other.Bottom && other.Top < one.Bottom;
}

/// <summary>A mark the buddy draws: which one, on which monitor, and when its line starts and ends.
/// Times are seconds on the overlay's clock.</summary>
/// <param name="Monitor">In physical pixels, as in <see cref="ScreenMark.Monitor"/>.</param>
/// <param name="RestingSpot">Where the middle of his head is while he waits afterwards.</param>
public sealed record MarkDrawing(Guid Id, RectD Monitor, MarkShape Shape, double StartsAt, double EndsAt, PointD RestingSpot)
{
    /// <summary>From here on he stands beside the mark.</summary>
    public double RestsFrom => EndsAt + MarkMotion.Slow;

    /// <summary>Where the middle of his head is: on his way from <paramref name="takeoff"/>, which he left at
    /// <paramref name="leftAt"/>, then with his tip on the pen, then stepping aside.</summary>
    public PointD BuddyAt(double time, PointD takeoff, double leftAt)
    {
        if (time < StartsAt) return Easing.Lerp(takeoff, MarkGuide.HoldingPen(Shape.Start), MarkMotion.InOut((time - leftAt) / (StartsAt - leftAt)));
        if (time < EndsAt) return MarkGuide.HoldingPen(Shape.PenTip(MarkMotion.InOut((time - StartsAt) / (EndsAt - StartsAt))));
        return Easing.Lerp(MarkGuide.HoldingPen(Shape.PenTip(1)), RestingSpot, MarkMotion.InOut((time - EndsAt) / MarkMotion.Slow));
    }
}
