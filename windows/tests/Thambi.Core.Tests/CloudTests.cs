using Thambi.Core.Cloud;

namespace Thambi.Core.Tests;

public class CloudTests
{
    [Theory]
    [InlineData("thambi.example.com", "https://thambi.example.com/v1/messages")]
    [InlineData("https://thambi.example.com/", "https://thambi.example.com/v1/messages")]
    [InlineData("https://thambi.example.com/v1/messages", "https://thambi.example.com/v1/messages")]
    [InlineData("http://127.0.0.1:8790", "http://127.0.0.1:8790/v1/messages")]
    [InlineData("http://localhost:8790/", "http://localhost:8790/v1/messages")]
    public void Addresses_BecomeTheMessagesEndpoint(string server, string expected) =>
        Assert.Equal(expected, ThambiCloud.MessagesUri(server)?.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("http://thambi.example.com")]          // a token must never travel unencrypted
    [InlineData("https://user:pass@thambi.example.com")]
    [InlineData("https://thambi.example.com/?x=1")]
    [InlineData("ftp://thambi.example.com")]
    public void Addresses_ThatAreRefused(string server) => Assert.Null(ThambiCloud.MessagesUri(server));

    [Fact]
    public void OtherEndpoints_AreOnTheSameServer()
    {
        Assert.Equal("https://a.example.com/v1/signup", ThambiCloud.SignupUri("a.example.com/v1/messages")?.ToString());
        Assert.Equal("https://a.example.com/v1/chat/poll?client=abc", ThambiCloud.EndpointUri("https://a.example.com", "/v1/chat/poll?client=abc")?.ToString());
    }

    [Fact]
    public void Invites_Usernames_Tokens()
    {
        Assert.Equal("INV-ABCD-EFGH-JKLM", ThambiCloud.NormalizedInvite("inv abcd efgh jklm"));
        Assert.Equal("INV-ABCD-EFGH-JKLM", ThambiCloud.NormalizedInvite("ABCDEFGHJKLM"));
        Assert.Null(ThambiCloud.NormalizedInvite("INV-ABCD-EFGH-JKL0"));   // 0 is never used
        Assert.True(ThambiCloud.IsPlausibleUsername("new.student"));
        Assert.False(ThambiCloud.IsPlausibleUsername("New Student"));
        Assert.True(ThambiCloud.IsPlausibleToken("thb_" + new string('a', 43)));
        Assert.False(ThambiCloud.IsPlausibleToken("sk-or-v1-" + new string('a', 43)));
    }

    [Fact]
    public void TheServerChoosesTheModel()
    {
        Assert.Equal(ThambiCloud.HaikuModelId, ThambiCloud.ServerModel("anthropic/claude-sonnet-5.5"));
        Assert.Equal(ThambiCloud.HaikuModelId, ThambiCloud.ServerModel("evil/model"));
    }

    [Fact]
    public void TheBuiltInServer_IsUsed_AndItsEndpoints()
    {
        Assert.Equal("https://api.dhelix.site", ThambiCloud.ServerInUse("https://other.example.com"));
        Assert.Equal("https://api.dhelix.site/v1/account/token", ThambiCloud.AccountTokenUri(ThambiCloud.BuiltInServer)!.ToString());
        Assert.Equal("https://api.dhelix.site/v1/me", ThambiCloud.MeUri(ThambiCloud.BuiltInServer)!.ToString());
        var state = new string('a', 43);
        Assert.Equal($"https://api.dhelix.site/account/windows?port=50123&state={state}", ThambiCloud.SigninPageUri(ThambiCloud.BuiltInServer, 50123, state)!.ToString());
        Assert.Null(ThambiCloud.SigninPageUri(ThambiCloud.BuiltInServer, 80, state));
        Assert.Null(ThambiCloud.SigninPageUri(ThambiCloud.BuiltInServer, 50123, "short"));
        Assert.Null(ThambiCloud.SigninPageUri(ThambiCloud.BuiltInServer, 50123, new string('a', 40) + "&x=1"));
    }

    [Fact]
    public void AccountReplies_AreRead()
    {
        var token = "thb_" + new string('a', 43);
        Assert.Equal(new ThambiCloud.AccountReply.Connected("asha", token, true),
            ThambiCloud.ParseAccountReply(200, $$"""{"name":"asha","token":"{{token}}","new_account":true}"""));
        Assert.Equal(new ThambiCloud.AccountReply.Connected("asha", token, false),
            ThambiCloud.ParseAccountReply(200, $$"""{"name":"asha","token":"{{token}}"}"""));
        Assert.IsType<ThambiCloud.AccountReply.Problem>(ThambiCloud.ParseAccountReply(200, """{"name":"asha","token":"sk-nope"}"""));
        Assert.IsType<ThambiCloud.AccountReply.NeedsInvite>(ThambiCloud.ParseAccountReply(403, """{"error":{"type":"invite_required","message":"x"}}"""));
        Assert.IsType<ThambiCloud.AccountReply.SignInAgain>(ThambiCloud.ParseAccountReply(401, "not json"));
        Assert.Equal(new ThambiCloud.AccountReply.Problem("That invite code was already used."),
            ThambiCloud.ParseAccountReply(400, """{"error":{"type":"invalid_request_error","message":"That invite code was already used."}}"""));
        Assert.Equal(new ThambiCloud.AccountReply.Problem("The server said no (500)."), ThambiCloud.ParseAccountReply(500, ""));
    }

    [Fact]
    public void DailyLimits_AreReadAndSaid()
    {
        var limits = ThambiCloud.ParseDailyLimits("""{"name":"asha","limits":{"questions_per_day":50,"uploads_per_day":25},"left":{"questions":47,"uploads":1}}""");
        Assert.Equal(new ThambiCloud.DailyLimits(50, 25, 47, 1), limits);
        Assert.Equal("50 questions and 25 pictures a day. 47 questions and 1 picture left today.", ThambiCloud.DailyLimitsText(limits!));
        Assert.Null(ThambiCloud.ParseDailyLimits("""{"limits":{"questions_per_day":-1,"uploads_per_day":25},"left":{"questions":0,"uploads":0}}"""));
        Assert.Null(ThambiCloud.ParseDailyLimits("""{"limits":{"questions_per_day":"50"}}"""));
        Assert.Null(ThambiCloud.ParseDailyLimits("nope"));
    }

    [Fact]
    public void Errors_AreSaidPlainly()
    {
        Assert.Contains("access token", ThambiCloud.ErrorText(401, ""));
        Assert.Equal("That is the most questions for today.", ThambiCloud.ErrorText(429, """API error (429): {"type":"error","error":{"type":"rate_limit_error","message":"That is the most questions for today."}}"""));
        Assert.Contains("limiting", ThambiCloud.ErrorText(429, "not json"));
        Assert.Contains("Couldn't reach", ThambiCloud.ErrorText(500, ""));
        Assert.Equal("Use https. Plain http is allowed only for this PC (localhost).", ThambiCloud.AddressProblem("http://a.example.com"));
    }

    [Fact]
    public void QuickTunnels_Poll()
    {
        Assert.True(ThambiCloud.UsesPolling("https://quiet-river-1234.trycloudflare.com"));
        Assert.False(ThambiCloud.UsesPolling("https://api.example.com"));
        Assert.False(ThambiCloud.UsesPolling("https://trycloudflare.com.evil.example"));
    }
}
