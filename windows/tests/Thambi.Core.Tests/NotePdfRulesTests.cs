using Thambi.Core.Notes;

namespace Thambi.Core.Tests;

/// <summary>The rules of "A note as a PDF" in Tests/study/main.swift, and the order of a line, which Core Text does by itself on the Mac.</summary>
public class NotePdfRulesTests
{
    [Fact]
    public void FormulasAreReadableAndCodeIsLeftAlone() =>
        Assert.Equal("so x² is\n```\necho $a_1$ $b\n```\ny₁", NotePdfRules.WithReadableFormulas("so $x^2$ is\n```\necho $a_1$ $b\n```\n$y_1$"));

    [Theory]
    [InlineData(new float[] { 50, 60 }, 480f, new float[] { 50, 60 })]
    [InlineData(new float[] { 500, 60 }, 480f, new float[] { 420, 60 })]
    [InlineData(new float[] { 500, 600 }, 480f, new float[] { 240, 240 })]
    [InlineData(new float[] { 100, 900, 200 }, 600f, new float[] { 100, 300, 200 })]
    [InlineData(new float[0], 480f, new float[0])]
    public void ColumnsShareThePaper(float[] needed, float available, float[] widths) => Assert.Equal(widths, NotePdfRules.ColumnWidths(needed, available));

    [Theory]
    [InlineData("سلام world", true)]
    [InlineData("1. سلام", true)]
    [InlineData("world سلام", false)]
    [InlineData("12", false)]
    [InlineData("ஒளி", false)]
    public void WhereALineStarts(string text, bool isRight) => Assert.Equal(isRight, NotePdfRules.ReadsFromTheRight(text));

    /// <summary>L and R are words, a dash is a space or a sign.</summary>
    [Theory]
    [InlineData("L-L", false, "012")]
    [InlineData("R-R", true, "210")]
    [InlineData("L-R-R-L", false, "0143256")]
    [InlineData("R-L-L-R", true, "6523410")]
    [InlineData("R-", true, "10")]
    [InlineData("R-", false, "01")]
    [InlineData("-L", true, "10")]
    [InlineData("L--L", true, "0123")]
    [InlineData("", true, "")]
    public void TheOrderOfALine(string line, bool startsRight, string order)
    {
        var parts = line.Select(letter => letter switch { 'L' => TextSide.Left, 'R' => TextSide.Right, _ => TextSide.Either }).ToList();
        Assert.Equal(order, string.Concat(NotePdfRules.VisualOrder(parts, startsRight)));
    }
}
