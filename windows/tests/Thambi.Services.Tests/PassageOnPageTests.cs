using Thambi.Services.Library;

namespace Thambi.Services.Tests;

public class PassageOnPageTests
{
    private const string Text = "A process is a program being run by the operating system.";

    [Fact]
    public void TheMark_StandsWhereTheWordsAre()
    {
        using var folder = new TempFolder();
        var file = folder.File("Unit 1.pdf");
        PdfFiles.Write(file, "Something else entirely.", Text); // written 40 from the left and 700 of 842 from the bottom, 12 high
        var box = Assert.Single(PassageOnPage.Boxes(file, 2, Text, 595, 842));
        Assert.InRange(box.Left, 0.06, 0.08);
        Assert.InRange(box.Top, 0.14, 0.17);
        Assert.InRange(box.Bottom, 0.165, 0.18);
        Assert.InRange(box.Right, 0.4, 0.7);
        // The same page drawn twice as large.
        Assert.Equal(box, Assert.Single(PassageOnPage.Boxes(file, 2, Text, 1190, 1684)));
    }

    [Fact]
    public void WhenInDoubt_NothingIsMarked()
    {
        using var folder = new TempFolder();
        var file = folder.File("Unit 1.pdf");
        PdfFiles.Write(file, Text);
        Assert.Empty(PassageOnPage.Boxes(file, 1, "Deadlocks need four conditions to hold at the same time.", 595, 842));
        Assert.Empty(PassageOnPage.Boxes(file, 1, Text, 842, 595)); // Windows shows it turned
        Assert.Empty(PassageOnPage.Boxes(file, 2, Text, 595, 842));
        Assert.Empty(PassageOnPage.Boxes(file, 1, " ", 595, 842));
        Assert.Empty(PassageOnPage.Boxes(folder.File("gone.pdf"), 1, Text, 595, 842));
    }
}
