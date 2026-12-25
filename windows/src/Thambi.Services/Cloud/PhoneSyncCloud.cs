using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Core.Sync;
using Thambi.Services.Net;

namespace Thambi.Services.Cloud;

/// <summary>
/// One request about what is synced: the five that PhoneSync.cs makes. The two deletions work while sending
/// is switched off, because the student starts them by hand in Connect phone.
/// </summary>
internal sealed record PhoneSyncCall(HttpMethod Method, string Path, NetworkDoor.Purpose Purpose, NetworkDoor.Use Use, string? Body = null)
{
    /// <summary>Whose sign-in this is, so that one student's notes never go to another student's phone.</summary>
    public static readonly PhoneSyncCall Account = new(HttpMethod.Get, "/v1/me", NetworkDoor.Purpose.Phone, NetworkDoor.Use.Sync);

    public static readonly PhoneSyncCall DeleteData = new(HttpMethod.Delete, "/v1/sync", NetworkDoor.Purpose.Phone, NetworkDoor.Use.Pairing);

    public static readonly PhoneSyncCall DeleteAccount =
        new(HttpMethod.Delete, "/v1/account", NetworkDoor.Purpose.SignIn, NetworkDoor.Use.Normal, """{"confirm":"delete my account"}""");

    /// <summary>What changed after this number of the server.</summary>
    public static PhoneSyncCall Fetch(int since) =>
        new(HttpMethod.Get, "/v1/sync?since=" + Math.Max(0, since).ToString(System.Globalization.CultureInfo.InvariantCulture), NetworkDoor.Purpose.Phone, NetworkDoor.Use.Sync);

    /// <param name="items">The text of <see cref="SyncItem.Push"/>.</param>
    public static PhoneSyncCall Push(string items) => new(HttpMethod.Post, "/v1/sync", NetworkDoor.Purpose.Phone, NetworkDoor.Use.Sync, items);
}

/// <summary>Why a run ends before its end, when the student can be told.</summary>
internal sealed class PhoneSyncFailure(PhoneSyncProblem problem) : Exception(problem.ToString())
{
    public PhoneSyncProblem Problem { get; } = problem;
}

/// <summary>
/// How PhoneSync.cs talks to Thambi Cloud, through the network door. The access token is handed in, so
/// that one run stays with the account it began with. It is never logged.
/// </summary>
internal sealed class PhoneSyncCloud(ISecretStore secrets, Func<string> server, NetworkGate? gate, HttpMessageHandler? handler)
{
    /// <summary>A page is at most 2 MB of texts. Quoted as JSON that can grow, but never to this.</summary>
    private const int MostBytes = 16_000_000;

    /// <summary>Null when nobody is signed in on this PC.</summary>
    public string? Token => secrets.Read(SecretKind.ThambiCloud) is { } token && ThambiCloud.IsPlausibleToken(token) ? token : null;

    /// <summary>
    /// Throws <see cref="PhoneSyncFailure"/> when there is no answer, and
    /// <see cref="OperationCanceledException"/> when a switch was turned off meanwhile.
    /// </summary>
    public async Task<(int Status, string Body)> SendAsync(PhoneSyncCall call, string token, CancellationToken cancellationToken)
    {
        if (ThambiCloud.EndpointUri(server(), call.Path) is not { } uri) throw new PhoneSyncFailure(PhoneSyncProblem.Busy);
        using var http = NetworkGate.Client(gate, call.Purpose, NetworkLimits.Cloud(TimeSpan.FromSeconds(60)), call.Use, handler);
        http.MaxResponseContentBufferSize = MostBytes;
        using var request = new HttpRequestMessage(call.Method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (call.Body is { } body) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        // Asking whose sign-in this is carries nothing of the student's.
        if (call == PhoneSyncCall.Account) NetworkGate.NotCounted(request);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return ((int)response.StatusCode, Encoding.UTF8.GetString(bytes));
        }
        // The door is shut: a switch was turned off, and the run ends without a word.
        catch (NetworkRefusedException refused) when (refused.Refusal != NetworkDoor.Refusal.WrongAddress) { throw new OperationCanceledException("The door is shut", refused); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new PhoneSyncFailure(PhoneSyncProblem.Busy); }
        catch (HttpRequestException error) { throw new PhoneSyncFailure(IsOffline(error) ? PhoneSyncProblem.Offline : PhoneSyncProblem.Busy); }
        catch (IOException) { throw new PhoneSyncFailure(PhoneSyncProblem.Offline); }
    }

    /// <summary>The PC has no way to the internet, or lost it. Otherwise it is the server that did not answer.</summary>
    private static bool IsOffline(HttpRequestException error) => error is not NetworkRefusedException && error.HttpRequestError switch
    {
        HttpRequestError.ConnectionError => error.InnerException is not SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.TimedOut },
        HttpRequestError.SecureConnectionError or HttpRequestError.HttpProtocolError or HttpRequestError.InvalidResponse or HttpRequestError.ResponseEnded
            or HttpRequestError.ConfigurationLimitExceeded => false,
        _ => true,
    };
}
