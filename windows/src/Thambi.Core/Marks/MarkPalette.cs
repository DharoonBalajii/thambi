using System.Globalization;
using Thambi.Core.Design;
using Thambi.Core.Tags;

namespace Thambi.Core.Marks;

/// <summary>One colour, for the two kinds of place it can land on.</summary>
/// <param name="OnLight">Deeper, for a white slide or a light page.</param>
/// <param name="OnDark">Brighter, for a dark slide or a dark app.</param>
public readonly record struct MarkColorPair(string OnLight, string OnDark)
{
    public string Value(bool isOnLight) => isOnLight ? OnLight : OnDark;
}

/// <summary>
/// Port of MarkPalette.swift. The colours and widths of everything drawn over the screen. Yellow is
/// what Thambi marks; cool blue stays Thambi himself; the student's own pen is orange with a white
/// edge. A mark lands on any page, so each colour has two values: a deeper one for light places and
/// a brighter one for dark places, chosen from the screenshot already taken for the question. A
/// near-black edge lies under every line, so the line shows wherever it falls. The values are in
/// <see cref="DesignTokens"/>; the contrast is checked by the tests.
/// </summary>
public static class MarkPalette
{
    public static readonly MarkColorPair Yellow = new(DesignTokens.HighlightYellowDeep, DesignTokens.HighlightYellow);
    public static readonly MarkColorPair Blue = new(DesignTokens.HighlightBlueDeep, DesignTokens.HighlightBlue);
    public static readonly MarkColorPair Pink = new(DesignTokens.HighlightPinkDeep, DesignTokens.HighlightPink);
    public static readonly MarkColorPair Green = new(DesignTokens.HighlightGreenDeep, DesignTokens.HighlightGreen);
    /// <summary>Right and wrong. Status colours, the same whatever colour the student chose.</summary>
    public static readonly MarkColorPair Tick = new(DesignTokens.HighlightTickDeep, DesignTokens.HighlightTick);
    public static readonly MarkColorPair Cross = new(DesignTokens.HighlightCrossDeep, DesignTokens.HighlightCross);

    /// <summary>Near-black: under every line, and the words on a mark.</summary>
    public const string Edge = DesignTokens.HighlightEdge;
    public const double EdgeOpacity = 0.65;
    /// <summary>How dark the rest of the screen goes around a spotlight.</summary>
    public const double SpotlightDim = 0.45;

    public static MarkColorPair Pair(MarkColor color) => color switch
    {
        MarkColor.Blue => Blue,
        MarkColor.Pink => Pink,
        MarkColor.Green => Green,
        _ => Yellow,
    };

    // Light or dark places.

    /// <summary>From this average brightness (0 black, 1 white) a place counts as light. Above the middle
    /// on purpose: over mid-grey, in a photo for example, the brighter value shows better.</summary>
    public const double LightFrom = 0.6;

    /// <summary>Which value to use for what lies under a mark. With no picture to look at, the deeper
    /// one: most pages are light.</summary>
    public static bool IsLight(double? brightness) => brightness is not { } value || value >= LightFrom;

    // What a mark is drawn with.

    /// <summary>The colours and widths of one kind of mark, before it moves (<see cref="MarkInk.At"/> adds the movement).</summary>
    public static MarkInk Ink(MarkKind kind, MarkOptions options, bool isOnLight, bool increaseContrast = false)
    {
        var colors = kind switch
        {
            MarkKind.Tick => Tick,
            MarkKind.Cross => Cross,
            _ => Pair(options.Color),
        };
        // Logical units at the normal thickness: the line, and the dark edge under it.
        var (line, under) = kind switch
        {
            MarkKind.Number => (3.0, 6.0),
            MarkKind.Spotlight => (2.0, 4.0),
            MarkKind.Highlight => (0.0, 1.5),
            _ => (4.0, 7.0),
        };
        var fill = kind switch
        {
            MarkKind.Highlight => isOnLight ? 0.38 : 0.45,
            MarkKind.Number => 1.0,
            _ => 0.0,
        };
        var factor = options.Line.Factor() * (increaseContrast ? 1.5 : 1);
        return new MarkInk
        {
            Color = colors.Value(isOnLight),
            LineWidth = line * factor,
            EdgeWidth = under * factor,
            EdgeOpacity = increaseContrast ? 1 : EdgeOpacity,
            FillOpacity = fill,
            DimOpacity = kind == MarkKind.Spotlight ? SpotlightDim : 0,
            PenTipWidth = Math.Max(line, kind == MarkKind.Highlight ? 4 : 0) * factor + MarkMotion.PenTipExtra,
        };
    }

    // Contrast (WCAG 2).

    /// <summary>"#RRGGBB" as three numbers from 0 to 255. Anything else is black.</summary>
    public static (double Red, double Green, double Blue) Rgb(string hex)
    {
        var digits = hex.StartsWith('#') ? hex[1..] : hex;
        if (digits.Length != 6 || !int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) return (0, 0, 0);
        return ((value >> 16) & 0xFF, (value >> 8) & 0xFF, value & 0xFF);
    }

    public static string Hex(double red, double green, double blue)
    {
        static string Two(double channel) => ((int)Math.Round(Math.Clamp(channel, 0, 255), MidpointRounding.AwayFromZero)).ToString("X2", CultureInfo.InvariantCulture);
        return "#" + Two(red) + Two(green) + Two(blue);
    }

    public static double Luminance(string color)
    {
        static double Linear(double channel)
        {
            var part = channel / 255;
            return part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
        }
        var (red, green, blue) = Rgb(color);
        return 0.2126 * Linear(red) + 0.7152 * Linear(green) + 0.0722 * Linear(blue);
    }

    /// <summary>1 (the same) to 21 (black on white).</summary>
    public static double Contrast(string first, string second)
    {
        double one = Luminance(first), other = Luminance(second);
        return (Math.Max(one, other) + 0.05) / (Math.Min(one, other) + 0.05);
    }

    /// <summary><paramref name="over"/> laid on <paramref name="under"/> at an opacity, or a colour moved part of the way to another.</summary>
    public static string Mixed(string under, string over, double amount)
    {
        var from = Rgb(under);
        var to = Rgb(over);
        var part = MarkMotion.Fraction(amount);
        return Hex(from.Red + (to.Red - from.Red) * part, from.Green + (to.Green - from.Green) * part, from.Blue + (to.Blue - from.Blue) * part);
    }
}

/// <summary>What one mark is drawn with: a line of <see cref="Color"/> over a wider near-black edge, and
/// for some kinds a fill or a dimmed screen. Widths are in logical units. Words on it are always
/// <see cref="MarkPalette.Edge"/>.</summary>
public sealed record MarkInk
{
    public required string Color { get; init; }
    /// <summary>0 for the marker-pen band, which has only its fill and a thin edge line along the bottom.</summary>
    public required double LineWidth { get; init; }
    public required double EdgeWidth { get; init; }
    public required double EdgeOpacity { get; init; }
    /// <summary>The band's see-through colour, or the badge's solid one. 0 when nothing is filled.</summary>
    public required double FillOpacity { get; init; }
    /// <summary>Black over the rest of the screen, around a spotlight.</summary>
    public required double DimOpacity { get; init; }
    /// <summary>Across the dot that leads the line while it is drawn.</summary>
    public required double PenTipWidth { get; init; }

    /// <summary>The same ink at one moment of the mark's life: thicker and brighter during a pulse, and a
    /// spotlight's dim arriving with its line. The mark's own opacity is left to whoever draws it.</summary>
    public MarkInk At(MarkFrame frame) => this with
    {
        Color = frame.Brightness > 0 ? MarkPalette.Mixed(Color, "#FFFFFF", frame.Brightness) : Color,
        LineWidth = LineWidth * frame.LineScale,
        EdgeWidth = EdgeWidth * frame.LineScale,
        FillOpacity = Math.Min(1, FillOpacity * (1 + frame.Brightness)),
        DimOpacity = DimOpacity * frame.Drawn,
    };
}
