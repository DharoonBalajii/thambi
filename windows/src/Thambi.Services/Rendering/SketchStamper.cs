using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Sketch;

namespace Thambi.Services.Rendering;

/// <summary>Draws the student's strokes into a screenshot in amber over a dark edge, so they show on
/// any page (ScreenSketchRules.drawing on the Mac).</summary>
public sealed class SketchStamper : ISketchStamper
{
    /// <summary>The student's amber, as on the overlay.</summary>
    public static readonly SKColor Amber = new(0xF5, 0xA6, 0x24);
    private static readonly SKColor Edge = new(0x12, 0x12, 0x14, 0x99);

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
            }
            using var image = SKImage.FromBitmap(bitmap);
            return image.Encode(SKEncodedImageFormat.Jpeg, ScreenshotEncoder.JpegQuality).ToArray();
        }
        catch (Exception) { return null; }
    }

    /// <summary>One stroke as the student sees it: a dark edge, then amber on top.</summary>
    public static void DrawStroke(SKCanvas canvas, SKPath path, float lineWidth)
    {
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        paint.Color = Edge;
        paint.StrokeWidth = lineWidth * 2.2f;
        canvas.DrawPath(path, paint);
        paint.Color = Amber;
        paint.StrokeWidth = lineWidth;
        canvas.DrawPath(path, paint);
    }
}
