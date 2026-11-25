using Thambi.Core;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Thambi.Platform.Windows.Ocr;

/// <summary>
/// Reads text from pictures and scanned PDF pages on this PC with Windows.Media.Ocr (the Mac uses
/// Vision). Uses the languages in the user's Windows profile; free and offline.
/// </summary>
public sealed class WindowsOcrEngine(IThambiLog? log = null) : IOcrEngine
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;
    private readonly OcrEngine? _engine = OcrEngine.TryCreateFromUserProfileLanguages();

    public async Task<string?> RecognizeImageFileAsync(string path, CancellationToken cancellationToken)
    {
        if (_engine is null) return null;
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken).ConfigureAwait(false);
        using var stream = await file.OpenAsync(FileAccessMode.Read).AsTask(cancellationToken).ConfigureAwait(false);
        return await RecognizeStreamAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> RecognizePdfPageAsync(string path, int pageNumber, CancellationToken cancellationToken)
    {
        if (_engine is null) return null;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken).ConfigureAwait(false);
            var document = await PdfDocument.LoadFromFileAsync(file).AsTask(cancellationToken).ConfigureAwait(false);
            if (pageNumber < 1 || pageNumber > document.PageCount) return null;
            using var page = document.GetPage((uint)(pageNumber - 1));
            using var rendered = new InMemoryRandomAccessStream();
            // About 2000 px wide: enough for OCR on lecture scans, inside OcrEngine.MaxImageDimension.
            var width = (uint)Math.Min(OcrEngine.MaxImageDimension, 2000);
            await page.RenderToStreamAsync(rendered, new PdfPageRenderOptions { DestinationWidth = width }).AsTask(cancellationToken).ConfigureAwait(false);
            rendered.Seek(0);
            return await RecognizeStreamAsync(rendered, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _log.Warn($"PDF page OCR failed: {error.GetType().Name}");
            return null;
        }
    }

    private async Task<string?> RecognizeStreamAsync(IRandomAccessStream stream, CancellationToken cancellationToken)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
        var transform = new BitmapTransform();
        var longest = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
        if (longest > OcrEngine.MaxImageDimension)
        {
            var factor = (double)OcrEngine.MaxImageDimension / longest;
            transform.ScaledWidth = (uint)(decoder.PixelWidth * factor);
            transform.ScaledHeight = (uint)(decoder.PixelHeight * factor);
        }
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(cancellationToken).ConfigureAwait(false);
        var result = await _engine!.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
        return string.Join("\n", result.Lines.Select(line => line.Text));
    }
}
