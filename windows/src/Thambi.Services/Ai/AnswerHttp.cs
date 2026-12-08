using System.Net;

namespace Thambi.Services.Ai;

/// <summary>Thrown for a non-2xx answer. The message carries the status and the start of the body, never a token.</summary>
public sealed class AnswerModelException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

public static class AnswerHttp
{
    /// <summary>No cookies, no redirects, TLS sessions reused (the Mac saw handshake failures on cold large uploads).</summary>
    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectTimeout = TimeSpan.FromSeconds(20),
    };
}
