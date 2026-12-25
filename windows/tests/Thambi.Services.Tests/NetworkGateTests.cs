using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Core.Social;
using Thambi.Services.Cloud;
using Thambi.Services.Net;
using Thambi.Services.Social;
using Thambi.Services.Storage;
using Thambi.Services.Transcription;

namespace Thambi.Services.Tests;

/// <summary>A small web server on this PC, for one test. Every answer closes its connection.</summary>
internal sealed class LocalServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<string, NetworkStream, Task> _answer;
    private readonly ConcurrentQueue<string> _requests = new();

    /// <param name="answer">Gets the path that was asked for, and writes the whole answer.</param>
    public LocalServer(Func<string, NetworkStream, Task> answer)
    {
        _answer = answer;
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public Uri At(string path) => new($"http://127.0.0.1:{Port}{path}");
    /// <summary>Everything that arrived, as it was sent.</summary>
    public IReadOnlyList<string> Requests => [.. _requests];

    public static async Task Write(NetworkStream stream, string text) => await stream.WriteAsync(Encoding.ASCII.GetBytes(text));
    public static Task Ok(NetworkStream stream, string body) => Write(stream, $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
    public static Task Moved(NetworkStream stream, Uri to) => Write(stream, $"HTTP/1.1 302 Found\r\nLocation: {to}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

    private static bool IsTheEnd(Exception error) => error is OperationCanceledException or ObjectDisposedException or SocketException or IOException;

    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested) _ = ServeAsync(await _listener.AcceptTcpClientAsync(_stop.Token));
        }
        catch (Exception error) when (IsTheEnd(error)) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var connection = client;
        try
        {
            var stream = connection.GetStream();
            var buffer = new byte[4096];
            var request = "";
            while (!request.Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                var read = await stream.ReadAsync(buffer, _stop.Token);
                if (read == 0) return;
                request += Encoding.ASCII.GetString(buffer, 0, read);
            }
            _requests.Enqueue(request);
            await _answer(request.Split(' ')[1], stream);
        }
        catch (Exception error) when (IsTheEnd(error)) { }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}

/// <summary>The one door every connection goes through, against servers on this PC only.</summary>
public sealed class NetworkGateTests : IDisposable
{
    private static readonly NetworkLimits Limits = new(TimeSpan.FromSeconds(20));

    private readonly List<NetworkDoor.Purpose> _used = [];
    private readonly LocalServer _cloud = new((_, stream) => LocalServer.Ok(stream, "yes"));
    private NetworkDoor.Switches _switches = new() { OnlineFriends = true };

    public void Dispose() => _cloud.Dispose();

    /// <summary>A door that takes these servers for Thambi Cloud.</summary>
    private NetworkGate Gate(params LocalServer[] servers)
    {
        var places = new NetworkDoor.Places(servers.Select(server => new NetworkDoor.Address("http", "127.0.0.1", server.Port)).ToList());
        return new NetworkGate(() => _switches, () => places, _used.Add);
    }

    private static HttpRequestMessage SignedIn(Uri uri)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer test-token-not-real");
        return request;
    }

    private static async Task<NetworkDoor.Refusal> RefusalOf(Func<Task> request) => (await Assert.ThrowsAsync<NetworkRefusedException>(request)).Refusal;

    [Fact]
    public async Task AnAllowedRequest_ArrivesWhole_AndIsRemembered()
    {
        using var http = NetworkGate.Client(Gate(_cloud), NetworkDoor.Purpose.Answers, NetworkLimits.Cloud(TimeSpan.FromSeconds(20)));
        using var response = await http.SendAsync(SignedIn(_cloud.At("/v1/chat")));
        Assert.Equal("yes", await response.Content.ReadAsStringAsync());
        var request = Assert.Single(_cloud.Requests);
        Assert.StartsWith("GET /v1/chat ", request);
        Assert.Contains("Authorization: Bearer test-token-not-real", request);
        Assert.Equal([NetworkDoor.Purpose.Answers], _used);

        using var warmUp = await http.SendAsync(NetworkGate.NotCounted(new HttpRequestMessage(HttpMethod.Get, _cloud.At("/healthz"))));
        Assert.Equal(HttpStatusCode.OK, warmUp.StatusCode);
        Assert.Equal(2, _cloud.Requests.Count);
        Assert.Single(_used);
    }

    [Fact]
    public async Task ARefusedRequest_IsNeverSent()
    {
        using var other = new LocalServer((_, stream) => LocalServer.Ok(stream, "no"));
        var gate = Gate(_cloud);
        using var answers = NetworkGate.Client(gate, NetworkDoor.Purpose.Answers, Limits);
        using var crashes = NetworkGate.Client(gate, NetworkDoor.Purpose.CrashReports, Limits);
        using var speech = NetworkGate.Client(gate, NetworkDoor.Purpose.Speech, Limits);
        _switches = new NetworkDoor.Switches { HearsOnDevice = true };

        Assert.Equal(NetworkDoor.Refusal.WrongAddress, await RefusalOf(() => answers.SendAsync(SignedIn(other.At("/")))));
        Assert.Equal(NetworkDoor.Refusal.WrongAddress, await RefusalOf(() => crashes.GetAsync(_cloud.At("/"))));
        Assert.Equal(NetworkDoor.Refusal.SwitchedOff, await RefusalOf(() => speech.GetAsync(_cloud.At("/v1/speech/token"))));
        Assert.Empty(other.Requests);
        Assert.Empty(_cloud.Requests);
        Assert.Empty(_used);
    }

    [Fact]
    public async Task ASwitch_WorksFromTheNextRequestOn()
    {
        var gate = Gate(_cloud);
        using var friends = NetworkGate.Client(gate, NetworkDoor.Purpose.Friends, Limits);
        using var leaving = NetworkGate.Client(gate, NetworkDoor.Purpose.Friends, Limits, NetworkDoor.Use.Leaving);
        Assert.Equal("yes", await friends.GetStringAsync(_cloud.At("/friends")));

        _switches = _switches with { PrivateMode = true };
        Assert.Equal(NetworkDoor.Refusal.SwitchedOff, await RefusalOf(() => friends.GetStringAsync(_cloud.At("/friends"))));
        // The profile can still be taken off the server.
        Assert.Equal("yes", await leaving.GetStringAsync(_cloud.At("/profile")));

        _switches = _switches with { PrivateMode = false };
        Assert.Equal("yes", await friends.GetStringAsync(_cloud.At("/friends")));
        Assert.Equal(3, _cloud.Requests.Count);
    }

    [Fact]
    public async Task ACallerWithoutTheDoor_ReachesNothing()
    {
        using var forgotten = NetworkGate.Client(null, NetworkDoor.Purpose.Answers, Limits);
        Assert.Equal(NetworkDoor.Refusal.WrongAddress, await RefusalOf(() => forgotten.GetAsync(_cloud.At("/"))));
        Assert.Empty(_cloud.Requests);
    }

    [Fact]
    public async Task AnAnswer_ArrivesPieceByPiece()
    {
        var firstIsRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var slow = new LocalServer(async (_, stream) =>
        {
            await LocalServer.Write(stream, "HTTP/1.1 200 OK\r\nContent-Length: 6\r\nConnection: close\r\n\r\none");
            await firstIsRead.Task;
            await LocalServer.Write(stream, "two");
        });
        using var http = NetworkGate.Client(Gate(slow), NetworkDoor.Purpose.Answers, Limits);
        using var response = await http.GetAsync(slow.At("/"), HttpCompletionOption.ResponseHeadersRead);
        await using var body = await response.Content.ReadAsStreamAsync();
        var piece = new byte[3];
        await body.ReadExactlyAsync(piece);
        Assert.Equal("one", Encoding.ASCII.GetString(piece));
        firstIsRead.SetResult();
        await body.ReadExactlyAsync(piece);
        Assert.Equal("two", Encoding.ASCII.GetString(piece));
    }

    [Fact]
    public async Task Stopping_EndsARequestAtOnce_AndSoDoesItsTimeLimit()
    {
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var silent = new LocalServer((_, _) => never.Task);
        using var http = NetworkGate.Client(Gate(silent), NetworkDoor.Purpose.Answers, Limits);
        using var stop = new CancellationTokenSource();
        var request = http.GetAsync(silent.At("/"), stop.Token);
        for (var i = 0; i < 200 && silent.Requests.Count == 0; i++) await Task.Delay(25);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        using var hurried = NetworkGate.Client(Gate(silent), NetworkDoor.Purpose.Answers, new NetworkLimits(TimeSpan.FromMilliseconds(200)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hurried.GetAsync(silent.At("/")));
        never.SetResult();
    }

    // ---- Redirects ----

    [Fact]
    public async Task ARedirect_IsNotFollowed_UnlessTheCallerAsksForIt()
    {
        using var elsewhere = new LocalServer((_, stream) => LocalServer.Ok(stream, "no"));
        using var moving = new LocalServer((path, stream) => path == "/here" ? LocalServer.Moved(stream, elsewhere.At("/there")) : LocalServer.Ok(stream, "moved"));
        using var http = NetworkGate.Client(Gate(moving, elsewhere), NetworkDoor.Purpose.Answers, Limits);
        using var response = await http.SendAsync(SignedIn(moving.At("/here")));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Empty(elsewhere.Requests);

        // One that does ask still never takes the sign-in to another address.
        using var following = NetworkGate.Client(Gate(moving, elsewhere), NetworkDoor.Purpose.Answers, Limits with { Redirects = 5 });
        using var stopped = await following.SendAsync(SignedIn(moving.At("/here")));
        Assert.Equal(HttpStatusCode.Found, stopped.StatusCode);
        Assert.Empty(elsewhere.Requests);
        // Without a sign-in it may go where the purpose may go.
        Assert.Equal("no", await following.GetStringAsync(moving.At("/here")));
    }

    private static HttpResponseMessage Moved(string to) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(to, UriKind.RelativeOrAbsolute) } };

    [Fact]
    public async Task AVoiceDownload_IsFollowedToGitHubsFileServers_AndNowhereElse()
    {
        var start = new Uri("https://github.com/k2-fsa/voice.tar.bz2");
        var next = new Dictionary<string, string>
        {
            ["/k2-fsa/voice.tar.bz2"] = "/moved/voice.tar.bz2",
            ["/moved/voice.tar.bz2"] = "https://release-assets.githubusercontent.com/voice",
        };
        var github = new FakeHandler(request => next.TryGetValue(request.RequestUri!.AbsolutePath, out var to)
            ? Moved(to)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("voice"), RequestMessage = request });
        using var http = NetworkGate.Client(Gate(), NetworkDoor.Purpose.VoiceModel, Limits with { Redirects = 5 }, handler: github);
        using var response = await http.GetAsync(start);
        Assert.Equal("voice", await response.Content.ReadAsStringAsync());
        Assert.Equal("https://release-assets.githubusercontent.com/voice", response.RequestMessage!.RequestUri!.ToString());
        Assert.Equal([NetworkDoor.Purpose.VoiceModel], _used);

        foreach (var bad in new[] { "https://evil.example/voice", "http://github.com/voice", "https://github.com.evil.example/voice" })
        {
            next["/k2-fsa/voice.tar.bz2"] = bad;
            var before = github.Requests.Count;
            using var stopped = await http.GetAsync(start);
            Assert.Equal(HttpStatusCode.Found, stopped.StatusCode);
            Assert.Equal(before + 1, github.Requests.Count);
        }

        // Two that send it to each other.
        next["/k2-fsa/voice.tar.bz2"] = "/k2-fsa/voice.tar.bz2";
        var count = github.Requests.Count;
        using var ring = await http.GetAsync(start);
        Assert.Equal(HttpStatusCode.Found, ring.StatusCode);
        Assert.Equal(count + 6, github.Requests.Count);
    }

    // ---- Spoken questions ----

    [Fact]
    public async Task AWebSocket_OpensOnlyThroughTheDoor()
    {
        var gate = Gate(_cloud);
        var speech = new Uri("wss://" + NetworkDoor.SpeechHost + "/v3/ws");
        _switches = new NetworkDoor.Switches { PrivateMode = true };
        Assert.Equal(NetworkDoor.Refusal.SwitchedOff, await RefusalOf(() => gate.OpenWebSocketAsync(NetworkDoor.Purpose.Speech, speech, CancellationToken.None)));
        _switches = new NetworkDoor.Switches();
        Assert.Equal(NetworkDoor.Refusal.WrongAddress, await RefusalOf(() => gate.OpenWebSocketAsync(NetworkDoor.Purpose.Speech, new Uri($"ws://127.0.0.1:{_cloud.Port}/"), CancellationToken.None)));
        Assert.Equal(NetworkDoor.Refusal.WrongAddress, await RefusalOf(() => gate.OpenWebSocketAsync(NetworkDoor.Purpose.Answers, speech, CancellationToken.None)));
        Assert.Empty(_used);
        Assert.Empty(_cloud.Requests);
    }

    [Fact]
    public async Task HearingOnThisPc_AsksForNoSpeechPass()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.AssemblyAI, "aai-test-key");
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"token":"temp-1"}""") });
        using var transcriber = new AssemblyAITranscriber(secrets, handler, gate: Gate(_cloud));

        _switches = new NetworkDoor.Switches { HearsOnDevice = true };
        await transcriber.PrefetchTokenAsync();
        Assert.Equal(NetworkDoor.Refusal.SwitchedOff, await RefusalOf(() => transcriber.OpenAsync([], CancellationToken.None)));
        Assert.Empty(handler.Requests);

        _switches = new NetworkDoor.Switches();
        await transcriber.PrefetchTokenAsync();
        Assert.Single(handler.Requests);
        // Each one counts against a daily allowance, so one that is still good is not replaced.
        await transcriber.PrefetchTokenAsync();
        Assert.Single(handler.Requests);
        // A pass carries nothing the student said.
        Assert.Empty(_used);
    }

    // ---- Before the privacy policy is agreed to ----

    [Fact]
    public async Task BeforeTheStudentAgrees_NothingGoes_WhateverItIsFor()
    {
        var hasAgreed = false;
        _switches = new NetworkDoor.Switches { OnlineFriends = true, WifiFriends = true, CrashReports = true, PhoneSync = true };
        var places = new NetworkDoor.Places([new NetworkDoor.Address("http", "127.0.0.1", _cloud.Port)]);
        var gate = new NetworkGate(() => _switches, () => places, _used.Add, () => hasAgreed);
        foreach (var purpose in NetworkDoor.Purposes) Assert.False(gate.IsOpen(purpose), purpose.ToString());
        using var answers = NetworkGate.Client(gate, NetworkDoor.Purpose.Answers, Limits);
        Assert.Equal(NetworkDoor.Refusal.NotAgreed, await RefusalOf(() => answers.GetAsync(_cloud.At("/"))));
        Assert.Equal(NetworkDoor.Refusal.NotAgreed, await RefusalOf(() => gate.OpenWebSocketAsync(NetworkDoor.Purpose.Speech, new Uri("wss://" + NetworkDoor.SpeechHost + "/v3/ws"), CancellationToken.None)));

        var opened = 0;
        var reply = await CloudAccount.SignInAsync("https://chat.example.test", null, null, null, new MemorySecrets(), _ => opened++, gate: gate);
        Assert.Equal(NetworkDoor.Sentence(NetworkDoor.Refusal.NotAgreed), Assert.IsType<ThambiCloud.AccountReply.Problem>(reply).Message);
        Assert.Equal(0, opened);
        Assert.Empty(_used);

        // From the next request on, without starting Thambi again.
        hasAgreed = true;
        using var answer = await answers.GetAsync(_cloud.At("/"));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal([NetworkDoor.Purpose.Answers], _used);
    }

    [Fact]
    public void TheAppsDoor_OpensWithTheAgreementInTheSettings()
    {
        using var folder = new TempFolder();
        var settings = new SettingsStore(folder.File("settings.json"));
        var gate = NetworkGate.ForApp(settings, new NetworkUseLog(folder.File("uses.json")));
        Assert.False(gate.HasAgreed);
        Assert.False(gate.IsOpen(NetworkDoor.Purpose.CrashReports));
        settings.Update(s => s with { AcceptedLegalVersion = ThambiPrivacy.CurrentVersion - 1 });
        Assert.False(gate.HasAgreed);
        settings.Update(s => s with { AcceptedLegalVersion = ThambiPrivacy.CurrentVersion });
        Assert.True(gate.IsOpen(NetworkDoor.Purpose.CrashReports));
    }

    // ---- Signing in ----

    [Fact]
    public async Task OpeningTheSignInPage_CountsAsUse_EvenWhenItIsNotFinished()
    {
        var answers = new FakeHandler(_ => throw new InvalidOperationException("must not be called"));
        var reply = await CloudAccount.SignInAsync("https://chat.example.test", null, null, null, new MemorySecrets(), _ => { }, answers, TimeSpan.FromMilliseconds(100), Gate(_cloud));
        Assert.IsType<ThambiCloud.AccountReply.Problem>(reply);
        Assert.Equal([NetworkDoor.Purpose.SignIn], _used);
        Assert.Empty(answers.Requests);
    }

    // ---- The app's own settings ----

    [Fact]
    public void TheSettings_AreTheSwitches()
    {
        Assert.Equal(new NetworkDoor.Switches { CrashReports = true }, NetworkGate.SwitchesIn(new ThambiSettings()));
        Assert.Equal(new NetworkDoor.Switches { HearsOnDevice = true, OnlineFriends = true, WifiFriends = true, PhoneSync = true, PrivateMode = true },
            NetworkGate.SwitchesIn(new ThambiSettings
            {
                QuestionSpeechOnDevice = true, OnlineFriendsEnabled = true, FriendsEnabled = true, CrashReportsEnabled = false, PhoneSyncEnabled = true,
                PrivateModeText = "something nobody can read",
            }));
        var cloud = Assert.Single(NetworkGate.PlacesIn(new ThambiSettings()).Cloud);
        Assert.Equal(NetworkDoor.AddressOf(ThambiCloud.MessagesUri(ThambiCloud.ServerInUse(""))), cloud);
    }

    // ---- The stores behind it ----

    [Fact]
    public async Task LeavingOnlineFriends_WorksWhileItIsSwitchedOff()
    {
        using var folder = new TempFolder();
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, "test-token-not-real");
        var settings = new SettingsStore(folder.File("settings.json"));
        settings.Update(s => s with { OnlineFriendsName = "Asha", PrivateModeText = "on" });
        var gate = new NetworkGate(() => NetworkGate.SwitchesIn(settings.Current), () => new NetworkDoor.Places([NetworkDoor.Address.Https("chat.example.test")]), _used.Add);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        using var store = new OnlineFriendsStore(folder.File("Friends"), secrets, () => "https://chat.example.test", settings, handler: handler, gate: gate);

        Assert.True(await store.LeaveAndForgetAsync());
        Assert.Equal(HttpMethod.Delete, Assert.Single(handler.Requests).Request.Method);
        Assert.Equal([NetworkDoor.Purpose.Friends], _used);
    }

    [Fact]
    public async Task ALeaveThatFails_DoesNotSwitchFriendsOnInPrivateMode()
    {
        using var folder = new TempFolder();
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, "test-token-not-real");
        var settings = new SettingsStore(folder.File("settings.json"));
        settings.Update(s => s with { OnlineFriendsName = "Asha", OnlineFriendsEnabled = true });
        // Private mode is switched on while the server is being asked.
        var handler = new FakeHandler(_ =>
        {
            settings.Update(s => s with { PrivateModeText = "on online=1" });
            return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") };
        });
        using var store = new OnlineFriendsStore(folder.File("Friends"), secrets, () => "https://chat.example.test", settings, handler: handler);
        Assert.False(await store.LeaveAndForgetAsync());
        Assert.False(settings.Current.OnlineFriendsEnabled);
    }

    private sealed class CountingTransport : IStudyTransport
    {
        public int Started;
        public event Action<TransportEvent>? Event { add { } remove { } }
        public void Start(StudyProfile profile) => Started++;
        public void Stop() { }
        public void Invite(Guid id, Func<byte[], byte[]?> helloForBinding) { }
        public void AnswerInvitation(Guid id, bool accept) { }
        public bool Send(Guid id, byte[] data) => false;
        public void Disconnect(Guid id) { }
        public byte[]? ChannelBinding(Guid id) => null;
        public void Dispose() { }
    }

    [Fact]
    public void FriendsOnTheSameWifi_StartOnlyWhenTheDoorIsOpen()
    {
        using var folder = new TempFolder();
        var isEnabled = true;
        var transport = new CountingTransport();
        _switches = new NetworkDoor.Switches { WifiFriends = true, PrivateMode = true };
        using var store = new FriendsStore(folder.File("Friends"), transport, () => isEnabled, value => isEnabled = value, "Asha", gate: Gate());
        store.SetName("Asha K");
        Assert.Equal(0, transport.Started);
        Assert.Empty(_used);

        _switches = new NetworkDoor.Switches { WifiFriends = true };
        store.SetEnabled(false);
        store.SetEnabled(true);
        Assert.Equal(1, transport.Started);
        Assert.Equal([NetworkDoor.Purpose.LocalNetwork], _used);
        store.SetEnabled(false);
        store.StartIfOn();
        Assert.Equal(1, transport.Started);
    }

    [Fact]
    public void FriendsOnTheSameWifi_StartOnceTheStudentHasAgreed()
    {
        using var folder = new TempFolder();
        var hasAgreed = false;
        var transport = new CountingTransport();
        var gate = new NetworkGate(() => new NetworkDoor.Switches { WifiFriends = true }, () => new NetworkDoor.Places([]), _used.Add, () => hasAgreed);
        using var store = new FriendsStore(folder.File("Friends"), transport, () => true, _ => { }, "Asha", gate: gate);
        Assert.Equal(0, transport.Started);
        hasAgreed = true;
        store.StartIfOn();
        Assert.Equal(1, transport.Started);
    }

    [Fact]
    public void FriendsOnTheSameWifi_CanStartAfterTheWindow_ButNotAfterTheyWereSwitchedOffOrClosed()
    {
        using var folder = new TempFolder();
        var isEnabled = true;
        var transport = new CountingTransport();
        var store = new FriendsStore(folder.File("Friends"), transport, () => isEnabled, value => isEnabled = value, "Asha", startsLater: true);
        Assert.Equal(0, transport.Started);
        store.StartIfOn();
        Assert.Equal(1, transport.Started);
        store.SetEnabled(false);
        store.StartIfOn();
        Assert.Equal(1, transport.Started);
        isEnabled = true;
        store.Dispose();
        store.StartIfOn();
        Assert.Equal(1, transport.Started);
    }
}

/// <summary>"Last used", kept in a small file of its own.</summary>
public class NetworkUseLogTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(1_766_650_080);

    [Fact]
    public void OnlyTheMinute_IsKept_AndItIsThereAfterARestart()
    {
        using var folder = new TempFolder();
        var file = folder.File("network-last-used.json");
        var clock = new Clock(Start.AddSeconds(43));
        var log = new NetworkUseLog(file, clock);
        Assert.Null(log.LastUsed(NetworkDoor.Purpose.Answers));
        log.Mark(NetworkDoor.Purpose.Answers);
        Assert.Equal("""{"answers":1766650080}""", File.ReadAllText(file));

        // The same minute writes nothing.
        File.Delete(file);
        clock.Now = Start.AddSeconds(59);
        log.Mark(NetworkDoor.Purpose.Answers);
        Assert.False(File.Exists(file));

        clock.Now = Start.AddMinutes(1);
        log.Mark(NetworkDoor.Purpose.SignIn);
        var reopened = new NetworkUseLog(file, clock);
        Assert.Equal(Start, reopened.LastUsed(NetworkDoor.Purpose.Answers));
        Assert.Equal(Start.AddMinutes(1), reopened.LastUsed(NetworkDoor.Purpose.SignIn));
        Assert.Equal(file, Assert.Single(Directory.GetFiles(folder.Path)));   // and no half-written one beside it
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    [InlineData("""{"answers":"yesterday"}""")]
    public void ADamagedFile_IsAsGoodAsNone(string text)
    {
        using var folder = new TempFolder();
        var file = folder.File("network-last-used.json");
        File.WriteAllText(file, text);
        var log = new NetworkUseLog(file, new Clock(Start));
        Assert.Null(log.LastUsed(NetworkDoor.Purpose.Answers));
        log.Mark(NetworkDoor.Purpose.Answers);
        Assert.Equal(Start, new NetworkUseLog(file).LastUsed(NetworkDoor.Purpose.Answers));
    }

    [Fact]
    public void AfterEraseEverything_TheFileDoesNotComeBack()
    {
        using var folder = new TempFolder();
        var file = folder.File("network-last-used.json");
        var log = new NetworkUseLog(file, new Clock(Start));
        log.Close();
        log.Mark(NetworkDoor.Purpose.Answers);
        Assert.False(File.Exists(file));
        // And a folder that is gone is not made again, nor does it stop an answer.
        new NetworkUseLog(folder.File("gone/network-last-used.json"), new Clock(Start)).Mark(NetworkDoor.Purpose.Answers);
        Assert.False(Directory.Exists(folder.File("gone")));
    }
}

/// <summary>Private mode in settings.json, also when that file is damaged.</summary>
public class PrivateModeSettingsTests
{
    private static bool IsOn(SettingsStore store) => PrivateMode.Read(store.Current.PrivateModeText).State.IsOn;

    [Fact]
    public void PrivateMode_IsThereAfterARestart_AndOffOnANewPc()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var store = new SettingsStore(path);
        Assert.False(IsOn(store));
        var text = PrivateMode.TextFor(PrivateMode.State.On([PrivateMode.Item.CrashReports]));
        store.Update(s => s with { PrivateModeText = text });
        Assert.Equal(text, new SettingsStore(path).Current.PrivateModeText);
    }

    [Theory]
    [InlineData("null", false)]
    [InlineData("\"off\"", false)]
    [InlineData("5", true)]
    [InlineData("false", true)]
    [InlineData("""{"a":["b"]}""", true)]
    [InlineData("\"nonsense\"", true)]
    public void AnOddValue_CountsAsOn_AndTheOtherSettingsStay(string value, bool isOn)
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        File.WriteAllText(path, $$"""{"privateModeText":{{value}},"captionsEnabled":true,"crashReportsEnabled":false}""");
        var store = new SettingsStore(path);
        Assert.Equal(isOn, IsOn(store));
        Assert.True(store.Current.CaptionsEnabled);
        Assert.False(store.Current.CrashReportsEnabled);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    public void AFileThatCannotBeRead_CountsAsOn_AndIsKept(string contents)
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        File.WriteAllText(path, contents);
        var store = new SettingsStore(path);
        Assert.True(IsOn(store));
        store.Update(s => s with { VoiceSpeed = 1.2 });
        var aside = Assert.Single(Directory.GetFiles(folder.Path, "settings.json.bad-*"));
        Assert.Equal(contents, File.ReadAllText(aside));
        Assert.Equal(1.2, new SettingsStore(path).Current.VoiceSpeed);
    }

    [Fact]
    public void ALinkedDataFolder_IsFollowedToWhereItReallyIs()
    {
        using var folder = new TempFolder();
        var real = Directory.CreateDirectory(folder.File("Dropbox/Thambi/Library")).FullName;
        try { Directory.CreateSymbolicLink(folder.File("linked"), folder.File("Dropbox")); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }   // Windows may not allow links
        Assert.Equal(DataFolder.WithoutLinks(real), DataFolder.WithoutLinks(folder.File("linked/Thambi/Library")));
        Assert.EndsWith(Path.Combine("Dropbox", "Thambi", "Library"), DataFolder.WithoutLinks(folder.File("linked/Thambi/Library")));
    }
}
