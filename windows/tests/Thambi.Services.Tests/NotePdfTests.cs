using System.Text;
using SkiaSharp;
using Thambi.Services.Rendering;
using UglyToad.PdfPig;

namespace Thambi.Services.Tests;

/// <summary>
/// "A note as a PDF" in Tests/study/main.swift, with the same notes. The rules without drawing are in
/// NotePdfRulesTests.cs. Set THAMBI_RENDER_DIR to a folder to save the PDF for a look by eye.
/// </summary>
public class NotePdfTests
{
    private const string Note = """
        # Photosynthesis
        Plants make food with **light**, *water* and `CO2`, see [the page](https://example.com/leaf). The rate is $v = k_1$.
        ## Steps
        1. Light reactions
        - in the grana
        2. Calvin cycle
        > Learn both.

        | Stage | Where it happens |
        |---|---|
        | Light | Thylakoid |
        | Calvin | Stroma |

        ```python
        def leaf():
            return "sugar"
        ```
        $$E = mc$$
        ---
        ஒளிச்சேர்க்கை தாவரங்களில் நடக்கிறது. प्रकाश संश्लेषण पौधों में होता है। یہ روشنی ہے
        """;

    [Fact]
    public void AShortNoteIsOnePageThatCanBeSearched()
    {
        var pdf = NotePdf.Make(Note, "Photosynthesis");
        if (Environment.GetEnvironmentVariable("THAMBI_RENDER_DIR") is { Length: > 0 } folder) File.WriteAllBytes(Path.Combine(folder, "note.pdf"), pdf);
        using var document = PdfDocument.Open(pdf);
        Assert.Equal(1, document.NumberOfPages);
        Assert.Equal("Photosynthesis", document.Information.Title);
        var page = document.GetPage(1);
        Assert.Equal((595, 842), ((int)Math.Round(page.Width), (int)Math.Round(page.Height)));
        var text = page.Text;
        foreach (var words in new[] { "Photosynthesis", "Plants make food with light, water and CO2", "Light reactions", "2.", "in the grana", "Calvin cycle", "Learn both.", "Stage",
                     "Where it happens", "Thylakoid", "def leaf():", "return \"sugar\"", "E = mc" })
            Assert.Contains(words, text);
        foreach (var sign in new[] { "**", "|", "```", "$", "# " }) Assert.DoesNotContain(sign, text);
        Assert.Contains("https://example.com/leaf", Encoding.Latin1.GetString(pdf));
    }

    [Fact]
    public void NothingIsLostAtTheEndOfAPage()
    {
        var note = new StringBuilder("# Long\n\n");
        for (var i = 1; i <= 400; i++) note.Append($"Sentence number {i} of a long note that goes on over several pages.\n\n");
        note.Append("| a | b |\n|---|---|\n");
        for (var i = 1; i <= 120; i++) note.Append($"| row {i} | {string.Concat(Enumerable.Repeat("word ", 30))} |\n");
        using var document = PdfDocument.Open(NotePdf.Make(note.ToString(), "Long"));
        Assert.True(document.NumberOfPages > 10);
        var whole = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            // The number stands at the end of each page.
            Assert.EndsWith($"{page.Number}", page.Text.TrimEnd(), StringComparison.Ordinal);
            whole.Append(page.Text).Append('\n');
        }
        var text = whole.ToString();
        for (var i = 1; i <= 400; i++) Assert.Contains($"Sentence number {i} of", text);
        for (var i = 1; i <= 120; i++) Assert.Contains($"row {i}", text);
    }

    public static TheoryData<string> OddNotes => new()
    {
        "",
        "|" + string.Concat(Enumerable.Repeat("a|", 40)),
        "# " + string.Concat(Enumerable.Repeat("Donaudampfschiff", 60)),
        "| a |\n|---|\n| " + string.Concat(Enumerable.Repeat("many words ", 2_000)) + " |",
        "```\n" + new string('x', 3_000),
    };

    [Theory]
    [MemberData(nameof(OddNotes))]
    public void AnOddNoteIsStillAPdf(string note)
    {
        using var document = PdfDocument.Open(NotePdf.Make(note, ""));
        Assert.True(document.NumberOfPages >= 1);
    }

    /// <summary>Notes down what it is asked, and joins every word but one into a single sign.</summary>
    private sealed class OneSign : IWordShaper
    {
        public List<(string Word, bool IsRightToLeft)> Asked { get; } = [];

        public ShapedWord? Shape(string word, SKTypeface face, bool isRightToLeft)
        {
            Asked.Add((word, isRightToLeft));
            return word == "கல்" ? null : new ShapedWord([face.GetGlyph('A')], [new SKPoint(0, 0)], [0], 0.6f);
        }
    }

    [Fact]
    public void WordsWithJoinedLettersGoToWindowsWhole()
    {
        var shaper = new OneSign();
        using var document = PdfDocument.Open(NotePdf.Make("Light ஒளி, கல் **روشنی** हिंदी.", "", shaper));
        Assert.Equal(1, document.NumberOfPages);
        (string, bool)[] whole = [("ஒளி", false), ("கல்", false), ("روشنی", true), ("हिंदी", false)];
        Assert.Equal(whole, shaper.Asked);
        Assert.Contains("Light", document.GetPage(1).Text);
    }
}
