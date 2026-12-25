using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Chat;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Services.Net;
using Thambi.Services.Storage;

namespace Thambi.Services.Social;

public enum OnlineConnection { Off, Connecting, Live, Problem }

public enum OnlineLineState { Sending, Sent, Delivered, Failed, Received, Unreadable }

/// <summary>One message in a conversation, as kept on this PC (the server never keeps text).</summary>
public sealed record OnlineLine(string Id, string FriendCode, bool IsMine, string Text, DateTimeOffset At, OnlineLineState State);

/// <summary>
/// Online friends through the Thambi server (OnlineChatStore.swift on the Mac): a profile with a
/// friend code, friend requests, end-to-end encrypted text messages and who is online, kept live
/// over the server's event stream, or by polling through a Cloudflare quick tunnel.
/// Off until the student turns it on. The private key lives in Credential Manager; messages,
/// read marks, checked safety codes and the seen list in Friends\Online on this PC, sealed (<see cref="SealedFiles"/>).
/// </summary>
public sealed class OnlineFriendsStore : IDisposable
{
    private const int MaximumStoredLines = 5000;
    private const int MaximumSeen = 20_000;

    private readonly string _directory;
    private readonly ISecretStore _secrets;
    private readonly Func<string> _server;
    private readonly SettingsStore _settings;
    private readonly IThambiLog _log;
    private readonly HttpClient _http;
    /// <summary>For taking the profile off the server, which must work after online friends is switched off.</summary>
    private readonly HttpClient _leaving;
    private readonly object _gate = new();
    /// <summary>Names this run of the app to the server when polling, so two PCs on one account each get news.</summary>
    private readonly string _pollClientId = Guid.NewGuid().ToString("N");

    private OnlineChat.Me? _me;
    private List<OnlineChat.Person> _people = [];
    private List<OnlineLine> _lines = [];
    private Dictionary<string, DateTimeOffset> _lastRead = [];
    private Dictionary<string, string> _checkedKeys = [];
    private List<string> _seen = [];
    private HashSet<string> _seenSet = [];
    private readonly SealedFiles? _files;
    /// <summary>False while the saved messages can't be opened. Until then nothing is saved over them, and no message is fetched from the server.</summary>
    private bool _hasLoaded;
    private byte[]? _identity;
    private OnlineConnection _connection = OnlineConnection.Off;
    private string? _problem;
    private CancellationTokenSource? _run;
    private Task? _runTask;
    private CancellationTokenSource? _profileUpdate;
    private Task? _profileTask;
    /// <summary>Guards starting and stopping the connection, which happen from several threads.</summary>
    private readonly object _runGate = new();
    /// <summary>Set once this PC has left: nothing is saved and no key is made until it is turned on again.</summary>
    private bool _forgotten;
    // Files are written a moment later, outside the lock, so the window never waits on the disk.
    private readonly HashSet<string> _dirty = [];
    private int _flushScheduled;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private const int MaximumResponseBytes = 1 << 20;
    private const int MaximumLineCharacters = 256 * 1024;

    public event Action? Changed;
    /// <summary>A sentence to show the student (a failed send, a server that can't be reached).</summary>
    public event Action<string>? Notice;

    /// <param name="files">Seals what is kept on the disk. Without it the files are open.</param>
    public OnlineFriendsStore(string friendsDirectory, ISecretStore secrets, Func<string> server, SettingsStore settings, IThambiLog? log = null, HttpMessageHandler? handler = null, NetworkGate? gate = null, SealedFiles? files = null)
    {
        _files = files;
        _directory = Path.Combine(friendsDirectory, "Online");
        _secrets = secrets;
        _server = server;
        _settings = settings;
        _log = log ?? NullLog.Instance;
        var limits = new NetworkLimits(Timeout.InfiniteTimeSpan) { Connect = TimeSpan.FromSeconds(20) };   // each request sets its own
        _http = NetworkGate.Client(gate, NetworkDoor.Purpose.Friends, limits, handler: handler);
        _leaving = NetworkGate.Client(gate, NetworkDoor.Purpose.Friends, limits, NetworkDoor.Use.Leaving, handler);
        LoadSaved();
    }

    // ---- What the page shows ----

    public bool IsEnabled => _settings.Current.OnlineFriendsEnabled;
    public string Name => _settings.Current.OnlineFriendsName;
    public bool ShowOnline => _settings.Current.OnlineFriendsShowOnline;
    public bool HasCloud => ThambiCloud.MessagesUri(_server()) is not null && !string.IsNullOrWhiteSpace(_secrets.Read(SecretKind.ThambiCloud));
    public OnlineChat.Me? Me { get { lock (_gate) return _me; } }
    public OnlineConnection Connection { get { lock (_gate) return _connection; } }
    public string? Problem { get { lock (_gate) return _problem; } }

    public IReadOnlyList<OnlineChat.Person> Friends
    {
        get
        {
            lock (_gate)
            {
                DateTimeOffset LastLine(string code) => _lines.LastOrDefault(l => l.FriendCode == code)?.At ?? DateTimeOffset.MinValue;
                return _people.Where(p => p.State == "friend")
                    .OrderByDescending(p => p.Online).ThenByDescending(p => LastLine(p.Code)).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            }
        }
    }

    public IReadOnlyList<OnlineChat.Person> Incoming { get { lock (_gate) return _people.Where(p => p.State == "incoming").ToArray(); } }
    public IReadOnlyList<OnlineChat.Person> Outgoing { get { lock (_gate) return _people.Where(p => p.State == "outgoing").ToArray(); } }
    public OnlineChat.Person? Person(string code) { lock (_gate) return _people.FirstOrDefault(p => p.Code == code); }

    public IReadOnlyList<OnlineLine> Conversation(string code) { lock (_gate) return _lines.Where(l => l.FriendCode == code).ToArray(); }

    public int UnreadCount(string code)
    {
        lock (_gate)
        {
            var since = _lastRead.GetValueOrDefault(code, DateTimeOffset.MinValue);
            return _lines.Count(l => l.FriendCode == code && !l.IsMine && l.At > since);
        }
    }

    public void MarkRead(string code)
    {
        lock (_gate)
        {
            var theirs = _lines.Where(l => l.FriendCode == code && !l.IsMine).ToList();
            if (theirs.Count == 0) return;
            var latest = theirs.Max(l => l.At);
            if (_lastRead.GetValueOrDefault(code, DateTimeOffset.MinValue) >= latest) return;
            _lastRead[code] = latest;
            SaveSoon("read.json");
        }
    }

    // ---- Safety codes ----

    public string? SafetyCode(OnlineChat.Person person)
    {
        if (person.PublicKey is null) return null;
        try { return OnlineChat.SafetyCode(MyPublicKey(), person.PublicKey); }
        catch (KeyUnavailableException) { return null; }
    }

    public bool IsChecked(OnlineChat.Person person) { lock (_gate) return person.PublicKey is not null && _checkedKeys.GetValueOrDefault(person.Code) == person.PublicKey; }

    /// <summary>The friend's key is not the one their code was checked with: they reinstalled, or someone is in the middle.</summary>
    public bool KeyChanged(OnlineChat.Person person)
    {
        lock (_gate) return person.PublicKey is not null && _checkedKeys.TryGetValue(person.Code, out var checkedKey) && checkedKey != person.PublicKey;
    }

    public void MarkChecked(OnlineChat.Person person)
    {
        if (person.PublicKey is null) return;
        lock (_gate)
        {
            _checkedKeys[person.Code] = person.PublicKey;
            SaveSoon("checked.json");
        }
        Changed?.Invoke();
    }

    // ---- This PC's key ----

    public sealed class KeyUnavailableException() : Exception("Credential Manager could not be read.");

    /// <summary>Made once and kept in Credential Manager. A new key is made only when there is
    /// none; if it can't be read right now this throws and the caller tries again later (a new key
    /// would show every friend a changed key and leave waiting messages unreadable).</summary>
    private byte[] MyKey()
    {
        lock (_gate)
        {
            if (_identity is not null) return _identity;
            // After leaving, a send still on its way must not make a new key.
            if (_forgotten) throw new KeyUnavailableException();
            switch (_secrets.Lookup(SecretKind.ChatIdentity))
            {
                case SecretLookup.Found found:
                    _identity = OnlineChat.KeyBytes(found.Value) ?? throw new KeyUnavailableException();
                    break;
                case SecretLookup.NotFound:
                    var key = X25519.NewPrivateKey();
                    try { _secrets.Write(SecretKind.ChatIdentity, Convert.ToBase64String(key)); }
                    catch (Exception) { throw new KeyUnavailableException(); }
                    _identity = key;
                    break;
                default:
                    throw new KeyUnavailableException();
            }
            return _identity;
        }
    }

    public string MyPublicKey() => OnlineChat.KeyString(X25519.PublicKey(MyKey()));

    // ---- Turning it on and off ----

    public void TurnOn(string rawName)
    {
        var name = (rawName ?? "").Trim();
        if (name.Length == 0) return;
        if (name.Length > 40) name = name[..40];
        lock (_gate) _forgotten = false;
        _settings.Update(s => s with { OnlineFriendsEnabled = true, OnlineFriendsName = name });
        Start();
    }

    public void TurnOff()
    {
        _settings.Update(s => s with { OnlineFriendsEnabled = false });
        StopConnection();
        SetConnection(OnlineConnection.Off, null);
    }

    public void SetShowOnline(bool show)
    {
        _settings.Update(s => s with { OnlineFriendsShowOnline = show });
        UpdateProfileSoon();
    }

    public void Rename(string rawName)
    {
        var name = (rawName ?? "").Trim();
        if (name.Length == 0 || name == Name) return;
        _settings.Update(s => s with { OnlineFriendsName = name.Length > 40 ? name[..40] : name });
        UpdateProfileSoon();
    }

    private void UpdateProfileSoon()
    {
        _profileUpdate?.Cancel();
        var cancel = new CancellationTokenSource();
        _profileUpdate = cancel;
        _profileTask = Task.Run(async () =>
        {
            try { await PutProfileAsync(cancel.Token).ConfigureAwait(false); }
            catch (Exception) { /* the connection loop puts the profile again */ }
        });
    }

    /// <summary>True once this PC has joined online friends (it may have a profile on the server).</summary>
    public bool HasJoined { get { lock (_gate) return IsEnabled || _me is not null || Name.Length > 0; } }

    /// <summary>Removes this student from online friends on the server (profile, friendships,
    /// waiting messages) and forgets everything on this PC, the key included. When the server
    /// can't be reached nothing is forgotten unless <paramref name="evenIfOffline"/>; returns
    /// whether the server confirmed.</summary>
    public async Task<bool> LeaveAndForgetAsync(bool evenIfOffline = false)
    {
        var wasEnabled = IsEnabled;
        var joined = HasJoined;
        // Stop everything that could put the profile back first, and wait for it.
        _profileUpdate?.Cancel();
        var pending = new[] { _profileTask, _runTask };
        _settings.Update(s => s with { OnlineFriendsEnabled = false });
        StopConnection();
        foreach (var task in pending)
            if (task is not null) { try { await task.ConfigureAwait(false); } catch (Exception) { } }

        var removed = !joined;
        if (!removed && HasCloud)
        {
            try { await RequestAsync("profile", HttpMethod.Delete, null, TimeSpan.FromSeconds(20), CancellationToken.None, _leaving).ConfigureAwait(false); removed = true; }
            catch (Exception) { removed = false; }
        }
        if (!removed && !evenIfOffline)
        {
            // Not if private mode was switched on meanwhile: it has closed this and remembers it.
            if (wasEnabled && !PrivateMode.Read(_settings.Current.PrivateModeText).State.IsOn) { _settings.Update(s => s with { OnlineFriendsEnabled = true }); Start(); }
            Notice?.Invoke("Couldn't reach the server, so you are still in online friends. Try again when you are online.");
            return false;
        }
        await _writer.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                _lines = []; _lastRead = []; _checkedKeys = []; _seen = []; _seenSet = []; _people = []; _me = null; _identity = null;
                _forgotten = true;
                _hasLoaded = true;   // nothing is left to load
                _dirty.Clear();
                _files?.DeleteAll(_directory);
            }
            try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        finally { _writer.Release(); }
        _settings.Update(s => s with { OnlineFriendsName = "" });
        try { _secrets.Delete(SecretKind.ChatIdentity); } catch (Exception) { }
        SetConnection(OnlineConnection.Off, null);
        return removed;
    }

    // ---- Friends ----

    /// <summary>Asks a friend by their code. Returns a problem to show, or null.</summary>
    public async Task<string?> AddFriendAsync(string raw)
    {
        if (OnlineChat.NormalizedCode(raw) is not { } code) return "A friend code looks like K7QM-2XPA.";
        if (code == Me?.Code) return "That is your own code.";
        try
        {
            await RequestAsync("friends", HttpMethod.Post, new JsonObject { ["code"] = code }, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            await RefreshFriendsAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }
        catch (Exception error) { return Words(error); }
    }

    public async Task AnswerAsync(string code, bool accept)
    {
        try { await RequestAsync("friends/answer", HttpMethod.Post, new JsonObject { ["code"] = code, ["accept"] = accept }, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) { Notice?.Invoke(Words(error)); }
        await RefreshFriendsAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public async Task RemoveAsync(string code)
    {
        LoadSaved();
        try { await RequestAsync("friends/" + Uri.EscapeDataString(code), HttpMethod.Delete, null, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) { Notice?.Invoke(Words(error)); return; }
        lock (_gate)
        {
            _lines.RemoveAll(l => l.FriendCode == code);
            _checkedKeys.Remove(code);
            SaveLines();
            SaveSoon("checked.json");
        }
        await RefreshFriendsAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // ---- Messages ----

    /// <summary>False when nothing was sent (empty, or the friend's key changed and has not been checked again).</summary>
    public bool Send(string rawText, string code)
    {
        if (OnlineChat.CleanedText(rawText) is not { } text) return false;
        if (Person(code) is { } friend && KeyChanged(friend))
        {
            Notice?.Invoke($"{friend.Name}'s safety code changed. Check the new code with them before sending.");
            return false;
        }
        var line = new OnlineLine(Guid.NewGuid().ToString(), code, true, text, DateTimeOffset.Now, OnlineLineState.Sending);
        lock (_gate) { _lines.Add(line); SaveLines(); }
        Changed?.Invoke();
        _ = DeliverAsync(line);
        return true;
    }

    public void Retry(string id)
    {
        OnlineLine? line;
        lock (_gate) line = _lines.FirstOrDefault(l => l.Id == id && l.IsMine && l.State == OnlineLineState.Failed);
        if (line is null) return;
        SetState(id, OnlineLineState.Sending);
        _ = DeliverAsync(line);
    }

    private async Task DeliverAsync(OnlineLine line)
    {
        var me = Me;
        var friend = Person(line.FriendCode);
        if (me is null || friend is not { State: "friend" } || OnlineChat.KeyBytes(friend.PublicKey) is not { } friendKey)
        {
            SetState(line.Id, OnlineLineState.Failed);
            return;
        }
        // Never seal for a key that replaced a checked one until the student checks it again.
        if (KeyChanged(friend))
        {
            SetState(line.Id, OnlineLineState.Failed);
            Notice?.Invoke($"{friend.Name}'s safety code changed. Check the new code with them before sending.");
            return;
        }
        try
        {
            var box = OnlineChat.Seal(line.Text, line.Id, line.At, MyKey(), me.Code, friendKey, friend.Code);
            var answer = await RequestAsync("send", HttpMethod.Post, new JsonObject { ["to"] = friend.Code, ["box"] = box }, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            var result = OnlineChat.Decode<OnlineChat.SendResult>(answer);
            SetState(line.Id, result?.Delivered == true ? OnlineLineState.Delivered : OnlineLineState.Sent);
        }
        catch (Exception error)
        {
            SetState(line.Id, OnlineLineState.Failed);
            Notice?.Invoke(Words(error));
        }
    }

    private void SetState(string id, OnlineLineState state)
    {
        lock (_gate)
        {
            var index = _lines.FindIndex(l => l.Id == id);
            if (index < 0) return;
            _lines[index] = _lines[index] with { State = state };
            SaveLines();
        }
        Changed?.Invoke();
    }

    /// <summary>Opens one message. True when the server may delete it: it was shown, or can never
    /// be shown (not from a friend, or sealed with keys that don't fit). False when it could not
    /// be checked right now (no friend list, Credential Manager unreadable), so it comes again.</summary>
    internal async Task<bool> ReceiveAsync(OnlineChat.Incoming incoming, CancellationToken cancellationToken)
    {
        var refreshed = false;
        if (Person(incoming.From)?.PublicKey is null)
        {
            if (!await RefreshFriendsAsync(cancellationToken).ConfigureAwait(false)) return false;
            refreshed = true;
        }
        var me = Me;
        if (me is null) return false;
        var friend = Person(incoming.From);
        if (friend is not { State: "friend" }) return true;   // not a friend: drop it
        byte[] mine;
        try { mine = MyKey(); }
        catch (KeyUnavailableException) { return false; }
        var serverAt = OnlineChat.ServerDate(incoming.SentAt) ?? DateTimeOffset.Now;

        OnlineChat.Payload? Open(OnlineChat.Person who)
        {
            if (OnlineChat.KeyBytes(who.PublicKey) is not { } key) return null;
            try { return OnlineChat.Open(incoming.Box, mine, me.Code, key, who.Code); }
            catch (OnlineChat.ChatException) { return null; }
        }
        var payload = Open(friend);
        // Their key may have changed since the list was fetched: fetch it once more and retry.
        if (payload is null && !refreshed)
        {
            if (!await RefreshFriendsAsync(cancellationToken).ConfigureAwait(false)) return false;
            if (Person(incoming.From) is { State: "friend" } fresh) payload = Open(fresh);
        }
        lock (_gate)
        {
            if (payload is null)
            {
                // Shown once, even if the server sends it again.
                if (_lines.Any(l => l.Id == "unreadable-" + incoming.Id)) return true;
                _lines.Add(new OnlineLine("unreadable-" + incoming.Id, friend.Code, false, "", serverAt, OnlineLineState.Unreadable));
                SaveLines();
            }
            else
            {
                var seenKey = friend.Code + "|" + payload.Id;
                if (!_seenSet.Add(seenKey)) return true;   // already shown once: a repeat
                _seen.Add(seenKey);
                if (_seen.Count > MaximumSeen)
                {
                    foreach (var old in _seen.Take(_seen.Count - MaximumSeen)) _seenSet.Remove(old);
                    _seen.RemoveRange(0, _seen.Count - MaximumSeen);
                }
                SaveSoon("seen.json");
                _lines.Add(new OnlineLine(payload.Id, friend.Code, false, payload.Text, OnlineChat.ShownTime(payload.At, serverAt), OnlineLineState.Received));
                SaveLines();
            }
        }
        Changed?.Invoke();
        return true;
    }

    // ---- The live connection ----

    public void Start()
    {
        lock (_runGate)
        {
            _run?.Cancel();
            _run = null;
            if (!IsEnabled) return;
            var cancel = new CancellationTokenSource();
            _run = cancel;
            _runTask = Task.Run(() => RunAsync(cancel.Token));
        }
    }

    private void StopConnection()
    {
        lock (_runGate)
        {
            _run?.Cancel();
            _run = null;
        }
        if (IsEnabled) SetConnection(OnlineConnection.Connecting, null);
    }

    /// <summary>Only the connection loop still in charge may change what the page shows.</summary>
    private void Report(CancellationToken token, OnlineConnection state, string? problem)
    {
        if (!token.IsCancellationRequested) SetConnection(state, problem);
    }

    private void SetConnection(OnlineConnection state, string? problem)
    {
        lock (_gate)
        {
            _connection = state;
            _problem = problem;
            if (state != OnlineConnection.Live) _people = _people.Select(p => p with { Online = false }).ToList();
        }
        Changed?.Invoke();
    }

    private async Task RunAsync(CancellationToken token)
    {
        var wait = 2.0;
        while (!token.IsCancellationRequested && IsEnabled)
        {
            var server = _server();
            if (!HasCloud) { Report(token, OnlineConnection.Problem, "Set up Thambi Cloud first."); return; }
            Report(token, OnlineConnection.Connecting, null);
            try
            {
                if (!LoadSaved()) throw new SavedMessagesLockedException();
                await PutProfileAsync(token).ConfigureAwait(false);
                if (ThambiCloud.UsesPolling(server)) await PollLoopAsync(token).ConfigureAwait(false);
                else await StreamAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                if (Connection == OnlineConnection.Live) wait = 2;
                Report(token, OnlineConnection.Problem, Words(error));
                _log.Warn($"Online friends connection dropped: {error.GetType().Name}");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(wait + Random.Shared.NextDouble()), token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            wait = Math.Min(60, wait * 2);   // 2, 4, 8 ... 60 seconds
        }
    }

    private async Task StreamAsync(CancellationToken token)
    {
        using var request = NewRequest("events", HttpMethod.Get, null);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await OpenStreamAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw await ServerErrorAsync(response, token).ConfigureAwait(false);
        Report(token, OnlineConnection.Live, null);
        using var pulse = CancellationTokenSource.CreateLinkedTokenSource(token);
        _ = PulseAsync(pulse.Token);
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var lines = new CappedLines(stream, MaximumLineCharacters);
            var reader = new OnlineChat.EventReader();
            while (true)
            {
                // The server sends something every 25 s; silence for 70 s means the line is dead.
                using var silence = CancellationTokenSource.CreateLinkedTokenSource(token);
                silence.CancelAfter(TimeSpan.FromSeconds(70));
                string? line;
                try { line = await lines.ReadLineAsync(silence.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("No news from the server for 70 s."); }
                if (line is null) throw new IOException("The server closed the connection.");
                if (reader.Read(line) is { } e) await ProcessAsync([e], token).ConfigureAwait(false);
            }
        }
        finally { pulse.Cancel(); }
    }

    /// <summary>The start of the answer. A network that takes the question and never answers would say "Connecting" for ever.</summary>
    private async Task<HttpResponseMessage> OpenStreamAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(token);
        patience.CancelAfter(TimeSpan.FromSeconds(70));
        try { return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, patience.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("No answer from the server for 70 s."); }
    }

    private async Task PulseAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            try { await RequestAsync("pulse", HttpMethod.Post, null, TimeSpan.FromSeconds(20), token).ConfigureAwait(false); }
            catch (Exception) { /* the stream notices a dead line by itself */ }
        }
    }

    /// <summary>For links that hold a stream back until it ends (a Cloudflare quick tunnel): ask
    /// the server for news again and again. Each ask waits up to 25 s and comes back as soon as
    /// there is news, so messages and online status still arrive within a moment.</summary>
    private async Task PollLoopAsync(CancellationToken token)
    {
        var hello = true;
        while (!token.IsCancellationRequested && IsEnabled)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var answer = await RequestAsync($"poll?client={_pollClientId}" + (hello ? "&hello=1" : ""), HttpMethod.Get, null, TimeSpan.FromSeconds(50), token).ConfigureAwait(false);
            var events = OnlineChat.PollEvents(answer) ?? throw new InvalidDataException("The server sent something Thambi can't read.");
            if (hello) Report(token, OnlineConnection.Live, null);
            hello = false;
            await ProcessAsync(events, token).ConfigureAwait(false);
            // A server that answers at once with nothing must not make this spin.
            if (events.Count == 0 && started.Elapsed < TimeSpan.FromSeconds(1))
                await Task.Delay(TimeSpan.FromSeconds(1) - started.Elapsed, token).ConfigureAwait(false);
        }
    }

    /// <summary>Handles news from the server, then acknowledges the messages dealt with (the server
    /// deletes those; anything not acknowledged comes again).</summary>
    internal async Task ProcessAsync(IReadOnlyList<OnlineChat.Event> events, CancellationToken token)
    {
        var acknowledge = new List<string>();
        foreach (var e in events)
        {
            switch (e)
            {
                case OnlineChat.Event.Hello hello:
                    Apply(hello.List);
                    break;
                case OnlineChat.Event.FriendsChanged:
                    await RefreshFriendsAsync(token).ConfigureAwait(false);
                    break;
                case OnlineChat.Event.PresenceChanged presence:
                    lock (_gate)
                    {
                        var index = _people.FindIndex(p => p.Code == presence.Presence.Code);
                        if (index >= 0) _people[index] = _people[index] with { Online = presence.Presence.Online, LastSeen = presence.Presence.LastSeen };
                    }
                    Changed?.Invoke();
                    break;
                case OnlineChat.Event.Message message:
                    if (await ReceiveAsync(message.Incoming, token).ConfigureAwait(false)) acknowledge.Add(message.Incoming.Id);
                    break;
            }
        }
        // The server deletes what is acknowledged, so the messages have to be on the disk first.
        if (acknowledge.Count == 0 || !Flush()) return;
        try { await RequestAsync("ack", HttpMethod.Post, new JsonObject { ["ids"] = new JsonArray([.. acknowledge.Select(id => (JsonNode)id)]) }, TimeSpan.FromSeconds(20), token).ConfigureAwait(false); }
        catch (Exception) { /* they come again and are recognised as repeats */ }
    }

    private void Apply(OnlineChat.FriendList list)
    {
        lock (_gate)
        {
            _me = list.Me;
            _people = list.People.Take(1000).Select(p => p.Name.Length > 60 ? p with { Name = p.Name[..60] } : p).ToList();
        }
        Changed?.Invoke();
    }

    public async Task<bool> RefreshFriendsAsync(CancellationToken token)
    {
        try
        {
            var answer = await RequestAsync("friends", HttpMethod.Get, null, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            if (OnlineChat.Decode<OnlineChat.FriendList>(answer) is not { Me: not null, People: not null } list) return false;
            Apply(list);
            return true;
        }
        catch (Exception) { return false; }
    }

    private async Task PutProfileAsync(CancellationToken token)
    {
        // Never after leaving: a rename still on its way must not join the server again.
        if (!IsEnabled || token.IsCancellationRequested) throw new OperationCanceledException();
        var publicKey = MyPublicKey();
        var answer = await RequestAsync("profile", HttpMethod.Put, new JsonObject { ["name"] = Name, ["public_key"] = publicKey, ["show_online"] = ShowOnline }, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
        if (OnlineChat.Decode<OnlineChat.Me>(answer) is { Code: not null } me) { lock (_gate) _me = me; Changed?.Invoke(); }
    }

    // ---- Requests ----

    public sealed class ServerException(int status, string? serverMessage) : Exception(serverMessage ?? $"The server said no ({status}).")
    {
        public int Status { get; } = status;
        public string? ServerMessage { get; } = serverMessage;
    }

    private HttpRequestMessage NewRequest(string path, HttpMethod method, JsonNode? body)
    {
        var uri = ThambiCloud.EndpointUri(_server(), "/v1/chat/" + path) ?? throw new ServerException(0, "Set up Thambi Cloud first.");
        var token = _secrets.Read(SecretKind.ThambiCloud);
        if (string.IsNullOrWhiteSpace(token)) throw new ServerException(0, "Set up Thambi Cloud first.");
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return request;
    }

    private async Task<string> RequestAsync(string path, HttpMethod method, JsonNode? body, TimeSpan timeout, CancellationToken token, HttpClient? through = null)
    {
        using var request = NewRequest(path, method, body);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try
        {
            using var response = await (through ?? _http).SendAsync(request, limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw await ServerErrorAsync(response, limit.Token).ConfigureAwait(false);
            return await ReadCappedAsync(response.Content, MaximumResponseBytes, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("The server took too long."); }
    }

    private static async Task<ServerException> ServerErrorAsync(HttpResponseMessage response, CancellationToken token)
    {
        string text;
        try { text = await ReadCappedAsync(response.Content, 16 * 1024, token).ConfigureAwait(false); }
        catch (InvalidDataException) { text = ""; }
        return new ServerException((int)response.StatusCode, ThambiCloud.ServerMessage(text.Length > 2000 ? text[..2000] : text));
    }

    public static string Words(Exception error) => error switch
    {
        ServerException { Status: 401 } => "The access token was not accepted.",
        ServerException { ServerMessage: { Length: > 0 } message } => message,
        ServerException server => $"The server said no ({server.Status}).",
        NetworkRefusedException refused => refused.UserMessage,
        KeyUnavailableException => "Windows couldn't read your chat key just now. Trying again.",
        SavedMessagesLockedException => "Your saved messages can't be opened right now. Trying again.",
        HttpRequestException or TimeoutException or IOException => "Can't reach the server. Trying again.",
        _ => "Something went wrong. Trying again.",
    };

    // ---- Saving ----

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private sealed class SavedMessagesLockedException : Exception;

    /// <summary>True when messages were moved aside because they could not be opened.</summary>
    public bool WereSetAside { get; private set; }

    /// <summary>What was kept the last time. False when it can't be opened right now.</summary>
    private bool LoadSaved()
    {
        lock (_gate)
        {
            if (_hasLoaded) return true;
            if (Load<List<OnlineLine>>("messages.json", []) is not { } lines || Load<Dictionary<string, DateTimeOffset>>("read.json", []) is not { } lastRead
                || Load<Dictionary<string, string>>("checked.json", []) is not { } checkedKeys || Load<List<string>>("seen.json", []) is not { } seen) return false;
            // Thambi was closed while a message was on its way. As a failed one it can be sent again.
            lines = lines.OfType<OnlineLine>().Select(line => line.State == OnlineLineState.Sending ? line with { State = OnlineLineState.Failed } : line).ToList();
            // What was done while they could not be opened is newer.
            lines.AddRange(_lines);
            foreach (var (code, at) in _lastRead)
                if (lastRead.GetValueOrDefault(code, DateTimeOffset.MinValue) < at) lastRead[code] = at;
            foreach (var (code, key) in _checkedKeys) checkedKeys[code] = key;
            _lines = lines;
            _lastRead = lastRead;
            _checkedKeys = checkedKeys;
            _seen = seen;
            _seenSet = [.. seen];
            foreach (var line in _lines.Where(l => !l.IsMine))
                if (_seenSet.Add(line.FriendCode + "|" + line.Id)) _seen.Add(line.FriendCode + "|" + line.Id);
            _hasLoaded = true;
            return true;
        }
    }

    /// <summary>Null when it can't be opened right now.</summary>
    private T? Load<T>(string name, T empty) where T : class
    {
        var path = Path.Combine(_directory, name);
        if (_files is not null)
        {
            var file = _files.Load<T>(path, text => JsonSerializer.Deserialize<T>(text, Json));
            WereSetAside |= file.State == SealedState.SetAside;
            return file.Or(empty);
        }
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? empty : empty; }
        catch (Exception) { return empty; }
    }

    /// <summary>Marks a file to be written shortly. Called with <see cref="_gate"/> held.</summary>
    private void SaveSoon(string name)
    {
        if (_forgotten || !_hasLoaded) return;
        _dirty.Add(name);
        if (Interlocked.Exchange(ref _flushScheduled, 1) == 0)
            _ = Task.Delay(300).ContinueWith(_ => Flush(), TaskScheduler.Default);
    }

    /// <summary>Copies what changed under the lock, then writes it outside the lock. False when the messages are not on the disk.</summary>
    private bool Flush()
    {
        _writer.Wait();
        try
        {
            Interlocked.Exchange(ref _flushScheduled, 0);
            List<(string Name, object Value)> work;
            lock (_gate)
            {
                if (_forgotten) { _dirty.Clear(); return true; }
                // The messages first: one that is only noted as seen would not be shown again.
                work = _dirty.OrderBy(name => name == "messages.json" ? 0 : 1).Select(name => (name, Snapshot(name))).ToList();
                _dirty.Clear();
            }
            foreach (var (name, value) in work) Write(name, value);
            return _files?.IsSaved(Path.Combine(_directory, "messages.json")) ?? true;
        }
        finally { _writer.Release(); }
    }

    private object Snapshot(string name) => name switch
    {
        "messages.json" => _lines.ToList(),
        "read.json" => new Dictionary<string, DateTimeOffset>(_lastRead),
        "checked.json" => new Dictionary<string, string>(_checkedKeys),
        "seen.json" => _seen.ToList(),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private void Write(string name, object value)
    {
        try
        {
            var path = Path.Combine(_directory, name);
            if (_files is not null)
            {
                _files.Save(path, JsonSerializer.Serialize(value, value.GetType(), Json));
                return;
            }
            DataFiles.Write(path, JsonSerializer.Serialize(value, value.GetType(), Json));
        }
        catch (Exception error) { _log.Warn($"Saving {name} failed: {error.GetType().Name}"); }
    }

    private void SaveLines()
    {
        if (_lines.Count > MaximumStoredLines) _lines.RemoveRange(0, _lines.Count - MaximumStoredLines);
        SaveSoon("messages.json");
    }

    private static async Task<string> ReadCappedAsync(HttpContent content, int maximumBytes, CancellationToken token)
    {
        if (content.Headers.ContentLength > maximumBytes) throw new InvalidDataException("The server sent too much.");
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maximumBytes) throw new InvalidDataException("The server sent too much.");
            buffer.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Lines from the event stream, each at most <paramref name="maximumCharacters"/> long.</summary>
    private sealed class CappedLines(Stream stream, int maximumCharacters)
    {
        private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
        private readonly byte[] _bytes = new byte[8192];
        private readonly char[] _chars = new char[Encoding.UTF8.GetMaxCharCount(8192)];
        private readonly StringBuilder _pending = new();
        private readonly Queue<string> _ready = new();

        public async Task<string?> ReadLineAsync(CancellationToken token)
        {
            while (_ready.Count == 0)
            {
                var read = await stream.ReadAsync(_bytes, token).ConfigureAwait(false);
                if (read == 0) return null;
                var count = _decoder.GetChars(_bytes, 0, read, _chars, 0);
                for (var i = 0; i < count; i++)
                {
                    var c = _chars[i];
                    if (c == '\n')
                    {
                        var line = _pending.ToString();
                        _ready.Enqueue(line.EndsWith('\r') ? line[..^1] : line);
                        _pending.Clear();
                    }
                    else if (_pending.Append(c).Length > maximumCharacters) throw new InvalidDataException("A line from the server was too long.");
                }
            }
            return _ready.Dequeue();
        }
    }

    public void Dispose()
    {
        lock (_runGate) _run?.Cancel();
        _profileUpdate?.Cancel();
        Flush();
        _http.Dispose();
        _leaving.Dispose();
    }
}
