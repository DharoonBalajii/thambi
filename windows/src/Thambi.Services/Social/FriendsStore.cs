using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Practice;
using Thambi.Core.Privacy;
using Thambi.Core.Social;
using Thambi.Services.Library;
using Thambi.Services.Net;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Social;

public sealed record NearbyPerson(Guid Id, string Name);

public sealed record FriendRequest(Guid Id, string Name, string Token);

public sealed record StudyInvitation(StudyFriend From, string? Subject, int Minutes);

/// <summary>
/// Friends, their live study status and the conversations with them (StudySocialStore.swift), in
/// Friends\ on this PC (sealed, <see cref="SealedFiles"/>), sent friend to friend through an <see cref="IStudyTransport"/>.
/// Off until the student turns it on. While on, this PC is visible by name to others nearby who
/// also turned it on; status and messages go only to accepted friends who proved the shared token.
/// </summary>
public sealed class FriendsStore : IDisposable
{
    private const int MaximumPendingRequests = 10;
    private const int MaximumNearbyPeople = 60;
    private const int MaximumMessagesPerMinute = 40;

    private readonly string _directory;
    private readonly IStudyTransport _transport;
    private readonly Func<bool> _isEnabled;
    private readonly Action<bool> _saveEnabled;
    private readonly StudyProgressStore? _progress;
    private readonly FocusTimer? _focus;
    private readonly PracticeStore? _practice;
    private readonly StudyLibraryStore? _library;
    private readonly IThambiLog _log;
    private readonly NetworkGate? _door;
    private readonly SealedFiles? _files;
    private readonly object _gate = new();
    /// <summary>Held while the connection is started or stopped, so that a start on another thread can't come
    /// after the student switched it off. Taken before <see cref="_gate"/>.</summary>
    private readonly object _transportGate = new();
    private bool _isClosed;
    /// <summary>Held from the copy to the disk, so that an older copy never lands on a newer one. Taken before <see cref="_gate"/>.</summary>
    private readonly object _saveGate = new();

    private StudyProfile _profile;
    private List<StudyFriend> _friends = [];
    private List<StudyMessage> _messages = [];
    private readonly HashSet<Guid> _connected = [];
    /// <summary>Friends who proved the shared token on this connection.</summary>
    private readonly HashSet<Guid> _verified = [];
    private readonly List<NearbyPerson> _nearby = [];
    private readonly List<FriendRequest> _incoming = [];
    private readonly HashSet<Guid> _sentRequests = [];
    private readonly Dictionary<Guid, string> _outgoingTokens = [];
    private readonly Dictionary<Guid, List<DateTimeOffset>> _recentArrivals = [];
    private Timer? _statusTimer;
    /// <summary>False while the saved friends can't be opened. Until then no one is connected and nothing is saved, so the saved ones are never written over.</summary>
    private bool _hasLoaded;
    /// <summary>False while this PC's own id can't be read. Friends know this PC by it, so another one is never written over it.</summary>
    private bool _hasProfile;
    /// <summary>The id is on the disk. Without that no one is met: after a restart they would not know this PC.</summary>
    private bool _profileIsSaved;
    private Timer? _nextTry;

    /// <param name="gate">Asked before other PCs can see this one: private mode closes it whatever the
    /// switch says. Without it only the switch counts (tests, with a transport of their own).</param>
    /// <param name="files">Seals friends and messages on the disk. Without it they are open files.</param>
    public FriendsStore(string friendsDirectory, IStudyTransport transport, Func<bool> isEnabled, Action<bool> saveEnabled, string defaultName,
        StudyProgressStore? progress = null, FocusTimer? focus = null, PracticeStore? practice = null, StudyLibraryStore? library = null, IThambiLog? log = null, NetworkGate? gate = null, SealedFiles? files = null, bool startsLater = false)
    {
        _directory = friendsDirectory;
        _files = files;
        _transport = transport;
        _isEnabled = isEnabled;
        _saveEnabled = saveEnabled;
        _progress = progress;
        _focus = focus;
        _practice = practice;
        _library = library;
        _log = log ?? NullLog.Instance;
        _door = gate;
        _profile = new StudyProfile(Guid.NewGuid(), StudySocial.CleanedName(defaultName));
        LoadSaved();
        _transport.Event += Handle;
        if (_focus is not null) _focus.Changed += BroadcastStatus;
        if (!startsLater) StartIfOn();
    }

    public event Action? Changed;
    /// <summary>A friend's drawing or 3D model to draw again here, by its text description.</summary>
    public event Action<string>? DrawingRequested;

    public bool IsEnabled => _isEnabled();
    public StudyProfile Profile { get { lock (_gate) return _profile; } }
    public IReadOnlyList<StudyFriend> Friends { get { lock (_gate) return StudySocial.Sorted(_friends, _verified, DateTimeOffset.Now); } }
    public IReadOnlyList<NearbyPerson> NearbyStrangers { get { lock (_gate) return _nearby.Where(p => _friends.All(f => f.Id != p.Id)).ToArray(); } }
    public IReadOnlyList<FriendRequest> IncomingRequests { get { lock (_gate) return _incoming.ToArray(); } }
    public bool HasSentRequest(Guid id) { lock (_gate) return _sentRequests.Contains(id); }
    public StudyInvitation? Invitation { get; private set; }
    /// <summary>The last drawing Thambi made here, so it can be shared.</summary>
    public (string Title, string Source)? LastDrawing { get; set; }

    public bool IsOnline(StudyFriend friend) { lock (_gate) return friend.IsOnline(DateTimeOffset.Now, _verified.Contains(friend.Id)); }

    // ---------------------------------------------------------------- turning it on

    public void SetEnabled(bool enabled)
    {
        if (enabled == IsEnabled) return;
        _saveEnabled(enabled);
        if (enabled) StartTransport(); else StopTransport();
        Changed?.Invoke();
    }

    public void SetName(string rawName)
    {
        var name = StudySocial.CleanedName(rawName);
        lock (_gate)
        {
            if (name.Length == 0 || name == _profile.Name) return;
            _profile = _profile with { Name = name };
        }
        WriteProfile();
        if (IsEnabled) StartTransport();
        Changed?.Invoke();
    }

    /// <summary>Starts, when it is switched on. For after the window is there, and for when the student has
    /// just agreed to the privacy policy. Any thread.</summary>
    public void StartIfOn()
    {
        if (IsEnabled) StartTransport();
    }

    private void StartTransport() { lock (_transportGate) StartTransportUnlocked(); }

    private void StartTransportUnlocked()
    {
        if (_isClosed || !IsEnabled) return;
        if (_door is not null && !_door.IsOpen(NetworkDoor.Purpose.LocalNetwork)) return;
        if (!LoadSaved() || !SaveProfile())
        {
            lock (_gate)
            {
                _nextTry?.Dispose();
                _nextTry = new Timer(_ => { if (IsEnabled) StartTransport(); }, null, TimeSpan.FromSeconds(60), Timeout.InfiniteTimeSpan);
            }
            return;
        }
        lock (_gate) { _connected.Clear(); _verified.Clear(); _nearby.Clear(); }
        try { _transport.Start(Profile); }
        catch (Exception error) when (error is System.Net.Sockets.SocketException or IOException)
        {
            _log.Warn($"Friends could not start: {error.GetType().Name}");
            return;
        }
        _door?.Used(NetworkDoor.Purpose.LocalNetwork);
        _statusTimer?.Dispose();
        _statusTimer = new Timer(_ =>
        {
            // It is in use for as long as others on the Wi-Fi can find this PC.
            _door?.Used(NetworkDoor.Purpose.LocalNetwork);
            BroadcastStatus();
        }, null, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(45));
    }

    private void StopTransport()
    {
        lock (_transportGate)
        {
            lock (_gate) _nextTry?.Dispose();
            _statusTimer?.Dispose();
            _statusTimer = null;
            _transport.Stop();
        }
        lock (_gate) { _connected.Clear(); _verified.Clear(); _nearby.Clear(); _incoming.Clear(); _sentRequests.Clear(); _outgoingTokens.Clear(); }
    }

    // ---------------------------------------------------------------- my status

    /// <summary>What friends see: the subject and how long, never the content.</summary>
    public StudyStatus MyStatus
    {
        get
        {
            var status = new StudyStatus { MinutesToday = _progress?.MinutesToday ?? 0, StreakDays = _progress?.Streak.Current ?? 0 };
            if (_focus is { IsRunning: true } focus)
                return status with { Activity = StudyActivity.Focusing, Subject = focus.Subject, StartedAt = focus.StartedAt ?? DateTimeOffset.Now, EndsAt = focus.EndsAt };
            if (_practice?.Quiz is { } quiz) return status with { Activity = StudyActivity.Practising, Subject = quiz.Title };
            return status;
        }
    }

    public void BroadcastStatus()
    {
        if (!IsEnabled || new StudyWire.Status(MyStatus).Encoded() is not { } data) return;
        Guid[] targets;
        lock (_gate) targets = [.. _verified];
        foreach (var id in targets) _transport.Send(id, data);
    }

    // ---------------------------------------------------------------- friends

    public StudyFriend? Friend(Guid id) { lock (_gate) return _friends.FirstOrDefault(f => f.Id == id); }

    public void SendFriendRequest(NearbyPerson person)
    {
        var token = StudySocial.NewToken();
        StudyProfile profile;
        lock (_gate)
        {
            _outgoingTokens[person.Id] = token;
            _sentRequests.Add(person.Id);
            profile = _profile;
        }
        // The one time the token travels: inside the encrypted connection, to the person asked.
        _transport.Invite(person.Id, _ => new StudyWire.Hello(profile, token).Encoded());
        Changed?.Invoke();
    }

    public void Answer(FriendRequest request, bool accept)
    {
        // They may have gone, or the minute an invitation waits is over. A friend added now would be one
        // on this PC only, and could not be asked again.
        if (accept && _transport.ChannelBinding(request.Id) is null) accept = false;
        lock (_gate)
        {
            if (_incoming.RemoveAll(r => r.Id == request.Id) == 0) accept = false;
            if (accept)
            {
                _friends.RemoveAll(f => f.Id == request.Id);
                _friends.Add(new StudyFriend { Id = request.Id, Name = request.Name, Token = request.Token });
            }
        }
        if (accept) SaveFriends();
        _transport.AnswerInvitation(request.Id, accept);
        Changed?.Invoke();
    }

    public void Remove(Guid friendId)
    {
        if (new StudyWire.Unfriend().Encoded() is { } data) _transport.Send(friendId, data);
        _transport.Disconnect(friendId);
        lock (_gate)
        {
            _friends.RemoveAll(f => f.Id == friendId);
            _messages.RemoveAll(m => m.From == friendId || m.To == friendId);
            _verified.Remove(friendId);
            _connected.Remove(friendId);
        }
        SaveFriends();
        SaveMessages();
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- messages

    public IReadOnlyList<StudyMessage> Conversation(Guid friendId) { lock (_gate) return StudySocial.Conversation(friendId, _messages); }
    public int UnreadCount(Guid friendId) { lock (_gate) return StudySocial.UnreadCount(friendId, _messages); }
    public int TotalUnread { get { lock (_gate) return _messages.Count(m => m.From != _profile.Id && !m.IsRead); } }

    public void MarkRead(Guid friendId)
    {
        var changed = false;
        lock (_gate)
            for (var i = 0; i < _messages.Count; i++)
                if (_messages[i].From == friendId && !_messages[i].IsRead) { _messages[i] = _messages[i] with { IsRead = true }; changed = true; }
        if (changed) { SaveMessages(); Changed?.Invoke(); }
    }

    /// <summary>Sends now if the friend is connected; otherwise it waits and goes when they next connect.</summary>
    public void Send(string rawText, Guid friendId, StudySharedItem? attachment = null)
    {
        var text = StudySocial.CleanedMessageText(rawText);
        if (text.Length == 0 && attachment is null) return;
        StudyMessage message;
        lock (_gate)
        {
            message = new StudyMessage { From = _profile.Id, To = friendId, Text = text, Attachment = attachment };
            _messages.Add(message);
        }
        SaveMessages();
        Deliver(message);
        Changed?.Invoke();
    }

    private void Deliver(StudyMessage message)
    {
        bool verified;
        lock (_gate) verified = _verified.Contains(message.To);
        if (verified && new StudyWire.Message(message).Encoded() is { } data) _transport.Send(message.To, data);
    }

    public void InviteToStudy(Guid friendId, string? subject, int minutes)
    {
        if (new StudyWire.StudyTogether(subject, minutes).Encoded() is { } data) _transport.Send(friendId, data);
        _focus?.Start(minutes, subject);
        Send($"Let's focus{(subject is null ? "" : $" on {subject}")} for {minutes} min. I've started.", friendId);
    }

    public void AcceptInvitation()
    {
        if (Invitation is not { } invitation) return;
        _focus?.Start(invitation.Minutes, invitation.Subject);
        Send("I'm in. Starting now.", invitation.From.Id);
        Invitation = null;
        Changed?.Invoke();
    }

    public void DeclineInvitation()
    {
        Invitation = null;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- using what a friend shared

    public string? SaveSharedNote(string title, string markdown) =>
        _library?.SaveNote(title, markdown.StartsWith("# ", StringComparison.Ordinal) ? markdown : $"# {title}\n\n{markdown}");

    public int AddSharedCards(string subject, IEnumerable<SharedCard> cards) =>
        _practice is null ? 0 : cards.Count(card => _practice.Add(new StudyCard { Front = card.Front, Back = card.Back, Subject = subject, Origin = CardOrigin.Typed }));

    public void OpenSharedDrawing(string source) => DrawingRequested?.Invoke(source);

    // ---------------------------------------------------------------- what arrives

    private void Handle(TransportEvent transportEvent)
    {
        try { HandleUnsafe(transportEvent); }
        catch (Exception error) when (error is not OutOfMemoryException) { _log.Warn($"Friends: an event was dropped ({error.GetType().Name})"); }
        Changed?.Invoke();
    }

    private void HandleUnsafe(TransportEvent transportEvent)
    {
        switch (transportEvent)
        {
            case TransportEvent.Found(var id, var rawName):
            {
                var name = StudySocial.CleanedName(rawName);
                StudyFriend? friend;
                StudyProfile profile;
                lock (_gate)
                {
                    friend = _friends.FirstOrDefault(f => f.Id == id);
                    if (_nearby.Count >= MaximumNearbyPeople && _nearby.All(p => p.Id != id) && friend is null) return;
                    _nearby.RemoveAll(p => p.Id == id);
                    _nearby.Add(new NearbyPerson(id, name.Length == 0 ? "Someone" : name));
                    profile = _profile;
                    if (friend is null || _connected.Contains(id)) return;
                }
                // Between friends the one with the smaller id calls, so they don't both call at once.
                if (string.CompareOrdinal(profile.Id.ToString("D").ToUpperInvariant(), id.ToString("D").ToUpperInvariant()) < 0)
                    _transport.Invite(id, binding => new StudyWire.Hello(profile, StudySocial.TokenProof(friend.Token, binding, profile.Id)).Encoded());
                break;
            }
            case TransportEvent.Lost(var id):
                lock (_gate) _nearby.RemoveAll(p => p.Id == id);
                break;
            case TransportEvent.Invited(var id, var helloData):
            {
                if (StudyWire.Decoded(helloData) is not StudyWire.Hello(var theirProfile, var token) || theirProfile.Id != id)
                {
                    _transport.AnswerInvitation(id, false);
                    return;
                }
                var binding = _transport.ChannelBinding(id);
                bool? answer;
                lock (_gate)
                {
                    if (_friends.FirstOrDefault(f => f.Id == id) is { } friend)
                        answer = binding is not null && StudySocial.ProofMatches(token, friend.Token, binding, id);
                    else if (!token.StartsWith(StudySocial.ProofPrefix, StringComparison.Ordinal) && token.Length is >= 36 and <= 200
                             && (_incoming.Count < MaximumPendingRequests || _incoming.Any(r => r.Id == id)))
                    {
                        _incoming.RemoveAll(r => r.Id == id);
                        _incoming.Add(new FriendRequest(id, StudySocial.CleanedName(theirProfile.Name), token));
                        answer = null;
                    }
                    else answer = false;
                }
                if (answer is { } decided) _transport.AnswerInvitation(id, decided);
                break;
            }
            case TransportEvent.Connected(var id):
            {
                StudyFriend? friend;
                var added = false;
                lock (_gate)
                {
                    _connected.Add(id);
                    // My request was accepted: the friendship starts with the token I proposed.
                    if (_friends.All(f => f.Id != id) && _outgoingTokens.Remove(id, out var token))
                    {
                        var name = _nearby.FirstOrDefault(p => p.Id == id)?.Name ?? "Friend";
                        _friends.Add(new StudyFriend { Id = id, Name = name, Token = token });
                        _sentRequests.Remove(id);
                        added = true;
                    }
                    friend = _friends.FirstOrDefault(f => f.Id == id);
                }
                if (added) SaveFriends();
                if (friend is not null && _transport.ChannelBinding(id) is { } binding
                    && new StudyWire.Hello(Profile, StudySocial.TokenProof(friend.Token, binding, Profile.Id)).Encoded() is { } hello)
                    _transport.Send(id, hello);
                break;
            }
            case TransportEvent.Disconnected(var id):
                lock (_gate)
                {
                    _connected.Remove(id);
                    _verified.Remove(id);
                    _sentRequests.Remove(id);
                    _outgoingTokens.Remove(id);
                    // Nobody waits for the answer any more.
                    if (_transport.ChannelBinding(id) is null) _incoming.RemoveAll(r => r.Id == id);
                }
                break;
            case TransportEvent.Received(var id, var data):
                if (StudyWire.Decoded(data) is { } wire) Receive(wire, id);
                break;
        }
    }

    private void Receive(StudyWire wire, Guid id)
    {
        var replies = new List<byte[]>();
        var friendsChanged = false;
        var messagesChanged = false;
        var waiting = Array.Empty<StudyMessage>();
        lock (_gate)
        {
            var index = _friends.FindIndex(f => f.Id == id);
            if (index < 0) return;
            if (wire is StudyWire.Hello(var theirProfile, var proof))
            {
                if (theirProfile.Id != id || _transport.ChannelBinding(id) is not { } binding
                    || !StudySocial.ProofMatches(proof, _friends[index].Token, binding, id)) return;
                _verified.Add(id);
                var name = StudySocial.CleanedName(theirProfile.Name);
                _friends[index] = _friends[index] with { Name = name.Length > 0 ? name : _friends[index].Name, LastSeen = DateTimeOffset.Now };
                friendsChanged = true;
                waiting = _messages.Where(m => m.To == id && m.From == _profile.Id && !m.IsDelivered).ToArray();
            }
            // Everything else counts only from a friend who proved the token.
            else if (!_verified.Contains(id)) return;
            else switch (wire)
            {
                case StudyWire.Status(var status):
                    _friends[index] = _friends[index] with
                    {
                        Status = status with { SentAt = DateTimeOffset.Now, Subject = status.Subject is { } s ? StudySocial.Truncate(StudySocial.CleanedName(s), 60) : null },
                        LastSeen = DateTimeOffset.Now,
                    };
                    break;
                case StudyWire.Message(var incoming):
                    if (new StudyWire.Delivered(incoming.Id).Encoded() is { } receipt && incoming.From == id && incoming.To == _profile.Id)
                    {
                        if (_messages.Any(m => m.Id == incoming.Id)) { replies.Add(receipt); break; }
                        // A friend's PC that sends far too fast is ignored until it slows down.
                        var now = DateTimeOffset.Now;
                        var arrivals = (_recentArrivals.GetValueOrDefault(id) ?? []).Where(t => now - t < TimeSpan.FromMinutes(1)).ToList();
                        if (arrivals.Count >= MaximumMessagesPerMinute) break;
                        arrivals.Add(now);
                        _recentArrivals[id] = arrivals;
                        _messages.Add(StudySocial.Sanitized(incoming));
                        messagesChanged = true;
                        replies.Add(receipt);
                    }
                    break;
                case StudyWire.Delivered(var messageId):
                    var messageIndex = _messages.FindIndex(m => m.Id == messageId && m.To == id);
                    if (messageIndex >= 0) { _messages[messageIndex] = _messages[messageIndex] with { IsDelivered = true }; messagesChanged = true; }
                    break;
                case StudyWire.StudyTogether(var subject, var minutes) when minutes is >= 5 and <= 180:
                    Invitation = new StudyInvitation(_friends[index], subject is null ? null : StudySocial.Truncate(StudySocial.CleanedName(subject), 60), minutes);
                    break;
                case StudyWire.Unfriend:
                    _friends.RemoveAt(index);
                    _verified.Remove(id);
                    friendsChanged = true;
                    break;
            }
        }
        if (wire is StudyWire.Unfriend) _transport.Disconnect(id);
        if (wire is StudyWire.Hello && new StudyWire.Status(MyStatus).Encoded() is { } statusData) replies.Add(statusData);
        foreach (var reply in replies) _transport.Send(id, reply);
        foreach (var message in waiting) Deliver(message);
        if (friendsChanged) SaveFriends();
        if (messagesChanged) SaveMessages();
    }

    public void Dispose()
    {
        _transport.Event -= Handle;
        if (_focus is not null) _focus.Changed -= BroadcastStatus;
        lock (_transportGate)
        {
            _isClosed = true;
            lock (_gate) _nextTry?.Dispose();
            _statusTimer?.Dispose();
            _transport.Stop();
        }
    }

    // ---------------------------------------------------------------- files (this PC's own format)

    private string FileOf(string name) => Path.Combine(_directory, name);

    private void Write(string name, string json)
    {
        lock (_gate) DataFiles.Write(FileOf(name), json);
    }

    /// <summary>False when this PC's id is not on the disk.</summary>
    private bool SaveProfile()
    {
        try { WriteProfile(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The profile for friends could not be saved: {error.GetType().Name}"); }
        lock (_gate) return _profileIsSaved;
    }

    private void WriteProfile()
    {
        lock (_gate)
        {
            if (!_hasProfile) return;
            Write("profile.json", new JsonObject { ["id"] = Profile.Id.ToString("D").ToUpperInvariant(), ["name"] = Profile.Name }.ToJsonString());
            _profileIsSaved = true;
        }
    }

    /// <summary>In a sealed file, or an open one without <see cref="_files"/>.</summary>
    private void WriteSealed(string name, string json)
    {
        if (!Volatile.Read(ref _hasLoaded)) return;
        if (_files is null) Write(name, json);
        else _files.Save(FileOf(name), json);
    }

    private void SaveFriends()
    {
        lock (_saveGate)
        {
            JsonArray array;
            lock (_gate) array = new JsonArray(_friends.Select(f => (JsonNode)new JsonObject
            {
                ["id"] = f.Id.ToString("D").ToUpperInvariant(),
                ["name"] = f.Name,
                ["addedAt"] = f.AddedAt.ToUnixTimeMilliseconds(),
                ["token"] = f.Token,
                ["lastSeen"] = f.LastSeen?.ToUnixTimeMilliseconds(),
            }).ToArray());
            WriteSealed("friends.json", array.ToJsonString());
        }
    }

    private void SaveMessages()
    {
        lock (_saveGate) SaveMessagesInOrder();
    }

    private void SaveMessagesInOrder()
    {
        string json;
        lock (_gate)
        {
            if (_messages.Count > StudySocial.MaximumStoredMessages) _messages.RemoveRange(0, _messages.Count - StudySocial.MaximumStoredMessages);
            // Each message in the same shape the wire carries.
            json = "[" + string.Join(",", _messages.Select(m => Encoding.UTF8.GetString(new StudyWire.Message(m).Encoded() ?? "null"u8.ToArray()))) + "]";
        }
        WriteSealed("messages.json", json);
    }

    /// <summary>This PC's id and name. False when they are there and can't be read right now. Call with <see cref="_gate"/> held.</summary>
    private bool LoadProfile()
    {
        if (_hasProfile) return true;
        var path = FileOf("profile.json");
        try
        {
            if (File.Exists(path))
            {
                var node = JsonNode.Parse(DataFiles.ReadText(path));
                if (node is null || !Guid.TryParse(node["id"]?.GetValue<string>(), out var id)) throw new JsonException("No id in it");
                _profile = new StudyProfile(id, StudySocial.CleanedName(node["name"]?.GetValue<string>() ?? ""));
                _profileIsSaved = true;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The profile for friends could not be read: {error.GetType().Name}");
            return false;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            if (!DataFiles.MoveAside(path, "The profile for friends", _log)) return false;
        }
        _hasProfile = true;
        return true;
    }

    /// <summary>True when they were moved aside because they could not be opened.</summary>
    public bool WereSetAside { get; private set; }

    /// <summary>Friends and messages from the last time. False when they can't be opened right now.</summary>
    private bool LoadSaved()
    {
        lock (_gate)
        {
            if (_hasLoaded) return true;
            if (!LoadProfile()) return false;
            if (_files is null)
            {
                _friends = ReadOpen<StudyFriend>("friends.json", ReadFriends) ?? [];
                _messages = ReadOpen<StudyMessage>("messages.json", ReadMessages) ?? [];
            }
            else
            {
                var friends = _files.Load<List<StudyFriend>>(FileOf("friends.json"), ReadFriends);
                var messages = _files.Load<List<StudyMessage>>(FileOf("messages.json"), ReadMessages);
                WereSetAside |= friends.State == SealedState.SetAside || messages.State == SealedState.SetAside;
                if (friends.Or([]) is not { } savedFriends || messages.Or([]) is not { } savedMessages) return false;
                _friends = savedFriends;
                _messages = savedMessages;
            }
            Volatile.Write(ref _hasLoaded, true);
            return true;
        }
    }

    private List<T>? ReadOpen<T>(string name, Func<string, List<T>?> read)
    {
        try { return File.Exists(FileOf(name)) ? read(File.ReadAllText(FileOf(name))) : null; }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            _log.Warn($"Friends or messages could not be read: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>Null when it is no list.</summary>
    private static List<StudyFriend>? ReadFriends(string json) =>
        (JsonNode.Parse(json) as JsonArray)?
            .Select(n => Guid.TryParse(n?["id"]?.GetValue<string>(), out var id) && n!["token"]?.GetValue<string>() is { Length: > 0 } token
                ? new StudyFriend
                {
                    Id = id,
                    Name = n["name"]?.GetValue<string>() ?? "Friend",
                    Token = token,
                    AddedAt = DateTimeOffset.FromUnixTimeMilliseconds(n["addedAt"]?.GetValue<long>() ?? 0),
                    LastSeen = n["lastSeen"]?.GetValue<long>() is { } seen ? DateTimeOffset.FromUnixTimeMilliseconds(seen) : null,
                }
                : null)
            .OfType<StudyFriend>().ToList();

    private static List<StudyMessage>? ReadMessages(string json) =>
        (JsonNode.Parse(json) as JsonArray)?
            .Select(n => n is null ? null : StudyWire.Decoded(Encoding.UTF8.GetBytes(n.ToJsonString())) as StudyWire.Message)
            .OfType<StudyWire.Message>().Select(m => m.Value).ToList();
}
