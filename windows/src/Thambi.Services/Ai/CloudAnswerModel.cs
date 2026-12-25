using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Services.Net;

namespace Thambi.Services.Ai;

/// <summary>A failed answer from Thambi Cloud. <see cref="UserMessage"/> is a fixed sentence (or
/// the server's own limit sentence), never AI text and never the token.</summary>
public sealed class CloudAnswerException(HttpStatusCode status, string userMessage, bool isOnlyThePictures = false)
    : Exception(userMessage), IUserFacingError, IRefusedQuestion
{
    public HttpStatusCode Status { get; } = status;
    public string UserMessage { get; } = userMessage;
    public bool IsOnlyThePictures { get; } = isOnlyThePictures;
}

/// <summary>
/// Streams answers through Thambi Cloud (ClaudeAPI.swift's cloud route on the Mac): the same
/// Anthropic-shaped request, sent to the Thambi server with the student's access token. The
/// server holds the provider key and checks the daily allowance. The token is read from the
/// secret store for each request and only ever placed in the Authorization header.
/// </summary>
public sealed class CloudAnswerModel : IAnswerModel, IDisposable
{
    private readonly HttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly Func<string> _server;
    private readonly DailyAllowance? _allowance;
    private readonly NetworkGate? _door;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    /// <summary>When the connection was last used, on a clock that only goes forward.</summary>
    private long? _lastContact;

    /// <param name="server">The server address, read per request so a change applies to the next question.</param>
    /// <param name="handler">Tests pass a fake handler; the app passes null.</param>
    /// <param name="allowance">Told what the server says is left of today's questions and pictures.</param>
    /// <param name="gate">The door every request goes through. Without it nothing real is sent.</param>
    public CloudAnswerModel(ISecretStore secrets, Func<string> server, HttpMessageHandler? handler = null, DailyAllowance? allowance = null, NetworkGate? gate = null, TimeProvider? time = null)
    {
        _door = gate;
        _time = time ?? TimeProvider.System;
        _allowance = allowance;
        _secrets = secrets;
        _server = server;
        // Cloudflare quick tunnels end a request after 100 s; answers are capped well below that.
        _http = NetworkGate.Client(gate, NetworkDoor.Purpose.Answers, NetworkLimits.Cloud(TimeSpan.FromMinutes(3)), handler: handler);
    }

    public bool IsReady => ThambiCloud.MessagesUri(_server()) is not null && !string.IsNullOrWhiteSpace(_secrets.Read(SecretKind.ThambiCloud));

    /// <summary>Opens the connection while the student is still talking, so the question itself doesn't wait
    /// for it (failures ignored). Nothing of the student's goes along, not even who they are. At most once a
    /// minute, and only when questions may be sent at all: signed in, agreed, and the door open for them.</summary>
    public async Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        if (!IsReady || _door?.IsOpen(NetworkDoor.Purpose.Answers) == false || ThambiCloud.EndpointUri(_server(), "/healthz") is not { } health) return;
        lock (_gate)
        {
            if (!AheadOfTime.IsConnectionDue(_lastContact is { } last ? _time.GetElapsedTime(last).TotalSeconds : null)) return;
            _lastContact = _time.GetTimestamp();
        }
        try
        {
            using var request = NetworkGate.NotCounted(new HttpRequestMessage(HttpMethod.Get, health));
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) { /* an optimisation only */ }
    }

    public async Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
    {
        var endpoint = ThambiCloud.MessagesUri(_server())
            ?? throw new CloudAnswerException(HttpStatusCode.Unauthorized, ThambiCloud.ErrorText(401, ""));
        var token = _secrets.Read(SecretKind.ThambiCloud);
        if (string.IsNullOrWhiteSpace(token)) throw new CloudAnswerException(HttpStatusCode.Unauthorized, ThambiCloud.ErrorText(401, ""));

        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = Body(request) };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        // The answer has begun, so the question has been read. It can be megabytes of pictures, and the
        // answer takes a while: they are not held on to until it ends.
        message.Content = null;
        lock (_gate) _lastContact = _time.GetTimestamp();
        // Said with every answer, and with a refusal too.
        _allowance?.Record(ThambiCloud.HeaderCount(Header(response, ThambiCloud.QuestionsLeftHeader)), ThambiCloud.HeaderCount(Header(response, ThambiCloud.UploadsLeftHeader)));
        if (!response.IsSuccessStatusCode)
        {
            var body = (await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Replace(token, "[token]", StringComparison.Ordinal);
            throw new CloudAnswerException(response.StatusCode, ThambiCloud.ErrorText((int)response.StatusCode, body.Length > 2000 ? body[..2000] : body),
                ThambiCloud.IsUploadAllowanceError((int)response.StatusCode, body));
        }
        var answeredBy = Header(response, ThambiCloud.AnsweredModelHeader);

        var reader = new SseReader();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var lines = new StreamReader(stream, Encoding.UTF8);
        // A stream that goes quiet for a minute is treated as lost, so the question never hangs. One timer
        // for the whole answer, which is hundreds of lines long: it is set again before each of them.
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        while (!reader.IsDone)
        {
            idle.CancelAfter(IdleTimeout);
            string? line;
            try { line = await lines.ReadLineAsync(idle.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("Thambi Cloud stopped answering.");
            }
            // What is done with a line is not the stream's silence.
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            if (line is null) break;
            if (reader.Feed(line) is not null) onTextChunk?.Invoke(reader.Text);
        }
        if (reader.ErrorType is not null && reader.Text.Length == 0)
            throw new CloudAnswerException(HttpStatusCode.ServiceUnavailable, ThambiCloud.ErrorText(503, ""));
        var model = answeredBy is ThambiCloud.HaikuModelId or ThambiCloud.DeepSeekModelId ? answeredBy : ThambiCloud.ServerModel(request.Model);
        return new AnswerResult(reader.Text, reader.Usage with { Model = model, IsHourCache = request.SubjectMemoryText is not null }) { WasCutOff = reader.WasCutOff };
    }

    /// <summary>Written once, straight into the bytes that are sent: with pictures there are megabytes of them.</summary>
    private static ReadOnlyMemoryContent Body(AnswerRequest request)
    {
        // The server offers Haiku and DeepSeek; it answers anything with a picture with Haiku.
        var body = new ReadOnlyMemoryContent(AnthropicRequest.Json(request, ThambiCloud.ServerModel(request.Model)));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/json", "utf-8");
        return body;
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    /// <summary>Shorter in the tests.</summary>
    internal TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public void Dispose() => _http.Dispose();
}
