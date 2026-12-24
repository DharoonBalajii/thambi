using Thambi.Core.Notes;

namespace Thambi.Core.Tests;

public class AnswerPartsTests
{
    [Fact]
    public void TextCodeAndFormulasAreSetApart()
    {
        var parts = AnswerParts.Split("Newton's second law:\n\n$$F = ma$$\n\nIn code:\n```python\nforce = mass * a[0]\n\nprint(force)\n```\nDone.");
        Assert.Equal(new AnswerPart[]
        {
            new AnswerPart.Prose("Newton's second law:"),
            new AnswerPart.Formula("F = ma"),
            new AnswerPart.Prose("In code:"),
            new AnswerPart.Code("force = mass * a[0]\n\nprint(force)"),
            new AnswerPart.Prose("Done."),
        }, parts);
    }

    [Fact]
    public void ListsKeepTheirIndentation() =>
        Assert.Equal(new AnswerPart[] { new AnswerPart.Prose("- one\n  - inside\n- two"), new AnswerPart.Prose("After.") },
            AnswerParts.Split("- one\n  - inside\n- two\n\n\nAfter.\n"));

    [Fact]
    public void CodeWithoutAnEndIsCodeAlready() =>
        Assert.Equal(new AnswerPart[] { new AnswerPart.Prose("Try:"), new AnswerPart.Code("x = 1") }, AnswerParts.Split("Try:\n```\nx = 1"));

    [Theory]
    [InlineData("")]
    [InlineData("  \n\n ")]
    [InlineData("```\n```")]
    public void NothingToShowGivesNothing(string markdown) => Assert.Empty(AnswerParts.Split(markdown));

    [Fact]
    public void DollarsInsideCodeAreNoFormula() =>
        Assert.Equal(new AnswerPart[] { new AnswerPart.Code("echo $$HOME$$") }, AnswerParts.Split("```sh\necho $$HOME$$\n```"));

    [Fact]
    public void WhileAnAnswerGrowsOnlyItsEndChanges()
    {
        var before = AnswerParts.Split("First.\n\nSecond.\n\nThi");
        var now = AnswerParts.Split("First.\n\nSecond.\n\nThird.\n\nFourth.");
        Assert.Equal(2, AnswerParts.SameAtStart(before, now));
        Assert.Equal(3, AnswerParts.SameAtStart(before, before));
        Assert.Equal(0, AnswerParts.SameAtStart([], now));
        Assert.Equal(0, AnswerParts.SameAtStart(before, AnswerParts.Split("Other.\n\nSecond.")));
    }

    [Fact]
    public void WindowsLineEndsAreTheSame() =>
        Assert.Equal(AnswerParts.Split("a\n\n```\nb\n```"), AnswerParts.Split("a\r\n\r\n```\r\nb\r\n```"));
}
