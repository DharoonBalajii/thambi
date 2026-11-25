using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Transcription;

namespace Thambi.Services.Transcription;

/// <summary>
/// AssemblyAI streaming v3 (u3-rt-pro), as on the Mac. The API key only ever goes to
/// streaming.assemblyai.com to fetch a short-lived token; the audio socket carries the token.
/// One token is fetched ahead of time so a key press does not wait for a round trip.
/// </summary>
public sealed class AssemblyAITranscriber : ITranscriber, IDisposable
{
    private readonly ISecretStore _secrets;
    private readonly HttpClient _http;
    private readonly Func<ClientWebSocket> _socketFactory;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private (string Token, DateTimeOffset FetchedAt)? _prefetched;
    private static readonly TimeSpan TokenFreshFor = TimeSpan.FromMinutes(6);

    public AssemblyAITranscriber(ISecretStore secrets, HttpMessageHandler? handler = null, Func<ClientWebSocket>? socketFactory = null, IThambiLog? log = null)
    {
        _secrets = secrets;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        _socketFactory = socketFactory ?? (() => new ClientWebSocket());
        _log = log ?? NullLog.Instance;
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(_secrets.Read(SecretKind.AssemblyAI));

    /// <summary>Gets a token now so the next key press can use it.</summary>
    public async Task PrefetchTokenAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var token = await FetchTokenAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate) _prefetched = (token, DateTimeOffset.UtcNow);
        }
        catch (Exception error) { _log.Warn($"AssemblyAI token prefetch failed: {error.GetType().Name}"); }
    }

    internal async Task<string> FetchTokenAsync(CancellationToken cancellationToken)
    {
        var key = _secrets.Read(SecretKind.AssemblyAI);
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("No AssemblyAI key is saved.");
        using var request = new HttpRequestMessage(HttpMethod.Get, TurnTranscriptAssembler.TokenUrl);
        request.Headers.TryAddWithoutValidation("Authorization", key);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"AssemblyAI token request failed ({(int)response.StatusCode})");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("token", out var token) && token.GetString() is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException("AssemblyAI token response had no token");
    }

    public async Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
    {
        string? token = null;
        lock (_gate)
        {
            if (_prefetched is { } cached && DateTimeOffset.UtcNow - cached.FetchedAt < TokenFreshFor) token = cached.Token;
            _prefetched = null; // tokens are single-use
        }
        token ??= await FetchTokenAsync(cancellationToken).ConfigureAwait(false);

        var socket = _socketFactory();
        await socket.ConnectAsync(TurnTranscriptAssembler.WebsocketUri(token, keyterms), cancellationToken).ConfigureAwait(false);
        var session = new Session(socket, _log);
        session.StartReceiving();
        _ = PrefetchTokenAsync(CancellationToken.None); // keep one warm for the next press
        return session;
    }

    public void Dispose() => _http.Dispose();

    private sealed class Session(ClientWebSocket socket, IThambiLog log) : ITranscriptionSession
    {
        /// <summary>AssemblyAI wants 50-1000 ms per message; 100 ms of 16 kHz s16le is 3,200 bytes.</summary>
        private const int SendChunkBytes = 3_200;
        /// <summary>How long to wait for the last words after the keys are let go.</summary>
        private static readonly TimeSpan FinalTranscriptGrace = TimeSpan.FromSeconds(1.6);

        private readonly TurnTranscriptAssembler _assembler = new();
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly CancellationTokenSource _lifetime = new();
        private readonly MemoryStream _pendingAudio = new();
        private readonly object _gate = new();
        private TaskCompletionSource _turnEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task? _receiving;

        public void StartReceiving() => _receiving = Task.Run(ReceiveLoopAsync);

        public void SendAudio(byte[] pcm)
        {
            byte[]? toSend = null;
            lock (_gate)
            {
                _pendingAudio.Write(pcm);
                if (_pendingAudio.Length >= SendChunkBytes)
                {
                    toSend = _pendingAudio.ToArray();
                    _pendingAudio.SetLength(0);
                }
            }
            if (toSend is not null) _ = SendAsync(toSend, WebSocketMessageType.Binary);
        }

        private async Task SendAsync(byte[] payload, WebSocketMessageType type)
        {
            await _sendLock.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            try
            {
                if (socket.State == WebSocketState.Open)
                    await socket.SendAsync(payload, type, endOfMessage: true, _lifetime.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                log.Warn($"AssemblyAI send failed: {error.GetType().Name}");
            }
            finally { _sendLock.Release(); }
        }

        private async Task ReceiveLoopAsync()
        {
            var buffer = new byte[16 * 1024];
            var message = new MemoryStream();
            try
            {
                while (socket.State == WebSocketState.Open && !_lifetime.IsCancellationRequested)
                {
                    var result = await socket.ReceiveAsync(buffer, _lifetime.Token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    var json = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                    message.SetLength(0);
                    if (_assembler.Feed(json) && _assembler.LastMessageEndedTurn)
                        _turnEnded.TrySetResult();
                }
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The socket failed or was closed: whatever was heard so far is still delivered.
            }
            finally
            {
                _turnEnded.TrySetResult();
            }
        }

        public async Task<string> FinishAsync(CancellationToken cancellationToken)
        {
            byte[] rest;
            lock (_gate)
            {
                rest = _pendingAudio.ToArray();
                _pendingAudio.SetLength(0);
                _turnEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            if (rest.Length > 0) await SendAsync(rest, WebSocketMessageType.Binary).ConfigureAwait(false);
            await SendAsync(Encoding.UTF8.GetBytes(TurnTranscriptAssembler.ForceEndpointMessage), WebSocketMessageType.Text).ConfigureAwait(false);
            await Task.WhenAny(_turnEnded.Task, Task.Delay(FinalTranscriptGrace, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return _assembler.Transcript;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await SendAsync(Encoding.UTF8.GetBytes(TurnTranscriptAssembler.TerminateMessage), WebSocketMessageType.Text).ConfigureAwait(false);
                if (socket.State == WebSocketState.Open)
                {
                    using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", closeTimeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception) { /* closing is best effort */ }
            _lifetime.Cancel();
            if (_receiving is not null) await Task.WhenAny(_receiving, Task.Delay(500)).ConfigureAwait(false);
            socket.Dispose();
            _lifetime.Dispose();
        }
    }
}
