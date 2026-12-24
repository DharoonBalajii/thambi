using Thambi.Core.Study;

namespace Thambi.Services.Rendering;

/// <summary>
/// A page or a photo as the JPEG the AI reads (StudyMaterialReader.pagePicture on the Mac). It is
/// drawn anew, so nothing hidden in the file, like the place a photo was taken, goes along.
/// </summary>
public static class PagePicture
{
    /// <summary>The Mac's JPEG 0.75: small enough to send, sharp enough for handwriting.</summary>
    public const int JpegQuality = 75;

    /// <summary>The size a picture is sent at: its own, or smaller when a side is longer than <see cref="StudyPageReading.LongestImageSide"/>.</summary>
    public static (int Width, int Height) SizeFor(double width, double height)
    {
        var scale = Math.Min(1, StudyPageReading.LongestImageSide / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale, MidpointRounding.AwayFromZero)), Math.Max(1, (int)Math.Round(height * scale, MidpointRounding.AwayFromZero)));
    }

    /// <summary>The size a PDF page is drawn at: as large as is sent, whatever size the page itself has.</summary>
    public static (int Width, int Height) SizeForPage(double width, double height)
    {
        var longest = Math.Max(width, height);
        return SizeFor(width / longest * StudyPageReading.LongestImageSide, height / longest * StudyPageReading.LongestImageSide);
    }

    /// <param name="bgra">Top-down rows of 32-bit BGRA pixels, the colours multiplied by alpha. Written on: see-through parts become white, as on paper.</param>
    /// <param name="stride">Bytes per row in <paramref name="bgra"/> (at least width × 4).</param>
    public static byte[] Encode(Span<byte> bgra, int width, int height, int stride)
    {
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var missing = 255 - bgra[i + 3];
            if (missing == 0) continue;
            for (var channel = 0; channel < 3; channel++) bgra[i + channel] = (byte)Math.Min(255, bgra[i + channel] + missing);
            bgra[i + 3] = 255;
        }
        var (targetWidth, targetHeight) = SizeFor(width, height);
        return ScreenshotEncoder.Encode(bgra, width, height, stride, targetWidth, targetHeight, JpegQuality);
    }
}
