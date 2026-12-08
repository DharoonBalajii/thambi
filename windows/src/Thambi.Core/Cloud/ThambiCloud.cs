using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Thambi.Core.Cloud;

/// <summary>
/// Thambi Cloud (ThambiCloud.swift on the Mac): instead of the student's own OpenRouter key,
/// answers go through the Thambi server (thambi-proxy), which holds the key, checks a personal
/// access token and a daily allowance, and keeps only token counts. It is the only way Thambi
/// answers, as on the Mac. Nothing is sent until the student has entered the access token they
/// were given (or signed up with an invite code).
///
/// The server offers Haiku and DeepSeek V4 Flash. DeepSeek takes the place the stronger model has
/// with your own key, and reads text only: the server answers anything with a screenshot with
/// Haiku and names the model that answered in <see cref="AnsweredModelHeader"/>.
/// </summary>
public static partial class ThambiCloud
{
    public const string HaikuModelId = "anthropic/claude-haiku-5.5";
    public const string DeepSeekModelId = "deepseek/deepseek-v4-flash-0731";
    /// <summary>The response header the server uses to say which model answered.</summary>
    public const string AnsweredModelHeader = "x-thambi-model";

    /// <summary>The server address built into the app. Empty until the server has its own domain
    /// and HTTPS; until then the student enters the address they were given.</summary>
    public const string BuiltInServer = "";

    private const string InviteAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>The messages endpoint for a server address, or null if the address is not
    /// acceptable. Only https, except plain http to this PC itself (an SSH tunnel while testing),
    /// so a token is never sent unencrypted over a network.</summary>
    public static Uri? MessagesUri(string? server)
    {
        var text = (server ?? "").Trim();
        if (text.Length == 0 || text.Length > 200) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        text = text.TrimEnd('/');
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0) return null;
        var host = uri.Host.ToLowerInvariant().Trim('[', ']');
        if (host.Length == 0) return null;
        var isThisPc = host is "localhost" or "127.0.0.1" or "::1";
        var scheme = uri.Scheme.ToLowerInvariant();
        if (!(scheme == "https" || (scheme == "http" && isThisPc))) return null;
        // Accept the bare server, or the full endpoint pasted by mistake.
        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/v1/messages", StringComparison.Ordinal)) path = path[..^"/v1/messages".Length];
        var builder = new UriBuilder(uri) { Path = path + "/v1/messages", Query = "", Fragment = "" };
        return builder.Uri;
    }

    /// <summary>Another endpoint on the same server, such as "/v1/signup" or "/v1/chat/send".</summary>
    public static Uri? EndpointUri(string? server, string pathAndQuery)
    {
        if (MessagesUri(server) is not { } messages) return null;
        var root = messages.GetLeftPart(UriPartial.Path);
        root = root[..^"/v1/messages".Length];
        return Uri.TryCreate(root + pathAndQuery, UriKind.Absolute, out var uri) ? uri : null;
    }

    public static Uri? SignupUri(string? server) => EndpointUri(server, "/v1/signup");

    /// <summary>"inv abcd efgh jklm" and "INV-ABCD-EFGH-JKLM" both become the latter. Null when it can't be one.</summary>
    public static string? NormalizedInvite(string? raw)
    {
        var plain = new string((raw ?? "").ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (plain.StartsWith("INV", StringComparison.Ordinal)) plain = plain[3..];
        if (plain.Length != 12 || plain.Any(c => !InviteAlphabet.Contains(c))) return null;
        return $"INV-{plain[..4]}-{plain[4..8]}-{plain[8..]}";
    }

    [GeneratedRegex("^[a-z0-9._-]{2,30}$")]
    private static partial Regex UsernamePattern();

    public static bool IsPlausibleUsername(string? name) => name is not null && UsernamePattern().IsMatch(name);

    /// <summary>Why an address is refused, in words for the settings row; null when it is fine.</summary>
    public static string? AddressProblem(string? server)
    {
        var text = (server ?? "").Trim();
        if (text.Length == 0) return "Enter the server's address.";
        if (MessagesUri(text) is not null) return null;
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return "Use https. Plain http is allowed only for this PC (localhost).";
        return "That isn't a server address.";
    }

    /// <summary>Access tokens made by `thambi-admin add` look like "thb_" and 43 URL-safe characters.</summary>
    public static bool IsPlausibleToken(string? token)
    {
        if (token is null || !token.StartsWith("thb_", StringComparison.Ordinal) || token.Length < 30 || token.Length > 100) return false;
        return token[4..].All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');
    }

    /// <summary>The model to ask the server for: the stronger model's place goes to DeepSeek, everything else to Haiku.</summary>
    public static string ServerModel(string requestedModel) =>
        requestedModel == DeepSeekModelId || requestedModel.Contains("sonnet", StringComparison.OrdinalIgnoreCase) ? DeepSeekModelId : HaikuModelId;

    /// <summary>What to tell the student when an answer failed. The server's own limit messages
    /// are fixed sentences, so they are shown as they are (capped). Nothing here comes from the AI.</summary>
    public static string ErrorText(int status, string detail)
    {
        if (status == 401) return "Thambi Cloud isn't set up, or didn't accept your access token. Check it in Settings.";
        if (status is 429 or 503 or 413 && ServerMessage(detail) is { } message) return message;
        if (status == 429) return "Thambi Cloud is limiting questions right now. Try again in a minute.";
        return "Couldn't reach the Thambi server. Check your internet and try again.";
    }

    /// <summary>The "error.message" of a server answer quoted in <paramref name="detail"/>, capped.</summary>
    public static string? ServerMessage(string? detail)
    {
        var start = detail?.IndexOf('{') ?? -1;
        if (start < 0) return null;
        try
        {
            var message = JsonNode.Parse(detail![start..])?["error"]?["message"]?.GetValue<string>();
            return string.IsNullOrEmpty(message) ? null : (message.Length > 160 ? message[..160] : message);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Cloudflare quick tunnels hold a stream back until it ends, so through them online
    /// friends polls instead of keeping a live stream open (answers arrive whole).</summary>
    public static bool UsesPolling(string? server)
    {
        var host = MessagesUri(server)?.Host.ToLowerInvariant();
        return host is not null && (host == "trycloudflare.com" || host.EndsWith(".trycloudflare.com", StringComparison.Ordinal));
    }
}
