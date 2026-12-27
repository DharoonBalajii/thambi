namespace Thambi.Core.Pointing;

/// <summary>
/// Port of TargetArrowLayout.swift. The thing being pointed at must never be covered, so the
/// mascot and its label rest away from the target, at the tail of an arrow whose head stops just
/// short of it:   [label][mascot] ───────────▶ ·target
/// Units are the monitor's logical units (DIPs), the same as points on the Mac.
/// </summary>
public static class TargetArrowLayout
{
    public const double GapBetweenArrowHeadAndTarget = 12;
    public const double ArrowLength = 95;
    public const double GapBetweenBuddyAndArrowTail = 14;
    public const double ScreenEdgePadding = 20;
    private const double DiagonalUnit = 0.70710678;

    public static double BuddyDistanceFromTarget => GapBetweenArrowHeadAndTarget + ArrowLength + GapBetweenBuddyAndArrowTail;

    /// <summary>Up and to the left of the target by default, flipping only when there is no room.</summary>
    public static PointD BuddyRestingPosition(PointD target, SizeD screenSize)
    {
        var diagonal = BuddyDistanceFromTarget * DiagonalUnit;
        var horizontalSign = target.X - diagonal >= ScreenEdgePadding ? -1 : 1;
        var verticalSign = target.Y - diagonal >= ScreenEdgePadding ? -1 : 1;
        return new PointD(
            Math.Clamp(target.X + horizontalSign * diagonal, ScreenEdgePadding, Math.Max(ScreenEdgePadding, screenSize.Width - ScreenEdgePadding)),
            Math.Clamp(target.Y + verticalSign * diagonal, ScreenEdgePadding, Math.Max(ScreenEdgePadding, screenSize.Height - ScreenEdgePadding)));
    }

    /// <summary>
    /// Content-aware placement: tries 24 directions and 4 arrow lengths and picks the one where the
    /// arrow, the mascot and the label cover the least text. Falls back to the simple placement.
    /// </summary>
    public static PointD BestBuddyRestingPosition(PointD target, SizeD screenSize, SizeD bubbleSize, ScreenBusynessMap? busyness)
    {
        if (busyness is null) return BuddyRestingPosition(target, screenSize);

        double[] candidateArrowLengths = [60, 85, 110, 140];
        const int directionStepCount = 24;
        const double preferredAngle = -3 * Math.PI / 4; // up-left, the classic look; only a tie-breaker
        (float Score, PointD Position)? best = null;

        foreach (var arrowLength in candidateArrowLengths)
        {
            var distance = GapBetweenArrowHeadAndTarget + arrowLength + GapBetweenBuddyAndArrowTail;
            for (var step = 0; step < directionStepCount; step++)
            {
                var angle = step * 2 * Math.PI / directionStepCount;
                var candidate = new PointD(target.X + Math.Cos(angle) * distance, target.Y + Math.Sin(angle) * distance);
                if (candidate.X < ScreenEdgePadding || candidate.Y < ScreenEdgePadding
                    || candidate.X > screenSize.Width - ScreenEdgePadding || candidate.Y > screenSize.Height - ScreenEdgePadding) continue;

                var (tail, head) = ArrowEndpoints(target, candidate);
                var arrowBusyness = busyness.BusynessAlongSegment(tail, head);

                var labelCenter = BubbleCenter(candidate, target, bubbleSize, screenSize);
                var labelRect = new RectD(labelCenter.X - bubbleSize.Width / 2, labelCenter.Y - bubbleSize.Height / 2, bubbleSize.Width, bubbleSize.Height);
                // The label must never sit on the target itself.
                var dx = Math.Max(Math.Max(labelRect.Left - target.X, 0), target.X - labelRect.Right);
                var dy = Math.Max(Math.Max(labelRect.Top - target.Y, 0), target.Y - labelRect.Bottom);
                if (Math.Sqrt(dx * dx + dy * dy) < 40) continue;
                var labelBusyness = busyness.MeanBusyness(labelRect);
                var cursorBusyness = busyness.MeanBusyness(new RectD(candidate.X - 12, candidate.Y - 12, 24, 24));

                var angleFromPreferred = Math.Abs(angle - preferredAngle) % (2 * Math.PI);
                if (angleFromPreferred > Math.PI) angleFromPreferred = 2 * Math.PI - angleFromPreferred;

                var score = 3.0f * arrowBusyness + 2.5f * labelBusyness + 2.0f * cursorBusyness
                    + 0.10f * (float)(arrowLength / 140) + 0.06f * (float)(angleFromPreferred / Math.PI);
                if (best is null || score < best.Value.Score) best = (score, candidate);
            }
        }
        return best?.Position ?? BuddyRestingPosition(target, screenSize);
    }

    /// <summary>11pt medium text plus padding: accurate enough to choose where the label goes.</summary>
    public static SizeD EstimatedBubbleSize(string? label)
    {
        var characters = label?.Length ?? 10;
        return new SizeD(Math.Min(Math.Max(characters * 6.4 + 18, 60), 260), 24);
    }

    public static PointD UnitVectorFromTarget(PointD buddy, PointD target)
    {
        var dx = buddy.X - target.X;
        var dy = buddy.Y - target.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        return length <= 0.001 ? new PointD(-DiagonalUnit, -DiagonalUnit) : new PointD(dx / length, dy / length);
    }

    /// <summary>The arrow runs from just beside the mascot (tail) to just short of the target (head).</summary>
    public static (PointD Tail, PointD Head) ArrowEndpoints(PointD target, PointD buddy)
    {
        var toward = UnitVectorFromTarget(buddy, target);
        return (new PointD(buddy.X - toward.X * GapBetweenBuddyAndArrowTail, buddy.Y - toward.Y * GapBetweenBuddyAndArrowTail),
                new PointD(target.X + toward.X * GapBetweenArrowHeadAndTarget, target.Y + toward.Y * GapBetweenArrowHeadAndTarget));
    }

    /// <summary>The label goes on the far side of the mascot from the target, kept on screen.</summary>
    public static PointD BubbleCenter(PointD buddy, PointD target, SizeD bubbleSize, SizeD screenSize)
    {
        var away = UnitVectorFromTarget(buddy, target);
        var halfWidth = bubbleSize.Width / 2;
        var halfHeight = bubbleSize.Height / 2;
        const double edgePadding = 8;
        const double clearance = PointerScene.BuddySize / 2 + 8;
        var xGap = halfWidth + clearance;
        var yGap = halfHeight + clearance;
        var left = halfWidth + edgePadding;
        var right = Math.Max(left, screenSize.Width - left);
        var top = halfHeight + edgePadding;
        var bottom = Math.Max(top, screenSize.Height - top);
        var x = Math.Clamp(buddy.X + away.X * xGap, left, right);
        var y = Math.Clamp(buddy.Y + away.Y * yGap, top, bottom);
        // Diagonal offsets alone let the bubble clip the face. Separate on one axis,
        // leaving room for the label to settle and flipping at a monitor edge.
        var above = buddy.Y - yGap;
        var below = buddy.Y + yGap;
        if (Math.Abs(away.Y) >= 0.5)
        {
            if (away.Y < 0 && above >= top) return new(x, above);
            if (away.Y > 0 && below <= bottom) return new(x, below);
        }
        if (away.X < 0 && buddy.X - xGap >= left) return new(buddy.X - xGap, y);
        if (away.X > 0 && buddy.X + xGap <= right) return new(buddy.X + xGap, y);
        if (below <= bottom && (away.Y >= 0 || above < top)) return new(x, below);
        if (above >= top) return new(x, above);
        return new(x, y);
    }
}
