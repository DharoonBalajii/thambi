using Thambi.Core.Library;

namespace Thambi.Core.Tests;

public class LibraryTextTests
{
    private static StudyMaterial Material(MaterialKind kind, int pages, int fromPictures = 0, params int[] withAi) => new()
    {
        Id = Guid.NewGuid(), Title = "Unit 1", Subject = "DBMS", Kind = kind, SourcePath = "unit1", PageCount = pages,
        PagesReadFromPictures = fromPictures, PagesReadWithAi = withAi,
    };

    [Fact]
    public void Summary_SaysWhatLeftThePc()
    {
        Assert.Equal("1 material, 24 pages. Read on this PC, nothing uploaded.", LibraryText.Summary([Material(MaterialKind.Pdf, 24)]));
        Assert.Equal("2 materials, 2 pages. Read on this PC, except 1 you read with AI.",
            LibraryText.Summary([Material(MaterialKind.Text, 0), Material(MaterialKind.Image, 1, 0, 1)]));
    }

    [Fact]
    public void Detail_NamesTheKindAndHowItWasRead()
    {
        Assert.Equal("PDF, 24 pages", LibraryText.Detail(Material(MaterialKind.Pdf, 24)));
        Assert.Equal("PDF, 24 pages, 3 pages read from pictures", LibraryText.Detail(Material(MaterialKind.Pdf, 24, 3)));
        Assert.Equal("PDF, 24 pages, 1 page read with AI", LibraryText.Detail(Material(MaterialKind.Pdf, 24, 3, 7)));
        Assert.Equal("Slides, 1 slide", LibraryText.Detail(Material(MaterialKind.Slides, 1)));
        Assert.Equal("Photo", LibraryText.Detail(Material(MaterialKind.Image, 1, 1)));
        Assert.Equal("Document", LibraryText.Detail(Material(MaterialKind.Document, 1)));
        Assert.Equal("PDF, 24 pages. Some hidden text was left out.", LibraryText.Detail(Material(MaterialKind.Pdf, 24) with { LeftOutHiddenText = true }));
    }

    [Theory]
    [InlineData(12, null, "This uses 12 pictures of today's limit.")]
    [InlineData(1, 40, "This uses 1 picture of today's limit. 40 are left.")]
    [InlineData(12, 0, "Today's pictures are used up. Try again tomorrow.")]
    [InlineData(12, 1, "Only 1 picture is left today, so Thambi reads that many pages and you can go on tomorrow.")]
    public void PicturesUsed_IsSaidBeforeAnythingIsSent(int pages, int? left, string expected) => Assert.Equal(expected, LibraryText.PicturesUsed(pages, left));
}
