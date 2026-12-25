using Thambi.Core.Notes;

namespace Thambi.Core.Tests;

/// <summary>Heading, list and bold in the note editor, with the inputs of mobile/test/note_edit_test.dart. "[...]" stands for the selection.</summary>
public class NoteEditingTests
{
    /// <summary>Presses a button on a text with the selection written into it, and writes the result the same way.</summary>
    private static string Press(Func<string, int, int, EditedNote> button, string marked)
    {
        var (start, end) = (marked.IndexOf('['), marked.IndexOf(']') - 1);
        var done = button(marked.Replace("[", "").Replace("]", ""), start, end);
        return done.Text.Insert(done.End, "]").Insert(done.Start, "[");
    }

    [Theory]
    [InlineData("[]", "## []")]
    [InlineData("Mot[]ion", "## Mot[]ion")]
    [InlineData("## Mot[]ion", "Mot[]ion")]
    [InlineData("# Mot[]ion", "Mot[]ion")]
    [InlineData("- []Motion", "## []Motion")]
    [InlineData("[one\ntwo]\nthree", "## [one\n## two]\nthree")]
    [InlineData("[## one\ntwo]", "[## one\n## two]")]
    [InlineData("[one\n\ntwo]", "## [one\n\n## two]")]
    [InlineData("one\n[]", "one\n## []")]
    public void Heading(string before, string after) => Assert.Equal(after, Press(NoteEditing.ToggleHeading, before));

    [Theory]
    [InlineData("one\nt[]wo", "one\n- t[]wo")]
    [InlineData("  - o[]ne", "o[]ne")]
    [InlineData("## o[]ne", "- o[]ne")]
    [InlineData("[1. one\n2. two]", "[- one\n- two]")]
    [InlineData("-[] one", "[]one")]
    public void List(string before, string after) => Assert.Equal(after, Press(NoteEditing.ToggleList, before));

    [Theory]
    [InlineData("a [word] here", "a **[word]** here")]
    [InlineData("a **[word]** here", "a [word] here")]
    [InlineData("a [**word**] here", "a [word] here")]
    [InlineData("a[ word ]b", "a **[word]** b")]
    [InlineData("a[]b", "a**[]**b")]
    [InlineData("a**[]**b", "a[]b")]
    [InlineData("[- one\n- two\n\nx]", "[- **one**\n- **two**\n\n**x**]")]
    [InlineData("[x **a** and b]", "**[x a and b]**")]
    [InlineData("[- one]", "[- **one**]")]
    public void Bold(string before, string after) => Assert.Equal(after, Press(NoteEditing.ToggleBold, before));

    [Fact]
    public void WithoutACursor_TheEndCounts_AndAWrongPlaceNeverCrashes()
    {
        Assert.Equal(new EditedNote("one\n## two", 10, 10), NoteEditing.ToggleHeading("one\ntwo", -1, -1));
        Assert.Equal("a**b**", NoteEditing.ToggleBold("ab", 90, 1).Text);
    }

    [Fact]
    public void ATable_StandsOnItsOwn()
    {
        var made = NoteEditing.InsertTable("one\ntwo", 1, 1);
        Assert.StartsWith("one\n\n| Term | Meaning |\n| --- | --- |\n", made.Text);
        Assert.EndsWith("\n\ntwo", made.Text);
        Assert.Equal("Term", made.Text[made.Start..made.End]);
        Assert.Contains(NotesMarkdown.Lines(made.Text), line => line.Kind == NoteLineKind.Table);
        Assert.StartsWith("| Term", NoteEditing.InsertTable("", 0, 0).Text);
    }
}
