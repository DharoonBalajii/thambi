using Thambi.Core.Library;
using Thambi.Services.Library;

namespace Thambi.Services.Tests;

/// <summary>What the source page shows as text: the file, or what the library kept of it.</summary>
public class SourceTextTests
{
    [Fact]
    public async Task WhatWasKept_ReadsLikeTheFile_WithoutThePartsThatRepeat()
    {
        using var folder = new TempFolder();
        var text = string.Join(' ', Enumerable.Range(1, 60).Select(n => $"Point {n} explains how memory pages are moved between the disk and the frames."));
        File.WriteAllText(folder.File("paging.txt"), text);
        var library = new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);
        var material = Assert.Single((await library.AddFilesAsync([folder.File("paging.txt")], "OS", null, CancellationToken.None)).Added);
        Assert.True(material.PassageCount > 3);

        Assert.Equal(text, SourceText.Kept(library, material.Id, null));
        Assert.Equal(text, SourceText.Kept(library, material.Id, 7)); // a text file has no pages
        Assert.Equal("", SourceText.Kept(library, Guid.NewGuid(), null));
        Assert.Equal([text], await SourceText.OfFileAsync(material, CancellationToken.None));
    }

    [Fact]
    public async Task OnlyThePageAskedFor()
    {
        using var folder = new TempFolder();
        PdfFiles.Write(folder.File("os.pdf"), ["The first page is about processes and threads.", "The second page is about paging and frames."]);
        var library = new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);
        var material = Assert.Single((await library.AddFilesAsync([folder.File("os.pdf")], "OS", null, CancellationToken.None)).Added);
        Assert.Contains("paging", SourceText.Kept(library, material.Id, 2));
        Assert.DoesNotContain("threads", SourceText.Kept(library, material.Id, 2));
        Assert.Equal("", SourceText.Kept(library, material.Id, 3));
    }
}
