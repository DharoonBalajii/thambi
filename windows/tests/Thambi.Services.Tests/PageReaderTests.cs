using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Routing;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Rendering;

namespace Thambi.Services.Tests;

/// <summary>Answers each request with what the test says. The number counts requests from 1.</summary>
internal sealed class AnsweringModel(Func<AnswerRequest, int, string> answer) : IAnswerModel
{
    public List<AnswerRequest> Requests { get; } = [];

    public Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        return Task.FromResult(new AnswerResult(answer(request, Requests.Count), new TokenUsage(1_000, 0, 0, 500)));
    }
}

/// <summary>Small PDFs written by hand. An empty text makes a page without any, like a scan.</summary>
internal static class PdfFiles
{
    public static void Write(string path, params string[] pageTexts)
    {
        var kids = string.Join(' ', pageTexts.Select((_, i) => $"{4 + i * 2} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {pageTexts.Length} /Kids [{kids}] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        for (var i = 0; i < pageTexts.Length; i++)
        {
            var content = pageTexts[i].Length == 0 ? "" : $"BT /F1 12 Tf 40 700 Td ({pageTexts[i]}) Tj ET";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + i * 2} 0 R >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        var file = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Length);
            file.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var start = file.Length;
        file.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) file.Append($"{offset:0000000000} 00000 n \n");
        file.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        File.WriteAllText(path, file.ToString(), Encoding.ASCII);
    }
}

public class PageReaderTests
{
    private const string FirstPage = "A process is a program being run by the operating system.";
    private const string LastPage = "A deadlock needs four conditions at the same time to happen.";

    private sealed class FakePictures(Func<int, byte[]?>? page = null) : IPagePictures
    {
        public List<int> Asked { get; } = [];

        public Task<byte[]?> PdfPageAsync(string path, int pageNumber, CancellationToken cancellationToken)
        {
            Asked.Add(pageNumber);
            return Task.FromResult(page is null ? [0xFF, 0xD8, (byte)pageNumber] : page(pageNumber));
        }

        public Task<byte[]?> PhotoAsync(string path, CancellationToken cancellationToken) => PdfPageAsync(path, 1, cancellationToken);
    }

    private static StudyLibraryStore OpenLibrary(TempFolder folder) => new(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);

    /// <summary>A library with one PDF of these pages.</summary>
    private static async Task<(StudyLibraryStore Library, StudyMaterial Material)> WithPdfAsync(TempFolder folder, params string[] pages)
    {
        var file = folder.File("Unit 1.pdf");
        PdfFiles.Write(file, pages);
        var library = OpenLibrary(folder);
        var result = await library.AddFilesAsync([file], "OS", null, CancellationToken.None);
        return (library, result.Added.Single());
    }

    [Fact]
    public async Task ScannedPagesAreCountedBeforeAnythingIsSent()
    {
        using var folder = new TempFolder();
        var (library, material) = await WithPdfAsync(folder, FirstPage, "", "12", LastPage);
        var model = new AnsweringModel((_, _) => "text");
        using var reader = new PageReader(library, model, new FakePictures());

        var pages = await reader.PagesAsync(material);
        Assert.Equal([2, 3], pages.PicturePages);
        Assert.Equal([1, 2, 3, 4], pages.AllPages);
        Assert.Equal($"Send 2 scanned pages, about {StudyCost.Label(StudyPageReading.EstimatedRupees(2))}", pages.PicturePagesTitle);
        Assert.StartsWith("Send 4 pages, about ₹", pages.AllPagesTitle);
        Assert.Null(pages.Problem);
        Assert.Empty(model.Requests);

        // Read in parts: what was read with AI is not offered again.
        var partlyRead = await reader.PagesAsync(material with { PagesReadWithAi = [2] });
        Assert.Equal([3], partlyRead.PicturePages);
        Assert.StartsWith("Send 1 scanned page, about ₹", partlyRead.PicturePagesTitle);

        File.Delete(material.SourcePath);
        var gone = await reader.PagesAsync(material);
        Assert.Equal("The original file couldn't be opened. Was it moved?", gone.Problem);
        Assert.Null(gone.PicturePagesTitle);
        Assert.Null(gone.AllPagesTitle);
    }

    [Fact]
    public async Task WhatIsReadTakesThePlaceOfThePageAndTheOthersStay()
    {
        using var folder = new TempFolder();
        var (library, material) = await WithPdfAsync(folder, FirstPage, "", LastPage);
        Assert.False(material.LooksGarbled);
        var model = new AnsweringModel((_, _) => "பக்கம் பற்றிய விளக்கம்\n\nENGLISH: paging, frames");
        var pictures = new FakePictures();
        using var reader = new PageReader(library, model, pictures);

        var result = await reader.ReadAsync(material.Id, [2]);
        Assert.NotNull(result);
        Assert.Null(result.Message);
        Assert.Equal(1, result.PagesRead);
        Assert.True(result.Rupees > 0);
        Assert.Same(result, reader.Last);
        Assert.Null(reader.Current);

        var request = Assert.Single(model.Requests);
        Assert.Equal(StudyPageReading.SystemPrompt, request.SystemPrompt);
        Assert.Equal("page 2 of \"Unit 1\"", request.UserPrompt);
        Assert.Equal("the page", Assert.Single(request.Images).Label);
        Assert.Equal(StudyPageReading.MaximumOutputTokens, request.MaximumOutputTokens);
        Assert.Equal(ModelRouter.HaikuModelId, request.Model);

        // The same after a restart, in reading order, and found by its English words.
        foreach (var store in new[] { library, OpenLibrary(folder) })
        {
            Assert.Equal([1, 2, 3], store.Passages("OS", null).Select(p => p.Passage.Page ?? 0));
            var stored = Assert.Single(store.Materials);
            Assert.Equal([2], stored.PagesReadWithAi);
            Assert.Equal(3, stored.PassageCount);
            var (sources, _) = await store.FindSourcesAsync("paging frames", null, 1, CancellationToken.None);
            Assert.Equal(2, sources[0].Page);
        }
        var json = JsonNode.Parse(await File.ReadAllTextAsync(folder.File(Path.Combine("Library", "materials.json"))))!.AsArray()[0]!;
        Assert.Equal(2, json["pagesReadWithAI"]!.AsArray().Single()!.GetValue<int>());
        Assert.Null(json["looksGarbled"]);
    }

    [Fact]
    public async Task AScanWithoutTextIsMarkedUntilItIsRead()
    {
        using var folder = new TempFolder();
        var (library, material) = await WithPdfAsync(folder, "");
        Assert.True(material.LooksGarbled);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(folder.File(Path.Combine("Library", "materials.json"))))!.AsArray()[0]!;
        Assert.True(json["looksGarbled"]!.GetValue<bool>());
        Assert.Null(json["pagesReadWithAI"]);
        Assert.True(OpenLibrary(folder).Materials[0].LooksGarbled);

        using var reader = new PageReader(library, new AnsweringModel((_, _) => "handwriting about semaphores"), new FakePictures());
        await reader.ReadAsync(material.Id, [1]);
        Assert.False(library.Materials[0].LooksGarbled);
    }

    [Fact]
    public async Task WhenAPageFailsTheOnesBeforeItAreKept()
    {
        using var folder = new TempFolder();
        var (library, material) = await WithPdfAsync(folder, "", "", "");
        var model = new AnsweringModel((_, number) => number == 2 ? throw new CloudAnswerException(HttpStatusCode.TooManyRequests, "Today's limit is used up.") : "text of the page");
        using var reader = new PageReader(library, model, new FakePictures());

        var result = await reader.ReadAsync(material.Id, [1, 2, 3]);
        Assert.Equal("1 of 3 pages of Unit 1 were read. Today's limit is used up.", result?.Message);
        Assert.Equal(2, model.Requests.Count); // it does not go on asking
        Assert.Equal([1], library.Materials[0].PagesReadWithAi);
        reader.DismissLast();
        Assert.Null(reader.Last);
    }

    [Fact]
    public async Task ProblemsAreSaidPlainly()
    {
        using var folder = new TempFolder();
        var (library, material) = await WithPdfAsync(folder, "");
        using var noFile = new PageReader(library, new AnsweringModel((_, _) => "x"), new FakePictures(_ => null));
        Assert.Equal("The original of Unit 1 couldn't be opened. Was it moved?", (await noFile.ReadAsync(material.Id, [1]))?.Message);
        using var damaged = new PageReader(library, new AnsweringModel((_, _) => "x"), new FakePictures(_ => throw new InvalidOperationException()));
        Assert.Equal("The original of Unit 1 couldn't be opened. Was it moved?", (await damaged.ReadAsync(material.Id, [1]))?.Message);
        using var blank = new PageReader(library, new AnsweringModel((_, _) => "NOTHING"), new FakePictures());
        Assert.Equal("No readable text was found in Unit 1.", (await blank.ReadAsync(material.Id, [1]))?.Message);
        using var offline = new PageReader(library, new AnsweringModel((_, _) => throw new HttpRequestException()), new FakePictures());
        Assert.Equal("Couldn't reach the AI service. Check your internet and try again.", (await offline.ReadAsync(material.Id, [1]))?.Message);
        Assert.Empty(library.Materials[0].PagesReadWithAi);
        Assert.Null(await blank.ReadAsync(Guid.NewGuid(), [1]));
        Assert.Null(await blank.ReadAsync(material.Id, []));
    }

    [Fact]
    public async Task NoMoreThanThirtyPagesAtOnceAndStopKeepsWhatIsRead()
    {
        using var folder = new TempFolder();
        var (library, material) = await WithPdfAsync(folder, "", "");
        var pictures = new FakePictures();
        using (var reader = new PageReader(library, new AnsweringModel((_, _) => "text"), pictures))
        {
            var result = await reader.ReadAsync(material.Id, Enumerable.Range(-1, 50).ToArray());
            Assert.Equal(30, result?.PagesAsked);
            Assert.Equal(Enumerable.Range(1, 30), pictures.Asked);
        }

        using var stopped = new PageReader(library, new AnsweringModel((_, _) => "newer text"), new FakePictures());
        stopped.Changed += () => { if (stopped.Current is { Number: 2 }) stopped.Stop(); };
        var half = await stopped.ReadAsync(material.Id, [1, 2, 3]);
        Assert.Equal("1 of 3 pages of Unit 1 were read. Stopped.", half?.Message);
        Assert.Equal("newer text", library.Passages(null, material.Id).First(p => p.Passage.Page == 1).Passage.Text);
        Assert.Equal("text", library.Passages(null, material.Id).First(p => p.Passage.Page == 2).Passage.Text);
    }

    [Fact]
    public async Task NothingIsWrittenOnceThambiCloses()
    {
        using var folder = new TempFolder();
        var (library, material) = await WithPdfAsync(folder, "", "");
        var reader = new PageReader(library, new AnsweringModel((_, _) => "text"), new FakePictures());
        reader.Changed += () => { if (reader.Current is { Number: 2 }) reader.Dispose(); };
        await reader.ReadAsync(material.Id, [1, 2]);
        Assert.Empty(library.Materials[0].PagesReadWithAi);
        Assert.Null(await reader.ReadAsync(material.Id, [1]));
    }

    [Fact]
    public async Task AMacLibraryWithPagesReadByAiOpens()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("Library"));
        await File.WriteAllTextAsync(folder.File(Path.Combine("Library", "materials.json")),
            """[{"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","title":"Bio","subject":"Biology","kind":"pdf","sourcePath":"/Users/x/bio.pdf","pageCount":3,"passageCount":0,"characterCount":0,"addedAt":800000000.5,"pagesReadFromPictures":0,"pagesReadWithAI":[1,3],"looksGarbled":true}]""");
        var material = Assert.Single(OpenLibrary(folder).Materials);
        Assert.Equal([1, 3], material.PagesReadWithAi);
        Assert.True(material.LooksGarbled);
    }

    [Fact]
    public async Task ANoteOfTheLibraryCanBeWrittenAnew()
    {
        using var folder = new TempFolder();
        var library = OpenLibrary(folder);
        var path = library.SaveNote("DBMS revision pack", "# DBMS revision pack\n\nnormal forms");
        Assert.True(library.UpdateNote(path, "# DBMS revision pack\n\nnormal forms and transactions"));
        Assert.EndsWith("and transactions", await File.ReadAllTextAsync(path));
        Assert.Single(library.Materials);
        var (sources, _) = await OpenLibrary(folder).FindSourcesAsync("transactions", null, 1, CancellationToken.None);
        Assert.Equal("DBMS revision pack", sources[0].MaterialTitle);

        // Only its own notes: another file stays as it is.
        var other = folder.File("essay.md");
        await File.WriteAllTextAsync(other, "my essay");
        Assert.False(library.UpdateNote(other, "x"));
        await library.AddFilesAsync([other], "English", null, CancellationToken.None);
        Assert.False(library.UpdateNote(other, "x"));
        Assert.Equal("my essay", await File.ReadAllTextAsync(other));
        File.Delete(path);
        Assert.False(library.UpdateNote(path, "x"));
        Assert.False(File.Exists(path));
    }
}

public class PagePictureTests
{
    [Fact]
    public void ALongSideIsMadeShorterAndASmallPictureIsNotMadeLarger()
    {
        Assert.Equal((1_568, 784), PagePicture.SizeFor(4_000, 2_000));
        Assert.Equal((640, 480), PagePicture.SizeFor(640, 480));
        Assert.Equal((1, 1_568), PagePicture.SizeFor(1, 40_000));
        // A page of a PDF has no pixels of its own: it is drawn as large as is sent.
        Assert.Equal((1_109, 1_568), PagePicture.SizeForPage(595, 841));
        Assert.Equal((1_568, 1_109), PagePicture.SizeForPage(841, 595));
    }

    [Fact]
    public void SeeThroughPartsBecomePaper()
    {
        // Black ink on a see-through ground, as note apps save it. Without white behind it the page is black.
        const int width = 64, height = 32;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width / 2; x++) pixels[(y * width + x) * 4 + 3] = 255;
        var jpeg = PagePicture.Encode(pixels, width, height, width * 4);
        Assert.Equal("image/jpeg", AnthropicRequest.DetectImageMediaType(jpeg));
        using var decoded = SKBitmap.Decode(jpeg);
        Assert.Equal(width, decoded.Width);
        Assert.True(decoded.GetPixel(10, 16).Red < 30);
        Assert.True(decoded.GetPixel(54, 16).Red > 225);
    }
}
