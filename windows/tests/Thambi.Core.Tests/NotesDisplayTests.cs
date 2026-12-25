using System.Text.Json;
using Thambi.Core.Notes;

namespace Thambi.Core.Tests;

// Ports of the note checks in Tests/core/main.swift and Tests/study/main.swift: the same inputs, and
// the values the Mac gives.

public class NotesMarkdownTests
{
    /// <summary>"bold[b ]| then plain|", so that a failure shows what differs.</summary>
    private static string Shown(IEnumerable<(string Text, string Style, string? Link)> runs) =>
        string.Concat(runs.Select(run => run.Text + (run.Style.Length > 0 || run.Link is not null ? $"[{run.Style} {run.Link}]" : "") + "|"));

    private static string Shown(IReadOnlyList<NoteRun> runs) => Shown(runs.Select(run =>
        (run.Text, (run.IsBold ? "b" : "") + (run.IsItalic ? "i" : "") + (run.IsCode ? "c" : "") + (run.IsStruck ? "s" : ""), run.Link)));

    [Fact]
    public void MarksInALine_LookAsOnTheMac()
    {
        // What Apple's own Markdown reader makes of each line.
        if (MacSource.Read(Path.Combine("..", "Tests", "fixtures", "notes", "inline.json")) is not { } json) return;
        using var examples = JsonDocument.Parse(json);
        Assert.True(examples.RootElement.GetArrayLength() >= 160);
        foreach (var example in examples.RootElement.EnumerateArray())
        {
            var line = example.GetProperty("line").GetString()!;
            var expected = Shown(example.GetProperty("runs").EnumerateArray().Select(run => (
                run.GetProperty("text").GetString()!,
                run.TryGetProperty("style", out var style) ? style.GetString()! : "",
                run.TryGetProperty("link", out var link) ? link.GetString() : null)));
            Assert.Equal($"{line} => {expected}", $"{line} => {Shown(NotesMarkdown.Lines(line)[0].Runs)}");
        }
    }

    [Fact]
    public void Marks_AreReadWithoutTheRepositoryToo()
    {
        Assert.Equal([new NoteRun("Paging", IsBold: true), new NoteRun(" splits "), new NoteRun("memory", IsItalic: true)], NotesMarkdown.Lines("**Paging** splits *memory*")[0].Runs);
        Assert.Equal([new NoteRun("2 * 3 * 4 and snake_case_name")], NotesMarkdown.Lines("2 * 3 * 4 and snake_case_name")[0].Runs);
        Assert.Equal([new NoteRun("unclosed bold")], NotesMarkdown.Lines("**unclosed bold")[0].Runs);
        Assert.Equal([new NoteRun("5~10 ms or 20~30 ms")], NotesMarkdown.Lines("5~10 ms or 20~30 ms")[0].Runs);
        Assert.Empty(NotesMarkdown.Lines("**")[0].Runs);
    }

    [Fact]
    public void OnlyWebLinks_CanBeClicked()
    {
        var runs = NotesMarkdown.Lines("See [the slides](file:///Applications/Calculator.app), [share](smb://evil/x) and [docs](https://developer.apple.com).")[0].Runs;
        Assert.Equal("https://developer.apple.com", Assert.Single(runs, run => run.Link is not null).Link);
        Assert.Equal("See the slides, share and docs.", NotesMarkdown.PlainText(runs));
        Assert.True(NotesMarkdown.IsSafeLink("mailto:a@b.c"));
        Assert.True(NotesMarkdown.IsSafeLink("HTTPS://example.com"));
        foreach (var link in new[] { "ms-settings:privacy", "https:relative", "https:///x", "https:\\\\x", "file:///c:/x", @"\\server\share", "c:\\x", "javascript:alert(1)", "/relative", "", " " })
            Assert.False(NotesMarkdown.IsSafeLink(link), link);
    }

    [Fact]
    public void Lines_HaveTheirKindAndLevel()
    {
        var lines = NotesMarkdown.Lines("\n# Paging\r\n\n\n- one\n  - two\n\t\t\t\t\t- deep\n12) twelve\n***\nplain | text\n\n");
        Assert.Equal([NoteLineKind.Heading, NoteLineKind.Spacer, NoteLineKind.Bullet, NoteLineKind.Bullet, NoteLineKind.Bullet, NoteLineKind.Numbered, NoteLineKind.Paragraph],
            lines.Select(line => line.Kind));
        Assert.Equal([0, 0, 0, 1, 3, 0, 0], lines.Select(line => line.Level));
        Assert.Equal("12", lines[5].Number);
        Assert.Equal("Paging", lines[0].PlainText);
        Assert.Equal("plain | text", lines[6].PlainText);
        Assert.Empty(NotesMarkdown.Lines(""));
        Assert.Empty(NotesMarkdown.Lines(" \n\n---\n"));
    }

    [Fact]
    public void Tables_AreRead()
    {
        var table = NotesMarkdown.Lines("| a | b |\n|---|---|\n| 1 | 2 |")[0];
        Assert.Equal(NoteLineKind.Table, table.Kind);
        Assert.True(table.HasHeader);
        Assert.Equal(2, table.TableRows.Count);
        Assert.Equal("2", NotesMarkdown.PlainText(table.TableRows[1][1]));

        // Six columns, short rows filled up, empty ones gone.
        var wide = NotesMarkdown.Lines("|a|b|c|d|e|f|g|\n|:-:|---|---|---|---|---|---|\n| 1 |\n|||\nend");
        Assert.Equal(2, wide.Count);
        Assert.Equal([6, 6], wide[0].TableRows.Select(row => row.Count));
        Assert.True(wide[0].HasHeader);
        Assert.False(NotesMarkdown.Lines("| only |\n|---|")[0].HasHeader);
        Assert.Empty(NotesMarkdown.Lines("|---|"));
    }

    [Fact]
    public void PlainText_HasNoMarkdown()
    {
        Assert.Contains("• bold item", NotesMarkdown.PlainText("- **bold** item"));
        Assert.Equal("TERMS\na\tb\n1\t2\n  1. x", NotesMarkdown.PlainText("## Terms\n| a | **b** |\n|---|---|\n| 1 | 2 |\n  1. x"));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("**a ")]
    [InlineData("[")]
    [InlineData("](")]
    [InlineData("![[")]
    [InlineData("`")]
    [InlineData("<a b=")]
    [InlineData("&#")]
    [InlineData("_a*")]
    [InlineData("[a](<")]
    public void OddText_IsReadInTime(string part)
    {
        // As long as a line can be before it is left alone, and longer than that.
        var text = string.Concat(Enumerable.Repeat(part, 10_000 / part.Length));
        Assert.NotEmpty(NotesMarkdown.Lines("x " + text[..^2]));
        Assert.Single(NotesMarkdown.Lines("x " + text + text)[0].Runs);
        Assert.NotEmpty(NoteBlocks.Blocks("x " + text[..^2]));
    }
}

public class NoteBlocksTests
{
    private const string Note = "# Title\n\nFirst **bold** line\ncarries on.\n\n- one\n- two `code`\n1. first\n\n> quoted\n\n```py\nprint(1)\n```\n$$\nx^2\n$$\n\n| a | b |\n|---|---|\n| 1 |\n\n---";

    [Fact]
    public void Blocks_AreRead()
    {
        var blocks = NoteBlocks.Blocks(Note);
        Assert.Equal(10, blocks.Count);
        Assert.Equal(1, Assert.IsType<NoteBlock.Heading>(blocks[0]).Level);
        Assert.Equal([new NoteRun("First "), new NoteRun("bold", IsBold: true), new NoteRun(" line carries on.")], Assert.IsType<NoteBlock.Paragraph>(blocks[1]).Runs);
        Assert.Equal([new NoteRun("two "), new NoteRun("code", IsCode: true)], Assert.IsType<NoteBlock.Bullet>(blocks[3]).Runs);
        Assert.IsType<NoteBlock.Numbered>(blocks[4]);
        Assert.Equal([new NoteRun("quoted")], Assert.IsType<NoteBlock.Quote>(blocks[5]).Runs);
        Assert.Equal(new NoteBlock.Code("print(1)", "py"), blocks[6]);
        Assert.Equal(new NoteBlock.Formula("x^2"), blocks[7]);
        var table = Assert.IsType<NoteBlock.Table>(blocks[8]);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(["a", "b"], table.Rows[0]);
        Assert.Equal(["1", ""], table.Rows[1]);
        Assert.Equal(new NoteBlock.Divider(), blocks[9]);
    }

    [Fact]
    public void UnclosedBlocks_End()
    {
        Assert.Single(NoteBlocks.Blocks("```\nnever closed"));
        Assert.Single(NoteBlocks.Blocks("$$ x"));
        Assert.Empty(NoteBlocks.Blocks(""));
        var formula = NoteBlocks.Blocks("$$a\nb$$ rest\nword");
        Assert.Equal(new NoteBlock.Formula("a\nb"), formula[0]);
        Assert.Equal([new NoteRun("word")], Assert.IsType<NoteBlock.Paragraph>(formula[1]).Runs);
        var table = Assert.IsType<NoteBlock.Table>(NoteBlocks.Blocks("| a |\n|---|\n| b | c |\nx")[0]);
        Assert.Equal(["a", ""], table.Rows[0]);
        Assert.Equal(["b", "c"], table.Rows[1]);
    }

    [Fact]
    public void Runs_LeaveOrdinaryTextAlone()
    {
        Assert.Equal([new NoteRun("2 * 3 * 4 and snake_case_name")], NoteBlocks.Runs("2 * 3 * 4 and snake_case_name"));
        Assert.Equal("https://a.com/x", Assert.Single(NoteBlocks.Runs("see [this](https://a.com/x) and [bad](javascript:x)"), run => run.Link is not null).Link);
        Assert.Equal([new NoteRun("பக்கம்", IsBold: true), new NoteRun(" "), new NoteRun("சொல்", IsItalic: true), new NoteRun(" வரிசை_எண்_பட்டியல்")],
            NoteBlocks.Runs("**பக்கம்** _சொல்_ வரிசை_எண்_பட்டியல்"));
        Assert.Empty(NoteBlocks.Runs(""));
    }

    [Fact]
    public void Html_IsEscaped()
    {
        var html = NoteBlocks.Html(NoteBlocks.Blocks("a <script> & **b**\n\n- x\n- y\n\np"));
        Assert.Contains("a &lt;script&gt; &amp; <b>b</b>", html);
        Assert.Contains("<ul><li>x</li><li>y</li></ul><p>p</p>", html);
        Assert.Equal("<meta charset=\"utf-8\"><h4>h</h4><ol><li>x</li></ol><blockquote>q</blockquote><table><tr><th>a</th></tr><tr><td><i>b</i></td></tr></table><p><a href=\"https://x.y/?a=1&amp;b=2\">l</a></p>",
            NoteBlocks.Html(NoteBlocks.Blocks("###### h\n1. x\n> q\n|a|\n|*b*|\n[l](https://x.y/?a=1&b=2)")));
        Assert.Equal("<meta charset=\"utf-8\"><pre><code>1 &lt; 2</code></pre><p><code>a&lt;b</code></p><hr>", NoteBlocks.Html(NoteBlocks.Blocks("```\n1 < 2\n```\n$$a<b$$\n---")));
    }
}

public class NoteFileRulesTests
{
    [Theory]
    [InlineData("Paging and segmentation", "Paging and segmentation")]
    [InlineData("Unit 2: CPU/IO? 50%", "Unit 2- CPU-IO- 50-")]
    [InlineData("a|b*c<d>\"e\"\\f", "a-b-c-d--e--f")]
    [InlineData("  spaced  ", "spaced")]
    [InlineData("two\nlines", "two-lines")]
    [InlineData("", "Note")]
    [InlineData("   ", "Note")]
    [InlineData(".hidden", "Note")]
    [InlineData("../../evil:name", "Note")]
    [InlineData("con", "Note con")]
    [InlineData("Aux.first", "Note Aux.first")]
    [InlineData("Console", "Console")]
    [InlineData("Dr. Rao", "Dr. Rao")]
    [InlineData("சுருக்கம்", "சுருக்கம்")]
    public void Titles_BecomeFileNames(string title, string expected) => Assert.Equal(expected, NoteFileRules.FileName(title));

    [Fact]
    public void LongTitles_AreCutBetweenCharacters()
    {
        Assert.Equal(string.Concat(Enumerable.Repeat("மி", 60)), NoteFileRules.FileName(string.Concat(Enumerable.Repeat("மி", 100))));
        Assert.Equal(new string('a', 59), NoteFileRules.FileName(new string('a', 59) + " bcd")); // no space at the end
        // One character on the screen, eleven in the file system.
        var family = NoteFileRules.FileName(string.Concat(Enumerable.Repeat("👨‍👩‍👧‍👦", 60)));
        Assert.Equal(198, family.Length);
    }

    [Theory]
    [InlineData("# Deadlock\n\nCircular wait", "Deadlock", "Circular wait")]
    [InlineData("### **Paging** in short\r\n- one\r\n- two\r\n", "Paging in short", "- one\n- two")]
    [InlineData("Paging splits memory.\nMore.", "Paging splits memory.", "Paging splits memory.\nMore.")]
    [InlineData("# Only a heading", "Only a heading", "")]
    [InlineData("  ", "Notes from Thambi", "")]
    public void NotesThambiWrote_GetTheirHeadingAsTitle(string markdown, string title, string text) =>
        Assert.Equal((title, text), NoteFileRules.FromWritten(markdown));

    [Fact]
    public void Document_IsReadBack()
    {
        Assert.Equal("# Paging\n\nFrames\nand pages", NoteFileRules.Document("Paging", "Frames\rand pages"));
        Assert.Equal("Frames\nand pages", NoteFileRules.Body("# Paging\r\n\r\nFrames\r\nand pages\r\n"));
        Assert.Equal("Frames", NoteFileRules.Body("Frames"));
        Assert.Equal("## Frames\ntext", NoteFileRules.Body("## Frames\ntext"));
        Assert.Equal("", NoteFileRules.Body("# Only a title"));
        Assert.Equal("", NoteFileRules.Body(NoteFileRules.Document("Empty", "")));
        Assert.Equal("# two lines\n\n", NoteFileRules.Document("two\r\nlines", ""));
    }

    [Fact]
    public void FirstWords_AreShortAndPlain()
    {
        Assert.Equal("Frames bold one a b", NoteFileRules.FirstWords("# Paging\n\n## Frames\n**bold**\n\n- one\n\n| a | b |\n"));
        Assert.Equal(80, NoteFileRules.FirstWords(new string('x', 5_000)).Length);
        Assert.Equal("", NoteFileRules.FirstWords("# Paging\n\n"));
        Assert.True(NoteFileRules.IsWorthSaving("", isNew: false));
        Assert.False(NoteFileRules.IsWorthSaving(" \r\n", isNew: true));
        Assert.True(NoteFileRules.IsWorthSaving("x", isNew: true));
    }
}
