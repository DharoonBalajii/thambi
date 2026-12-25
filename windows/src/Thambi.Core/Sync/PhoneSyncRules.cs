namespace Thambi.Core.Sync;

// "Send to my phone" as rules and words: when it runs, what an answer of Thambi Cloud means, what a
// missing file means, and every sentence the student reads about it. PhoneSync.cs in Thambi.Services does
// the work, SyncPlanner.cs decides about single items. PhoneSyncRules.swift on the Mac says and decides
// the same. No files, no network.

/// <summary>Why a run begins.</summary>
public enum PhoneSyncReason
{
    TurnedOn,
    Launch,

    /// <summary>The study window came to the front.</summary>
    Window,

    /// <summary>Something changed on this computer.</summary>
    Change,

    /// <summary>"Sync now".</summary>
    Button,
}

public enum PhoneSyncProblem
{
    Offline,

    /// <summary>Thambi Cloud is there but could not do it.</summary>
    Busy,
    SignInAgain,

    /// <summary>Something could not be saved on this computer.</summary>
    NotSaved,

    /// <summary>This one and the next switch sending off.</summary>
    DeletedElsewhere,
    OtherAccount,
}

public static class PhoneSyncRules
{
    // ---- when it runs

    /// <summary>In milliseconds. The window comes to the front many times an hour.</summary>
    public const long WindowPause = 120_000;

    /// <summary>After a change, so that a burst of them goes together.</summary>
    public static readonly TimeSpan ChangeDelay = TimeSpan.FromSeconds(5);

    /// <param name="last">When the last run began, in milliseconds. A clock that was set back does not stop it.</param>
    public static bool IsDue(PhoneSyncReason reason, long? last, long now) =>
        reason != PhoneSyncReason.Window || last is not { } began || now < began || now - began >= WindowPause;

    /// <summary>Whether a change on this computer is a reason to connect. Asked after the planner has looked.</summary>
    /// <param name="edited">Titles of notes with edits that are not saved yet: what waits for them still waits.</param>
    public static bool HasWork(SyncState state, IReadOnlySet<string> edited) =>
        state.Groups.Values.Any(progress => progress != SyncProgress.Met)
        || state.Waiting.Keys.Any(key => SyncItem.Parts(key) is (_, var id) && !(state.Notes.TryGetValue(id, out var title) && edited.Contains(title)))
        // Of a kind that is switched off nothing goes.
        || state.Items.Any(item => item.Value.Change is { Refusal: null } && (SyncGroups.OfKey(item.Key) is not { } group || state.Groups.ContainsKey(group)));

    // ---- what an answer means

    public static bool TurnsOff(PhoneSyncProblem problem) => problem is PhoneSyncProblem.DeletedElsewhere or PhoneSyncProblem.OtherAccount;

    /// <summary>Null when the answer can be read.</summary>
    /// <param name="type">The server's name for the error.</param>
    public static PhoneSyncProblem? ProblemOf(int status, string? type) => status switch
    {
        >= 200 and < 300 => null,
        401 => PhoneSyncProblem.SignInAgain,
        409 when type == "sync_epoch" => PhoneSyncProblem.DeletedElsewhere,
        _ => PhoneSyncProblem.Busy,
    };

    /// <summary>The server's name for an error, and the number it goes on with after the synced data was deleted.</summary>
    public static (string? Type, int? Epoch) ErrorIn(string body)
    {
        (string?, int?) found = default;
        SyncFields.Read<object>(body, fields =>
        {
            var type = fields.Value.TryGetProperty("error", out var error) ? SyncFields.Of(error)?.Text("type", 1, 64) : null;
            found = (type, fields.Whole("epoch", 0, int.MaxValue));
            return null;
        });
        return found;
    }

    /// <summary>One text or number of an answer, such as whose sign-in it is. Null when it isn't there or makes no sense.</summary>
    public static string? TextIn(string body, string name) => SyncFields.Read<string>(body, fields => fields.Text(name, 1, 64));
    public static int? NumberIn(string body, string name)
    {
        int? found = null;
        SyncFields.Read<object>(body, fields =>
        {
            found = fields.Whole(name, 0, int.MaxValue);
            return null;
        });
        return found;
    }

    /// <summary>The name in the settings, the same on both computers. Only the ones that switch sending off are kept.</summary>
    public static string? StoppedByName(PhoneSyncProblem? problem) => problem switch
    {
        PhoneSyncProblem.DeletedElsewhere => "deleted_elsewhere",
        PhoneSyncProblem.OtherAccount => "other_account",
        _ => null,
    };

    public static PhoneSyncProblem? StoppedBy(string? name) => name switch
    {
        "deleted_elsewhere" => PhoneSyncProblem.DeletedElsewhere,
        "other_account" => PhoneSyncProblem.OtherAccount,
        _ => null,
    };

    /// <summary>
    /// The server's numbers only go up. When its last one is lower than what was seen already, its data was
    /// put back from a copy: everything is fetched and compared again, which only adds.
    /// </summary>
    public static bool ServerIsBehind(SyncPullReply reply, SyncState state) => !reply.More && reply.Rev < state.Rev;

    /// <summary>
    /// Whether this computer is signed in to the account its state belongs to. The first time there is
    /// nothing to compare with.
    /// </summary>
    public static bool IsSameAccount(string? saved, string now) => string.IsNullOrEmpty(saved) || saved == now;

    // ---- files that are gone

    /// <summary>
    /// Kinds whose file is missing or was damaged although both sides had some of them. The store is empty
    /// then, and that must not look as if the student had deleted everything.
    /// </summary>
    public static IReadOnlySet<SyncGroup> LostKinds(SyncState state, bool cardsWereRead, bool plansWereRead, bool hasNotesFolder)
    {
        var lost = new HashSet<SyncGroup>();
        foreach (var key in state.Items.Keys)
        {
            if (SyncItem.Parts(key) is not (var kind, _)) continue;
            if (kind == SyncKind.Card && !cardsWereRead) lost.Add(SyncGroup.Cards);
            else if (kind == SyncKind.Plan && !plansWereRead) lost.Add(SyncGroup.Plans);
            else if (kind == SyncKind.Document && !hasNotesFolder) lost.Add(SyncGroup.Notes);
        }
        return lost;
    }

    /// <summary>Without marks nothing is ever deleted, on either side: these kinds start again and come back.</summary>
    public static SyncState Forgetting(IReadOnlySet<SyncGroup> kinds, SyncState state)
    {
        if (kinds.Count == 0) return state;
        var next = state.Copy();
        foreach (var kind in kinds) next.Groups.Remove(kind);
        foreach (var key in state.Items.Keys)
            if (SyncGroups.OfKey(key) is { } group && kinds.Contains(group)) next.Items.Remove(key);
        if (kinds.Contains(SyncGroup.Notes))
        {
            next.Notes.Clear();
            next.Waiting.Clear();
        }
        return next;
    }

    /// <summary>
    /// The state to go on from. The device key and the epoch are kept in the settings too: with a new key
    /// every study day would count twice, and without the epoch data that was deleted elsewhere would be
    /// sent again.
    /// </summary>
    /// <param name="saved">Null when there is no file or it could not be read.</param>
    public static SyncState StateFrom(SyncState? saved, string device, int epoch) =>
        saved ?? new SyncState(SyncId.IsDevice(device) ? device : SyncId.NewDevice(), Math.Max(0, epoch));

    /// <summary>Whether Thambi Cloud has, or is getting, this plan. One that can't be put into words any more must not look deleted then.</summary>
    public static bool Knows(Guid plan, SyncState state) => state.Items.ContainsKey(SyncItem.KeyOf(SyncKind.Plan, SyncId.Text(plan)));

    /// <summary>Something of this student is on Thambi Cloud, as far as this computer knows.</summary>
    public static bool HasSent(SyncState state) => state.Items.Values.Any(mark => mark.IsThere);

    // ---- notes and their files

    /// <summary>Whether a note from the phone still waits for edits here to be saved.</summary>
    public static bool HasWaitingNotes(SyncState state) => state.Waiting.Count > 0;

    /// <summary>File names (without ".md") of the notes both sides know.</summary>
    public static IReadOnlySet<string> KnownNotes(SyncState state) => state.Notes.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The state after some notes got another file name than the planner gave them.</summary>
    /// <param name="names">The name that was given, and the one that was used.</param>
    public static SyncState WithNames(IReadOnlyDictionary<string, string> names, SyncState state)
    {
        if (names.Count == 0) return state;
        var next = state.Copy();
        foreach (var (id, title) in state.Notes)
            if (names.TryGetValue(title, out var used)) next.Notes[id] = used;
        return next;
    }

    // ---- asking first

    /// <summary>The word that has to be typed before the account is deleted.</summary>
    public static bool IsConfirmed(string typed) => typed.Trim().ToLowerInvariant() == "delete";
}

/// <summary>What the student reads. The Mac has the same words, with "Mac" and "Trash" in them.</summary>
public static class PhoneSyncWords
{
    public const string Title = "Send to my phone";
    public const string OffBefore = "Your notes, flashcards and exam dates on your phone, and what you change there back on this PC. Nothing is sent until you turn it on.";
    public const string OffAgain = "Off. What was sent before stays on Thambi Cloud until you delete it.";

    /// <summary>In the order they are shown.</summary>
    public static readonly IReadOnlyList<SyncGroup> Kinds = [SyncGroup.Notes, SyncGroup.Cards, SyncGroup.Plans];

    public static string TitleOf(SyncGroup kind) => kind switch
    {
        SyncGroup.Notes => "My notes",
        SyncGroup.Cards => "Flashcards",
        _ => "Exam plans, exam dates and streak",
    };

    public static string DetailOf(SyncGroup kind) => kind switch
    {
        SyncGroup.Notes => "The text of every note",
        SyncGroup.Cards => "Both sides of each card, and when it is due",
        _ => "Tasks, ticks, likely questions, and how much you studied each day",
    };

    public const string Leaving = "Being deleted from Thambi Cloud";

    // ---- before it is turned on for the first time

    public const string SheetTitle = "Before you turn this on";
    public static readonly IReadOnlyList<string> SheetPoints =
    [
        "Sent: your notes, your flashcards, your exam plans with their likely questions, your exam dates, and how many reviews and minutes you studied each day. Each kind has its own switch.",
        "Not sent: your PDFs and slides, your conversations, your screen and your voice.",
        "It is stored on Thambi Cloud so that your phone can fetch it. It is not sealed like messages to friends, so whoever runs Thambi Cloud could read it.",
        "What you change on your phone comes back to this PC. Pages you scan there arrive in your library.",
        "You can delete all of it from Thambi Cloud at any time, here in Connect phone.",
    ];
    public const string SheetEnd = "Nothing has been sent until now.";

    /// <summary>One more line while private mode is on, because turning this on ends it.</summary>
    public const string SheetEndsPrivateMode = "Private mode is on. Turning this on ends it.";
    public const string SheetTurnOn = "Turn on";
    public const string SheetCancel = "Not now";

    // ---- how it is going

    public const string Syncing = "Syncing";
    public const string SyncNow = "Sync now";

    /// <summary>Times in milliseconds.</summary>
    public static string LastSynced(long? last, long now)
    {
        if (last is not { } done) return "Not synced yet";
        var minutes = (now - done) / 60_000;
        return minutes switch
        {
            < 1 => "Last synced just now",
            < 60 => $"Last synced {Count(minutes, "minute")} ago",
            < 24 * 60 => $"Last synced {Count(minutes / 60, "hour")} ago",
            _ => $"Last synced {Count(minutes / (24 * 60), "day")} ago",
        };
    }

    public static string TextOf(PhoneSyncProblem problem) => problem switch
    {
        PhoneSyncProblem.Offline => "You're offline, so Thambi tries again later.",
        PhoneSyncProblem.Busy => "Thambi Cloud didn't answer, so Thambi tries again later.",
        PhoneSyncProblem.SignInAgain => "Sign in again to keep your phone up to date.",
        PhoneSyncProblem.NotSaved => "Thambi couldn't save on this PC, so it stopped. Make some room on the disk, then press Sync now.",
        PhoneSyncProblem.DeletedElsewhere => "Your synced data was deleted from another device. Sending to your phone is off.",
        _ => "You're signed in to another account now. Sending to your phone is off.",
    };

    public const string ScanUnreadable = "A scan from your phone couldn't be read. Scan it again on your phone.";

    public const string SpaceTitle = "Space used on Thambi Cloud";

    /// <summary>"3.2 of 20 MB". Something is never shown as nothing.</summary>
    public static string Space(int used, int limit)
    {
        static string Megabytes(int bytes)
        {
            var tenths = bytes <= 0 ? 0L : Math.Max(1L, (bytes * 10L + 524_288) / 1_048_576);
            return tenths % 10 == 0 ? $"{tenths / 10}" : $"{tenths / 10}.{tenths % 10}";
        }
        return $"{Megabytes(used)} of {Megabytes(limit)} MB";
    }

    /// <summary>One line for each reason, in the order of <see cref="SyncRefusal"/>.</summary>
    public static IReadOnlyList<string> NotSent(IReadOnlyDictionary<SyncRefusal, int> counts)
    {
        var lines = new List<string>();
        foreach (var reason in Enum.GetValues<SyncRefusal>())
        {
            if (!counts.TryGetValue(reason, out var number) || number <= 0) continue;
            lines.Add(reason switch
            {
                SyncRefusal.Space => $"{Count(number, "change")} could not be sent because your space on Thambi Cloud is full. Delete something you no longer need, then press Sync now.",
                SyncRefusal.Size => number == 1 ? "1 item is too long to send. It stays on this PC." : $"{number} items are too long to send. They stay on this PC.",
                _ => number == 1
                    ? "1 item has something missing or too long, so it was not sent. It stays on this PC."
                    : $"{number} items have something missing or too long, so they were not sent. They stay on this PC.",
            });
        }
        return lines;
    }

    // ---- switching a kind off

    public static string StopTitle(SyncGroup kind) => kind switch
    {
        SyncGroup.Notes => "Stop sending your notes?",
        SyncGroup.Cards => "Stop sending your flashcards?",
        _ => "Stop sending your plans, exam dates and streak?",
    };

    /// <summary>Deleting takes a kind away from the phone and, for notes and cards, from other computers too.</summary>
    public static string StopText(SyncGroup kind) => kind switch
    {
        SyncGroup.Notes => "What was sent can stay on Thambi Cloud, or you can delete it there. Deleting takes your notes off your phone too, and moves them to the Recycle Bin on your other computers. The notes on this PC stay.",
        SyncGroup.Cards => "What was sent can stay on Thambi Cloud, or you can delete it there. Deleting takes your flashcards off your phone and your other computers too. The ones on this PC stay.",
        _ => "What was sent can stay on Thambi Cloud, or you can delete it there. Deleting takes the plans, exam dates and study days of this PC off your phone too. On this PC they stay.",
    };

    public const string StopOnly = "Stop sending";
    public const string StopAndDelete = "Stop and delete";

    // ---- deleting everything

    public const string Cancel = "Cancel";

    public const string DeleteData = "Delete synced data";
    public const string DeleteDataTitle = "Delete your synced data?";
    public const string DeleteDataText = "This deletes the notes, flashcards, exam plans, exam dates, study days and scanned pages on Thambi Cloud, and the reminders made from them. Your phone empties its copy too, with anything that was written only there. Everything on this PC and your other computers stays. Sending to your phone is switched off.";
    public const string DeleteDataDone = "Your synced data is deleted from Thambi Cloud.";

    public const string DeleteAccount = "Delete my account";
    public const string DeleteAccountTitle = "Delete your Thambi account?";
    public const string DeleteAccountGoes = "Deleted: your username, your connected phones, your online friends and the messages waiting for you, the count of what you used, and everything synced with your phone, with anything that was written only there.";
    public const string DeleteAccountStays = "Stays on this PC: your library, notes, flashcards, plans and conversations. Thambi can't answer questions until you sign in with a new account.";
    public const string DeleteAccountEnd = "This can't be undone.";
    public const string DeleteAccountPrompt = "Type delete to confirm";
    public const string DeleteAccountDone = "Your Thambi account is deleted. Your library, notes, flashcards and plans are still on this PC.";
    public const string SignInKept = "Your email and password are kept separately by Clerk, the sign-in service. To remove them too, delete the account on your Clerk account page.";

    public static string DeletingFailed(PhoneSyncProblem problem) => problem switch
    {
        PhoneSyncProblem.SignInAgain => "Sign in to your Thambi account first, then delete it here.",
        PhoneSyncProblem.NotSaved => "Thambi couldn't save on this PC what your phone had sent, so nothing was deleted. Make some room on the disk and try again.",
        _ => "Thambi Cloud didn't answer, so your data may still be there. Try again when you're online.",
    };

    /// <summary>In the question of "Erase everything", when something was sent.</summary>
    public const string ErasingKeeps = "What you sent to your phone stays on Thambi Cloud. To remove that too, cancel and press Delete synced data in Connect phone first.";

    /// <summary>In the question before one note is deleted.</summary>
    public static string NoteDeletion(bool isSent) =>
        "The Markdown file moves to the Recycle Bin." + (isSent ? " The note is deleted from your phone too, and moves to the Recycle Bin on your other computers." : "");

    private static string Count(long number, string word) => $"{number} {word}{(number == 1 ? "" : "s")}";
}
