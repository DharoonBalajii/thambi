using System.Runtime.InteropServices;
using SkiaSharp;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>A caption drawn by Windows' own text drawing, which joins and moves letters as Hindi, Tamil and Urdu need.</summary>
internal static class ShapedCaption
{
    public static unsafe SKBitmap? Render(string caption, double monitorWidth, double scale)
    {
        int Scaled(double value) => (int)Math.Round(value * scale);
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return null;
        var font = CreateFont(-Scaled(CaptionRenderer.TextSize), 0, 0, 0, 500, 0, 0, 0, 1, 0, 0, 4 /* grey-scale smoothing */, 0, "Nirmala UI");
        var oldFont = SelectObject(dc, font);
        IntPtr dib = IntPtr.Zero, oldDib = IntPtr.Zero;
        try
        {
            var limit = Scaled(Math.Max(200, Math.Min(CaptionRenderer.MaximumWidth, monitorWidth - 120)));
            var bounds = new RECT { Right = limit };
            const uint format = DT_WORDBREAK | DT_CENTER | DT_NOPREFIX;
            DrawText(dc, caption, caption.Length, ref bounds, format | DT_CALCRECT);
            int textWidth = Math.Min(limit, bounds.Right), textHeight = Math.Min(bounds.Bottom, Scaled(CaptionRenderer.TextSize * 9));
            int padX = Scaled(CaptionRenderer.HorizontalPadding), padY = Scaled(CaptionRenderer.VerticalPadding);
            int width = textWidth + padX * 2, height = textHeight + padY * 2;
            var header = BITMAPINFOHEADER.TopDown32(width, height);
            dib = CreateDIBSection(dc, ref header, DIB_RGB_COLORS, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) return null;
            oldDib = SelectObject(dc, dib); // starts black
            SetBkMode(dc, TRANSPARENT);
            SetTextColor(dc, 0x00FFFFFF);
            var place = new RECT { Left = padX, Top = padY, Right = padX + textWidth, Bottom = padY + textHeight };
            DrawText(dc, caption, caption.Length, ref place, format);
            GdiFlush();

            // Windows leaves alpha empty: the whole bar is opaque, with its corners cut round.
            using var opaque = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            var pixels = new Span<uint>((void*)bits, width * height);
            var target = MemoryMarshal.Cast<byte, uint>(opaque.GetPixelSpan());
            for (var i = 0; i < pixels.Length; i++) target[i] = pixels[i] | 0xFF000000;
            var rounded = new SKBitmap(opaque.Info);
            using var canvas = new SKCanvas(rounded);
            canvas.Clear(SKColors.Transparent);
            var radius = (float)(CaptionRenderer.CornerRadius * scale);
            canvas.ClipRoundRect(new SKRoundRect(new SKRect(0, 0, width, height), radius), antialias: true);
            canvas.DrawBitmap(opaque, 0, 0);
            return rounded;
        }
        finally
        {
            if (oldDib != IntPtr.Zero) SelectObject(dc, oldDib);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            SelectObject(dc, oldFont);
            DeleteObject(font);
            DeleteDC(dc);
        }
    }
}
