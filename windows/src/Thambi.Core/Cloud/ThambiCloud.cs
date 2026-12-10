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
/// The student signs in with a Thambi account (Clerk, in their browser) and the server hands this
/// PC an access token; a pasted access token still works. The server's owner chooses which model
/// answers (`thambi-admin model`): the app always sends the same placeholder, and the server names
/// the model that answered in <see cref="AnsweredModelHeader"/>.
/// </summary>
public static partial class ThambiCloud
{
    public const string HaikuModelId = "anthropic/claude-haiku-5.5";
    public const string DeepSeekModelId = "deepseek/deepseek-v4-flash-0731";
    /// <summary>The response header the server uses to say which model answered.</summary>
    public const string AnsweredModelHeader = "x-thambi-model";

    /// <summary>The server address built into the app. When set, it is the only one used.</summary>
    public const string BuiltInServer = "https://api.dhelix.site";

    /// <summary>The address in use: the built-in one, or (in a build without one) the saved one.</summary>
    public static string ServerInUse(string? saved) => BuiltInServer.Length > 0 ? BuiltInServer : (saved ?? "").Trim();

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
    /// <summary>Trades an account sign-in for an access token.</summary>
    public static Uri? AccountTokenUri(string? server) => EndpointUri(server, "/v1/account/token");
    /// <summary>Today's limits for the access token (no AI call, nothing counted).</summary>
    public static Uri? MeUri(string? server) => EndpointUri(server, "/v1/me");

    /// <summary>The server's sign-in page for this PC: it hands the sign-in back to
    /// http://127.0.0.1:<paramref name="port"/>/thambi-callback with <paramref name="state"/>.</summary>
    public static Uri? SigninPageUri(string? server, int port, string state)
    {
        if (port is < 1024 or > 65535 || !IsSigninState(state)) return null;
        return EndpointUri(server, $"/account/windows?port={port}&state={state}");
    }

    /// <summary>The random value that ties a browser sign-in to this PC: 32 to 64 URL-safe characters.</summary>
    public static bool IsSigninState(string? state) =>
        state is { Length: >= 32 and <= 64 } && state.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');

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

    /// <summary>The model field sent to the server. Only the server's owner chooses which model
    /// answers; the server ignores this field.</summary>
    public static string ServerModel(string requestedModel) => HaikuModelId;

    /// <summary>What the server said to a sign-in (POST /v1/account/token).</summary>
    public abstract record AccountReply
    {
        /// <summary>Connected: the access token goes to Credential Manager, the username is shown.</summary>
        public sealed record Connected(string Name, string Token, bool IsNewAccount) : AccountReply;
        /// <summary>First time for this account: it needs an invite code (and a username) once.</summary>
        public sealed record NeedsInvite : AccountReply;
        /// <summary>The account sign-in has ended; sign in again.</summary>
        public sealed record SignInAgain : AccountReply;
        /// <summary>Anything else, in words for the student.</summary>
        public sealed record Problem(string Message) : AccountReply;
    }

    public static AccountReply ParseAccountReply(int status, string? body)
    {
        JsonNode? json = null;
        try { json = string.IsNullOrEmpty(body) ? null : JsonNode.Parse(body); } catch (Exception) { }
        if (status == 200)
        {
            var name = Text(json?["name"]);
            var token = Text(json?["token"]);
            if (!IsPlausibleUsername(name) || !IsPlausibleToken(token)) return new AccountReply.Problem("The server sent an answer Thambi can't read.");
            var isNew = json?["new_account"] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
            return new AccountReply.Connected(name!, token!, isNew);
        }
        var type = Text(json?["error"]?["type"]);
        if (status == 403 && type == "invite_required") return new AccountReply.NeedsInvite();
        if (status == 401) return new AccountReply.SignInAgain();
        if (Text(json?["error"]?["message"]) is { Length: > 0 } message) return new AccountReply.Problem(message.Length > 160 ? message[..160] : message);
        return new AccountReply.Problem($"The server said no ({status}).");
    }

    /// <summary>A student's daily limits, from GET /v1/me.</summary>
    public sealed record DailyLimits(int QuestionsPerDay, int PicturesPerDay, int QuestionsLeft, int PicturesLeft);

    public static DailyLimits? ParseDailyLimits(string? body)
    {
        try
        {
            if (string.IsNullOrEmpty(body) || JsonNode.Parse(body) is not JsonObject json) return null;
            int? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) && n is >= 0 and <= 100_000 ? n : null;
            if (Number(json["limits"]?["questions_per_day"]) is not { } questions || Number(json["limits"]?["uploads_per_day"]) is not { } pictures
                || Number(json["left"]?["questions"]) is not { } questionsLeft || Number(json["left"]?["uploads"]) is not { } picturesLeft) return null;
            return new DailyLimits(questions, pictures, questionsLeft, picturesLeft);
        }
        catch (Exception) { return null; }
    }

    /// <summary>"50 questions and 25 pictures a day. 47 questions and 22 pictures left today."</summary>
    public static string DailyLimitsText(DailyLimits limits)
    {
        static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        return $"{Count(limits.QuestionsPerDay, "question", "questions")} and {Count(limits.PicturesPerDay, "picture", "pictures")} a day. "
            + $"{Count(limits.QuestionsLeft, "question", "questions")} and {Count(limits.PicturesLeft, "picture", "pictures")} left today.";
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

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
