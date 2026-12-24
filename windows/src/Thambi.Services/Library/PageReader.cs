using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using UglyToad.PdfPig;

namespace Thambi.Services.Library;

/// <summary>
/// Pages and photos as pictures the AI can read: JPEG, no side longer than
/// <see cref="StudyPageReading.LongestImageSide"/>. Null when the file or the page can't be opened.
/// </summary>
public interface IPagePictures
{
    /// <param name="pageNumber">From 1.</param>
    Task<byte[]?> PdfPageAsync(string path, int pageNumber, CancellationToken cancellationToken);
    Task<byte[]?> PhotoAsync(string path, CancellationToken cancellationToken);
}

/// <summary>
/// What could be sent of a material, for the question the student answers first: how many pages, and
/// about what they cost. Nothing has been sent yet.
/// </summary>
/// <param name="PicturePages">Pages without text of their own (scans, photos).</param>
/// <param name="AllPages">Every page. Empty when the original can't be opened any more.</param>
public sealed record PagesToRead(StudyMaterial Material, IReadOnlyList<int> PicturePages, IReadOnlyList<int> AllPages)
{
    /// <summary>What to say instead of asking, or null.</summary>
    public string? Problem => AllPages.Count == 0 ? "The original file couldn't be opened. Was it moved?" : null;

    /// <summary>"Send 12 scanned pages, about ₹0.90", or null when there are none.</summary>
    public string? PicturePagesTitle => PicturePages.Count == 0 ? null : Title(PicturePages, Material.Kind == MaterialKind.Image ? "picture" : "scanned page");

    /// <summary>"Send 30 pages, about ₹2.26", or null when that is no more than the scanned ones.</summary>
    public string? AllPagesTitle => AllPages.Count <= PicturePages.Count ? null : Title(AllPages, "page");

    private static string Title(IReadOnlyList<int> pages, string name)
    {
        var count = Math.Min(pages.Count, StudyPageReading.MaximumPagesAtOnce);
        return $"Send {count} {name}{(count == 1 ? "" : "s")}, about {StudyCost.Label(StudyPageReading.EstimatedRupees(count))}";
    }
}

/// <summary>The page being read now. <see cref="Number"/> counts the pages sent, from 1; it is not the page's own number.</summary>
public sealed record PageReadProgress(Guid MaterialId, string Title, int Number, int Count)
{
    public string Text => Count > 1 ? $"{Title}, page {Number} of {Count}" : Title;
}

/// <summary>How a reading ended.</summary>
/// <param name="PagesRead">Pages whose text is in the library now.</param>
/// <param name="Rupees">What all requests cost, also those that found nothing.</param>
/// <param name="Message">A sentence for the student when not all went well, or null.</param>
public sealed record PageReadResult(Guid MaterialId, string Title, int PagesRead, int PagesAsked, double Rupees, string? Message);

/// <summary>
/// Sends pictures of pages to the AI and keeps what it reads in place of what was known of them
/// (StudyLibraryStore.readWithAI on the Mac). For Tamil, Hindi and other Indian scripts and for
/// handwriting, which this PC can't read. Started only by the student, who has seen the number of
/// pages and the cost (<see cref="PagesAsync"/>); one material at a time, one page a request.
/// </summary>
public sealed class PageReader : IDisposable
{
    private readonly StudyLibraryStore _library;
    private readonly IAnswerModel _model;
    private readonly IPagePictures _pictures;
    private readonly IThambiLog _log;
    private int _isReading;
    private volatile bool _isDisposed;
    private CancellationTokenSource? _stop;

    public PageReader(StudyLibraryStore library, IAnswerModel model, IPagePictures pictures, IThambiLog? log = null)
    {
        _library = library;
        _model = model;
        _pictures = pictures;
        _log = log ?? NullLog.Instance;
    }

    /// <summary>The page or the state changed. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>What is being read now, or null.</summary>
    public PageReadProgress? Current { get; private set; }

    /// <summary>How the last reading ended, until it is dismissed or the next one starts.</summary>
    public PageReadResult? Last { get; private set; }

    /// <summary>Only PDFs and photos have pictures of pages.</summary>
    public static bool CanRead(StudyMaterial material) => material.Kind is MaterialKind.Pdf or MaterialKind.Image;

    /// <summary>
    /// Which pages could be sent. Free, and nothing leaves the PC. A long scan is read in parts: pages
    /// already read are not offered again, unless all of them are. A long PDF takes a few seconds.
    /// </summary>
    public Task<PagesToRead> PagesAsync(StudyMaterial material, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        List<int> pictures = [], all = [];
        if (material.Kind == MaterialKind.Pdf) (pictures, all) = PdfPages(material.SourcePath, cancellationToken);
        else if (material.Kind == MaterialKind.Image && File.Exists(material.SourcePath)) pictures = all = [1];
        return new PagesToRead(material, StudyPageReading.StillToRead(pictures, material.PagesReadWithAi), StudyPageReading.StillToRead(all, material.PagesReadWithAi));
    }, cancellationToken);

    private static (List<int> Pictures, List<int> All) PdfPages(string path, CancellationToken cancellationToken)
    {
        var pictures = new List<int>();
        var all = new List<int>();
        PdfDocument document;
        try { document = PdfDocument.Open(path); }
        catch (Exception) { return (pictures, all); } // moved, damaged or locked with a password
        using (document)
        {
            for (var number = 1; number <= Math.Min(document.NumberOfPages, MaterialReader.MaximumPages); number++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string text;
                try { text = string.Join(" ", document.GetPage(number).GetWords().Select(word => word.Text)); }
                catch (Exception) { text = ""; }
                all.Add(number);
                if (StudyPageReading.IsPictureOfPage(text)) pictures.Add(number);
            }
        }
        return (pictures, all);
    }

    /// <summary>
    /// Reads the pages, at most <see cref="StudyPageReading.MaximumPagesAtOnce"/> of them. Costs money:
    /// only after the student chose these pages. What was read is kept when it is stopped or a page
    /// fails. Null when nothing was started: another reading is running, or the material is gone.
    /// </summary>
    public async Task<PageReadResult?> ReadAsync(Guid materialId, IReadOnlyList<int> pages, CancellationToken cancellationToken = default)
    {
        if (_library.Materials.FirstOrDefault(m => m.Id == materialId) is not { } material || !CanRead(material)) return null;
        var asked = pages.Where(page => page >= 1).Distinct().Take(material.Kind == MaterialKind.Image ? 1 : StudyPageReading.MaximumPagesAtOnce).ToArray();
        if (asked.Length == 0 || _isDisposed || Interlocked.Exchange(ref _isReading, 1) == 1) return null;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Volatile.Write(ref _stop, stop);
        PageReadResult? result = null;
        try
        {
            Last = null;
            result = await ReadPagesAsync(material, asked, stop.Token).ConfigureAwait(false);
            _log.Info($"Pages read with AI: {result.PagesRead} of {result.PagesAsked}");
        }
        finally
        {
            Volatile.Write(ref _stop, null);
            Current = null;
            Last = result;
            Volatile.Write(ref _isReading, 0);
            Changed?.Invoke();
        }
        return result;
    }

    private async Task<PageReadResult> ReadPagesAsync(StudyMaterial material, int[] asked, CancellationToken cancellationToken)
    {
        var read = new Dictionary<int, string>();
        var rupees = 0.0;
        string? problem = null;
        for (var i = 0; i < asked.Length && problem is null; i++)
        {
            Current = new PageReadProgress(material.Id, material.Title, i + 1, asked.Length);
            Changed?.Invoke();
            try
            {
                if (await PictureAsync(material, asked[i], cancellationToken).ConfigureAwait(false) is not { } picture)
                {
                    problem = $"The original of {material.Title} couldn't be opened. Was it moved?";
                    break;
                }
                var reply = await StudyAi.CompleteAsync(_model, StudyPageReading.SystemPrompt, null, StudyPageReading.Prompt(asked[i], material.Title),
                    StudyPageReading.MaximumOutputTokens, cancellationToken, [new LabeledImage(picture, "the page")]).ConfigureAwait(false);
                rupees += reply.Rupees;
                if (StudyPageReading.TextFromReply(reply.Text) is { } text) read[asked[i]] = text;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                problem = "Stopped.";
            }
            catch (Exception error)
            {
                _log.Warn($"Reading a page with AI failed: {error.GetType().Name}");
                problem = StudyAi.FriendlyError(error);
            }
        }

        var kept = 0;
        // Once Thambi is closing nothing is written any more: the folder may be about to be erased.
        if (read.Count > 0 && !_isDisposed)
        {
            try
            {
                // Not cancelled by Stop: these pages are paid for.
                if (await Task.Run(() => _library.ReplacePages(material.Id, read), CancellationToken.None).ConfigureAwait(false)) kept = read.Count;
                else problem = $"{material.Title} is no longer in your library.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Pages read with AI could not be saved: {error.GetType().Name}");
                problem = "The text couldn't be saved on this PC. Is the disk full?";
            }
        }
        var message = problem is not null ? (kept == 0 ? problem : $"{kept} of {asked.Length} pages of {material.Title} were read. {problem}")
            : kept == 0 ? $"No readable text was found in {material.Title}."
            : null;
        return new PageReadResult(material.Id, material.Title, kept, asked.Length, rupees, message);
    }

    private async Task<byte[]?> PictureAsync(StudyMaterial material, int page, CancellationToken cancellationToken)
    {
        try
        {
            return material.Kind == MaterialKind.Image
                ? await _pictures.PhotoAsync(material.SourcePath, cancellationToken).ConfigureAwait(false)
                : await _pictures.PdfPageAsync(material.SourcePath, page, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _log.Warn($"The picture of a page could not be made: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>Stops after the page being read. Pages already read are kept.</summary>
    public void Stop()
    {
        try { Volatile.Read(ref _stop)?.Cancel(); }
        catch (ObjectDisposedException) { /* it just finished */ }
    }

    public void DismissLast()
    {
        Last = null;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _isDisposed = true;
        Stop();
    }
}
