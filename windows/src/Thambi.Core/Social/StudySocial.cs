using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Thambi.Core.Social;

/// <summary>
/// Studying with friends (StudySocial.swift): who your friends are, what they are studying now,
/// messages, and things to teach with (a note, a drawing or 3D model, a set of flashcards).
/// Plain data; how it travels is the transport's job. A status says the subject and for how
/// long, never what is on screen. A shared drawing travels as its text description and is drawn
/// again by the same renderer; it is never run as code.
/// </summary>
public sealed record StudyProfile(Guid Id, string Name);

public enum StudyActivity { Focusing, Practising, Asking, OnBreak, Online }

public sealed record StudyStatus
{
    public StudyActivity Activity { get; init; } = StudyActivity.Online;
    public string? Subject { get; init; }
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? EndsAt { get; init; }
    public int MinutesToday { get; init; }
    public int StreakDays { get; init; }
    public DateTimeOffset SentAt { get; init; } = DateTimeOffset.Now;

    public bool IsStudying => Activity is StudyActivity.Focusing or StudyActivity.Practising or StudyActivity.Asking;

    /// <summary>"Focusing on DBMS, 12 min left", "Practising Physics for 8 min", "Online".</summary>
    public string Line(DateTimeOffset now)
    {
        var minutes = Math.Max(0, (int)((now - StartedAt).TotalMinutes));
        var about = Subject is null ? "" : $" {Subject}";
        var on = Subject is null ? "" : $" on {Subject}";
        return Activity switch
        {
            StudyActivity.Focusing when EndsAt is { } end && end > now => $"Focusing{on}, {Math.Max(1, (int)Math.Ceiling((end - now).TotalMinutes))} min left",
            StudyActivity.Focusing => $"Focusing{on}",
            StudyActivity.Practising => minutes >= 1 ? $"Practising{about} for {minutes} min" : $"Practising{about}",
            StudyActivity.Asking => $"Studying{about}",
            StudyActivity.OnBreak => "On a break",
            _ => "Online",
        };
    }
}

public sealed record StudyFriend
{
    /// <summary>A status older than this means the friend has gone quiet.</summary>
    public static readonly TimeSpan StatusLifetime = TimeSpan.FromSeconds(150);

    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.Now;
    /// <summary>Agreed when the friendship was made. After that it never travels again: each connection proves it instead.</summary>
    public required string Token { get; init; }
    public DateTimeOffset? LastSeen { get; init; }
    public StudyStatus? Status { get; init; }

    public bool IsOnline(DateTimeOffset now, bool connected) => connected && Status is { } status && now - status.SentAt < StatusLifetime;
}

public sealed record SharedCard(string Front, string Back);

/// <summary>A note, a drawing (by its text description) or flashcards.</summary>
public abstract record StudySharedItem
{
    public sealed record Note(string Title, string Markdown) : StudySharedItem;
    public sealed record Drawing(string Title, string Source) : StudySharedItem;
    public sealed record Cards(string Subject, IReadOnlyList<SharedCard> List) : StudySharedItem;

    public string KindTitle => this switch
    {
        Note => "Note",
        Drawing d => d.Source.Contains("type: model", StringComparison.OrdinalIgnoreCase) || d.Source.Contains("type: scene3d", StringComparison.OrdinalIgnoreCase) ? "3D model" : "Drawing",
        Cards c => $"{c.List.Count} {(c.List.Count == 1 ? "flashcard" : "flashcards")}",
        _ => "",
    };

    public string DisplayTitle => this switch { Note n => n.Title, Drawing d => d.Title, Cards c => c.Subject, _ => "" };
}

public sealed record StudyMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid From { get; init; }
    public required Guid To { get; init; }
    /// <summary>Whole milliseconds, which is what the wire carries, so both PCs hold the same time.</summary>
    public DateTimeOffset SentAt { get; init; } = StudyWire.WireTime(DateTimeOffset.Now);
    public required string Text { get; init; }
    public StudySharedItem? Attachment { get; init; }
    /// <summary>On the sender's copy once the friend's PC confirmed it arrived.</summary>
    public bool IsDelivered { get; init; }
    /// <summary>On the receiver's copy once the conversation was opened.</summary>
    public bool IsRead { get; init; }
}

/// <summary>What travels between two PCs, in the same JSON shape as the Mac's (Swift enum with associated values).</summary>
public abstract record StudyWire
{
    public const int MaximumBytes = 600_000;

    // A Tamil or Hindi letter takes three bytes, as on the Mac. As a \u code it takes six, and a long note would be too large to send.
    private static readonly JsonSerializerOptions ReadableJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>First thing said on a connection: who I am, and the token (a new request) or a proof of it (a friend).</summary>
    public sealed record Hello(StudyProfile Profile, string Token) : StudyWire;
    public sealed record Status(StudyStatus Value) : StudyWire;
    public sealed record Message(StudyMessage Value) : StudyWire;
    public sealed record Delivered(Guid MessageId) : StudyWire;
    /// <summary>"Study this with me": start the same focus session.</summary>
    public sealed record StudyTogether(string? Subject, int Minutes) : StudyWire;
    public sealed record Unfriend : StudyWire;

    public static DateTimeOffset WireTime(DateTimeOffset date) => DateTimeOffset.FromUnixTimeMilliseconds(date.ToUnixTimeMilliseconds());

    public byte[]? Encoded()
    {
        JsonObject body = this switch
        {
            Hello h => new JsonObject { ["hello"] = new JsonObject { ["profile"] = ProfileJson(h.Profile), ["token"] = h.Token } },
            Status s => new JsonObject { ["status"] = new JsonObject { ["_0"] = StatusJson(s.Value) } },
            Message m => new JsonObject { ["message"] = new JsonObject { ["_0"] = MessageJson(m.Value) } },
            Delivered d => new JsonObject { ["delivered"] = new JsonObject { ["messageID"] = Id(d.MessageId) } },
            StudyTogether t => new JsonObject { ["studyTogether"] = new JsonObject { ["subject"] = t.Subject, ["minutes"] = t.Minutes } },
            _ => new JsonObject { ["unfriend"] = new JsonObject() },
        };
        var data = Encoding.UTF8.GetBytes(body.ToJsonString(ReadableJson));
        return data.Length <= MaximumBytes ? data : null;
    }

    /// <summary>Null for anything too large or not understood, so a bad packet is simply dropped.</summary>
    public static StudyWire? Decoded(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaximumBytes) return null;
        try
        {
            if (JsonNode.Parse(data) is not JsonObject root || root.Count != 1) return null;
            var (key, value) = root.First();
            var body = value as JsonObject;
            return key switch
            {
                "hello" when body is not null => new Hello(ProfileFrom(body["profile"]!), body["token"]!.GetValue<string>()),
                "status" when body is not null => new Status(StatusFrom(body["_0"]!)),
                "message" when body is not null => new Message(MessageFrom(body["_0"]!)),
                "delivered" when body is not null => new Delivered(Guid.Parse(body["messageID"]!.GetValue<string>())),
                "studyTogether" when body is not null => new StudyTogether(body["subject"]?.GetValue<string>(), body["minutes"]!.GetValue<int>()),
                "unfriend" => new Unfriend(),
                _ => null,
            };
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or NullReferenceException or ArgumentException)
        {
            return null;
        }
    }

    private static string Id(Guid id) => id.ToString("D").ToUpperInvariant();
    private static long Ms(DateTimeOffset date) => date.ToUnixTimeMilliseconds();
    private static DateTimeOffset FromMs(JsonNode node) => DateTimeOffset.FromUnixTimeMilliseconds(node.GetValue<long>()).ToLocalTime();

    private static JsonObject ProfileJson(StudyProfile p) => new() { ["id"] = Id(p.Id), ["name"] = p.Name };
    private static StudyProfile ProfileFrom(JsonNode node) => new(Guid.Parse(node["id"]!.GetValue<string>()), node["name"]!.GetValue<string>());

    private static readonly string[] ActivityNames = ["focusing", "practising", "asking", "onBreak", "online"];

    private static JsonObject StatusJson(StudyStatus s) => new()
    {
        ["activity"] = ActivityNames[(int)s.Activity],
        ["subject"] = s.Subject,
        ["startedAt"] = Ms(s.StartedAt),
        ["endsAt"] = s.EndsAt is { } end ? Ms(end) : null,
        ["minutesToday"] = s.MinutesToday,
        ["streakDays"] = s.StreakDays,
        ["sentAt"] = Ms(s.SentAt),
    };

    private static StudyStatus StatusFrom(JsonNode node)
    {
        var index = Array.IndexOf(ActivityNames, node["activity"]!.GetValue<string>());
        if (index < 0) throw new FormatException("activity");
        return new StudyStatus
        {
            Activity = (StudyActivity)index,
            Subject = node["subject"]?.GetValue<string>(),
            StartedAt = FromMs(node["startedAt"]!),
            EndsAt = node["endsAt"] is { } end ? FromMs(end) : null,
            MinutesToday = node["minutesToday"]!.GetValue<int>(),
            StreakDays = node["streakDays"]!.GetValue<int>(),
            SentAt = FromMs(node["sentAt"]!),
        };
    }

    private static JsonObject MessageJson(StudyMessage m) => new()
    {
        ["id"] = Id(m.Id),
        ["from"] = Id(m.From),
        ["to"] = Id(m.To),
        ["sentAt"] = Ms(m.SentAt),
        ["text"] = m.Text,
        ["attachment"] = m.Attachment switch
        {
            StudySharedItem.Note n => new JsonObject { ["note"] = new JsonObject { ["title"] = n.Title, ["markdown"] = n.Markdown } },
            StudySharedItem.Drawing d => new JsonObject { ["drawing"] = new JsonObject { ["title"] = d.Title, ["source"] = d.Source } },
            StudySharedItem.Cards c => new JsonObject
            {
                ["cards"] = new JsonObject
                {
                    ["subject"] = c.Subject,
                    ["cards"] = new JsonArray(c.List.Select(card => (JsonNode)new JsonObject { ["front"] = card.Front, ["back"] = card.Back }).ToArray()),
                },
            },
            _ => null,
        },
        ["isDelivered"] = m.IsDelivered,
        ["isRead"] = m.IsRead,
    };

    private static StudyMessage MessageFrom(JsonNode node)
    {
        StudySharedItem? attachment = null;
        if (node["attachment"] is JsonObject item && item.Count == 1)
        {
            var (kind, value) = item.First();
            attachment = kind switch
            {
                "note" => new StudySharedItem.Note(value!["title"]!.GetValue<string>(), value["markdown"]!.GetValue<string>()),
                "drawing" => new StudySharedItem.Drawing(value!["title"]!.GetValue<string>(), value["source"]!.GetValue<string>()),
                "cards" => new StudySharedItem.Cards(value!["subject"]!.GetValue<string>(),
                    value["cards"]!.AsArray().Select(c => new SharedCard(c!["front"]!.GetValue<string>(), c["back"]!.GetValue<string>())).ToArray()),
                _ => throw new FormatException("attachment"),
            };
        }
        return new StudyMessage
        {
            Id = Guid.Parse(node["id"]!.GetValue<string>()),
            From = Guid.Parse(node["from"]!.GetValue<string>()),
            To = Guid.Parse(node["to"]!.GetValue<string>()),
            SentAt = FromMs(node["sentAt"]!),
            Text = node["text"]!.GetValue<string>(),
            Attachment = attachment,
            IsDelivered = node["isDelivered"]?.GetValue<bool>() ?? false,
            IsRead = node["isRead"]?.GetValue<bool>() ?? false,
        };
    }
}

public static class StudySocial
{
    public const int MaximumMessageCharacters = 4_000;
    public const int MaximumNameCharacters = 40;
    public const int MaximumSharedNoteCharacters = 120_000;
    public const int MaximumSharedCards = 200;
    public const int MaximumStoredMessages = 3_000;
    public const string ProofPrefix = "proof:";

    /// <summary>A name as shown to friends: trimmed, one line, not too long.</summary>
    public static string CleanedName(string raw)
    {
        var oneLine = Regex.Replace(raw, @"\s+", " ").Trim();
        oneLine = new string(oneLine.Where(c => !char.IsControl(c)).ToArray());
        return Truncate(oneLine, MaximumNameCharacters);
    }

    public static string CleanedMessageText(string raw) => Truncate(raw.Trim(), MaximumMessageCharacters);

    /// <summary>What arrives from another PC is cut to the same limits before it is kept or shown.</summary>
    public static StudyMessage Sanitized(StudyMessage message) => message with
    {
        Text = CleanedMessageText(message.Text),
        Attachment = message.Attachment switch
        {
            StudySharedItem.Note n => new StudySharedItem.Note(Truncate(CleanedName(n.Title), 80), Truncate(n.Markdown, MaximumSharedNoteCharacters)),
            StudySharedItem.Drawing d => new StudySharedItem.Drawing(Truncate(CleanedName(d.Title), 80), Truncate(d.Source, 20_000)),
            StudySharedItem.Cards c => new StudySharedItem.Cards(CleanedName(c.Subject),
                c.List.Take(MaximumSharedCards).Select(card => new SharedCard(Truncate(card.Front, 600), Truncate(card.Back, 1_500))).ToArray()),
            _ => null,
        },
        IsDelivered = false,
        IsRead = false,
    };

    /// <summary>A random token two friends agree on when the friendship is made (256 bits).</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Proof that this side holds the friendship token, tied to this one encrypted connection, so
    /// the token itself never travels again and a recorded proof is useless on another connection.
    /// </summary>
    public static string TokenProof(string token, ReadOnlySpan<byte> channelBinding, Guid sender) =>
        ProofPrefix + Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), (byte[])[.. channelBinding, .. sender.ToByteArray()]));

    public static bool ProofMatches(string proof, string token, ReadOnlySpan<byte> channelBinding, Guid sender) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(proof), Encoding.UTF8.GetBytes(TokenProof(token, channelBinding, sender)));

    public static IReadOnlyList<StudyMessage> Conversation(Guid friendId, IEnumerable<StudyMessage> messages) =>
        messages.Where(m => m.From == friendId || m.To == friendId).OrderBy(m => m.SentAt).ToArray();

    public static int UnreadCount(Guid friendId, IEnumerable<StudyMessage> messages) => messages.Count(m => m.From == friendId && !m.IsRead);

    /// <summary>Studying now first, then online, then by name.</summary>
    public static IReadOnlyList<StudyFriend> Sorted(IEnumerable<StudyFriend> friends, IReadOnlySet<Guid> connected, DateTimeOffset now)
    {
        int Rank(StudyFriend friend) => !friend.IsOnline(now, connected.Contains(friend.Id)) ? 2 : friend.Status?.IsStudying == true ? 0 : 1;
        return friends.OrderBy(Rank).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static string ModelDrawingSource(string modelId) => $"type: model\nmodel: {modelId}";

    public static readonly IReadOnlyList<(string Id, string Title)> SharedModels =
    [
        ("heart", "Human heart"), ("cell", "Animal cell"), ("engine", "Four-stroke engine"),
        ("dna", "DNA double helix"), ("atom", "Atom"), ("solar-system", "Solar system"),
        ("eye", "Human eye"), ("transformer", "Transformer"), ("volcano", "Volcano"),
    ];

    /// <summary>"just now", "5 min ago", "2 h ago", "3 d ago".</summary>
    public static string AgoLabel(DateTimeOffset date, DateTimeOffset now)
    {
        var seconds = Math.Max(0, (now - date).TotalSeconds);
        return seconds < 60 ? "just now"
            : seconds < 3_600 ? $"{(int)(seconds / 60)} min ago"
            : seconds < 86_400 ? $"{(int)(seconds / 3_600)} h ago"
            : $"{(int)(seconds / 86_400)} d ago";
    }

    /// <summary>Cuts at a whole character, never inside a surrogate pair or an emoji.</summary>
    public static string Truncate(string text, int maximum)
    {
        if (text.Length <= maximum) return text;
        var info = new StringInfo(text);
        var builder = new StringBuilder();
        for (var i = 0; i < info.LengthInTextElements; i++)
        {
            var element = info.SubstringByTextElements(i, 1);
            if (builder.Length + element.Length > maximum) break;
            builder.Append(element);
        }
        return builder.ToString();
    }
}
