using SkiaSharp;

namespace Thambi.Services.Rendering;

/// <summary>
/// Turns raw BGRA screen pixels (from Graphics.Capture or BitBlt) into the JPEG the model sees:
/// scaled to the screenshot size (longest side 1152 px), quality 80, the Mac's JPEG 0.8.
/// Portable, so both Windows capture paths share one tested encoder.
/// </summary>
public static class ScreenshotEncoder
{
    public const int JpegQuality = 80;

    /// <param name="bgra">Top-down rows of 32-bit BGRA pixels; alpha is ignored (screens are opaque).</param>
    /// <param name="stride">Bytes per row in <paramref name="bgra"/> (at least width × 4).</param>
    public static byte[] Encode(ReadOnlySpan<byte> bgra, int width, int height, int stride, int targetWidth, int targetHeight, int quality = JpegQuality)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "empty frame");
        if (stride < width * 4 || bgra.Length < (long)stride * (height - 1) + width * 4) throw new ArgumentException("pixel buffer too small", nameof(bgra));

        using var source = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var destination = source.GetPixelSpan();
        var rowBytes = source.RowBytes;
        for (var y = 0; y < height; y++)
            bgra.Slice(y * stride, width * 4).CopyTo(destination.Slice(y * rowBytes, width * 4));

        targetWidth = Math.Max(1, targetWidth);
        targetHeight = Math.Max(1, targetHeight);
        using var image = SKImage.FromBitmap(source);
        if (targetWidth == width && targetHeight == height)
            return image.Encode(SKEncodedImageFormat.Jpeg, quality).ToArray();

        using var scaled = new SKBitmap(new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(scaled))
        {
            // Mipmaps keep small text legible when a 4K screen is shrunk to 1152 px.
            canvas.DrawImage(image, new SKRect(0, 0, targetWidth, targetHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        using var scaledImage = SKImage.FromBitmap(scaled);
        return scaledImage.Encode(SKEncodedImageFormat.Jpeg, quality).ToArray();
    }
}
