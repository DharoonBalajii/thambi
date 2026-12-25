using Thambi.Core.Library;
using Thambi.Services.Library;

namespace Thambi.Services.Tests;

/// <summary>Adding many files and whole folders, and what happens to the ones that don't work.</summary>
public class LibraryImportTests
{
    private static StudyLibraryStore Open(TempFolder folder) => new(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);

    private static string Write(TempFolder folder, string name, string text)
    {
        var path = folder.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static readonly IReadOnlyList<StudyMaterial> Nothing = [];

    [Fact]
    public async Task OneDamagedFile_CostsOnlyItself()
    {
        using var folder = new TempFolder();
        FileToAdd[] files =
        [
            new(Write(folder, "a.txt", "Paging splits memory into frames."), "OS"),
            new(Write(folder, "broken.docx", "not a zip"), "OS"),
            new(folder.File("gone.txt"), "OS"),
            new(Write(folder, "song.mp3", "x"), "OS"),
            new(Write(folder, "b.txt", "Segments have different sizes."), "OS"),
        ];
        var result = await Open(folder).AddAsync(files, null, CancellationToken.None);
        Assert.Equal(["a", "b"], result.Added.Select(m => m.Title));
        Assert.Equal(["broken.docx", "gone.txt", "song.mp3"], result.Failed.Select(f => f.File));
        Assert.Contains("damaged", result.Failed[0].Reason);
        Assert.False(result.WasStopped);
        Assert.Equal(2, Open(folder).Materials.Count); // saved
    }

    [Fact]
    public async Task ADocumentWithoutText_IsSaidSo()
    {
        using var folder = new TempFolder();
        OfficeFiles.Docx(folder.File("empty.docx"), "  ");
        var result = await Open(folder).AddAsync([new(folder.File("empty.docx"), "OS"), new(Write(folder, "blank.txt", " \n "), "OS")], null, CancellationToken.None);
        Assert.Empty(result.Added);
        Assert.All(result.Failed, failed => Assert.Equal("no text was found in it", failed.Reason));
    }

    [Fact]
    public async Task Stopping_KeepsWhatWasAdded()
    {
        using var folder = new TempFolder();
        var files = Enumerable.Range(1, 40).Select(n => new FileToAdd(Write(folder, $"unit{n}.txt", $"Unit {n} is about memory."), "OS")).ToArray();
        var store = Open(folder);
        using var stop = new CancellationTokenSource();
        store.Changed += () => stop.Cancel(); // the first file is in
        var result = await store.AddAsync(files, null, stop.Token);
        Assert.True(result.WasStopped);
        Assert.InRange(result.Added.Count, 1, 4);
        Assert.Empty(result.Failed);
        Assert.Equal(result.Added.Count, Open(folder).Materials.Count);
    }

    [Fact]
    public async Task ManyFilesAtOnce_AllArrive()
    {
        using var folder = new TempFolder();
        var files = Enumerable.Range(1, 60).Select(n => new FileToAdd(Write(folder, $"unit{n}.txt", $"Unit{n} explains topic{n}."), n % 2 == 0 ? "OS" : "DBMS")).ToArray();
        var store = Open(folder);
        var result = await store.AddAsync(files, null, CancellationToken.None);
        Assert.Equal(60, result.Added.Count);
        var (sources, _) = await store.FindSourcesAsync("topic37", null, 4, CancellationToken.None);
        Assert.Equal("unit37", sources[0].MaterialTitle);
        var reopened = Open(folder);
        Assert.Equal(60, reopened.Materials.Count);
        Assert.Equal(30, reopened.Materials.Count(m => m.Subject == "OS"));
    }

    [Fact]
    public async Task TheSameFileAgain_KeepsItsPlaceForCards()
    {
        using var folder = new TempFolder();
        var file = Write(folder, "a.txt", "Paging splits memory.");
        var store = Open(folder);
        var first = (await store.AddAsync([new(file, "OS")], null, CancellationToken.None)).Added[0];
        File.WriteAllText(file, "Segmentation splits memory.");
        var second = (await store.AddAsync([new(file, "OS")], null, CancellationToken.None)).Added[0];
        Assert.Equal(first.Id, second.Id);
        Assert.StartsWith("Segmentation", Assert.Single(Open(folder).Passages(null, null)).Passage.Text);
    }

    [Fact]
    public async Task MovedToAnotherSubject_AndTheOriginalToAnotherFolder()
    {
        using var folder = new TempFolder();
        var store = Open(folder);
        var id = (await store.AddAsync([new(Write(folder, "a.txt", "Paging splits memory."), "OS")], null, CancellationToken.None)).Added[0].Id;
        store.Move(id, "  Operating systems ");
        store.Move(Guid.NewGuid(), "Nobody");
        Assert.Equal("Operating systems", Assert.Single(Open(folder).Materials).Subject);

        var moved = folder.File("Moved/a.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.Move(folder.File("a.txt"), moved);
        Assert.NotNull(await store.FileIsNowAtAsync(id, folder.File("song.mp3")));
        Assert.Null(await store.FileIsNowAtAsync(id, moved));
        var material = Assert.Single(Open(folder).Materials);
        Assert.Equal((id, moved, 1), (material.Id, material.SourcePath, material.PassageCount));
        Assert.NotNull(await store.FileIsNowAtAsync(Guid.NewGuid(), moved));
    }

    [Fact]
    public void AFolder_IsOpenedUpAndNamesTheSubject()
    {
        using var folder = new TempFolder();
        Write(folder, "OS/unit1.txt", "a");
        Write(folder, "OS/unit2/slides.pptx", "a");
        Write(folder, "OS/song.mp3", "a");
        Write(folder, "OS/.hidden.txt", "a");
        Write(folder, "OS/.git/config.txt", "a");
        var loose = Write(folder, "loose.txt", "a");
        var program = Write(folder, "setup.exe", "a");

        var found = ImportSelection.Of([folder.File("OS"), loose, loose, program, folder.File("gone.pdf")], null, Nothing);
        Assert.Equal([("unit1.txt", "OS"), ("slides.pptx", "OS"), ("loose.txt", ImportSelection.GeneralSubject)], found.Files.Select(f => (Path.GetFileName(f.Path), f.Subject)));
        Assert.Equal(["setup.exe", "gone.pdf"], found.NotAdded.Select(f => f.File));
        Assert.Equal(1, found.OtherFiles);
        Assert.Null(found.LeftOutText);
        Assert.All(ImportSelection.Of([folder.File("OS"), loose], "Exam", Nothing).Files, file => Assert.Equal("Exam", file.Subject));
    }

    [Fact]
    public void Links_AreNotFollowed()
    {
        using var folder = new TempFolder();
        Write(folder, "OS/unit1.txt", "a");
        var secret = Write(folder, "Private/diary.txt", "mine");
        try
        {
            File.CreateSymbolicLink(folder.File("OS/diary.txt"), secret);
            Directory.CreateSymbolicLink(folder.File("OS/more"), folder.File("Private"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; } // Windows without developer mode makes none
        Assert.Equal("unit1.txt", Path.GetFileName(Assert.Single(ImportSelection.Of([folder.File("OS")], null, Nothing).Files).Path));
    }

    [Fact]
    public async Task AnImport_EndsWithAReport()
    {
        using var folder = new TempFolder();
        Write(folder, "OS/unit1.txt", "Paging splits memory.");
        Write(folder, "OS/broken.docx", "not a zip");
        Write(folder, "OS/song.mp3", "x");
        var import = new LibraryImport(Open(folder));
        var wasRunning = false;
        import.Changed += () => wasRunning |= import.IsRunning && import.Progress is { Total: 2 };
        Assert.True(await import.AddAsync([folder.File("OS"), folder.File("gone.pdf")], null));
        Assert.True(wasRunning);
        Assert.False(import.IsRunning);
        Assert.Null(import.Progress);
        var report = Assert.IsType<ImportReport>(import.Last);
        Assert.Equal("Added 1 file. 2 couldn't be added.", report.Title);
        Assert.Equal(["gone.pdf", "broken.docx"], report.NotAdded.Select(f => f.File));
        Assert.Equal(3, report.Details.Count);
        import.DismissLast();
        Assert.Null(import.Last);

        Directory.CreateDirectory(folder.File("Empty"));
        await import.AddAsync([folder.File("Empty")], null);
        Assert.StartsWith("There is nothing in it", import.Last!.Title);
    }

    [Fact]
    public async Task AStoppedImport_SaysWhatIsKept()
    {
        using var folder = new TempFolder();
        for (var n = 1; n <= 40; n++) Write(folder, $"OS/unit{n}.txt", $"Unit {n} is about memory.");
        var store = Open(folder);
        var import = new LibraryImport(store);
        store.Changed += import.Stop;
        await import.AddAsync([folder.File("OS")], null);
        Assert.True(import.Last!.WasStopped);
        Assert.Equal(store.Materials.Count, import.Last.Added);
        Assert.StartsWith("Stopped. Added", import.Last.Title);
        import.Stop(); // nothing is running: harmless
    }

    [Fact]
    public async Task TooManyFiles_AreLeftOutAndSaid()
    {
        using var folder = new TempFolder();
        for (var n = 1; n <= 5; n++) Write(folder, $"OS/unit{n}.txt", $"Unit {n} is about memory.");
        var first = ImportSelection.Of([folder.File("OS")], null, Nothing, maximumFiles: 3);
        Assert.Equal((3, 2), (first.Files.Count, first.LeftOut));
        Assert.Contains("2 were left out", first.LeftOutText);
        var store = Open(folder);
        await store.AddAsync(first.Files, null, CancellationToken.None);

        // The same again: the new ones go first, and nothing is left over.
        var second = ImportSelection.Of([folder.File("OS")], null, store.Materials, maximumFiles: 3);
        Assert.Equal(["unit4.txt", "unit5.txt", "unit1.txt"], second.Files.Select(f => Path.GetFileName(f.Path)));
        Assert.Null(second.LeftOutText);
    }
}
