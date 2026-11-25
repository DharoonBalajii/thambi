using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Thambi.Core;
using Thambi.Core.Ai;

namespace Thambi.Services.Ai;

/// <summary>Thrown for a non-2xx answer. The message carries the status and the start of the body, never the key.</summary>
public sealed class AnswerModelException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// Streams answers from OpenRouter's Anthropic-compatible messages API, the same endpoint and
/// request rules as the Mac (ClaudeAPI.swift). The key is read from the secret store for each
/// request and only ever placed in the Authorization header.
/// </summary>
public sealed class OpenRouterAnswerModel : IAnswerModel, IDisposable
{
    private readonly HttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly Uri _endpoint;

    /// <param name="handler">Tests pass a fake handler; the app passes null for a cookie-free, cache-free handler.</param>
    public OpenRouterAnswerModel(ISecretStore secrets, HttpMessageHandler? handler = null, string endpoint = AnthropicRequest.OpenRouterMessagesUrl)
    {
        _secrets = secrets;
        _endpoint = new Uri(endpoint);
        _http = new HttpClient(handler ?? CreateHandler(), disposeHandler: true) { Timeout = TimeSpan.FromMinutes(5) };
    }

    /// <summary>No cookies, no proxy credentials cached, TLS sessions reused (the Mac saw handshake failures on cold large uploads).</summary>
    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectTimeout = TimeSpan.FromSeconds(20),
    };

    /// <summary>Opens the TLS connection ahead of the first question (a HEAD to the host root; failures ignored).</summary>
    public async Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, new Uri(_endpoint, "/"));
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) { /* an optimisation only */ }
    }

    public async Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
    {
        var key = _secrets.Read(SecretKind.OpenRouter);
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("No OpenRouter key is saved. Add one in Settings.");

        var body = AnthropicRequest.Build(request).ToJsonString();
        using var message = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        message.Headers.TryAddWithoutValidation("X-Title", "Thambi");
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            // The body is quoted in the error (and the log), so the key is cut out in case anything echoes it.
            var errorBody = (await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Replace(key, "[key]", StringComparison.Ordinal);
            throw new AnswerModelException(response.StatusCode, $"API error ({(int)response.StatusCode}): {(errorBody.Length > 300 ? errorBody[..300] : errorBody)}");
        }

        var reader = new SseReader();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var lines = new StreamReader(stream, Encoding.UTF8);
        while (!reader.IsDone)
        {
            var line = await lines.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null) break;
            if (reader.Feed(line) is not null) onTextChunk?.Invoke(reader.Text);
        }
        if (reader.ErrorType is { } errorType && reader.Text.Length == 0)
            throw new AnswerModelException(HttpStatusCode.ServiceUnavailable, $"Stream error: {errorType}");
        return new AnswerResult(reader.Text, reader.Usage with { Model = request.Model, IsHourCache = request.SubjectMemoryText is not null });
    }

    public void Dispose() => _http.Dispose();
}
