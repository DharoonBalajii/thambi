using System.Globalization;
using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Sketch;

namespace Thambi.Services.Rendering;

/// <summary>Draws the student's strokes into a screenshot in orange over a white edge, so they show on
/// any page, each with its number when it has one (ScreenSketchRules.drawing on the Mac).</summary>
public sealed class SketchStamper : ISketchStamper
{
    /// <summary>The student's own pen, as on the overlay. Thambi's marks are yellow.</summary>
    public static readonly SKColor Pen = SKColor.Parse(DesignTokens.PenOrange);
    private static readonly SKColor Edge = SKColor.Parse(DesignTokens.PenEdge);
    private static readonly SKColor Digits = SKColor.Parse(DesignTokens.HighlightEdge);

    public byte[]? Stamp(IReadOnlyList<StudentSketch> sketches, byte[] jpeg, RectD monitorBounds)
    {
        if (sketches.Count == 0) return null;
        try
        {
            using var bitmap = SKBitmap.Decode(jpeg);
            if (bitmap is null) return null;
            using (var canvas = new SKCanvas(bitmap))
            {
                var lineWidth = Math.Max(4f, bitmap.Width / 300f);
                foreach (var sketch in sketches)
                {
                    if (sketch.Points.Count < 2) continue;
                    using var path = new SKPath();
                    for (var i = 0; i < sketch.Points.Count; i++)
                    {
                        var pixel = ScreenSketchRules.PixelPoint(sketch.Points[i], monitorBounds, bitmap.Width, bitmap.Height);
                        if (i == 0) path.MoveTo((float)pixel.X, (float)pixel.Y);
                        else path.LineTo((float)pixel.X, (float)pixel.Y);
                    }
                    DrawStroke(canvas, path, lineWidth);
                }
                // The numbers come last, so no stroke crosses one.
                foreach (var sketch in sketches)
                {
                    if (sketch.Number is not { } number || sketch.Points.Count < 2) continue;
                    var pixels = sketch.Points.Select(point => ScreenSketchRules.PixelPoint(point, monitorBounds, bitmap.Width, bitmap.Height)).ToList();
                    DrawNumber(canvas, number, ScreenSketchRules.BadgeCircle(ScreenSketchRules.BoundingRect(pixels), bitmap.Width, bitmap.Height), lineWidth);
                }
            }
            using var image = SKImage.FromBitmap(bitmap);
            return image.Encode(SKEncodedImageFormat.Jpeg, ScreenshotEncoder.JpegQuality).ToArray();
        }
        catch (Exception) { return null; }
    }

    /// <summary>A stroke's number in a filled circle: "mark 2" in the question.</summary>
    private static void DrawNumber(SKCanvas canvas, int number, RectD badge, float lineWidth)
    {
        var center = new SKPoint((float)badge.Center.X, (float)badge.Center.Y);
        var radius = (float)badge.Width / 2;
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = Edge };
        canvas.DrawCircle(center, radius + lineWidth / 2, paint);
        paint.Color = Pen;
        canvas.DrawCircle(center, radius, paint);
        paint.Color = Digits;
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default, radius * 1.24f)
        {
            Edging = SKFontEdging.Antialias,
        };
        var text = number.ToString(CultureInfo.InvariantCulture);
        font.MeasureText(text, out var ink);
        canvas.DrawText(text, center.X - ink.MidX, center.Y - ink.MidY, SKTextAlign.Left, font, paint);
    }

    /// <summary>One stroke as the student sees it: a white edge, then orange on top.</summary>
    public static void DrawStroke(SKCanvas canvas, SKPath path, float lineWidth)
    {
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        paint.Color = Edge;
        paint.StrokeWidth = lineWidth * 2;
        canvas.DrawPath(path, paint);
        paint.Color = Pen;
        paint.StrokeWidth = lineWidth;
        canvas.DrawPath(path, paint);
    }
}
