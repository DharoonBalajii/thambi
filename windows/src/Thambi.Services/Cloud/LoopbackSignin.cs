using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Thambi.Core.Cloud;

namespace Thambi.Services.Cloud;

/// <summary>
/// The PC half of signing in with a Thambi account (there is no Clerk SDK for Windows, so sign-in
/// happens in the student's own browser, as RFC 8252 describes for desktop apps). Thambi listens on
/// 127.0.0.1 at a port the system picks and opens the Thambi server's sign-in page with that port
/// and a random state. Once the student is signed in and presses Continue, the page posts the state
/// and a short-lived Clerk session token to http://127.0.0.1:port/thambi-callback, and nowhere else.
/// Only this PC can reach the listener; the state stops another page from handing over its own
/// sign-in. Nothing here is logged.
/// </summary>
public sealed class LoopbackSignin : IDisposable
{
    private const int MaxHeadBytes = 8 * 1024;
    private const int MaxBodyBytes = 16 * 1024;
    private const string CallbackPath = "/thambi-callback";
    private const int MaxConnections = 8;

    private readonly TcpListener _listener;
    private readonly string _serverOrigin;

    private LoopbackSignin(TcpListener listener, string state, string serverOrigin)
    {
        _listener = listener;
        State = state;
        _serverOrigin = serverOrigin;
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    /// <summary>43 random URL-safe characters (256 bits).</summary>
    public string State { get; }

    /// <summary>Starts listening on 127.0.0.1 only. <paramref name="server"/> is the Thambi server
    /// whose page will post back; a post that says it comes from anywhere else is refused.</summary>
    public static LoopbackSignin Start(string server)
    {
        var origin = ThambiCloud.MessagesUri(server)?.GetLeftPart(UriPartial.Authority) ?? throw new ArgumentException("Not a server address.", nameof(server));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var state = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return new LoopbackSignin(listener, state, origin);
    }

    /// <summary>Waits for the sign-in page to post back. Returns the Clerk session token, or null
    /// when the time runs out. Requests that aren't the sign-in (a favicon, a wrong state) get an
    /// error page and the wait goes on. Connections are served side by side (a few at a time), so
    /// an idle one a browser opens ahead of time can't hold the real one up.</summary>
    public async Task<string?> WaitForSessionAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(timeout);
        var session = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var slots = new SemaphoreSlim(MaxConnections);
        var handlers = new List<Task>();
        try
        {
            while (!session.Task.IsCompleted)
            {
                await slots.WaitAsync(stop.Token).ConfigureAwait(false);
                TcpClient client;
                try { client = await AcceptAsync(session.Task, stop.Token).ConfigureAwait(false) ?? throw new OperationCanceledException(); }
                catch (SocketException)
                {
                    // A browser that hung up before it was let in. The sign-in itself can still come.
                    slots.Release();
                    await Task.Delay(50, stop.Token).ConfigureAwait(false);
                    continue;
                }
                catch { slots.Release(); throw; }
                handlers.RemoveAll(task => task.IsCompleted);
                handlers.Add(Task.Run(async () =>
                {
                    try
                    {
                        using (client)
                            if (await HandleAsync(client, stop.Token).ConfigureAwait(false) is { } found) session.TrySetResult(found);
                    }
                    finally { slots.Release(); }
                }, CancellationToken.None));
            }
        }
        catch (OperationCanceledException) when (session.Task.IsCompleted || !cancellationToken.IsCancellationRequested) { }
        finally
        {
            stop.Cancel();   // the other connections end now
            try { await Task.WhenAll(handlers).ConfigureAwait(false); } catch (Exception) { /* each one already answered or gave up */ }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return session.Task.IsCompleted ? await session.Task.ConfigureAwait(false) : null;
    }

    /// <summary>The next connection, or null once a session has arrived.</summary>
    private async Task<TcpClient?> AcceptAsync(Task sessionArrived, CancellationToken cancellationToken)
    {
        var accept = _listener.AcceptTcpClientAsync(cancellationToken).AsTask();
        if (await Task.WhenAny(accept, sessionArrived).ConfigureAwait(false) == accept) return await accept.ConfigureAwait(false);
        _ = accept.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); }, TaskScheduler.Default);
        return null;
    }

    private async Task<string?> HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using var perRequest = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        perRequest.CancelAfter(TimeSpan.FromSeconds(5));
        var stream = client.GetStream();
        string session;
        try
        {
            var request = await ReadRequestAsync(stream, perRequest.Token).ConfigureAwait(false);
            if (request is null) { await ReplyAsync(stream, 400, "That wasn't a sign-in.", perRequest.Token).ConfigureAwait(false); return null; }
            var (method, path, headers, body) = request.Value;
            if (method != "POST" || path != CallbackPath) { await ReplyAsync(stream, 404, "Nothing here.", perRequest.Token).ConfigureAwait(false); return null; }
            // With the page's no-referrer policy a browser sends "null"; any real origin must be the server's.
            if (headers.TryGetValue("origin", out var origin) && origin != "null" && !string.Equals(origin, _serverOrigin, StringComparison.OrdinalIgnoreCase))
            {
                await ReplyAsync(stream, 403, "That sign-in came from somewhere else.", perRequest.Token).ConfigureAwait(false);
                return null;
            }
            var form = ParseForm(body);
            if (!form.TryGetValue("state", out var state) || !SameState(state, State))
            {
                await ReplyAsync(stream, 403, "That sign-in was for another try. Start again from Thambi.", perRequest.Token).ConfigureAwait(false);
                return null;
            }
            if (!form.TryGetValue("session", out var given) || given.Length is < 20 or > 8192)
            {
                await ReplyAsync(stream, 400, "The sign-in didn't come through. Start again from Thambi.", perRequest.Token).ConfigureAwait(false);
                return null;
            }
            session = given;
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException) { return null; }

        // The sign-in is here; a tab that closed before the thank-you page doesn't undo it.
        try { await ReplyAsync(stream, 200, "Signed in. You can close this tab and go back to Thambi.", perRequest.Token).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException) { }
        return session;
    }

    private static bool SameState(string given, string expected) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(expected));

    private static async Task<(string Method, string Path, Dictionary<string, string> Headers, string Body)?> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxHeadBytes + MaxBodyBytes];
        var filled = 0;
        var headEnd = -1;
        while (headEnd < 0)
        {
            if (filled >= MaxHeadBytes) return null;
            var read = await stream.ReadAsync(buffer.AsMemory(filled, MaxHeadBytes - filled), cancellationToken).ConfigureAwait(false);
            if (read == 0) return null;
            filled += read;
            headEnd = buffer.AsSpan(0, filled).IndexOf("\r\n\r\n"u8);
        }
        var head = Encoding.ASCII.GetString(buffer, 0, headEnd).Split("\r\n");
        var requestLine = head[0].Split(' ');
        if (requestLine.Length != 3 || !requestLine[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in head.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        if (headers.ContainsKey("transfer-encoding")) return null;
        var length = 0;
        if (headers.TryGetValue("content-length", out var lengthText) && (!int.TryParse(lengthText, out length) || length < 0 || length > MaxBodyBytes)) return null;
        var bodyStart = headEnd + 4;
        while (filled - bodyStart < length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(filled, bodyStart + length - filled), cancellationToken).ConfigureAwait(false);
            if (read == 0) return null;
            filled += read;
        }
        var path = requestLine[1].Split('?')[0];
        return (requestLine[0], path, headers, Encoding.ASCII.GetString(buffer, bodyStart, length));
    }

    /// <summary>application/x-www-form-urlencoded, as a browser posts a form.</summary>
    internal static Dictionary<string, string> ParseForm(string body)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            if (equals <= 0) continue;
            fields.TryAdd(WebUtility.UrlDecode(pair[..equals]), WebUtility.UrlDecode(pair[(equals + 1)..]));
        }
        return fields;
    }

    private static async Task ReplyAsync(NetworkStream stream, int status, string message, CancellationToken cancellationToken)
    {
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 403 => "Forbidden", _ => "Not Found" };
        var page = "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Thambi</title>"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            + "<style>:root{color-scheme:light dark}body{font:16px/1.5 system-ui,sans-serif;max-width:32rem;margin:15vh auto;padding:0 1.5rem}</style>"
            + $"</head><body><p>{WebUtility.HtmlEncode(message)}</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(page);
        var headText = $"HTTP/1.1 {status} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\n"
            + "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n"
            + "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headText), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _listener.Stop();
}
