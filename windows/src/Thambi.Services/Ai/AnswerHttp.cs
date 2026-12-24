using System.Net;

namespace Thambi.Services.Ai;

/// <summary>Thrown for a non-2xx answer. The message carries the status and the start of the body, never a token.</summary>
public sealed class AnswerModelException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}
