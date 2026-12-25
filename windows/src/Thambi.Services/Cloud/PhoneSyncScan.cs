using SkiaSharp;
using Thambi.Core.Sync;
using Thambi.Services.Storage;

namespace Thambi.Services.Cloud;

internal enum PhoneSyncScanResult
{
    /// <summary>In the library: its pages can go from the server.</summary>
    Kept,

    /// <summary>A page is not a real picture. Its pages are left alone.</summary>
    Unreadable,

    /// <summary>The disk is full, say. It is offered again.</summary>
    NotSaved,
}

/// <summary>
/// The pages of one scan from the phone, checked and put together as one PDF. The pages came over the
/// network, so each has to be a complete JPEG of a sensible size before anything opens it for real.
/// </summary>
internal static class PhoneSyncScan
{
    // The phone shrinks a page to about two million pixels. A small file can claim to be a picture that
    // would take gigabytes to open.
    private const int LeastSide = 16, MostSide = 10_000, MostPixels = 40_000_000;

    /// <summary>The longer side of a page in the PDF, in points: that of A4.</summary>
    private const float PageSide = 842;

    /// <summary>
    /// Where the PDF of a scan is kept. The folder is named after the scan, so taking the same scan twice
    /// (Thambi was closed in between) gives one file and not two.
    /// </summary>
    public static string FileFor(SyncScan scan, string folder) => Path.Combine(folder, scan.Id, SyncNotes.FileTitle(scan.Title) + ".pdf");

    /// <summary>Throws nothing: the result says what happened.</summary>
    public static PhoneSyncScanResult Write(SyncScan scan, string file)
    {
        if (Pdf(scan.Pages) is not { } pdf) return PhoneSyncScanResult.Unreadable;
        try
        {
            DataFiles.Write(file, pdf);
            return PhoneSyncScanResult.Kept;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return PhoneSyncScanResult.NotSaved; }
    }

    /// <summary>One page for each picture, or null when there are none or one of them is not a real picture.</summary>
    public static byte[]? Pdf(IReadOnlyList<byte[]> pages)
    {
        if (pages.Count == 0) return null;
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        {
            if (document is null) return null;
            foreach (var page in pages)
            {
                // Made from the JPEG itself, so the PDF holds the phone's own picture and not a second,
                // worse copy. A picture that lies on its side comes out upright.
                using var data = SKData.CreateCopy(page);
                if (!IsPicture(data, page)) return null;
                using var picture = SKImage.FromEncodedData(data);
                if (picture is null) return null;
                var scale = PageSide / Math.Max(picture.Width, picture.Height);
                var (width, height) = (picture.Width * scale, picture.Height * scale);
                // The canvas belongs to the document.
                var canvas = document.BeginPage(width, height);
                canvas.DrawImage(picture, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                document.EndPage();
            }
            document.Close();
        }
        return stream.ToArray();
    }

    /// <summary>One whole JPEG of a sensible size.</summary>
    private static bool IsPicture(SKData data, byte[] bytes)
    {
        // The size is read from the start of the file, before the picture is opened.
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg) return false;
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width is < LeastSide or > MostSide || height is < LeastSide or > MostSide || width * height > MostPixels || !EndsWhole(bytes)) return false;
        // Opened once at a small size: a file that only begins like a JPEG fails here.
        var small = codec.GetScaledDimensions(0.125f);
        using var opened = new SKBitmap(new SKImageInfo(small.Width, small.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        return codec.GetPixels(opened.Info, opened.GetPixels()) == SKCodecResult.Success;
    }

    /// <summary>A JPEG that was cut off has no end mark. A few zeros after it are common.</summary>
    private static bool EndsWhole(byte[] bytes)
    {
        var end = bytes.Length;
        while (end > 0 && bytes.Length - end < 64 && bytes[end - 1] == 0) end--;
        return end >= 2 && bytes[end - 2] == 0xFF && bytes[end - 1] == 0xD9;
    }
}
