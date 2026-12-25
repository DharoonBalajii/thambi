using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Privacy;
using Thambi.Core.Routing;
using Thambi.Services.Ai;
using Thambi.Services.Net;
using Thambi.Services.Speech;
using Thambi.Services.Transcription;

namespace Thambi.Services.Tests;

/// <summary>An HTTP handler that answers from a function and records every request. No real network, no spend.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public readonly List<(HttpRequestMessage Request, string? Body)> Requests = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        return respond(request);
    }
}

internal sealed class MemorySecrets : ISecretStore
{
    public readonly Dictionary<SecretKind, string> Values = [];
    public string? Read(SecretKind kind) => Values.GetValueOrDefault(kind);
    public void Write(SecretKind kind, string value) => Values[kind] = value;
    public void Delete(SecretKind kind) => Values.Remove(kind);
}

public class AssemblyAITests
{
    [Fact]
    public async Task TokenFetch_SendsTheKeyHeaderToTheTokenUrl()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.AssemblyAI, "aai-test-key");
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"token":"temp-123"}""") });
        using var transcriber = new AssemblyAITranscriber(secrets, handler);

        Assert.Equal("temp-123", (await transcriber.FetchTokenAsync(CancellationToken.None)).Token);
        var request = handler.Requests.Single().Request;
        Assert.Equal("streaming.assemblyai.com", request.RequestUri!.Host);
        Assert.Contains("expires_in_seconds", request.RequestUri.Query);
        Assert.Equal("aai-test-key", request.Headers.GetValues("Authorization").Single());
    }

    [Fact]
    public async Task TokenFetch_FailsCleanly()
    {
        var secrets = new MemorySecrets();
        using var noKey = new AssemblyAITranscriber(secrets, new FakeHandler(_ => throw new InvalidOperationException()));
        Assert.False(noKey.HasKey);
        await Assert.ThrowsAsync<InvalidOperationException>(() => noKey.FetchTokenAsync(CancellationToken.None));

        secrets.Write(SecretKind.AssemblyAI, "aai-test-key");
        using var refused = new AssemblyAITranscriber(secrets, new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") }));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => refused.FetchTokenAsync(CancellationToken.None));
        Assert.Contains("403", error.Message);
        Assert.DoesNotContain("aai-test-key", error.Message);
    }

    [Fact]
    public async Task WithoutAnOwnKey_TokensComeFromThambiCloud()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, "thb_test-not-real");
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"token":"temp-9","slot":2}""") });
        using var transcriber = new AssemblyAITranscriber(secrets, handler, cloudServer: () => "https://thambi.example.test");

        Assert.False(transcriber.HasKey);
        Assert.True(transcriber.CanListen);
        Assert.Equal(("temp-9", (int?)2), await transcriber.FetchTokenAsync(CancellationToken.None));
        var (request, body) = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://thambi.example.test/v1/speech/token", request.RequestUri!.ToString());
        Assert.Equal("Bearer thb_test-not-real", request.Headers.Authorization!.ToString());
        Assert.Equal("{}", body);
    }

    [Fact]
    public async Task ThambiCloudRefusals_ReachTheStudentAsTheServerWroteThem()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, "thb_test-not-real");
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"type":"error","error":{"type":"rate_limit_error","message":"That is all the spoken questions for today. Type your question instead."}}"""),
        });
        using var transcriber = new AssemblyAITranscriber(secrets, handler, cloudServer: () => "https://thambi.example.test");
        var error = await Assert.ThrowsAsync<SpeechUnavailableException>(() => transcriber.FetchTokenAsync(CancellationToken.None));
        Assert.Contains("Type your question", error.UserMessage);

        using var nothing = new AssemblyAITranscriber(new MemorySecrets(), handler, cloudServer: () => "https://thambi.example.test");
        Assert.False(nothing.CanListen);
    }

    [Fact]
    public async Task APassThatComesTooLate_IsAFailure_SoThisPcHearsTheQuestion()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.AssemblyAI, "aai-test-key");
        var gate = new NetworkGate(() => new NetworkDoor.Switches(), () => new NetworkDoor.Places([]));
        // What HttpClient throws when its time is up. A cancelled task would look like keys that were let go.
        using var transcriber = new AssemblyAITranscriber(secrets, new FakeHandler(_ => throw new TaskCanceledException()), gate: gate);
        await Assert.ThrowsAsync<TimeoutException>(() => transcriber.OpenAsync([], CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"type":"Begin","id":"1","expires_at":1795709223}""", true)]
    [InlineData("""{"type":"Turn","transcript":"Begin"}""", false)]
    [InlineData("""{"type":"Error","error":"Begin"}""", false)]
    [InlineData("""{"type":1}""", false)]
    [InlineData("[]", false)]
    [InlineData("Begin", false)]
    public void TheServiceListens_OnceItSaysSo(string message, bool begins) => Assert.Equal(begins, AssemblyAITranscriber.IsBeginning(message));

    [Theory]
    [InlineData("Unauthorized Connection: Insufficient balance", true)]
    [InlineData("Unauthorized Connection: account disabled", true)]
    [InlineData("Unauthorized Connection: too many concurrent sessions", false)]
    [InlineData("rate limited", false)]
    [InlineData(null, false)]
    public void OnlyAccountProblems_MoveToTheNextKey(string? reason, bool refused) =>
        Assert.Equal(refused, AssemblyAITranscriber.IsRefusedAccount(reason));
}
