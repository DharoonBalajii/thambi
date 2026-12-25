using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Thambi.Core;
using Thambi.Core.Library;
using UglyToad.PdfPig;

namespace Thambi.Services.Library;

public sealed class MaterialReadException(string fileName, string reason) : Exception($"{fileName}: {reason}")
{
    public string FileName { get; } = fileName;
    public string Reason { get; } = reason;
}

/// <summary>The text of a material, one entry per page (or per slide).</summary>
public sealed record MaterialText(IReadOnlyList<string> PageTexts, int PagesReadFromPictures)
{
    /// <summary>All pages of a PDF, also those past the ones that were read.</summary>
    public int? PageCount { get; init; }
    /// <summary>Something on a page can't be seen by a reader, and was left out (<see cref="HiddenText"/>).</summary>
    public bool LeftOutHiddenText { get; init; }
}

/// <summary>
/// Reads study materials without Office installed (port of StudyMaterialReader):
///  • .pptx and .docx are zips of XML: slide text sits in &lt;a:t&gt;, paragraphs in &lt;w:p&gt;;
///  • PDF text through PdfPig; a page with almost no text is a scan and is read with OCR;
///  • photos of notes through OCR; plain text and code as UTF-8.
/// Zip parts are read with a size cap so a crafted file cannot exhaust memory.
/// </summary>
public sealed class MaterialReader(IOcrEngine? ocr = null)
{
    public const int MaximumPages = 1_200;
    public const long MaximumTextFileBytes = 30_000_000;
    public const int MaximumPicturePages = 80;
    private const long MaximumZipPartBytes = 8_000_000;

    /// <param name="maximumPages">Of a PDF, only its first pages: a file that goes with one question needs no more.</param>
    public async Task<MaterialText> ReadAsync(string path, MaterialKind kind, CancellationToken cancellationToken, int maximumPages = MaximumPages)
    {
        var name = Path.GetFileName(path);
        var info = new FileInfo(path);
        if (!info.Exists) throw new MaterialReadException(name, "the file is not there any more");
        if (kind is MaterialKind.Text or MaterialKind.Note or MaterialKind.Document or MaterialKind.Slides && info.Length > MaximumTextFileBytes)
            throw new MaterialReadException(name, "too large to be study material");

        switch (kind)
        {
            case MaterialKind.Pdf:
                return await ReadPdfAsync(path, name, Math.Min(maximumPages, MaximumPages), cancellationToken).ConfigureAwait(false);
            case MaterialKind.Image:
                if (ocr is null) throw new MaterialReadException(name, "reading pictures needs Windows text recognition");
                return new MaterialText([await ocr.RecognizeImageFileAsync(path, cancellationToken).ConfigureAwait(false) ?? ""], 1);
            case MaterialKind.Slides:
                if (!path.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase)) throw new MaterialReadException(name, "only .pptx slides can be read");
                return new MaterialText(SlideTexts(path, name), 0);
            case MaterialKind.Document:
                if (path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)) return new MaterialText([DocxText(path, name)], 0);
                if (path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                    return new MaterialText([HtmlText(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false))], 0);
                throw new MaterialReadException(name, "save it as .docx or PDF to add it");
            default:
                return new MaterialText([await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false)], 0);
        }
    }

    /// <summary>How many pages of a PDF are read, or null when it can't be opened.</summary>
    public static int? PdfPageCount(string path)
    {
        try
        {
            using var document = PdfDocument.Open(path);
            return Math.Min(document.NumberOfPages, MaximumPages);
        }
        catch (Exception) { return null; } // moved, damaged or locked with a password
    }

    private async Task<MaterialText> ReadPdfAsync(string path, string name, int maximumPages, CancellationToken cancellationToken)
    {
        var pages = new List<string>();
        var picturePages = 0;
        var pageCount = 0;
        var leftOutHiddenText = false;
        PdfDocument document;
        try { document = PdfDocument.Open(path); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new MaterialReadException(name, "the PDF could not be opened (it may be locked)");
        }
        using (document)
        {
            pageCount = document.NumberOfPages;
            var count = Math.Min(pageCount, maximumPages);
            for (var number = 1; number <= count; number++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string text;
                try
                {
                    (text, var leftOut) = PdfPageText.Read(document.GetPage(number));
                    leftOutHiddenText |= leftOut;
                }
                catch (Exception) { text = ""; }
                // A scanned page has no text layer: read it from its picture instead.
                if (text.Trim().Length < 25 && ocr is not null && picturePages < MaximumPicturePages)
                {
                    var recognized = await ocr.RecognizePdfPageAsync(path, number, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(recognized))
                    {
                        text = recognized;
                        picturePages++;
                    }
                }
                pages.Add(text);
            }
        }
        return new MaterialText(pages, picturePages) { PageCount = pageCount, LeftOutHiddenText = leftOutHiddenText };
    }

    /// <summary>Slide texts in slide order: each &lt;a:t&gt; run on its own line, speaker notes after.</summary>
    public static IReadOnlyList<string> SlideTexts(string path, string name)
    {
        using var zip = OpenZip(path, name);
        var slides = zip.Entries
            .Select(e => (Entry: e, Match: Regex.Match(e.FullName, @"^ppt/slides/slide(\d+)\.xml$")))
            .Where(x => x.Match.Success)
            .OrderBy(x => int.Parse(x.Match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        if (slides.Count == 0) throw new MaterialReadException(name, "no slides found");
        var notesByNumber = zip.Entries
            .Select(e => (Entry: e, Match: Regex.Match(e.FullName, @"^ppt/notesSlides/notesSlide(\d+)\.xml$")))
            .Where(x => x.Match.Success)
            .ToDictionary(x => int.Parse(x.Match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), x => x.Entry);

        return slides.Take(MaximumPages).Select(slide =>
        {
            var number = int.Parse(slide.Match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            var text = string.Join("\n", TextRuns(slide.Entry, "t", "http://schemas.openxmlformats.org/drawingml/2006/main"));
            // Speaker notes are often where the lecturer wrote the real explanation.
            // (Note slide numbers usually, but not always, match; a mismatch only misplaces notes by a page.)
            if (notesByNumber.TryGetValue(number, out var notes))
            {
                // The notes page repeats the slide number as its own run: leave that one out.
                var slideNumberText = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var noteText = string.Join(" ", TextRuns(notes, "t", "http://schemas.openxmlformats.org/drawingml/2006/main")
                    .Where(run => run.Trim() != slideNumberText)).Trim();
                if (noteText.Length > 0) text += "\n\nspeaker notes: " + noteText;
            }
            return text;
        }).ToList();
    }

    /// <summary>A Word document's text: one line per paragraph, tabs and breaks kept.</summary>
    public static string DocxText(string path, string name)
    {
        using var zip = OpenZip(path, name);
        var body = zip.GetEntry("word/document.xml") ?? throw new MaterialReadException(name, "no document body found");
        const string w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var text = new StringBuilder();
        using var reader = SafeXmlReader(body);
        var isInText = reader.Read();
        while (isInText)
        {
            if (reader is { NodeType: XmlNodeType.Element, LocalName: "t", NamespaceURI: w })
            {
                // This already goes on to what comes next, which can be a tab or a break.
                text.Append(reader.ReadElementContentAsString());
                isInText = !reader.EOF;
                continue;
            }
            if (reader.NamespaceURI == w) AppendMark();
            isInText = reader.Read();
        }
        return text.ToString();

        void AppendMark()
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                switch (reader.LocalName)
                {
                    case "tab": text.Append('\t'); break;
                    case "br" or "cr": text.Append('\n'); break;
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "p")
            {
                text.Append('\n');
            }
        }
    }

    public static string HtmlText(string html)
    {
        var withoutScripts = Regex.Replace(html, @"<(script|style)[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase);
        var withBreaks = Regex.Replace(withoutScripts, @"<(br|/p|/div|/li|/h\d)[^>]*>", "\n", RegexOptions.IgnoreCase);
        var text = Regex.Replace(withBreaks, "<[^>]+>", " ");
        return System.Net.WebUtility.HtmlDecode(text);
    }

    private static ZipArchive OpenZip(string path, string name)
    {
        try { return ZipFile.OpenRead(path); }
        catch (InvalidDataException) { throw new MaterialReadException(name, "the file is damaged or not really a .pptx/.docx"); }
    }

    private static IEnumerable<string> TextRuns(ZipArchiveEntry entry, string localName, string namespaceUri)
    {
        using var reader = SafeXmlReader(entry);
        var runs = new List<string>();
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == localName && reader.NamespaceURI == namespaceUri)
            {
                var value = reader.ReadElementContentAsString();
                if (value.Trim().Length > 0) runs.Add(value);
            }
        }
        return runs;
    }

    /// <summary>No DTDs, no external entities, and a hard cap on the part's size (zip bombs).</summary>
    private static XmlReader SafeXmlReader(ZipArchiveEntry entry)
    {
        if (entry.Length > MaximumZipPartBytes) throw new MaterialReadException(entry.FullName, "a part of the file is too large");
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumZipPartBytes,
            IgnoreWhitespace = false,
        };
        return XmlReader.Create(entry.Open(), settings);
    }
}
