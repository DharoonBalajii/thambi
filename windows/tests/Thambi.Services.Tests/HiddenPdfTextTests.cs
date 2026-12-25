using System.Globalization;
using System.Text;
using Thambi.Core.Library;
using Thambi.Services.Library;

namespace Thambi.Services.Tests;

/// <summary>What is read from small PDFs written by hand (Tests/hidden/main.swift has the same pages).</summary>
public class HiddenPdfTextTests
{
    private const string Words = "A process is a program that is being run by the operating system";
    private const string Pictures = "q 612 0 0 792 0 0 cm /Light Do Q\nq 612 0 0 300 0 0 cm /Dark Do Q\n";
    private static readonly string Body = Line(Words, 740);

    private static string Line(string text, int y, double size = 12, string before = "") =>
        string.Create(CultureInfo.InvariantCulture, $"BT {before} /F1 {size} Tf 72 {y} Td ({text}) Tj ET\n");

    private static string Stream(string about, string content) => $"<< {about} /Length {content.Length} >>\nstream\n{content}\nendstream";

    private static string Picture(string color) =>
        Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode", color + ">");

    /// <summary>A PDF of one page. F1 is Helvetica, Light and Dark are pictures of one dot.</summary>
    private static void Write(string path, string steps, string crop = "0 0 612 792", int turned = 0)
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /CropBox [{crop}] /Rotate {turned} /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> /XObject << /Light 6 0 R /Dark 7 0 R >> >> >>",
            Stream("", steps),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            Picture("FFFFFF"),
            Picture("000000"),
        ];
        var file = new StringBuilder("%PDF-1.4\n");
        var places = new List<int>();
        foreach (var one in objects)
        {
            places.Add(file.Length);
            file.Append(CultureInfo.InvariantCulture, $"{places.Count} 0 obj\n{one}\nendobj\n");
        }
        var table = file.Length;
        file.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var place in places) file.Append(CultureInfo.InvariantCulture, $"{place:0000000000} 00000 n \n");
        file.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        File.WriteAllText(path, file.ToString(), Encoding.ASCII);
    }

    /// <summary>The words of the page in one line: where the lines end is tested on its own.</summary>
    private static async Task<string> ReadAsync(string steps, bool leavesOut, string crop = "0 0 612 792", int turned = 0) =>
        (await ReadLinesAsync(steps, leavesOut, crop, turned)).Replace('\n', ' ');

    private static async Task<string> ReadLinesAsync(string steps, bool leavesOut, string crop = "0 0 612 792", int turned = 0)
    {
        using var folder = new TempFolder();
        Write(folder.File("page.pdf"), steps, crop, turned);
        var text = await new MaterialReader().ReadAsync(folder.File("page.pdf"), MaterialKind.Pdf, CancellationToken.None);
        Assert.Equal(leavesOut, text.LeftOutHiddenText);
        return Assert.Single(text.PageTexts);
    }

    [Fact]
    public async Task Lines_StayLines()
    {
        // A header or a page number is told by its line, and a small raised number belongs to the line it is in.
        Assert.Equal("Operating Systems\nPaging cuts memory up\nPage 8",
            await ReadLinesAsync(Line("Operating Systems", 760) + Line("Paging cuts memory up", 700) + Line("Page 8", 40), leavesOut: false));
        Assert.DoesNotContain("\n", await ReadLinesAsync(Body + "BT /F1 7 Tf 460 744 Td (2) Tj ET\n", leavesOut: false));
    }

    [Fact]
    public async Task WhatAStudentCanSee_Stays()
    {
        Assert.Equal(Words, await ReadAsync(Body, leavesOut: false));
        Assert.Equal("", await ReadAsync("", leavesOut: false));
        Assert.Equal(Words + " faint grey yellow", await ReadAsync(Body + Line("faint grey", 600, before: "0.9 g") + Line("yellow", 500, before: "1 1 0 rg"), leavesOut: false));
        Assert.Equal(Words + " made larger", await ReadAsync(Body + "BT /F1 1 Tf 12 0 0 12 72 500 Tm (made larger) Tj ET", leavesOut: false));
    }

    [Fact]
    public async Task TinyWordsAndWordsOutsideThePage_AreLeftOut()
    {
        Assert.Equal(Words, await ReadAsync(Body + Line("tiny words", 600, size: 1), leavesOut: true));
        Assert.Equal(Words, await ReadAsync(Body + "q 0.1 0 0 0.1 0 0 cm BT /F1 12 Tf 720 4000 Td (made smaller) Tj ET Q", leavesOut: true));
        Assert.Equal(Words, await ReadAsync(Body + Line("outside", 20), leavesOut: true, crop: "50 60 562 792"));
        Assert.Equal(Words + " inside", await ReadAsync(Body + Line("inside", 70), leavesOut: false, crop: "50 60 562 792"));
    }

    [Fact]
    public async Task WhiteOnWhitePaper_IsLeftOut()
    {
        Assert.Equal(Words + " more", await ReadAsync(Body + Line("white words", 600, before: "1 1 1 rg") + Line("more", 500, before: "0 g"), leavesOut: true));
        Assert.Equal(Words, await ReadAsync(Body + Line("too faint", 600, before: "0.97 g"), leavesOut: true));
        // Beside a dark shape is still on paper, and a white shape is as good as paper.
        Assert.Equal(Words, await ReadAsync(Body + "0 g 300 300 200 200 re f\n1 g 60 590 200 30 re f\n" + Line("white words", 600), leavesOut: true));
        Assert.DoesNotContain("HIDDEN", await ReadAsync(Body + "BT /F1 12 Tf 72 600 Td (visi) Tj 1 g (HIDDEN) Tj 0 g (ble) Tj ET", leavesOut: true, turned: 90));
    }

    [Theory]
    [InlineData("0 g 60 590 300 40 re f\n")]                       // on a dark box
    [InlineData("0 G 30 w 60 606 m 400 606 l S\n")]                 // on a line as thick as a box
    [InlineData("q 300 0 0 40 60 590 cm /Dark Do Q\n")]            // on a picture
    [InlineData("q 50 0 0 50 500 100 cm /Dark Do Q\n")]            // on a page with a picture somewhere
    public async Task WhiteWords_StayWhereThereMayBeSomethingDarkBehindThem(string behind) =>
        Assert.Equal(Words + " white words", await ReadAsync(Body + behind + Line("white words", 600, before: "1 g"), leavesOut: false));

    [Fact]
    public async Task MoreThanHalfOfThePage_Stays() =>
        Assert.Equal("all white black", await ReadAsync(Line("all white", 740, before: "1 g") + Line("black", 600, before: "0 g"), leavesOut: false));

    [Fact]
    public async Task TheWordsOfAScannedPage_AlwaysStay()
    {
        var layer = Line("The words of a scanned page are laid over it", 700, before: "3 Tr") + Line("dark corner", 100, before: "3 Tr") + Line("tiny", 50, size: 1, before: "3 Tr");
        Assert.Equal("The words of a scanned page are laid over it dark corner tiny", await ReadAsync(Pictures + layer, leavesOut: false));
        // A slide with a picture behind it is no scan.
        Assert.Equal("The words of a scanned page are laid over it dark corner", await ReadAsync(Pictures + layer.Replace("3 Tr", "0 Tr", StringComparison.Ordinal), leavesOut: true));
    }

    [Fact]
    public async Task TheLibrary_RemembersThatSomethingWasLeftOut()
    {
        using var folder = new TempFolder();
        Write(folder.File("Unit 1.pdf"), Body + Line("tiny words", 600, size: 1));
        Write(folder.File("Unit 2.pdf"), Body);
        StudyLibraryStore Open() => new(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);
        await Open().AddFilesAsync([folder.File("Unit 1.pdf"), folder.File("Unit 2.pdf")], "OS", null, CancellationToken.None);

        var materials = Open().Materials.OrderBy(material => material.Title, StringComparer.Ordinal).ToArray();
        Assert.Equal([true, false], materials.Select(material => material.LeftOutHiddenText).ToArray());
    }
}
