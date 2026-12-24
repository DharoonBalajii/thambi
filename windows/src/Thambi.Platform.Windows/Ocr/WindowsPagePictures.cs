using Thambi.Core;
using Thambi.Services.Library;
using Thambi.Services.Rendering;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Thambi.Platform.Windows.Ocr;

/// <summary>
/// Draws PDF pages (Windows.Data.Pdf) and photos (Windows Imaging) as the pictures the AI reads.
/// Windows opens the formats it has codecs for: JPEG and PNG always, HEIC photos from a phone when
/// its extension is there.
/// </summary>
public sealed class WindowsPagePictures(IThambiLog? log = null) : IPagePictures
{
    /// <summary>A crafted picture of a few kilobytes can claim to be enormous (the Mac's limit too).</summary>
    private const long MaximumPixels = 150_000_000;

    private readonly IThambiLog _log = log ?? NullLog.Instance;

    public async Task<byte[]?> PdfPageAsync(string path, int pageNumber, CancellationToken cancellationToken)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken).ConfigureAwait(false);
            var document = await PdfDocument.LoadFromFileAsync(file).AsTask(cancellationToken).ConfigureAwait(false);
            if (pageNumber < 1 || pageNumber > document.PageCount) return null;
            using var page = document.GetPage((uint)(pageNumber - 1));
            using var drawn = new InMemoryRandomAccessStream();
            var (width, height) = PagePicture.SizeForPage(page.Size.Width, page.Size.Height);
            await page.RenderToStreamAsync(drawn, new PdfPageRenderOptions { DestinationWidth = (uint)width, DestinationHeight = (uint)height }).AsTask(cancellationToken).ConfigureAwait(false);
            drawn.Seek(0);
            return await EncodeAsync(drawn, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _log.Warn($"PDF page picture failed: {error.GetType().Name}");
            return null;
        }
    }

    public async Task<byte[]?> PhotoAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken).ConfigureAwait(false);
            using var stream = await file.OpenAsync(FileAccessMode.Read).AsTask(cancellationToken).ConfigureAwait(false);
            return await EncodeAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _log.Warn($"Photo could not be opened: {error.GetType().Name}");
            return null;
        }
    }

    private static async Task<byte[]?> EncodeAsync(IRandomAccessStream stream, CancellationToken cancellationToken)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
        if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 || (long)decoder.PixelWidth * decoder.PixelHeight > MaximumPixels) return null;
        // Made smaller while it is decoded, so a large photo never sits in memory whole. Fant averages
        // the pixels it leaves out, which keeps thin handwriting.
        var (width, height) = PagePicture.SizeFor(decoder.PixelWidth, decoder.PixelHeight);
        var transform = new BitmapTransform { ScaledWidth = (uint)width, ScaledHeight = (uint)height, InterpolationMode = BitmapInterpolationMode.Fant };
        // A phone notes in the file which way up it was held; without that, half of all photos lie on their side.
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(cancellationToken).ConfigureAwait(false);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        // System has a Buffer too.
        var buffer = new global::Windows.Storage.Streams.Buffer((uint)pixels.Length);
        bitmap.CopyToBuffer(buffer);
        using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(pixels);
        return PagePicture.Encode(pixels, bitmap.PixelWidth, bitmap.PixelHeight, bitmap.PixelWidth * 4);
    }
}
