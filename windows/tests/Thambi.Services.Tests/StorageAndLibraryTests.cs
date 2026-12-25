using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Audio;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Marks;
using Thambi.Core.Routing;
using Thambi.Core.Study;
using Thambi.Services.Library;
using Thambi.Services.Security;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>A fresh folder under the system temp directory, deleted afterwards.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("thambi-tests-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* something still has a file open: Windows clears the temp folder */ }
    }
}

internal static class OfficeFiles
{
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static void Add(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
        writer.Write(xml);
    }

    private static string Runs(IEnumerable<string> texts) =>
        string.Concat(texts.Select(t => $"<a:p><a:r><a:t>{System.Security.SecurityElement.Escape(t)}</a:t></a:r></a:p>"));

    /// <summary>A minimal .pptx: only the parts Thambi reads.</summary>
    public static void Pptx(string path, params (string[] Slide, string[]? Notes)[] slides)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        for (var i = 0; i < slides.Length; i++)
        {
            // Written out of order on purpose: slide10 must not sort before slide2.
            Add(zip, $"ppt/slides/slide{i + 1}.xml", $"""<p:sld xmlns:a="{A}" xmlns:p="p"><p:cSld>{Runs(slides[i].Slide)}</p:cSld></p:sld>""");
            if (slides[i].Notes is { } notes)
                Add(zip, $"ppt/notesSlides/notesSlide{i + 1}.xml", $"""<p:notes xmlns:a="{A}" xmlns:p="p">{Runs(notes)}</p:notes>""");
        }
    }

    public static void Docx(string path, params string[] paragraphs)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var body = string.Concat(paragraphs.Select(p => $"<w:p><w:r><w:t>{System.Security.SecurityElement.Escape(p)}</w:t></w:r></w:p>"));
        Add(zip, "word/document.xml", $"""<w:document xmlns:w="{W}"><w:body>{body}</w:body></w:document>""");
    }
}

public class MaterialReaderTests
{
    [Fact]
    public void Slides_AreInNumericOrderWithNotesButNotTheSlideNumber()
    {
        using var folder = new TempFolder();
        var path = folder.File("deck.pptx");
        var slides = Enumerable.Range(1, 11).Select(n => (new[] { $"Slide {n} title" }, n == 2 ? new[] { "2", "Explain 2NF with an example" } : null)).ToArray();
        OfficeFiles.Pptx(path, slides);

        var texts = MaterialReader.SlideTexts(path, "deck.pptx");
        Assert.Equal(11, texts.Count);
        Assert.Equal("Slide 2 title\n\nspeaker notes: Explain 2NF with an example", texts[1]);
        Assert.Equal("Slide 10 title", texts[9]);
    }

    [Fact]
    public void Docx_KeepsParagraphs()
    {
        using var folder = new TempFolder();
        var path = folder.File("notes.docx");
        OfficeFiles.Docx(path, "Deadlock needs four conditions.", "Mutual exclusion & hold-and-wait.");
        Assert.Equal("Deadlock needs four conditions.\nMutual exclusion & hold-and-wait.\n", MaterialReader.DocxText(path, "notes.docx"));
    }

    [Fact]
    public void Docx_KeepsTabsAndBreaksRightAfterWords()
    {
        using var folder = new TempFolder();
        var path = folder.File("table.docx");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
            writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
                + "<w:p><w:r><w:t>Stack</w:t><w:tab/><w:t>last in</w:t><w:br/><w:t>Queue</w:t><w:t/><w:tab/><w:t>first in</w:t></w:r></w:p></w:body></w:document>");
        Assert.Equal("Stack\tlast in\nQueue\tfirst in\n", MaterialReader.DocxText(path, "table.docx"));
    }

    [Fact]
    public void Xml_WithADtd_IsRefused()
    {
        using var folder = new TempFolder();
        var path = folder.File("evil.docx");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
            writer.Write("""<?xml version="1.0"?><!DOCTYPE d [<!ENTITY x "boom">]><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>&x;</w:t></w:r></w:p></w:body></w:document>""");
        Assert.ThrowsAny<Exception>(() => MaterialReader.DocxText(path, "evil.docx"));
    }

    [Fact]
    public async Task DamagedAndMissingFiles_GiveReadableReasons()
    {
        using var folder = new TempFolder();
        var fake = folder.File("fake.pptx");
        await File.WriteAllTextAsync(fake, "not a zip");
        var reader = new MaterialReader();
        var damaged = await Assert.ThrowsAsync<MaterialReadException>(() => reader.ReadAsync(fake, MaterialKind.Slides, CancellationToken.None));
        Assert.Contains("damaged", damaged.Reason);
        await Assert.ThrowsAsync<MaterialReadException>(() => reader.ReadAsync(folder.File("gone.txt"), MaterialKind.Text, CancellationToken.None));
        var picture = folder.File("scan.png");
        await File.WriteAllBytesAsync(picture, [0x89, 0x50]);
        var noOcr = await Assert.ThrowsAsync<MaterialReadException>(() => reader.ReadAsync(picture, MaterialKind.Image, CancellationToken.None));
        Assert.Contains("text recognition", noOcr.Reason);
    }

    [Fact]
    public void Html_DropsScriptsAndTags() =>
        Assert.Equal("Hi &\n there", MaterialReader.HtmlText("<script>alert(1)</script>Hi &amp;<br> <b>there</b>").Replace("  ", " ").Trim().Replace(" \n", "\n"));
}

public class StudyLibraryStoreTests
{
    private static StudyLibraryStore Open(TempFolder folder, IReadOnlyList<string>? kept = null) =>
        new(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => kept ?? []);

    [Fact]
    public async Task AddedFiles_AreSearchableAndSurviveARestart()
    {
        using var folder = new TempFolder();
        var dbms = Directory.CreateDirectory(folder.File("DBMS")).FullName;
        OfficeFiles.Pptx(Path.Combine(dbms, "unit3.pptx"),
            ([ "Normal forms" ], null),
            ([ "Third normal form removes transitive dependency between non-key attributes." ], null));
        await File.WriteAllTextAsync(Path.Combine(dbms, "keys.txt"), "A primary key uniquely identifies each row in a table.");

        var store = Open(folder);
        var result = await store.AddFilesAsync([Path.Combine(dbms, "unit3.pptx"), Path.Combine(dbms, "keys.txt"), Path.Combine(dbms, "virus.exe")], null, null, CancellationToken.None);
        Assert.Equal(2, result.Added.Count);
        Assert.Equal("virus.exe", result.Failed.Single().File);
        Assert.Equal(["DBMS"], store.Subjects); // the folder name became the subject

        var reopened = Open(folder);
        var (sources, isRelevant) = await reopened.FindSourcesAsync("what is third normal form", null, 4, CancellationToken.None);
        Assert.True(isRelevant); // a student's first files count, however few passages there are
        Assert.Equal("unit3", sources[0].MaterialTitle);
        Assert.Equal(2, sources[0].Page);
        var (none, _) = await reopened.FindSourcesAsync("primary key", "Physics", 4, CancellationToken.None);
        Assert.Empty(none);
    }

    [Fact]
    public async Task AddingTheSameFileAgain_ReplacesIt()
    {
        using var folder = new TempFolder();
        var file = folder.File("a.txt");
        await File.WriteAllTextAsync(file, "first version about paging");
        var store = Open(folder);
        await store.AddFilesAsync([file], "OS", null, CancellationToken.None);
        await File.WriteAllTextAsync(file, "second version about segmentation");
        await store.AddFilesAsync([file], "OS", null, CancellationToken.None);
        Assert.Single(store.Materials);
        var (sources, _) = await store.FindSourcesAsync("segmentation", null, 4, CancellationToken.None);
        Assert.Single(sources);
        store.Remove(store.Materials[0].Id);
        Assert.True(Open(folder).IsEmpty);
    }

    [Fact]
    public async Task OneDamagedPassagesFile_KeepsTheRestOfTheLibrary()
    {
        using var folder = new TempFolder();
        var first = folder.File("a.txt");
        var second = folder.File("b.txt");
        await File.WriteAllTextAsync(first, "paging splits memory into fixed size frames");
        await File.WriteAllTextAsync(second, "segmentation splits memory into variable segments");
        var store = Open(folder);
        await store.AddFilesAsync([first, second], "OS", null, CancellationToken.None);
        var damagedID = store.Materials.First(m => m.Title == "a").Id;
        var passages = Directory.GetFiles(folder.File(Path.Combine("Library", "passages")), damagedID.ToString("D").ToUpperInvariant() + ".json").Single();
        await File.WriteAllTextAsync(passages, "[{\"half a fi");

        var reopened = Open(folder);
        Assert.Equal(2, reopened.Materials.Count); // both still listed
        var (sources, _) = await reopened.FindSourcesAsync("segmentation", null, 4, CancellationToken.None);
        Assert.Equal("b", sources[0].MaterialTitle);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(passages)!, "*.bad-*"));

        // The next import keeps both old entries.
        var third = folder.File("c.txt");
        await File.WriteAllTextAsync(third, "thrashing happens when pages swap constantly");
        await reopened.AddFilesAsync([third], "OS", null, CancellationToken.None);
        Assert.Equal(3, Open(folder).Materials.Count);
    }

    [Fact]
    public async Task UnreadableMaterialsList_IsMovedAsideNotOverwritten()
    {
        using var folder = new TempFolder();
        var file = folder.File("a.txt");
        await File.WriteAllTextAsync(file, "deadlock needs four conditions");
        await Open(folder).AddFilesAsync([file], "OS", null, CancellationToken.None);
        var list = folder.File(Path.Combine("Library", "materials.json"));
        await File.WriteAllTextAsync(list, "{ not json");

        var reopened = Open(folder);
        Assert.True(reopened.IsEmpty);
        var aside = Directory.GetFiles(folder.File("Library"), "materials.json.bad-*").Single();
        Assert.Equal("{ not json", await File.ReadAllTextAsync(aside));
        Assert.Empty(Directory.GetFiles(folder.File("Library"), "*.tmp"));
    }

    [Fact]
    public async Task Storage_MatchesTheMacFormat()
    {
        using var folder = new TempFolder();
        var file = folder.File("k.txt");
        await File.WriteAllTextAsync(file, "Kirchhoff's current law says currents into a node sum to zero.");
        var store = Open(folder);
        var material = (await store.AddFilesAsync([file], "Physics", null, CancellationToken.None)).Added.Single();

        var materials = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(folder.File("Library"), "materials.json")))!.AsArray();
        var stored = materials.Single()!;
        Assert.Equal(material.Id.ToString("D").ToUpperInvariant(), stored["id"]!.GetValue<string>());
        Assert.Equal("text", stored["kind"]!.GetValue<string>());
        var addedAt = stored["addedAt"]!.GetValue<double>();
        Assert.InRange(addedAt, 7.0e8, 1.2e9); // seconds since 2001, not since 1970
        var passageFile = Path.Combine(folder.File("Library"), "passages", material.Id.ToString("D").ToUpperInvariant() + ".json");
        var passage = JsonNode.Parse(await File.ReadAllTextAsync(passageFile))!.AsArray().Single()!;
        Assert.Equal(material.Id.ToString("D").ToUpperInvariant(), passage["materialID"]!.GetValue<string>());
        Assert.Null(passage["meaningData"]);
    }

    [Fact]
    public async Task MacLibraries_WithMeaningVectorsLoad()
    {
        using var folder = new TempFolder();
        var library = Directory.CreateDirectory(Path.Combine(folder.File("Library"), "passages")).Parent!.FullName;
        var id = Guid.NewGuid().ToString("D").ToUpperInvariant();
        var vector = Convert.ToBase64String(new[] { 1f, 0f, 0f }.SelectMany(BitConverter.GetBytes).ToArray());
        await File.WriteAllTextAsync(Path.Combine(library, "materials.json"),
            $$"""[{"id":"{{id}}","title":"Bio","subject":"Biology","kind":"pdf","sourcePath":"/Users/x/bio.pdf","pageCount":1,"passageCount":1,"characterCount":30,"addedAt":800000000.5}]""");
        await File.WriteAllTextAsync(Path.Combine(library, "passages", id + ".json"),
            $$"""[{"materialID":"{{id}}","page":1,"text":"Photosynthesis turns light into sugar.","meaningData":"{{vector}}"}]""");

        var store = Open(folder);
        Assert.Equal("Biology", store.Subjects.Single());
        Assert.Equal(2001 + 25, store.Materials[0].AddedAt.Year); // 8e8 s after 2001 is 2026
        var (sources, _) = await store.FindSourcesAsync("photosynthesis", null, 4, CancellationToken.None);
        Assert.Equal(1, sources[0].Page);
        Assert.Equal("Bio", sources[0].MaterialTitle);
    }

    [Fact]
    public async Task SubjectMemory_OnlyForKeptSubjects()
    {
        using var folder = new TempFolder();
        var file = folder.File("n.txt");
        await File.WriteAllTextAsync(file, "Deadlock needs mutual exclusion, hold and wait, no preemption and circular wait.");
        var kept = new List<string>();
        var store = Open(folder, kept);
        await store.AddFilesAsync([file], "OS", null, CancellationToken.None);
        var (sources, _) = await store.FindSourcesAsync("deadlock conditions", null, 4, CancellationToken.None);
        Assert.Null(store.SubjectMemoryFor(null, sources));
        kept.Add("OS");
        Assert.Contains("circular wait", store.SubjectMemoryFor(null, sources));
        Assert.Contains("circular wait", store.SubjectMemoryFor("OS", []));
    }

    [Fact]
    public void Notes_AreSavedWithSafeNamesAndAdded()
    {
        using var folder = new TempFolder();
        var store = Open(folder);
        var first = store.SaveNote("../../evil:name", "- point");
        var second = store.SaveNote("../../evil:name", "- point two");
        Assert.Equal(folder.File("Notes"), Path.GetDirectoryName(first));
        Assert.NotEqual(first, second);
        Assert.Equal(2, store.Materials.Count(m => m.Kind == MaterialKind.Note));
        Assert.Equal("- point", File.ReadAllText(first));
    }

    [Fact]
    public void NotesWithOneTitleSavedAtOnce_AreAllKept()
    {
        using var folder = new TempFolder();
        var store = Open(folder);
        Parallel.For(0, 12, number => store.SaveNote("Paging", $"point {number}"));
        var texts = Directory.GetFiles(folder.File("Notes")).Select(file => File.ReadAllText(file)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(Enumerable.Range(0, 12).Select(number => $"point {number}").Order(StringComparer.Ordinal).ToArray(), texts);
        Assert.Equal(12, store.Materials.Count);
    }

    [Fact]
    public void AnEntryWithoutAFile_DoesNotStopTheStart()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("Library"));
        Directory.CreateDirectory(folder.File("Notes"));
        File.WriteAllText(folder.File(Path.Combine("Library", "materials.json")), $$"""[null,{"id":"{{Guid.NewGuid()}}","title":null,"subject":"OS","kind":"note","sourcePath":null}]""");
        Assert.Equal("", Assert.Single(Open(folder).Materials).SourcePath);
    }

    [Fact]
    public async Task AMarkedScreen_IsKeptAsAPictureBesideTheNotes()
    {
        using var folder = new TempFolder();
        var store = Open(folder); // without text recognition: the picture is kept all the same
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        var first = await store.SavePictureAsync("Marked screen 2026-12-25 14.05", png);
        var second = await store.SavePictureAsync("Marked screen 2026-12-25 14.05", png);
        Assert.Equal(folder.File("Notes"), Path.GetDirectoryName(first));
        Assert.Equal("Marked screen 2026-12-25 14.05.png", Path.GetFileName(first));
        Assert.NotEqual(first, second); // never over another picture
        Assert.Equal(png, File.ReadAllBytes(first));
        Assert.Equal(2, store.Materials.Count(m => m.Kind == MaterialKind.Image && m.Subject == "Notes"));
        Assert.Equal(2, Directory.GetFiles(folder.File("Notes")).Length);
        Assert.Equal(2, Open(folder).Materials.Count); // still there the next time Thambi starts
    }

    /// <summary>A photo that is only read when the test lets it be.</summary>
    private sealed class SlowReading : IOcrEngine
    {
        public readonly TaskCompletionSource<string?> Read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string?> RecognizeImageFileAsync(string path, CancellationToken cancellationToken) => Read.Task;
        public Task<string?> RecognizePdfPageAsync(string path, int pageNumber, CancellationToken cancellationToken) => Read.Task;
    }

    [Fact]
    public async Task QuestionsDuringAnImport_AreAnsweredFromTheIndexOfBefore()
    {
        using var folder = new TempFolder();
        var reading = new SlowReading();
        var store = new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(reading), () => []);
        var known = folder.File("known.txt");
        var fresh = folder.File("fresh.txt");
        var photo = folder.File("photo.png");
        await File.WriteAllTextAsync(known, "paging splits memory into fixed size frames");
        await File.WriteAllTextAsync(fresh, "thrashing happens when pages swap constantly");
        await File.WriteAllBytesAsync(photo, [0x89, 0x50]);
        await store.AddFilesAsync([known], "OS", null, CancellationToken.None);
        Assert.Single((await store.FindSourcesAsync("paging frames", null, 4, CancellationToken.None)).Sources);
        Assert.Equal(1, store.IndexesMade);

        var import = store.AddFilesAsync([fresh, photo], "OS", null, CancellationToken.None);
        for (var tries = 0; store.Materials.Count < 2 && tries < 500; tries++) await Task.Delay(10);
        Assert.Equal(2, store.Materials.Count); // the first file is in, the photo is still being read
        Assert.Equal("known", (await store.FindSourcesAsync("paging frames", null, 4, CancellationToken.None)).Sources[0].MaterialTitle);
        Assert.Equal(1, store.IndexesMade); // no new index for a question in between

        reading.Read.SetResult("a semaphore counts the free places");
        Assert.Equal(2, (await import).Added.Count);
        Assert.Equal("fresh", (await store.FindSourcesAsync("thrashing", null, 4, CancellationToken.None)).Sources[0].MaterialTitle);
        Assert.Equal("photo", (await store.FindSourcesAsync("semaphore", null, 4, CancellationToken.None)).Sources[0].MaterialTitle);
        Assert.Equal(2, store.IndexesMade); // one for the whole import
    }

    [Fact]
    public async Task AFileAddedAgainRightAfterTheStart_IsNotReplacedByWhatWasOnTheDisk()
    {
        using var folder = new TempFolder();
        var file = folder.File("a.txt");
        await File.WriteAllTextAsync(file, "first version about paging");
        await Open(folder).AddFilesAsync([file], "OS", null, CancellationToken.None);
        await File.WriteAllTextAsync(file, "second version about segmentation");

        var reopened = Open(folder); // still reading its passages
        Assert.Single(reopened.Materials); // the list is there at once
        await reopened.AddFilesAsync([file], "OS", null, CancellationToken.None);
        Assert.Contains("segmentation", Assert.Single(reopened.Passages(null, null)).Passage.Text);
        Assert.Contains("segmentation", Assert.Single(Open(folder).Passages("OS", null)).Passage.Text);
    }
}

public class StorageTests
{
    [Fact]
    public async Task AFileThatIsOpenElsewhereForAMoment_IsStillRead()
    {
        using var folder = new TempFolder();
        var file = folder.File("cards.json");
        DataFiles.Write(file, "[]");
        var other = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var reading = Task.Run(() => DataFiles.ReadText(file));
        await Task.Delay(50);
        other.Dispose();
        Assert.Equal("[]", await reading);
        Assert.Throws<FileNotFoundException>(() => DataFiles.ReadText(folder.File("gone.json")));
    }

    [Fact]
    public void FileTextStore_SavesAtomicallyAndCreatesWithHeader()
    {
        using var folder = new TempFolder();
        var store = new FileTextStore(folder.File("sub/memory.txt"), "# header");
        Assert.Equal("", store.Load());
        store.CreateIfMissing();
        Assert.Equal("# header\n", store.Load());
        store.Save("one");
        store.CreateIfMissing();
        Assert.Equal("one", store.Load());
        Assert.False(File.Exists(folder.File("sub/memory.txt.tmp")));
    }

    [Fact]
    public void Settings_RoundTripAndNormalize()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var store = new SettingsStore(path);
        Assert.Equal(StudyMode.Write, store.StudyMode);
        ThambiSettings? seen = null;
        store.Changed += s => seen = s;
        store.Update(s => s with { StudyMode = StudyMode.Restricted, VoiceSpeed = 9, SelectedModel = "openai/gpt", Shortcut = PushToTalkShortcutOption.ShiftControlSpace });
        Assert.Equal(1.5, seen!.VoiceSpeed);
        Assert.Equal(ModelRouter.AutoModeIdentifier, seen.SelectedModel);

        var reopened = new SettingsStore(path);
        Assert.Equal(StudyMode.Restricted, reopened.StudyMode);
        Assert.Equal(PushToTalkShortcutOption.ShiftControlSpace, reopened.Shortcut);
        Assert.Contains("\"restricted\"", File.ReadAllText(path));
    }

    [Fact]
    public void HighlightingChoices_AreKeptAsWords_AndAnUnknownOneIsTheUsual()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var store = new SettingsStore(path);
        Assert.Equal(MarkOptions.Usual, store.MarkOptions);
        var chosen = new MarkOptions { Color = MarkColor.Pink, Style = MarkStyle.HandDrawn, Line = MarkLine.Thick, Blinks = false, Keep = MarkKeep.UntilCleared, PrefersMarks = true };
        store.Update(s => s with { StudyMode = StudyMode.Restricted, Marks = chosen });
        Assert.Equal(chosen, new SettingsStore(path).MarkOptions);

        var text = File.ReadAllText(path);
        Assert.Contains("\"highlightKeep\": \"untilCleared\"", text);
        Assert.DoesNotContain("\"marks\"", text);
        File.WriteAllText(path, text.Replace("untilCleared", "forEver").Replace("\"pink\"", "null"));
        var reopened = new SettingsStore(path);
        Assert.Equal(chosen with { Keep = MarkKeep.SevenSeconds, Color = MarkColor.Yellow }, reopened.MarkOptions);
        Assert.Equal(StudyMode.Restricted, reopened.StudyMode); // the rest of the file is still read
    }

    [Fact]
    public void StudySettings_RoundTripAndNormalize()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var store = new SettingsStore(path);
        Assert.True(store.Current.KeepConversations);
        Assert.False(store.Current.StudyReminderOn);
        Assert.Equal(19 * 60, store.Current.StudyReminderMinutes);
        Assert.Equal(0, store.Current.AcceptedLegalVersion);

        store.Update(s => s with { AnswerLanguage = StudyLanguage.Tanglish, KeepConversations = false, StudyReminderOn = true, StudyReminderMinutes = 1_439, MicrophoneChoice = MicrophoneChoice.SystemDefault, AcceptedLegalVersion = 9, GuideDidAsk = true });
        var reopened = new SettingsStore(path).Current;
        Assert.Equal(StudyLanguage.Tanglish, reopened.AnswerLanguage);
        Assert.False(reopened.KeepConversations);
        Assert.True(reopened.StudyReminderOn);
        Assert.Equal(1_439, reopened.StudyReminderMinutes);
        Assert.Equal(MicrophoneChoice.SystemDefault, reopened.MicrophoneChoice);
        Assert.Equal(9, reopened.AcceptedLegalVersion);
        Assert.True(reopened.GuideDidAsk);
        Assert.False(reopened.GuideDidQuiz);

        File.WriteAllText(path, """{"answerLanguage":99,"studyReminderMinutes":1440,"microphoneChoice":-1,"acceptedLegalVersion":-5}""");
        var damaged = new SettingsStore(path).Current;
        Assert.Equal(StudyLanguage.SameAsQuestion, damaged.AnswerLanguage);
        Assert.Equal(19 * 60, damaged.StudyReminderMinutes);
        Assert.Equal(MicrophoneChoice.Automatic, damaged.MicrophoneChoice);
        Assert.Equal(0, damaged.AcceptedLegalVersion);
    }

    [Fact]
    public void FailedSettingsWrite_KeepsTheOldValueInMemory()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("blocker"), "a file where the folder should be");
        var store = new SettingsStore(folder.File("blocker/settings.json"));
        var changed = false;
        store.Changed += _ => changed = true;
        Assert.ThrowsAny<IOException>(() => store.Update(s => s with { StudyMode = StudyMode.Restricted }));
        Assert.Equal(StudyMode.Write, store.StudyMode); // memory and disk still agree
        Assert.False(changed);
    }

    [Fact]
    public void BrokenSettings_FallBackToDefaults()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("settings.json"), "{ not json");
        Assert.Equal(StudyMode.Write, new SettingsStore(folder.File("settings.json")).StudyMode);
    }

    [Fact]
    public void Paths_LiveUnderTheRoot()
    {
        using var folder = new TempFolder();
        var paths = new AppPaths(folder.File("Thambi"));
        paths.EnsureCreated();
        Assert.True(Directory.Exists(paths.LibraryDirectory));
        Assert.True(Directory.Exists(paths.NotesDirectory));
        Assert.StartsWith(paths.Root, paths.KeyImportFile);
    }
}

public class EnvKeyImporterTests
{
    [Fact]
    public void Parse_HandlesExportQuotesAndUnknownNames()
    {
        var keys = EnvKeyImporter.Parse("# comment\nexport THAMBI_CLOUD_TOKEN=\"thb-test\"\nASSEMBLYAI_API_KEY='aai-test'\nOTHER=x\nASSEMBLYAI_KEY=\nOPENROUTER_API_KEY=or-test\n");
        Assert.Equal("thb-test", keys[SecretKind.ThambiCloud]);
        Assert.Equal("aai-test", keys[SecretKind.AssemblyAI]);
        Assert.Equal(2, keys.Count); // an OpenRouter key is no longer taken
    }

    [Theory]
    [InlineData("THAMBI_SCREEN_EYE=on")]
    [InlineData(" THAMBI_SCREEN_EYE = on")]
    [InlineData("export ScreenEye=on")]
    [InlineData("Thambi/ScreenEye=on")]
    public void TheScreenSwitch_CannotComeFromAFile(string line)
    {
        var keys = EnvKeyImporter.Parse(line + "\nTHAMBI_CLOUD_TOKEN = t=1\n");
        Assert.Equal([SecretKind.ThambiCloud], keys.Keys);
        Assert.Equal("t=1", keys[SecretKind.ThambiCloud]);
    }

    [Fact]
    public void Import_StoresThenDeletesTheFile()
    {
        using var folder = new TempFolder();
        var env = folder.File(".env");
        File.WriteAllText(env, "ASSEMBLYAI_API_KEY=aai-test\n");
        var secrets = new MemorySecrets();
        var log = new RecordingLog();

        var imported = EnvKeyImporter.ImportAndDelete(secrets, [folder.File("missing.env"), env], log);

        Assert.Equal([SecretKind.AssemblyAI], imported);
        Assert.Equal("aai-test", secrets.Read(SecretKind.AssemblyAI));
        Assert.False(File.Exists(env));
        Assert.DoesNotContain(log.Lines, line => line.Contains("aai-test"));
    }

    private sealed class BrokenSecrets : ISecretStore
    {
        public string? Read(SecretKind kind) => null;
        public void Write(SecretKind kind, string value) => throw new InvalidOperationException("Credential Manager is unavailable");
        public void Delete(SecretKind kind) { }
    }

    [Fact]
    public void Import_WhenTheSecretStoreFails_DoesNotThrowAndKeepsTheFile()
    {
        using var folder = new TempFolder();
        var env = folder.File(".env");
        File.WriteAllText(env, "ASSEMBLYAI_API_KEY=aai-test\n");
        var log = new RecordingLog();

        var imported = EnvKeyImporter.ImportAndDelete(new BrokenSecrets(), [env], log);

        Assert.Empty(imported);
        Assert.True(File.Exists(env)); // nothing was saved, so nothing is lost
        Assert.DoesNotContain(log.Lines, line => line.Contains("aai-test"));
    }

    [Fact]
    public void FileWithNoKeys_IsLeftAlone()
    {
        using var folder = new TempFolder();
        var env = folder.File(".env");
        File.WriteAllText(env, "UNRELATED=1\n");
        Assert.Empty(EnvKeyImporter.ImportAndDelete(new MemorySecrets(), [env]));
        Assert.True(File.Exists(env));
    }

    private sealed class RecordingLog : IThambiLog
    {
        public readonly List<string> Lines = [];
        public void Info(string message) => Lines.Add(message);
        public void Warn(string message) => Lines.Add(message);
    }
}
