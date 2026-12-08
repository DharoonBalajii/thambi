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
    public void Models_MapOntoWhatTheServerOffers()
    {
        Assert.Equal(ThambiCloud.DeepSeekModelId, ThambiCloud.ServerModel("anthropic/claude-sonnet-5.5"));
        Assert.Equal(ThambiCloud.HaikuModelId, ThambiCloud.ServerModel("anthropic/claude-haiku-5.5"));
        Assert.Equal(ThambiCloud.HaikuModelId, ThambiCloud.ServerModel("evil/model"));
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
