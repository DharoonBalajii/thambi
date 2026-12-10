using System.Net;
using System.Text;
using Thambi.Core;
using Thambi.Services.Cloud;

namespace Thambi.Services.Tests;

/// <summary>Connect phone against a fake Thambi Cloud: no real network, nothing spent.</summary>
public class PhoneDevicesTests
{
    private const string Server = "https://api.dhelix.site";

    private static MemorySecrets SignedIn()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, "thb_" + new string('a', 40));
        return secrets;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task PairCode_IsAskedForWithTheTokenAndRead()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, """{"code":"ABCDE-FGHJK","expires_in":300}"""));
        var result = await PhoneDevices.MakePairCodeAsync(Server, SignedIn(), handler);
        Assert.True(result.Ok);
        Assert.Equal("thambi-pair:ABCDE-FGHJK", result.Value!.QrText);
        var (request, body) = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/v1/devices/pair-code", request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal("{}", body);
    }

    [Fact]
    public async Task SignedOut_NothingIsSent()
    {
        var handler = new FakeHandler(_ => throw new InvalidOperationException("must not be called"));
        var result = await PhoneDevices.MakePairCodeAsync(Server, new MemorySecrets(), handler);
        Assert.Equal("Sign in to your Thambi account first.", result.Problem);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TheServersOwnSentenceIsShown()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.TooManyRequests, """{"type":"error","error":{"type":"rate_limit_error","message":"Use one of the codes already shown, or wait 5 minutes."}}"""));
        var result = await PhoneDevices.MakePairCodeAsync(Server, SignedIn(), handler);
        Assert.Equal("Use one of the codes already shown, or wait 5 minutes.", result.Problem);
    }

    [Fact]
    public async Task AnEndedSignIn_SaysSignInAgain()
    {
        var result = await PhoneDevices.ListAsync(Server, SignedIn(), new FakeHandler(_ => Json(HttpStatusCode.Unauthorized, "{}")));
        Assert.Contains("Sign in again", result.Problem);
    }

    [Fact]
    public async Task AStrangeCode_IsNotShown()
    {
        var result = await PhoneDevices.MakePairCodeAsync(Server, SignedIn(), new FakeHandler(_ => Json(HttpStatusCode.OK, """{"code":"<b>hi</b>"}""")));
        Assert.Null(result.Value);
        Assert.NotNull(result.Problem);
    }

    [Fact]
    public async Task NoNetwork_IsSaidPlainly()
    {
        var result = await PhoneDevices.ListAsync(Server, SignedIn(), new FakeHandler(_ => throw new HttpRequestException("offline")));
        Assert.Equal("Can't reach Thambi Cloud. Check your internet.", result.Problem);
    }

    [Fact]
    public async Task Phones_AreListedAndOneRemoved()
    {
        var handler = new FakeHandler(r => r.Method == HttpMethod.Delete
            ? Json(HttpStatusCode.OK, """{"ok":true}""")
            : Json(HttpStatusCode.OK, """{"devices":[{"id":3,"name":"Pixel 8","platform":"android","last_seen":"2026-12-10T04:00:00.000Z","notifications":1}]}"""));
        var list = await PhoneDevices.ListAsync(Server, SignedIn(), handler);
        Assert.Equal("Pixel 8", list.Value!.Single().Name);
        Assert.Null(await PhoneDevices.RemoveAsync(Server, 3, SignedIn(), handler));
        Assert.Equal("/v1/devices/3", handler.Requests.Last().Request.RequestUri!.AbsolutePath);
        Assert.Equal("That phone can't be removed.", await PhoneDevices.RemoveAsync(Server, 0, SignedIn(), handler));
    }

    [Fact]
    public void QrCode_IsAPng()
    {
        var png = PhoneDevices.QrPng("thambi-pair:ABCDE-FGHJK");
        Assert.True(png.Length > 100);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
    }
}
