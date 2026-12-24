using Thambi.Core.Design;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;

namespace Thambi.Core.Marks;

/// <summary>
/// Port of MarkShape.swift, tested with the same numbers. The shapes Thambi marks the screen with,
/// worked out as plain points: box, underline, circle, marker-pen band, arrow, numbered badge,
/// bracket, spotlight, tick and cross, each exact or hand-drawn. Nothing here draws. The overlay
/// asks for the line "so far" at any moment and strokes it, so a shape can be drawn live, held
/// half-way in a picture, or tested. All places are in the monitor's logical units, from its
/// top-left corner.
/// </summary>
public sealed class MarkShape
{
    // Sizes, in logical units.

    /// <summary>Air between a region and the line around it.</summary>
    public const double BoxAir = 5;
    public const double CircleAir = 6;
    public const double SpotlightAir = 6;
    public const double BandAir = 2;
    public const double BoxCorner = 8;
    public const double BandCorner = 4;
    /// <summary>How far below the words an underline lies.</summary>
    public const double UnderlineDrop = 3;
    /// <summary>From a bracket's lines to the ends of its arms, and the length of the arms.</summary>
    public const double BracketGap = 4;
    public const double BracketArm = 8;
    public const double BracketCorner = 4;
    public const double BadgeRadius = 13;
    /// <summary>An arrow's head: how long its two lines are, and how wide they open from the shaft.</summary>
    public const double HeadLength = 16;
    public const double HeadAngle = Math.PI / 6;
    /// <summary>A bent arrow never bows out further than this.</summary>
    public const double DeepestBend = 60;
    /// <summary>Lines stay this far inside the screen, so a mark at the very edge can still be seen.</summary>
    public const double ScreenEdge = 4;
    /// <summary>A hand-drawn line strays at most this far from the exact one.</summary>
    public const double Wobble = 1.5;
    /// <summary>A hand-drawn circle runs past its start, in degrees, like a teacher's pen.</summary>
    public const double CircleOvershoot = 12;

    public MarkKind Kind { get; }
    /// <summary>The strokes of the pen, in the order they are drawn. Each has at least two points.</summary>
    public IReadOnlyList<IReadOnlyList<PointD>> Strokes { get; }
    /// <summary>The marker-pen band: the lines along its top and its bottom, both from left to right and
    /// as many points in one as in the other. Empty for every other kind.</summary>
    public IReadOnlyList<PointD> BandTop { get; } = [];
    public IReadOnlyList<PointD> BandBottom { get; } = [];
    /// <summary>All strokes together. <see cref="MarkMotion.DrawDuration"/> turns it into a time.</summary>
    public double Length { get; }
    /// <summary>The box around every point. The width of the line comes on top.</summary>
    public RectD Bounds { get; }
    private readonly int _labelPlace;

    /// <summary>The shape for a mark. The same mark always gives the same points, hand-drawn or not.</summary>
    public MarkShape(ScreenMark mark, MarkStyle style = MarkStyle.Clean)
    {
        Kind = mark.Kind;
        _labelPlace = mark.LabelPlace;
        var screen = mark.ScreenSize;
        var rect = mark.LocalRect;
        var isByHand = style == MarkStyle.HandDrawn;
        double Air(double amount) => mark.FitsExactly ? 0 : amount;
        List<IReadOnlyList<PointD>> lines;
        switch (mark.Kind)
        {
            case MarkKind.Box:
                lines = [RoundedBox(KeptInside(rect.Inflate(Air(BoxAir)), screen), BoxCorner)];
                break;
            case MarkKind.Spotlight:
                lines = [RoundedBox(KeptInside(rect.Inflate(Air(SpotlightAir)), screen), BoxCorner)];
                break;
            case MarkKind.Circle:
                lines = [Ellipse(rect.Inflate(CircleAir), isByHand ? 360 + CircleOvershoot : 360)];
                break;
            case MarkKind.Underline:
            {
                var y = rect.Bottom + Air(UnderlineDrop);
                if (screen.Height > 0) y = Math.Min(y, screen.Height - ScreenEdge);
                lines = [[new PointD(rect.Left, y), new PointD(rect.Right, y)]];
                break;
            }
            case MarkKind.Highlight:
            {
                var band = KeptInside(rect.Inflate(Air(BandAir)), screen);
                (BandTop, BandBottom) = Band(band, isByHand ? Seed(mark) : null);
                // Its edge line runs along the bottom, between the rounded corners.
                var corner = Math.Min(BandCorner, band.Width / 2);
                var line = BandBottom.Where(point => point.X >= band.Left + corner - 0.001 && point.X <= band.Right - corner + 0.001).ToArray();
                lines = [line.Length > 1 ? line : [BandBottom[0], BandBottom[^1]]];
                break;
            }
            case MarkKind.Arrow:
                lines = Arrow(mark.Arrow ?? new MarkArrow(new PointD(rect.Left, rect.Top), new PointD(rect.Right, rect.Bottom)));
                break;
            case MarkKind.Number:
            {
                var center = KeptInside(new PointD(rect.X, rect.Y), screen, BadgeRadius + ScreenEdge);
                lines = [Ellipse(new RectD(center.X - BadgeRadius, center.Y - BadgeRadius, BadgeRadius * 2, BadgeRadius * 2), 360)];
                break;
            }
            case MarkKind.Bracket:
                lines = [Bracket(rect, screen)];
                break;
            case MarkKind.Tick:
            {
                var center = KeptInside(new PointD(rect.X, rect.Y), screen, 9 + ScreenEdge);
                lines = [[center + new PointD(-9, 1), center + new PointD(-3, 7), center + new PointD(9, -7)]];
                break;
            }
            default: // a cross
            {
                var center = KeptInside(new PointD(rect.X, rect.Y), screen, 7 + ScreenEdge);
                lines = [[center + new PointD(-7, -7), center + new PointD(7, 7)], [center + new PointD(7, -7), center + new PointD(-7, 7)]];
                break;
            }
        }
        if (isByHand && mark.Kind != MarkKind.Highlight)
        {
            var seed = Seed(mark);
            for (var i = 0; i < lines.Count; i++) lines[i] = Wobbled(lines[i], seed, i);
        }
        Strokes = lines;
        Length = lines.Sum(line => LengthOf(line));
        Bounds = BoxAround(lines.SelectMany(line => line).Concat(BandTop).Concat(BandBottom));
    }

    // The shape so far.

    /// <summary>The strokes up to a part of the whole length: what the pen has drawn by then.</summary>
    public IReadOnlyList<IReadOnlyList<PointD>> Drawn(double part)
    {
        part = MarkMotion.Fraction(part);
        if (part <= 0) return [];
        if (part >= 1) return Strokes;
        var left = Length * part;
        var result = new List<IReadOnlyList<PointD>>();
        foreach (var stroke in Strokes)
        {
            var piece = new List<PointD> { stroke[0] };
            for (var i = 1; i < stroke.Count; i++)
            {
                var step = stroke[i - 1].DistanceTo(stroke[i]);
                if (step >= left)
                {
                    // The pen is on this bit.
                    piece.Add(Between(stroke[i - 1], stroke[i], step > 0 ? left / step : 0));
                    result.Add(piece);
                    return result;
                }
                piece.Add(stroke[i]);
                left -= step;
            }
            result.Add(piece);
        }
        return result;
    }

    /// <summary>Where the tip of the pen is. A band is drawn with a broad pen, so its tip is in the middle.</summary>
    public PointD PenTip(double part)
    {
        if (Kind == MarkKind.Highlight && BandTop.Count > 0)
        {
            var x = BandTop[0].X + (BandTop[^1].X - BandTop[0].X) * MarkMotion.Fraction(part);
            return new PointD(x, (HeightAt(BandTop, x) + HeightAt(BandBottom, x)) / 2);
        }
        var drawn = Drawn(part);
        return drawn.Count > 0 ? drawn[^1][^1] : Start;
    }

    /// <summary>Where the pen first touches the screen.</summary>
    public PointD Start => Kind == MarkKind.Highlight ? PenTip(0) : Strokes[0][0];

    /// <summary>The filled area so far, as one closed outline: the band as far as the pen has got, or the
    /// badge growing from its middle. Empty for shapes that are only a line.</summary>
    public IReadOnlyList<PointD> Fill(double part)
    {
        part = MarkMotion.Fraction(part);
        if (part <= 0) return [];
        switch (Kind)
        {
            case MarkKind.Highlight when BandTop.Count > 0:
            {
                var x = BandTop[0].X + (BandTop[^1].X - BandTop[0].X) * part;
                return [.. Cut(BandTop, x), .. Enumerable.Reverse(Cut(BandBottom, x))];
            }
            case MarkKind.Number:
            {
                var middle = Bounds.Center;
                return Strokes[0].Select(point => Between(middle, point, part)).ToArray();
            }
            default:
                return [];
        }
    }

    /// <summary>The part of the screen a spotlight leaves clear, as one closed outline. Empty for the others.</summary>
    public IReadOnlyList<PointD> Clearing => Kind == MarkKind.Spotlight ? Strokes[0] : [];

    // Its label.

    /// <summary>Where a label of this size goes: beside the shape, not over the region, and always on the
    /// screen. The place found calmest when the mark was resolved comes first, then the usual ones.</summary>
    public RectD LabelRect(SizeD size, SizeD screen, double gap = 6)
    {
        var places = LabelPlaces(size, screen, gap);
        if (_labelPlace >= 0 && _labelPlace < places.Count && IsOn(screen, places[_labelPlace])) return places[_labelPlace];
        foreach (var place in places)
            if (IsOn(screen, place)) return place;
        // With no room outside (a box around the whole screen) it goes inside, at the top.
        return new RectD(Kept(Bounds.Left + gap, size.Width, screen.Width), Kept(Bounds.Top + gap, size.Height, screen.Height), size.Width, size.Height);
    }

    /// <summary>Which of the possible places hides the least of what is on the screen
    /// (<see cref="ScreenMark.LabelPlace"/>). The usual place wins unless another is clearly calmer.</summary>
    public int CalmestLabelPlace(string label, SizeD screen, ScreenBusynessMap map)
    {
        // The words are not measured here: about right is enough to compare places.
        var places = LabelPlaces(new SizeD(label.Length * 7 + 14, 21), screen, 6);
        var best = 0;
        double? least = null;
        for (var index = 0; index < places.Count; index++)
        {
            if (!IsOn(screen, places[index])) continue;
            var cost = map.MeanBusyness(places[index]) + index * 0.03;
            if (least is { } known && cost >= known) continue;
            least = cost;
            best = index;
        }
        return best;
    }

    /// <summary>The places a label can go, the usual one first. Above the shape or below it; to the side of
    /// a badge, a tick and a cross; outside a bracket; at the middle of an arrow, on either side.</summary>
    private IReadOnlyList<RectD> LabelPlaces(SizeD size, SizeD screen, double gap)
    {
        RectD Label(double left, double top) => new(left, top, size.Width, size.Height);
        // Sliding along the shape does no harm, so only the other direction has to have room.
        double x = Kept(Bounds.Left, size.Width, screen.Width), y = Kept(Bounds.Center.Y - size.Height / 2, size.Height, screen.Height);
        RectD above = Label(x, Bounds.Top - gap - size.Height), below = Label(x, Bounds.Bottom + gap);
        RectD onTheLeft = Label(Bounds.Left - gap - size.Width, y), onTheRight = Label(Bounds.Right + gap, y);
        switch (Kind)
        {
            case MarkKind.Number or MarkKind.Tick or MarkKind.Cross:
                return [onTheRight, onTheLeft, above, below];
            case MarkKind.Bracket:
                // The side its arms do not point to.
                return [Strokes[0][0].X > Bounds.Center.X ? onTheLeft : onTheRight, above, below];
            case MarkKind.Arrow:
            {
                var shaft = Strokes[0];
                var halfWay = Drawn(0.5 * LengthOf(shaft) / Length);
                PointD tail = shaft[0], head = shaft[^1], middle = halfWay.Count > 0 ? halfWay[0][^1] : shaft[0];
                var length = Math.Max(tail.DistanceTo(head), 0.001);
                // Straight out from the shaft, far enough that the whole label is clear of it.
                var outward = new PointD((head.Y - tail.Y) / length, (tail.X - head.X) / length);
                var far = Math.Abs(outward.X) * size.Width / 2 + Math.Abs(outward.Y) * size.Height / 2 + gap;
                RectD Beside(double side) => Label(middle.X + outward.X * far * side - size.Width / 2, middle.Y + outward.Y * far * side - size.Height / 2);
                // On the outer side of the bend first, or else above a level arrow.
                var straight = Between(tail, head, 0.5);
                var bow = (middle.X - straight.X) * outward.X + (middle.Y - straight.Y) * outward.Y;
                var first = Math.Abs(bow) > 1 ? (bow > 0 ? 1.0 : -1.0) : (outward.Y > 0 ? -1.0 : 1.0);
                return [Beside(first), Beside(-first), above, below];
            }
            default:
                return [above, below];
        }
    }

    private static bool IsOn(SizeD screen, RectD rect) =>
        rect.Left >= ScreenEdge - 0.5 && rect.Top >= ScreenEdge - 0.5 && rect.Right <= screen.Width - ScreenEdge + 0.5 && rect.Bottom <= screen.Height - ScreenEdge + 0.5;

    /// <summary>The start of something this long, moved so that it lies inside the screen.</summary>
    private static double Kept(double start, double length, double screen) => Math.Max(ScreenEdge, Math.Min(start, screen - ScreenEdge - length));

    // Exact shapes.

    /// <summary>Clockwise from the end of the top-left corner, back to where it began.</summary>
    private static PointD[] RoundedBox(RectD rect, double corner)
    {
        var radius = Math.Min(corner, Math.Min(rect.Width / 2, rect.Height / 2));
        (double X, double Y, double StartAngle)[] centers =
        [
            (rect.Right - radius, rect.Top + radius, -90), (rect.Right - radius, rect.Bottom - radius, 0),
            (rect.Left + radius, rect.Bottom - radius, 90), (rect.Left + radius, rect.Top + radius, 180),
        ];
        var points = new List<PointD> { new(rect.Left + radius, rect.Top) };
        foreach (var (x, y, startAngle) in centers)
        {
            for (var step = 0; step <= 5; step++)
            {
                var angle = (startAngle + step * 18) * Math.PI / 180;
                points.Add(new PointD(x + radius * Math.Cos(angle), y + radius * Math.Sin(angle)));
            }
        }
        return points.ToArray();
    }

    /// <summary>Clockwise from the top, a point about every five degrees.</summary>
    private static PointD[] Ellipse(RectD rect, double sweep)
    {
        var steps = (int)Math.Ceiling(sweep / 5);
        var center = rect.Center;
        var points = new PointD[steps + 1];
        for (var step = 0; step <= steps; step++)
        {
            var angle = (-90 + sweep * step / steps) * Math.PI / 180;
            points[step] = new PointD(center.X + rect.Width / 2 * Math.Cos(angle), center.Y + rect.Height / 2 * Math.Sin(angle));
        }
        return points;
    }

    /// <summary>A place on the way of an arrow, 0 at its tail and 1 at its tip.</summary>
    public static PointD PointOn(MarkArrow arrow, double part)
    {
        var control = Control(arrow);
        var left = 1 - part;
        return new PointD(left * left * arrow.From.X + 2 * left * part * control.X + part * part * arrow.To.X,
            left * left * arrow.From.Y + 2 * left * part * control.Y + part * part * arrow.To.Y);
    }

    /// <summary>The point a bent arrow leans toward: twice as far out as the middle of the curve.</summary>
    private static PointD Control(MarkArrow arrow)
    {
        var length = arrow.From.DistanceTo(arrow.To);
        var middle = Between(arrow.From, arrow.To, 0.5);
        if (arrow.Bend == 0 || !(length > 0)) return middle;
        var outward = Math.Max(-DeepestBend, Math.Min(arrow.Bend * length, DeepestBend)) * 2 / length;
        return new PointD(middle.X + (arrow.To.Y - arrow.From.Y) * outward, middle.Y - (arrow.To.X - arrow.From.X) * outward);
    }

    /// <summary>The shaft, then the head as one stroke through the tip.</summary>
    private static List<IReadOnlyList<PointD>> Arrow(MarkArrow arrow)
    {
        var shaft = arrow.Bend == 0 ? new[] { arrow.From, arrow.To } : Enumerable.Range(0, 25).Select(step => PointOn(arrow, step / 24.0)).ToArray();
        var lean = Control(arrow);
        var angle = Math.Atan2(arrow.To.Y - lean.Y, arrow.To.X - lean.X);
        // A short arrow gets a short head.
        var side = Math.Min(HeadLength, Math.Max(8, arrow.From.DistanceTo(arrow.To) * 0.35));
        PointD Arm(double direction) => new(arrow.To.X - side * Math.Cos(direction), arrow.To.Y - side * Math.Sin(direction));
        return [shaft, [Arm(angle - HeadAngle), arrow.To, Arm(angle + HeadAngle)]];
    }

    /// <summary>Like a square bracket, its arms toward the lines it holds together. On the left of them, on
    /// the right when there is no room there, and along the very edge when there is no room at all.</summary>
    private static PointD[] Bracket(RectD rect, SizeD screen)
    {
        const double reach = BracketGap + BracketArm;
        var top = Math.Max(ScreenEdge, rect.Top - 2);
        var bottom = screen.Height > 0 ? Math.Min(rect.Bottom + 2, screen.Height - ScreenEdge) : rect.Bottom + 2;
        double spine = rect.Left - reach, arm = BracketArm;
        if (spine < ScreenEdge)
        {
            if (rect.Right + reach <= screen.Width - ScreenEdge) (spine, arm) = (rect.Right + reach, -BracketArm);
            else spine = ScreenEdge;
        }
        var radius = Math.Min(BracketCorner, Math.Max(0, bottom - top) / 2);
        var side = arm < 0 ? -1.0 : 1.0;
        var points = new List<PointD> { new(spine + arm, top) };
        // Two rounded corners, each in a few short steps.
        for (var step = 0; step <= 4; step++)
        {
            var angle = step * 22.5 * Math.PI / 180;
            points.Add(new PointD(spine + side * radius * (1 - Math.Sin(angle)), top + radius * (1 - Math.Cos(angle))));
        }
        for (var step = 0; step <= 4; step++)
        {
            var angle = step * 22.5 * Math.PI / 180;
            points.Add(new PointD(spine + side * radius * (1 - Math.Cos(angle)), bottom - radius * (1 - Math.Sin(angle))));
        }
        points.Add(new PointD(spine + arm, bottom));
        return points.ToArray();
    }

    /// <summary>The top and bottom lines of a band with rounded corners. With a seed they waver a little.</summary>
    private static (PointD[] Top, PointD[] Bottom) Band(RectD rect, uint? seed)
    {
        var radius = Math.Min(BandCorner, Math.Min(rect.Width / 2, rect.Height / 2));
        double[] corner = [0, 0.1, 0.35, 1];
        var middle = rect.Width - 2 * radius;
        var steps = seed is null ? 1 : Math.Max(1, (int)Math.Ceiling(middle / 6));
        var places = corner.Select(part => part * radius)
            .Concat(Enumerable.Range(1, steps - 1).Select(step => radius + middle * step / steps))
            .Concat(Enumerable.Reverse(corner).Select(part => rect.Width - part * radius)).ToArray();
        var top = new PointD[places.Length];
        var bottom = new PointD[places.Length];
        for (var i = 0; i < places.Length; i++)
        {
            var place = places[i];
            // How far the rounded corner has come in at this place.
            var near = Math.Max(0, radius - Math.Min(place, rect.Width - place));
            var inward = radius - Math.Sqrt(Math.Max(0, radius * radius - near * near));
            double above = 0, below = 0;
            if (seed is { } number) (above, below) = (Waver(place, number, 0), Waver(place, number, 1));
            top[i] = new PointD(rect.Left + place, rect.Top + inward + above);
            bottom[i] = new PointD(rect.Left + place, rect.Bottom - inward + below);
        }
        return (top, bottom);
    }

    // By hand.

    /// <summary>The line with a small, slow waver: each point moves sideways, never further than
    /// <see cref="Wobble"/>. It comes from the mark's own numbers, so it is the same in every frame.</summary>
    public static IReadOnlyList<PointD> Wobbled(IReadOnlyList<PointD> line, uint seed, int stroke)
    {
        var points = new List<PointD> { line[0] };
        for (var i = 1; i < line.Count; i++)
        {
            var steps = Math.Max(1, (int)Math.Ceiling(line[i - 1].DistanceTo(line[i]) / 6));
            for (var step = 1; step <= steps; step++) points.Add(Between(line[i - 1], line[i], (double)step / steps));
        }
        var result = new PointD[points.Count];
        var travelled = 0.0;
        for (var index = 0; index < points.Count; index++)
        {
            if (index > 0) travelled += points[index - 1].DistanceTo(points[index]);
            PointD before = points[Math.Max(0, index - 1)], after = points[Math.Min(points.Count - 1, index + 1)];
            var length = before.DistanceTo(after);
            if (!(length > 0)) { result[index] = points[index]; continue; }
            var aside = Waver(travelled, seed, stroke);
            result[index] = new PointD(points[index].X - (after.Y - before.Y) / length * aside, points[index].Y + (after.X - before.X) / length * aside);
        }
        return result;
    }

    /// <summary>Two slow waves added together, between -1.5 and 1.5: a hand drifts, it does not shake.</summary>
    private static double Waver(double travelled, uint seed, int stroke)
    {
        var start = seed % 6283 / 1000.0 + stroke * 2.1;
        var other = seed / 6283 % 6283 / 1000.0 + stroke * 1.3;
        return Wobble * (0.65 * Math.Sin(travelled / 37 + start) + 0.35 * Math.Sin(travelled / 11 + other));
    }

    /// <summary>A number made from where the mark is (FNV-1a over its kind and whole units).</summary>
    public static uint Seed(ScreenMark mark)
    {
        var rect = mark.LocalRect;
        double[] ends = [rect.X, rect.Y, rect.Width, rect.Height];
        if (mark.Arrow is { } arrow) ends = [arrow.From.X, arrow.From.Y, arrow.To.X, arrow.To.Y];
        var hash = 2_166_136_261u;
        foreach (var value in ends.Prepend((double)(int)mark.Kind))
        {
            var whole = unchecked((uint)(int)Math.Round(Math.Max(-1_000_000, Math.Min(value, 1_000_000)), MidpointRounding.AwayFromZero));
            for (var shift = 0; shift < 32; shift += 8) hash = unchecked((hash ^ ((whole >> shift) & 0xFF)) * 16_777_619u);
        }
        return hash;
    }

    // Small helpers.

    public static double LengthOf(IReadOnlyList<PointD> line)
    {
        var total = 0.0;
        for (var i = 1; i < line.Count; i++) total += line[i - 1].DistanceTo(line[i]);
        return total;
    }

    private static PointD Between(PointD from, PointD to, double part) => new(from.X + (to.X - from.X) * part, from.Y + (to.Y - from.Y) * part);

    private static RectD BoxAround(IEnumerable<PointD> points)
    {
        double left = double.PositiveInfinity, right = double.NegativeInfinity, top = double.PositiveInfinity, bottom = double.NegativeInfinity;
        foreach (var point in points)
        {
            left = Math.Min(left, point.X);
            right = Math.Max(right, point.X);
            top = Math.Min(top, point.Y);
            bottom = Math.Max(bottom, point.Y);
        }
        return right < left ? default : RectD.FromEdges(left, top, right, bottom);
    }

    /// <summary>Pulls a region's edges just inside the screen. A screen with no size is not known: no change.</summary>
    private static RectD KeptInside(RectD rect, SizeD screen)
    {
        if (!(screen.Width > 0 && screen.Height > 0)) return rect;
        var left = Math.Min(Math.Max(rect.Left, ScreenEdge), screen.Width - ScreenEdge);
        var right = Math.Max(Math.Min(rect.Right, screen.Width - ScreenEdge), left);
        var top = Math.Min(Math.Max(rect.Top, ScreenEdge), screen.Height - ScreenEdge);
        var bottom = Math.Max(Math.Min(rect.Bottom, screen.Height - ScreenEdge), top);
        return RectD.FromEdges(left, top, right, bottom);
    }

    private static PointD KeptInside(PointD point, SizeD screen, double margin) =>
        screen.Width > margin * 2 && screen.Height > margin * 2
            ? new PointD(Math.Min(Math.Max(point.X, margin), screen.Width - margin), Math.Min(Math.Max(point.Y, margin), screen.Height - margin))
            : point;

    /// <summary>A line that runs from left to right, up to a place across it.</summary>
    private static List<PointD> Cut(IReadOnlyList<PointD> line, double x) => [.. line.Where(point => point.X < x), new PointD(x, HeightAt(line, x))];

    private static double HeightAt(IReadOnlyList<PointD> line, double x)
    {
        for (var next = 0; next < line.Count; next++)
        {
            if (line[next].X < x) continue;
            if (next == 0 || !(line[next].X > line[next - 1].X)) return line[next].Y;
            PointD before = line[next - 1], after = line[next];
            return before.Y + (after.Y - before.Y) * (x - before.X) / (after.X - before.X);
        }
        return line.Count > 0 ? line[^1].Y : 0;
    }
}
