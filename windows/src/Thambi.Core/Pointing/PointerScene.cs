namespace Thambi.Core.Pointing;

/// <summary>
/// Where everything goes when the mascot points at a target, in the monitor's logical units:
/// the mascot rests at <see cref="Buddy"/>, the arrow runs from <see cref="ArrowTail"/> to
/// <see cref="ArrowHead"/> (just short of the target, which stays visible), and the label sits in
/// <see cref="LabelRect"/> on the far side of the mascot.
/// </summary>
public sealed record PointerScene(PointD Target, PointD Buddy, PointD ArrowTail, PointD ArrowHead, string? Label, RectD? LabelRect)
{
    public const double BuddySize = 24;

    /// <summary>Everything this scene draws, padded for line width and anti-aliasing.</summary>
    public RectD Bounds
    {
        get
        {
            var bounds = new RectD(Buddy.X - BuddySize, Buddy.Y - BuddySize, BuddySize * 2, BuddySize * 2)
                .Union(RectD.FromEdges(Math.Min(ArrowTail.X, ArrowHead.X), Math.Min(ArrowTail.Y, ArrowHead.Y), Math.Max(ArrowTail.X, ArrowHead.X), Math.Max(ArrowTail.Y, ArrowHead.Y)))
                .Union(new RectD(Target.X - 6, Target.Y - 6, 12, 12));
            if (LabelRect is { } label) bounds = bounds.Union(label);
            return bounds.Inflate(8);
        }
    }

    /// <summary>Lays out a pointer with the Mac's content-aware placement.</summary>
    public static PointerScene For(PointD target, string? label, SizeD monitorSize, ScreenBusynessMap? busyness)
    {
        var bubbleSize = TargetArrowLayout.EstimatedBubbleSize(label);
        var buddy = TargetArrowLayout.BestBuddyRestingPosition(target, monitorSize, bubbleSize, busyness);
        var (tail, head) = TargetArrowLayout.ArrowEndpoints(target, buddy);
        RectD? labelRect = null;
        if (!string.IsNullOrWhiteSpace(label))
        {
            var center = TargetArrowLayout.BubbleCenter(buddy, target, bubbleSize, monitorSize);
            labelRect = new RectD(center.X - bubbleSize.Width / 2, center.Y - bubbleSize.Height / 2, bubbleSize.Width, bubbleSize.Height);
        }
        return new PointerScene(target, buddy, tail, head, label, labelRect);
    }
}

/// <summary>Eases a value from 0 to 1 (the mascot's flight to a target). Cubic ease-in-out.</summary>
public static class Easing
{
    public static double InOutCubic(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    public static PointD Lerp(PointD from, PointD to, double t) => new(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
}
