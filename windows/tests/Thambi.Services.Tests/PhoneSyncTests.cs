using System.Net;
using System.Text;
using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Practice;
using Thambi.Core.Privacy;
using Thambi.Core.Sync;
using Thambi.Services.Cloud;
using Thambi.Services.Library;
using Thambi.Services.Net;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>Thambi Cloud as far as sync knows it, in memory. It keeps the same rules: the later change wins, and every change gets a number.</summary>
internal sealed class CloudInMemory
{
    public const string WhoAmI = "GET /v1/me", Push = "POST /v1/sync", DeleteData = "DELETE /v1/sync", DeleteAccount = "DELETE /v1/account";

    public CloudInMemory() => Handler = new FakeHandler(Answer);

    public FakeHandler Handler { get; }
    public string Name { get; set; } = "asha";
    public int Rev { get; set; }
    public int Epoch { get; set; } = 1;
    public int Limit { get; set; } = 20_000_000;
    public Dictionary<string, SyncItem> Items { get; set; } = [];

    /// <summary>"GET /v1/sync?since=0" and so on, and the bodies of what was pushed.</summary>
    public List<string> Calls { get; } = [];
    public List<string> Pushed { get; } = [];

    /// <summary>What goes wrong with a call, or what is answered instead.</summary>
    public Func<string, Exception?>? Fails { get; set; }
    public Func<string, (int Status, string Body)?>? Instead { get; set; }

    /// <summary>Called once, before the first call that begins like this is answered.</summary>
    public (string Call, Action Do)? Meanwhile { get; set; }

    public static string Fetch(int since) => $"GET /v1/sync?since={since}";
    public int Used => Items.Values.Sum(item => Bytes(item));
    public IReadOnlyDictionary<string, string> Documents =>
        Items.Values.Where(item => item.Kind == SyncKind.Document).Where(item => item.Body is not null).ToDictionary(item => item.Id, item => item.Body!);
    public int There(SyncKind kind) => Items.Values.Count(item => item.Kind == kind && item.Body is not null);

    /// <summary>The student's phone, which is always in step.</summary>
    public void Phone(SyncKind kind, string id, string? body, long at) => Put(new SyncItem(kind, id, at, body));

    private static int Bytes(SyncItem item) => item.Body is { } body ? Encoding.UTF8.GetByteCount(body) : 0;

    private HttpResponseMessage Answer(HttpRequestMessage request)
    {
        var call = $"{request.Method} {request.RequestUri!.PathAndQuery}";
        var sent = Handler.Requests[^1].Body ?? "";
        Calls.Add(call);
        if (call == Push) Pushed.Add(sent);
        if (Fails?.Invoke(call) is { } error) throw error;
        if (Meanwhile is { } meanwhile && call.StartsWith(meanwhile.Call, StringComparison.Ordinal))
        {
            Meanwhile = null;
            meanwhile.Do();
        }
        var (status, body) = Instead?.Invoke(call) ?? Reply(call, sent);
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private (int Status, string Body) Reply(string call, string sent)
    {
        switch (call)
        {
            case WhoAmI:
                return (200, $"{{\"name\":\"{Name}\",\"questions_left\":5}}");
            case Push:
                using (var document = JsonDocument.Parse(sent))
                {
                    if (document.RootElement.GetProperty("epoch").GetInt32() != Epoch) return (409, $"{{\"type\":\"error\",\"error\":{{\"type\":\"sync_epoch\"}},\"epoch\":{Epoch}}}");
                    var results = document.RootElement.GetProperty("items").EnumerateArray().Select(item => Put(Item(item))).ToList();
                    return (200, $"{{\"rev\":{Rev},\"epoch\":{Epoch},\"results\":[{string.Join(",", results)}]}}");
                }
            case DeleteData:
                Clear();
                return (200, $"{{\"rev\":{Rev},\"epoch\":{Epoch}}}");
            case DeleteAccount:
                Assert.Equal("""{"confirm":"delete my account"}""", sent);
                Clear();
                return (200, """{"deleted":true,"sign_in":"kept"}""");
            default:
                var since = int.Parse(call[Fetch(0)[..^1].Length..], System.Globalization.CultureInfo.InvariantCulture);
                var after = Items.Values.Where(item => item.Rev > since).OrderBy(item => item.Rev).ToList();
                var page = after.Take(100).ToList();
                var isMore = after.Count > page.Count;
                return (200, $"{{\"rev\":{(isMore ? page[^1].Rev : Rev)},\"more\":{(isMore ? "true" : "false")},\"epoch\":{Epoch},\"used_bytes\":{Used},\"limit_bytes\":{Limit},"
                    + $"\"items\":[{string.Join(",", page.Select(Text))}]}}");
        }
    }

    private void Clear()
    {
        Items.Clear();
        Rev++;
        Epoch++;
    }

    private static SyncItem Item(JsonElement item) => new(SyncKinds.FromName(item.GetProperty("kind").GetString()!)!.Value, item.GetProperty("id").GetString()!,
        SyncTime.Milliseconds(item.GetProperty("updated_at").GetString()!)!.Value, item.TryGetProperty("body", out var body) ? body.GetString() : null);

    private static string Text(SyncItem item) => $"{item.Pushed[..^1]},\"rev\":{item.Rev}}}";

    /// <summary>Takes one item in and says what became of it.</summary>
    private string Put(SyncItem item)
    {
        string Result(string status, string more = "") => $"{{\"kind\":\"{item.Kind.Name()}\",\"id\":\"{item.Id}\",\"status\":\"{status}\"{more}}}";
        if (Items.TryGetValue(item.Key, out var current) && !item.WinsOver(current)) return Result("stale", ",\"current\":" + Text(current));
        if (Used + Bytes(item) > Limit) return Result("quota");
        Rev++;
        Items[item.Key] = item with { Rev = Rev };
        return Result("ok", $",\"rev\":{Rev}");
    }
}

/// <summary>A PC with its own folder, where Thambi can be closed and opened again.</summary>
internal sealed class SyncedPc : IDisposable
{
    /// <summary>It stands still until the test moves it. The one timer runs out when the test says so.</summary>
    private sealed class HandClock : TimeProvider
    {
        public long Milliseconds { get; set; } = 1_798_200_000_000;
        public TimeSpan? Waiting { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Milliseconds);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new HandTimer(this);

        private sealed class HandTimer(HandClock clock) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                clock.Waiting = dueTime;
                return true;
            }

            public void Dispose() => clock.Waiting = null;
            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private readonly TempFolder _folder = new();
    private readonly HandClock _clock = new();
    private readonly CloudInMemory _cloud;

    public SyncedPc(CloudInMemory cloud)
    {
        _cloud = cloud;
        Directory.CreateDirectory(Bin);
        SignIn("one");
        Open();
    }

    public AppPaths Paths { get; private set; } = null!;
    public MemorySecrets Secrets { get; } = new();
    public SettingsStore Settings { get; private set; } = null!;
    public StudyLibraryStore Library { get; private set; } = null!;
    public StudyProgressStore Progress { get; private set; } = null!;
    public PracticeStore Practice { get; private set; } = null!;
    public PhoneSync Sync { get; private set; } = null!;
    public List<PhoneSyncProblem> Stops { get; } = [];

    /// <summary>The name of the note with edits that are not saved yet.</summary>
    public string? Edited { get; set; }
    public long Now => _clock.Milliseconds;
    /// <summary>How long the next look at a change waits.</summary>
    public TimeSpan? Waiting => _clock.Waiting;
    private string Bin => _folder.File("Recycle Bin");
    public string NoteFile(string title) => Path.Combine(Paths.NotesDirectory, title + ".md");
    public string CardsFile => Path.Combine(Paths.PracticeDirectory, "cards.json");

    public void SignIn(string who) => Secrets.Values[SecretKind.ThambiCloud] = "thb_" + who.PadRight(43, 'a');

    /// <summary>Thambi is opened, or closed and opened again.</summary>
    public void Open()
    {
        Close();
        var model = new AnsweringModel((_, _) => throw new InvalidOperationException("Sync never asks the AI"));
        // As ThambiHost does it.
        Paths = new AppPaths(_folder.Path);
        Paths.EnsureCreated();
        Settings = new SettingsStore(Paths.SettingsFile);
        Library = new StudyLibraryStore(Paths.LibraryDirectory, Paths.NotesDirectory, new MaterialReader(), () => []);
        Progress = new StudyProgressStore(Paths.PracticeDirectory, () => new DateOnly(2026, 12, 25));
        Practice = new PracticeStore(Paths.PracticeDirectory, model, Library, progress: Progress);
        var plans = new PlanStore(Paths.PracticeDirectory, model, Library, new MaterialReader(), () => new DateOnly(2026, 12, 25), progress: Progress);
        Sync = new PhoneSync(Paths, Secrets, () => "https://cloud.example.test", Settings, Practice, plans, Progress, Library,
            switchTo: Switch, delete: path => File.Move(path, Path.Combine(Bin, Path.GetFileName(path)), overwrite: true), handler: _cloud.Handler, time: _clock)
        {
            IsNoteBeingEdited = path => path == (Edited is null ? null : NoteFile(Edited)),
        };
        Sync.Stopped += Stops.Add;
    }

    private void Close() => Sync?.Dispose();

    public void Switch(bool isOn) => Settings.Update(settings => settings with { PhoneSyncEnabled = isOn });

    public async Task StartAsync()
    {
        Sync.Start();
        await Sync.FinishAsync();
    }

    /// <summary>The student reads what is sent and presses "Turn on".</summary>
    public async Task TurnOnAsync()
    {
        await StartAsync();
        Assert.True(Sync.Explained());
        Switch(true);
        await Sync.FinishAsync();
    }

    /// <summary>A little over three minutes later.</summary>
    public async Task RunAsync(PhoneSyncReason reason = PhoneSyncReason.Button)
    {
        _clock.Milliseconds += 200_000;
        Sync.Sync(reason);
        await Sync.FinishAsync();
    }

    public void Write(string title, string text, long? at = null)
    {
        File.WriteAllText(NoteFile(title), text);
        File.SetLastWriteTimeUtc(NoteFile(title), DateTimeOffset.FromUnixTimeMilliseconds(at ?? Now).UtcDateTime);
    }

    /// <summary>As it is sent: a file may go without the heading that is its name.</summary>
    public string? Text(string title) => File.Exists(NoteFile(title)) ? SyncNotes.Document(title, File.ReadAllText(NoteFile(title))) : null;

    public IReadOnlyList<string> Titles => Names(Paths.NotesDirectory).Where(name => name.EndsWith(".md", StringComparison.Ordinal)).Select(name => name[..^3]).ToList();
    public IReadOnlyList<string> InTheBin => Names(Bin);
    private static IReadOnlyList<string> Names(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal).ToList() : [];

    public void Dispose()
    {
        Close();
        _folder.Dispose();
    }
}

/// <summary>"Send to my phone" as a whole, with real stores and files, against a stand-in for Thambi Cloud. Nothing connects anywhere.</summary>
public class PhoneSyncTests
{
    private const string Scan = "0123456789abcdef0123456789abcdef";

    private static StudyCard Card(string front = "What is a heap?") => new()
    {
        Front = front, Back = "A tree in an array", Subject = "DSA",
        CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(1_798_000_000_000), Due = DateTimeOffset.FromUnixTimeMilliseconds(1_798_000_000_000),
    };

    /// <summary>One card, one note and one study day, all of them sent.</summary>
    private static async Task<SyncedPc> SyncedAsync(CloudInMemory cloud)
    {
        var pc = new SyncedPc(cloud);
        pc.Practice.Add(Card());
        pc.Progress.RecordReview();
        pc.Library.SaveNote("Cells", "# Cells\n\nSmall rooms");
        pc.Write("Cells", "# Cells\n\nSmall rooms");
        await pc.TurnOnAsync();
        Assert.Null(pc.Sync.Status.Problem);
        cloud.Calls.Clear();
        cloud.Pushed.Clear();
        return pc;
    }

    // ---------------------------------------------------------------- when it runs

    [Fact]
    public async Task NothingIsSent_BeforeTheStudentHasSeenWhatIsSent()
    {
        var cloud = new CloudInMemory();
        using var pc = new SyncedPc(cloud);
        pc.Write("Cells", "# Cells\n\nSmall rooms");
        await pc.StartAsync();
        pc.Switch(true);
        await pc.RunAsync();
        Assert.False(pc.Sync.Status.IsOn);
        Assert.False(File.Exists(pc.Paths.SyncStateFile));
        for (var i = 0; i < 1000 && pc.Settings.Current.PhoneSyncEnabled; i++) await Task.Delay(5);
        Assert.False(pc.Settings.Current.PhoneSyncEnabled);

        // Nor when the settings file says that it is on.
        pc.Sync.Dispose();
        pc.Switch(true);
        pc.Open();
        Assert.True(pc.Settings.Current.PhoneSyncEnabled);
        await pc.StartAsync();
        await pc.RunAsync();
        Assert.False(pc.Sync.Status.IsOn);
        Assert.False(pc.Settings.Current.PhoneSyncEnabled);
        Assert.Empty(cloud.Calls);
        Assert.Equal(3, pc.Sync.Status.Kinds.Count);
    }

    [Fact]
    public async Task NothingIsSent_BeforeThambiMayConnect()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        pc.Open();
        await pc.RunAsync();
        Assert.Empty(cloud.Calls);
        await pc.StartAsync();
        Assert.Equal([CloudInMemory.WhoAmI, CloudInMemory.Fetch(0)], cloud.Calls);
    }

    [Fact]
    public async Task TheFirstRun_AsksWhoIsSignedInThenFetchesAndOnlyThenSends()
    {
        var cloud = new CloudInMemory();
        using var pc = new SyncedPc(cloud);
        pc.Practice.Add(Card());
        pc.Progress.RecordReview();
        pc.Write("Cells", "# Cells\n\nSmall rooms");
        await pc.TurnOnAsync();

        Assert.Equal([CloudInMemory.WhoAmI, CloudInMemory.Fetch(0), CloudInMemory.Push], cloud.Calls);
        Assert.Equal(1, cloud.There(SyncKind.Card));
        Assert.Equal(1, cloud.There(SyncKind.Day));
        Assert.Equal("# Cells\n\nSmall rooms", Assert.Single(cloud.Documents).Value);
        var status = pc.Sync.Status;
        Assert.Null(status.Problem);
        Assert.Equal(pc.Now, status.LastDone);
        Assert.Equal(20_000_000, status.Space?.Limit);
        Assert.True(status is { IsOn: true, HasSent: true, IsRunning: false });

        var state = SyncState.Decode(File.ReadAllText(pc.Paths.SyncStateFile))!;
        var settings = pc.Settings.Current;
        Assert.Equal(("asha", 1, state.Device), (settings.PhoneSyncAccount, settings.PhoneSyncEpoch, settings.PhoneSyncDevice));
    }

    [Fact]
    public async Task ItConnects_OnlyWhenThereIsAReason()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        pc.Sync.Sync(PhoneSyncReason.Window);
        await pc.Sync.FinishAsync();
        Assert.Empty(cloud.Calls);
        await pc.RunAsync(PhoneSyncReason.Change);
        Assert.Empty(cloud.Calls);
        await pc.RunAsync(PhoneSyncReason.Window);
        // Its own changes come back once, and after that only what is new.
        await pc.RunAsync(PhoneSyncReason.Window);
        Assert.Equal(CloudInMemory.Fetch(cloud.Rev), cloud.Calls[^1]);
        Assert.Equal(2, cloud.Calls.Count);

        cloud.Calls.Clear();
        pc.Library.SaveNote("Heaps", "# Heaps\n\nTrees");
        Assert.Equal(TimeSpan.FromSeconds(5), pc.Waiting);
        await pc.RunAsync(PhoneSyncReason.Change);
        Assert.Contains("# Heaps\n\nTrees", cloud.Documents.Values);
        Assert.DoesNotContain(CloudInMemory.WhoAmI, cloud.Calls);
    }

    [Fact]
    public async Task AChangeDuringARun_GetsARunOfItsOwn()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        pc.Write("Heaps", "# Heaps\n\nTrees");
        cloud.Meanwhile = (CloudInMemory.Push, () =>
        {
            pc.Write("Trees", "# Trees\n\ntyped during the push");
            pc.Sync.Sync(PhoneSyncReason.Button);
            pc.Sync.Sync(PhoneSyncReason.Change);
        });
        await pc.RunAsync();
        Assert.Equal(3, cloud.There(SyncKind.Document));
        Assert.Equal(["Cells", "Heaps", "Trees"], pc.Titles);
    }

    // ---------------------------------------------------------------- what the phone does

    [Fact]
    public async Task WhatThePhoneChanges_ArrivesHere()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        string cells = Assert.Single(cloud.Documents).Key, heaps = SyncId.New();
        cloud.Phone(SyncKind.Document, cells, "# Cells\n\nSmall rooms with walls", pc.Now + 1);
        cloud.Phone(SyncKind.Document, heaps, "# Heaps\n\nTrees", pc.Now + 1);
        cloud.Phone(SyncKind.Day, SyncId.Day("2026-12-24", "phone001"), new SyncDay("2026-12-24", "phone001", 3, 0).Encode(), pc.Now + 1);
        var reviewed = SyncCard.From(pc.Practice.Cards()[0]) with { State = CardState.Review, Reviews = 1, LastReview = pc.Now, Stability = 3 };
        cloud.Phone(SyncKind.Card, reviewed.Id, reviewed.Encode(), pc.Now + 1);
        await pc.RunAsync();

        Assert.Equal("# Cells\n\nSmall rooms with walls", pc.Text("Cells"));
        Assert.Equal("# Heaps\n\nTrees", pc.Text("Heaps"));
        Assert.Equal(["Cells", "Heaps"], pc.Library.Materials.Select(material => material.Title).Order(StringComparer.Ordinal));
        Assert.Equal(1, Assert.Single(pc.Practice.Cards()).ReviewCount);
        // Reviewed on two days: once here, and the day before on the phone.
        Assert.Equal(2, pc.Progress.Streak.Current);
        Assert.Equal(1, pc.Progress.ReviewsToday);

        cloud.Phone(SyncKind.Document, heaps, null, pc.Now + 1);
        await pc.RunAsync();
        Assert.Equal(["Cells"], pc.Titles);
        Assert.Equal(["Heaps.md"], pc.InTheBin);
    }

    [Fact]
    public async Task ANoteWithUnsavedEdits_IsNeverReplaced()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        var cells = Assert.Single(cloud.Documents).Key;
        pc.Edited = "Cells";
        cloud.Phone(SyncKind.Document, cells, "# Cells\n\nFrom the phone", pc.Now + 1);
        await pc.RunAsync();
        Assert.Equal("# Cells\n\nSmall rooms", pc.Text("Cells"));
        Assert.Null(pc.Sync.Status.Problem);

        // Nothing asks for it again while they are not saved.
        cloud.Calls.Clear();
        await pc.RunAsync(PhoneSyncReason.Change);
        Assert.Empty(cloud.Calls);

        pc.Write("Cells", "# Cells\n\nFrom this PC", at: pc.Now + 150_000);
        pc.Edited = null;
        await pc.RunAsync(PhoneSyncReason.Change);
        var texts = pc.Titles.Select(title => pc.Text(title)!).ToList();
        Assert.Equal(2, texts.Count);
        Assert.Contains("# Cells\n\nFrom this PC", texts);
        Assert.Contains(texts, text => text.Contains("From the phone", StringComparison.Ordinal));
        Assert.Equal(texts.Order(StringComparer.Ordinal), cloud.Documents.Values.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task WhatIsTypedInTheEditor_AndWhatThePhoneSends_AreBothKept()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        // As the host puts them together.
        var desk = new NoteDesk(new NotesStore(pc.Library));
        pc.Sync.IsNoteBeingEdited = desk.IsEditing;
        Assert.True(desk.Open(Assert.Single(pc.Library.Materials).Id));
        Assert.False(desk.IsEditing(pc.NoteFile("Cells")));
        desk.Edit(desk.Current!.Sheet, "Cells", "Typed here");
        Assert.True(desk.IsEditing(pc.NoteFile("cells")));
        Assert.False(desk.IsEditing(pc.NoteFile("Tissue")));

        cloud.Phone(SyncKind.Document, Assert.Single(cloud.Documents).Key, "# Cells\n\nFrom the phone", pc.Now + 1);
        await pc.RunAsync();
        Assert.Equal("# Cells\n\nSmall rooms", pc.Text("Cells"));
        Assert.Equal("Typed here", desk.Current!.Text);

        Assert.True(desk.Save());
        await pc.RunAsync();
        var texts = pc.Titles.Select(title => pc.Text(title)!).ToList();
        Assert.Equal(2, texts.Count);
        Assert.Contains(texts, text => text.Contains("Typed here", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("From the phone", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenItCanNotBeSaidWhetherANoteIsEdited_ItIsLeftAlone()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        cloud.Phone(SyncKind.Document, Assert.Single(cloud.Documents).Key, null, pc.Now + 1);
        pc.Sync.IsNoteBeingEdited = _ => throw new InvalidOperationException("the page is closing");
        await pc.RunAsync();
        Assert.Equal(["Cells"], pc.Titles);
        pc.Sync.IsNoteBeingEdited = null;
        await pc.RunAsync();
        Assert.Empty(pc.Titles);
    }

    [Fact]
    public async Task ANoteThatAnotherProgramHasOpen_StaysAndIsTriedAgain()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        cloud.Phone(SyncKind.Document, Assert.Single(cloud.Documents).Key, "# Cells\n\nFrom the phone", pc.Now + 1);
        using (new FileStream(pc.NoteFile("Cells"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await pc.RunAsync();
        Assert.Equal("# Cells\n\nSmall rooms", pc.Text("Cells"));
        Assert.Equal(PhoneSyncRules.ChangeDelay, pc.Waiting);
        await pc.RunAsync();
        Assert.Equal("# Cells\n\nFrom the phone", pc.Text("Cells"));
    }

    // ---------------------------------------------------------------- what goes wrong

    [Fact]
    public async Task WithoutAnAnswer_ItSaysWhyAndSendsLater()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        pc.Write("Offline", "Written on a train", pc.Now + 1);
        var written = pc.Now + 1;

        cloud.Fails = _ => new HttpRequestException(HttpRequestError.NameResolutionError);
        await pc.RunAsync(PhoneSyncReason.Change);
        Assert.Equal(PhoneSyncProblem.Offline, pc.Sync.Status.Problem);
        cloud.Fails = _ => new HttpRequestException(HttpRequestError.SecureConnectionError);
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.Busy, pc.Sync.Status.Problem);
        cloud.Fails = null;
        cloud.Instead = _ => (503, "");
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.Busy, pc.Sync.Status.Problem);
        // The sign-in page of a café, say.
        cloud.Instead = _ => (200, "<html>");
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.Busy, pc.Sync.Status.Problem);
        cloud.Instead = _ => (401, "{}");
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.SignInAgain, pc.Sync.Status.Problem);
        cloud.Instead = null;
        pc.Secrets.Values.Clear();
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.SignInAgain, pc.Sync.Status.Problem);
        Assert.True(pc.Sync.Status.IsOn);
        Assert.Equal(1, cloud.There(SyncKind.Document));

        pc.SignIn("one");
        await pc.RunAsync();
        Assert.Null(pc.Sync.Status.Problem);
        // With the time it was written, not the time it was sent.
        Assert.Contains(cloud.Items.Values, item => item.UpdatedAt == written && item.Body is { } body && body.Contains("train", StringComparison.Ordinal));
        Assert.Empty(pc.Stops);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"v\":1,\"device\":")]
    public async Task AStateFileThatIsLostOrDamaged_DeletesNothing(string? damage)
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        var device = pc.Settings.Current.PhoneSyncDevice;
        var there = cloud.Documents;
        if (damage is null) File.Delete(pc.Paths.SyncStateFile);
        else File.WriteAllText(pc.Paths.SyncStateFile, damage);
        pc.Write("Meanwhile", "# Meanwhile\n\nNew");
        pc.Open();
        await pc.StartAsync();

        Assert.Equal(["Cells", "Meanwhile"], pc.Titles);
        Assert.Single(pc.Practice.Cards());
        Assert.Equal(2, cloud.There(SyncKind.Document));
        Assert.All(there, note => Assert.Equal(note.Value, cloud.Documents[note.Key]));
        Assert.Equal((1, 1), (cloud.There(SyncKind.Card), cloud.There(SyncKind.Day)));
        // A new key would count every study day twice.
        Assert.Equal(device, SyncState.Decode(File.ReadAllText(pc.Paths.SyncStateFile))!.Device);
        if (damage is not null) Assert.Single(Directory.GetFiles(Path.GetDirectoryName(pc.Paths.SyncStateFile)!, "state.json.bad-*"));
    }

    [Fact]
    public async Task CardsAndNotesWhoseFilesAreGone_ComeBack()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        File.Delete(pc.CardsFile);
        Directory.Delete(pc.Paths.NotesDirectory, recursive: true);
        pc.Open();
        await pc.StartAsync();
        Assert.Equal((1, 1), (cloud.There(SyncKind.Card), cloud.There(SyncKind.Document)));
        Assert.Single(pc.Practice.Cards());
        Assert.Equal(["Cells"], pc.Titles);

        // The folder can also go while Thambi is open.
        Directory.Delete(pc.Paths.NotesDirectory, recursive: true);
        await pc.RunAsync();
        Assert.Equal(1, cloud.There(SyncKind.Document));
        Assert.Equal(["Cells"], pc.Titles);
    }

    [Fact]
    public async Task CardsThatCanNotBeReadJustNow_AreNotDeletedThere()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        using (new FileStream(pc.CardsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) pc.Open();
        Assert.Empty(pc.Practice.Cards());
        await pc.StartAsync();
        await pc.RunAsync();
        Assert.Equal(1, cloud.There(SyncKind.Card));
        pc.Open();
        await pc.StartAsync();
        Assert.Single(pc.Practice.Cards());
        Assert.Equal(1, cloud.There(SyncKind.Card));
    }

    [Fact]
    public async Task ANoteIsDeletedThere_OnlyWhenItsFileIsGone()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        // The library's list lost it: the file is there.
        pc.Library.Remove(pc.Library.Materials.Single(material => material.Title == "Cells").Id);
        await pc.RunAsync();
        Assert.Equal(1, cloud.There(SyncKind.Document));

        // No text any more, after a fault of the disk: not deleted either.
        File.WriteAllBytes(pc.NoteFile("Cells"), [0xC3, 0x28, 0xC3]);
        await pc.RunAsync();
        Assert.Equal("# Cells\n\nSmall rooms", Assert.Single(cloud.Documents).Value);

        File.Delete(pc.NoteFile("Cells"));
        await pc.RunAsync(PhoneSyncReason.Change);
        Assert.Equal(0, cloud.There(SyncKind.Document));
    }

    [Fact]
    public async Task AFolderThatGoesAwayDuringARun_LosesNothingOfThePhone()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        cloud.Phone(SyncKind.Document, SyncId.New(), "# Heaps\n\nFrom the phone", pc.Now + 1);
        var elsewhere = pc.Paths.NotesDirectory + " elsewhere";
        cloud.Meanwhile = ("GET /v1/sync", () => Directory.Move(pc.Paths.NotesDirectory, elsewhere));
        await pc.RunAsync();
        Assert.Equal(2, cloud.There(SyncKind.Document));
        Directory.Move(elsewhere, pc.Paths.NotesDirectory);
        await pc.RunAsync();
        Assert.Equal(["Cells", "Heaps"], pc.Titles);
        Assert.Equal(2, cloud.There(SyncKind.Document));
    }

    [Fact]
    public async Task WhileTheStateCanNotBeSaved_NothingIsSent()
    {
        var cloud = new CloudInMemory();
        using var pc = new SyncedPc(cloud);
        pc.Write("Cells", "# Cells\n\nSmall rooms");
        Directory.CreateDirectory(pc.Paths.SyncStateFile);
        await pc.TurnOnAsync();
        Assert.Equal(PhoneSyncProblem.NotSaved, pc.Sync.Status.Problem);
        Assert.Empty(cloud.Calls);
        Directory.Delete(pc.Paths.SyncStateFile);
        await pc.RunAsync();
        Assert.Null(pc.Sync.Status.Problem);
        Assert.Equal(1, cloud.There(SyncKind.Document));
    }

    [Fact]
    public async Task WhatCanNotBeSavedHere_ComesAgainAndIsNotDeletedThere()
    {
        var cloud = new CloudInMemory();
        using var pc = new SyncedPc(cloud);
        await pc.TurnOnAsync();
        cloud.Phone(SyncKind.Document, SyncId.New(), "# Only on the phone\n\nLast night", pc.Now + 1);
        Directory.Delete(pc.Paths.NotesDirectory);
        File.WriteAllText(pc.Paths.NotesDirectory, "in the way");
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.NotSaved, pc.Sync.Status.Problem);
        Assert.Equal(PhoneSyncProblem.NotSaved, await pc.Sync.DeleteSyncedDataAsync());
        Assert.Equal(1, cloud.There(SyncKind.Document));
        Assert.True(pc.Sync.Status.IsOn);

        File.Delete(pc.Paths.NotesDirectory);
        Assert.Null(await pc.Sync.DeleteSyncedDataAsync());
        Assert.Equal("# Only on the phone\n\nLast night", pc.Text("Only on the phone"));
        Assert.Empty(cloud.Items);
    }

    [Fact]
    public async Task WhatHasNoSpace_IsCountedAndNotSentAgainAndAgain()
    {
        var cloud = new CloudInMemory { Limit = 3000 };
        using var pc = new SyncedPc(cloud);
        pc.Write("Short", "x");
        pc.Write("Long", new string('y', 5000));
        pc.Write("Too long", new string('z', 300_000));
        await pc.TurnOnAsync();
        Assert.Equal(1, pc.Sync.Status.NotSent[SyncRefusal.Space]);
        Assert.Equal(1, pc.Sync.Status.NotSent[SyncRefusal.Size]);
        Assert.Null(pc.Sync.Status.Problem);
        Assert.Equal(1, cloud.There(SyncKind.Document));

        cloud.Pushed.Clear();
        await pc.RunAsync(PhoneSyncReason.Launch);
        Assert.Empty(cloud.Pushed);
        cloud.Limit = 20_000;
        await pc.RunAsync();
        Assert.Equal([SyncRefusal.Size], pc.Sync.Status.NotSent.Keys);
        Assert.Equal(2, cloud.There(SyncKind.Document));
        Assert.Equal(3, pc.Titles.Count);
    }

    [Fact]
    public async Task AServerThatWasPutBackFromACopy_GetsEverythingAgain()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        var old = (Items: new Dictionary<string, SyncItem>(cloud.Items), cloud.Rev);
        pc.Write("Later", "# Later\n\nz");
        cloud.Phone(SyncKind.Document, SyncId.New(), "# Phone\n\nz", pc.Now + 1);
        await pc.RunAsync();
        (cloud.Items, cloud.Rev) = old;
        await pc.RunAsync();
        Assert.Equal(["Cells", "Later", "Phone"], pc.Titles);
        Assert.Empty(pc.InTheBin);
        Assert.Equal(3, cloud.There(SyncKind.Document));
    }

    [Fact]
    public async Task AFetchOfManyPages_ComesToAnEnd()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        for (var number = 0; number < 250; number++) cloud.Phone(SyncKind.Document, SyncId.New(), $"# Page {number}\n\ntext {number}", pc.Now);
        await pc.RunAsync();
        Assert.Equal(251, pc.Titles.Count);

        cloud.Instead = call => call.StartsWith("GET /v1/sync", StringComparison.Ordinal)
            ? (200, $"{{\"rev\":{int.Parse(call[(call.IndexOf('=') + 1)..], System.Globalization.CultureInfo.InvariantCulture) + 1},\"more\":true,\"epoch\":1,\"items\":[]}}")
            : null;
        cloud.Calls.Clear();
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.Busy, pc.Sync.Status.Problem);
        Assert.Equal(500, cloud.Calls.Count);
    }

    // ---------------------------------------------------------------- switches

    [Fact]
    public async Task AKindThatIsSwitchedOff_IsNotSentAndCanBeDeletedThere()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        using var other = new SyncedPc(cloud);
        await other.TurnOnAsync();
        Assert.Equal(["Cells"], other.Titles);

        Assert.True(pc.Sync.SetKind(SyncGroup.Notes, on: false));
        await pc.Sync.FinishAsync();
        pc.Write("Private", "# Private\n\nOnly here");
        await pc.RunAsync();
        Assert.Equal("# Cells\n\nSmall rooms", Assert.Single(cloud.Documents).Value);
        Assert.DoesNotContain(SyncGroup.Notes, pc.Sync.Status.Kinds);

        pc.Sync.SetKind(SyncGroup.Notes, on: true);
        await pc.Sync.FinishAsync();
        Assert.Equal(2, cloud.There(SyncKind.Document));

        cloud.Fails = _ => new HttpRequestException(HttpRequestError.NameResolutionError);
        pc.Sync.SetKind(SyncGroup.Notes, on: false, deleting: true);
        await pc.Sync.FinishAsync();
        Assert.Equal(SyncGroup.Notes, Assert.Single(pc.Sync.Status.Leaving));
        cloud.Fails = null;
        await pc.RunAsync();
        Assert.Empty(pc.Sync.Status.Leaving);
        Assert.Equal((0, 1), (cloud.There(SyncKind.Document), cloud.There(SyncKind.Card)));
        Assert.Equal(["Cells", "Private"], pc.Titles);
        // As the question before it says.
        await other.RunAsync();
        Assert.Empty(other.Titles);
        Assert.Contains("Cells.md", other.InTheBin);
    }

    [Fact]
    public async Task TurnedOffInTheMiddleOfARun_NothingMoreGoesOut()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        pc.Write("Cells", "# Cells\n\nnot sent");
        cloud.Meanwhile = ("GET /v1/sync", () => pc.Switch(false));
        await pc.RunAsync();
        Assert.Equal("# Cells\n\nSmall rooms", Assert.Single(cloud.Documents).Value);
        Assert.True(pc.Sync.Status is { IsOn: false, IsRunning: false, Problem: null });

        // Private mode shuts the door a moment before the switch says so. That is no fault.
        cloud.Fails = _ => new NetworkRefusedException(NetworkDoor.Refusal.SwitchedOff);
        pc.Switch(true);
        await pc.Sync.FinishAsync();
        Assert.True(pc.Sync.Status is { IsOn: true, IsRunning: false, Problem: null });
    }

    [Fact]
    public async Task OneStudentsNotes_NeverGoToAnotherStudent()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        cloud.Name = "ravi";
        cloud.Items = [];
        cloud.Epoch = 7;
        pc.SignIn("two");
        await pc.RunAsync();
        Assert.Equal([CloudInMemory.WhoAmI], cloud.Calls);
        Assert.Empty(cloud.Items);
        Assert.Equal([PhoneSyncProblem.OtherAccount], pc.Stops);
        Assert.True(pc.Sync.Status is { IsOn: false, Problem: PhoneSyncProblem.OtherAccount, HasSent: false });
        Assert.False(pc.Sync.WasExplained);

        // The reason is still there after the next start, until it is turned on for the new account.
        pc.Open();
        Assert.Equal(PhoneSyncProblem.OtherAccount, pc.Sync.Status.Problem);
        await pc.TurnOnAsync();
        Assert.True(pc.Sync.Status is { IsOn: true, Problem: null });
        Assert.Equal("ravi", pc.Settings.Current.PhoneSyncAccount);
        Assert.Equal(1, cloud.There(SyncKind.Document));
    }

    // ---------------------------------------------------------------- deleting

    [Fact]
    public async Task DeletingWhatIsSynced_FetchesTheRestFirstAndTurnsSendingOff()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        using var other = new SyncedPc(cloud);
        await other.TurnOnAsync();
        cloud.Phone(SyncKind.Document, SyncId.New(), "# Only on the phone\n\nLast night", pc.Now + 1);

        cloud.Fails = _ => new HttpRequestException(HttpRequestError.NameResolutionError);
        Assert.Equal(PhoneSyncProblem.Offline, await pc.Sync.DeleteSyncedDataAsync());
        Assert.True(pc.Sync.Status is { IsOn: true, IsDeleting: false });
        Assert.Equal(2, cloud.There(SyncKind.Document));
        cloud.Fails = null;

        Assert.Null(await pc.Sync.DeleteSyncedDataAsync());
        Assert.Empty(cloud.Items);
        Assert.Equal(["Cells", "Only on the phone"], pc.Titles);
        Assert.Single(pc.Practice.Cards());
        Assert.True(pc.Sync.Status is { IsOn: false, HasSent: false, LastDone: null, Problem: null });
        Assert.False(pc.Settings.Current.PhoneSyncEnabled);
        // Private mode can't turn it on again by itself.
        Assert.False(pc.Sync.WasExplained);
        Assert.Equal(cloud.Epoch, pc.Settings.Current.PhoneSyncEpoch);
        cloud.Calls.Clear();
        await pc.RunAsync();
        Assert.Empty(cloud.Calls);

        // Another computer finds out: it stops, sends nothing and deletes nothing.
        var kept = other.Titles;
        other.Write("Mine", "# Mine\n\nx");
        await other.RunAsync(PhoneSyncReason.Change);
        Assert.Equal([PhoneSyncProblem.DeletedElsewhere], other.Stops);
        Assert.True(other.Sync.Status is { IsOn: false, Problem: PhoneSyncProblem.DeletedElsewhere });
        Assert.Empty(cloud.Items);
        Assert.Equal(kept.Append("Mine"), other.Titles);
        other.Open();
        Assert.Equal(PhoneSyncProblem.DeletedElsewhere, other.Sync.Status.Problem);
        await other.StartAsync();
        other.Switch(true);
        await other.Sync.FinishAsync();
        Assert.True(other.Sync.Status is { IsOn: true, Problem: null });
        Assert.Equal(other.Titles.Count, cloud.There(SyncKind.Document));
    }

    [Fact]
    public async Task DeletingTheAccount_LeavesEverythingOnThisPc()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        cloud.Instead = call => call == CloudInMemory.DeleteAccount ? (500, "") : null;
        Assert.Equal(new PhoneSyncAccountDeletion(PhoneSyncProblem.Busy), await pc.Sync.DeleteAccountAsync());
        Assert.True(pc.Sync.Status.IsOn);
        cloud.Instead = null;
        Assert.Equal(new PhoneSyncAccountDeletion(null, IsSignInKept: true), await pc.Sync.DeleteAccountAsync());
        Assert.False(pc.Sync.Status.IsOn);
        Assert.False(pc.Sync.WasExplained);
        Assert.Equal("", pc.Settings.Current.PhoneSyncAccount);
        Assert.False(File.Exists(pc.Paths.SyncStateFile));
        Assert.Equal(["Cells"], pc.Titles);

        pc.Secrets.Values.Clear();
        Assert.Equal(PhoneSyncProblem.SignInAgain, await pc.Sync.DeleteSyncedDataAsync());
    }

    [Fact]
    public async Task DeletingWhileSendingIsOff_AsksForNothingElse()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        pc.Switch(false);
        Assert.Null(await pc.Sync.DeleteSyncedDataAsync());
        Assert.Equal([CloudInMemory.DeleteData], cloud.Calls);
        Assert.Empty(cloud.Items);
        Assert.Equal(["Cells"], pc.Titles);
    }

    [Fact]
    public async Task AfterEraseEverything_NothingIsWrittenOrSent()
    {
        var cloud = new CloudInMemory();
        using var pc = await SyncedAsync(cloud);
        pc.Write("Erased", "# Erased\n\nx");
        cloud.Meanwhile = ("GET /v1/sync", () => _ = Task.Run(pc.Sync.Dispose));
        await pc.RunAsync();
        pc.Sync.Dispose();
        Directory.Delete(Path.GetDirectoryName(pc.Paths.SyncStateFile)!, recursive: true);
        pc.Sync.Sync(PhoneSyncReason.Button);
        pc.Switch(false);
        pc.Switch(true);
        await pc.Sync.FinishAsync();
        Assert.Equal(PhoneSyncProblem.Busy, await pc.Sync.DeleteSyncedDataAsync());
        Assert.False(File.Exists(pc.Paths.SyncStateFile));
    }

    // ---------------------------------------------------------------- scans

    private static void SendPages(CloudInMemory cloud, SyncedPc pc, string scan, byte[] jpeg, int pages, params int[] numbers)
    {
        foreach (var number in numbers)
        {
            var page = new SyncScanPage(scan, number, pages, "Board", "DSA", jpeg);
            cloud.Phone(SyncKind.ScanPage, page.Id, page.Encode(), pc.Now);
        }
    }

    [Fact]
    public async Task AScan_IsAddedOnceItIsWholeAndOnlyThenDeletedThere()
    {
        var cloud = new CloudInMemory();
        using var pc = new SyncedPc(cloud);
        SendPages(cloud, pc, Scan, TestPictures.Jpeg(60, 80), 2, 1);
        await pc.TurnOnAsync();
        Assert.True(pc.Library.IsEmpty);
        Assert.Equal(1, cloud.There(SyncKind.ScanPage));

        SendPages(cloud, pc, Scan, TestPictures.Jpeg(60, 80), 2, 2);
        // The folder can't be made while a file has its name.
        File.WriteAllText(pc.Paths.FromPhoneDirectory, "in the way");
        await pc.RunAsync();
        Assert.Equal(PhoneSyncProblem.NotSaved, pc.Sync.Status.Problem);
        Assert.Equal(2, cloud.There(SyncKind.ScanPage));

        File.Delete(pc.Paths.FromPhoneDirectory);
        await pc.RunAsync();
        var added = Assert.Single(pc.Library.Materials);
        Assert.Equal(("Board", "DSA", 2), (added.Title, added.Subject, added.PageCount));
        Assert.True(File.Exists(added.SourcePath));
        Assert.Equal(0, cloud.There(SyncKind.ScanPage));
        await pc.RunAsync();
        Assert.Single(pc.Library.Materials);
    }

    [Fact]
    public async Task AScanThatCanNotBeRead_IsSaidAndNotDeleted()
    {
        var cloud = new CloudInMemory();
        using var pc = new SyncedPc(cloud);
        SendPages(cloud, pc, Scan, [0xFF, 0xD8, 0xFF, 0xE0], 1, 1);
        await pc.TurnOnAsync();
        Assert.True(pc.Sync.Status.HasUnreadableScan);
        Assert.Equal(1, cloud.There(SyncKind.ScanPage));
        Assert.True(pc.Library.IsEmpty);
    }

    // ---------------------------------------------------------------- the requests

    [Fact]
    public void WithTheSwitchOff_OnlyDeletingGoesThroughTheDoor()
    {
        static bool IsOpen(PhoneSyncCall call, NetworkDoor.Switches switches) => NetworkDoor.IsOpen(call.Purpose, call.Use, switches);
        PhoneSyncCall[] sending = [PhoneSyncCall.Account, PhoneSyncCall.Fetch(12), PhoneSyncCall.Push("{}")], deleting = [PhoneSyncCall.DeleteData, PhoneSyncCall.DeleteAccount];
        var off = new NetworkDoor.Switches();
        Assert.All(sending, call => Assert.False(IsOpen(call, off)));
        Assert.All(sending, call => Assert.True(IsOpen(call, off with { PhoneSync = true })));
        Assert.All(sending, call => Assert.False(IsOpen(call, off with { PhoneSync = true, PrivateMode = true })));
        Assert.All(deleting, call => Assert.True(IsOpen(call, off with { PrivateMode = true })));
        Assert.Equal("/v1/sync?since=0", PhoneSyncCall.Fetch(-5).Path);
    }

    [Fact]
    public void OnlyARealAccessToken_IsUsed()
    {
        var secrets = new MemorySecrets();
        var cloud = new PhoneSyncCloud(secrets, () => "https://cloud.example.test", null, null);
        Assert.Null(cloud.Token);
        secrets.Values[SecretKind.ThambiCloud] = "nonsense";
        Assert.Null(cloud.Token);
    }
}
