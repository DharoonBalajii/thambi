using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Services.Cloud;

namespace Thambi.Services.Tests;

/// <summary>Account sign-in. The "browser" is a local HttpClient posting to the loopback listener,
/// and the Thambi server is a fake handler: nothing leaves this machine.</summary>
public class CloudAccountTests
{
    private const string Server = "https://thambi.example.com";
    private static readonly string Token = "thb_" + new string('k', 43);
    private static readonly string Session = "eyJ.fake-clerk-session." + new string('s', 40);

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>Acts as the sign-in page: posts the state and session back, as the page's form does.</summary>
    private static Action<Uri> Browser(Func<string, string>? stateFor = null, string? origin = "null", List<HttpStatusCode>? statuses = null) => page =>
    {
        var query = System.Web.HttpUtility.ParseQueryString(page.Query);
        var port = int.Parse(query["port"]!);
        var state = stateFor?.Invoke(query["state"]!) ?? query["state"]!;
        _ = Task.Run(async () =>
        {
            using var browser = new HttpClient();
            using var post = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/thambi-callback")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["state"] = state, ["session"] = Session }),
            };
            if (origin is not null) post.Headers.Add("Origin", origin);
            using var response = await browser.SendAsync(post);
            statuses?.Add(response.StatusCode);
        });
    };

    [Fact]
    public async Task SigningIn_OpensTheServersPage_TradesTheSession_AndSavesTheToken()
    {
        var secrets = new MemorySecrets();
        Uri? opened = null;
        var browser = Browser();
        var server = new FakeHandler(_ => Json(HttpStatusCode.OK, $$"""{"name":"asha","token":"{{Token}}","new_account":true}"""));

        var reply = await CloudAccount.SignInAsync(Server, null, null, null, secrets, page => { opened = page; browser(page); }, server, TimeSpan.FromSeconds(10));

        Assert.Equal(new ThambiCloud.AccountReply.Connected("asha", Token, true), reply);
        Assert.Equal(Token, secrets.Read(SecretKind.ThambiCloud));
        Assert.StartsWith("https://thambi.example.com/account/windows?port=", opened!.ToString());
        var (request, body) = server.Requests.Single();
        Assert.Equal("https://thambi.example.com/v1/account/token", request.RequestUri!.ToString());
        Assert.Equal("Bearer " + Session, request.Headers.Authorization!.ToString());
        Assert.Equal("{}", body);
    }

    [Fact]
    public async Task AWrongState_OrAnotherSite_IsRefused_AndTheWaitEnds()
    {
        var statuses = new List<HttpStatusCode>();
        var server = new FakeHandler(_ => throw new InvalidOperationException("must not be called"));

        var wrongState = await CloudAccount.SignInAsync(Server, null, null, null, new MemorySecrets(), Browser(stateFor: s => new string('x', s.Length), statuses: statuses), server, TimeSpan.FromSeconds(2));
        var otherSite = await CloudAccount.SignInAsync(Server, null, null, null, new MemorySecrets(), Browser(origin: "https://evil.example.com", statuses: statuses), server, TimeSpan.FromSeconds(2));

        Assert.IsType<ThambiCloud.AccountReply.Problem>(wrongState);
        Assert.IsType<ThambiCloud.AccountReply.Problem>(otherSite);
        Assert.Equal([HttpStatusCode.Forbidden, HttpStatusCode.Forbidden], statuses);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task AnInvite_IsChecked_BeforeTheBrowserOpens_AndSentWithTheUsername()
    {
        var opened = false;
        var bad = await CloudAccount.SignInAsync(Server, "INV-0000", "asha", null, new MemorySecrets(), _ => opened = true);
        Assert.Equal(new ThambiCloud.AccountReply.Problem("An invite code looks like INV-ABCD-EFGH-JKLM."), bad);
        Assert.False(opened);

        var server = new FakeHandler(_ => Json(HttpStatusCode.OK, $$"""{"name":"asha","token":"{{Token}}","new_account":true}"""));
        await CloudAccount.SignInAsync(Server, "inv abcd efgh jklm", " Asha ", null, new MemorySecrets(), Browser(), server, TimeSpan.FromSeconds(10));
        var body = JsonNode.Parse(server.Requests.Single().Body!)!;
        Assert.Equal("INV-ABCD-EFGH-JKLM", body["invite"]!.GetValue<string>());
        Assert.Equal("asha", body["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task ANewAccount_IsAskedForAnInvite_AndNothingIsSaved()
    {
        var secrets = new MemorySecrets();
        var server = new FakeHandler(_ => Json(HttpStatusCode.Forbidden, """{"error":{"type":"invite_required","message":"x"}}"""));
        var reply = await CloudAccount.SignInAsync(Server, null, null, Token, secrets, Browser(), server, TimeSpan.FromSeconds(10));
        Assert.IsType<ThambiCloud.AccountReply.NeedsInvite>(reply);
        Assert.Null(secrets.Read(SecretKind.ThambiCloud));
        Assert.Equal(Token, JsonNode.Parse(server.Requests.Single().Body!)!["token"]!.GetValue<string>());   // the old token keeps its history
    }

    [Fact]
    public async Task DailyLimits_UseTheSavedToken()
    {
        var secrets = new MemorySecrets();
        Assert.Null(await CloudAccount.DailyLimitsAsync(Server, secrets, new FakeHandler(_ => throw new InvalidOperationException())));
        secrets.Write(SecretKind.ThambiCloud, Token);
        var server = new FakeHandler(_ => Json(HttpStatusCode.OK, """{"limits":{"questions_per_day":50,"uploads_per_day":25},"left":{"questions":47,"uploads":22}}"""));
        Assert.Equal(new ThambiCloud.DailyLimits(50, 25, 47, 22), await CloudAccount.DailyLimitsAsync(Server, secrets, server));
        Assert.Equal("Bearer " + Token, server.Requests.Single().Request.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task IdleConnections_DontHoldUpTheSignIn()
    {
        using var loopback = LoopbackSignin.Start(Server);
        // A browser (or anything else) opens sockets and says nothing.
        var idle = Enumerable.Range(0, 3).Select(_ => new System.Net.Sockets.TcpClient()).ToList();
        foreach (var socket in idle) await socket.ConnectAsync(IPAddress.Loopback, loopback.Port);
        var wait = loopback.WaitForSessionAsync(TimeSpan.FromSeconds(20));
        var started = System.Diagnostics.Stopwatch.StartNew();
        Browser()(new Uri($"{Server}/account/windows?port={loopback.Port}&state={loopback.State}"));

        Assert.Equal(Session, await wait);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(4), $"took {started.Elapsed}");
        foreach (var socket in idle) socket.Dispose();
    }

    [Fact]
    public async Task Cancelling_StopsTheWait()
    {
        using var loopback = LoopbackSignin.Start(Server);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loopback.WaitForSessionAsync(TimeSpan.FromMinutes(5), cancel.Token));
    }

    [Fact]
    public void Forms_AreReadAsABrowserSendsThem()
    {
        var form = LoopbackSignin.ParseForm("state=abc&session=a%2Bb%3Dc&state=second&junk");
        Assert.Equal("abc", form["state"]);
        Assert.Equal("a+b=c", form["session"]);
    }
}
