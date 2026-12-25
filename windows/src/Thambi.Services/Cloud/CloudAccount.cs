using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Services.Net;

namespace Thambi.Services.Cloud;

/// <summary>
/// A Thambi account on this PC (ThambiAccount.swift on the Mac). Sign-in happens in the browser
/// (<see cref="LoopbackSignin"/>); the short-lived Clerk session it hands back is traded once at
/// POST /v1/account/token for a Thambi Cloud access token, which goes straight into Credential
/// Manager. The account's email never reaches this PC: the server answers with a username only.
/// </summary>
public static class CloudAccount
{
    /// <summary>How long the browser sign-in may take before Thambi stops waiting.</summary>
    public static readonly TimeSpan SigninWait = TimeSpan.FromMinutes(5);

    /// <summary>Signs in through the browser and saves the access token. <paramref name="invite"/>
    /// and <paramref name="username"/> are needed only the first time for an account.
    /// <paramref name="oldToken"/> is a token from before accounts existed, so its history is kept.</summary>
    public static async Task<ThambiCloud.AccountReply> SignInAsync(
        string server, string? invite, string? username, string? oldToken, ISecretStore secrets, Action<Uri> openBrowser,
        HttpMessageHandler? handler = null, TimeSpan? wait = null, NetworkGate? gate = null, CancellationToken cancellationToken = default)
    {
        if (RequestBody(invite, username, oldToken) is not { } body) return new ThambiCloud.AccountReply.Problem(BodyProblem(invite, username));
        if (ThambiCloud.AccountTokenUri(server) is not { } tokenUri) return new ThambiCloud.AccountReply.Problem("That server address can't be used.");
        // The browser is not behind the door, so it is asked before the page opens.
        if (gate is { HasAgreed: false }) return new ThambiCloud.AccountReply.Problem(NetworkDoor.Sentence(NetworkDoor.Refusal.NotAgreed));

        string? session;
        using (var loopback = LoopbackSignin.Start(server))
        {
            if (ThambiCloud.SigninPageUri(server, loopback.Port, loopback.State) is not { } page) return new ThambiCloud.AccountReply.Problem("That server address can't be used.");
            try { openBrowser(page); }
            catch (Exception) { return new ThambiCloud.AccountReply.Problem("Couldn't open your browser to sign in."); }
            // The browser opens this connection, not the door, so it is noted here.
            gate?.Used(NetworkDoor.Purpose.SignIn);
            session = await loopback.WaitForSessionAsync(wait ?? SigninWait, cancellationToken).ConfigureAwait(false);
        }
        if (session is null) return new ThambiCloud.AccountReply.Problem("Sign-in didn't finish in time. Try again.");

        var reply = await TradeAsync(tokenUri, session, body, handler, gate, cancellationToken).ConfigureAwait(false);
        if (reply is ThambiCloud.AccountReply.Connected connected) secrets.Write(SecretKind.ThambiCloud, connected.Token);
        return reply;
    }

    /// <summary>The JSON sent with the sign-in: an invite and username, an old token, or nothing.
    /// Null when the invite or username can't be right.</summary>
    internal static string? RequestBody(string? invite, string? username, string? oldToken)
    {
        if (!string.IsNullOrWhiteSpace(invite))
        {
            if (ThambiCloud.NormalizedInvite(invite) is not { } code) return null;
            var name = (username ?? "").Trim().ToLowerInvariant();
            if (!ThambiCloud.IsPlausibleUsername(name)) return null;
            return JsonSerializer.Serialize(new { invite = code, name });
        }
        return ThambiCloud.IsPlausibleToken(oldToken) ? JsonSerializer.Serialize(new { token = oldToken }) : "{}";
    }

    private static string BodyProblem(string? invite, string? username) =>
        ThambiCloud.NormalizedInvite(invite) is null
            ? "An invite code looks like INV-ABCD-EFGH-JKLM."
            : "Pick a username of 2 to 30 letters, numbers, dots, dashes or underscores.";

    private static async Task<ThambiCloud.AccountReply> TradeAsync(Uri tokenUri, string session, string body, HttpMessageHandler? handler, NetworkGate? gate, CancellationToken cancellationToken)
    {
        using var http = NetworkGate.Client(gate, NetworkDoor.Purpose.SignIn, NetworkLimits.Cloud(TimeSpan.FromSeconds(20)), handler: handler);
        using var request = new HttpRequestMessage(HttpMethod.Post, tokenUri) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ThambiCloud.ParseAccountReply((int)response.StatusCode, text);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return new ThambiCloud.AccountReply.Problem("The server took too long to answer."); }
        catch (HttpRequestException) { return new ThambiCloud.AccountReply.Problem("Can't reach the server. Check your internet."); }
    }

    /// <summary>Today's limits for the saved access token (no AI call, nothing counted). Null when unknown.</summary>
    public static async Task<ThambiCloud.DailyLimits?> DailyLimitsAsync(string server, ISecretStore secrets, HttpMessageHandler? handler = null, NetworkGate? gate = null, CancellationToken cancellationToken = default)
    {
        if (ThambiCloud.MeUri(server) is not { } uri || secrets.Read(SecretKind.ThambiCloud) is not { } token || !ThambiCloud.IsPlausibleToken(token)) return null;
        // Asked beside the answers it is about, and nothing of the student's is in it.
        using var http = NetworkGate.Client(gate, NetworkDoor.Purpose.Answers, NetworkLimits.Cloud(TimeSpan.FromSeconds(15)), handler: handler);
        using var request = NetworkGate.NotCounted(new HttpRequestMessage(HttpMethod.Get, uri));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode != 200) return null;
            return ThambiCloud.ParseDailyLimits(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested) { return null; }
    }
}
