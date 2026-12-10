using System.Text.RegularExpressions;

namespace Thambi.Core.Privacy;

/// <summary>
/// What a crash report may carry (ThambiCrashScrub.swift on the Mac). Reports go to Sentry only
/// when the student leaves "Send crash reports" on. They hold the error's type, where in Thambi's
/// code it happened, the app version and the Windows version: never exception messages (they can
/// carry text from the screen, a question or an answer), breadcrumbs, the user or PC name, or an
/// IP address. Anything path-like or key-like that is left is scrubbed here.
/// </summary>
public static partial class CrashReportRules
{
    /// <summary>A Sentry DSN: https://&lt;public key&gt;@&lt;host&gt;/&lt;project id&gt;. Nothing else is used.</summary>
    public static bool IsPlausibleDsn(string? dsn) => dsn is { Length: <= 300 } && DsnPattern().IsMatch(dsn);

    /// <summary>Removes user names in paths, email addresses, tokens, keys and invite codes, and caps the length.</summary>
    public static string Scrub(string? text, int maxLength = 300)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var scrubbed = WindowsHome().Replace(text, @"$1\Users\~");
        scrubbed = UnixHome().Replace(scrubbed, "/$1/~");
        scrubbed = NetworkShare().Replace(scrubbed, @"\\~\~");
        scrubbed = Email().Replace(scrubbed, "<email>");
        scrubbed = Jwt().Replace(scrubbed, "<token>");
        scrubbed = ThambiToken().Replace(scrubbed, "thb_<token>");
        scrubbed = ApiKey().Replace(scrubbed, "<key>");
        scrubbed = Invite().Replace(scrubbed, "<invite>");
        return scrubbed.Length > maxLength ? scrubbed[..maxLength] : scrubbed;
    }

    [GeneratedRegex(@"^https://[0-9a-f]{16,64}@[A-Za-z0-9.-]+/[0-9]+$")]
    private static partial Regex DsnPattern();
    [GeneratedRegex(@"([A-Za-z]:)?\\Users\\[^\\/:*?""<>|\r\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsHome();
    [GeneratedRegex(@"/(Users|home|Volumes)/[^/]+")]
    private static partial Regex UnixHome();
    [GeneratedRegex(@"\\\\[^\\/]+\\[^\\/]+")]
    private static partial Regex NetworkShare();
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();
    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}(\.[A-Za-z0-9_-]*)?")]
    private static partial Regex Jwt();
    [GeneratedRegex(@"thb_[A-Za-z0-9_-]{8,}")]
    private static partial Regex ThambiToken();
    [GeneratedRegex(@"\b(sk|pk|rk)[-_][A-Za-z0-9_-]{8,}")]
    private static partial Regex ApiKey();
    [GeneratedRegex(@"\bINV-[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Invite();
}
