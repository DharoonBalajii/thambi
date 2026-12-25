using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Services.Library;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>The stores that work together, in a folder of their own.</summary>
internal sealed class StudyFiles : IDisposable
{
    private readonly TempFolder _folder = new();

    private sealed class NoModel : IAnswerModel
    {
        public Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("nothing here asks the AI");
    }

    public StudyFiles()
    {
        Library = OpenLibrary();
        Plans = new PlanStore(Folder("Practice"), new NoModel(), Library, new MaterialReader(), () => Today);
        Practice = new PracticeStore(Folder("Practice"), new NoModel(), Library);
        Settings = new SettingsStore(Folder("settings.json"));
    }

    public static readonly DateOnly Today = new(2026, 11, 20);
    public StudyLibraryStore Library { get; }
    public PlanStore Plans { get; }
    public PracticeStore Practice { get; }
    public SettingsStore Settings { get; }

    public string Folder(string name) => _folder.File(name);
    public StudyLibraryStore OpenLibrary() => new(Folder("Library"), Folder("Notes"), new MaterialReader(), () => []);
    public InsightsStore OpenInsights(Func<DateTimeOffset>? now = null) => new(Folder("Practice"), Library, Plans, now: now);
    public ConversationStore OpenConversations() => new(Folder("Conversations"), Settings);
    public void Dispose() => _folder.Dispose();
}

public class InsightsStoreTests
{
    /// <summary>Two answers as the Mac writes them. Tests/study/main.swift reads the same text.</summary>
    private const string MacAttempts = """
        [
          {"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","at":785000000.5,"subject":"OS","topic":"Unit 2 Paging","question":"What is a page fault?","expected":"The page is not in memory.","studentAnswer":"பக்கம் இல்லை","verdict":"partly","sourceLabel":"Book, page 4","wasSure":true,"isResolved":false},
          {"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3302","at":785000060,"subject":"OS","topic":"Book","question":"What is a frame?","expected":"A block of memory.","studentAnswer":"","verdict":"wrong","wasSure":false,"isResolved":true}
        ]
        """;

    [Fact]
    public async Task Answers_KeepTheirTopicAndSurviveAReopen()
    {
        using var files = new StudyFiles();
        await files.Plans.MakePlanAsync("OS", StudyFiles.Today.AddDays(10), ["Unit 1 Files", "Unit 2 Paging"], []);
        var store = files.OpenInsights();
        var changes = 0;
        store.Changed += () => changes++;
        store.Record("OS", "What is paging?", "Fixed-size blocks", "no idea", AnswerVerdict.Wrong, "Book", "Book, page 4", wasSure: true);
        store.Record("OS", "What is a zebra?", "A horse", "", AnswerVerdict.Partly, "Book");
        store.Record("DBMS", "What is a key?", "A column", "A column", AnswerVerdict.Correct);
        Assert.Equal(3, changes);

        var attempts = files.OpenInsights().Attempts;
        Assert.Equal(["Unit 2 Paging", "Book", "DBMS"], attempts.Select(a => a.Topic));
        Assert.Equal("Book, page 4", attempts[0].SourceLabel);
        Assert.True(attempts[0].WasSure);
        Assert.Equal([AnswerVerdict.Wrong, AnswerVerdict.Partly, AnswerVerdict.Correct], attempts.Select(a => a.Verdict));
        Assert.Equal(["DBMS", "OS"], store.LastPractised.Keys.Order());
    }

    [Fact]
    public void AnswersFromAMac_AreReadAndWrittenBackTheSame()
    {
        using var files = new StudyFiles();
        var file = files.Folder("Practice/attempts.json");
        Directory.CreateDirectory(files.Folder("Practice"));
        File.WriteAllText(file, MacAttempts);
        var store = files.OpenInsights();
        Assert.Equal(new DateTimeOffset(2025, 11, 16, 15, 33, 20, 500, TimeSpan.Zero), store.Attempts[0].At);
        Assert.Equal("What is a page fault?", Assert.Single(store.Mistakes()).Question);
        Assert.Null(store.Attempts[1].SourceLabel);

        File.Delete(file);
        store.Resolve(Guid.NewGuid()); // changes nothing, and saves
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(MacAttempts), JsonNode.Parse(File.ReadAllText(file))));
    }

    [Fact]
    public void AMistakePutRight_LeavesTheNotebook()
    {
        using var files = new StudyFiles();
        var store = files.OpenInsights();
        store.Record("OS", "What is paging?", "e", "s", AnswerVerdict.Wrong);
        store.Record("OS", "what is PAGING?", "e", "s", AnswerVerdict.Wrong);
        store.Record("DBMS", "What is paging?", "e", "s", AnswerVerdict.Wrong);
        Assert.Equal(2, store.Mistakes().Count);
        store.Resolve(Assert.Single(store.Mistakes("OS")).Id);
        Assert.Equal("DBMS", Assert.Single(store.Mistakes()).Subject);
        store.Forget("DBMS");
        Assert.Empty(files.OpenInsights().Mistakes());
        Assert.Equal(2, files.OpenInsights().Attempts.Count);
    }

    [Fact]
    public void ForgottenCards_CountForTheirTopic()
    {
        using var files = new StudyFiles();
        files.Library.SaveNote("Memory", "Paging splits memory into frames.");
        var note = files.Library.Materials[0].Id;
        var store = files.OpenInsights();
        StudyCard[] cards =
        [
            new() { Front = "Frame?", Back = "A block", Subject = "OS", MaterialId = note, LapseCount = 2 },
            new() { Front = "Page?", Back = "A block", Subject = "OS", MaterialId = note, LapseCount = 1 },
            new() { Front = "Lock?", Back = "A key", Subject = "OS", MaterialId = Guid.NewGuid(), LapseCount = 2 },
            new() { Front = "Fine", Back = "Known", Subject = "OS" },
        ];
        var weak = store.WeakTopics(cards);
        Assert.Equal(["Memory", "OS"], weak.Select(t => t.Topic)); // a material that is gone leaves the subject
        Assert.Equal(3, weak[0].Attempts);
        Assert.Empty(store.WeakTopics(cards, "DBMS"));
    }

    [Fact]
    public void OldestAnswers_GoPastTheLimit()
    {
        using var files = new StudyFiles();
        Directory.CreateDirectory(files.Folder("Practice"));
        var many = new JsonArray();
        for (var i = 0; i < 2_000; i++)
            many.Add((JsonNode)new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString(), ["at"] = 700_000_000 + i, ["subject"] = "OS", ["topic"] = "T", ["question"] = $"q{i}",
                ["expected"] = "e", ["studentAnswer"] = "s", ["verdict"] = "wrong", ["wasSure"] = false, ["isResolved"] = false,
            });
        File.WriteAllText(files.Folder("Practice/attempts.json"), many.ToJsonString());
        var store = files.OpenInsights();
        store.Record("OS", "newest", "e", "s", AnswerVerdict.Wrong);
        Assert.Equal(2_000, store.Attempts.Count);
        Assert.Equal("q1", store.Attempts[0].Question);
        Assert.Equal("newest", store.Attempts[^1].Question);
    }

    [Theory]
    [InlineData("{ not json", 0)]
    [InlineData("""{"id":"x"}""", 0)]
    [InlineData("""[{"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","at":1,"subject":"OS","topic":"T","question":"q","expected":"e","studentAnswer":"s","verdict":"wrong","wasSure":false,"isResolved":false}, {"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3302"}, null]""", 1)]
    [InlineData("""[{"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","at":1e300,"subject":"OS","topic":"T","question":"q","expected":"e","studentAnswer":"s","verdict":"wrong","wasSure":false,"isResolved":false}]""", 0)]
    public void DamagedFile_IsKeptBesideTheNewOne(string contents, int usable)
    {
        using var files = new StudyFiles();
        Directory.CreateDirectory(files.Folder("Practice"));
        File.WriteAllText(files.Folder("Practice/attempts.json"), contents);
        var store = files.OpenInsights();
        Assert.Equal(usable, store.Attempts.Count);
        store.Record("OS", "q", "e", "s", AnswerVerdict.Wrong);
        Assert.Equal(usable + 1, files.OpenInsights().Attempts.Count);
        Assert.Equal(contents, File.ReadAllText(Assert.Single(Directory.GetFiles(files.Folder("Practice"), "attempts.json.bad-*"))));
    }

    [Fact]
    public void FullDisk_CostsNoAnswer()
    {
        using var files = new StudyFiles();
        File.WriteAllText(files.Folder("Practice"), "a file where the folder should be");
        var store = files.OpenInsights();
        store.Record("OS", "q", "e", "s", AnswerVerdict.Wrong);
        File.Delete(files.Folder("Practice"));
        store.Record("OS", "q2", "e", "s", AnswerVerdict.Wrong);
        Assert.Equal(["q", "q2"], files.OpenInsights().Attempts.Select(a => a.Question));
    }
}

public class ConversationStoreTests
{
    /// <summary>A conversation as the Mac writes it. Tests/study/main.swift reads the same text.</summary>
    private const string MacConversation = """
        {"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","subject":"OS","createdAt":785000000,"updatedAt":785000060.25,"messages":[
          {"isStudent":true,"text":"What is a semaphore?","sources":[],"citedNumbers":[],"subject":"OS","format":5},
          {"isStudent":false,"text":"A counter [1].","sources":[{"number":1,"materialID":"3F2504E0-4F89-41D3-9A0C-0305E82C3302","materialTitle":"Book","subject":"OS","page":2,"text":"A semaphore is a counter.","score":0.5}],"citedNumbers":[1],"costRupees":0.03125,"savedNotePath":"/Users/asha/Notes/Semaphore.md","localModel":"apple"}
        ]}
        """;

    private static readonly DateTimeOffset Now = new(2026, 11, 25, 20, 0, 0, TimeSpan.Zero);

    private static SavedConversation Conversation(string question, int minutesAgo = 0) => new()
    {
        CreatedAt = Now.AddMinutes(-minutesAgo),
        UpdatedAt = Now.AddMinutes(-minutesAgo),
        Messages =
        [
            new ConversationMessage { IsStudent = true, Text = question },
            new ConversationMessage
            {
                IsStudent = false, Text = "An answer [1]", CitedNumbers = [1], Format = StudyAnswerFormat.TwoMarks, CostRupees = 0.03,
                Sources = [new StudySource(1, Guid.NewGuid(), "Book", "OS", 2, "cited", double.NaN), new StudySource(2, Guid.NewGuid(), "Book", "OS", null, "not cited", 1)],
            },
        ],
    };

    [Fact]
    public async Task Conversations_SurviveARestartWithWhatWasCited()
    {
        using var files = new StudyFiles();
        var store = files.OpenConversations();
        var asked = Conversation("What is a semaphore?");
        store.Save(asked);
        store.Save(asked with { UpdatedAt = Now.AddMinutes(1), Subject = "OS" });
        Assert.Equal(asked.Id.ToString("D").ToUpperInvariant() + ".json", Path.GetFileName(Assert.Single(Directory.GetFiles(files.Folder("Conversations")))));

        var reopened = files.OpenConversations();
        Assert.Empty(reopened.Conversations);
        await reopened.LoadAsync();
        var kept = Assert.Single(reopened.Conversations);
        Assert.Equal("OS", kept.Subject);
        Assert.Equal(Now.AddMinutes(1), kept.UpdatedAt);
        Assert.Equal("What is a semaphore?", kept.Title);
        Assert.Equal("cited", Assert.Single(kept.Messages[1].Sources).Text);
        Assert.Equal(StudyAnswerFormat.TwoMarks, kept.Messages[1].Format);
        Assert.Null(kept.Messages[0].Format);
        Assert.Equal(kept, reopened.Find(asked.Id));
    }

    [Fact]
    public async Task WhatAnAnswerWasAskedWith_IsKept_InTheMacsNames()
    {
        using var files = new StudyFiles();
        var conversation = Conversation("What is a semaphore?");
        var asked = new AskedWith(Now, "read", "sameAsQuestion", "cbf29ce484222325");
        files.OpenConversations().Save(conversation with
        {
            Messages =
            [
                conversation.Messages[0],
                conversation.Messages[1] with { AskedWith = asked },
                new ConversationMessage { IsStudent = false, Text = "96", IsSum = true },
                new ConversationMessage { IsStudent = false, Text = "Earlier", WrittenAt = Now },
            ],
        });
        var file = Assert.Single(Directory.GetFiles(files.Folder("Conversations")));
        var written = JsonNode.Parse(File.ReadAllText(file))!["messages"]!;
        Assert.Null(written[0]!["askedWith"]);
        Assert.Null(written[0]!["isSum"]);
        Assert.Equal(DataFiles.AppleSeconds(Now), written[1]!["askedWith"]!["at"]!.GetValue<double>());
        Assert.Equal("sameAsQuestion", written[1]!["askedWith"]!["language"]!.GetValue<string>());

        var store = files.OpenConversations();
        await store.LoadAsync();
        var kept = Assert.Single(store.Conversations).Messages;
        Assert.Null(kept[0].AskedWith);
        Assert.Equal(asked, kept[1].AskedWith);
        Assert.True(kept[2].IsSum);
        Assert.Equal(Now, kept[3].WrittenAt);

        // Half of it is none of it: that answer is not shown again, and the conversation still opens.
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"mode\":\"read\",", "", StringComparison.Ordinal));
        var damaged = files.OpenConversations();
        await damaged.LoadAsync();
        Assert.Null(Assert.Single(damaged.Conversations).Messages[1].AskedWith);
    }

    [Fact]
    public async Task AConversationFromAMac_IsReadAndWrittenBackTheSame()
    {
        using var files = new StudyFiles();
        var file = files.Folder("Conversations/3F2504E0-4F89-41D3-9A0C-0305E82C3301.json");
        Directory.CreateDirectory(files.Folder("Conversations"));
        File.WriteAllText(file, MacConversation);
        var store = files.OpenConversations();
        await store.LoadAsync();
        var conversation = Assert.Single(store.Conversations);
        Assert.Equal(StudyAnswerFormat.FiveMarks, conversation.Messages[0].Format);
        Assert.Equal("Book, page 2", conversation.Messages[1].Sources[0].PlaceLabel);

        File.Delete(file);
        store.Save(conversation);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(MacConversation), JsonNode.Parse(File.ReadAllText(file))));
    }

    [Fact]
    public async Task WhatIsSavedOrDeletedWhileLoading_IsNewerThanTheFiles()
    {
        using var files = new StudyFiles();
        var first = files.OpenConversations();
        var asked = Conversation("old");
        var other = Conversation("other", 5);
        first.Save(asked);
        first.Save(other);

        var store = files.OpenConversations();
        store.Save(asked with { Messages = [new ConversationMessage { IsStudent = true, Text = "new" }] });
        Assert.True(store.Delete(other.Id));
        await store.LoadAsync();
        Assert.Equal("new", Assert.Single(store.Conversations).Title);
    }

    [Fact]
    public async Task KeepingOff_KeepsNothingNew()
    {
        using var files = new StudyFiles();
        var store = files.OpenConversations();
        await store.LoadAsync();
        store.Save(new SavedConversation { Messages = [] });
        Assert.Empty(store.Conversations);
        store.Save(Conversation("kept"));
        store.SetKeeping(false);
        Assert.False(store.IsKeeping);
        store.Save(Conversation("not kept", -5));
        Assert.Equal("kept", Assert.Single(store.Conversations).Title);
        Assert.Single(Directory.GetFiles(files.Folder("Conversations")));
    }

    [Fact]
    public async Task OddFiles_AreLeftAloneUntilEverythingIsDeleted()
    {
        using var files = new StudyFiles();
        var store = files.OpenConversations();
        store.Save(Conversation("fine"));
        var folder = files.Folder("Conversations");
        var good = Directory.GetFiles(folder)[0];
        File.Copy(good, Path.Combine(folder, "copy.json"));
        File.WriteAllText(Path.Combine(folder, $"{Guid.NewGuid():D}.json"), "{ not json");
        File.WriteAllText(Path.Combine(folder, $"{Guid.NewGuid():D}.json"), "null");
        File.WriteAllText(Path.Combine(folder, "half.json.0123.tmp"), "half written");
        File.WriteAllText(Path.Combine(folder, $"{Guid.NewGuid():D}.json"), """{"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","createdAt":1e300,"updatedAt":0,"messages":[]}""");

        var reopened = files.OpenConversations();
        await reopened.LoadAsync();
        Assert.Equal("fine", Assert.Single(reopened.Conversations).Title);
        Assert.Equal(6, Directory.GetFiles(folder).Length);
        Assert.True(reopened.DeleteAll());
        Assert.Empty(reopened.Conversations);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task DeleteAll_BeforeLoading_LeavesNothingToLoad()
    {
        using var files = new StudyFiles();
        files.OpenConversations().Save(Conversation("old"));
        var store = files.OpenConversations();
        Assert.True(store.DeleteAll());
        await store.LoadAsync();
        Assert.Empty(store.Conversations);
        Assert.Empty(Directory.GetFiles(files.Folder("Conversations")));
        Assert.True(files.OpenConversations().Delete(Guid.NewGuid())); // nothing there is as good as deleted
    }

    [Fact]
    public async Task Oldest_GoPastTheLimit()
    {
        using var files = new StudyFiles();
        var store = files.OpenConversations();
        await store.LoadAsync();
        for (var i = 0; i < ConversationRules.MaximumKept + 2; i++) store.Save(Conversation($"q{i}", -i));
        Assert.Equal(ConversationRules.MaximumKept, store.Conversations.Count);
        Assert.Equal(ConversationRules.MaximumKept, Directory.GetFiles(files.Folder("Conversations")).Length);
        Assert.Equal("q2", store.Conversations[^1].Title);
    }
}

public class NotesStoreTests
{
    [Fact]
    public void ANote_KeepsItsIdWhenItIsSavedAgainAndRenamed()
    {
        using var files = new StudyFiles();
        var store = new NotesStore(files.Library);
        var id = store.Save("Paging", "Frames\rand pages")!.Value;
        Assert.Equal(id, store.Save("Paging", "Frames and pages", id));
        Assert.Equal("# Paging\n\nFrames and pages", File.ReadAllText(files.Folder("Notes/Paging.md")));

        Assert.Equal(id, store.Save("Paging: again", "Frames", id));
        Assert.Equal("Paging- again.md", Path.GetFileName(Assert.Single(Directory.GetFiles(files.Folder("Notes")))));
        var note = store.Open(id)!;
        Assert.Equal(("Paging- again", "Frames"), (note.Title, note.Text));

        var reopened = new NotesStore(files.OpenLibrary());
        Assert.Equal(id, Assert.Single(reopened.List()).Id);
        Assert.Equal("Frames", reopened.List()[0].FirstWords);
    }

    [Fact]
    public void TheSameTitleTwice_GivesTwoNotes()
    {
        using var files = new StudyFiles();
        var store = new NotesStore(files.Library);
        var first = store.Save("Paging", "one")!.Value;
        var second = store.Save("Paging", "two")!.Value;
        Assert.NotEqual(first, second);
        // Saved again under the title it was given, the second does not move on to a third name.
        Assert.Equal(second, store.Save("Paging", "two, longer", second));
        Assert.Equal(["Paging 2.md", "Paging.md"], Directory.GetFiles(files.Folder("Notes")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        Assert.Equal("one", store.Open(first)!.Text);
        Assert.Equal("two, longer", store.Open(second)!.Text);
        Assert.Equal("Untitled note", store.Open(store.Save("  ", "x")!.Value)!.Title);
    }

    [Fact]
    public async Task Notes_AreFoundByTitleAndText()
    {
        using var files = new StudyFiles();
        File.WriteAllText(files.Folder("book.txt"), "Paging in a book that is no note.");
        await files.Library.AddFilesAsync([files.Folder("book.txt")], "OS", null, CancellationToken.None);
        var store = new NotesStore(files.Library);
        store.Save("Paging", "Frames hold pages");
        store.Save("Deadlock", "Circular wait");
        Assert.Equal(2, store.List().Count);
        Assert.Equal("Paging", Assert.Single(store.List("PAGING frames")).Title);
        Assert.Equal("Deadlock", Assert.Single(store.List("wait")).Title);
        Assert.Empty(store.List("paging wait"));
    }

    [Fact]
    public void ADeletedNote_IsGoneFromTheFolderToo()
    {
        using var files = new StudyFiles();
        var store = new NotesStore(files.Library);
        var id = store.Save("Paging", "Frames")!.Value;
        var changes = 0;
        void Count() => changes++;
        store.Changed += Count;
        Assert.True(store.Delete(id));
        store.Changed -= Count;
        store.Save("Another", "x");
        Assert.Equal(1, changes);
        Assert.False(File.Exists(files.Folder("Notes/Paging.md")));
        Assert.Null(store.Open(id));
        Assert.Equal("Another", Assert.Single(store.List()).Title);
    }

    [Fact]
    public void ALibraryFromAMac_FindsItsNotesHere()
    {
        using var files = new StudyFiles();
        files.Library.SaveNote("Paging", "# Paging\n\nFrames");
        var id = files.Library.Materials[0].Id;
        var list = files.Folder("Library/materials.json");
        var materials = JsonNode.Parse(File.ReadAllText(list))!.AsArray();
        materials[0]!["sourcePath"] = "/Users/asha/Library/Application Support/Thambi/Notes/Paging.md";
        File.WriteAllText(list, materials.ToJsonString());

        var store = new NotesStore(files.OpenLibrary());
        Assert.Equal("Frames", store.Open(id)!.Text);
        Assert.Equal(id, store.Save("Paging", "Frames, longer", id));
        Assert.Single(store.List());
        Assert.Equal("# Paging\n\nFrames, longer", File.ReadAllText(Assert.Single(Directory.GetFiles(files.Folder("Notes")))));
    }

    [Fact]
    public void OnlyFilesInTheNotesFolder_AreEverTouched()
    {
        using var files = new StudyFiles();
        var outside = files.Folder("diary.md");
        File.WriteAllText(outside, "mine");
        files.Library.SaveNote("Paging", "Frames");
        var list = files.Folder("Library/materials.json");
        var materials = JsonNode.Parse(File.ReadAllText(list))!.AsArray();
        materials[0]!["sourcePath"] = outside;
        File.WriteAllText(list, materials.ToJsonString());
        File.Delete(files.Folder("Notes/Paging.md"));

        var store = new NotesStore(files.OpenLibrary());
        var id = Assert.Single(store.List()).Id;
        Assert.Null(store.Open(id));
        Assert.Null(store.Document(id));
        Assert.True(store.Delete(id));
        Assert.Equal("mine", File.ReadAllText(outside));
    }

    [Fact]
    public void ANoteThatCanNotBeWritten_SaysSo()
    {
        using var files = new StudyFiles();
        File.WriteAllText(files.Folder("Notes"), "a file where the folder should be");
        var store = new NotesStore(files.Library);
        Assert.Null(store.Save("Paging", "Frames"));
        Assert.Empty(store.List());
    }
}

public class SampleSubjectTests
{
    [Fact]
    public async Task Sample_ComesAndGoesWithEverythingMadeFromIt()
    {
        using var files = new StudyFiles();
        var insights = files.OpenInsights();
        var sample = new SampleSubject(files.Folder("Sample"), files.Library, files.Practice, files.Plans, insights);
        Assert.False(sample.IsAdded);
        Assert.True(await sample.AddAsync());
        Assert.True(await sample.AddAsync());
        Assert.True(sample.IsAdded);
        var material = Assert.Single(files.Library.Materials);
        Assert.Equal((StudySample.Subject, "Processes and scheduling"), (material.Subject, material.Title));
        var (sources, isRelevant) = await files.Library.FindSourcesAsync(StudyGuide.SampleQuestion, null, 4, CancellationToken.None);
        Assert.True(isRelevant);
        Assert.Contains("quantum", sources[0].Text);

        foreach (var subject in new[] { StudySample.Subject, "Mine" })
        {
            files.Practice.Add(new StudyCard { Front = "f", Back = "b", Subject = subject });
            await files.Plans.MakePlanAsync(subject, StudyFiles.Today.AddDays(5), ["Unit 1"], []);
            insights.Record(subject, "q", "e", "s", AnswerVerdict.Wrong);
        }
        files.Library.SaveNote("My note", "text");
        sample.Remove();
        Assert.False(sample.IsAdded);
        Assert.Equal("My note", Assert.Single(files.Library.Materials).Title);
        Assert.Equal("Mine", Assert.Single(files.Practice.Cards()).Subject);
        Assert.Equal("Mine", Assert.Single(files.Plans.Plans).Subject);
        Assert.Equal("Mine", Assert.Single(insights.Attempts).Subject);
        Assert.False(Directory.Exists(files.Folder("Sample")));
        sample.Remove(); // again: nothing left to do
    }
}
