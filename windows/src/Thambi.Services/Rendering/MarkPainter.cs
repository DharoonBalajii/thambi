using System.Globalization;
using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Marks;
using Thambi.Core.Tags;

namespace Thambi.Services.Rendering;

/// <summary>
/// Paints Thambi's marks (MarkPainting.swift): the dark edge, the line so far, the dot that leads it,
/// the fill, the number and the label. How a mark looks at a moment is worked out by
/// <see cref="MarkTimeline"/>, <see cref="MarkShape"/> and <see cref="MarkPalette"/>; this only paints
/// it. The overlay gives each mark a small bitmap of its own (<see cref="Render"/>), so one that moves
/// never makes the others be drawn again; the preview in Settings and "Save as picture" paint several
/// on one canvas (<see cref="Paint"/>). Places are the monitor's logical units, from its top left.
/// </summary>
public static class MarkPainter
{
    public const float LabelTextSize = 12, NumberTextSize = 15;
    public const double LabelHeight = 21, LabelPadding = 7, LabelCorner = 5;
    /// <summary>Room for the thickest line at the height of a pulse.</summary>
    public const double Margin = 16;

    private static readonly SKTypeface Bold =
        SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;

    // Places.

    /// <summary>Where a mark's label stands. Empty when it has none.</summary>
    public static RectD LabelRect(ShownMark shown)
    {
        if (shown.Mark.Label.Length == 0) return default;
        using var font = Font(LabelTextSize);
        var size = new SizeD(Math.Ceiling(Width(shown.Mark.Label, font)) + 2 * LabelPadding, LabelHeight);
        return shown.Shape.LabelRect(size, shown.Mark.ScreenSize);
    }

    /// <summary>Everything a mark takes up, its label included.</summary>
    public static RectD Reach(ShownMark shown)
    {
        var label = LabelRect(shown);
        return label.IsEmpty ? shown.Shape.Bounds : shown.Shape.Bounds.Union(label);
    }

    /// <summary>The part of the monitor a mark's bitmap covers, whatever the moment: whole physical pixels,
    /// and nothing beyond the monitor's edge, where the next monitor may begin.</summary>
    public static RectD Region(ShownMark shown, double scale)
    {
        var region = Reach(shown).Inflate(Margin);
        double right = region.Right * scale, bottom = region.Bottom * scale;
        if (shown.Mark.ScreenSize is { Width: > 0, Height: > 0 } screen)
        {
            right = Math.Min(right, screen.Width * scale);
            bottom = Math.Min(bottom, screen.Height * scale);
        }
        double left = Math.Floor(Math.Max(0, region.Left * scale)), top = Math.Floor(Math.Max(0, region.Top * scale));
        return RectD.FromEdges(left / scale, top / scale, Math.Max(left + 1, Math.Ceiling(right)) / scale, Math.Max(top + 1, Math.Ceiling(bottom)) / scale);
    }

    // One mark for the overlay.

    /// <summary>One mark at one moment, on a bitmap as large as its <see cref="Region"/>. What a spotlight
    /// does to the rest of the screen is not on it (<see cref="RenderDim"/>).</summary>
    public static SKBitmap Render(ShownMark shown, MarkFrame frame, MarkOptions options, double scale, bool increaseContrast = false)
    {
        var region = Region(shown, scale);
        var bitmap = Empty(region.Width * scale, region.Height * scale);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)scale);
        canvas.Translate((float)-region.X, (float)-region.Y);
        PaintMark(canvas, shown, frame, options, increaseContrast);
        return bitmap;
    }

    /// <summary>Black over the whole monitor except the spotlight's place. It is shown at
    /// <see cref="DimOpacity"/>, so it is painted once and only its strength changes.</summary>
    public static SKBitmap RenderDim(ShownMark shown, double scale)
    {
        var screen = shown.Mark.ScreenSize;
        var bitmap = Empty(screen.Width * scale, screen.Height * scale);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)scale);
        PaintDim(canvas, shown, screen, 1);
        return bitmap;
    }

    /// <summary>How dark the rest of the screen is at a moment, 0 to 1. 0 for every kind but the spotlight.</summary>
    public static double DimOpacity(ShownMark shown, MarkFrame frame, MarkOptions options) =>
        Ink(shown, frame, options, increaseContrast: false).DimOpacity * frame.Opacity;

    // Several on one canvas.

    /// <summary>Paints marks at one moment. Dimmed screens come first, so a spotlight never darkens another mark.</summary>
    public static void Paint(SKCanvas canvas, IReadOnlyList<(ShownMark Shown, MarkFrame Frame)> marks, MarkOptions options, SizeD screen, bool increaseContrast = false)
    {
        foreach (var (shown, frame) in marks)
        {
            if (DimOpacity(shown, frame, options) is > 0 and var opacity) PaintDim(canvas, shown, screen, opacity);
        }
        foreach (var (shown, frame) in marks) PaintMark(canvas, shown, frame, options, increaseContrast);
    }

    /// <summary>The marks of one monitor over the picture that was taken of it, as a PNG, for "Save as
    /// picture". Each is shown finished and clear, whatever it looks like on the screen just now. Null
    /// when the picture cannot be read.</summary>
    public static byte[]? Picture(MarkedScreen marked, MarkOptions options, bool increaseContrast = false)
    {
        if (marked.ScreenSize is not { Width: > 0, Height: > 0 } screen) return null;
        try
        {
            using var bitmap = SKBitmap.Decode(marked.Jpeg);
            if (bitmap is null) return null;
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Scale((float)(bitmap.Width / screen.Width), (float)(bitmap.Height / screen.Height));
                Paint(canvas, marked.Marks.Select(mark => (mark, MarkFrame.Still)).ToList(), options, screen, increaseContrast);
            }
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data?.ToArray();
        }
        catch (ArgumentException) { return null; } // no picture format that is known
    }

    // The painting itself.

    private static MarkInk Ink(ShownMark shown, MarkFrame frame, MarkOptions options, bool increaseContrast) =>
        MarkPalette.Ink(shown.Mark.Kind, options, shown.Mark.IsOnLight, increaseContrast).At(frame);

    private static void PaintDim(SKCanvas canvas, ShownMark shown, SizeD screen, double opacity)
    {
        if (shown.Shape.Clearing.Count < 3) return;
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddRect(new SKRect(0, 0, (float)screen.Width, (float)screen.Height));
        AddOutline(path, shown.Shape.Clearing);
        using var paint = Filled("#000000", opacity);
        canvas.DrawPath(path, paint);
    }

    private static void PaintMark(SKCanvas canvas, ShownMark shown, MarkFrame frame, MarkOptions options, bool increaseContrast)
    {
        if (frame.Drawn <= 0 || frame.Opacity <= 0) return;
        var (mark, shape) = (shown.Mark, shown.Shape);
        var ink = Ink(shown, frame, options, increaseContrast);
        var middle = shape.Bounds.Center;

        // As one picture, so a line's dark edge does not shine through the line when both go faint.
        using var layer = new SKPaint { Color = SKColors.Black.WithAlpha(Alpha(frame.Opacity)) };
        var start = canvas.SaveLayer(layer);
        canvas.Scale((float)frame.Scale, (float)frame.Scale, (float)middle.X, (float)middle.Y);

        // One path, so that where two strokes meet the see-through edge is not laid on twice.
        using var lines = new SKPath();
        foreach (var stroke in shape.Drawn(frame.Drawn))
        {
            if (stroke.Count < 2) continue;
            lines.MoveTo(At(stroke[0]));
            for (var i = 1; i < stroke.Count; i++) lines.LineTo(At(stroke[i]));
        }

        // The edge lies under a badge, so only its outer half shows, and on top of the see-through band.
        if (ink.FillOpacity > 0 && mark.Kind == MarkKind.Highlight) PaintFill(canvas, shape.Fill(frame.Drawn), ink);
        PaintLines(canvas, lines, MarkPalette.Edge, ink.EdgeWidth, ink.EdgeOpacity);
        if (ink.FillOpacity > 0 && mark.Kind != MarkKind.Highlight) PaintFill(canvas, shape.Fill(frame.Drawn), ink);
        if (ink.LineWidth > 0) PaintLines(canvas, lines, ink.Color, ink.LineWidth, 1);

        if (frame.ShowsPenTip)
        {
            var tip = At(shape.PenTip(frame.Drawn));
            using var edge = Filled(MarkPalette.Edge, ink.EdgeOpacity);
            using var pen = Filled(ink.Color, 1);
            canvas.DrawCircle(tip, (float)(ink.PenTipWidth + 3) / 2, edge);
            canvas.DrawCircle(tip, (float)ink.PenTipWidth / 2, pen);
        }
        if (shown.Number is { } number) PaintWords(canvas, number.ToString(CultureInfo.InvariantCulture), middle, NumberTextSize, frame.Drawn);
        if (mark.Label.Length > 0 && frame.LabelOpacity > 0)
        {
            var place = LabelRect(shown);
            using var edge = Filled(MarkPalette.Edge, ink.EdgeOpacity * frame.LabelOpacity);
            using var plate = Filled(ink.Color, frame.LabelOpacity);
            canvas.DrawRoundRect(Rect(place.Inflate(1)), (float)LabelCorner + 1, (float)LabelCorner + 1, edge);
            canvas.DrawRoundRect(Rect(place), (float)LabelCorner, (float)LabelCorner, plate);
            PaintWords(canvas, mark.Label, place.Center, LabelTextSize, frame.LabelOpacity);
        }
        canvas.RestoreToCount(start);
    }

    private static void PaintFill(SKCanvas canvas, IReadOnlyList<PointD> outline, MarkInk ink)
    {
        if (outline.Count < 3) return;
        using var path = new SKPath();
        AddOutline(path, outline);
        using var paint = Filled(ink.Color, ink.FillOpacity);
        canvas.DrawPath(path, paint);
    }

    private static void PaintLines(SKCanvas canvas, SKPath lines, string color, double width, double opacity)
    {
        using var paint = Filled(color, opacity);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = (float)width;
        paint.StrokeCap = SKStrokeCap.Round;
        paint.StrokeJoin = SKStrokeJoin.Round;
        canvas.DrawPath(lines, paint);
    }

    /// <summary>Words on a mark are always in the near-black of its edge.</summary>
    private static void PaintWords(SKCanvas canvas, string words, PointD middle, float size, double opacity)
    {
        using var font = Font(size);
        using var paint = Filled(MarkPalette.Edge, opacity);
        DrawCentred(canvas, words, middle, font, paint);
    }

    // Small things the chip uses too.

    internal static SKFont Font(float size) => new(Bold, size) { Subpixel = true, Edging = SKFontEdging.Antialias };

    /// <summary>How wide words are, whatever fonts their letters need.</summary>
    internal static float Width(string words, SKFont font) => CaptionRenderer.Runs(words, font).Sum(run => CaptionRenderer.Measure(run, font));

    /// <summary>Words in one line about a middle: between their base line and the top of a capital letter.</summary>
    internal static void DrawCentred(SKCanvas canvas, string words, PointD middle, SKFont font, SKPaint paint)
    {
        var capitals = Math.Abs(font.Metrics.CapHeight);
        if (capitals <= 0) capitals = font.Size * 0.7f;
        var x = (float)middle.X - Width(words, font) / 2;
        var baseline = (float)middle.Y + capitals / 2;
        foreach (var run in CaptionRenderer.Runs(words, font))
        {
            using var face = new SKFont(run.Face, font.Size) { Subpixel = true, Edging = SKFontEdging.Antialias };
            canvas.DrawText(run.Text, x, baseline, SKTextAlign.Left, face, paint);
            x += CaptionRenderer.Measure(run, font);
        }
    }

    internal static SKPaint Filled(string color, double opacity) =>
        new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = SKColor.Parse(color).WithAlpha(Alpha(opacity)) };

    internal static SKRect Rect(RectD rect) => new((float)rect.Left, (float)rect.Top, (float)rect.Right, (float)rect.Bottom);

    internal static SKBitmap Empty(double width, double height)
    {
        // A little less than a pixel is the arithmetic's, not a pixel of its own.
        var bitmap = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Ceiling(width - 0.01)), Math.Max(1, (int)Math.Ceiling(height - 0.01)), SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        return bitmap;
    }

    private static byte Alpha(double opacity) => (byte)Math.Round(255 * MarkMotion.Fraction(opacity));

    private static SKPoint At(PointD point) => new((float)point.X, (float)point.Y);

    private static void AddOutline(SKPath path, IReadOnlyList<PointD> outline)
    {
        path.MoveTo(At(outline[0]));
        for (var i = 1; i < outline.Count; i++) path.LineTo(At(outline[i]));
        path.Close();
    }
}
