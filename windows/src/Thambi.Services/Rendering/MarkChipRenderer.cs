using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;

namespace Thambi.Services.Rendering;

/// <summary>Draws the small "Clear" button that stands near kept marks (MarkChip.swift). Only the picture:
/// the overlay gives it a window that takes the click.</summary>
public static class MarkChipRenderer
{
    public const double Height = 26, Padding = 10, Corner = 6;
    private const float TextSize = 12;

    /// <summary>In logical units.</summary>
    public static SizeD Size(string title)
    {
        using var font = MarkPainter.Font(TextSize);
        return new SizeD(Math.Ceiling(MarkPainter.Width(title, font)) + 2 * Padding, Height);
    }

    public static SKBitmap Render(string title, double scale, bool isUnderMouse = false, bool increaseContrast = false)
    {
        var size = Size(title);
        var bitmap = MarkPainter.Empty(size.Width * scale, size.Height * scale);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)scale);
        var whole = new RectD(0, 0, size.Width, size.Height);
        using var bar = MarkPainter.Filled(DesignTokens.OverlayLabelBackground, 1);
        canvas.DrawRoundRect(MarkPainter.Rect(whole), (float)Corner, (float)Corner, bar);
        if (isUnderMouse)
        {
            using var lighter = MarkPainter.Filled("#FFFFFF", 0.12);
            canvas.DrawRoundRect(MarkPainter.Rect(whole), (float)Corner, (float)Corner, lighter);
        }
        using var border = MarkPainter.Filled("#FFFFFF", increaseContrast ? 0.9 : 0.28);
        border.Style = SKPaintStyle.Stroke;
        border.StrokeWidth = 1;
        canvas.DrawRoundRect(MarkPainter.Rect(whole.Inflate(-0.5)), (float)Corner - 0.5f, (float)Corner - 0.5f, border);
        using var font = MarkPainter.Font(TextSize);
        using var words = MarkPainter.Filled("#FFFFFF", 1);
        MarkPainter.DrawCentred(canvas, title, whole.Center, font, words);
        return bitmap;
    }
}
