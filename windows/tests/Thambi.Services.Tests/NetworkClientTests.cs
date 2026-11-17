using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Routing;
using Thambi.Services.Ai;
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

public class OpenRouterTests
{
    private const string FakeKey = "sk-or-v1-test-not-a-real-key";

    private static AnswerRequest Request(string model = ModelRouter.HaikuModelId) =>
        new() { Model = model, SystemPrompt = "s", UserPrompt = "what is this" };

    private static HttpResponseMessage Sse(params string[] lines) =>
        new(HttpStatusCode.OK) { Content = new StringContent(string.Join("\n", lines) + "\n", Encoding.UTF8, "text/event-stream") };

    [Fact]
    public async Task Streams_TextWithTheRightHeadersAndBody()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.OpenRouter, FakeKey);
        var handler = new FakeHandler(_ => Sse(
            """data: {"type":"message_start","message":{"usage":{"input_tokens":12}}}""",
            """data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hello"}}""",
            """data: {"type":"content_block_delta","delta":{"type":"text_delta","text":" there."}}""",
            """data: {"type":"message_delta","usage":{"output_tokens":3}}""",
            """data: {"type":"message_stop"}"""));
        using var model = new OpenRouterAnswerModel(secrets, handler);
        var chunks = new List<string>();

        var result = await model.StreamAsync(Request("evil/model"), chunks.Add, CancellationToken.None);

        Assert.Equal("Hello there.", result.Text);
        Assert.Equal(["Hello", "Hello there."], chunks);
        Assert.Equal(12, result.Usage.InputTokens);
        var (request, body) = handler.Requests.Single();
        Assert.Equal("openrouter.ai", request.RequestUri!.Host);
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal(FakeKey, request.Headers.Authorization.Parameter);
        Assert.Equal("Thambi", request.Headers.GetValues("X-Title").Single());
        Assert.Equal(ModelRouter.HaikuModelId, JsonNode.Parse(body!)!["model"]!.GetValue<string>()); // the allowlist held
    }

    [Fact]
    public async Task NoKey_ThrowsBeforeAnyRequest()
    {
        var handler = new FakeHandler(_ => throw new InvalidOperationException("must not be called"));
        using var model = new OpenRouterAnswerModel(new MemorySecrets(), handler);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.StreamAsync(Request(), null, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Errors_CarryTheStatusButNeverTheKey()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.OpenRouter, FakeKey);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent($$"""{"error":"bad key {{FakeKey}}"}"""),
        });
        using var model = new OpenRouterAnswerModel(secrets, handler);
        var error = await Assert.ThrowsAsync<AnswerModelException>(() => model.StreamAsync(Request(), null, CancellationToken.None));
        Assert.Equal(HttpStatusCode.Unauthorized, error.Status);
        Assert.DoesNotContain(FakeKey, error.Message);
        Assert.DoesNotContain(FakeKey, error.ToString());
    }

    [Fact]
    public async Task StreamErrorWithNoText_Throws()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.OpenRouter, FakeKey);
        using var model = new OpenRouterAnswerModel(secrets, new FakeHandler(_ => Sse("""data: {"type":"error","error":{"type":"overloaded_error"}}""")));
        var error = await Assert.ThrowsAsync<AnswerModelException>(() => model.StreamAsync(Request(), null, CancellationToken.None));
        Assert.Contains("overloaded_error", error.Message);
    }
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

        Assert.Equal("temp-123", await transcriber.FetchTokenAsync(CancellationToken.None));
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
}

public class LocalVoiceServerTests
{
    [Fact]
    public async Task Speak_PostsToLoopbackWithTheClientHeader()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
        using var client = new LocalVoiceServerClient(handler);
        Assert.Equal([1, 2, 3], await client.SpeakAsync("hello", CancellationToken.None));
        var (request, body) = handler.Requests.Single();
        Assert.Equal("127.0.0.1", request.RequestUri!.Host);
        Assert.Equal(8789, request.RequestUri.Port);
        Assert.Equal("/speak", request.RequestUri.AbsolutePath);
        Assert.Equal("1", request.Headers.GetValues("x-thambi-client").Single());
        Assert.Equal("hello", JsonNode.Parse(body!)!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Availability_IsFalseWhenNothingAnswers()
    {
        using var client = new LocalVoiceServerClient(new FakeHandler(_ => throw new HttpRequestException("refused")));
        Assert.False(await client.IsAvailableAsync());
        await client.WarmAsync(); // never throws
    }
}
