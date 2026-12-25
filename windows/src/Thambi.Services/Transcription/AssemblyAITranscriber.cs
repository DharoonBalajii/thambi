using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Ask;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Core.Transcription;
using Thambi.Services.Net;

namespace Thambi.Services.Transcription;

/// <summary>
/// AssemblyAI streaming v3 (u3-rt-pro), as on the Mac. The audio socket carries a short-lived token.
/// Thambi Cloud hands out that token (it keeps the AssemblyAI keys, so students need none); a
/// developer's own key, when saved, is used instead and only ever goes to streaming.assemblyai.com.
/// One token is kept ready so a key press does not wait for a round trip, but only while the
/// student is asking out loud: Thambi Cloud tokens count against a daily allowance.
/// </summary>
public sealed class AssemblyAITranscriber : ITranscriber, IDisposable
{
    private readonly ISecretStore _secrets;
    private readonly HttpClient _http;
    private readonly NetworkGate? _door;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private readonly Func<string> _cloudServer;
    private (string Token, int? Slot, DateTimeOffset FetchedAt)? _prefetched;
    private int? _refusedSlot;
    private static readonly TimeSpan TokenFreshFor = TimeSpan.FromMinutes(6);

    public AssemblyAITranscriber(ISecretStore secrets, HttpMessageHandler? handler = null, IThambiLog? log = null, Func<string>? cloudServer = null, NetworkGate? gate = null)
    {
        _secrets = secrets;
        _cloudServer = cloudServer ?? (() => "");
        _door = gate;
        _http = NetworkGate.Client(gate, NetworkDoor.Purpose.Speech, new NetworkLimits(TimeSpan.FromSeconds(15)), handler: handler);
        _log = log ?? NullLog.Instance;
    }

    /// <summary>A developer's own AssemblyAI key is saved.</summary>
    public bool HasKey => !string.IsNullOrWhiteSpace(_secrets.Read(SecretKind.AssemblyAI));

    /// <summary>Tokens can be had: from Thambi Cloud, or with an own key.</summary>
    public bool CanListen => HasKey || CloudTokenUri() is not null;

    private Uri? CloudTokenUri() =>
        string.IsNullOrWhiteSpace(_secrets.Read(SecretKind.ThambiCloud)) ? null : ThambiCloud.EndpointUri(_cloudServer(), "/v1/speech/token");

    /// <summary>Gets a token now so the next key press can use it. Not while questions are heard on
    /// this PC: it would never be used. Each one counts against a daily allowance, so one that is still
    /// good is not replaced.</summary>
    public async Task PrefetchTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_door is not null && !_door.IsOpen(NetworkDoor.Purpose.Speech)) return;
        double? age;
        lock (_gate) age = _prefetched is { } ready ? (DateTimeOffset.UtcNow - ready.FetchedAt).TotalSeconds : null;
        if (!AheadOfTime.IsSpeechPassDue(age)) return;
        try
        {
            var (token, slot) = await FetchTokenAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate) _prefetched = (token, slot, DateTimeOffset.UtcNow);
        }
        catch (Exception error) { _log.Warn($"AssemblyAI token prefetch failed: {error.GetType().Name}"); }
    }

    internal async Task<(string Token, int? Slot)> FetchTokenAsync(CancellationToken cancellationToken)
    {
        var key = _secrets.Read(SecretKind.AssemblyAI);
        if (!string.IsNullOrWhiteSpace(key))
        {
            // A token carries no voice, and one is often fetched ahead of time, so it does not count
            // as use on the "What leaves this PC" page. The stream does.
            using var request = NetworkGate.NotCounted(new HttpRequestMessage(HttpMethod.Get, TurnTranscriptAssembler.TokenUrl));
            request.Headers.TryAddWithoutValidation("Authorization", key);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"AssemblyAI token request failed ({(int)response.StatusCode})");
            return (ReadToken(body).Token, null);
        }

        if (CloudTokenUri() is not { } uri || _secrets.Read(SecretKind.ThambiCloud) is not { Length: > 0 } accessToken)
            throw new InvalidOperationException("Set up Thambi Cloud to ask out loud.");
        int? refused;
        lock (_gate) { refused = _refusedSlot; _refusedSlot = null; }
        using var cloudRequest = NetworkGate.NotCounted(new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(refused is { } slot ? $"{{\"failed_slot\":{slot}}}" : "{}", Encoding.UTF8, "application/json"),
        });
        cloudRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var cloudResponse = await _http.SendAsync(cloudRequest, cancellationToken).ConfigureAwait(false);
        var cloudBody = await cloudResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!cloudResponse.IsSuccessStatusCode)
            throw new SpeechUnavailableException(ThambiCloud.ServerMessage(cloudBody) ?? $"Couldn't get ready to listen ({(int)cloudResponse.StatusCode}).");
        return ReadToken(cloudBody);
    }

    internal static (string Token, int? Slot) ReadToken(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("token", out var token) || token.GetString() is not { Length: > 0 and < 4096 } value)
            throw new InvalidOperationException("The speech token answer had no token");
        int? slot = root.TryGetProperty("slot", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n) ? n : null;
        return (value, slot);
    }

    /// <summary>AssemblyAI refused the account behind a Thambi Cloud key: the server is told on the next request.</summary>
    private void NoteRefused(int? slot)
    {
        if (slot is null) return;
        lock (_gate)
        {
            _refusedSlot = slot;
            if (_prefetched?.Slot == slot) _prefetched = null;
        }
        _log.Warn($"The speech service turned away a token from key {slot + 1}; asking Thambi Cloud for another key.");
    }

    /// <summary>How long opening the AssemblyAI socket may take before on-device speech takes over.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(6);

    public async Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
    {
        if (_door is null) throw new NetworkRefusedException(NetworkDoor.Refusal.WrongAddress);
        // Heard on this PC, or private mode: not even a token is asked for.
        if (!_door.IsOpen(NetworkDoor.Purpose.Speech)) throw new NetworkRefusedException(NetworkDoor.Refusal.SwitchedOff);
        (string Token, int? Slot)? token = null;
        lock (_gate)
        {
            if (_prefetched is { } cached && DateTimeOffset.UtcNow - cached.FetchedAt < TokenFreshFor) token = (cached.Token, cached.Slot);
            _prefetched = null; // tokens are single-use
        }
        Session? session = null;
        // A stalled connect must not leave the buddy on "Thinking": after ConnectTimeout it fails
        // with TimeoutException, and TranscriberSelector falls back to on-device speech.
        using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            try
            {
                var (pass, slot) = token ?? await FetchTokenAsync(cancellationToken).ConfigureAwait(false);
                connectTimeout.CancelAfter(ConnectTimeout);
                var socket = await _door.OpenWebSocketAsync(NetworkDoor.Purpose.Speech, TurnTranscriptAssembler.WebsocketUri(pass, keyterms), connectTimeout.Token).ConfigureAwait(false);
                session = new Session(socket, _log, () => NoteRefused(slot));
                session.StartReceiving();
                // An account is turned away only after the connection was made: until the service says that it
                // begins, this PC can still hear the question instead.
                if (!await session.HasBegun.WaitAsync(connectTimeout.Token).ConfigureAwait(false))
                    throw new InvalidOperationException("The speech service turned the connection away.");
            }
            catch (Exception error)
            {
                // Nobody waits for it to close.
                if (session is not null) _ = session.DisposeAsync().AsTask();
                // Too slow, also with the pass: to a caller a cancelled task would mean that the student let go.
                if (error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                    throw new TimeoutException("The speech service didn't answer in time.");
                throw;
            }
        }
        _ = PrefetchTokenAsync(CancellationToken.None); // keep one warm for the next press
        return session;
    }

    public void Dispose() => _http.Dispose();

    private sealed class Session(ClientWebSocket socket, IThambiLog log, Action onRefused) : ITranscriptionSession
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
        private readonly TaskCompletionSource<bool> _hasBegun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task? _receiving;
        private volatile string _heard = "";

        public string HeardSoFar => _heard;

        /// <summary>True once the service listens, false when it ended the connection before that.</summary>
        public Task<bool> HasBegun => _hasBegun.Task;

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
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        // 1008 is how AssemblyAI closes a stream it won't serve (no credit, account off, or a rate limit).
                        if (socket.CloseStatus == WebSocketCloseStatus.PolicyViolation && IsRefusedAccount(socket.CloseStatusDescription)) onRefused();
                        break;
                    }
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    var json = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                    message.SetLength(0);
                    if (IsBeginning(json)) _hasBegun.TrySetResult(true);
                    if (!_assembler.Feed(json)) continue;
                    _heard = _assembler.Transcript;
                    if (_assembler.LastMessageEndedTurn) _turnEnded.TrySetResult();
                }
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The socket failed or was closed: whatever was heard so far is still delivered.
            }
            finally
            {
                _hasBegun.TrySetResult(false);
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

    /// <summary>Whether this message says that the service listens from now on.</summary>
    internal static bool IsBeginning(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String && string.Equals(type.GetString(), "Begin", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Words AssemblyAI uses when the account itself is the problem, not a passing limit.</summary>
    internal static bool IsRefusedAccount(string? reason)
    {
        var text = (reason ?? "").ToLowerInvariant();
        if (text.Contains("rate") || text.Contains("concurren") || text.Contains("too many")) return false;
        return new[] { "balance", "funds", "credit", "disabled", "unauthori", "invalid api key" }.Any(text.Contains);
    }
}

/// <summary>A spoken question can't be heard: Thambi Cloud said no (allowance used up, paused), or
/// private mode is on and this PC can't hear by itself yet. The message is for the student.</summary>
public sealed class SpeechUnavailableException(string message) : Exception(message), IUserFacingError
{
    public string UserMessage => Message;
}
