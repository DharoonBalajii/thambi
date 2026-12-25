using SkiaSharp;

namespace Thambi.Services.Rendering;

/// <summary>
/// Turns raw BGRA screen pixels (from Graphics.Capture or BitBlt) into the JPEG the model sees:
/// scaled to the screenshot size (longest side 1152 px), quality 80, the Mac's JPEG 0.8.
/// The pixels are read where they lie and made smaller before anything is copied: a 4K screen is 33 MB.
/// Portable, so both Windows capture paths share one tested encoder.
/// </summary>
public static class ScreenshotEncoder
{
    public const int JpegQuality = 80;

    /// <param name="bgra">Top-down rows of 32-bit BGRA pixels; alpha is ignored (screens are opaque).</param>
    /// <param name="stride">Bytes per row in <paramref name="bgra"/> (at least width × 4).</param>
    public static unsafe byte[] Encode(ReadOnlySpan<byte> bgra, int width, int height, int stride, int targetWidth, int targetHeight, int quality = JpegQuality)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "empty frame");
        if (stride < width * 4 || stride % 4 != 0 || bgra.Length < (long)stride * (height - 1) + width * 4) throw new ArgumentException("pixel buffer too small", nameof(bgra));

        targetWidth = Math.Max(1, targetWidth);
        targetHeight = Math.Max(1, targetHeight);
        fixed (byte* pixels = bgra)
        {
            // Wraps the pixels, and is gone before they may move.
            using var image = SKImage.FromPixels(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), (IntPtr)pixels, stride);
            if (targetWidth == width && targetHeight == height) return Jpeg(image, quality);

            using var scaled = new SKBitmap(new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(scaled))
            {
                // Mipmaps keep small text legible when a 4K screen is shrunk to 1152 px.
                canvas.DrawImage(image, new SKRect(0, 0, targetWidth, targetHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }
            using var scaledImage = SKImage.FromBitmap(scaled);
            return Jpeg(scaledImage, quality);
        }
    }

    private static byte[] Jpeg(SKImage image, int quality)
    {
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return jpeg.ToArray();
    }
}
