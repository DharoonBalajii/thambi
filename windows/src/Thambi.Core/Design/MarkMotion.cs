namespace Thambi.Core.Design;

/// <summary>
/// Port of MarkMotion.swift: the same numbers, the same test table. How a mark on the screen moves:
/// drawn along its line, two soft pulses, then its label, going faint while the next one is drawn,
/// and leaving. One pure timeline worked out from the time alone, so any moment can be drawn or
/// tested by itself, and the drawing loop knows when it can stop. The shared timings and curves for
/// the rest of the app are here too.
/// </summary>
public static class MarkMotion
{
    // Shared timings, in seconds, and the two curves.

    /// <summary>A small change: a label, a press.</summary>
    public const double Quick = 0.12;
    /// <summary>Most things.</summary>
    public const double Normal = 0.22;
    /// <summary>Something large, or far to go.</summary>
    public const double Slow = 0.4;

    /// <summary>For arriving: quick at first, gentle at the end (cubic).</summary>
    public static double Out(double time)
    {
        var left = 1 - Fraction(time);
        return 1 - left * left * left;
    }

    /// <summary>For moving, and for a line being drawn: gentle at both ends.</summary>
    public static double InOut(double time)
    {
        var part = Fraction(time);
        return part < 0.5 ? 2 * part * part : 1 - (2 - 2 * part) * (2 - 2 * part) / 2;
    }

    /// <summary>Kept between 0 and 1. Anything that is not a number counts as 0.</summary>
    public static double Fraction(double value) => value > 0 ? (value < 1 ? value : 1) : 0;

    // Drawing a mark.

    /// <summary>A long box takes longer than a short underline, but nobody waits a second for either.</summary>
    public static double DrawDuration(double length) => length > 0 ? Math.Min(Math.Max(0.25 + length / 1400, 0.3), 0.9) : 0.3;

    /// <summary>The dot that leads the line is this much wider than the line.</summary>
    public const double PenTipExtra = 3;
    /// <summary>The label comes after its shape: "here, and this is what it is".</summary>
    public const double LabelDelay = 0.1;
    public const double LabelFade = 0.12;

    // Pulses.

    public const int Pulses = 2;
    /// <summary>Two pulses take 0.9 s, so there are never more than three flashes in a second.</summary>
    public const double PulseDuration = 0.45;
    public const double PulseLineScale = 1.6;
    /// <summary>How far the colour moves toward white at the height of a pulse.</summary>
    public const double PulseBrightness = 0.25;

    // Faint, and leaving.

    /// <summary>Earlier marks while a later one is being talked about.</summary>
    public const double QuietOpacity = 0.55;
    /// <summary>Marks that were made on a page that is no longer there.</summary>
    public const double LastPageOpacity = 0.35;
    public const double EmphasisFade = 0.2;
    public const double LeaveDuration = 0.25;
    public const double LeaveScale = 0.97;

    /// <summary>With animations switched off a mark never moves. It is this much thicker instead of pulsing.</summary>
    public const double ReducedMotionLineScale = 1.25;

    // The pointer arrow.

    public const int PointerBobs = 2;
    public const double PointerBobDistance = 7;
    public const double PointerBobDuration = 0.5;

    /// <summary>How far the arrow has moved toward what it points at, <paramref name="time"/> seconds
    /// after it landed: two bobs, then perfectly still.</summary>
    public static double PointerBob(double time, bool reduceMotion) =>
        PointerIsSettled(time, reduceMotion) || time <= 0 ? 0 : PointerBobDistance * (1 - Math.Cos(2 * Math.PI * time / PointerBobDuration)) / 2;

    public static bool PointerIsSettled(double time, bool reduceMotion) => reduceMotion || time >= PointerBobs * PointerBobDuration;
}

/// <summary>How a mark looks at one moment.</summary>
public sealed record MarkFrame
{
    /// <summary>A finished mark that does not move.</summary>
    public static readonly MarkFrame Still = new();

    /// <summary>How much of the line is there, 0 to 1. The dim of a spotlight and the fill of a band follow it.</summary>
    public double Drawn { get; init; } = 1;
    /// <summary>The dot at the front of the line, only while the line is being drawn.</summary>
    public bool ShowsPenTip { get; init; }
    public double LabelOpacity { get; init; } = 1;
    /// <summary>Every line is this many times its width.</summary>
    public double LineScale { get; init; } = 1;
    /// <summary>How far the colour moves toward white, 0 to 1.</summary>
    public double Brightness { get; init; }
    /// <summary>The whole mark, its label included.</summary>
    public double Opacity { get; init; } = 1;
    /// <summary>The whole mark, about its middle.</summary>
    public double Scale { get; init; } = 1;
}

/// <summary>
/// One mark's life from the moment its line starts. Times are seconds on any clock that only goes
/// forward. Each change gives a new timeline, so one being drawn is never altered half-way.
/// </summary>
public sealed record MarkTimeline
{
    /// <summary>The length of the mark's line, in logical units.</summary>
    public double Length { get; }
    public bool Blinks { get; }
    public bool ReduceMotion { get; }
    /// <summary>When the line starts. It may be a little ahead: the buddy is on his way.</summary>
    public double StartsAt { get; private init; }
    /// <summary>When the mark began to leave, or null while it stays.</summary>
    public double? LeavesAt { get; private init; }
    /// <summary>How strongly the mark is shown, or is on its way to being shown: 1, 0.55 or 0.35.</summary>
    public double Emphasis { get; private init; } = 1;
    private double PulsesAt { get; init; }
    private int PulseCount { get; init; }
    private double EmphasisFrom { get; init; } = 1;
    private double EmphasisAt { get; init; }

    public MarkTimeline(double startsAt, double length, bool blinks = true, bool reduceMotion = false)
    {
        Length = length;
        Blinks = blinks;
        ReduceMotion = reduceMotion;
        StartsAt = startsAt;
        EmphasisAt = startsAt;
        PulsesAt = startsAt + (reduceMotion ? 0 : MarkMotion.DrawDuration(length));
        PulseCount = blinks && !reduceMotion ? MarkMotion.Pulses : 0;
    }

    /// <summary>When the line is finished.</summary>
    public double DrawnAt => ReduceMotion ? StartsAt : StartsAt + MarkMotion.DrawDuration(Length);

    // What can happen to it.

    /// <summary>The buddy is not coming after all: the line starts now instead of when he would have arrived.</summary>
    public MarkTimeline StartingNow(double time) =>
        time < StartsAt ? this with { PulsesAt = PulsesAt - (StartsAt - time), StartsAt = time } : this;

    /// <summary>The voice came back to this mark: it pulses twice again instead of being drawn twice. A
    /// pulse already under way finishes first, so the line never jumps and never flashes faster.</summary>
    public MarkTimeline Revisited(double time)
    {
        if (!Blinks || ReduceMotion || LeavesAt is not null || time < PulsesAt) return this;
        return time < PulsesAt + PulseCount * MarkMotion.PulseDuration
            ? this with { PulseCount = (int)((time - PulsesAt) / MarkMotion.PulseDuration) + 1 + MarkMotion.Pulses }
            : this with { PulsesAt = time, PulseCount = MarkMotion.Pulses };
    }

    /// <summary>Fainter, or back to full. Starts from however it looks at this moment.</summary>
    public MarkTimeline Emphasised(double level, double time) =>
        level == Emphasis ? this : this with { EmphasisFrom = ShownEmphasis(time), Emphasis = level, EmphasisAt = time };

    /// <summary>Begins to leave. One that is already leaving goes on as it was, and one whose line had
    /// not started yet is never drawn.</summary>
    public MarkTimeline Leaving(double time) =>
        LeavesAt is not null ? this : this with { LeavesAt = time, StartsAt = time < StartsAt ? double.PositiveInfinity : StartsAt };

    // What it looks like.

    public MarkFrame Frame(double time)
    {
        var hasStarted = time >= StartsAt;
        var gone = LeftBy(time);
        var opacity = ShownEmphasis(time) * (1 - gone);
        if (ReduceMotion)
        {
            var there = hasStarted ? 1.0 : 0.0;
            return new MarkFrame { Drawn = there, LabelOpacity = there, LineScale = MarkMotion.ReducedMotionLineScale, Opacity = opacity };
        }
        var pulse = Pulse(time);
        return new MarkFrame
        {
            Drawn = MarkMotion.InOut((time - StartsAt) / MarkMotion.DrawDuration(Length)),
            ShowsPenTip = hasStarted && time < DrawnAt,
            LabelOpacity = MarkMotion.Out((time - DrawnAt - MarkMotion.LabelDelay) / MarkMotion.LabelFade),
            LineScale = 1 + (MarkMotion.PulseLineScale - 1) * pulse,
            Brightness = MarkMotion.PulseBrightness * pulse,
            Opacity = opacity,
            Scale = 1 - (1 - MarkMotion.LeaveScale) * gone,
        };
    }

    /// <summary>True when nothing changes any more, so nothing has to be redrawn.</summary>
    public bool IsSettled(double time)
    {
        if (LeavesAt is { } leaves) return time >= leaves + (ReduceMotion ? 0 : MarkMotion.LeaveDuration);
        if (ReduceMotion) return time >= StartsAt;
        return time >= DrawnAt + MarkMotion.LabelDelay + MarkMotion.LabelFade
            && time >= PulsesAt + PulseCount * MarkMotion.PulseDuration
            && (EmphasisFrom == Emphasis || time >= EmphasisAt + MarkMotion.EmphasisFade);
    }

    /// <summary>True when it has left and can be forgotten.</summary>
    public bool IsGone(double time) => LeavesAt is not null && IsSettled(time);

    /// <summary>0 between pulses, 1 at the height of one.</summary>
    private double Pulse(double time)
    {
        var since = time - PulsesAt;
        if (!(since > 0 && since < PulseCount * MarkMotion.PulseDuration)) return 0;
        var position = since / MarkMotion.PulseDuration;
        return Math.Sin(Math.PI * (position - Math.Floor(position)));
    }

    private double ShownEmphasis(double time) =>
        ReduceMotion ? Emphasis : EmphasisFrom + (Emphasis - EmphasisFrom) * MarkMotion.InOut((time - EmphasisAt) / MarkMotion.EmphasisFade);

    private double LeftBy(double time)
    {
        if (LeavesAt is not { } leaves) return 0;
        return ReduceMotion ? (time >= leaves ? 1 : 0) : MarkMotion.InOut((time - leaves) / MarkMotion.LeaveDuration);
    }
}
