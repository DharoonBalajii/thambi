using System.Net.Http.Headers;
using System.Text;
using QRCoder;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Services.Net;

namespace Thambi.Services.Cloud;

/// <summary>
/// Connect phone on this PC (ConnectPhoneWindow.swift on the Mac): asks Thambi Cloud for a
/// single-use pairing code, lists the phones on this account and removes one. Every call carries
/// this PC's access token from Credential Manager; the token itself is never logged or shown.
/// The rules (addresses, reading answers, wording) are in <see cref="ThambiPhone"/>.
/// </summary>
public static class PhoneDevices
{
    /// <summary>Either the answer, or a sentence for the student.</summary>
    public sealed record Result<T>(T? Value, string? Problem)
    {
        public bool Ok => Problem is null;
    }

    /// <summary>A new pairing code to show as a QR code.</summary>
    public static async Task<Result<ThambiPhone.PairCode>> MakePairCodeAsync(string server, ISecretStore secrets, HttpMessageHandler? handler = null, NetworkGate? gate = null, CancellationToken cancellationToken = default)
    {
        if (ThambiPhone.PairCodeUri(server) is not { } uri) return new(null, "That server address can't be used.");
        var (text, problem) = await SendAsync(HttpMethod.Post, uri, secrets, handler, gate, cancellationToken).ConfigureAwait(false);
        if (problem is not null) return new(null, problem);
        return ThambiPhone.ParsePairCode(text, DateTimeOffset.UtcNow) is { } code
            ? new(code, null)
            : new(null, "Thambi Cloud sent a code that doesn't look right. Try again.");
    }

    /// <summary>The phones on this account, oldest first.</summary>
    public static async Task<Result<IReadOnlyList<ThambiPhone.Device>>> ListAsync(string server, ISecretStore secrets, HttpMessageHandler? handler = null, NetworkGate? gate = null, CancellationToken cancellationToken = default)
    {
        if (ThambiPhone.DevicesUri(server) is not { } uri) return new(null, "That server address can't be used.");
        var (text, problem) = await SendAsync(HttpMethod.Get, uri, secrets, handler, gate, cancellationToken).ConfigureAwait(false);
        if (problem is not null) return new(null, problem);
        return ThambiPhone.ParseDevices(text) is { } list ? new(list, null) : new(null, "Thambi Cloud sent a list it couldn't read.");
    }

    /// <summary>Signs a phone out of this account.</summary>
    public static async Task<string?> RemoveAsync(string server, int deviceId, ISecretStore secrets, HttpMessageHandler? handler = null, NetworkGate? gate = null, CancellationToken cancellationToken = default)
    {
        if (ThambiPhone.DeviceUri(server, deviceId) is not { } uri) return "That phone can't be removed.";
        var (_, problem) = await SendAsync(HttpMethod.Delete, uri, secrets, handler, gate, cancellationToken).ConfigureAwait(false);
        return problem;
    }

    /// <summary>The QR code as a PNG: black on white with a quiet zone, 8 pixels a module, so the
    /// window can scale it without smoothing and every phone camera reads it in light or dark mode.</summary>
    public static byte[] QrPng(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(8);
    }

    private static async Task<(string? Text, string? Problem)> SendAsync(HttpMethod method, Uri uri, ISecretStore secrets, HttpMessageHandler? handler, NetworkGate? gate, CancellationToken cancellationToken)
    {
        var token = secrets.Read(SecretKind.ThambiCloud);
        if (!ThambiCloud.IsPlausibleToken(token)) return (null, "Sign in to your Thambi account first.");
        using var http = NetworkGate.Client(gate, NetworkDoor.Purpose.Phone, NetworkLimits.Cloud(TimeSpan.FromSeconds(20)), NetworkDoor.Use.Pairing, handler);
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (method == HttpMethod.Post) request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is >= 200 and < 300) return (text, null);
            if (status == 401) return (null, "Your sign-in has ended. Sign in again in Settings.");
            return (null, ThambiCloud.ServerMessage(text) ?? $"Thambi Cloud couldn't do that just now ({status}). Try again.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return (null, "The server took too long to answer."); }
        catch (HttpRequestException) { return (null, "Can't reach Thambi Cloud. Check your internet."); }
    }
}
