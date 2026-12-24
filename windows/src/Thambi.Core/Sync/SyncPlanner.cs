using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Thambi.Core.Planner;

namespace Thambi.Core.Sync;

// What this computer sends to the phone, and what it does with what comes back. Only decisions: the
// engine reads the stores, talks to Thambi Cloud and carries the actions out. SyncPlanner.swift on the
// Mac decides the same, and both are tested with the cases in Tests/fixtures/sync/planner.json.
//
// One run of the engine:
//   1. Changes(afterFetch: false), save its state, then push NextBatch until it is empty, giving every
//      answer to Sent.
//   2. Fetch from State.FetchFrom and give each page to Apply until its Next is null.
//   3. Changes(afterFetch: true) and push again: notes and exams that both sides had wait for the
//      fetch, because the phone may have written in them too.
// Take the snapshot anew for every call, and carry out the actions right after it with nothing in
// between, so that nothing the student does meanwhile is overwritten. Save the new state only when
// every action worked: otherwise the same page has to come again. No call changes the state it is given.
//
//  - The stores do not note edits. The text of every item is compared with the hash of what both sides
//    had last (its mark). A new hash is a change, an id that is gone is a deletion, and the moment it
//    was noticed is saved, so an edit made on a train keeps its real time.
//  - Without a mark nothing is ever deleted, on either side. A missing or damaged state file starts
//    again with a full fetch and only adds.
//  - A note's text is never thrown away: the version that loses is kept beside the other, and a note
//    that was written in on one side and deleted on the other comes back or goes to the Recycle Bin.

// ---- what this computer has

/// <summary>The three switches under "Send to my phone".</summary>
public enum SyncGroup { Cards, Notes, Plans }

public static class SyncGroups
{
    public static readonly IReadOnlyList<SyncGroup> All = [SyncGroup.Cards, SyncGroup.Notes, SyncGroup.Plans];

    /// <summary>Null for scanned pages, which come in whatever is switched on, and for what only the phone keeps.</summary>
    public static SyncGroup? Of(SyncKind kind) => kind switch
    {
        SyncKind.Card => SyncGroup.Cards,
        SyncKind.Document => SyncGroup.Notes,
        SyncKind.Exam or SyncKind.Plan or SyncKind.Tick or SyncKind.Day => SyncGroup.Plans,
        _ => null,
    };

    public static SyncGroup? OfKey(string key) => SyncItem.Parts(key) is { } parts ? Of(parts.Kind) : null;

    public static string Name(this SyncGroup group) => group switch
    {
        SyncGroup.Cards => "cards",
        SyncGroup.Notes => "notes",
        _ => "plans",
    };

    public static SyncGroup? FromName(string name) => name switch
    {
        "cards" => SyncGroup.Cards,
        "notes" => SyncGroup.Notes,
        "plans" => SyncGroup.Plans,
        _ => null,
    };
}

/// <summary>
/// One Markdown file in the notes folder. The title is the file's name without ".md", Modified is when
/// the file was last changed, and IsBeingEdited says that the Notes page has edits in it that are not
/// saved yet.
/// </summary>
public sealed record SyncNote(string Title, string Text, long Modified, bool IsBeingEdited = false);

/// <summary>An exam plan of this computer with its ticks.</summary>
public sealed record SyncLocalPlan
{
    private SyncLocalPlan(SyncPlan plan) => Plan = plan;

    public SyncPlan Plan { get; }

    /// <summary>Ticked tasks, in the words they are sent in.</summary>
    public IReadOnlySet<string> Done { get; private init; } = new HashSet<string>();
    public long Created { get; private init; }

    /// <summary>
    /// This computer's own id of every task, by the words it is sent in. They differ only when a unit's
    /// name was too long.
    /// </summary>
    public IReadOnlyDictionary<string, string> TaskIds { get; private init; } = new Dictionary<string, string>();

    /// <summary>Null for a plan without a subject or a real exam date.</summary>
    public static SyncLocalPlan? From(Guid id, string subject, string examDate, IEnumerable<string> units, IReadOnlyList<SyncPlanDay> days,
        IEnumerable<RepeatedQuestion> questions, IReadOnlyCollection<string> doneTaskIds, DateTimeOffset createdAt)
    {
        if (SyncPlan.From(id, subject, examDate, units, days, questions) is not { } plan) return null;
        var taskIds = new Dictionary<string, string>();
        foreach (var own in days.SelectMany(day => day.Tasks.Select(task => task.IdOn(day.Day))).Concat(doneTaskIds.Order(StringComparer.Ordinal)))
            if (SyncTick.TaskAsSent(own) is { } task) taskIds.TryAdd(task, own);
        return new SyncLocalPlan(plan)
        {
            Done = doneTaskIds.Select(SyncTick.TaskAsSent).OfType<string>().ToHashSet(),
            Created = SyncTime.Milliseconds(createdAt),
            TaskIds = taskIds,
        };
    }
}

/// <summary>
/// Everything on this computer that can go to the phone. A part is null when its switch is off or its
/// store could not be read. That is not the same as empty: null never looks like a deletion.
/// </summary>
public sealed record SyncSnapshot
{
    public IReadOnlyList<SyncCard>? Cards { get; init; }
    public IReadOnlyList<SyncNote>? Notes { get; init; }
    public IReadOnlyList<SyncLocalPlan>? Plans { get; init; }

    /// <summary>This computer's own study days (<see cref="SyncDay.Own"/>). They go with the plans.</summary>
    public IReadOnlyList<SyncDay> Days { get; init; } = [];

    public bool Has(SyncGroup group) => group switch
    {
        SyncGroup.Cards => Cards is not null,
        SyncGroup.Notes => Notes is not null,
        _ => Plans is not null,
    };
}

// ---- what is remembered between runs

/// <summary>
/// Why the server did not take an item. It is not sent again until the item changes or, when there was
/// no space, until some is free.
/// </summary>
public enum SyncRefusal
{
    /// <summary>Thambi Cloud is full for this student.</summary>
    Space,

    /// <summary>The item is too long.</summary>
    Size,

    /// <summary>An empty card, or something the server could not read.</summary>
    Unfit,
}

/// <summary>
/// A change of this computer that the other side does not have yet. The hash is of the text it was
/// changed to, empty when it was deleted.
/// </summary>
public sealed record SyncChange(string Hash, long At, SyncRefusal? Refusal = null);

/// <summary>What both sides had last.</summary>
public sealed record SyncMark
{
    /// <summary>
    /// Of the text on this computer that says the same as the copy on the server. Empty when there is no
    /// copy there, "?" when there is one and nothing here to compare it with.
    /// </summary>
    public string Hash { get; init; } = "";
    public long UpdatedAt { get; init; }
    public int Rev { get; init; }

    /// <summary>
    /// The copy itself, for exams (this computer changes only two of its fields) and ticks (their id does
    /// not say which task it is).
    /// </summary>
    public string? Body { get; init; }

    /// <summary>Of a text that was sent and has no answer yet: the server may have it or not.</summary>
    public string? Sent { get; init; }
    public SyncChange? Change { get; init; }

    public bool IsThere => Hash.Length > 0 || Sent is not null;
}

public enum SyncProgress
{
    /// <summary>Everything on the server is being fetched once, and nothing is sent or deleted before that.</summary>
    CatchingUp,
    Met,

    /// <summary>Switched off, and its items are still being deleted from the server.</summary>
    Leaving,
}

/// <summary>
/// Pages of one scan seen so far. The pictures stay on the server until all pages are there. From is the
/// server's number of the first of them.
/// </summary>
public sealed record SyncScanProgress(int Pages, ImmutableSortedSet<int> Have, int From, long At)
{
    public bool IsComplete => Have.Count == Pages;
}

/// <summary>The file <c>Sync/state.json</c>.</summary>
public sealed class SyncState
{
    /// <param name="device">
    /// This computer's own 8 letters and digits. Keep them in the settings too: with new ones after a
    /// damaged file every study day would count twice.
    /// </param>
    /// <param name="epoch">0 until the server has said one.</param>
    public SyncState(string device, int epoch = 0)
    {
        Device = device;
        Epoch = epoch;
    }

    public string Device { get; }
    public int Epoch { get; internal set; }

    /// <summary>Everything up to this number of the server has been taken in.</summary>
    public int Rev { get; internal set; }

    internal Dictionary<SyncGroup, SyncProgress> Groups { get; private init; } = new();

    /// <summary>By <see cref="SyncItem.Key"/>.</summary>
    internal Dictionary<string, SyncMark> Items { get; private init; } = new();

    /// <summary>The file name (without ".md") of every note, by its id.</summary>
    internal Dictionary<string, string> Notes { get; private init; } = new();
    internal Dictionary<string, SyncDay> OtherDays { get; private init; } = new();
    internal Dictionary<string, SyncScanProgress> Scans { get; private init; } = new();

    /// <summary>Notes changed on the phone while they were being edited here, with the number to fetch again.</summary>
    internal Dictionary<string, int> Waiting { get; private init; } = new();

    /// <summary>How full the server was when it refused something for space.</summary>
    internal int? FullAt { get; set; }

    // During one fetch only, not saved: the pages in memory, the scans already handed over, and the scans
    // whose pages were asked for a second time.
    internal Dictionary<string, ImmutableDictionary<int, SyncScanPage>> Pictures { get; private init; } = new();
    internal HashSet<string> HandedOver { get; private init; } = new();
    internal HashSet<string> AskedAgain { get; private init; } = new();

    internal SyncState Copy() => new(Device, Epoch)
    {
        Rev = Rev, FullAt = FullAt, Groups = new(Groups), Items = new(Items), Notes = new(Notes), OtherDays = new(OtherDays), Scans = new(Scans), Waiting = new(Waiting),
        Pictures = new(Pictures), HandedOver = new(HandedOver), AskedAgain = new(AskedAgain),
    };

    /// <summary>Null while this switch is off.</summary>
    public SyncProgress? ProgressOf(SyncGroup group) => Groups.TryGetValue(group, out var progress) ? progress : null;

    /// <summary>Study days of the student's other devices. The streak counts them too.</summary>
    public IReadOnlyCollection<SyncDay> DaysOfOtherDevices => OtherDays.Values;

    /// <summary>Where the next fetch starts.</summary>
    public int FetchFrom
    {
        get
        {
            var again = Waiting.Values.Concat(Scans.Values.Where(scan => scan.IsComplete).Select(scan => scan.From)).DefaultIfEmpty(int.MaxValue).Min();
            return Math.Max(0, Math.Min(Rev, again - 1));
        }
    }

    /// <summary>How many changes could not be sent, by reason, for the line under the switches.</summary>
    public IReadOnlyDictionary<SyncRefusal, int> NotSent =>
        Items.Values.Select(mark => mark.Change?.Refusal).OfType<SyncRefusal>().GroupBy(refusal => refusal).ToDictionary(same => same.Key, same => same.Count());

    // ---- one item

    internal SyncMark? MarkOf(string key) => Items.GetValueOrDefault(key);

    /// <summary>Changes a mark that is there, and does nothing when it is not.</summary>
    internal void Update(string key, Func<SyncMark, SyncMark> change)
    {
        if (Items.TryGetValue(key, out var mark)) Items[key] = change(mark);
    }

    /// <summary>Changes what waits to be sent for an item, when something does.</summary>
    internal void UpdateChange(string key, Func<SyncChange, SyncChange> change) =>
        Update(key, mark => mark.Change is { } waiting ? mark with { Change = change(waiting) } : mark);

    internal void ForgetSpaceRefusals()
    {
        FullAt = null;
        foreach (var key in Items.Keys.ToList())
            UpdateChange(key, change => change.Refusal == SyncRefusal.Space ? change with { Refusal = null } : change);
    }

    // ---- the state file

    /// <summary>
    /// The text of <c>Sync/state.json</c>, the same on both computers. Titles of notes are in it, so it is
    /// written like the notes themselves: for this user only.
    /// </summary>
    public string Encode()
    {
        static string List<T>(IEnumerable<KeyValuePair<string, T>> values, Func<T, string> write) =>
            "{" + string.Join(",", values.OrderBy(value => value.Key, StringComparer.Ordinal).Select(value => $"{SyncText.Quoted(value.Key)}:{write(value.Value)}")) + "}";
        static string Whole(int number) => number.ToString(CultureInfo.InvariantCulture);
        static string Time(long time) => $"\"{SyncTime.Text(time)}\"";
        static string Change(SyncChange change) =>
            $"{{\"hash\":{SyncText.Quoted(change.Hash)},\"at\":{Time(change.At)}" + (change.Refusal is { } refusal ? $",\"refusal\":\"{RefusalName(refusal)}\"" : "") + "}";
        static string Mark(SyncMark mark) =>
            $"{{\"hash\":{SyncText.Quoted(mark.Hash)},\"updated_at\":{Time(mark.UpdatedAt)},\"rev\":{Whole(mark.Rev)}"
            + (mark.Body is null ? "" : $",\"body\":{SyncText.Quoted(mark.Body)}") + (mark.Sent is null ? "" : $",\"sent\":{SyncText.Quoted(mark.Sent)}")
            + (mark.Change is null ? "" : $",\"change\":{Change(mark.Change)}") + "}";
        static string Scan(SyncScanProgress scan) =>
            $"{{\"pages\":{Whole(scan.Pages)},\"have\":[{string.Join(",", scan.Have.Select(Whole))}],\"from\":{Whole(scan.From)},\"at\":{Time(scan.At)}}}";

        var groups = Groups.Select(group => KeyValuePair.Create(group.Key.Name(), ProgressName(group.Value)));
        return $"{{\"v\":1,\"device\":{SyncText.Quoted(Device)},\"epoch\":{Whole(Epoch)},\"rev\":{Whole(Rev)},\"groups\":{List(groups, SyncText.Quoted)}"
            + $",\"items\":{List(Items, Mark)},\"notes\":{List(Notes, SyncText.Quoted)},\"other_days\":{List(OtherDays, day => SyncText.Quoted(day.Encode()))}"
            + $",\"scans\":{List(Scans, Scan)},\"waiting\":{List(Waiting, Whole)}" + (FullAt is { } full ? $",\"full_at\":{Whole(full)}" : "") + "}";
    }

    /// <summary>
    /// Null when anything in it does not fit. Starting again with a new state is always safe: it fetches
    /// everything once and only adds.
    /// </summary>
    public static SyncState? Decode(string text) => SyncFields.ReadItem<SyncState>(text, fields =>
    {
        if (fields.Text("device", 8, 8) is not { } device || !SyncId.IsDevice(device) || fields.Whole("epoch", 0, int.MaxValue) is not { } epoch
            || fields.Whole("rev", 0, int.MaxValue) is not { } rev || !fields.OptionalWhole("full_at", 0, int.MaxValue, out var fullAt)) return null;
        var state = new SyncState(device, epoch) { Rev = rev, FullAt = fullAt };
        var isRead = ReadEach(fields, "groups", (name, value) =>
            {
                if (SyncGroups.FromName(name) is not { } group || ProgressFromName(SyncFields.String(value)) is not { } progress) return false;
                state.Groups[group] = progress;
                return true;
            })
            && ReadEach(fields, "items", (key, value) =>
            {
                if (SyncItem.Parts(key) is null || ReadMark(value) is not { } mark) return false;
                state.Items[key] = mark;
                return true;
            })
            && ReadEach(fields, "notes", (id, value) =>
            {
                if (SyncFields.String(value) is not { } title) return false;
                state.Notes[id] = title;
                return true;
            })
            && ReadEach(fields, "other_days", (id, value) =>
            {
                if (SyncFields.String(value) is not { } body || SyncDay.Decode(id, body) is not { } row) return false;
                state.OtherDays[id] = row;
                return true;
            })
            && ReadEach(fields, "scans", (id, value) =>
            {
                if (ReadScan(value) is not { } scan) return false;
                state.Scans[id] = scan;
                return true;
            })
            && ReadEach(fields, "waiting", (key, value) =>
            {
                if (SyncFields.Whole(value, 0, int.MaxValue) is not { } number) return false;
                state.Waiting[key] = number;
                return true;
            });
        return isRead ? state : null;
    });

    /// <summary>False when the field is not an object, or one of its values does not fit.</summary>
    private static bool ReadEach(SyncFields fields, string name, Func<string, JsonElement, bool> read) =>
        fields.Value.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Object && SyncText.ByName(list).All(value => read(value.Key, value.Value));

    private static SyncMark? ReadMark(JsonElement value)
    {
        if (SyncFields.Of(value) is not { } fields || fields.Text("hash", 0, 40) is not { } hash || fields.Time("updated_at") is not { } updatedAt
            || fields.Whole("rev", 0, int.MaxValue) is not { } rev || !fields.OptionalText("body", SyncLimits.BodyBytes, out var body) || !fields.OptionalText("sent", 40, out var sent)) return null;
        var mark = new SyncMark { Hash = hash, UpdatedAt = updatedAt, Rev = rev, Body = body, Sent = sent };
        if (fields.IsMissing("change")) return mark;
        if (!fields.Value.TryGetProperty("change", out var waiting) || SyncFields.Of(waiting) is not { } change || change.Text("hash", 0, 40) is not { } changedTo
            || change.Time("at") is not { } at || !change.OptionalText("refusal", 20, out var refusal)) return null;
        return mark with { Change = new SyncChange(changedTo, at, RefusalFromName(refusal)) };
    }

    private static SyncScanProgress? ReadScan(JsonElement value)
    {
        if (SyncFields.Of(value) is not { } fields || fields.Whole("pages", 1, SyncScanPage.MostPages) is not { } pages || fields.Whole("from", 0, int.MaxValue) is not { } from
            || fields.Time("at") is not { } at || !fields.Value.TryGetProperty("have", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > pages) return null;
        var have = list.EnumerateArray().Select(page => SyncFields.Whole(page, 1, pages)).ToList();
        return have.Contains(null) ? null : new SyncScanProgress(pages, have.OfType<int>().ToImmutableSortedSet(), from, at);
    }

    private static string ProgressName(SyncProgress progress) => progress switch
    {
        SyncProgress.CatchingUp => "catching_up",
        SyncProgress.Met => "met",
        _ => "leaving",
    };

    private static SyncProgress? ProgressFromName(string? name) => name switch
    {
        "catching_up" => SyncProgress.CatchingUp,
        "met" => SyncProgress.Met,
        "leaving" => SyncProgress.Leaving,
        _ => null,
    };

    internal static string RefusalName(SyncRefusal refusal) => refusal switch
    {
        SyncRefusal.Space => "space",
        SyncRefusal.Size => "size",
        _ => "unfit",
    };

    private static SyncRefusal? RefusalFromName(string? name) => name switch
    {
        "space" => SyncRefusal.Space,
        "size" => SyncRefusal.Size,
        "unfit" => SyncRefusal.Unfit,
        _ => null,
    };
}

// ---- what comes out

/// <summary>What the engine does on this computer.</summary>
public abstract record SyncAction
{
    private SyncAction() { }

    /// <summary>
    /// Add this card, or replace the one with its id (<see cref="SyncCard.ToStudyCard"/>). It is not a
    /// review of this computer, so it does not count for the streak here.
    /// </summary>
    public sealed record PutCard(SyncCard Card) : SyncAction;

    public sealed record RemoveCard(string Id) : SyncAction;

    /// <summary>Tick this computer's task of this plan, or take the tick back. Does not count as a review either.</summary>
    public sealed record SetTick(string Plan, string TaskId, bool Done) : SyncAction;

    /// <summary>
    /// Write the note's file. Replacing is the title of the file that holds it now: when it is another
    /// title the file is renamed first. Without it the file is new, and no file has the name.
    /// </summary>
    public sealed record WriteNote(string Title, string Text, string? Replacing) : SyncAction;

    /// <summary>The note was changed on both sides: keep this version in a new file.</summary>
    public sealed record KeepCopy(string Title, string Text) : SyncAction;

    /// <summary>Move the note's file to the Recycle Bin.</summary>
    public sealed record TrashNote(string Title) : SyncAction;

    /// <summary>Put these pages into the library as one PDF, then call <see cref="SyncPlanner.ScanDone"/>.</summary>
    public sealed record TakeScan(SyncScan Scan) : SyncAction;
}

/// <summary>All pages of one scan, as JPEGs in their order.</summary>
public sealed record SyncScan(string Id, string Title, string? Subject, IReadOnlyList<byte[]> Pages);

/// <summary>What is left to send, in the order it is sent, and the state to save.</summary>
public sealed record SyncSending(SyncState State, IReadOnlyList<SyncItem> Left)
{
    /// <summary>The next push: up to 200 items and 1.2 MB.</summary>
    public IReadOnlyList<SyncItem> NextBatch
    {
        get
        {
            var batch = new List<SyncItem>();
            var bytes = 0;
            foreach (var item in Left.Take(SyncLimits.ItemsPerPush))
            {
                bytes += Encoding.UTF8.GetByteCount(item.Pushed) + 1;
                if (bytes > SyncLimits.BytesPerPush) break;
                batch.Add(item);
            }
            return batch;
        }
    }
}

/// <summary>
/// What to do after one page of a fetch. Next is where to fetch again from, null when the fetch is
/// complete. WasDeletedElsewhere: the student's synced data was deleted from another device. Turn sending
/// off and say so; the state starts again, and nothing is deleted here.
/// </summary>
public sealed record SyncStep(SyncState State, IReadOnlyList<SyncAction> Actions, int? Next, bool WasDeletedElsewhere = false);

// ---- the planner

public static class SyncPlanner
{
    /// <summary>What to send now. Call it once before the fetch and once after it.</summary>
    public static SyncSending Changes(SyncSnapshot snapshot, SyncState state, long now, bool afterFetch, Func<string>? newId = null)
    {
        var work = new SyncWork(snapshot, state, now, newId);
        var left = work.Changes(afterFetch);
        return new SyncSending(work.State, left);
    }

    /// <summary>The server's answer to one push.</summary>
    public static (SyncSending Sending, IReadOnlyList<SyncAction> Actions) Sent(IReadOnlyList<SyncItem> batch, SyncPushReply answer, SyncSending sending, SyncSnapshot snapshot, long now,
        Func<string>? newId = null)
    {
        var work = new SyncWork(snapshot, sending.State, now, newId);
        var left = work.Sent(batch, answer, sending.Left);
        return (new SyncSending(work.State, left), work.Actions);
    }

    /// <summary>One page of a fetch that was asked for with <paramref name="since"/>.</summary>
    public static SyncStep Apply(SyncPullReply reply, int since, SyncState state, SyncSnapshot snapshot, long now, Func<string>? newId = null)
    {
        if (state.Epoch != 0 && reply.Epoch != 0 && reply.Epoch != state.Epoch) return new SyncStep(StartAgain(state, reply.Epoch), [], null, WasDeletedElsewhere: true);
        var work = new SyncWork(snapshot, state, now, newId);
        var next = work.Apply(reply, since);
        return new SyncStep(work.State, work.Actions, next);
    }

    /// <summary>After a 409, or when the student deleted the synced data here: everything is unknown again.</summary>
    public static SyncState StartAgain(SyncState state, int epoch) => new(state.Device, epoch);

    /// <summary>"Sync now": try again what had no space.</summary>
    public static SyncState TryAgain(SyncState state)
    {
        var next = state.Copy();
        next.ForgetSpaceRefusals();
        return next;
    }

    /// <summary>
    /// The pages of this scan are in the library: delete them from the server. With remove false (a page is
    /// not a real picture) they are only left alone; the server drops them after 14 days.
    /// </summary>
    public static SyncState ScanDone(string id, SyncState state, long now, bool remove = true)
    {
        var next = state.Copy();
        if (!next.Scans.Remove(id, out var scan) || !remove) return next;
        foreach (var page in scan.Have)
            next.Items[SyncItem.KeyOf(SyncKind.ScanPage, SyncId.Page(id, page))] =
                new SyncMark { Hash = "?", UpdatedAt = scan.At, Rev = scan.From, Change = new SyncChange("", Math.Max(now, scan.At + 1)) };
        return next;
    }

    /// <summary>
    /// The student turned a switch off and wants its items deleted from Thambi Cloud too. They go with the
    /// next <see cref="Changes"/>; everything on this computer stays.
    /// </summary>
    public static SyncState Withdraw(SyncGroup group, SyncState state, long now)
    {
        var next = state.Copy();
        next.Groups[group] = SyncProgress.Leaving;
        foreach (var (key, mark) in state.Items)
        {
            if (SyncGroups.OfKey(key) != group) continue;
            // An exam with a time or a syllabus from the phone is the student's own by now.
            var isTheirs = SyncItem.Parts(key) is (SyncKind.Exam, var examId) && mark.Body is { } body && SyncExam.Decode(examId, body) is { HasMore: true };
            if (mark.IsThere && !isTheirs) next.Items[key] = mark with { Change = new SyncChange("", Math.Max(now, mark.UpdatedAt + 1)) };
            else next.Items.Remove(key);
        }
        return next;
    }
}

/// <summary>The state being worked on in one call.</summary>
internal sealed class SyncWork
{
    private readonly SyncSnapshot _snapshot;
    private readonly long _now;
    private readonly Func<string> _newId;
    private readonly List<SyncAction> _actions = [];
    private readonly Dictionary<string, SyncCard> _cards = new();
    private readonly Dictionary<string, SyncLocalPlan> _plans = new();
    private readonly Dictionary<string, SyncDay> _days = new();

    /// <summary>By title in small letters: on both computers "Cells.md" and "cells.md" are one file.</summary>
    private readonly Dictionary<string, SyncNote> _notes = new();
    private readonly Dictionary<string, string> _noteHashes = new();

    /// <summary>Names given to copies in this call, in small letters.</summary>
    private readonly HashSet<string> _copies = new();

    public SyncWork(SyncSnapshot snapshot, SyncState state, long now, Func<string>? newId)
    {
        _snapshot = snapshot;
        _now = now;
        _newId = newId ?? SyncId.New;
        State = state.Copy();
        foreach (var card in snapshot.Cards ?? []) _cards.TryAdd(card.Id, card);
        foreach (var local in snapshot.Plans ?? []) _plans.TryAdd(local.Plan.Id, local);
        foreach (var day in snapshot.Days.Where(day => day.Device == state.Device)) _days.TryAdd(day.Id, day);
        foreach (var note in snapshot.Notes ?? [])
            if (_notes.TryAdd(Lower(note.Title), note)) _noteHashes[Lower(note.Title)] = SyncNotes.Hash(SyncNotes.Document(note.Title, note.Text));
    }

    public SyncState State { get; }
    public IReadOnlyList<SyncAction> Actions => _actions;

    private static string Lower(string title) => title.ToLowerInvariant();
    private static string FirstHalf(string hash) => hash.Length > 20 ? hash[..20] : hash;
    private static string SecondHalf(string hash) => hash.Length > 20 ? hash[^20..] : hash;

    /// <summary>The plan an exam was made from: its id is "plan-" and the plan's id.</summary>
    private SyncLocalPlan? PlanOfExam(string examId) => examId.StartsWith("plan-", StringComparison.Ordinal) ? _plans.GetValueOrDefault(examId[5..]) : null;

    private SyncNote? NoteCalled(string? title) => title is null ? null : _notes.GetValueOrDefault(Lower(title));

    // ---- comparing

    private bool IsMet(SyncKind kind) => SyncGroups.Of(kind) is { } group && State.ProgressOf(group) == SyncProgress.Met;

    /// <summary>Remembers a mark, or forgets the item when neither side has it.</summary>
    private void Keep(SyncMark mark, string key)
    {
        if (mark.IsThere || mark.Change is not null) State.Items[key] = mark;
        else State.Items.Remove(key);
    }

    /// <summary>
    /// Compares this computer's text with what both sides had last, and remembers a change with its time.
    /// The hash is empty when this computer does not have the item.
    /// </summary>
    private void Weigh(string key, string hash, long? madeAt, string? body = null)
    {
        var mark = State.MarkOf(key) ?? new SyncMark();
        if (mark.Hash == hash && mark.Sent is null)
        {
            mark = mark with { Change = null };
        }
        else if (mark.Change?.Hash != hash)
        {
            // The time the store knows, when that is after everything known before. Always after what both
            // sides had, also when this computer's clock is behind the phone's.
            var before = Math.Max(mark.UpdatedAt, mark.Change?.At ?? mark.UpdatedAt);
            var made = madeAt is { } known && known > before && known <= _now ? known : _now;
            mark = mark with { Change = new SyncChange(hash, Math.Max(made, mark.UpdatedAt + 1)) };
        }
        Keep(mark with { Body = mark.Body ?? body }, key);
    }

    private enum Verdict
    {
        /// <summary>Both say the same, or there is nothing new over there.</summary>
        Same,

        /// <summary>Changed on both sides, and this computer's change is the later one.</summary>
        Ours,
        Theirs,

        /// <summary>Changed on both sides, and theirs is the later one.</summary>
        TheirsOverOurs,
    }

    /// <summary>
    /// Whose copy counts, and the new mark. <paramref name="theirs"/> and <paramref name="ours"/> are
    /// hashes, empty when that side does not have the item.
    /// </summary>
    private Verdict Judge(SyncItem remote, string theirs, string ours, long? madeAt, string? body = null)
    {
        var known = State.MarkOf(remote.Key);
        var mark = new SyncMark { Hash = theirs, UpdatedAt = remote.UpdatedAt, Rev = remote.Rev, Body = body };
        Verdict Decide(Verdict verdict, SyncMark kept)
        {
            Keep(kept, remote.Key);
            return verdict;
        }

        if (theirs == ours) return Decide(Verdict.Same, mark);
        if (known is not null && IsOld(remote, theirs, known))
        {
            // A change made here stays, and comes after it.
            var waiting = known.Change is { } change ? change with { At = Math.Max(change.At, remote.UpdatedAt + 1) } : null;
            return Decide(Verdict.Same, mark with { Hash = known.Rev == remote.Rev ? known.Hash : theirs, Change = waiting });
        }
        long? changed = null;
        if (known is not null)
        {
            Weigh(remote.Key, ours, madeAt);
            changed = State.MarkOf(remote.Key)?.Change?.At;
        }
        else if (ours.Length > 0)
        {
            // Not seen before on this computer (the state was lost): without a time of its own the other
            // copy counts, but a deletion never does.
            var made = madeAt is { } at ? Math.Min(at, _now) : IsMet(remote.Kind) ? _now : 0;
            changed = theirs.Length == 0 ? Math.Max(made, remote.UpdatedAt + 1) : made;
        }
        if (changed is not { } ourTime) return Decide(Verdict.Theirs, mark);
        if (ourTime <= remote.UpdatedAt) return Decide(Verdict.TheirsOverOurs, mark);
        return Decide(Verdict.Ours, mark with { Change = new SyncChange(ours, ourTime, known?.Change is { } earlier && earlier.Hash == ours ? earlier.Refusal : null) });
    }

    /// <summary>True when both sides had this copy already, or this computer sent it itself.</summary>
    private static bool IsOld(SyncItem remote, string theirs, SyncMark known)
    {
        if (remote.Rev != 0 && remote.Rev == known.Rev) return true;
        // A tick only says yes or no: the same answer given again later counts as a new one.
        if (remote.Kind == SyncKind.Tick) return remote.UpdatedAt <= known.UpdatedAt;
        return theirs.Length == 0 ? !known.IsThere : theirs == known.Hash || theirs == known.Sent;
    }

    /// <summary>The copy of something only this computer writes: remembered, and written over when it differs.</summary>
    private void Remember(SyncItem remote, string theirs, string ours, string? body = null)
    {
        var change = State.MarkOf(remote.Key)?.Change;
        // Deleted over there (the switch was off for a while): it goes there again.
        if (change is null && theirs.Length == 0 && ours.Length > 0) change = new SyncChange(ours, _now);
        if (change?.Hash == theirs) change = null;
        if (change is not null) change = change with { At = Math.Max(change.At, remote.UpdatedAt + 1) };
        Keep(new SyncMark { Hash = theirs, UpdatedAt = remote.UpdatedAt, Rev = remote.Rev, Body = body, Change = change }, remote.Key);
    }

    // ---- what to send

    public IReadOnlyList<SyncItem> Changes(bool afterFetch)
    {
        foreach (var group in SyncGroups.All)
        {
            var progress = State.ProgressOf(group);
            if (!_snapshot.Has(group))
            {
                // Off, or not readable just now. What the phone changes meanwhile passes by, so it is all
                // fetched again later.
                if (progress != SyncProgress.Leaving) State.Groups.Remove(group);
            }
            else if (progress == SyncProgress.CatchingUp)
            {
                if (afterFetch) State.Groups[group] = SyncProgress.Met;
            }
            else if (progress != SyncProgress.Met || StoreWasLost(group))
            {
                // Switched on. In the middle of a run this waits for the next one: the fetch that has just
                // been did not begin at the start.
                State.Groups[group] = SyncProgress.CatchingUp;
                State.Rev = 0;
            }
        }
        // A scan that never became complete is gone from the server after 14 days.
        foreach (var (id, scan) in State.Scans.ToList())
            if (scan.At <= _now - 15 * 86_400_000L) State.Scans.Remove(id);

        if (State.ProgressOf(SyncGroup.Cards) == SyncProgress.Met) WeighCards();
        if (State.ProgressOf(SyncGroup.Notes) == SyncProgress.Met) WeighNotes();
        if (State.ProgressOf(SyncGroup.Plans) == SyncProgress.Met) WeighPlans();

        var left = new List<SyncItem>();
        foreach (var (key, mark) in State.Items.ToList())
            if (ToSend(key, mark, afterFetch) is { } item) left.Add(item);
        foreach (var group in SyncGroups.All)
            if (State.ProgressOf(group) == SyncProgress.Leaving && !left.Any(item => SyncGroups.Of(item.Kind) == group)) State.Groups.Remove(group);
        // Deleted notes first, then short ones: when space runs out it runs out on the longest.
        return left.OrderBy(item => item.Kind)
            .ThenBy(item => item is { Kind: SyncKind.Document, Body: { } body } ? Encoding.UTF8.GetByteCount(body) : 0)
            .ThenBy(item => item.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>The item to send for this mark, or null when there is nothing to send or it has to wait.</summary>
    private SyncItem? ToSend(string key, SyncMark mark, bool afterFetch)
    {
        if (mark.Change is not { Refusal: null } change || SyncItem.Parts(key) is not (var kind, var id)) return null;
        if (SyncGroups.Of(kind) is { } group && State.ProgressOf(group) != SyncProgress.Met)
        {
            // Only deletions that the student asked for go while a kind is switched off.
            if (State.ProgressOf(group) != SyncProgress.Leaving || change.Hash.Length > 0) return null;
        }
        else if (kind is SyncKind.Exam or SyncKind.Document && mark.IsThere && (!afterFetch || State.Waiting.ContainsKey(key)))
        {
            // The phone may have written in it too, and the server keeps only the later text.
            return null;
        }
        if (change.Hash.Length == 0) return new SyncItem(kind, id, change.At);
        if (BodyOf(kind, id, mark) is not { } body) return null;
        if (Encoding.UTF8.GetByteCount(body) > SyncLimits.BodyBytes || Encoding.UTF8.GetByteCount(SyncText.Quoted(body)) >= SyncLimits.BytesPerPush - 1000)
        {
            State.UpdateChange(key, waiting => waiting with { Refusal = SyncRefusal.Size });
            return null;
        }
        State.Update(key, there => there with { Sent = change.Hash });
        return new SyncItem(kind, id, change.At, body);
    }

    /// <summary>The text to send for an item of this computer.</summary>
    private string? BodyOf(SyncKind kind, string id, SyncMark mark)
    {
        switch (kind)
        {
            case SyncKind.Card:
                return _cards.GetValueOrDefault(id)?.Encode();
            case SyncKind.Document:
                return NoteCalled(State.Notes.GetValueOrDefault(id)) is { } note ? SyncNotes.Document(note.Title, note.Text) : null;
            case SyncKind.Plan:
                return _plans.GetValueOrDefault(id)?.Plan.Encode();
            case SyncKind.Exam:
                if (PlanOfExam(id) is not { } local) return null;
                var exam = SyncExam.Of(local.Plan);
                if (mark.Body is { } there && SyncExam.Decode(id, there) is { } theirs) exam = exam with { Topics = theirs.Topics, Others = theirs.Others };
                return exam.Encode();
            case SyncKind.Tick:
                if (TickOf(id, mark.Body) is not { } tick || !_plans.TryGetValue(tick.Plan, out var plan)) return null;
                return (tick with { Done = plan.Done.Contains(tick.Task) }).Encode();
            case SyncKind.Day:
                return _days.GetValueOrDefault(id)?.Encode();
            default:
                return null;
        }
    }

    private static SyncTick? TickOf(string id, string? body) => body is null ? null : SyncTick.Decode(id, body);

    /// <summary>
    /// Thambi deletes cards and notes one at a time. When many are gone at once and not one is left, their
    /// file was damaged or their folder is gone: the phone keeps them and they come back.
    /// </summary>
    private bool StoreWasLost(SyncGroup group)
    {
        if (group == SyncGroup.Plans) return false;
        var (kind, limit) = group == SyncGroup.Cards ? (SyncKind.Card, 20) : (SyncKind.Document, 5);
        var gone = new List<string>();
        foreach (var (key, mark) in State.Items)
        {
            if (!mark.IsThere || mark.Change?.Hash == "" || SyncItem.Parts(key) is not (var itsKind, var id) || itsKind != kind) continue;
            if (kind == SyncKind.Card ? _cards.ContainsKey(id) : NoteCalled(State.Notes.GetValueOrDefault(id)) is not null) return false;
            gone.Add(id);
        }
        if (gone.Count < limit) return false;
        foreach (var id in gone)
        {
            State.Items.Remove(SyncItem.KeyOf(kind, id));
            if (kind == SyncKind.Document) State.Notes.Remove(id);
        }
        return true;
    }

    private void WeighCards()
    {
        foreach (var card in _cards.Values)
        {
            var key = SyncItem.KeyOf(SyncKind.Card, card.Id);
            Weigh(key, card.Hash, MadeAt(card));
            if (!card.Fits) State.UpdateChange(key, change => change with { Refusal = SyncRefusal.Unfit });
        }
        WeighMissing(SyncKind.Card, _cards.ContainsKey);
    }

    /// <summary>A card that was only reviewed was changed when it was reviewed. A new one when it was made.</summary>
    private long? MadeAt(SyncCard? card)
    {
        if (card is null) return null;
        if (State.MarkOf(SyncItem.KeyOf(SyncKind.Card, card.Id)) is not { Hash.Length: > 0 } mark) return Math.Max(card.Created, card.LastReview ?? card.Created);
        return FirstHalf(mark.Hash) == FirstHalf(card.Hash) ? card.LastReview : null;
    }

    private void WeighMissing(SyncKind kind, Func<string, bool> isHere)
    {
        foreach (var key in State.Items.Keys.ToList())
            if (SyncItem.Parts(key) is (var itsKind, var id) && itsKind == kind && !isHere(id)) Weigh(key, "", null);
    }

    private void WeighPlans()
    {
        foreach (var local in _plans.Values)
        {
            Weigh(SyncItem.KeyOf(SyncKind.Exam, SyncId.ExamOfPlan(local.Plan.Id)), HashOfExam(local), local.Created);
            Weigh(SyncItem.KeyOf(SyncKind.Plan, local.Plan.Id), SyncText.Hash(local.Plan.Encode()), local.Created);
            foreach (var task in local.Done)
            {
                var tick = new SyncTick(local.Plan.Id, task, true);
                Weigh(SyncItem.KeyOf(SyncKind.Tick, tick.Id), SyncText.Hash(tick.Encode()), null, tick.Encode());
            }
        }
        foreach (var (key, mark) in State.Items.ToList())
        {
            if (SyncItem.Parts(key) is not (var kind, var id)) continue;
            if (kind == SyncKind.Tick)
            {
                // Taking a tick back is written down, not deleted: an old tick of a phone that was off for a
                // month must not come back.
                if (TickOf(id, mark.Body) is not { } tick || !_plans.TryGetValue(tick.Plan, out var local)) Weigh(key, "", null);
                else if (!local.Done.Contains(tick.Task)) Weigh(key, SyncText.Hash((tick with { Done = false }).Encode()), null);
            }
            else if (kind == SyncKind.Exam && PlanOfExam(id) is null)
            {
                // An exam the student added something to on the phone is theirs now.
                if (mark.Body is { } body && SyncExam.Decode(id, body) is { HasMore: true }) State.Items.Remove(key);
                else Weigh(key, "", null);
            }
        }
        WeighMissing(SyncKind.Plan, _plans.ContainsKey);
        // Days are never deleted: a day that is no longer kept here still counts.
        foreach (var row in _days.Values) Weigh(SyncItem.KeyOf(SyncKind.Day, row.Id), SyncText.Hash(row.Encode()), null);
    }

    /// <summary>Only of the two fields this computer writes.</summary>
    private static string HashOfExam(SyncLocalPlan local) => SyncText.Hash(SyncExam.Of(local.Plan).Encode());

    // ---- notes and their files

    private HashSet<string> TitlesInUse() => State.Notes.Values.Select(Lower).ToHashSet();

    private void WeighNotes()
    {
        FollowRenames();
        var named = TitlesInUse();
        foreach (var title in _notes.Keys.Where(title => !named.Contains(title)).Order(StringComparer.Ordinal)) State.Notes[_newId()] = _notes[title].Title;
        foreach (var (id, title) in State.Notes.ToList())
        {
            var key = SyncItem.KeyOf(SyncKind.Document, id);
            Weigh(key, _noteHashes.GetValueOrDefault(Lower(title), ""), NoteCalled(title)?.Modified);
            if (!State.Items.ContainsKey(key)) State.Notes.Remove(id);
        }
    }

    /// <summary>A file that is gone and a new file with the same text under its heading are one note.</summary>
    private void FollowRenames()
    {
        var gone = new List<(string Text, string Id)>();
        foreach (var (id, title) in State.Notes.ToList())
        {
            if (NoteCalled(title) is { } note) State.Notes[id] = note.Title;
            else if (State.MarkOf(SyncItem.KeyOf(SyncKind.Document, id)) is { } mark) gone.Add((SecondHalf(mark.Change is { Hash.Length: > 0 } change ? change.Hash : mark.Hash), id));
        }
        var named = TitlesInUse();
        var added = _noteHashes.Where(note => !named.Contains(note.Key)).ToLookup(note => SecondHalf(note.Value), note => note.Key);
        foreach (var same in gone.GroupBy(note => note.Text, note => note.Id).Where(same => same.Key != SyncNotes.NoText && same.Count() == 1))
            if (added[same.Key].Count() == 1) State.Notes[same.Single()] = _notes[added[same.Key].Single()].Title;
    }

    /// <summary>The file that holds this note, if there is one.</summary>
    private SyncNote? OwnNote(SyncItem remote)
    {
        if (State.Notes.TryGetValue(remote.Id, out var known)) return NoteCalled(known);
        // The first time, a file that is already here is taken for the same note instead of making a second
        // one: the same text, the same text under another heading, or else the same title.
        if (remote.Body is not { } document || IsMet(SyncKind.Document) || State.Items.ContainsKey(remote.Key)) return null;
        var named = TitlesInUse();
        string hash = SyncNotes.Hash(document), title = Lower(SyncNotes.Title(document));
        var free = _notes.Keys.Where(name => !named.Contains(name)).Order(StringComparer.Ordinal).ToList();
        var found = free.Find(name => _noteHashes[name] == hash)
            ?? free.Find(name => SecondHalf(hash) != SyncNotes.NoText && SecondHalf(_noteHashes[name]) == SecondHalf(hash))
            ?? free.Find(name => name == title);
        if (found is null) return null;
        State.Notes[remote.Id] = _notes[found].Title;
        return _notes[found];
    }

    /// <summary>
    /// The file name for a note from the phone. A file that is called like its heading follows the heading;
    /// any other keeps its name.
    /// </summary>
    private string TitleFor(string document, string id, SyncNote? note)
    {
        if (note is not null)
        {
            string? heading = SyncNotes.Heading(document), own = SyncNotes.Heading(note.Text);
            if (heading is null || heading == (own ?? note.Title) || (own is null ? note.Title : SyncNotes.FileTitle(own)) != note.Title) return note.Title;
        }
        return FreeTitle(SyncNotes.Title(document), id);
    }

    /// <summary>A file name no other note has.</summary>
    private string FreeTitle(string title, string? id)
    {
        var taken = TitlesInUse();
        taken.UnionWith(_notes.Keys);
        if (id is not null && State.Notes.TryGetValue(id, out var own)) taken.Remove(Lower(own));
        taken.UnionWith(_copies);
        return SyncNotes.FreeTitle(title, taken);
    }

    /// <summary>
    /// The version that lost, in a file of its own. An empty one, or the same text under another heading, is
    /// not worth a file.
    /// </summary>
    private void KeepCopy(string title, string file, string unlike)
    {
        var document = SyncNotes.Document(title, file);
        var under = SecondHalf(SyncNotes.Hash(document));
        if (under == SyncNotes.NoText || under == SecondHalf(unlike)) return;
        var name = FreeTitle(SyncText.Cut(title, 50) + " (copy)", null);
        _copies.Add(Lower(name));
        _actions.Add(new SyncAction.KeepCopy(name, SyncNotes.File(name, SyncNotes.Copied(document))));
    }

    // ---- what came back

    /// <summary>Takes one page in. Where to fetch again from, or null when the fetch is complete.</summary>
    public int? Apply(SyncPullReply reply, int since)
    {
        if (reply.Epoch != 0) State.Epoch = reply.Epoch;
        if (IsMet(SyncKind.Document)) FollowRenames();
        foreach (var item in reply.Items) Take(item);
        // A waiting note that this page should have held and did not has a newer number, or is gone.
        var came = reply.Items.Select(item => item.Key).ToHashSet();
        foreach (var (key, rev) in State.Waiting.ToList())
            if (rev > since && rev <= reply.Rev && !came.Contains(key)) State.Waiting.Remove(key);
        State.Rev = Math.Max(State.Rev, reply.Rev);
        if (reply.UsedBytes is { } used && State.NotSent.ContainsKey(SyncRefusal.Space))
        {
            if (State.FullAt is not { } full) State.FullAt = used;
            else if (used < full) State.ForgetSpaceRefusals();
        }
        if (reply.More && reply.Rev > since) return reply.Rev;
        // All pages of a scan are on the server but some came in an earlier fetch: get them once more.
        var again = State.Scans.Where(scan => scan.Value.IsComplete && !State.HandedOver.Contains(scan.Key) && !State.AskedAgain.Contains(scan.Key)).ToList();
        if (again.Count > 0)
        {
            State.AskedAgain.UnionWith(again.Select(scan => scan.Key));
            return Math.Max(0, again.Min(scan => scan.Value.From) - 1);
        }
        State.Pictures.Clear();
        State.HandedOver.Clear();
        State.AskedAgain.Clear();
        return null;
    }

    private void Take(SyncItem remote)
    {
        State.Waiting.Remove(remote.Key);
        if (remote.Kind == SyncKind.ScanPage) TakePage(remote);
        if (SyncGroups.Of(remote.Kind) is not { } group || !_snapshot.Has(group)) return;
        switch (remote.Kind)
        {
            case SyncKind.Card: TakeCard(remote); break;
            case SyncKind.Document: TakeNote(remote); break;
            case SyncKind.Exam: TakeExam(remote); break;
            case SyncKind.Plan: TakePlan(remote); break;
            case SyncKind.Tick: TakeTick(remote); break;
            case SyncKind.Day: TakeDay(remote); break;
        }
    }

    private void TakeCard(SyncItem remote)
    {
        var own = _cards.GetValueOrDefault(remote.Id);
        var card = remote.Body is { } body ? SyncCard.Decode(remote.Id, body) : null;
        if (remote.Body is not null && card is null) return;
        if (Judge(remote, card?.Hash ?? "", own?.Hash ?? "", MadeAt(own)) is not (Verdict.Theirs or Verdict.TheirsOverOurs)) return;
        if (card is not null) _actions.Add(new SyncAction.PutCard(card));
        else if (own is not null) _actions.Add(new SyncAction.RemoveCard(remote.Id));
    }

    private void TakeNote(SyncItem remote)
    {
        var note = OwnNote(remote);
        var known = State.MarkOf(remote.Key);
        var ours = note is null ? "" : _noteHashes[Lower(note.Title)];
        string title = "", file = "", theirs = "";
        if (remote.Body is { } document)
        {
            title = TitleFor(document, remote.Id, note);
            file = SyncNotes.File(title, document);
            // Of the text as this computer will have it: a note without a heading gets one here.
            theirs = SyncNotes.Hash(SyncNotes.Document(title, file));
        }
        // Never under the student's hands: it is fetched again when the edits are saved.
        if (note is { IsBeingEdited: true } && theirs != ours && (known is null || !IsOld(remote, theirs, known)))
        {
            State.Waiting[remote.Key] = remote.Rev;
            return;
        }
        var verdict = Judge(remote, theirs, ours, note?.Modified);
        if (theirs.Length == 0)
        {
            if (note is not null && verdict is Verdict.Theirs or Verdict.TheirsOverOurs) _actions.Add(new SyncAction.TrashNote(note.Title));
            if (verdict != Verdict.Ours && !State.Items.ContainsKey(remote.Key)) State.Notes.Remove(remote.Id);
            return;
        }
        switch (verdict)
        {
            case Verdict.Same:
                return;
            case Verdict.Ours when note is not null:
                KeepCopy(title, file, ours);
                return;
            case Verdict.Ours:
                // Deleted here, but written in on the phone meanwhile: the text comes back.
                State.Update(remote.Key, mark => mark with { Change = null });
                break;
            case Verdict.TheirsOverOurs when note is not null:
                KeepCopy(note.Title, note.Text, theirs);
                break;
        }
        State.Notes[remote.Id] = title;
        if (note is null || note.Title != title || note.Text != file) _actions.Add(new SyncAction.WriteNote(title, file, note?.Title));
    }

    private void TakeExam(SyncItem remote)
    {
        var local = PlanOfExam(remote.Id);
        // Exams made on the phone stay there.
        if (local is null && !State.Items.ContainsKey(remote.Key)) return;
        var theirs = "";
        if (remote.Body is { } body)
        {
            if (SyncExam.Decode(remote.Id, body) is not { } exam) return;
            theirs = SyncText.Hash(new SyncExam(exam.Id, exam.Subject, exam.Date).Encode());
        }
        var ours = local is null ? "" : HashOfExam(local);
        if (Judge(remote, theirs, ours, local?.Created, remote.Body) is not (Verdict.Theirs or Verdict.TheirsOverOurs)) return;
        // Moved to another day or deleted on the phone. It stays that way until the plan changes here.
        if (local is null) State.Items.Remove(remote.Key);
        else State.Items[remote.Key] = new SyncMark { Hash = ours, UpdatedAt = remote.UpdatedAt, Rev = remote.Rev, Body = remote.Body };
    }

    private void TakePlan(SyncItem remote)
    {
        var local = _plans.GetValueOrDefault(remote.Id);
        // Another computer's plans are not this one's to change or delete.
        if (local is null && !State.Items.ContainsKey(remote.Key)) return;
        Remember(remote, HashOrNone(remote.Body), HashOrNone(local?.Plan.Encode()));
    }

    private static string HashOrNone(string? body) => body is null ? "" : SyncText.Hash(body);

    private void TakeTick(SyncItem remote)
    {
        var known = State.MarkOf(remote.Key);
        if (TickOf(remote.Id, remote.Body ?? known?.Body) is not { } tick) return;
        var body = tick.Encode();
        var theirs = remote.Body is null ? "" : SyncText.Hash(body);
        if (!_plans.TryGetValue(tick.Plan, out var local))
        {
            if (known is not null) Remember(remote, theirs, "", body);
            return;
        }
        if (!local.TaskIds.TryGetValue(tick.Task, out var own))
        {
            State.Items.Remove(remote.Key);
            return;
        }
        var here = tick with { Done = local.Done.Contains(tick.Task) };
        // A task that was never ticked here has nothing to say.
        var ours = here.Done || known is not null ? SyncText.Hash(here.Encode()) : "";
        var verdict = Judge(remote, theirs, ours, null, body);
        if (verdict is Verdict.Theirs or Verdict.TheirsOverOurs && theirs.Length > 0 && tick.Done != here.Done) _actions.Add(new SyncAction.SetTick(tick.Plan, own, tick.Done));
    }

    private void TakeDay(SyncItem remote)
    {
        if (remote.Id.EndsWith("-" + State.Device, StringComparison.Ordinal))
            Remember(remote, HashOrNone(remote.Body), HashOrNone(_days.GetValueOrDefault(remote.Id)?.Encode()));
        else if (remote.Body is { } body && SyncDay.Decode(remote.Id, body) is { } row)
            State.OtherDays[remote.Id] = row;
        else
            State.OtherDays.Remove(remote.Id);
    }

    private void TakePage(SyncItem remote)
    {
        if (remote.Body is not { } body)
        {
            State.Items.Remove(remote.Key);
            if (remote.Id.Length != 35 || !int.TryParse(remote.Id.AsSpan(33), NumberStyles.None, CultureInfo.InvariantCulture, out var gone)) return;
            var id = remote.Id[..32];
            if (State.Pictures.TryGetValue(id, out var seen)) State.Pictures[id] = seen.Remove(gone);
            if (!State.Scans.TryGetValue(id, out var left)) return;
            left = left with { Have = left.Have.Remove(gone) };
            if (left.Have.IsEmpty) State.Scans.Remove(id);
            else State.Scans[id] = left;
            return;
        }
        if (State.MarkOf(remote.Key)?.Change is not null)
        {
            // In the library already, and its deletion is on its way.
            State.UpdateChange(remote.Key, change => change with { At = Math.Max(change.At, remote.UpdatedAt + 1) });
            return;
        }
        if (SyncScanPage.Decode(remote.Id, body) is not { } page || State.HandedOver.Contains(page.Scan)) return;
        var scan = State.Scans.GetValueOrDefault(page.Scan) ?? new SyncScanProgress(page.Pages, ImmutableSortedSet<int>.Empty, remote.Rev, remote.UpdatedAt);
        if (scan.Pages != page.Pages) return;
        State.Scans[page.Scan] = scan with { Have = scan.Have.Add(page.Page), From = Math.Min(scan.From, remote.Rev), At = Math.Max(scan.At, remote.UpdatedAt) };
        var pictures = State.Pictures.GetValueOrDefault(page.Scan, ImmutableDictionary<int, SyncScanPage>.Empty).SetItem(page.Page, page);
        State.Pictures[page.Scan] = pictures;
        if (pictures.Count != scan.Pages) return;
        var first = pictures[1];
        _actions.Add(new SyncAction.TakeScan(new SyncScan(page.Scan, first.Title, first.Subject, Enumerable.Range(1, scan.Pages).Select(number => pictures[number].Jpeg).ToList())));
        State.HandedOver.Add(page.Scan);
        State.Pictures.Remove(page.Scan);
    }

    // ---- what the server said

    public IReadOnlyList<SyncItem> Sent(IReadOnlyList<SyncItem> batch, SyncPushReply answer, IReadOnlyList<SyncItem> left)
    {
        if (State.Epoch == 0) State.Epoch = answer.Epoch;
        var results = new Dictionary<string, SyncResult>();
        foreach (var result in answer.Results) results[result.Key] = result;
        var answered = batch.Where(item => results.ContainsKey(item.Key)).ToList();
        foreach (var item in answered) Settle(item, results[item.Key]);
        // The server answers as many as it has room for; the others go again with the next batch. With no
        // answer at all they wait for the next run, so that this always comes to an end.
        var done = (answered.Count == 0 ? batch : answered).Select(item => item.Key).ToHashSet();
        return left.Where(item => !done.Contains(item.Key)).ToList();
    }

    private void Settle(SyncItem item, SyncResult result)
    {
        if (State.MarkOf(item.Key) is not { } mark) return;
        var hash = item.Body is null ? "" : mark.Sent ?? "";
        mark = mark with { Sent = null };
        switch (result.Status)
        {
            case SyncStatus.Ok:
                mark = mark with
                {
                    Hash = hash, UpdatedAt = item.UpdatedAt, Rev = result.Rev,
                    Body = item.Kind is SyncKind.Exam or SyncKind.Tick && item.Body is not null ? item.Body : mark.Body,
                    Change = mark.Change?.Hash == hash ? null : mark.Change,
                };
                break;
            case SyncStatus.Stale:
                Keep(mark, item.Key);
                if (result.Current is not { } current || current.Key != item.Key) return;
                // Switched off and on its way out: it goes again, after the change that was in its way.
                if (SyncGroups.Of(item.Kind) is { } group && !_snapshot.Has(group)) State.UpdateChange(item.Key, change => change with { At = Math.Max(change.At, current.UpdatedAt + 1) });
                else Take(current);
                return;
            case SyncStatus.Quota:
                mark = Refused(mark, SyncRefusal.Space);
                break;
            case SyncStatus.TooLarge:
                mark = Refused(mark, SyncRefusal.Size);
                break;
            default:
                mark = Refused(mark, SyncRefusal.Unfit);
                break;
        }
        Keep(mark, item.Key);
        if (item is { Kind: SyncKind.Document, Body: null } && !State.Items.ContainsKey(item.Key)) State.Notes.Remove(item.Id);
    }

    private static SyncMark Refused(SyncMark mark, SyncRefusal refusal) => mark.Change is { } change ? mark with { Change = change with { Refusal = refusal } } : mark;
}
