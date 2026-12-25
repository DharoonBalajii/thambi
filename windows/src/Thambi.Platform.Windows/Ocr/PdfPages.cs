using Thambi.Core;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Thambi.Platform.Windows.Ocr;

/// <summary>A page drawn as a picture, and the size the page has in the file.</summary>
/// <param name="Picture">A PNG.</param>
public sealed record DrawnPage(int Number, byte[] Picture, double Width, double Height);

/// <summary>
/// The pages of one PDF for the source page, drawn by Windows itself (Windows.Data.Pdf), one at a
/// time and at the width they are shown. The last few are kept, so that going back is quick; a whole
/// book of pictures would fill the memory.
/// </summary>
public sealed class PdfPages
{
    private const int MaximumKept = 4;
    /// <summary>The longest side of a picture. A page of a poster would ask for much more.</summary>
    private const double MaximumSide = 4_000;

    private readonly PdfDocument _document;
    private readonly SemaphoreSlim _drawing = new(1, 1);
    private readonly List<(int Width, DrawnPage Page)> _kept = [];

    private PdfPages(PdfDocument document) => _document = document;

    public int Count => (int)_document.PageCount;

    /// <summary>Null when the file is gone, damaged or locked with a password.</summary>
    public static async Task<PdfPages?> OpenAsync(string path, IThambiLog log)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
            var document = await PdfDocument.LoadFromFileAsync(file).AsTask().ConfigureAwait(false);
            return document.PageCount == 0 ? null : new PdfPages(document);
        }
        catch (Exception error)
        {
            log.Warn($"A PDF could not be opened: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>Draws a page this many pixels wide. Throws when it is cancelled, or when Windows can't draw the page.</summary>
    /// <param name="number">From 1.</param>
    public async Task<DrawnPage> DrawAsync(int number, int pixelWidth, CancellationToken cancellationToken)
    {
        await _drawing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var kept = _kept.FindIndex(k => k.Page.Number == number && k.Width == pixelWidth);
            if (kept >= 0)
            {
                var again = _kept[kept];
                _kept.RemoveAt(kept);
                _kept.Add(again);
                return again.Page;
            }
            using var page = _document.GetPage((uint)(number - 1));
            var (width, height) = (page.Size.Width, page.Size.Height);
            if (!(width > 0 && height > 0)) throw new InvalidDataException("A page without a size");
            var scale = Math.Min(pixelWidth / width, MaximumSide / Math.Max(width, height));
            using var drawn = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(drawn, new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(1, Math.Round(width * scale)),
                DestinationHeight = (uint)Math.Max(1, Math.Round(height * scale)),
            }).AsTask(cancellationToken).ConfigureAwait(false);
            var picture = new byte[drawn.Size];
            using (var reader = new DataReader(drawn.GetInputStreamAt(0)))
            {
                await reader.LoadAsync((uint)picture.Length).AsTask(cancellationToken).ConfigureAwait(false);
                reader.ReadBytes(picture);
            }
            var result = new DrawnPage(number, picture, width, height);
            _kept.Add((pixelWidth, result));
            if (_kept.Count > MaximumKept) _kept.RemoveAt(0);
            return result;
        }
        finally { _drawing.Release(); }
    }
}
