using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Thambi.Core.Planner;
using Thambi.Core.Practice;

namespace Thambi.Core.Sync;

// How everything that goes between the computer and the phone is written: docs/SYNC-FORMAT.md as code
// (SyncFormat.swift on the Mac, sync_format.dart on the phone). All are tested against the files in
// Tests/fixtures/sync.
//
// One type per kind. Encode always gives the same text for the same content, so a hash of it tells
// whether something changed. Decode is null when the text does not fit: what is decoded was written
// by another device, so types, lengths and ranges are checked, fields from a later version are
// ignored, and an item that does not fit is left alone, never shown as an error. Times are whole
// milliseconds since 1970.

/// <summary>In the order they are sent: small and urgent first, long notes last.</summary>
public enum SyncKind { Exam, Plan, Tick, Card, Day, Document, ScanPage, ReadingPlace }

public static class SyncKinds
{
    /// <summary>The name a kind travels under.</summary>
    public static string Name(this SyncKind kind) => kind switch
    {
        SyncKind.Exam => "exam",
        SyncKind.Plan => "plan",
        SyncKind.Tick => "tick",
        SyncKind.Card => "card",
        SyncKind.Day => "day",
        SyncKind.Document => "document",
        SyncKind.ScanPage => "scan_page",
        _ => "reading_pos",
    };

    public static SyncKind? FromName(string name) => name switch
    {
        "exam" => SyncKind.Exam,
        "plan" => SyncKind.Plan,
        "tick" => SyncKind.Tick,
        "card" => SyncKind.Card,
        "day" => SyncKind.Day,
        "document" => SyncKind.Document,
        "scan_page" => SyncKind.ScanPage,
        "reading_pos" => SyncKind.ReadingPlace,
        _ => null,
    };
}

public static class SyncLimits
{
    /// <summary>One body, as UTF-8.</summary>
    public const int BodyBytes = 256 * 1024;

    /// <summary>Plans get less on the server, so likely questions are left out until a plan fits.</summary>
    public const int PlanBytes = 128 * 1024;
    public const int ItemsPerPush = 200;
    public const int BytesPerPush = 1_200_000;
}

/// <summary>Times as text. They are compared as milliseconds, never as text.</summary>
public static class SyncTime
{
    /// <summary>The years 1 to 9999, which every side can hold.</summary>
    public const long Earliest = -62_135_596_800_000, Latest = 253_402_300_799_999;

    private static readonly Regex Pattern = new(
        @"\A([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2}):([0-9]{2})(?:\.([0-9]+))?(?:Z|([+-])([0-9]{2}):([0-9]{2}))\z", RegexOptions.CultureInvariant);

    /// <summary>"2026-12-24T10:04:31.123Z": UTC, exactly three decimals.</summary>
    public static string Text(long milliseconds) => Date(milliseconds).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads what any device writes: no decimals or many (cut to the millisecond), "Z" or an offset
    /// such as "+05:30". Null for anything else, and for days that do not exist.
    /// </summary>
    public static long? Milliseconds(string text)
    {
        if (text.Length > 40 || Pattern.Match(text) is not { Success: true } match) return null;
        int Part(int group) => int.Parse(match.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        int year = Part(1), month = Part(2), day = Part(3), hour = Part(4), minute = Part(5), second = Part(6);
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59) return null;
        var offset = 0;
        if (match.Groups[8].Success)
        {
            int hours = Part(9), minutes = Part(10);
            if (hours > 23 || minutes > 59) return null;
            offset = (hours * 60 + minutes) * (match.Groups[8].Value == "-" ? -1 : 1);
        }
        var decimals = int.Parse((match.Groups[7].Value + "000").AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture);
        var time = new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero).ToUnixTimeMilliseconds() + decimals - offset * 60_000L;
        return time is >= Earliest and <= Latest ? time : null;
    }

    public static long Milliseconds(DateTimeOffset date) => date.ToUnixTimeMilliseconds();

    public static DateTimeOffset Date(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(Math.Clamp(milliseconds, Earliest, Latest));
}

/// <summary>Calendar days as text, "2026-12-24", with no time zone: the day where the student was.</summary>
public static class SyncDate
{
    private static readonly int FirstDay = new DateOnly(1970, 1, 1).DayNumber;

    /// <summary>A day that exists, from 2000 to 2100 like the exam dates on the phone and the server.</summary>
    public static bool IsReal(string text) => Number(text) is not null;

    /// <summary>Days since 1 January 1970, so two days in a row differ by one.</summary>
    public static int? Number(string text) =>
        text.Length == 10 && text.All(c => char.IsAsciiDigit(c) || c == '-') && StudyDay.FromKey(text) is { Year: >= 2000 and <= 2100 } day
            ? day.DayNumber - FirstDay
            : null;
}

public static class SyncId
{
    public static bool IsValid(string id) => id.Length is >= 1 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary>A UUID in lower case, the way ids are written. The same UUID in capitals would be another item.</summary>
    public static bool IsUuid(string id) => Guid.TryParseExact(id, "D", out var uuid) && Text(uuid) == id;

    public static string Text(Guid id) => id.ToString("D");
    public static string New() => Text(Guid.NewGuid());

    public static string ExamOfPlan(string plan) => "plan-" + plan;
    public static string Tick(string plan, string task) => "t-" + SyncText.Hash($"{plan}|{task}");
    public static string Day(string day, string device) => $"d-{day.Replace("-", "", StringComparison.Ordinal)}-{device}";
    public static string Page(string scan, int page) => scan + "-" + page.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>8 letters and digits made once on each device. They name nothing.</summary>
    public static string NewDevice() => RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", 8);

    public static bool IsDevice(string text) => text.Length == 8 && text.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c));
}

public static class SyncText
{
    /// <summary>
    /// Text in quotes, the way JavaScript writes it: only what must be escaped is escaped, so the same
    /// words give the same bytes on every device.
    /// </summary>
    public static string Quoted(string text)
    {
        var result = new StringBuilder(text.Length + 2).Append('"');
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                result.Append(c).Append(text[++i]);
                continue;
            }
            _ = c switch
            {
                '"' => result.Append("\\\""),
                '\\' => result.Append("\\\\"),
                '\b' => result.Append("\\b"),
                '\t' => result.Append("\\t"),
                '\n' => result.Append("\\n"),
                '\f' => result.Append("\\f"),
                '\r' => result.Append("\\r"),
                // Half an emoji cannot be written as UTF-8.
                _ when c < ' ' || char.IsSurrogate(c) => result.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)),
                _ => result.Append(c),
            };
        }
        return result.Append('"').ToString();
    }

    /// <summary>At most six decimals, no exponent and no zeros at the end: "3.7145", "0", "14.808101".</summary>
    public static string Number(double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) >= 1e12) return "0";
        var millionths = (long)Math.Round(Math.Abs(value) * 1_000_000, MidpointRounding.AwayFromZero);
        var text = (millionths / 1_000_000).ToString(CultureInfo.InvariantCulture);
        if (millionths % 1_000_000 is var rest and > 0) text += "." + rest.ToString("000000", CultureInfo.InvariantCulture).TrimEnd('0');
        return value < 0 && millionths > 0 ? "-" + text : text;
    }

    /// <summary>The first 40 hex characters of SHA-256 of the text in UTF-8.</summary>
    public static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..40];

    /// <summary>The first characters of a text, never half of an emoji.</summary>
    public static string Cut(string text, int limit)
    {
        if (text.Length <= limit) return text;
        return limit > 0 && char.IsHighSurrogate(text[limit - 1]) ? text[..(limit - 1)] : text[..limit];
    }

    public static bool IsBlank(string text) => Trimmed(text).Length == 0;

    /// <summary>Without what nobody sees at both ends. The space with no width is one of those signs on the Mac too.</summary>
    public static string Trimmed(string text) => Trimmed(text, c => char.IsWhiteSpace(c) || c == '\u200B');

    internal static string Trimmed(string text, Func<char, bool> isSpace)
    {
        int start = 0, end = text.Length;
        while (start < end && isSpace(text[start])) start++;
        while (end > start && isSpace(text[end - 1])) end--;
        return text[start..end];
    }

    /// <summary>Any JSON value with its names in alphabetical order, for fields this version only passes on.</summary>
    internal static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => Quoted(SyncFields.String(value) ?? ""),
        JsonValueKind.Number => Number(value.GetDouble()),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        JsonValueKind.Object => "{" + string.Join(",", ByName(value).Select(field => $"{Quoted(field.Key)}:{Canonical(field.Value)}")) + "}",
        _ => "null",
    };

    /// <summary>The fields of an object. Of two with the same name the last one counts, as in JavaScript.</summary>
    internal static SortedDictionary<string, JsonElement> ByName(JsonElement value)
    {
        var fields = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in value.EnumerateObject()) fields[field.Name] = field.Value;
        return fields;
    }
}

/// <summary>One JSON object, read strictly: a number is never taken for text, nor <c>true</c> for 1.</summary>
internal sealed class SyncFields
{
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 512 };

    private SyncFields(JsonElement value) => Value = value;

    public JsonElement Value { get; }

    /// <summary>Null when the value is not an object.</summary>
    public static SyncFields? Of(JsonElement value) => value.ValueKind == JsonValueKind.Object ? new SyncFields(value) : null;

    /// <summary>Reads a text that is one JSON object. Null when it is not, or when <paramref name="read"/> says it does not fit.</summary>
    public static T? Read<T>(string text, Func<SyncFields, T?> read) where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(text, Options);
            return Of(document.RootElement) is { } fields ? read(fields) : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            // Not JSON at all, or with half of an emoji in a name.
            return null;
        }
    }

    /// <summary>An item of the only version there is. A later one may mean something else by the same names.</summary>
    public static T? ReadItem<T>(string text, Func<SyncFields, T?> read) where T : class =>
        Read<T>(text, fields => fields.Whole("v", 1, 1) is null ? null : read(fields));

    /// <summary>True when the field is not there, or is <c>null</c>.</summary>
    public bool IsMissing(string name) => !Value.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null;

    /// <summary>Null when it is not text, or has half of an emoji in it, which .NET only notices now.</summary>
    public static string? String(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String) return null;
        try { return value.GetString(); }
        catch (InvalidOperationException) { return null; }
    }

    public string? Text(string name, int least, int most) => Value.TryGetProperty(name, out var value) ? Text(value, least, most) : null;

    public static string? Text(JsonElement value, int least, int most)
    {
        if (String(value) is not { } text || text.Length < least || text.Length > most) return null;
        // Text that has to be there must say something.
        return least > 0 && SyncText.IsBlank(text) ? null : text;
    }

    public double? Number(string name, double least, double most) => Value.TryGetProperty(name, out var value) ? Number(value, least, most) : null;

    private static double? Number(JsonElement value, double least, double most) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && number >= least && number <= most ? number : null;

    public int? Whole(string name, int least, int most) => Value.TryGetProperty(name, out var value) ? Whole(value, least, most) : null;

    public static int? Whole(JsonElement value, int least, int most) =>
        Number(value, least, most) is { } number && Math.Floor(number) == number ? (int)number : null;

    public bool? Flag(string name)
    {
        if (!Value.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.True ? true : value.ValueKind == JsonValueKind.False ? false : null;
    }

    public long? Time(string name) => Text(name, 1, 40) is { } text ? SyncTime.Milliseconds(text) : null;

    public string? Day(string name) => Text(name, 10, 10) is { } day && SyncDate.IsReal(day) ? day : null;

    /// <summary>Every element read, or null when one does not fit or there are too many.</summary>
    public List<T>? Elements<T>(string name, int most, Func<JsonElement, T?> read) where T : class
    {
        if (!Value.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > most) return null;
        var values = new List<T>();
        foreach (var element in list.EnumerateArray())
        {
            if (read(element) is not { } value) return null;
            values.Add(value);
        }
        return values;
    }

    // Fields that may be missing: false when one is there and does not fit.

    /// <summary>The value is null when the text is missing or blank.</summary>
    public bool OptionalText(string name, int most, out string? value)
    {
        value = null;
        if (IsMissing(name)) return true;
        if (Text(name, 0, most) is not { } text) return false;
        value = SyncText.IsBlank(text) ? null : text;
        return true;
    }

    public bool OptionalWhole(string name, int least, int most, out int? value)
    {
        value = Whole(name, least, most);
        return value is not null || IsMissing(name);
    }

    public bool OptionalTime(string name, out long? value)
    {
        value = Time(name);
        return value is not null || IsMissing(name);
    }
}

// ---- cards

/// <summary>One flashcard with its schedule.</summary>
public sealed record SyncCard
{
    public const int FrontLength = 2000, BackLength = 4000, SubjectLength = 80, SourceLength = 160;
    private const int MostCount = 100_000;
    private const double MostStability = 40_000, MostDifficulty = 10;

    public required string Id { get; init; }
    public required string Front { get; init; }
    public required string Back { get; init; }
    public string Subject { get; init; } = "";
    public string? Source { get; init; }
    public CardOrigin Origin { get; init; }
    public long Created { get; init; }
    public CardState State { get; init; }
    public double Stability { get; init; }
    public double Difficulty { get; init; }
    public long Due { get; init; }
    public long? LastReview { get; init; }
    public int Reviews { get; init; }
    public int Lapses { get; init; }

    public string Encode() => $"{{{Words},{Schedule}}}";

    /// <summary>
    /// Two halves, what the card says and where it is in the schedule: when only the second half is new
    /// the card was reviewed, not edited.
    /// </summary>
    public string Hash => SyncText.Hash(Words)[..20] + SyncText.Hash(Schedule)[..20];

    /// <summary>
    /// An empty card, or one that is too long, stays on the device it is on: a shortened card would come
    /// back and overwrite the whole one. The other fields always fit once <see cref="From"/> made them.
    /// </summary>
    public bool Fits => !SyncText.IsBlank(Front) && Front.Length <= FrontLength && !SyncText.IsBlank(Back) && Back.Length <= BackLength;

    private string Words =>
        $"\"v\":1,\"front\":{SyncText.Quoted(Front)},\"back\":{SyncText.Quoted(Back)},\"subject\":{SyncText.Quoted(Subject)}"
        + (Source is null ? "" : $",\"source\":{SyncText.Quoted(Source)}")
        + $",\"origin\":\"{Name(Origin)}\",\"created\":\"{SyncTime.Text(Created)}\"";

    private string Schedule =>
        $"\"state\":\"{Name(State)}\",\"stability\":{SyncText.Number(Stability)},\"difficulty\":{SyncText.Number(Difficulty)},\"due\":\"{SyncTime.Text(Due)}\""
        + (LastReview is { } last ? $",\"last_review\":\"{SyncTime.Text(last)}\"" : "")
        + string.Create(CultureInfo.InvariantCulture, $",\"reviews\":{Reviews},\"lapses\":{Lapses}");

    public static SyncCard? Decode(string id, string body) => !SyncId.IsUuid(id) ? null : SyncFields.ReadItem<SyncCard>(body, fields =>
        fields.Text("front", 1, FrontLength) is { } front && fields.Text("back", 1, BackLength) is { } back && fields.Text("subject", 0, SubjectLength) is { } subject
            && fields.OptionalText("source", SourceLength, out var source)
            && Named<CardOrigin>(fields.Text("origin", 1, 20)) is { } origin && fields.Time("created") is { } created && Named<CardState>(fields.Text("state", 1, 20)) is { } state
            && fields.Number("stability", 0, MostStability) is { } stability && fields.Number("difficulty", 0, MostDifficulty) is { } difficulty
            && fields.Time("due") is { } due && fields.OptionalTime("last_review", out var lastReview)
            && fields.Whole("reviews", 0, MostCount) is { } reviews && fields.Whole("lapses", 0, MostCount) is { } lapses
            ? new SyncCard
            {
                Id = id, Front = front, Back = back, Subject = subject, Source = source, Origin = origin, Created = created, State = state,
                Stability = stability, Difficulty = difficulty, Due = due, LastReview = lastReview, Reviews = reviews, Lapses = lapses,
            }
            : null);

    /// <summary>A card of this computer as it is sent.</summary>
    public static SyncCard From(StudyCard card) => new()
    {
        Id = SyncId.Text(card.Id), Front = card.Front, Back = card.Back, Subject = SyncText.Cut(card.Subject, SubjectLength), Source = SourceOf(card),
        Origin = card.Origin, Created = SyncTime.Milliseconds(card.CreatedAt), State = card.State,
        Stability = Math.Clamp(card.Stability, 0, MostStability), Difficulty = Math.Clamp(card.Difficulty, 0, MostDifficulty),
        Due = SyncTime.Milliseconds(card.Due), LastReview = card.LastReview is { } last ? SyncTime.Milliseconds(last) : null,
        Reviews = Math.Clamp(card.ReviewCount, 0, MostCount), Lapses = Math.Clamp(card.LapseCount, 0, MostCount),
    };

    /// <summary>
    /// The card for this computer's own store. What the phone does not know stays as it was: the material
    /// and the page behind "Show page", and a subject or source too long to be sent whole.
    /// </summary>
    public StudyCard? ToStudyCard(StudyCard? existing)
    {
        if (!Guid.TryParseExact(Id, "D", out var id)) return null;
        var card = existing ?? new StudyCard { Front = Front, Back = Back, Subject = Subject, SourceLabel = Source, CreatedAt = SyncTime.Date(Created) };
        var isSameSource = SourceOf(card) == Source;
        return card with
        {
            Id = id, Front = Front, Back = Back,
            Subject = SyncText.Cut(card.Subject, SubjectLength) == Subject ? card.Subject : Subject,
            SourceLabel = isSameSource ? card.SourceLabel : Source, MaterialId = isSameSource ? card.MaterialId : null, Page = isSameSource ? card.Page : null,
            Origin = Origin, CreatedAt = SyncTime.Milliseconds(card.CreatedAt) == Created ? card.CreatedAt : SyncTime.Date(Created),
            State = State, Stability = Stability, Difficulty = Difficulty, Due = SyncTime.Date(Due),
            LastReview = LastReview is { } last ? SyncTime.Date(last) : null, ReviewCount = Reviews, LapseCount = Lapses,
        };
    }

    private static string? SourceOf(StudyCard card) => card.SourceLabel is { } label && !SyncText.IsBlank(label) ? SyncText.Cut(label, SourceLength) : null;

    /// <summary>"material" and "new": the names of the origins and the states are the Mac's in small letters.</summary>
    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static T? Named<T>(string? name) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
            if (Name(value) == name) return value;
        return null;
    }
}

// ---- exam plans and ticks

public sealed record SyncPlanDay(string Day, IReadOnlyList<PlanTask> Tasks);

/// <summary>One exam plan, for the phone to follow. Only a computer writes it.</summary>
public sealed record SyncPlan
{
    public const int UnitsKept = 20, DaysKept = 400, TasksKept = 12, QuestionsKept = 60;
    public const int SubjectLength = 80, UnitLength = 80, QuestionLength = 900, TopicLength = 80;
    public const int YearsKept = 40, YearLength = 20;
    private const int MostAsked = 100_000, MostMarks = 1000;

    public required string Id { get; init; }
    public required string Subject { get; init; }
    public required string ExamDate { get; init; }
    public IReadOnlyList<string> Units { get; init; } = [];
    public IReadOnlyList<SyncPlanDay> Days { get; init; } = [];
    public IReadOnlyList<RepeatedQuestion> Questions { get; init; } = [];

    public string Encode() =>
        $"{{\"v\":1,\"subject\":{SyncText.Quoted(Subject)},\"exam_date\":{SyncText.Quoted(ExamDate)},\"units\":[{string.Join(",", Units.Select(SyncText.Quoted))}]"
        + $",\"days\":[{string.Join(",", Days.Select(day => Encode(day)))}]"
        + (Questions.Count == 0 ? "" : $",\"questions\":[{string.Join(",", Questions.Select(question => Encode(question)))}]") + "}";

    private static string Encode(SyncPlanDay day) =>
        $"{{\"day\":{SyncText.Quoted(day.Day)},\"tasks\":[{string.Join(",", day.Tasks.Select(task => $"{{\"kind\":\"{PlanTask.RawKind(task.Kind)}\"{Optional("unit", task.Unit)}}}"))}]}}";

    private static string Encode(RepeatedQuestion question) =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"text\":{SyncText.Quoted(question.Text)},\"asked\":{question.AskedCount},\"years\":[{string.Join(",", question.Years.Select(SyncText.Quoted))}]")
        + (question.Marks is { } marks ? string.Create(CultureInfo.InvariantCulture, $",\"marks\":{marks}") : "")
        + Optional("unit", question.Unit) + Optional("topic", question.Topic) + "}";

    private static string Optional(string name, string? value) => value is null ? "" : $",\"{name}\":{SyncText.Quoted(value)}";

    public static SyncPlan? Decode(string id, string body) => !SyncId.IsUuid(id) ? null : SyncFields.ReadItem<SyncPlan>(body, fields =>
    {
        if (fields.Text("subject", 1, SubjectLength) is not { } subject || fields.Day("exam_date") is not { } examDate
            || fields.Elements<string>("units", UnitsKept, unit => SyncFields.Text(unit, 1, UnitLength)) is not { } units
            || fields.Elements<SyncPlanDay>("days", DaysKept, DecodeDay) is not { } days) return null;
        List<RepeatedQuestion>? questions = [];
        if (!fields.IsMissing("questions")) questions = fields.Elements<RepeatedQuestion>("questions", QuestionsKept, DecodeQuestion);
        return questions is null ? null : new SyncPlan { Id = id, Subject = subject, ExamDate = examDate, Units = units, Days = days, Questions = questions };
    });

    private static SyncPlanDay? DecodeDay(JsonElement value) =>
        SyncFields.Of(value) is { } fields && fields.Day("day") is { } day && fields.Elements<PlanTask>("tasks", TasksKept, DecodeTask) is { } tasks ? new SyncPlanDay(day, tasks) : null;

    private static PlanTask? DecodeTask(JsonElement value) =>
        SyncFields.Of(value) is { } fields && fields.Text("kind", 1, 20) is { } name && PlanTask.KindFromRaw(name) is { } kind && fields.OptionalText("unit", UnitLength, out var unit)
            ? new PlanTask(kind, unit)
            : null;

    private static RepeatedQuestion? DecodeQuestion(JsonElement value) =>
        SyncFields.Of(value) is { } fields && fields.Text("text", 1, QuestionLength) is { } text && fields.Whole("asked", 0, MostAsked) is { } asked
            && fields.Elements<string>("years", YearsKept, year => SyncFields.Text(year, 1, YearLength)) is { } years && fields.OptionalWhole("marks", 0, MostMarks, out var marks)
            && fields.OptionalText("unit", UnitLength, out var unit) && fields.OptionalText("topic", TopicLength, out var topic)
            ? new RepeatedQuestion { Text = text, AskedCount = asked, Years = years, Marks = marks, Unit = unit, Topic = topic }
            : null;

    /// <summary>
    /// A plan of this computer, cut to what fits: only names are shortened, never the plan itself
    /// refused. Null without a subject or a real exam date.
    /// </summary>
    public static SyncPlan? From(Guid id, string subject, string examDate, IEnumerable<string> units, IEnumerable<SyncPlanDay> days, IEnumerable<RepeatedQuestion> questions)
    {
        if (Shortened(subject, SubjectLength) is not { } name || !SyncDate.IsReal(examDate)) return null;
        var plan = new SyncPlan
        {
            Id = SyncId.Text(id), Subject = name, ExamDate = examDate,
            Units = units.Select(unit => Shortened(unit, UnitLength)).OfType<string>().Take(UnitsKept).ToList(),
            Days = days.Where(day => SyncDate.IsReal(day.Day)).Take(DaysKept)
                .Select(day => new SyncPlanDay(day.Day, day.Tasks.Take(TasksKept).Select(task => new PlanTask(task.Kind, Shortened(task.Unit, UnitLength))).ToList())).ToList(),
            Questions = questions.Select(question => WithShortTexts(question)).OfType<RepeatedQuestion>().Take(QuestionsKept).ToList(),
        };
        // A Tamil or Hindi letter is three bytes, so a long plan can be too large although every part
        // fits. Likely questions go before days do, the last ones first.
        var over = Encoding.UTF8.GetByteCount(plan.Encode()) - SyncLimits.PlanBytes;
        int questionsLeft = plan.Questions.Count, daysLeft = plan.Days.Count;
        while (over > 0 && questionsLeft > 0) over -= Encoding.UTF8.GetByteCount(Encode(plan.Questions[--questionsLeft])) + 1;
        while (over > 0 && daysLeft > 0) over -= Encoding.UTF8.GetByteCount(Encode(plan.Days[--daysLeft])) + 1;
        return plan with { Questions = plan.Questions.Take(questionsLeft).ToList(), Days = plan.Days.Take(daysLeft).ToList() };
    }

    /// <summary>A name as it is sent; null when there is none.</summary>
    internal static string? Shortened(string? name, int limit) => name is null || SyncText.IsBlank(name) ? null : SyncText.Cut(name, limit);

    private static RepeatedQuestion? WithShortTexts(RepeatedQuestion question) => Shortened(question.Text, QuestionLength) is not { } text ? null : new RepeatedQuestion
    {
        Text = text, AskedCount = Math.Clamp(question.AskedCount, 0, MostAsked),
        Years = question.Years.Select(year => Shortened(year, YearLength)).OfType<string>().Take(YearsKept).ToList(),
        Marks = question.Marks is >= 0 and <= MostMarks ? question.Marks : null, Unit = Shortened(question.Unit, UnitLength), Topic = Shortened(question.Topic, TopicLength),
    };
}

/// <summary>One task of a plan ticked, or a tick taken back. The task is written as <see cref="PlanTask.IdOn"/> writes it.</summary>
public sealed record SyncTick(string Plan, string Task, bool Done)
{
    public string Id => SyncId.Tick(Plan, Task);

    public string Encode() => $"{{\"v\":1,\"plan\":{SyncText.Quoted(Plan)},\"task\":{SyncText.Quoted(Task)},\"done\":{(Done ? "true" : "false")}}}";

    public static SyncTick? Decode(string id, string body) => SyncFields.ReadItem<SyncTick>(body, fields =>
        fields.Text("plan", 36, 36) is { } plan && SyncId.IsUuid(plan) && fields.Text("task", 1, 200) is { } task && TaskAsSent(task) == task
            && fields.Flag("done") is { } done && id == SyncId.Tick(plan, task)
            ? new SyncTick(plan, task, done)
            : null);

    /// <summary>
    /// A task's text with its unit's name as it is sent (<see cref="SyncPlan"/> shortens long ones). Null
    /// when it is not a task: no real day, or a kind that does not exist. A unit may have a "|" in it.
    /// </summary>
    public static string? TaskAsSent(string text)
    {
        var parts = text.Split('|', 3);
        if (parts.Length != 3 || !SyncDate.IsReal(parts[0]) || PlanTask.KindFromRaw(parts[1]) is null) return null;
        return $"{parts[0]}|{parts[1]}|{SyncPlan.Shortened(parts[2], SyncPlan.UnitLength)}";
    }
}

// ---- study days

/// <summary>The study days of all devices added up. The streak is in days in a row.</summary>
public readonly record struct SyncDayTotals(int ReviewsToday, int MinutesToday, int Streak, int Longest);

/// <summary>Reviews and focus minutes of one day on one device. A device writes only its own rows.</summary>
public sealed record SyncDay(string Day, string Device, int Reviews, int Minutes)
{
    private const int MostReviews = 100_000, MostMinutes = 1440;

    public string Id => SyncId.Day(Day, Device);

    /// <summary>A row of zeros is not a study day.</summary>
    public bool IsActive => Reviews > 0 || Minutes > 0;

    public string Encode() => string.Create(CultureInfo.InvariantCulture,
        $"{{\"v\":1,\"day\":{SyncText.Quoted(Day)},\"device\":{SyncText.Quoted(Device)},\"reviews\":{Reviews},\"minutes\":{Minutes}}}");

    public static SyncDay? Decode(string id, string body) => SyncFields.ReadItem<SyncDay>(body, fields =>
        fields.Day("day") is { } day && fields.Text("device", 8, 8) is { } device && SyncId.IsDevice(device)
            && fields.Whole("reviews", 0, MostReviews) is { } reviews && fields.Whole("minutes", 0, MostMinutes) is { } minutes && id == SyncId.Day(day, device)
            ? new SyncDay(day, device, reviews, minutes)
            : null);

    /// <summary>This computer's rows, from its counts by day. Older days than the last 400 stay here.</summary>
    public static IReadOnlyList<SyncDay> Own(string device, IReadOnlyDictionary<string, int> reviews, IReadOnlyDictionary<string, int> minutes) =>
        reviews.Keys.Union(minutes.Keys).Where(SyncDate.IsReal).Order(StringComparer.Ordinal).TakeLast(400)
            .Select(day => new SyncDay(day, device, Math.Clamp(reviews.GetValueOrDefault(day), 0, MostReviews), Math.Clamp(minutes.GetValueOrDefault(day), 0, MostMinutes)))
            .Where(row => row.IsActive).ToList();

    /// <summary>
    /// The rows of every device added up. The streak counts back from today, or from yesterday while
    /// today has nothing yet.
    /// </summary>
    public static SyncDayTotals Totals(IReadOnlyCollection<SyncDay> rows, string today)
    {
        var now = rows.Where(row => row.Day == today).ToList();
        var days = rows.Where(row => row.IsActive).Select(row => SyncDate.Number(row.Day)).OfType<int>().ToHashSet();
        int streak = 0, longest = 0;
        if (SyncDate.Number(today) is { } last)
            for (var day = days.Contains(last) ? last : last - 1; days.Contains(day); day--) streak++;
        foreach (var first in days.Where(day => !days.Contains(day - 1)))
        {
            var length = 1;
            while (days.Contains(first + length)) length++;
            longest = Math.Max(longest, length);
        }
        return new SyncDayTotals(now.Sum(row => row.Reviews), now.Sum(row => row.Minutes), streak, longest);
    }
}

// ---- scanned pages

/// <summary>One photographed page on its way from the phone to the library.</summary>
public sealed record SyncScanPage(string Scan, int Page, int Pages, string Title, string? Subject, byte[] Jpeg)
{
    public const int MostPages = 30;

    public string Id => SyncId.Page(Scan, Page);

    public string Encode() =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"v\":1,\"scan\":{SyncText.Quoted(Scan)},\"page\":{Page},\"pages\":{Pages},\"title\":{SyncText.Quoted(Title)}")
        + (Subject is null ? "" : $",\"subject\":{SyncText.Quoted(Subject)}")
        + $",\"type\":\"image/jpeg\",\"data\":\"{Convert.ToBase64String(Jpeg)}\"}}";

    public static SyncScanPage? Decode(string id, string body) => SyncFields.ReadItem<SyncScanPage>(body, fields =>
        fields.Text("scan", 32, 32) is { } scan && scan.All(char.IsAsciiHexDigitLower) && fields.Whole("pages", 1, MostPages) is { } pages && fields.Whole("page", 1, pages) is { } page
            && fields.Text("title", 1, 80) is { } title && fields.OptionalText("subject", 80, out var subject) && fields.Text("type", 1, 20) == "image/jpeg"
            && fields.Text("data", 4, SyncLimits.BodyBytes) is { } data && Picture(data) is { } jpeg && id == SyncId.Page(scan, page)
            ? new SyncScanPage(scan, page, pages, title, subject, jpeg)
            : null);

    /// <summary>The bytes, when they start like every JPEG does.</summary>
    private static byte[]? Picture(string data)
    {
        // .NET would read over spaces in between; the other devices do not.
        if (data.Any(char.IsWhiteSpace)) return null;
        var buffer = new byte[data.Length / 4 * 3 + 3];
        if (!Convert.TryFromBase64String(data, buffer, out var count)) return null;
        var picture = buffer[..count];
        return picture is [0xFF, 0xD8, 0xFF, ..] ? picture : null;
    }
}

// ---- exams

/// <summary>One line of an exam's syllabus, ticked off on the phone.</summary>
public sealed record SyncTopic(string Text, bool Done);

/// <summary>
/// The exam a plan is for. The computer writes only its subject and its date; whatever else the phone or
/// a later version put in (<see cref="Topics"/>, and <see cref="Others"/>: the time, the hall) is passed on as it is.
/// </summary>
public sealed record SyncExam(string Id, string Subject, string Date)
{
    public const int TopicsKept = 60, TopicLength = 120;

    public IReadOnlyList<SyncTopic> Topics { get; init; } = [];

    /// <summary>The other fields by name, each already written as JSON.</summary>
    public IReadOnlyDictionary<string, string> Others { get; init; } = new Dictionary<string, string>();

    /// <summary>The student added something on the phone: a time, a hall, a syllabus.</summary>
    public bool HasMore => Topics.Count > 0 || Others.Count > 0;

    public static SyncExam Of(SyncPlan plan) => new(SyncId.ExamOfPlan(plan.Id), plan.Subject, plan.ExamDate);

    public string Encode()
    {
        var topics = Kept(Topics).Select(topic => $"{{\"text\":{SyncText.Quoted(topic.Text)},\"done\":{(topic.Done ? "true" : "false")}}}").ToList();
        return $"{{\"subject\":{SyncText.Quoted(Subject)},\"date\":{SyncText.Quoted(Date)}"
            + string.Concat(Others.OrderBy(field => field.Key, StringComparer.Ordinal).Select(field => $",{SyncText.Quoted(field.Key)}:{field.Value}"))
            + (topics.Count == 0 ? "" : $",\"topics\":[{string.Join(",", topics)}]") + "}";
    }

    public static SyncExam? Decode(string id, string body) => !SyncId.IsValid(id) ? null : SyncFields.Read<SyncExam>(body, fields =>
    {
        if (fields.Text("subject", 1, 80) is not { } subject || fields.Day("date") is not { } date) return null;
        var values = SyncText.ByName(fields.Value);
        // A topic that does not fit is left out. It never costs the student the whole exam.
        var topics = new List<SyncTopic>();
        if (values.TryGetValue("topics", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var topic in list.EnumerateArray())
                if (SyncFields.Of(topic) is { } line && line.Text("text", 0, int.MaxValue) is { } text) topics.Add(new SyncTopic(text, line.Flag("done") ?? false));
        return new SyncExam(id, subject, date)
        {
            Topics = Kept(topics),
            Others = values.Where(field => field.Key is not ("subject" or "date" or "topics") && field.Value.ValueKind != JsonValueKind.Null)
                .ToDictionary(field => field.Key, field => SyncText.Canonical(field.Value)),
        };
    });

    /// <summary>The first 60 topics with words in them, long ones cut.</summary>
    public static IReadOnlyList<SyncTopic> Kept(IEnumerable<SyncTopic> topics) =>
        topics.Select(topic => topic with { Text = SyncText.Cut(SyncText.Trimmed(topic.Text), TopicLength) }).Where(topic => topic.Text.Length > 0).Take(TopicsKept).ToList();
}

// ---- notes

/// <summary>
/// A note on the computer is a Markdown file whose name is its title. On the phone the title is the
/// note's first heading.
/// </summary>
public static class SyncNotes
{
    /// <summary>The note as it is sent: with its title as a heading, unless it starts with a heading.</summary>
    public static string Document(string title, string file) => Heading(file) is null ? $"# {title}\n\n{file}" : file;

    /// <summary>
    /// The note as the computer keeps it. The heading is taken off only when <see cref="Document"/> would
    /// put the very same text back, so nothing is lost on the way.
    /// </summary>
    public static string File(string title, string document)
    {
        var added = $"# {title}\n\n";
        if (!document.StartsWith(added, StringComparison.Ordinal)) return document;
        var rest = document[added.Length..];
        return Heading(rest) is null ? rest : document;
    }

    /// <summary>The heading a note starts with: its first line that is not blank, when that is one.</summary>
    public static string? Heading(string text)
    {
        if (FirstLine(text) is not { } line) return null;
        var marks = line.TakeWhile(c => c == '#').Count();
        if (marks is < 1 or > 6 || marks == line.Length || line[marks] is not (' ' or '\t')) return null;
        var heading = TrimmedLine(line[marks..]);
        return heading.Length == 0 ? null : heading;
    }

    /// <summary>What to call a note that has no file yet: its heading, else its first words.</summary>
    public static string Title(string document) => FileTitle(Heading(document) ?? FirstLine(document)?.TrimStart('#', '>', '-', '+', '*', ' ', '\t') ?? "");

    /// <summary>A title as a file name every computer accepts, at most 60 long.</summary>
    public static string FileTitle(string text)
    {
        var letters = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            switch (rune.Value)
            {
                case 0x2A or 0x60:                                                      // the stars and ticks of **bold** and `code`
                case (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069) or 0xFEFF:  // characters that turn the writing direction round
                    break;
                case 0x20 or 0x09 or 0x0A or 0x0D or 0xA0:
                    if (letters.Length > 0 && letters[^1] != ' ') letters.Append(' ');
                    break;
                case 0x2F or 0x5C or 0x3A or 0x3F or 0x25 or 0x7C or 0x22 or 0x3C or 0x3E or <= 0x1F or (>= 0x7F and <= 0x9F):
                    letters.Append('-');
                    break;
                default:
                    letters.Append(rune.ToString());
                    break;
            }
        }
        // A name that starts with a dot is hidden, and Windows drops dots and spaces at the end.
        var name = SyncText.Cut(letters.ToString().TrimStart('.', ' '), 60).TrimEnd('.', ' ');
        if (name.Length == 0) return "Note";
        var device = name.Split('.')[0].ToUpperInvariant();
        var isDevice = device is "CON" or "PRN" or "AUX" or "NUL"
            || (device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) || device.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(device[3]));
        return isDevice ? "Note " + name : name;
    }

    /// <summary>
    /// The first name nobody has: "Cells", "Cells 2", "Cells 3". The names that are taken are in small
    /// letters, because capitals do not make another name.
    /// </summary>
    public static string FreeTitle(string title, IReadOnlySet<string> taken)
    {
        var name = title;
        for (var number = 2; taken.Contains(name.ToLowerInvariant()); number++) name = string.Create(CultureInfo.InvariantCulture, $"{title} {number}");
        return name;
    }

    /// <summary>The same note with "(copy)" after its heading, so the student can tell the two apart.</summary>
    public static string Copied(string document) =>
        FirstLineRange(document) is not { } line ? document : document[..line.Start] + TrimmedLine(document[line.Start..line.End]) + " (copy)" + document[line.End..];

    /// <summary>
    /// Two halves again: the whole note, and what is under its heading. When only the first half is new
    /// the note got another name. Notes with nothing under the heading are all alike: zeros.
    /// </summary>
    public static string Hash(string document)
    {
        var under = UnderHeading(document);
        return SyncText.Hash(document)[..20] + (under.Length == 0 ? NoText : SyncText.Hash(under)[..20]);
    }

    public const string NoText = "00000000000000000000";

    private static string UnderHeading(string document) =>
        Heading(document) is null || FirstLineRange(document) is not { } line ? document : SyncText.Trimmed(document[line.End..]);

    private static string? FirstLine(string text) => FirstLineRange(text) is { } line ? TrimmedLine(text[line.Start..line.End]) : null;

    /// <summary>The first line that is not blank, without its line break.</summary>
    private static (int Start, int End)? FirstLineRange(string text)
    {
        var start = text.AsSpan().IndexOfAnyExcept(" \t\r\n");
        if (start < 0) return null;
        var length = text.AsSpan(start).IndexOfAny('\r', '\n');
        return (start, length < 0 ? text.Length : start + length);
    }

    private static string TrimmedLine(string line) =>
        SyncText.Trimmed(line, c => c is '\t' or '\u200B' || char.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator);
}

// ---- items on their way

/// <summary>
/// One item as it travels: a kind, an id, when the student changed it, and its text (null when it was
/// deleted). Rev is the server's number for this change, 0 on the way out.
/// </summary>
public sealed record SyncItem(SyncKind Kind, string Id, long UpdatedAt, string? Body = null, int Rev = 0)
{
    /// <summary>"card/3f2504e0-…": one name for an item across all kinds.</summary>
    public string Key => KeyOf(Kind, Id);

    public static string KeyOf(SyncKind kind, string id) => $"{kind.Name()}/{id}";

    /// <summary>The two parts of a key. No kind and no id has a "/" in it.</summary>
    public static (SyncKind Kind, string Id)? Parts(string key) =>
        key.Split('/') is [var name, var id] && SyncKinds.FromName(name) is { } kind && SyncId.IsValid(id) ? (kind, id) : null;

    /// <summary>
    /// The later change wins, whichever arrives first. At the very same millisecond the copy that is
    /// already there stays, unless this is the same change sent twice.
    /// </summary>
    public bool WinsOver(SyncItem current) => UpdatedAt > current.UpdatedAt || (UpdatedAt == current.UpdatedAt && Body == current.Body);

    /// <summary>The body of <c>POST /v1/sync</c>.</summary>
    public static string Push(IEnumerable<SyncItem> items, int epoch) =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"epoch\":{epoch},\"items\":[{string.Join(",", items.Select(item => item.Pushed))}]}}");

    public string Pushed =>
        $"{{\"kind\":\"{Kind.Name()}\",\"id\":{SyncText.Quoted(Id)},\"updated_at\":\"{SyncTime.Text(UpdatedAt)}\","
        + (Body is null ? "\"deleted\":true}" : $"\"body\":{SyncText.Quoted(Body)}}}");

    /// <summary>Null for a kind this version does not know and for anything out of shape.</summary>
    internal static SyncItem? Decode(JsonElement value)
    {
        if (SyncFields.Of(value) is not { } fields || fields.Text("kind", 1, 64) is not { } name || SyncKinds.FromName(name) is not { } kind
            || fields.Text("id", 1, 64) is not { } id || !SyncId.IsValid(id) || fields.Time("updated_at") is not { } updatedAt) return null;
        var rev = fields.Whole("rev", 0, int.MaxValue) ?? 0;
        if (fields.Flag("deleted") == true) return new SyncItem(kind, id, updatedAt, null, rev);
        return fields.Text("body", 0, SyncLimits.BodyBytes) is { } body && Encoding.UTF8.GetByteCount(body) <= SyncLimits.BodyBytes ? new SyncItem(kind, id, updatedAt, body, rev) : null;
    }
}

/// <summary>
/// The answer to <c>GET /v1/sync?since=&lt;rev&gt;</c>: what changed after that number. The epoch is 0 from
/// a server that has no such number yet.
/// </summary>
public sealed record SyncPullReply(int Rev, bool More, int Epoch, int? UsedBytes, int? LimitBytes, IReadOnlyList<SyncItem> Items)
{
    public static SyncPullReply? Decode(string text) => SyncFields.Read<SyncPullReply>(text, fields =>
        fields.Whole("rev", 0, int.MaxValue) is { } rev && fields.Value.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? new SyncPullReply(rev, fields.Flag("more") ?? false, fields.Whole("epoch", 0, int.MaxValue) ?? 0, fields.Whole("used_bytes", 0, int.MaxValue),
                fields.Whole("limit_bytes", 0, int.MaxValue), items.EnumerateArray().Select(SyncItem.Decode).OfType<SyncItem>().ToList())
            : null);
}

public enum SyncStatus { Ok, Stale, Quota, TooLarge, Invalid }

/// <summary>What the server did with one item. Current is the server's own copy, when it has a later one.</summary>
public sealed record SyncResult(string Key, SyncStatus Status, int Rev = 0, SyncItem? Current = null)
{
    public static SyncStatus? StatusFromName(string name) => name switch
    {
        "ok" => SyncStatus.Ok,
        "stale" => SyncStatus.Stale,
        "quota" => SyncStatus.Quota,
        "too_large" => SyncStatus.TooLarge,
        "invalid" => SyncStatus.Invalid,
        _ => null,
    };

    internal static SyncResult? Decode(JsonElement value)
    {
        if (SyncFields.Of(value) is not { } fields || fields.Text("kind", 1, 64) is not { } name || SyncKinds.FromName(name) is not { } kind
            || fields.Text("id", 1, 64) is not { } id || fields.Text("status", 1, 20) is not { } statusName || StatusFromName(statusName) is not { } status) return null;
        return new SyncResult(SyncItem.KeyOf(kind, id), status, fields.Whole("rev", 0, int.MaxValue) ?? 0, fields.Value.TryGetProperty("current", out var current) ? SyncItem.Decode(current) : null);
    }
}

/// <summary>The answer to <c>POST /v1/sync</c>.</summary>
public sealed record SyncPushReply(int Rev, int Epoch, IReadOnlyList<SyncResult> Results)
{
    public static SyncPushReply? Decode(string text) => SyncFields.Read<SyncPushReply>(text, fields =>
        fields.Whole("rev", 0, int.MaxValue) is { } rev && fields.Value.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array
            ? new SyncPushReply(rev, fields.Whole("epoch", 0, int.MaxValue) ?? 0, results.EnumerateArray().Select(SyncResult.Decode).OfType<SyncResult>().ToList())
            : null);
}
