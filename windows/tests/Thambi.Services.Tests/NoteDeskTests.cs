using Thambi.Core.Library;
using Thambi.Services.Library;

namespace Thambi.Services.Tests;

public class NoteDeskTests
{
    private static NoteDesk Desk(StudyFiles files, StudyLibraryStore? library = null, Action<string>? delete = null) =>
        new(new NotesStore(library ?? files.Library, delete: delete));

    private static void Type(NoteDesk desk, string title, string text) => desk.Edit(desk.Current!.Sheet, title, text);

    [Fact]
    public void WhatIsTyped_StaysUntilItIsInTheFile()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        Assert.True(desk.New());
        Assert.False(desk.HasUnsaved);
        Type(desk, "Paging", "Frames\rand pages\r"); // a text box on Windows ends lines with "\r"
        Assert.True(desk.HasUnsaved);
        Assert.Equal("Frames\nand pages\n", desk.Current!.Text);

        Assert.True(desk.Save());
        Assert.False(desk.HasUnsaved);
        var path = Assert.Single(Directory.GetFiles(files.Folder("Notes")));
        Assert.Equal("Paging.md", Path.GetFileName(path));
        Assert.Equal("# Paging\n\nFrames\nand pages", File.ReadAllText(path).TrimEnd());

        // The second save writes the same note, not another one.
        Type(desk, "Paging", "Frames, pages and tables");
        Assert.True(desk.Save());
        Assert.Equal("Frames, pages and tables", Assert.Single(new NotesStore(files.OpenLibrary()).List()).FirstWords);
    }

    [Fact]
    public void AnotherNote_IsOpenedOnlyWhenThisOneIsSaved()
    {
        using var files = new StudyFiles();
        var first = new NotesStore(files.Library).Save("First", "one")!.Value;
        var desk = Desk(files);
        desk.New();
        Type(desk, "Mine", "typed");
        // The Notes folder can't be written to: a file is where it should be.
        Directory.Move(files.Folder("Notes"), files.Folder("Away"));
        File.WriteAllText(files.Folder("Notes"), "");
        Assert.False(desk.Open(first));
        Assert.False(desk.New());
        Assert.Equal(("Mine", "typed", true), (desk.Current!.Title, desk.Current.Text, desk.Current.IsEdited));
        Assert.Equal(NoteDesk.CouldNotSave, desk.Problem);
        Assert.Equal("# Mine\n\ntyped", desk.UnsavedText()); // to copy before quitting
        desk.DismissMessage();
        Assert.Equal(NoteDesk.CouldNotSave, desk.Problem); // it is still not saved

        File.Delete(files.Folder("Notes"));
        Directory.Move(files.Folder("Away"), files.Folder("Notes"));
        Assert.True(desk.Open(first));
        Assert.Null(desk.Problem);
        Assert.Equal(("First", "one"), (desk.Current!.Title, desk.Current.Text));
        Assert.Equal(["First", "Mine"], new NotesStore(files.Library).List().Select(n => n.Title).Order());
    }

    [Fact]
    public void TypingIntoANoteThatIsNoLongerOpen_ChangesNothing()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        desk.New();
        var old = desk.Current!.Sheet;
        Type(desk, "Paging", "one");
        desk.New();
        desk.Edit(old, "Paging", "late");
        Assert.Equal(("", "", false), (desk.Current!.Title, desk.Current.Text, desk.Current.IsEdited));
        Assert.Equal("one", Assert.Single(new NotesStore(files.Library).List()).FirstWords);
    }

    [Fact]
    public void AKeyPressedWhileTheNoteIsPutAway_IsSavedToo()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        desk.New();
        Type(desk, "Paging", "one");
        var isLate = true;
        desk.Changed += () =>
        {
            // Raised between the save of this note and the next one coming to the desk.
            if (!isLate) return;
            isLate = false;
            Type(desk, "Paging", "one, and two");
        };
        Assert.True(desk.New());
        Assert.Equal("one, and two", Assert.Single(new NotesStore(files.Library).List()).FirstWords);
        Assert.Equal("", desk.UnsavedText());
    }

    [Fact]
    public void AnEmptyNewNote_BecomesNoFile()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        desk.New();
        Type(desk, " ", "\r");
        Assert.False(desk.HasUnsaved);
        Assert.True(desk.Save());
        Assert.True(files.Library.IsEmpty);
        // A title alone is something the student wrote.
        Type(desk, "Paging", "");
        Assert.True(desk.Save());
        Assert.Equal("Paging", Assert.Single(files.Library.Materials).Title);
    }

    [Fact]
    public void ATakenName_IsSaidOnceAndBothAreKept()
    {
        using var files = new StudyFiles();
        new NotesStore(files.Library).Save("Paging", "old");
        var desk = Desk(files);
        desk.New();
        Type(desk, "Paging", "new");
        Assert.True(desk.Save());
        Assert.Contains("Paging 2", desk.Message);
        Assert.Equal("Paging", desk.Current!.Title); // what was typed is not changed under the student's hands
        desk.DismissMessage();
        Type(desk, "Paging", "newer");
        Assert.True(desk.Save());
        Assert.Null(desk.Message);
        Assert.Equal(["new", "old"], files.Library.Passages(null, null).Select(p => p.Passage.Text.Contains("new") ? "new" : "old").Order());
        Assert.Equal(["Paging 2.md", "Paging.md"], Directory.GetFiles(files.Folder("Notes")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void NotesFromThambi_NeverReplaceWhatIsTyped()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        desk.New();
        Type(desk, "Mine", "typed");
        var id = desk.AddWritten("## Deadlock\n\nCircular wait")!.Value;
        Assert.Equal(("Mine", "typed", true), (desk.Current!.Title, desk.Current.Text, desk.Current.IsEdited));
        Assert.True(desk.Open(id));
        Assert.Equal(("Deadlock", "Circular wait"), (desk.Current!.Title, desk.Current.Text));
        Assert.Equal(["Deadlock", "Mine"], new NotesStore(files.Library).List().Select(n => n.Title).Order());
    }

    [Fact]
    public void NotesFromThambiThatCouldNotBeWritten_AreTriedAgain()
    {
        using var files = new StudyFiles();
        File.WriteAllText(files.Folder("Notes"), "");
        var desk = Desk(files);
        Assert.Null(desk.AddWritten("# Deadlock\n\nCircular wait"));
        Assert.True(desk.HasUnsaved);
        Assert.False(desk.Save());
        Assert.Equal(NoteDesk.WrittenNotSaved, desk.Problem);
        File.Delete(files.Folder("Notes"));
        Assert.True(desk.Save());
        Assert.Null(desk.Problem);
        Assert.False(desk.HasUnsaved);
        Assert.Equal("Circular wait", Assert.Single(new NotesStore(files.Library).List()).FirstWords);
    }

    [Fact]
    public async Task ANoteChangedElsewhere_IsShownAgain()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        var id = desk.AddWritten("# Paging\n\nFrames")!.Value;
        desk.Open(id);
        var sheet = desk.Current!.Sheet;
        desk.LookAtDisk();
        Assert.Equal(sheet, desk.Current!.Sheet); // nothing changed, nothing is shown anew
        File.WriteAllText(files.Folder("Notes/Paging.md"), "# Paging\r\n\r\nSegments too");
        desk.LookAtDisk();
        Assert.Equal(("Segments too", false), (desk.Current!.Text, desk.Current.IsEdited));
        Assert.NotEqual(sheet, desk.Current.Sheet);
        var (sources, _) = await files.Library.FindSourcesAsync("segments", null, 4, CancellationToken.None);
        Assert.Single(sources);
        Assert.Equal("# Paging\r\n\r\nSegments too", File.ReadAllText(files.Folder("Notes/Paging.md"))); // only read
    }

    [Fact]
    public void ANoteChangedElsewhereWhileTyping_BecomesTwo()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        var id = desk.AddWritten("# Paging\n\nFrames")!.Value;
        desk.Open(id);
        Type(desk, "Paging", "Frames, mine");
        File.WriteAllText(files.Folder("Notes/Paging.md"), "# Paging\n\nFrames, theirs");
        desk.LookAtDisk();
        Assert.Equal("Frames, mine", desk.Current!.Text);
        Assert.True(desk.Save());
        Assert.NotEqual(id, desk.Current!.Id);
        Assert.Equal("Paging, your version", desk.Current.Title);
        Assert.Contains("Both are kept", desk.Message);
        Assert.Equal("# Paging\n\nFrames, theirs", File.ReadAllText(files.Folder("Notes/Paging.md")));
        Assert.Contains("Frames, mine", File.ReadAllText(files.Folder("Notes/Paging, your version.md")));
        // And from now on it is a note like any other.
        Type(desk, desk.Current.Title, "Frames, mine again");
        Assert.True(desk.Save());
        Assert.Equal(2, files.Library.Materials.Count);
    }

    [Fact]
    public void ANoteWhoseFileIsGone_IsWrittenAgain()
    {
        using var files = new StudyFiles();
        var desk = Desk(files);
        var id = desk.AddWritten("# Paging\n\nFrames")!.Value;
        desk.Open(id);
        File.Delete(files.Folder("Notes/Paging.md"));
        desk.LookAtDisk();
        Assert.Equal("Frames", desk.Current!.Text);
        Type(desk, "Paging", "Frames, longer");
        Assert.True(desk.Save());
        Assert.Equal(id, desk.Current!.Id);
        Assert.Equal("# Paging\n\nFrames, longer", File.ReadAllText(files.Folder("Notes/Paging.md")).TrimEnd());

        File.Delete(files.Folder("Notes/Paging.md"));
        desk.New();
        Assert.False(desk.Open(id));
        Assert.Equal(NoteDesk.FileIsGone, desk.Problem);
        desk.DismissMessage();
        Assert.Null(desk.Problem);
    }

    [Fact]
    public void Deleting_TakesTheFileAndEmptiesTheDesk()
    {
        using var files = new StudyFiles();
        var deleted = new List<string>();
        var desk = Desk(files, delete: path =>
        {
            deleted.Add(File.ReadAllText(path));
            File.Delete(path);
        });
        var id = desk.AddWritten("# Paging\n\nFrames")!.Value;
        desk.Open(id);
        Type(desk, "Paging", "Frames, longer");
        Assert.True(desk.Delete(id));
        Assert.Null(desk.Current);
        Assert.Equal("# Paging\n\nFrames, longer", Assert.Single(deleted).TrimEnd()); // the Recycle Bin has the last words too
        Assert.True(files.Library.IsEmpty);

        desk.New();
        Type(desk, "Draft", "x");
        Assert.True(desk.Delete(null));
        Assert.Null(desk.Current);
        Assert.True(files.Library.IsEmpty);
    }

    [Fact]
    public void ANoteThatCanNotBeDeleted_Stays()
    {
        using var files = new StudyFiles();
        var desk = Desk(files, delete: _ => throw new IOException("in use"));
        var id = desk.AddWritten("# Paging\n\nFrames")!.Value;
        desk.Open(id);
        Assert.False(desk.Delete(id));
        Assert.Equal(NoteDesk.CouldNotDelete, desk.Problem);
        Assert.Equal("Frames", desk.Current!.Text);
        Assert.Equal(MaterialKind.Note, Assert.Single(files.Library.Materials).Kind);
    }
}
