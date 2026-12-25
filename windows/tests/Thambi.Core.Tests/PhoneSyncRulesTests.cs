using System.Text.Json;
using Thambi.Core.Sync;

namespace Thambi.Core.Tests;

public class PhoneSyncRulesTests
{
    private const long Now = 1_790_000_000_000;
    private static readonly string Card = SyncItem.KeyOf(SyncKind.Card, "3f2504e0-4f89-41d3-9a0c-0305e82c3301");
    private static readonly string Plan = SyncItem.KeyOf(SyncKind.Plan, "3f2504e0-4f89-41d3-9a0c-0305e82c3302");
    private static readonly string Note = SyncItem.KeyOf(SyncKind.Document, "3f2504e0-4f89-41d3-9a0c-0305e82c3303");
    private static readonly HashSet<string> Nothing = [];

    /// <summary>A card, a plan and the note "Paging" that both sides have.</summary>
    private static SyncState Met()
    {
        var state = new SyncState("abcd1234", 3) { Rev = 40 };
        foreach (var group in SyncGroups.All) state.Groups[group] = SyncProgress.Met;
        foreach (var key in new[] { Card, Plan, Note }) state.Items[key] = new SyncMark { Hash = "h", UpdatedAt = Now, Rev = 7 };
        state.Notes["3f2504e0-4f89-41d3-9a0c-0305e82c3303"] = "Paging";
        return state;
    }

    // ---- the table both computers read (Tests/fixtures/sync/desktop.json)

    private static readonly JsonElement Table = SyncFixture.Read("desktop");

    /// <summary>The two names that differ between the computers.</summary>
    private static string Here(string text) => text.Replace("{computer}", "PC", StringComparison.Ordinal).Replace("{trash}", "Recycle Bin", StringComparison.Ordinal);

    private static long? Moment(JsonElement row, string name) => row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : null;

    /// <summary>"sign_in_again" for SignInAgain.</summary>
    private static string Snake<T>(T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName($"{value}");
    private static T Named<T>(string name) where T : struct, Enum => Enum.GetValues<T>().Single(value => Snake(value) == name);

    [Fact]
    public void WhenItRuns_AndWhatAnAnswerMeans()
    {
        foreach (var row in Table.Rows("due"))
            Assert.True(PhoneSyncRules.IsDue(Named<PhoneSyncReason>(row.Text("reason")!), Moment(row, "last"), Moment(row, "now")!.Value) == row.Flag("due"), row.GetRawText());
        foreach (var row in Table.Rows("answers"))
        {
            PhoneSyncProblem? expected = row.Text("problem") is { } name ? Named<PhoneSyncProblem>(name) : null;
            Assert.True(PhoneSyncRules.ProblemOf(row.Int("status")!.Value, row.Text("type")) == expected, row.GetRawText());
        }
        Assert.Equal(Table.Rows("turns_off").Select(name => name.GetString()), Enum.GetValues<PhoneSyncProblem>().Where(PhoneSyncRules.TurnsOff).Select(problem => Snake(problem)));
        foreach (var row in Table.Rows("accounts"))
            Assert.True(PhoneSyncRules.IsSameAccount(row.Text("saved"), row.Text("now")!) == row.Flag("same"), row.GetRawText());
        foreach (var row in Table.Rows("behind"))
        {
            var reply = new SyncPullReply(row.Int("rev")!.Value, row.Flag("more"), 1, null, null, []);
            Assert.True(PhoneSyncRules.ServerIsBehind(reply, new SyncState("k3v9x2ab", 1) { Rev = 9 }) == row.Flag("behind"), row.GetRawText());
        }
        foreach (var row in Table.Rows("has_work"))
        {
            var edited = row.Rows("edited").Select(title => title.GetString()!).ToHashSet();
            Assert.True(PhoneSyncRules.HasWork(SyncState.Decode(row.Text("state")!)!, edited) == row.Flag("work"), row.Text("about"));
        }
    }

    [Fact]
    public void LostFiles_AreForgottenAndNothingElse()
    {
        foreach (var row in Table.Rows("lost"))
        {
            var state = new SyncState("k3v9x2ab", 1);
            foreach (var group in SyncGroups.All) state.Groups[group] = SyncProgress.Met;
            foreach (var key in row.Rows("items")) state.Items[key.GetString()!] = new SyncMark { Hash = "a" };
            state.Notes["5f2504e0-4f89-41d3-9a0c-0305e82c3302"] = "Cells";
            var lost = PhoneSyncRules.LostKinds(state, row.Flag("cards_read"), row.Flag("plans_read"), row.Flag("notes_folder"));
            Assert.True(lost.SetEquals(row.Rows("lost").Select(name => SyncGroups.FromName(name.GetString()!)!.Value)), row.GetRawText());
            var after = PhoneSyncRules.Forgetting(lost, state);
            var rest = state.Items.Keys.Where(key => SyncGroups.OfKey(key) is not { } group || !lost.Contains(group));
            Assert.Equal(rest.Order(StringComparer.Ordinal), after.Items.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(lost.Contains(SyncGroup.Notes), after.Notes.Count == 0);
            Assert.All(lost, group => Assert.Null(after.ProgressOf(group)));
        }
    }

    [Fact]
    public void TheWords_AreTheSameOnBothComputers()
    {
        foreach (var row in Table.Rows("last_synced")) Assert.Equal(row.Text("text"), PhoneSyncWords.LastSynced(Moment(row, "last"), Moment(row, "now")!.Value));
        foreach (var row in Table.Rows("space")) Assert.Equal(row.Text("text"), PhoneSyncWords.Space(row.Int("used")!.Value, row.Int("limit")!.Value));
        foreach (var row in Table.Rows("not_sent"))
        {
            var counts = row.GetProperty("counts").EnumerateObject().ToDictionary(count => Named<SyncRefusal>(count.Name), count => count.Value.GetInt32());
            Assert.Equal(row.Rows("lines").Select(line => Here(line.GetString()!)), PhoneSyncWords.NotSent(counts));
        }
        foreach (var row in Table.Rows("confirm")) Assert.True(PhoneSyncRules.IsConfirmed(row.Text("typed")!) == row.Flag("ok"), row.GetRawText());

        var own = new Dictionary<string, string>
        {
            ["title"] = PhoneSyncWords.Title, ["off_before"] = PhoneSyncWords.OffBefore, ["off_again"] = PhoneSyncWords.OffAgain,
            ["leaving"] = PhoneSyncWords.Leaving, ["sheet_title"] = PhoneSyncWords.SheetTitle, ["sheet_ends_private_mode"] = PhoneSyncWords.SheetEndsPrivateMode,
            ["sheet_end"] = PhoneSyncWords.SheetEnd, ["sheet_turn_on"] = PhoneSyncWords.SheetTurnOn, ["sheet_cancel"] = PhoneSyncWords.SheetCancel,
            ["syncing"] = PhoneSyncWords.Syncing, ["sync_now"] = PhoneSyncWords.SyncNow, ["space_title"] = PhoneSyncWords.SpaceTitle,
            ["scan_unreadable"] = PhoneSyncWords.ScanUnreadable, ["stop_only"] = PhoneSyncWords.StopOnly, ["stop_and_delete"] = PhoneSyncWords.StopAndDelete, ["cancel"] = PhoneSyncWords.Cancel,
            ["delete_data"] = PhoneSyncWords.DeleteData, ["delete_data_title"] = PhoneSyncWords.DeleteDataTitle, ["delete_data_text"] = PhoneSyncWords.DeleteDataText,
            ["delete_data_done"] = PhoneSyncWords.DeleteDataDone, ["delete_account"] = PhoneSyncWords.DeleteAccount, ["delete_account_title"] = PhoneSyncWords.DeleteAccountTitle,
            ["delete_account_goes"] = PhoneSyncWords.DeleteAccountGoes, ["delete_account_stays"] = PhoneSyncWords.DeleteAccountStays, ["delete_account_end"] = PhoneSyncWords.DeleteAccountEnd,
            ["delete_account_prompt"] = PhoneSyncWords.DeleteAccountPrompt, ["delete_account_done"] = PhoneSyncWords.DeleteAccountDone, ["sign_in_kept"] = PhoneSyncWords.SignInKept,
            ["deleting_failed"] = PhoneSyncWords.DeletingFailed(PhoneSyncProblem.Offline), ["deleting_failed_sign_in"] = PhoneSyncWords.DeletingFailed(PhoneSyncProblem.SignInAgain),
            ["deleting_failed_not_saved"] = PhoneSyncWords.DeletingFailed(PhoneSyncProblem.NotSaved),
            ["note_deletion"] = PhoneSyncWords.NoteDeletion(false), ["note_deletion_sent"] = PhoneSyncWords.NoteDeletion(true), ["erasing_keeps"] = PhoneSyncWords.ErasingKeeps,
        };
        foreach (var kind in SyncGroups.All)
        {
            own[kind.Name()] = PhoneSyncWords.TitleOf(kind);
            own[kind.Name() + "_detail"] = PhoneSyncWords.DetailOf(kind);
            own[$"stop_{kind.Name()}_title"] = PhoneSyncWords.StopTitle(kind);
            own["stop_" + kind.Name()] = PhoneSyncWords.StopText(kind);
        }
        foreach (var problem in Enum.GetValues<PhoneSyncProblem>()) own[Snake(problem)] = PhoneSyncWords.TextOf(problem);

        var words = Table.GetProperty("words");
        Assert.Equal(words.Rows("sheet_points").Select(point => Here(point.GetString()!)), PhoneSyncWords.SheetPoints);
        var expected = words.EnumerateObject().Where(word => word.Name != "sheet_points").ToDictionary(word => word.Name, word => Here(word.Value.GetString()!));
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), own.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, text) in expected) Assert.Equal(text, own[name]);
        Assert.All(own.Values.Concat(PhoneSyncWords.SheetPoints), text => Assert.DoesNotMatch(@"\bMac\b|Trash|!|\u2014|  ", text));
    }

    // ---- a few more of Windows

    [Fact]
    public void AChange_ConnectsOnlyWhenThereIsSomethingToSend()
    {
        Assert.False(PhoneSyncRules.HasWork(Met(), Nothing));

        var changed = Met();
        changed.Items[Card] = changed.Items[Card] with { Change = new SyncChange("new", Now) };
        Assert.True(PhoneSyncRules.HasWork(changed, Nothing));
        changed.Groups.Remove(SyncGroup.Cards); // switched off
        Assert.False(PhoneSyncRules.HasWork(changed, Nothing));

        var refused = Met();
        refused.Items[Card] = refused.Items[Card] with { Change = new SyncChange("new", Now, SyncRefusal.Space) };
        Assert.False(PhoneSyncRules.HasWork(refused, Nothing));

        var leaving = Met();
        leaving.Groups[SyncGroup.Cards] = SyncProgress.Leaving;
        Assert.True(PhoneSyncRules.HasWork(leaving, Nothing));

        var waiting = Met();
        waiting.Waiting[Note] = 41;
        Assert.True(PhoneSyncRules.HasWaitingNotes(waiting));
        Assert.False(PhoneSyncRules.HasWork(waiting, new HashSet<string> { "Paging" }));
        Assert.True(PhoneSyncRules.HasWork(waiting, Nothing));
    }

    // ---- what an answer means

    [Fact]
    public void OnlyTwoProblems_SwitchItOffAndAreRemembered()
    {
        foreach (var problem in Enum.GetValues<PhoneSyncProblem>())
        {
            Assert.Equal(PhoneSyncRules.TurnsOff(problem), PhoneSyncRules.StoppedByName(problem) is not null);
            PhoneSyncProblem? remembered = PhoneSyncRules.TurnsOff(problem) ? problem : null;
            Assert.Equal(remembered, PhoneSyncRules.StoppedBy(PhoneSyncRules.StoppedByName(problem)));
        }
        Assert.Equal(["deleted_elsewhere", "other_account"], new[] { PhoneSyncProblem.DeletedElsewhere, PhoneSyncProblem.OtherAccount }.Select(problem => PhoneSyncRules.StoppedByName(problem)));
        Assert.Null(PhoneSyncRules.StoppedBy("offline"));
    }

    [Fact]
    public void Answers_AreReadStrictly()
    {
        var (type, epoch) = PhoneSyncRules.ErrorIn("""{"error":{"type":"sync_epoch","message":"x"},"epoch":4}""");
        Assert.Equal("sync_epoch", type);
        Assert.Equal(4, epoch);
        foreach (var body in new[] { """{"error":"sync_epoch","epoch":"4"}""", "<html>", "" })
        {
            var nothing = PhoneSyncRules.ErrorIn(body);
            Assert.Null(nothing.Type);
            Assert.Null(nothing.Epoch);
        }
        Assert.Equal("asha", PhoneSyncRules.TextIn("""{"name":"asha"}""", "name"));
        Assert.Null(PhoneSyncRules.TextIn("""{"name":7}""", "name"));
        Assert.Null(PhoneSyncRules.TextIn("""["name"]""", "name"));
        Assert.Equal(5, PhoneSyncRules.NumberIn("""{"rev":0,"epoch":5}""", "epoch"));
        Assert.Null(PhoneSyncRules.NumberIn("""{"epoch":-1}""", "epoch"));
    }

    // ---- files that are gone

    [Fact]
    public void AFileThatIsGone_IsNoDeletion()
    {
        var state = Met();
        state.Waiting[Note] = 41;
        Assert.Empty(PhoneSyncRules.LostKinds(state, cardsWereRead: true, plansWereRead: true, hasNotesFolder: true));
        Assert.Equal(SyncGroup.Cards, Assert.Single(PhoneSyncRules.LostKinds(state, false, true, true)));
        var all = PhoneSyncRules.LostKinds(state, false, false, false);
        Assert.Equal(3, all.Count);
        Assert.Empty(PhoneSyncRules.LostKinds(new SyncState("abcd1234"), false, false, false)); // a new PC

        var withoutNotes = PhoneSyncRules.Forgetting(new HashSet<SyncGroup> { SyncGroup.Notes }, state);
        Assert.Equal([Card, Plan], withoutNotes.Items.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(withoutNotes.Notes);
        Assert.Empty(withoutNotes.Waiting);
        Assert.Null(withoutNotes.ProgressOf(SyncGroup.Notes));
        Assert.Equal(SyncProgress.Met, withoutNotes.ProgressOf(SyncGroup.Cards));
        Assert.Equal(3, state.Items.Count); // the old one is as it was

        // Nothing here and no marks: the planner has nothing to delete, on either side.
        var nothing = new SyncSnapshot { Cards = [], Notes = [], Plans = [] };
        Assert.Empty(SyncPlanner.Changes(nothing, PhoneSyncRules.Forgetting(all, state), Now, afterFetch: false).Left);
        Assert.Empty(SyncPlanner.Changes(nothing, PhoneSyncRules.Forgetting(all, state), Now, afterFetch: true).Left);
    }

    [Fact]
    public void WithoutAStateFile_TheDeviceAndTheEpochAreKept()
    {
        var state = PhoneSyncRules.StateFrom(null, "abcd1234", 6);
        Assert.Equal(("abcd1234", 6, 0), (state.Device, state.Epoch, state.Rev));
        var fresh = PhoneSyncRules.StateFrom(null, "", -1);
        Assert.True(SyncId.IsDevice(fresh.Device));
        Assert.Equal(0, fresh.Epoch);
        var saved = Met();
        Assert.Same(saved, PhoneSyncRules.StateFrom(saved, "zzzz9999", 9));
    }

    [Fact]
    public void ANoteThatGotAnotherFileName_IsRemembered()
    {
        var state = Met();
        Assert.True(PhoneSyncRules.KnownNotes(state).IsSupersetOf(["paging"])); // Windows takes both for one file
        var next = PhoneSyncRules.WithNames(new Dictionary<string, string> { ["Paging"] = "Paging 2", ["Other"] = "x" }, state);
        Assert.Equal("Paging 2", Assert.Single(next.Notes).Value);
        Assert.Equal("Paging", Assert.Single(state.Notes).Value);
        Assert.True(PhoneSyncRules.Knows(Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3302"), state));
        Assert.False(PhoneSyncRules.Knows(Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301"), state));
    }
}
