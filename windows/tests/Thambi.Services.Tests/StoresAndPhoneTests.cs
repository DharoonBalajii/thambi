using Thambi.Core.Practice;
using Thambi.Core.Sync;
using Thambi.Services.Library;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>What the stores promise to sync: a file that can't be read, or a list that lost a note, never looks like a deletion.</summary>
public class StoresAndPhoneTests
{
    private static string CardsFile(StudyFiles files) => files.Folder("Practice/cards.json");
    private static PracticeStore OpenPractice(StudyFiles files) => new(files.Folder("Practice"), new AnsweringModel((_, _) => ""), files.Library);
    private static PlanStore OpenPlans(StudyFiles files, StudyProgressStore? progress = null) =>
        new(files.Folder("Practice"), new AnsweringModel((_, _) => ""), files.Library, new MaterialReader(), () => StudyFiles.Today, progress: progress);
    private static StudyCard Card(string front) => new() { Front = front, Back = "b", Subject = "OS" };
    private static Dictionary<string, SyncCard> Seen(PracticeStore store) => store.Cards().Select(SyncCard.From).ToDictionary(card => card.Id);

    // ---- notes

    [Fact]
    public void ANoteThatTheListLost_IsListedAgain()
    {
        using var files = new StudyFiles();
        files.Library.SaveNote("Paging", "# Paging\n\nFrames");
        var id = files.Library.Materials[0].Id;
        // Thambi was closed after this file was written and before the list was.
        File.WriteAllText(files.Folder("Notes/Deadlock.md"), "# Deadlock\n\nCircular wait");
        File.WriteAllText(files.Folder("Notes/readme.txt"), "no note");

        var notes = new NotesStore(files.OpenLibrary());
        Assert.Equal(["Deadlock", "Paging"], notes.List().Select(note => note.Title).Order(StringComparer.Ordinal));
        Assert.Equal("Frames", notes.Open(id)!.Text);
        Assert.Equal("Deadlock", Assert.Single(notes.List("circular")).Title);
        // The list was saved: the next start finds the same two.
        Assert.Equal(notes.List().Select(note => note.Id).Order(), new NotesStore(files.OpenLibrary()).List().Select(note => note.Id).Order());
    }

    [Fact]
    public void ADamagedList_DoesNotLoseTheNotes()
    {
        using var files = new StudyFiles();
        files.Library.SaveNote("Paging", "# Paging\n\nFrames");
        File.WriteAllText(files.Folder("Library/materials.json"), "[{ half");
        Assert.Equal("Paging", Assert.Single(files.OpenLibrary().Materials).Title);
        Assert.Single(Directory.GetFiles(files.Folder("Library"), "materials.json.bad-*"));
    }

    [Fact]
    public void AListThatCanNotBeRead_IsKeptBesideTheNewOne()
    {
        using var files = new StudyFiles();
        files.Library.SaveNote("Paging", "# Paging\n\nFrames");
        var list = files.Folder("Library/materials.json");
        var before = File.ReadAllText(list);
        StudyLibraryStore library;
        using (new FileStream(list, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) library = files.OpenLibrary();
        Assert.True(library.IsEmpty);
        library.SaveNote("Deadlock", "# Deadlock\n\nWait");
        Assert.Equal(before, File.ReadAllText(list + ".unreadable"));
        // Paging is not in the new list, but its file is there.
        Assert.Equal(["Deadlock", "Paging"], files.OpenLibrary().Materials.Select(m => m.Title).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AFileThatTwoEntriesName_GoesWithTheLastOfThem()
    {
        using var files = new StudyFiles();
        files.Library.SaveNote("Paging", "# Paging\n\nFrames");
        files.Library.SaveNote("Other", "# Other\n\nx");
        var list = files.Folder("Library/materials.json");
        // The way a list copied from a Mac can end up beside this PC's own.
        File.WriteAllText(list, File.ReadAllText(list).Replace("Other.md", "Paging.md", StringComparison.Ordinal));
        File.Delete(files.Folder("Notes/Other.md"));

        var deleted = new List<string>();
        var notes = new NotesStore(files.OpenLibrary(), delete: path => { deleted.Add(Path.GetFileName(path)); File.Delete(path); });
        Assert.Equal(2, notes.List().Count);
        Assert.True(notes.Delete(notes.List()[0].Id));
        Assert.Empty(deleted);
        Assert.Equal("Frames", notes.Open(Assert.Single(notes.List()).Id)!.Text);
        Assert.True(notes.Delete(notes.List()[0].Id));
        Assert.Equal(["Paging.md"], deleted);
    }

    [Fact]
    public void FilesChangedBySync_KeepTheirEntry()
    {
        using var files = new StudyFiles();
        var library = files.Library;
        library.SaveNote("Paging", "# Paging\n\nFrames");
        library.SaveNote("Old", "# Old\n\nx");
        var paging = library.Materials.Single(m => m.Title == "Paging").Id;
        File.Move(files.Folder("Notes/Paging.md"), files.Folder("Notes/Virtual memory.md"));
        File.WriteAllText(files.Folder("Notes/Virtual memory.md"), "# Virtual memory\n\nSwapping");
        File.WriteAllText(files.Folder("Notes/New.md"), "# New\n\ny");
        File.Delete(files.Folder("Notes/Old.md"));
        var changes = 0;
        library.Changed += () => changes++;
        library.NoteFilesChanged([("Virtual memory.md", "Paging.md"), ("New.md", null)], ["Old.md"]);
        Assert.Equal(1, changes);
        Assert.Equal(["New", "Virtual memory"], library.Materials.Select(m => m.Title).Order(StringComparer.Ordinal));
        Assert.Equal("Virtual memory", library.Materials.Single(m => m.Id == paging).Title);
        Assert.Equal("Virtual memory", Assert.Single(new NotesStore(library).List("swapping")).Title);
        // Said to be gone, and written again meanwhile: it stays.
        library.NoteFilesChanged([], ["New.md"]);
        Assert.Equal(2, library.Materials.Count);
    }

    // ---- cards

    [Fact]
    public void Cards_SayHowTheirFileWasFound()
    {
        using var files = new StudyFiles();
        Assert.Equal(StoreFile.Missing, OpenPractice(files).FileAtStart);
        files.Practice.Add(Card("What is a frame?"));
        Assert.Equal(StoreFile.Read, OpenPractice(files).FileAtStart);
        using (new FileStream(CardsFile(files), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(StoreFile.OutOfReach, OpenPractice(files).FileAtStart);

        File.WriteAllText(CardsFile(files), "[{ half");
        var damaged = OpenPractice(files);
        Assert.Equal(StoreFile.Damaged, damaged.FileAtStart);
        Assert.True(damaged.TakeFromPhone([SyncCard.From(Card("From the phone"))], [], new Dictionary<string, SyncCard>()));
        Assert.Equal("[{ half", File.ReadAllText(CardsFile(files) + ".unreadable"));
        Assert.Equal("From the phone", Assert.Single(OpenPractice(files).Cards()).Front);
    }

    [Fact]
    public void CardsFromThePhone_ComeInAllAtOnceAndAreNoReview()
    {
        using var files = new StudyFiles();
        var progress = new StudyProgressStore(files.Folder("Practice"), () => StudyFiles.Today);
        var store = new PracticeStore(files.Folder("Practice"), new AnsweringModel((_, _) => ""), files.Library, progress: progress);
        var material = Guid.NewGuid();
        store.Add(Card("Kept") with { MaterialId = material, SourceLabel = "Book, page 4", Page = 4 });
        store.Add(Card("Removed"));
        var seen = Seen(store);
        var kept = seen.Values.Single(card => card.Front == "Kept");
        var removed = seen.Values.Single(card => card.Front == "Removed");

        // The same front as another card, and still a card of its own: both sides go by the id.
        Assert.True(store.TakeFromPhone([kept with { Back = "new", Reviews = 3 }, SyncCard.From(Card("Kept"))], [removed.Id], seen));
        var cards = OpenPractice(files).Cards();
        Assert.Equal(["Kept", "Kept"], cards.Select(card => card.Front));
        Assert.Equal(("new", 3, (int?)4, (Guid?)material), (cards[0].Back, cards[0].ReviewCount, cards[0].Page, cards[0].MaterialId));
        Assert.Equal(0, progress.ReviewsToday);
    }

    [Fact]
    public void ACardThatChangedMeanwhile_IsLeftAlone()
    {
        using var files = new StudyFiles();
        files.Practice.Add(Card("One"));
        files.Practice.Add(Card("Two"));
        var seen = Seen(files.Practice);
        var one = seen.Values.Single(card => card.Front == "One");
        var two = seen.Values.Single(card => card.Front == "Two");
        files.Practice.Review(Guid.Parse(two.Id), StudyRating.Good, DateTimeOffset.Now);
        Assert.False(files.Practice.TakeFromPhone([one with { Back = "phone" }, two with { Back = "phone" }], [], seen));
        Assert.False(files.Practice.TakeFromPhone([], [two.Id], seen));
        Assert.Equal(["b", "b"], files.Practice.Cards().Select(card => card.Back));
    }

    [Fact]
    public void WhatASaveLeftOut_IsWrittenBeforeSyncGoesOn()
    {
        using var files = new StudyFiles();
        files.Practice.Add(Card("One"));
        Assert.True(files.Practice.IsSaved());
        // The save went wrong: the file has the state before.
        var before = File.ReadAllText(CardsFile(files));
        files.Practice.Add(Card("Two"));
        File.WriteAllText(CardsFile(files), before);
        Assert.True(files.Practice.IsSaved());
        Assert.Equal(2, OpenPractice(files).Cards().Count);
    }

    // ---- plans and days

    [Fact]
    public async Task TicksFromThePhone_AreNoReviewHere()
    {
        using var files = new StudyFiles();
        var progress = new StudyProgressStore(files.Folder("Practice"), () => StudyFiles.Today);
        var plans = OpenPlans(files, progress);
        Assert.Equal(StoreFile.Missing, plans.FileAtStart);
        await plans.MakePlanAsync("OS", StudyFiles.Today.AddDays(10), ["Unit 1 Files", "Unit 2 Paging"], []);
        var plan = plans.Plans[0];
        var task = plan.Days[0].Tasks[0].IdOn(plan.Days[0].Key);
        var changes = 0;
        plans.Changed += () => changes++;
        plans.TakeFromPhone([new SyncAction.SetTick(SyncId.Text(plan.Id), task, true), new SyncAction.SetTick(SyncId.New(), task, true)]);
        plans.TakeFromPhone([new SyncAction.SetTick(SyncId.Text(plan.Id), task, true)]); // ticked already
        Assert.Equal(1, changes);
        Assert.Equal(0, progress.ReviewsToday);
        var reopened = OpenPlans(files);
        Assert.Equal(StoreFile.Read, reopened.FileAtStart);
        Assert.Equal(task, Assert.Single(reopened.Plans[0].DoneTaskIds));
        Assert.True(reopened.IsSaved());
        reopened.TakeFromPhone([new SyncAction.SetTick(SyncId.Text(plan.Id), task, false)]);
        Assert.Empty(OpenPlans(files).Plans[0].DoneTaskIds);
    }

    [Fact]
    public void DaysOfThePhone_CountForTheStreakAndAreNeverSaved()
    {
        using var files = new StudyFiles();
        StudyProgressStore Open() => new(files.Folder("Practice"), () => StudyFiles.Today);
        var progress = Open();
        progress.RecordReview();
        var changes = 0;
        progress.Changed += () => changes++;
        SyncDay[] phone = [new("2026-11-19", "phone001", 5, 0), new("2026-11-20", "phone001", 2, 25), new("2026-11-18", "phone001", 0, 0)];
        progress.ShowOtherDevices(phone);
        progress.ShowOtherDevices(phone.OrderBy(day => day.Day).ToArray()); // the same again
        Assert.Equal(1, changes);
        Assert.Equal((2, 2), progress.Streak);
        Assert.Equal((3, 25), (progress.ReviewsToday, progress.MinutesToday));

        progress.RecordReview();
        Assert.Equal(4, progress.ReviewsToday);
        Assert.Equal(2, progress.OwnDays.Reviews["2026-11-20"]);
        Assert.Empty(progress.OwnDays.Minutes);
        Assert.Equal((2, 1), (Open().ReviewsToday, Open().Streak.Current));
    }

    [Fact]
    public void DamagedStudyDays_AreKeptBesideTheNewFile()
    {
        using var files = new StudyFiles();
        var file = files.Folder("Practice/progress.json");
        Directory.CreateDirectory(files.Folder("Practice"));
        File.WriteAllText(file, """{"ActiveDays":null,"ReviewsByDay":null}""");
        Assert.Equal(0, new StudyProgressStore(files.Folder("Practice")).ReviewsToday);
        File.WriteAllText(file, "{ half");
        var progress = new StudyProgressStore(files.Folder("Practice"));
        progress.RecordFocus(5);
        Assert.Equal("{ half", File.ReadAllText(Assert.Single(Directory.GetFiles(files.Folder("Practice"), "progress.json.bad-*"))));
        Assert.Equal(5, new StudyProgressStore(files.Folder("Practice")).MinutesToday);
    }
}
