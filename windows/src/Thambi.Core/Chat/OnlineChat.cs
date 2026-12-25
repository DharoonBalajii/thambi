using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Thambi.Core.Chat;

/// <summary>
/// The rules of online friends chat (OnlineChat.swift on the Mac), with no networking or UI, so
/// they can be unit-tested and so a PC and a Mac understand each other exactly.
///
/// End-to-end encryption: each PC has its own Curve25519 key pair; the private half never leaves
/// Credential Manager. A message is sealed for one friend with a fresh key for that message plus
/// both friends' keys (X25519, HKDF-SHA256, ChaCha20-Poly1305), so the Thambi server, which only
/// passes the sealed box on, cannot read it, and the friend knows it came from you. Only text is
/// allowed: anything else that arrives is dropped, never shown or saved.
/// </summary>
public static class OnlineChat
{
    public const int MaximumTextLength = 2000;
    public const byte ProtocolVersion = 1;
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private static readonly byte[] Info = Encoding.UTF8.GetBytes("thambi-chat-v1");
    // A Tamil or Hindi letter takes three bytes, as on the Mac. As a \u code it takes six, and a long message would not fit in a box.
    private static readonly JsonSerializerOptions ReadableJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---- Friend codes and words ----

    /// <summary>"k7qm 2xpa", "K7QM2XPA" and "k7qm-2xpa" all become "K7QM-2XPA". Null when it cannot be a code.</summary>
    public static string? NormalizedCode(string? raw)
    {
        var plain = new string((raw ?? "").ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (plain.Length != 8 || plain.Any(c => !CodeAlphabet.Contains(c))) return null;
        return plain[..4] + "-" + plain[4..];
    }

    /// <summary>The trimmed text, cut to the limit; null when empty.</summary>
    public static string? CleanedText(string? raw)
    {
        var trimmed = (raw ?? "").Trim();
        if (trimmed.Length == 0) return null;
        return TextElements(trimmed) <= MaximumTextLength ? trimmed : FirstTextElements(trimmed, MaximumTextLength);
    }

    /// <summary>Characters as a person counts them (Swift's String.count): "நா" and an emoji are one each.</summary>
    public static int TextElements(string text) => new StringInfo(text).LengthInTextElements;

    private static string FirstTextElements(string text, int count) => new StringInfo(text).SubstringByTextElements(0, count);

    /// <summary>A steady colour index for a friend's avatar, from their code.</summary>
    public static int AvatarIndex(string code, int colours) => (int)(BinaryPrimitives.ReadUInt32BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(code))) % (uint)colours);

    // ---- Keys ----

    public static string KeyString(byte[] publicKey) => Convert.ToBase64String(publicKey);

    /// <summary>A 32-byte key from base64, or null.</summary>
    public static byte[]? KeyBytes(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 60) return null;
        try
        {
            var bytes = Convert.FromBase64String(text);
            return bytes.Length == X25519.KeySize ? bytes : null;
        }
        catch (FormatException) { return null; }
    }

    /// <summary>Twelve digits both friends see the same, made from both public keys. If they match
    /// when read out in person or on a call, nobody (the server included) is in the middle.</summary>
    public static string SafetyCode(string keyA, string keyB)
    {
        var ordered = string.CompareOrdinal(keyA, keyB) <= 0 ? keyA + "|" + keyB : keyB + "|" + keyA;
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("thambi-safety-v1|" + ordered));
        var number = BinaryPrimitives.ReadUInt64BigEndian(digest) % 1_000_000_000_000UL;
        var digits = number.ToString("D12", CultureInfo.InvariantCulture);
        return $"{digits[..4]} {digits[4..8]} {digits[8..]}";
    }

    // ---- Sealing ----

    public sealed record Payload(int V, string Type, string Id, string Text, double At);

    public sealed class ChatException(string reason) : Exception(reason)
    {
        public string Reason { get; } = reason;
    }

    private static byte[] MessageKey(byte[] ikm, byte[] salt) => HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt, Info);

    /// <summary>Seals one text message for one friend. The box is base64 text, ready to send.</summary>
    public static string Seal(string text, string id, DateTimeOffset at, byte[] myPrivateKey, string myCode, byte[] friendPublicKey, string friendCode, byte[]? oneTimeKeyForTests = null, byte[]? nonceForTests = null)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0) throw new ChatException("empty");
        if (TextElements(trimmed) > MaximumTextLength) throw new ChatException("tooLong");
        var json = new JsonObject { ["v"] = 1, ["type"] = "text", ["id"] = id, ["text"] = trimmed, ["at"] = at.ToUnixTimeMilliseconds() / 1000.0 };
        var plain = Encoding.UTF8.GetBytes(json.ToJsonString(ReadableJson));
        // Pad to a multiple of 128 bytes so the box's size says little about the message's length.
        var padded = new byte[plain.Length + (128 - plain.Length % 128) % 128];
        plain.CopyTo(padded, 0);
        padded.AsSpan(plain.Length).Fill(0x20);

        var oneTime = oneTimeKeyForTests ?? X25519.NewPrivateKey();
        var oneTimePublic = X25519.PublicKey(oneTime);
        var myPublic = X25519.PublicKey(myPrivateKey);
        var ikm = Concat(X25519.SharedSecret(oneTime, friendPublicKey), X25519.SharedSecret(myPrivateKey, friendPublicKey));
        var salt = Concat(oneTimePublic, myPublic, friendPublicKey);
        var key = MessageKey(ikm, salt);
        var sealedBox = ChaChaPoly.Seal(key, padded, Encoding.UTF8.GetBytes($"{myCode}>{friendCode}"), nonceForTests);
        CryptographicOperations.ZeroMemory(ikm);
        CryptographicOperations.ZeroMemory(key);
        if (oneTimeKeyForTests is null) CryptographicOperations.ZeroMemory(oneTime);
        return Convert.ToBase64String(Concat([ProtocolVersion], oneTimePublic, sealedBox));
    }

    /// <summary>Opens a box from a friend. Throws unless it was sealed by that friend, for this PC,
    /// and holds nothing but text of an allowed length.</summary>
    public static Payload Open(string box, byte[] myPrivateKey, string myCode, byte[] friendPublicKey, string friendCode)
    {
        byte[] data;
        try { data = box.Length <= 12_000 ? Convert.FromBase64String(box) : throw new ChatException("unreadable"); }
        catch (FormatException) { throw new ChatException("unreadable"); }
        if (data.Length < 1 + 32 + 12 + 16 || data[0] != ProtocolVersion) throw new ChatException("unreadable");
        byte[] plain;
        try
        {
            var oneTime = data.AsSpan(1, 32).ToArray();
            var myPublic = X25519.PublicKey(myPrivateKey);
            var ikm = Concat(X25519.SharedSecret(myPrivateKey, oneTime), X25519.SharedSecret(myPrivateKey, friendPublicKey));
            var salt = Concat(oneTime, friendPublicKey, myPublic);
            var key = MessageKey(ikm, salt);
            plain = ChaChaPoly.Open(key, data.AsSpan(33), Encoding.UTF8.GetBytes($"{friendCode}>{myCode}"));
            CryptographicOperations.ZeroMemory(ikm);
            CryptographicOperations.ZeroMemory(key);
        }
        catch (CryptographicException) { throw new ChatException("unreadable"); }
        try
        {
            var json = JsonNode.Parse(plain)!.AsObject();
            var v = json["v"]!.GetValue<int>();
            var type = json["type"]!.GetValue<string>();
            if (v != 1 || type != "text") throw new ChatException("notText");
            var id = json["id"]!.GetValue<string>();
            var text = json["text"]!.GetValue<string>().Trim();
            var at = json["at"]!.GetValue<double>();
            if (text.Length == 0 || TextElements(text) > MaximumTextLength || id.Length > 64) throw new ChatException("notText");
            return new Payload(1, "text", id, text, at);
        }
        catch (ChatException) { throw; }
        catch (Exception) { throw new ChatException("notText"); }
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts) { part.CopyTo(result, offset); offset += part.Length; }
        return result;
    }

    /// <summary>The time a message shows: the one the friend sealed in (the server can't change
    /// it), but never later than the server got it and never more than about a week before.</summary>
    public static DateTimeOffset ShownTime(double sealedAt, DateTimeOffset serverAt)
    {
        if (!double.IsFinite(sealedAt) || sealedAt > 32_503_680_000 || sealedAt < 0) return serverAt;
        var claimed = DateTimeOffset.FromUnixTimeMilliseconds((long)(sealedAt * 1000));
        if (claimed > serverAt.AddSeconds(60) || claimed < serverAt.AddDays(-8)) return serverAt;
        return claimed < serverAt ? claimed : serverAt;
    }

    // ---- What the server sends ----

    public sealed record Me(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("show_online")] bool ShowOnline);

    public sealed record Person(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("name")] string Name,
        /// <summary>"friend", "incoming" (they asked you) or "outgoing" (you asked them).</summary>
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("public_key")] string? PublicKey,
        [property: JsonPropertyName("online")] bool Online,
        [property: JsonPropertyName("last_seen")] string? LastSeen);

    public sealed record FriendList(
        [property: JsonPropertyName("me")] Me Me,
        [property: JsonPropertyName("people")] IReadOnlyList<Person> People);

    public sealed record Incoming(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("box")] string Box,
        [property: JsonPropertyName("sent_at")] string SentAt);

    public sealed record Presence(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("online")] bool Online,
        [property: JsonPropertyName("last_seen")] string? LastSeen);

    public sealed record SendResult(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("sent_at")] string SentAt,
        [property: JsonPropertyName("delivered")] bool Delivered);

    public abstract record Event
    {
        public sealed record Hello(FriendList List) : Event;
        public sealed record FriendsChanged : Event;
        public sealed record PresenceChanged(Presence Presence) : Event;
        public sealed record Message(Incoming Incoming) : Event;
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = false };

    public static T? Decode<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>One event from its name and JSON data; null for anything else (an image, say).</summary>
    public static Event? ReadEvent(string name, string data) => name switch
    {
        "hello" => Decode<FriendList>(data) is { Me: not null, People: not null } list ? new Event.Hello(list) : null,
        "friends" => new Event.FriendsChanged(),
        "presence" => Decode<Presence>(data) is { Code: not null } presence ? new Event.PresenceChanged(presence) : null,
        "message" => Decode<Incoming>(data) is { Id: not null, From: not null, Box: not null, SentAt: not null } incoming ? new Event.Message(incoming) : null,
        _ => null,
    };

    /// <summary>Reads the live stream line by line. Each event is "event: name" then one "data: {...}"
    /// line, so it does not rely on blank lines.</summary>
    public sealed class EventReader
    {
        private string? _name;

        public Event? Read(string raw)
        {
            var line = raw.EndsWith('\r') ? raw[..^1] : raw;
            if (line.Length == 0 || line.StartsWith(':')) return null;
            if (line.StartsWith("event:", StringComparison.Ordinal)) { _name = line[6..].Trim(); return null; }
            if (!line.StartsWith("data:", StringComparison.Ordinal) || _name is null) return null;
            var name = _name;
            _name = null;
            return ReadEvent(name, line[5..].Trim());
        }
    }

    /// <summary>One answer to a poll: the same events the live stream sends, as a list. Null when it is not an answer.</summary>
    public static IReadOnlyList<Event>? PollEvents(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["events"] is not JsonArray list) return null;
            var events = new List<Event>();
            foreach (var item in list)
            {
                if (item is not JsonObject entry) continue;
                if (entry["event"]?.GetValueKind() != JsonValueKind.String || entry["data"] is not { } data) continue;
                if (ReadEvent(entry["event"]!.GetValue<string>(), data.ToJsonString()) is { } e) events.Add(e);
            }
            return events;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public static DateTimeOffset? ServerDate(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;

    /// <summary>"Online", "Seen 5 min ago", "Offline".</summary>
    public static string StatusLine(Person person, DateTimeOffset now)
    {
        if (person.Online) return "Online";
        if (ServerDate(person.LastSeen) is not { } seen) return "Offline";
        var ago = now - seen;
        if (ago.TotalMinutes < 1) return "Seen just now";
        if (ago.TotalHours < 1) return $"Seen {(int)ago.TotalMinutes} min ago";
        if (ago.TotalDays < 1) return $"Seen {(int)ago.TotalHours} h ago";
        return $"Seen {(int)ago.TotalDays} d ago";
    }
}
