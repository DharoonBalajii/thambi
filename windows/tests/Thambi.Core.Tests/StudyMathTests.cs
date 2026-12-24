using System.Text.Json.Nodes;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>The "Equations" part of Tests/study/main.swift, and the examples both platforms share.</summary>
public class StudyMathTests
{
    private static string Line(string latex) => StudyMath.Linear(StudyMath.Parse(latex));
    private static string Repeated(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    [Theory]
    [InlineData("E = mc^2", "E = mc²")]
    [InlineData(@"\frac{-b \pm \sqrt{b^2-4ac}}{2a}", "(−b ± √(b² − 4ac))/2a")]
    [InlineData("x_{i+1}^{2}", "xᵢ₊₁²")]
    [InlineData(@"\sum_{i=1}^{n} i", "∑ᵢ₌₁ⁿi")]
    [InlineData(@"\sin\theta \leq 1", "sin θ ≤ 1")]
    [InlineData(@"\begin{pmatrix} a & b \\ c & d \end{pmatrix}", "(a, b; c, d)")]
    [InlineData(@"\vec{F} = m\vec{a}", "F\u20D7 = ma\u20D7")]
    [InlineData(@"\left( \frac{1}{2} \right)^n", "(1/2)ⁿ")]
    [InlineData(@"90^\circ", "90°")]
    [InlineData(@"\unknownthing{x}", "unknownthingx")]
    [InlineData(@"A \rightarrow B", "A → B")]
    [InlineData(@"N_2 + 3H_2 \rightleftharpoons 2NH_3", "N₂ + 3H₂⇌2NH₃")]
    [InlineData(@"a \not= b", "a ≠ b")]
    [InlineData(@"x \not\in A", "x∉A")]
    [InlineData(@"\not p", "¬p")]
    public void AFormulaAsOneLine(string latex, string expected) => Assert.Equal(expected, Line(latex));

    [Fact]
    public void LimitsOfASumStack()
    {
        var expected = new MathNode.Script(
            new MathNode.Text("∑", MathStyle.Symbol),
            Sub: new MathNode.Row([new MathNode.Text("i", MathStyle.Variable), new MathNode.Text("=", MathStyle.Symbol), new MathNode.Text("1", MathStyle.Upright)]),
            Sup: new MathNode.Text("n", MathStyle.Variable),
            IsStacked: true);
        Assert.Equal<MathNode>(expected, StudyMath.Parse(@"\sum_{i=1}^n"));
        // The comparison looks inside rows: another letter is another formula.
        Assert.NotEqual<MathNode>(expected, StudyMath.Parse(@"\sum_{j=1}^n"));
    }

    [Fact]
    public void CasesAreATableWithOneBrace()
    {
        var row = Assert.IsType<MathNode.Row>(StudyMath.Parse(@"f(x) = \begin{cases} x & x > 0 \\ -x & x \le 0 \end{cases}"));
        var cases = Assert.IsType<MathNode.Matrix>(row.Nodes[^1]);
        Assert.Equal(2, cases.Rows.Count);
        Assert.Equal(2, cases.Rows[0].Count);
        Assert.Equal("{", cases.Left);
        Assert.Equal("", cases.Right);
    }

    [Fact]
    public void BrokenFormulasNeitherHangNorClose()
    {
        string[] broken =
        [
            @"\frac{1", "x^", @"\left(", @"\begin{matrix} a &", "}}}{{{", @"\", @"\right)", @"\end{x}", "_^_^", @"\sqrt[", "", " ", "\ud835",
            Repeated("{", 500), Repeated(@"\frac{", 300), Repeated(@"\left(", 2_000), Repeated(@"\begin{matrix}", 300), Repeated("x^", 2_000),
        ];
        foreach (var latex in broken) Assert.True(Line(latex).Length <= 40_000);
        // Commands inside commands stop at sixty.
        Assert.Equal("hatx" + Repeated("\u0302", 39), Line(Repeated(@"\hat ", 100) + "x"));
        // A root inside the index of a root is worked out once.
        Assert.True(Line(Repeated(@"\sqrt[", 100)).Length < 1_000);
    }

    [Fact]
    public void FormulasOnTheirOwnAreParts()
    {
        MathPiece[] expected = [new("So\n", false), new("a+b", true), new("\nand ", false), new("c", true), new(" end", false)];
        Assert.Equal(expected, StudyMath.Pieces("So\n$$a+b$$\nand \\[c\\] end"));
        Assert.Equal([new MathPiece("no formula here", false)], StudyMath.Pieces("no formula here"));
        Assert.Equal("a \n1/2\n b", StudyMath.Readable(@"a $$\frac{1}{2}$$ b"));
    }

    [Theory]
    [InlineData(@"The value $x^2$ and \(y_1\).", "The value x² and y₁.")]
    [InlineData("It costs $5 to $10 a month, or $20.", "It costs $5 to $10 a month, or $20.")]
    [InlineData("Run `echo $HOME and $PATH` now", "Run `echo $HOME and $PATH` now")]
    [InlineData("time is $O(n)$ and $n$", "time is O(n) and n")]
    public void FormulasInALine(string text, string expected) => Assert.Equal(expected, StudyMath.WithInlineFormulas(text));

    [Fact]
    public void TheSharedExamplesReadTheSame()
    {
        if (MacSource.Read(Path.Combine("..", "Tests", "fixtures", "study", "formulas.json")) is not { } json) return;
        var examples = JsonNode.Parse(json)!;
        var formulas = examples["formulas"]!.AsArray();
        var inline = examples["inline"]!.AsArray();
        var answers = examples["answers"]!.AsArray();
        Assert.True(formulas.Count >= 90 && inline.Count >= 20 && answers.Count >= 9);

        // All that differ at once, so one run on the PC shows every one of them.
        var different = new List<string>();
        void Compare(string what, string expected, string actual)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal)) different.Add($"{what}: expected \"{expected}\", got \"{actual}\"");
        }
        foreach (var example in formulas) Compare(Text(example, "latex"), Text(example, "linear"), Line(Text(example, "latex")));
        foreach (var example in inline) Compare(Text(example, "text"), Text(example, "shown"), StudyMath.WithInlineFormulas(Text(example, "text")));
        foreach (var example in answers)
        {
            var text = Text(example, "text");
            Compare(text, Text(example, "readable"), StudyMath.Readable(text));
            var expected = example!["pieces"]!.AsArray().Select(piece => piece!["formula"] is { } formula ? $"formula {formula.GetValue<string>()}" : $"text {Text(piece, "text")}");
            var actual = StudyMath.Pieces(text).Select(piece => (piece.IsFormula ? "formula " : "text ") + piece.Text);
            Compare(text, string.Join(" | ", expected), string.Join(" | ", actual));
        }
        Assert.True(different.Count == 0, string.Join("\n", different));
    }

    private static string Text(JsonNode? example, string name) => example![name]!.GetValue<string>();
}

/// <summary>Counting and cutting as Swift does it.</summary>
public class SwiftTextTests
{
    [Fact]
    public void ACharacterIsWhatAReaderSees()
    {
        Assert.Equal(["க", "கி", "é", "👩‍🎓"], SwiftText.Characters("ககிe\u0301👩‍🎓").Select(c => c.Normalize()));
        Assert.Equal(4, SwiftText.Count("ககிe\u0301👩‍🎓"));
        Assert.Equal("ககி", SwiftText.Prefix("ககிகு", 2));
        Assert.Equal("ab", SwiftText.Prefix("ab", 2));
        Assert.Equal("", SwiftText.Prefix("ab", 0));
        Assert.Equal(["a", "b"], SwiftText.Characters("abc", 2));
    }

    [Fact]
    public void SpacesAtTheEndsGoAndLineBreaksStay()
    {
        Assert.Equal("a b\n", SwiftText.TrimSpaces(" \ta b\n"));
        Assert.Equal("", SwiftText.TrimSpaces("  "));
    }

    [Fact]
    public void KindsOfCharacters()
    {
        Assert.True(SwiftText.IsLetter("கி") && SwiftText.IsLetter("x") && !SwiftText.IsLetter("1") && !SwiftText.IsLetter("\\"));
        Assert.True(SwiftText.IsNumber("7") && !SwiftText.IsNumber("x"));
        // Half of an emoji from a damaged file is nothing, and does not throw.
        Assert.False(SwiftText.IsLetter("\ud835") || SwiftText.IsNumber("\ud835") || SwiftText.IsWhiteSpace("\ud835"));
    }
}
