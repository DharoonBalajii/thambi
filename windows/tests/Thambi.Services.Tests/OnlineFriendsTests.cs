using System.Net;
using System.Text;
using Thambi.Core;
using Thambi.Core.Chat;
using Thambi.Services.Social;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>The online friends store against a fake server: no network, throwaway keys.</summary>
public sealed class OnlineFriendsTests : IDisposable
{
    private const string Server = "https://chat.example.test";
    private const string MyCode = "AAAA-BBBB";
    private const string FriendCode = "CCCC-DDDD";

    private readonly TempFolder _folder = new();
    private readonly byte[] _myKey = X25519.NewPrivateKey();
    private readonly byte[] _friendKey = X25519.NewPrivateKey();
    private readonly List<IDisposable> _open = [];

    public void Dispose()
    {
        foreach (var item in _open) item.Dispose();
        _folder.Dispose();
    }

    private sealed class FlakySecrets(MemorySecrets inner) : ISecretStore
    {
        public bool Broken { get; set; }
        public string? Read(SecretKind kind) => inner.Read(kind);
        public void Write(SecretKind kind, string value) => inner.Write(kind, value);
        public void Delete(SecretKind kind) => inner.Delete(kind);
        public SecretLookup Lookup(SecretKind kind) => Broken && kind == SecretKind.ChatIdentity ? new SecretLookup.Unavailable(5) : ((ISecretStore)inner).Lookup(kind);
    }

    private (OnlineFriendsStore Store, FakeHandler Handler, MemorySecrets Secrets, FlakySecrets Flaky) Open(Func<HttpRequestMessage, HttpResponseMessage>? respond = null, bool withKey = true)
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, "test-token-not-real");
        if (withKey) secrets.Write(SecretKind.ChatIdentity, Convert.ToBase64String(_myKey));
        var flaky = new FlakySecrets(secrets);
        var settings = new SettingsStore(_folder.File("settings.json"));
        settings.Update(s => s with { CloudServer = Server, OnlineFriendsEnabled = true, OnlineFriendsName = "Asha" });
        var handler = new FakeHandler(respond ?? (_ => Json("{}")));
        var store = new OnlineFriendsStore(_folder.File("Friends"), flaky, () => settings.Current.CloudServer, settings, handler: handler);
        _open.Add(store);
        return (store, handler, secrets, flaky);
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private string FriendPublic => OnlineChat.KeyString(X25519.PublicKey(_friendKey));

    private OnlineChat.Event.Hello Hello(string? friendKey = null) => new(new OnlineChat.FriendList(
        new OnlineChat.Me(MyCode, "Asha", true),
        [new OnlineChat.Person(FriendCode, "Bala", "friend", friendKey ?? FriendPublic, true, null)]));

    private OnlineChat.Event.Message FromFriend(string text, string id, string serverId)
    {
        var box = OnlineChat.Seal(text, id, DateTimeOffset.UtcNow, _friendKey, FriendCode, X25519.PublicKey(_myKey), MyCode);
        return new(new OnlineChat.Incoming(serverId, FriendCode, box, DateTimeOffset.UtcNow.ToString("O")));
    }

    private static string[] Acked(FakeHandler handler) => handler.Requests
        .Where(r => r.Request.RequestUri!.AbsolutePath == "/v1/chat/ack")
        .SelectMany(r => System.Text.Json.JsonDocument.Parse(r.Body!).RootElement.GetProperty("ids").EnumerateArray().Select(e => e.GetString()!))
        .ToArray();

    [Fact]
    public async Task Messages_AreShownOnceAndAcknowledged()
    {
        var (store, handler, _, _) = Open();
        await store.ProcessAsync([Hello(), FromFriend("வணக்கம்", "p1", "s1")], CancellationToken.None);
        await store.ProcessAsync([FromFriend("வணக்கம்", "p1", "s2")], CancellationToken.None);   // the same message again

        var line = Assert.Single(store.Conversation(FriendCode));
        Assert.Equal("வணக்கம்", line.Text);
        Assert.Equal(OnlineLineState.Received, line.State);
        Assert.Equal(1, store.UnreadCount(FriendCode));
        Assert.Equal(["s1", "s2"], Acked(handler));
        Assert.All(handler.Requests, r => Assert.Equal("Bearer", r.Request.Headers.Authorization?.Scheme));
    }

    [Fact]
    public async Task SeenMessages_StayRecognisedAfterARestart()
    {
        var (first, _, _, _) = Open();
        await first.ProcessAsync([Hello(), FromFriend("hi", "p1", "s1")], CancellationToken.None);
        first.Dispose();
        File.Delete(Path.Combine(_folder.File("Friends"), "Online", "messages.json"));   // even with the messages gone

        var (second, _, _, _) = Open();
        await second.ProcessAsync([Hello(), FromFriend("hi", "p1", "s9")], CancellationToken.None);
        Assert.Empty(second.Conversation(FriendCode));
    }

    [Fact]
    public void AMessageThatWasOnItsWayWhenThambiClosed_CanBeSentAgain()
    {
        Directory.CreateDirectory(_folder.File(Path.Combine("Friends", "Online")));
        OnlineLine[] saved = [new("m1", FriendCode, true, "exam at 9", DateTimeOffset.UtcNow, OnlineLineState.Sending), new("m2", FriendCode, true, "ok", DateTimeOffset.UtcNow, OnlineLineState.Sent)];
        File.WriteAllText(_folder.File(Path.Combine("Friends", "Online", "messages.json")), System.Text.Json.JsonSerializer.Serialize(saved));
        var (store, _, _, _) = Open();
        Assert.Equal([OnlineLineState.Failed, OnlineLineState.Sent], store.Conversation(FriendCode).Select(line => line.State));
    }

    [Fact]
    public async Task MessagesThatCannotBeCheckedYet_AreNotAcknowledged()
    {
        // No friend list yet and the server can't give one: the message must come again later.
        var (store, handler, _, _) = Open(request => request.RequestUri!.AbsolutePath.EndsWith("/friends") ? Json("{}", HttpStatusCode.BadGateway) : Json("{}"));
        await store.ProcessAsync([FromFriend("hi", "p1", "s1")], CancellationToken.None);
        Assert.Empty(Acked(handler));
        Assert.Empty(store.Conversation(FriendCode));
    }

    [Fact]
    public async Task AnUnreadableKey_NeverMakesANewOne()
    {
        var (store, handler, secrets, flaky) = Open(withKey: false);
        secrets.Write(SecretKind.ChatIdentity, Convert.ToBase64String(_myKey));
        flaky.Broken = true;
        await store.ProcessAsync([Hello(), FromFriend("hi", "p1", "s1")], CancellationToken.None);

        Assert.Empty(Acked(handler));
        Assert.Equal(Convert.ToBase64String(_myKey), secrets.Read(SecretKind.ChatIdentity));
        Assert.Null(store.SafetyCode(store.Friends[0]));
    }

    [Fact]
    public void AMissingKey_IsMadeOnce()
    {
        var (store, _, secrets, _) = Open(withKey: false);
        var first = store.MyPublicKey();
        Assert.NotNull(secrets.Read(SecretKind.ChatIdentity));
        Assert.Equal(first, store.MyPublicKey());
    }

    [Fact]
    public async Task ABoxSealedWithTheWrongKey_ShowsAsUnreadableAndIsDropped()
    {
        var stranger = OnlineChat.KeyString(X25519.PublicKey(X25519.NewPrivateKey()));
        var (store, handler, _, _) = Open(request => request.RequestUri!.AbsolutePath.EndsWith("/friends")
            ? Json($$"""{"me":{"code":"{{MyCode}}","name":"Asha","show_online":true},"people":[{"code":"{{FriendCode}}","name":"Bala","state":"friend","public_key":"{{stranger}}","online":true,"last_seen":null}]}""")
            : Json("{}"));
        await store.ProcessAsync([Hello(stranger), FromFriend("hi", "p1", "s1")], CancellationToken.None);
        Assert.Equal(OnlineLineState.Unreadable, Assert.Single(store.Conversation(FriendCode)).State);
        Assert.Equal(["s1"], Acked(handler));
    }

    [Fact]
    public async Task SafetyCodes_MatchOnBothSidesAndNoticeAChangedKey()
    {
        var (store, _, _, _) = Open();
        await store.ProcessAsync([Hello()], CancellationToken.None);
        var friend = store.Friends[0];
        Assert.Equal(OnlineChat.SafetyCode(FriendPublic, OnlineChat.KeyString(X25519.PublicKey(_myKey))), store.SafetyCode(friend));
        store.MarkChecked(friend);
        Assert.True(store.IsChecked(friend));

        var other = OnlineChat.KeyString(X25519.PublicKey(X25519.NewPrivateKey()));
        await store.ProcessAsync([Hello(other)], CancellationToken.None);
        Assert.True(store.KeyChanged(store.Friends[0]));
        Assert.False(store.IsChecked(store.Friends[0]));
    }

    [Fact]
    public async Task Sending_IsRefusedWhenACheckedKeyChanges()
    {
        var (store, handler, _, _) = Open();
        string? notice = null;
        store.Notice += text => notice = text;
        await store.ProcessAsync([Hello()], CancellationToken.None);
        store.MarkChecked(store.Friends[0]);
        await store.ProcessAsync([Hello(OnlineChat.KeyString(X25519.PublicKey(X25519.NewPrivateKey())))], CancellationToken.None);

        Assert.False(store.Send("exam at 9", FriendCode));
        Assert.Empty(store.Conversation(FriendCode));
        Assert.DoesNotContain(handler.Requests, r => r.Request.RequestUri!.AbsolutePath.EndsWith("/send"));
        Assert.Contains("safety code changed", notice);

        store.MarkChecked(store.Friends[0]);
        Assert.True(store.Send("exam at 9", FriendCode));
    }

    [Fact]
    public async Task AnUnreadableMessageSentAgain_IsShownOnce()
    {
        var stranger = OnlineChat.KeyString(X25519.PublicKey(X25519.NewPrivateKey()));
        var (store, _, _, _) = Open(request => request.RequestUri!.AbsolutePath.EndsWith("/friends")
            ? Json($$"""{"me":{"code":"{{MyCode}}","name":"Asha","show_online":true},"people":[{"code":"{{FriendCode}}","name":"Bala","state":"friend","public_key":"{{stranger}}","online":true,"last_seen":null}]}""")
            : Json("{}"));
        var message = FromFriend("hi", "p1", "s1");
        await store.ProcessAsync([Hello(stranger), message], CancellationToken.None);
        await store.ProcessAsync([message], CancellationToken.None);
        Assert.Single(store.Conversation(FriendCode));
    }

    [Fact]
    public async Task Sending_SealsForTheFriendAndMarksDelivery()
    {
        var (store, handler, _, _) = Open(request => request.RequestUri!.AbsolutePath.EndsWith("/send")
            ? Json("""{"id":"x","sent_at":"2026-12-07T10:00:00Z","delivered":true}""")
            : Json("{}"));
        await store.ProcessAsync([Hello()], CancellationToken.None);
        store.Send("  exam at 9  ", FriendCode);
        for (var i = 0; i < 100 && store.Conversation(FriendCode)[0].State == OnlineLineState.Sending; i++) await Task.Delay(20);

        Assert.Equal(OnlineLineState.Delivered, store.Conversation(FriendCode)[0].State);
        var body = System.Text.Json.JsonDocument.Parse(handler.Requests.Single(r => r.Request.RequestUri!.AbsolutePath.EndsWith("/send")).Body!).RootElement;
        Assert.Equal(FriendCode, body.GetProperty("to").GetString());
        var opened = OnlineChat.Open(body.GetProperty("box").GetString()!, _friendKey, FriendCode, X25519.PublicKey(_myKey), MyCode);
        Assert.Equal("exam at 9", opened.Text);
        Assert.DoesNotContain("exam", body.GetRawText());
    }

    [Fact]
    public async Task Leaving_WhileOffline_KeepsEverythingUnlessAskedToForget()
    {
        var (store, _, secrets, _) = Open(_ => throw new HttpRequestException("offline"));
        await store.ProcessAsync([Hello()], CancellationToken.None);
        Assert.False(await store.LeaveAndForgetAsync());
        Assert.NotNull(secrets.Read(SecretKind.ChatIdentity));
        Assert.True(store.IsEnabled);
        store.TurnOff();

        Assert.False(await store.LeaveAndForgetAsync(evenIfOffline: true));
        Assert.Null(secrets.Read(SecretKind.ChatIdentity));
        Assert.False(store.IsEnabled);
        Assert.Equal("", store.Name);
    }

    [Fact]
    public async Task Leaving_DeletesTheProfileOnTheServer()
    {
        var (store, handler, secrets, _) = Open();
        store.TurnOff();
        Assert.True(await store.LeaveAndForgetAsync());
        Assert.Contains(handler.Requests, r => r.Request.Method == HttpMethod.Delete && r.Request.RequestUri!.AbsolutePath == "/v1/chat/profile");
        Assert.DoesNotContain(handler.Requests, r => r.Request.Method == HttpMethod.Put);
        Assert.Null(secrets.Read(SecretKind.ChatIdentity));
        Assert.False(Directory.Exists(Path.Combine(_folder.File("Friends"), "Online")));
    }
}
