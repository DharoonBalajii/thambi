using SkiaSharp;
using Thambi.Core;

namespace Thambi.Services.Rendering;

/// <summary>
/// Captions: the sentence Thambi is saying, as white text on a solid black bar, for a library, a
/// class or low sound (CaptionsPanelController.swift). Letters are placed one by one here, which is
/// right for Latin, Greek and symbols; scripts whose letters join or move (Hindi, Tamil, Urdu) are
/// drawn by Windows instead (see <see cref="NeedsShaping"/>).
/// </summary>
public static class CaptionRenderer
{
    public const double MaximumWidth = 760;
    public const double DistanceFromBottom = 56;
    public const float TextSize = 17, HorizontalPadding = 18, VerticalPadding = 11, CornerRadius = 10;
    private const float LineHeight = 23;
    private const int MaximumLines = 6;

    /// <summary>Scripts whose letters change shape or place next to each other.</summary>
    public static bool NeedsShaping(string text) => text.Any(c => c is >= '\u0590' and <= '\u08FF' or >= '\u0900' and <= '\u109F' or >= '\u1780' and <= '\u17FF');

    public static SKBitmap Render(string caption, double monitorWidth, double scale)
    {
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Medium, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default, TextSize)
        {
            Subpixel = true,
            Edging = SKFontEdging.Antialias,
        };
        var limit = (float)Math.Max(200, Math.Min(MaximumWidth, monitorWidth - 120));
        var lines = Wrap(caption, limit, text => Runs(text, font).Sum(r => Measure(r, font)));
        var widths = lines.Select(line => Runs(line, font).Sum(r => Measure(r, font))).ToList();
        var width = Math.Min(limit, widths.DefaultIfEmpty(0).Max()) + 4 + HorizontalPadding * 2;
        var height = lines.Count * LineHeight + VerticalPadding * 2;
        var bitmap = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Ceiling(width * scale)), Math.Max(1, (int)Math.Ceiling(height * scale)), SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale((float)scale);
        using var black = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawRoundRect(0, 0, width, height, CornerRadius, CornerRadius, black);
        for (var i = 0; i < lines.Count; i++)
        {
            var x = (width - widths[i]) / 2;
            var baseline = VerticalPadding + i * LineHeight + TextSize;
            foreach (var run in Runs(lines[i], font))
            {
                using var face = new SKFont(run.Face, TextSize) { Subpixel = true, Edging = SKFontEdging.Antialias };
                canvas.DrawText(run.Text, x, baseline, SKTextAlign.Left, face, white);
                x += Measure(run, font);
            }
        }
        return bitmap;
    }

    /// <summary>Words into lines no wider than the limit. A caption too long for the bar ends with "…".</summary>
    public static IReadOnlyList<string> Wrap(string caption, float limit, Func<string, float> measure)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in caption.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length == 0 || measure(longer) <= limit) line = longer;
            else
            {
                lines.Add(line);
                line = word;
            }
        }
        if (line.Length > 0) lines.Add(line);
        if (lines.Count <= MaximumLines) return lines;
        return [.. lines.Take(MaximumLines - 1), lines[MaximumLines - 1] + "…"];
    }

    internal sealed record Run(string Text, SKTypeface Face);

    internal static float Measure(Run run, SKFont like)
    {
        using var font = new SKFont(run.Face, like.Size) { Subpixel = true };
        return font.MeasureText(run.Text);
    }

    /// <summary>Pieces that one typeface can draw: the given font where it has the letters, another where it doesn't.</summary>
    internal static IEnumerable<Run> Runs(string text, SKFont font)
    {
        var start = 0;
        SKTypeface? current = null;
        var index = 0;
        while (index < text.Length)
        {
            var length = char.IsHighSurrogate(text[index]) && index + 1 < text.Length ? 2 : 1;
            var rune = char.ConvertToUtf32(text, index);
            var isJoining = length == 1 && char.GetUnicodeCategory(text[index]) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.Format;
            var face = (isJoining || rune == ' ') && current is not null ? current
                : font.Typeface.ContainsGlyph(rune) ? font.Typeface : SKFontManager.Default.MatchCharacter(rune) ?? font.Typeface;
            if (current is not null && face != current && face.FamilyName != current.FamilyName)
            {
                yield return new Run(text[start..index], current);
                start = index;
            }
            current = face;
            index += length;
        }
        if (current is not null && start < text.Length) yield return new Run(text[start..], current);
    }
}
