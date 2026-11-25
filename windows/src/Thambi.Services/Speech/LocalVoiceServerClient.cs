using System.Net.Http.Json;

namespace Thambi.Services.Speech;

/// <summary>
/// The Mac's local neural voice protocol (SystemSpeechTTSClient): POST /speak {"text": ...} on
/// 127.0.0.1:8789 returns audio; POST /warm loads the model. Every request carries
/// x-thambi-client: 1. The Mac server uses MLX (Apple Silicon only), so on Windows this is used
/// only when a compatible server is running; otherwise the Windows neural voices speak.
/// Loopback only: the address is fixed and never taken from settings.
/// </summary>
public sealed class LocalVoiceServerClient : IDisposable
{
    public static readonly Uri BaseAddress = new("http://127.0.0.1:8789/");
    private readonly HttpClient _http;

    public LocalVoiceServerClient(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new SocketsHttpHandler { UseCookies = false, UseProxy = false, AllowAutoRedirect = false }, disposeHandler: true)
        {
            BaseAddress = BaseAddress,
            Timeout = TimeSpan.FromSeconds(30),
        };
        _http.DefaultRequestHeaders.Add("x-thambi-client", "1");
    }

    /// <summary>Audio bytes (WAV) for one sentence. Throws when the server is not there or fails.</summary>
    public async Task<byte[]> SpeakAsync(string text, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync("speak", new { text }, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts loading the voice while the user is still talking. Failures are ignored.</summary>
    public async Task WarmAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var response = await _http.PostAsync("warm", content: null, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception) { /* no server: the Windows voice is used */ }
    }

    /// <summary>True when a server answers on the loopback port within a second.</summary>
    public async Task<bool> IsAvailableAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            using var response = await _http.PostAsync("warm", content: null, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception) { return false; }
    }

    public void Dispose() => _http.Dispose();
}
