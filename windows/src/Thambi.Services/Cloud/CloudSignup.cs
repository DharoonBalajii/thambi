using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Services.Net;

namespace Thambi.Services.Cloud;

/// <summary>
/// Sign-up with an invite code (OnboardingWindow.signUp on the Mac): the invite and a username go
/// to the Thambi server, which makes the access token; it goes straight into Credential Manager.
/// </summary>
public static class CloudSignup
{
    /// <summary>Returns null when signed up, or a sentence saying what went wrong.</summary>
    public static async Task<string?> SignUpAsync(string server, string invite, string username, ISecretStore secrets, HttpMessageHandler? handler = null, NetworkGate? gate = null, CancellationToken cancellationToken = default)
    {
        if (ThambiCloud.AddressProblem(server) is { } problem) return problem;
        if (ThambiCloud.NormalizedInvite(invite) is not { } code) return "An invite code looks like INV-ABCD-EFGH-JKLM.";
        var name = username.Trim().ToLowerInvariant();
        if (!ThambiCloud.IsPlausibleUsername(name)) return "Pick a username of 2 to 30 letters, numbers, dots, dashes or underscores.";
        using var http = NetworkGate.Client(gate, NetworkDoor.Purpose.SignIn, NetworkLimits.Cloud(TimeSpan.FromSeconds(30)), handler: handler);
        try
        {
            using var response = await http.PostAsJsonAsync(ThambiCloud.SignupUri(server)!, new { invite = code, name }, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return ThambiCloud.ServerMessage(text) ?? ((int)response.StatusCode == 429 ? "Too many tries. Wait a few minutes." : "The server didn't accept that. Check the invite code.");
            var token = JsonNode.Parse(text)?["token"]?.GetValue<string>();
            if (!ThambiCloud.IsPlausibleToken(token)) return "The server's answer didn't include an access token.";
            secrets.Write(SecretKind.ThambiCloud, token!);
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return "The server took too long to answer."; }
        catch (HttpRequestException) { return "Can't reach the server. Check the address and your internet."; }
        catch (Exception) { return "Something went wrong signing up. Try again."; }
    }
}
