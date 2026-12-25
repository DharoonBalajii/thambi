using System.Net;
using System.Net.Sockets;
using Thambi.Core.Social;
using Thambi.Services.Practice;
using Thambi.Services.Social;

namespace Thambi.Services.Tests;

/// <summary>Two real stores talking over loopback: real sockets, real encryption, no discovery broadcast.</summary>
public sealed class FriendsTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly List<IDisposable> _open = [];

    private sealed class Side(FriendsStore store, LanTransport transport, StudyProgressStore progress)
    {
        public FriendsStore Store { get; } = store;
        public LanTransport Transport { get; } = transport;
        public StudyProgressStore Progress { get; } = progress;
    }

    private Side Open(string name)
    {
        var transport = new LanTransport(IPAddress.Loopback, discovery: false);
        var enabled = true;
        var progress = new StudyProgressStore(_folder.File(name + "-practice"));
        var store = new FriendsStore(_folder.File(name), transport, () => enabled, value => enabled = value, name, progress, new FocusTimer(progress));
        _open.Add(store);
        return new Side(store, transport, progress);
    }

    private static void Meet(Side a, Side b)
    {
        a.Transport.AddPeer(b.Store.Profile.Id, b.Store.Profile.Name, new IPEndPoint(IPAddress.Loopback, b.Transport.Port));
        b.Transport.AddPeer(a.Store.Profile.Id, a.Store.Profile.Name, new IPEndPoint(IPAddress.Loopback, a.Transport.Port));
    }

    private static async Task Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition());
    }

    private static async Task<(Side Asha, Side Ravi)> Befriend(Side asha, Side ravi)
    {
        Meet(asha, ravi);
        asha.Store.SendFriendRequest(asha.Store.NearbyStrangers.Single());
        await Eventually(() => ravi.Store.IncomingRequests.Count == 1);
        ravi.Store.Answer(ravi.Store.IncomingRequests[0], accept: true);
        await Eventually(() => asha.Store.Friends.Count == 1 && asha.Store.IsOnline(asha.Store.Friends[0]) && ravi.Store.IsOnline(ravi.Store.Friends[0]));
        return (asha, ravi);
    }

    [Fact]
    public async Task FriendsPairChatAndShareCards()
    {
        var (asha, ravi) = await Befriend(Open("Asha"), Open("Ravi"));
        Assert.Equal("Ravi", asha.Store.Friends[0].Name);
        Assert.Equal(asha.Store.Friends[0].Token, ravi.Store.Friends[0].Token);

        var raviId = ravi.Store.Profile.Id;
        asha.Store.Send("Quiz me on 3NF", raviId, new StudySharedItem.Cards("DBMS", [new SharedCard("What is 3NF?", "No transitive dependency.")]));
        await Eventually(() => ravi.Store.Conversation(asha.Store.Profile.Id).Count == 1);
        await Eventually(() => asha.Store.Conversation(raviId)[0].IsDelivered);
        Assert.Equal(1, ravi.Store.UnreadCount(asha.Store.Profile.Id));
        ravi.Store.MarkRead(asha.Store.Profile.Id);
        Assert.Equal(0, ravi.Store.TotalUnread);
    }

    [Fact]
    public async Task StatusAndStudyTogether()
    {
        var (asha, ravi) = await Befriend(Open("Asha"), Open("Ravi"));
        asha.Store.InviteToStudy(ravi.Store.Profile.Id, "DBMS", 25);
        await Eventually(() => ravi.Store.Invitation is { Minutes: 25, Subject: "DBMS" });
        await Eventually(() => ravi.Store.Friends[0].Status?.Activity == StudyActivity.Focusing);
        ravi.Store.AcceptInvitation();
        Assert.Null(ravi.Store.Invitation);
    }

    [Fact]
    public async Task MessagesWaitUntilTheFriendIsBack()
    {
        var (asha, ravi) = await Befriend(Open("Asha"), Open("Ravi"));
        var raviId = ravi.Store.Profile.Id;
        ravi.Store.SetEnabled(false);
        await Eventually(() => !asha.Store.IsOnline(asha.Store.Friends[0]));
        asha.Store.Send("Are you there?", raviId);
        Assert.False(asha.Store.Conversation(raviId)[0].IsDelivered);

        ravi.Store.SetEnabled(true);
        Meet(asha, ravi);
        // The friend with the smaller id calls; make the other side see them too.
        await Eventually(() => ravi.Store.Conversation(asha.Store.Profile.Id).Count == 1);
        await Eventually(() => asha.Store.Conversation(raviId)[0].IsDelivered);
    }

    [Fact]
    public async Task UnfriendEndsItOnBothSides()
    {
        var (asha, ravi) = await Befriend(Open("Asha"), Open("Ravi"));
        asha.Store.Remove(ravi.Store.Profile.Id);
        Assert.Empty(asha.Store.Friends);
        await Eventually(() => ravi.Store.Friends.Count == 0);
    }

    [Fact]
    public async Task FriendsSurviveARestartAndReconnectWithoutSendingTheToken()
    {
        var (asha, ravi) = await Befriend(Open("Asha"), Open("Ravi"));
        var token = asha.Store.Friends[0].Token;
        asha.Store.Dispose();
        ravi.Store.Dispose();

        var asha2 = Open("Asha");
        var ravi2 = Open("Ravi");
        Assert.Equal(token, Assert.Single(asha2.Store.Friends).Token);
        Meet(asha2, ravi2);
        await Eventually(() => asha2.Store.IsOnline(asha2.Store.Friends[0]) && ravi2.Store.IsOnline(ravi2.Store.Friends[0]));
    }

    [Fact]
    public void ThisPcKeepsItsIdWhenTheFileCanNotBeReadJustNow()
    {
        var id = Open("Asha").Store.Profile.Id;
        var file = _folder.File(Path.Combine("Asha", "profile.json"));
        var before = File.ReadAllText(file);
        Side again;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) again = Open("Asha");
        Assert.Equal(0, again.Transport.Port); // it does not show itself under another id
        Assert.Equal(before, File.ReadAllText(file));
        again.Store.StartIfOn();
        Assert.Equal(id, again.Store.Profile.Id);
        Assert.NotEqual(0, again.Transport.Port);
    }

    [Fact]
    public void ADamagedProfileIsKeptBesideTheNewOne()
    {
        Directory.CreateDirectory(_folder.File("Asha"));
        File.WriteAllText(_folder.File(Path.Combine("Asha", "profile.json")), "{ half");
        Assert.NotEqual(0, Open("Asha").Transport.Port);
        var aside = Assert.Single(Directory.GetFiles(_folder.File("Asha"), "profile.json.bad-*"));
        Assert.Equal("{ half", File.ReadAllText(aside));
    }

    [Fact]
    public async Task ARequestThatIsOverMakesNoFriend()
    {
        var (asha, ravi) = (Open("Asha"), Open("Ravi"));
        Meet(asha, ravi);
        asha.Store.SendFriendRequest(asha.Store.NearbyStrangers.Single());
        await Eventually(() => ravi.Store.IncomingRequests.Count == 1);
        var request = ravi.Store.IncomingRequests[0];
        ravi.Store.Answer(request, accept: false);
        ravi.Store.Answer(request, accept: true); // pressed on a card that was still shown
        Assert.Empty(ravi.Store.Friends);
        await Eventually(() => !asha.Store.HasSentRequest(ravi.Store.Profile.Id)); // it can be asked again
    }

    [Fact]
    public async Task SomeoneWithTheWrongTokenIsRefused()
    {
        var (asha, ravi) = await Befriend(Open("Asha"), Open("Ravi"));
        var ashaId = asha.Store.Profile.Id;
        asha.Store.Dispose();

        // An impostor using Asha's id but not her token.
        var impostor = new LanTransport(IPAddress.Loopback, discovery: false);
        _open.Add(impostor);
        impostor.Start(new StudyProfile(ashaId, "Asha"));
        var disconnected = false;
        impostor.Event += e => { if (e is TransportEvent.Disconnected) disconnected = true; };
        impostor.AddPeer(ravi.Store.Profile.Id, "Ravi", new IPEndPoint(IPAddress.Loopback, ravi.Transport.Port));
        impostor.Invite(ravi.Store.Profile.Id, binding => new StudyWire.Hello(new StudyProfile(ashaId, "Asha"), StudySocial.TokenProof(StudySocial.NewToken(), binding, ashaId)).Encoded());
        await Eventually(() => disconnected);
        Assert.Empty(ravi.Store.IncomingRequests);
        Assert.False(ravi.Store.IsOnline(ravi.Store.Friends[0]));
    }

    [Fact]
    public async Task GarbageOnTheSocketIsDropped()
    {
        var ravi = Open("Ravi");
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ravi.Transport.Port);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 0xFF, 0xFF, 1, 2, 3 });
        var buffer = new byte[256];
        var total = 0;
        // Ravi sends its key, then hangs up on the bad one.
        for (var read = 1; read > 0 && total < 4_096; total += read)
            read = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(ravi.Store.IncomingRequests);
    }

    [Fact]
    public void AnnouncementsAreChecked()
    {
        var id = Guid.NewGuid();
        var good = LanTransport.ParseAnnouncement(System.Text.Encoding.UTF8.GetBytes($"{{\"v\":1,\"id\":\"{id}\",\"name\":\"Asha\\nX\",\"port\":5000}}"));
        Assert.Equal((id, "Asha X", 5000), good);
        Assert.Null(LanTransport.ParseAnnouncement(System.Text.Encoding.UTF8.GetBytes($"{{\"v\":1,\"id\":\"{id}\",\"port\":0}}")));
        Assert.Null(LanTransport.ParseAnnouncement(new byte[600]));
    }

    public void Dispose()
    {
        foreach (var item in _open) item.Dispose();
        _folder.Dispose();
    }
}
