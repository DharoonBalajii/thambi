using System.Net;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Practice;

namespace Thambi.Services.Tests;

public class SkillStoreTests
{
    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly DateTimeOffset Monday = new(2026, 11, 23, 19, 0, 0, TimeSpan.Zero);

    private static StudyLibraryStore OpenLibrary(TempFolder folder) => new(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);

    private static SkillStore Open(TempFolder folder, IAnswerModel model, StudyLibraryStore? library = null, StudyMode mode = StudyMode.Write, TimeProvider? clock = null) =>
        new(folder.File("Practice"), model, library ?? OpenLibrary(folder), () => mode, clock: clock ?? new TestClock(Monday)) { RetryDelay = TimeSpan.Zero };

    private static string SkillsFile(TempFolder folder) => folder.File(Path.Combine("Practice", "skills.json"));

    private static AnsweringModel Always(string answer) => new((_, _) => answer);

    private static StudyJob Bank(int questions) =>
        StudyJob.AnswerBank("OS", Enumerable.Range(1, questions).Select(i => $"Question number {i}").ToArray(), null, Monday)!;

    /// <summary>A model whose first answer waits until the test lets it go.</summary>
    private sealed class WaitingModel : IAnswerModel
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>False for a server that answers although it was told to stop.</summary>
        public bool HeedsStopping { get; init; } = true;

        public async Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
        {
            Asked.TrySetResult();
            if (HeedsStopping) await Release.Task.WaitAsync(cancellationToken);
            else await Release.Task;
            return new AnswerResult("late answer", new TokenUsage(1_000, 0, 0, 500));
        }
    }

    // ---------------------------------------------------------------- skills

    [Fact]
    public void ANewStudentFindsTheStartersAndChangesAreKept()
    {
        using var folder = new TempFolder();
        using var store = Open(folder, Always("x"));
        Assert.Equal(StudySkill.Starters, store.Skills);
        store.RemoveSkill(store.Skills[0].Id);
        Assert.True(store.Keep(store.Skills[0] with { Name = "Explain it to me" }));
        Assert.True(store.Keep(new StudySkill(Guid.NewGuid(), "வினா", "Ask me about {topic}")));

        using var reopened = Open(folder, Always("x"));
        Assert.Equal(store.Skills, reopened.Skills);
        Assert.Equal("Explain it to me", reopened.Skills[0].Name);
        // Someone who removed every skill does not find the starters again.
        foreach (var skill in reopened.Skills) reopened.RemoveSkill(skill.Id);
        using var emptied = Open(folder, Always("x"));
        Assert.Empty(emptied.Skills);
    }

    [Fact]
    public void ASaveThatFailsIsSaid()
    {
        using var folder = new TempFolder();
        // A file where the folder should be, so that nothing can be written.
        File.WriteAllText(folder.File("Practice"), "");
        using var store = Open(folder, Always("x"));
        Assert.True(store.Keep(new StudySkill(Guid.NewGuid(), "Mine", "Ask me about {topic}")));
        Assert.Equal("What you changed in Skills couldn't be saved. Is the disk full?", store.ErrorText);
        store.DismissError();
        Assert.Null(store.ErrorText);
    }

    [Fact]
    public void ThereIsRoomForSixtySkills()
    {
        using var folder = new TempFolder();
        using var store = Open(folder, Always("x"));
        while (store.Skills.Count < StudySkill.MaximumSkills) Assert.True(store.Keep(new StudySkill(Guid.NewGuid(), "a", "b")));
        Assert.False(store.Keep(new StudySkill(Guid.NewGuid(), "one more", "b")));
        Assert.Equal("That's 60 skills. Remove one first.", store.ErrorText);
        Assert.True(store.Keep(store.Skills[3] with { Name = "changed" })); // one of them can still be changed
        Assert.Null(store.ErrorText);
        Assert.Equal(StudySkill.MaximumSkills, store.Skills.Count);
    }

    [Fact]
    public void ASharedFileAddsWhatIsNotThereYet()
    {
        using var folder = new TempFolder();
        using var store = Open(folder, Always("x"));
        var file = folder.File("shared.json");
        File.WriteAllBytes(file, StudySkill.Exporting([new StudySkill(Guid.NewGuid(), "QUIZ ME", "other words"), new StudySkill(Guid.NewGuid(), "Past papers", "Ask me from {subject}")]));
        Assert.Equal(1, store.ImportSkills(file));
        Assert.Equal("Past papers", store.Skills[^1].Name);
        Assert.Equal(0, store.ImportSkills(file));
        Assert.Null(store.ErrorText);

        File.WriteAllText(file, "not skills");
        Assert.Equal(0, store.ImportSkills(file));
        Assert.Equal("No skills were found in that file.", store.ErrorText);
        store.DismissError();
        Assert.Null(store.ErrorText);
        Assert.Equal(0, store.ImportSkills(folder.File("gone.json")));
        Assert.NotNull(store.ErrorText);
    }

    // ---------------------------------------------------------------- the file

    [Fact]
    public void TheFileHasTheMacsShape()
    {
        using var folder = new TempFolder();
        using var store = Open(folder, Always("x"), mode: StudyMode.Read);
        store.AddRoutine(StudyRoutineParser.Parse("every weekday at 6 quiz me on physics", Monday, TimeZoneInfo.Utc)!);
        store.AddJob(Bank(1)); // in Read mode it is kept, not started

        var json = JsonNode.Parse(File.ReadAllText(SkillsFile(folder)))!;
        Assert.Equal("7A000000-0000-4000-8000-000000000001", json["skills"]![0]!["id"]!.GetValue<string>());
        var routine = json["routines"]![0]!;
        Assert.Equal("weekdays", routine["repeats"]!.GetValue<string>());
        Assert.Equal(1_080, routine["minutesOfDay"]!.GetValue<int>());
        Assert.Equal((Monday - new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds, routine["createdAt"]!.GetValue<double>());
        // The Mac refuses the whole file when one of these is missing.
        foreach (var key in new[] { "id", "request", "repeats", "weekday", "minutesOfDay", "isOn", "createdAt", "failuresInARow", "spentRupees" }) Assert.NotNull(routine[key]);
        Assert.Null(routine["lastRunAt"]);
        var job = json["jobs"]![0]!;
        Assert.Equal("answerBank", job["kind"]!.GetValue<string>());
        Assert.Equal("stopped", job["state"]!.GetValue<string>());
        foreach (var key in new[] { "id", "title", "limitRupees", "createdAt", "message" }) Assert.NotNull(job[key]);
        foreach (var key in new[] { "title", "request", "rupees", "failures" }) Assert.NotNull(job["parts"]![0]![key]);
    }

    [Fact]
    public void AFileFromTheMacOpens()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("Practice"));
        File.WriteAllText(SkillsFile(folder), """
            {"skills":[{"id":"7A000000-0000-4000-8000-000000000002","name":"Explain simply","prompt":"Explain {topic}"}],
             "routines":[{"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","request":"Summarise my notes","subject":"OS","repeats":"weekly","weekday":1,"minutesOfDay":630,"isOn":false,"createdAt":817000000.5,"lastRunAt":817100000,"failuresInARow":3,"pausedBecause":"Paused after 3 failures. Offline.","spentRupees":0.12}],
             "jobs":[{"id":"6F9619FF-8B86-D011-B42D-00C04FC964AA","kind":"revisionPack","title":"OS revision pack","subject":"OS","parts":[{"title":"Unit 1","request":"r","document":"d","result":"done","rupees":0.03,"failures":0},{"title":"Unit 2","request":"r","document":"d","rupees":0,"failures":1}],"state":"running","limitRupees":1,"createdAt":817000000,"notePath":"/Users/x/OS.md"}]}
            """);
        using var store = Open(folder, Always("x"));
        Assert.Equal("Explain simply", Assert.Single(store.Skills).Name);
        var routine = Assert.Single(store.Routines);
        Assert.Equal("Every Sunday at 10:30 am", routine.WhenText);
        Assert.Equal(2026, routine.CreatedAt.Year);
        Assert.Equal("Paused after 3 failures. Offline.", routine.PausedBecause);
        // A job cut off by quitting waits; it does not go on spending by itself.
        var job = Assert.Single(store.Jobs);
        Assert.Equal(StudyJobState.Stopped, job.State);
        Assert.Equal("Stopped when Thambi quit. It can carry on from here.", job.Message);
        Assert.Equal(1, job.DoneCount);
        Assert.Null(store.RunningJob);
    }

    [Theory]
    [InlineData("{ half a fi")]
    [InlineData("null")]
    [InlineData("""{"skills":[],"routines":[]}""")]
    [InlineData("""{"skills":[null],"routines":[],"jobs":[]}""")]
    [InlineData("""{"skills":[],"routines":[{"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","request":"r","repeats":"hourly","weekday":1,"minutesOfDay":1,"isOn":true,"createdAt":1,"failuresInARow":0,"spentRupees":0}],"jobs":[]}""")]
    [InlineData("""{"skills":[],"routines":[{"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","request":"r","repeats":"daily","weekday":1,"minutesOfDay":1,"isOn":true,"createdAt":1e300,"failuresInARow":0,"spentRupees":0}],"jobs":[]}""")]
    public void AnUnreadableFileIsKeptBesideTheNewOne(string contents)
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("Practice"));
        File.WriteAllText(SkillsFile(folder), contents);
        using var store = Open(folder, Always("x"));
        Assert.Equal(7, store.Skills.Count);
        Assert.Equal(contents, File.ReadAllText(SkillsFile(folder))); // looking changes nothing
        store.RemoveSkill(store.Skills[0].Id);
        var aside = Assert.Single(Directory.GetFiles(folder.File("Practice"), "skills.json.bad-*"));
        Assert.Equal(contents, File.ReadAllText(aside));
        using var reopened = Open(folder, Always("x"));
        Assert.Equal(6, reopened.Skills.Count);
        Assert.Empty(Directory.GetFiles(folder.File("Practice"), "*.tmp"));
    }

    // ---------------------------------------------------------------- routines

    private static StudyRoutine Evening(string request = "Summarise today's notes") =>
        new() { Request = request, Repeats = RoutineRepeats.Daily, MinutesOfDay = 19 * 60, CreatedAt = Monday.AddHours(-9) };

    [Fact]
    public async Task ADueRoutineRunsOnceAndItsAnswerIsANote()
    {
        using var folder = new TempFolder();
        var library = OpenLibrary(folder);
        library.SaveNote("Paging", "Paging splits memory into frames of a fixed size.");
        var model = Always("Memory is split into frames [1][7].");
        var clock = new TestClock(Monday.AddMinutes(-1));
        using var store = Open(folder, model, library, clock: clock);
        Assert.True(store.AddRoutine(Evening("Summarise paging and memory frames")));

        await store.RunDueRoutineAsync();
        Assert.Empty(model.Requests); // not before its time

        clock.Now = Monday;
        await store.RunDueRoutineAsync();
        await store.RunDueRoutineAsync(); // a minute later
        var request = Assert.Single(model.Requests);
        Assert.Contains("Paging splits memory", request.PassagesText);
        Assert.Equal(1_200, request.MaximumOutputTokens);
        var note = await File.ReadAllTextAsync(folder.File(Path.Combine("Notes", "Summarise paging and memory frames, 23 Nov 2026.md")));
        Assert.Equal("# Summarise paging and memory frames, 23 Nov 2026\n\nMemory is split into frames [1].\n\nSources: [1] Paging.", note);
        var routine = Assert.Single(store.Routines);
        Assert.True(routine.SpentRupees > 0);
        Assert.Equal(0, routine.FailuresInARow);
        Assert.Null(store.RunningRoutineId);
        using var reopened = Open(folder, model, library, clock: clock);
        await reopened.RunDueRoutineAsync(); // nor after a restart
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task ARoutineThatKeepsFailingPausesAndSaysWhy()
    {
        using var folder = new TempFolder();
        var clock = new TestClock(Monday);
        using var store = Open(folder, new AnsweringModel((_, _) => throw new CloudAnswerException(HttpStatusCode.TooManyRequests, "Today's limit is used up.")), clock: clock);
        var routine = Evening();
        store.AddRoutine(routine);
        for (var day = 0; day < 5; day++)
        {
            clock.Now = Monday.AddDays(day);
            await store.RunDueRoutineAsync();
        }
        var paused = Assert.Single(store.Routines);
        Assert.False(paused.IsOn);
        Assert.Equal("Paused after 3 failures. Today's limit is used up.", paused.PausedBecause);
        Assert.False(Directory.Exists(folder.File("Notes")));
        store.TurnRoutine(routine.Id, on: true);
        Assert.True(Assert.Single(store.Routines).IsOn);
        Assert.Null(store.Routines[0].PausedBecause);
    }

    [Fact]
    public async Task OnlyWriteModeLetsARoutineWrite()
    {
        using var folder = new TempFolder();
        var model = Always("x");
        using var store = Open(folder, model, mode: StudyMode.Restricted);
        var routine = Evening();
        store.AddRoutine(routine);
        for (var i = 0; i < 3; i++) await store.RunRoutineAsync(routine.Id);
        Assert.Empty(model.Requests);
        Assert.Equal("Paused after 3 failures. Study mode doesn't let Thambi write. Choose Write in Settings.", store.Routines[0].PausedBecause);
    }

    [Fact]
    public void ThereIsRoomForTenRoutines()
    {
        using var folder = new TempFolder();
        using var store = Open(folder, Always("x"));
        for (var i = 0; i < StudyRoutine.MaximumRoutines; i++) Assert.True(store.AddRoutine(Evening()));
        Assert.False(store.AddRoutine(Evening()));
        Assert.Equal("That's 10 routines. Remove one first.", store.ErrorText);
        store.RemoveRoutine(store.Routines[0].Id);
        Assert.True(store.AddRoutine(Evening()));
        Assert.Null(store.ErrorText);
    }

    // ---------------------------------------------------------------- longer jobs

    [Fact]
    public async Task ARevisionPackBecomesOneNote()
    {
        using var folder = new TempFolder();
        var library = OpenLibrary(folder);
        var file = folder.File("Unit 1.txt");
        await File.WriteAllTextAsync(file, string.Concat(Enumerable.Repeat("A process is a program being run by the operating system. ", 300)));
        await library.AddFilesAsync([file], "OS", null, CancellationToken.None);
        library.SaveNote("Mine", "The student's own note is not packed into a revision pack again.");
        var model = new AnsweringModel((_, number) => $"notes of part {number}");
        using var store = Open(folder, model, library);
        Assert.Null(store.PrepareRevisionPack("Physics"));
        Assert.Null(store.PrepareRevisionPack("Notes"));
        var pack = store.PrepareRevisionPack("OS")!;
        Assert.True(pack.Parts.Count > 1);
        Assert.Empty(model.Requests); // looking at the cost is free

        store.AddJob(pack);
        await store.JobWork;
        var done = Assert.Single(store.Jobs);
        Assert.Equal(StudyJobState.Finished, done.State);
        Assert.Null(done.Message);
        Assert.Null(store.RunningJob);
        Assert.Equal(pack.Parts.Count, model.Requests.Count);
        Assert.All(model.Requests, request =>
        {
            Assert.Equal(StudyJob.RevisionRequest, request.UserPrompt);
            Assert.Contains("<material>", request.PassagesText);
            Assert.Equal(StudyJob.OutputTokensPerPart, request.MaximumOutputTokens);
        });
        Assert.Equal(done.Markdown, await File.ReadAllTextAsync(done.NotePath!));
        Assert.Contains("notes of part 2", done.Markdown);
        // Finished is finished.
        store.StartJob(done.Id);
        await store.JobWork;
        Assert.Equal(pack.Parts.Count, model.Requests.Count);
    }

    [Fact]
    public async Task ThreeFailuresInARowEndItAndCarryingOnFinishesTheSameNote()
    {
        using var folder = new TempFolder();
        var library = OpenLibrary(folder);
        var isOffline = false;
        var model = new AnsweringModel((_, number) =>
        {
            if (number == 2) isOffline = true;
            return isOffline ? throw new HttpRequestException() : $"answer {number}";
        });
        using var store = Open(folder, model, library);
        store.AddJob(Bank(5));
        await store.JobWork;
        var failed = Assert.Single(store.Jobs);
        Assert.Equal(StudyJobState.Failed, failed.State);
        Assert.Equal("Couldn't reach the AI service. Check your internet and try again. It can carry on from here.", failed.Message);
        Assert.Equal(1, failed.DoneCount);
        Assert.Equal(4, model.Requests.Count);
        Assert.Contains("## Not done", await File.ReadAllTextAsync(failed.NotePath!));

        // The student looks at the state after a restart and carries on.
        using var reopened = Open(folder, Always("later answer"), library);
        reopened.StartJob(failed.Id);
        await reopened.JobWork;
        var finished = Assert.Single(reopened.Jobs);
        Assert.Equal(StudyJobState.Finished, finished.State);
        Assert.Equal(failed.NotePath, finished.NotePath); // the note grew, there is no second one
        Assert.Single(Directory.GetFiles(folder.File("Notes")));
        var note = await File.ReadAllTextAsync(finished.NotePath!);
        Assert.Contains("answer 1", note);
        Assert.DoesNotContain("## Not done", note);
    }

    [Fact]
    public async Task APartThatCannotBeDoneIsNamed()
    {
        using var folder = new TempFolder();
        using var store = Open(folder, new AnsweringModel((request, _) => request.UserPrompt == "Question number 2" ? "  " : "answer"));
        store.AddJob(Bank(3));
        await store.JobWork;
        var job = Assert.Single(store.Jobs);
        Assert.Equal(StudyJobState.Failed, job.State);
        Assert.Equal("1 of 3 parts couldn't be done. Carry on tries them again.", job.Message);
        Assert.Contains("These parts were not finished: Question number 2.", await File.ReadAllTextAsync(job.NotePath!));
    }

    [Fact]
    public async Task ItStopsAtItsLimitAndCarryingOnRaisesIt()
    {
        using var folder = new TempFolder();
        var model = Always("answer");
        using var store = Open(folder, model);
        // One answer of this model costs about ₹0.03.
        var one = StudyCost.Rupees(1_000, 0, 0, 500);
        store.AddJob(Bank(5) with { LimitRupees = one * 2.5 });
        await store.JobWork;
        var stopped = Assert.Single(store.Jobs);
        Assert.Equal(StudyJobState.Stopped, stopped.State);
        Assert.StartsWith("Stopped at its limit of ₹", stopped.Message);
        Assert.Equal(2, stopped.DoneCount);
        Assert.True(stopped.SpentRupees <= stopped.LimitRupees);

        store.StartJob(stopped.Id);
        await store.JobWork;
        var finished = Assert.Single(store.Jobs);
        Assert.Equal(StudyJobState.Finished, finished.State);
        Assert.Equal(1, finished.LimitRupees);
        Assert.Equal(5, model.Requests.Count); // nothing is asked twice
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppingKeepsALateAnswerOut(bool heedsStopping)
    {
        using var folder = new TempFolder();
        var model = new WaitingModel { HeedsStopping = heedsStopping };
        using var store = Open(folder, model);
        store.AddJob(Bank(2));
        await model.Asked.Task;
        var id = store.RunningJob!.Id;
        var work = store.JobWork;
        await store.StopJob(id);
        model.Release.TrySetResult();
        await work;
        var job = Assert.Single(store.Jobs);
        Assert.Equal(StudyJobState.Stopped, job.State);
        Assert.Equal("Stopped. It can carry on from here.", job.Message);
        Assert.Equal(0, job.DoneCount);
        Assert.Null(job.NotePath); // nothing is done, so there is nothing to note
        await store.RemoveJob(id);
        Assert.Empty(store.Jobs);
    }

    [Fact]
    public async Task OneJobAtATimeAndOldFinishedOnesGo()
    {
        using var folder = new TempFolder();
        var model = new WaitingModel();
        using var store = Open(folder, model);
        store.AddJob(Bank(1));
        await model.Asked.Task;
        store.AddJob(Bank(1) with { Title = "second" });
        Assert.Equal([StudyJobState.Ready, StudyJobState.Running], store.Jobs.Select(job => job.State));
        model.Release.TrySetResult();
        await store.JobWork;
        for (var i = 0; i < 25; i++)
        {
            store.AddJob(Bank(1));
            await store.JobWork;
        }
        Assert.Equal(SkillStore.MaximumJobs, store.Jobs.Count);
        Assert.Contains(store.Jobs, job => job.Title == "second"); // one that is still to be done stays
    }

    [Fact]
    public async Task NothingIsWrittenOnceThambiCloses()
    {
        using var folder = new TempFolder();
        var model = new WaitingModel { HeedsStopping = false };
        var store = Open(folder, model);
        store.AddJob(Bank(1));
        await model.Asked.Task;
        store.Dispose();
        Directory.Delete(folder.File("Practice"), recursive: true); // "Erase everything"
        model.Release.TrySetResult();
        await store.JobWork;
        store.RemoveSkill(store.Skills[0].Id);
        store.StartRoutines();
        Assert.False(Directory.Exists(folder.File("Practice")));
        Assert.False(Directory.Exists(folder.File("Notes")));
    }
}
