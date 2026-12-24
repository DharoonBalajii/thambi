using System.Text;
using System.Text.Json;
using Thambi.Core.Planner;
using Thambi.Core.Sync;

namespace Thambi.Core.Tests;

/// <summary>
/// Every case of Tests/fixtures/sync/planner.json, played step by step as in Tests/sync/main.swift. The
/// state file at the end has to be the Mac's, letter by letter.
/// </summary>
public class SyncPlannerTests
{
    private const string Device = "k3v9x2ab";
    private static readonly JsonElement Fixture = SyncFixture.Read("planner");

    public static TheoryData<string> Cases()
    {
        var names = new TheoryData<string>();
        foreach (var scenario in Fixture.Rows("cases")) names.Add(scenario.Text("name")!);
        return names;
    }

    /// <summary>"@name" stands for a text in the file's "texts".</summary>
    private static string? Text(string? value) => value is ['@', .. var name] ? Fixture.GetProperty("texts").Text(name) ?? throw new KeyNotFoundException(name) : value;

    private static List<T>? Part<T>(JsonElement local, string name, Func<JsonElement, T> read) => local.TryGetProperty(name, out _) ? local.Rows(name).Select(read).ToList() : null;

    private static SyncSnapshot Snapshot(JsonElement local) => new()
    {
        Cards = Part(local, "cards", card => SyncCard.Decode(card.Text("id")!, Text(card.Text("body"))!)!),
        Notes = Part(local, "notes", note => new SyncNote(note.Text("title")!, Text(note.Text("text"))!, note.Time("modified"), note.Flag("editing"))),
        Plans = Part(local, "plans", plan => SyncLocalPlan.From(Guid.Parse(plan.Text("id")!), plan.Text("subject")!, plan.Text("exam_date")!, Strings(plan, "units"),
            plan.Rows("days").Select(day => new SyncPlanDay(day.Text("day")!, Strings(day, "tasks").Select(Task).ToList())).ToList(), [], Strings(plan, "done"), SyncTime.Date(plan.Time("created")))!),
        Days = local.Rows("days").Select(day => new SyncDay(day.Text("day")!, Device, day.Int("reviews")!.Value, day.Int("minutes")!.Value)).ToList(),
    };

    private static List<string> Strings(JsonElement value, string name) => value.Rows(name).Select(text => text.GetString()!).ToList();

    private static PlanTask Task(string text)
    {
        var parts = text.Split('|');
        return new PlanTask(PlanTask.KindFromRaw(parts[0])!.Value, parts.Length > 1 ? parts[1] : null);
    }

    private static SyncItem Item(JsonElement value)
    {
        var (kind, id) = SyncItem.Parts(value.Text("key")!)!.Value;
        return new SyncItem(kind, id, value.Time("at"), Text(value.Text("body")), value.Int("rev") ?? 0);
    }

    private static string[] Written(SyncItem item) => [item.Key, SyncTime.Text(item.UpdatedAt), item.Body ?? "deleted"];

    private static string[] Written(SyncAction action) => action switch
    {
        SyncAction.PutCard put => ["put_card", put.Card.Id, put.Card.Encode()],
        SyncAction.RemoveCard remove => ["remove_card", remove.Id],
        SyncAction.SetTick tick => ["tick", tick.Plan, tick.TaskId, tick.Done ? "true" : "false"],
        SyncAction.WriteNote note => ["write_note", note.Title, note.Text, note.Replacing ?? ""],
        SyncAction.KeepCopy copy => ["keep_copy", copy.Title, copy.Text],
        SyncAction.TrashNote trash => ["trash_note", trash.Title],
        SyncAction.TakeScan take => ["take_scan", take.Scan.Id, take.Scan.Title, take.Scan.Subject ?? "", string.Join(",", take.Scan.Pages.Select(page => page.Length))],
        _ => [action.ToString()],
    };

    private static void Same(JsonElement step, string name, IEnumerable<string[]> found, string what)
    {
        var expected = step.Rows(name).Select(row => string.Join(" | ", row.EnumerateArray().Select(text => Text(text.GetString())))).ToList();
        var written = found.Select(row => string.Join(" | ", row)).ToList();
        Assert.True(expected.SequenceEqual(written), $"{what}\nexpected {string.Join("\n         ", expected)}\nfound    {string.Join("\n         ", written)}");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void DecidesLikeTheMac(string name)
    {
        var scenario = Fixture.Rows("cases").Single(row => row.Text("name") == name);
        var state = new SyncState(Device);
        var local = new SyncSnapshot();
        var sending = new SyncSending(state, []);
        var ids = 0;
        string NewId() => $"note-{++ids}";
        var number = 0;
        foreach (var step in scenario.Rows("steps"))
        {
            var kind = step.Text("do");
            var what = $"step {++number}, {kind}";
            var now = step.TryGetProperty("now", out _) ? step.Time("now") : 0;
            if (step.TryGetProperty("local", out var here)) local = Snapshot(here);
            var before = state.Encode();
            var given = state;
            switch (kind)
            {
                case "changes":
                    sending = SyncPlanner.Changes(local, state, now, step.Flag("after_fetch"), NewId);
                    state = sending.State;
                    Same(step, "send", sending.Left.Select(item => Written(item)), what);
                    break;
                case "answer":
                    given = sending.State;
                    before = given.Encode();
                    var results = step.Rows("results").Select(result => new SyncResult(result.Text("key")!, SyncResult.StatusFromName(result.Text("status")!)!.Value, result.Int("rev") ?? 0,
                        result.TryGetProperty("current", out var current) ? Item(current) : null)).ToList();
                    (sending, var done) = SyncPlanner.Sent(sending.NextBatch, new SyncPushReply(0, 1, results), sending, local, now, NewId);
                    state = sending.State;
                    Same(step, "actions", done.Select(action => Written(action)), what);
                    Assert.Equal(Strings(step, "left"), sending.Left.Select(item => item.Key));
                    break;
                case "fetch":
                    var since = step.Int("since") ?? state.FetchFrom;
                    Assert.True(since == state.FetchFrom || step.TryGetProperty("is_next", out _), $"{what} starts at {state.FetchFrom}");
                    var reply = new SyncPullReply(step.Int("rev")!.Value, step.Flag("more"), step.Int("epoch") ?? 1, step.Int("used"), null, step.Rows("items").Select(Item).ToList());
                    var page = SyncPlanner.Apply(reply, since, state, local, now, NewId);
                    state = page.State;
                    Same(step, "actions", page.Actions.Select(action => Written(action)), what);
                    Assert.Equal(step.Int("next"), page.Next);
                    Assert.Equal(step.Flag("deleted_elsewhere"), page.WasDeletedElsewhere);
                    break;
                case "scan_done":
                    state = SyncPlanner.ScanDone(step.Text("scan")!, state, now);
                    break;
                case "withdraw":
                    state = SyncPlanner.Withdraw(SyncGroups.FromName(step.Text("group")!)!.Value, state, now);
                    break;
                case "try_again":
                    state = SyncPlanner.TryAgain(state);
                    break;
                case "lose_state":
                    state = new SyncState(Device);
                    break;
                default:
                    Assert.Fail($"{what} is not a step");
                    break;
            }
            // The state that was handed in is still the one to go back to when an action fails.
            Assert.Equal(before, given.Encode());
            if (step.TryGetProperty("not_sent", out var notSent))
                Assert.Equal(notSent.EnumerateObject().ToDictionary(reason => reason.Name, reason => reason.Value.GetInt32()),
                    state.NotSent.ToDictionary(reason => SyncState.RefusalName(reason.Key), reason => reason.Value));
            // Between two steps the app may be closed: what was saved is all there is.
            if (step.TryGetProperty("more", out _) || step.TryGetProperty("next", out _)) continue;
            var read = SyncState.Decode(state.Encode());
            Assert.NotNull(read);
            Assert.Equal(state.Encode(), read.Encode());
            state = read;
        }
        Assert.Equal(scenario.Text("state"), state.Encode());
    }

    [Fact]
    public void ADamagedStateFile_StartsAgain()
    {
        var whole = new SyncState(Device, 3).Encode();
        foreach (var text in new[] { "", "{", "[]", """{"v":2}""", """{"v":1,"device":"k3v9x2ab"}""", whole.Replace("\"items\":{}", "\"items\":{\"card/a\":{\"hash\":5}}", StringComparison.Ordinal) })
            Assert.Null(SyncState.Decode(text));
        Assert.Equal(whole, SyncState.Decode(whole)?.Encode());
    }

    [Fact]
    public void Pushes_AreCutToWhatTheServerTakes()
    {
        var cards = Enumerable.Range(0, 450).Select(number => new SyncCard { Id = SyncId.New(), Front = $"Front {number}", Back = new string('b', 4000) }).ToList();
        var library = new SyncSnapshot { Cards = cards };
        var full = SyncPlanner.Changes(library, new SyncState(Device), 5000, afterFetch: false);
        Assert.Empty(full.Left);
        full = SyncPlanner.Changes(library, full.State, 5000, afterFetch: true);
        Assert.Equal(450, full.Left.Count);
        var first = full.NextBatch;
        Assert.Equal(200, first.Count);

        // What got no answer goes again.
        var (half, _) = SyncPlanner.Sent(first, new SyncPushReply(100, 1, first.Take(100).Select(item => new SyncResult(item.Key, SyncStatus.Ok, 1)).ToList()), full, library, 5000);
        Assert.Equal(350, half.Left.Count);
        Assert.Equal(first[100], half.NextBatch[0]);
        // An empty answer does not go round in circles, and nothing counts as sent.
        var (silent, _) = SyncPlanner.Sent(first, new SyncPushReply(100, 1, []), full, library, 5000);
        Assert.Equal(250, silent.Left.Count);
        Assert.All(silent.State.Items.Values, mark => Assert.NotNull(mark.Change));

        var notes = Enumerable.Range(0, 8).Select(number => new SyncNote($"Note {number}", new string('x', 250_000 + number), 1000)).Append(new SyncNote("Too long", new string('x', 300_000), 1000)).ToList();
        var folder = new SyncSnapshot { Notes = notes };
        var heavy = SyncPlanner.Changes(folder, SyncPlanner.Changes(folder, new SyncState(Device), 5000, afterFetch: false).State, 5000, afterFetch: true);
        Assert.Equal(8, heavy.Left.Count);
        Assert.Equal(4, heavy.NextBatch.Count);
        Assert.Equal(1, heavy.State.NotSent[SyncRefusal.Size]);
        Assert.InRange(Encoding.UTF8.GetByteCount(SyncItem.Push(heavy.NextBatch, 1)), 1, SyncLimits.BytesPerPush + 100);
    }
}
