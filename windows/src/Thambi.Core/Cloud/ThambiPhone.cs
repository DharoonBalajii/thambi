using System.Globalization;
using System.Text.Json.Nodes;

namespace Thambi.Core.Cloud;

/// <summary>
/// Connecting the Thambi Phone app (ThambiPhone.swift on the Mac). This PC asks Thambi Cloud for a
/// single-use pairing code (POST /v1/devices/pair-code, 5 minutes) and shows it as a QR code
/// holding "thambi-pair:ABCDE-FGHJK". The phone scans or types it and gets its own access token,
/// so the phone and this PC never sign each other out. The code is useless once used or after 5
/// minutes.
/// </summary>
public static class ThambiPhone
{
    /// <summary>What the phone looks for in the QR code (mobile/lib/features/pairing/pair_screen.dart).</summary>
    public const string QrPrefix = "thambi-pair:";

    /// <summary>Letters and digits that can't be confused (no I, O, 0, 1), as devices.js makes them.</summary>
    private const string CodeCharacters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static Uri? PairCodeUri(string? server) => ThambiCloud.EndpointUri(server, "/v1/devices/pair-code");
    public static Uri? DevicesUri(string? server) => ThambiCloud.EndpointUri(server, "/v1/devices");
    public static Uri? DeviceUri(string? server, int id) => id > 0 ? ThambiCloud.EndpointUri(server, $"/v1/devices/{id}") : null;

    public sealed record PairCode(string Code, DateTimeOffset ExpiresAt)
    {
        public string QrText => QrPrefix + Code;
    }

    /// <summary>"ABCDE-FGHJK" when the text is a well-formed code, otherwise null.</summary>
    public static string? NormalizedCode(string? raw)
    {
        var plain = new string((raw ?? "").ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (plain.Length != 10 || !plain.All(c => CodeCharacters.Contains(c, StringComparison.Ordinal))) return null;
        return plain[..5] + "-" + plain[5..];
    }

    /// <summary>The server's answer to pair-code. An answer that isn't a proper code is refused rather than shown.</summary>
    public static PairCode? ParsePairCode(string? body, DateTimeOffset now)
    {
        try
        {
            if (string.IsNullOrEmpty(body) || JsonNode.Parse(body) is not JsonObject json) return null;
            if (json["code"] is not JsonValue codeValue || !codeValue.TryGetValue<string>(out var raw) || NormalizedCode(raw) is not { } code) return null;
            var seconds = json["expires_in"] is JsonValue v && v.TryGetValue<double>(out var s) ? s : 300;
            // Never trust a lifetime longer than the server's 5 minutes, or a nonsense one.
            var lifetime = Math.Clamp(double.IsFinite(seconds) ? seconds : 300, 30, 300);
            return new PairCode(code, now.AddSeconds(lifetime));
        }
        catch (Exception) { return null; }
    }

    /// <summary>"4:59", "0:07", "0:00".</summary>
    public static string CountdownText(DateTimeOffset expiry, DateTimeOffset now)
    {
        var left = Math.Max(0, (int)Math.Ceiling((expiry - now).TotalSeconds));
        return $"{left / 60}:{left % 60:00}";
    }

    public sealed record Device(int Id, string Name, string Platform, DateTimeOffset? LastSeen, bool HasNotifications);

    /// <summary>GET /v1/devices: phones on this account, oldest first. Rows that don't parse are skipped.</summary>
    public static IReadOnlyList<Device>? ParseDevices(string? body)
    {
        try
        {
            if (string.IsNullOrEmpty(body) || JsonNode.Parse(body) is not JsonObject json || json["devices"] is not JsonArray rows) return null;
            var list = new List<Device>();
            foreach (var row in rows.OfType<JsonObject>())
            {
                if (row["id"] is not JsonValue idValue || !idValue.TryGetValue<int>(out var id) || id <= 0) continue;
                var platform = Text(row["platform"]) ?? "android";
                var name = (Text(row["name"]) ?? "").Trim();
                if (name.Length == 0) name = platform == "ios" ? "iPhone" : "Android phone";
                if (name.Length > 40) name = name[..40];
                DateTimeOffset? lastSeen = DateTimeOffset.TryParse(Text(row["last_seen"]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var seen) ? seen : null;
                var notifications = row["notifications"] is JsonValue n && ((n.TryGetValue<int>(out var i) && i != 0) || (n.TryGetValue<bool>(out var b) && b));
                list.Add(new Device(id, name, platform, lastSeen, notifications));
            }
            return list;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Phones that weren't in <paramref name="before"/>: the one that just scanned the code.</summary>
    public static IReadOnlyList<Device> NewlyConnected(IReadOnlyList<Device> before, IReadOnlyList<Device> after)
    {
        var known = before.Select(d => d.Id).ToHashSet();
        return after.Where(d => !known.Contains(d.Id)).ToList();
    }

    /// <summary>"Active now", "Active 5 min ago", "Active 3 h ago", "Active 2 days ago", "Not seen yet".</summary>
    public static string LastSeenText(DateTimeOffset? date, DateTimeOffset now)
    {
        if (date is not { } seen) return "Not seen yet";
        var minutes = (int)((now - seen).TotalMinutes);
        return minutes switch
        {
            < 2 => "Active now",
            < 60 => $"Active {minutes} min ago",
            < 48 * 60 => $"Active {minutes / 60} h ago",
            _ => $"Active {minutes / (24 * 60)} days ago",
        };
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
