using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Planner;
using Thambi.Services.Library;
using Thambi.Services.Practice;

namespace Thambi.Services.Tests;

public class PlanStoreTests
{
    private sealed class ScriptedModel : IAnswerModel
    {
        public string Answer { get; set; } = "";
        public List<AnswerRequest> Requests { get; } = [];
        public Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new AnswerResult(Answer, new TokenUsage(100, 0, 0, 50)));
        }
    }

    private static readonly DateOnly Today = new(2026, 11, 20);

    private static (PlanStore Store, ScriptedModel Model, StudyLibraryStore Library) Open(TempFolder folder, DateOnly? today = null)
    {
        var library = new StudyLibraryStore(folder.File("Library"), folder.File("Notes"), new MaterialReader(), () => []);
        var model = new ScriptedModel();
        return (new PlanStore(folder.File("Practice"), model, library, new MaterialReader(), () => today ?? Today), model, library);
    }

    private static readonly string[] Units = ["Unit 1 Sorting algorithms", "Unit 2 Graph traversal", "Unit 3 Dynamic programming"];

    [Fact]
    public async Task ExamDateMustBeAfterToday()
    {
        using var folder = new TempFolder();
        var (store, _, _) = Open(folder);
        await store.MakePlanAsync("DSA", Today, Units, []);
        Assert.Empty(store.Plans);
        Assert.Equal("Choose an exam date after today.", store.ErrorText);
    }

    [Fact]
    public async Task PapersAreReadAgainAndHeavyUnitsGetQuestions()
    {
        using var folder = new TempFolder();
        var (store, model, library) = Open(folder);
        library.SaveNote("DSA paper 2023", "1. Explain merge sort algorithm with an example (16)\n2. Explain breadth first graph traversal (8)\n3. Write about dynamic programming knapsack (8)");
        library.SaveNote("DSA paper 2024", "1. Explain the merge sort algorithm in detail (16)\n2. Describe depth first graph traversal (8)");
        var papers = library.Materials.Select(m => m.Id).ToArray();

        await store.MakePlanAsync("DSA", Today.AddDays(20), Units, papers);

        var plan = Assert.Single(store.Plans);
        Assert.Null(store.ErrorText);
        Assert.Empty(model.Requests);
        var merge = plan.Questions.First(q => q.Text.Contains("merge", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, merge.AskedCount);
        Assert.Equal("Unit 1 Sorting algorithms", merge.Unit);
        Assert.Equal(20, plan.Days.Count);
        Assert.Contains(plan.Days.SelectMany(d => d.Tasks), t => t.Kind == PlanTaskKind.FullRevision);
    }

    [Fact]
    public async Task TicksSurviveARebuiltPlanAndAReopenedStore()
    {
        using var folder = new TempFolder();
        var (store, _, _) = Open(folder);
        await store.MakePlanAsync("DSA", Today.AddDays(10), Units, []);
        var plan = store.Plans[0];
        var first = plan.TasksOn(Today)[0];
        store.SetDone(plan.Id, first, Today, true);

        await store.MakePlanAsync("DSA", Today.AddDays(10), Units, []);
        var (reopened, _, _) = Open(folder);
        var again = Assert.Single(reopened.Plans);
        Assert.Equal(plan.Id, again.Id);
        Assert.Contains(first.IdOn(StudyDay.Key(Today)), again.DoneTaskIds);
        Assert.True(again.Progress.Done == 1);
        Assert.Equal(Today.AddDays(10), again.ExamDate);
        Assert.True(reopened.TodaysTasks().Single(t => t.Task == first).IsDone);
    }

    [Fact]
    public async Task FileUsesTheMacsShapes()
    {
        using var folder = new TempFolder();
        var (store, _, _) = Open(folder);
        await store.MakePlanAsync("DSA", Today.AddDays(10), Units, []);
        store.SetDone(store.Plans[0].Id, store.Plans[0].TasksOn(Today)[0], Today, true);

        var json = JsonNode.Parse(File.ReadAllText(folder.File(Path.Combine("Practice", "plans.json"))))!.AsArray()[0]!;
        Assert.NotNull(json["paperMaterialIDs"]);
        Assert.Equal("learn", json["days"]![0]!["tasks"]![0]!["kind"]!.GetValue<string>());
        Assert.StartsWith("2026-11-20|learn|", json["doneTaskIDs"]![0]!.GetValue<string>());
        Assert.Equal(json["id"]!.GetValue<string>().ToUpperInvariant(), json["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task MissedDaysCanBeCaughtUp()
    {
        using var folder = new TempFolder();
        var (store, _, _) = Open(folder);
        await store.MakePlanAsync("DSA", Today.AddDays(12), Units, []);

        var (later, _, _) = Open(folder, Today.AddDays(3));
        var plan = later.Plans[0];
        Assert.True(later.MissedCount(plan) > 0);
        later.CatchUp(plan.Id);
        var caughtUp = later.Plans[0];
        Assert.Equal(Today.AddDays(3), caughtUp.Days[0].Date);
        Assert.Equal(0, later.MissedCount(caughtUp));
    }

    [Fact]
    public async Task SortingWithAiSendsOnlyQuestionsAndUnits()
    {
        using var folder = new TempFolder();
        var (store, model, library) = Open(folder);
        library.SaveNote("Paper 2022", "1. Explain Kruskal minimum spanning tree method (16)\n2. Explain Prim minimum spanning tree method (16)");
        await store.MakePlanAsync("DSA", Today.AddDays(15), Units, library.Materials.Select(m => m.Id).ToArray());
        model.Answer = "1: 2\n2: 2";

        await store.SortQuestionsWithAiAsync(store.Plans[0].Id);

        var request = Assert.Single(model.Requests);
        Assert.Null(request.DocumentText);
        Assert.Equal(1_200, request.MaximumOutputTokens);
        Assert.Null(store.ErrorText);
    }

    [Theory]
    [InlineData("[null]", 0)]
    [InlineData("""[{"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","subject":"DSA","examDate":1e300,"units":null,"createdAt":1e300}]""", 1)]
    [InlineData("""[{"id":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","subject":"DSA","days":[null]}]""", 0)]
    public void ADamagedFile_DoesNotStopTheStart(string contents, int plans)
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("Practice"));
        File.WriteAllText(folder.File(Path.Combine("Practice", "plans.json")), contents);
        Assert.Equal(plans, Open(folder).Store.Plans.Count);
    }

    [Fact]
    public async Task CalendarHasTheExam()
    {
        using var folder = new TempFolder();
        var (store, _, _) = Open(folder);
        await store.MakePlanAsync("DSA", Today.AddDays(5), Units, []);
        var ics = store.CalendarFile(store.Plans[0]);
        Assert.Contains("SUMMARY:DSA exam", ics);
        Assert.Contains("DTSTART;VALUE=DATE:20261125", ics);
    }
}
