using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Thambi.Core.Usage;

public enum UsageKind
{
    /// <summary>Push-to-talk questions about the screen (and computer control).</summary>
    Spoken,
    /// <summary>Questions typed on the Ask page.</summary>
    Typed,
    /// <summary>Quizzes, flashcards, answer checking and the other small study requests.</summary>
    Practice,
}

/// <summary>One answer in numbers. Never a question, an answer, a file name, a subject or the text of an error.</summary>
public sealed record UsageEvent
{
    public required DateTimeOffset At { get; init; }
    public required UsageKind Kind { get; init; }
    public int Input { get; init; }
    public int Cached { get; init; }
    public int CacheWrite { get; init; }
    public int Output { get; init; }
    public double Rupees { get; init; }
    public double Seconds { get; init; }
    /// <summary>Null when the answer arrived. Otherwise one of the fixed labels of <see cref="ThambiUsage"/>.</summary>
    public string? Error { get; init; }

    public long TotalTokens => (long)Input + Cached + CacheWrite + Output;
}

public sealed record UsageDay(DateOnly Date, int Answers = 0, int Failures = 0, long Tokens = 0, double Rupees = 0);

public sealed record UsageErrorCount(string Label, int Count, DateTimeOffset Last);

public sealed record UsageTotals
{
    public int Answers { get; init; }
    public int Failures { get; init; }
    public double Rupees { get; init; }
    public long InputTokens { get; init; }
    public long CachedTokens { get; init; }
    public long OutputTokens { get; init; }
    public double TotalSeconds { get; init; }
    public IReadOnlyDictionary<UsageKind, (int Answers, double Rupees)> ByKind { get; init; } = new Dictionary<UsageKind, (int Answers, double Rupees)>();

    /// <summary>Share of the prompt that was read from the cache (cheaper), 0 to 1.</summary>
    public double CacheShare => InputTokens + CachedTokens == 0 ? 0 : (double)CachedTokens / (InputTokens + CachedTokens);
    public double FailureShare => Answers + Failures == 0 ? 0 : (double)Failures / (Answers + Failures);
    public double AverageSeconds => Answers == 0 ? 0 : TotalSeconds / Answers;
    public double AverageRupees => Answers == 0 ? 0 : Rupees / Answers;
}

/// <summary>
/// What the Admin page shows (ThambiUsage.swift): how Thambi has been used on this PC, one small
/// record per answer with counts only. The records live in usage.jsonl next to the library and are
/// never sent anywhere (see UsageLog). The rules here are pure and unit-tested.
/// </summary>
public static class ThambiUsage
{
    /// <summary>How much history is kept: enough for a month's view, small enough to read in an instant.</summary>
    public const int KeptDays = 90;
    public const int MaximumEvents = 5_000;
    /// <summary>A line this long was not written by Thambi.</summary>
    public const int MaximumLineCharacters = 2_000;

    public static string Title(this UsageKind kind) => kind switch
    {
        UsageKind.Spoken => "Spoken",
        UsageKind.Typed => "Typed",
        _ => "Practice",
    };

    // ---------------------------------------------------------------- storing (one JSON object per line)

    /// <summary>The Mac's line: the time in seconds since 1970, the names in alphabetical order, no error when there was none.</summary>
    private sealed class StoredEvent
    {
        [JsonPropertyName("at"), JsonPropertyOrder(0)] public double At { get; set; } = double.NaN;
        [JsonPropertyName("cacheWrite"), JsonPropertyOrder(1)] public int CacheWrite { get; set; }
        [JsonPropertyName("cached"), JsonPropertyOrder(2)] public int Cached { get; set; }
        [JsonPropertyName("error"), JsonPropertyOrder(3)] public string? Error { get; set; }
        [JsonPropertyName("input"), JsonPropertyOrder(4)] public int Input { get; set; }
        [JsonPropertyName("kind"), JsonPropertyOrder(5)] public string? Kind { get; set; }
        [JsonPropertyName("output"), JsonPropertyOrder(6)] public int Output { get; set; }
        [JsonPropertyName("rupees"), JsonPropertyOrder(7)] public double Rupees { get; set; }
        [JsonPropertyName("seconds"), JsonPropertyOrder(8)] public double Seconds { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Line(UsageEvent usage) => JsonSerializer.Serialize(new StoredEvent
    {
        At = (usage.At - DateTimeOffset.UnixEpoch).TotalSeconds,
        CacheWrite = usage.CacheWrite,
        Cached = usage.Cached,
        Error = usage.Error,
        Input = usage.Input,
        Kind = RawKind(usage.Kind),
        Output = usage.Output,
        Rupees = double.IsFinite(usage.Rupees) ? usage.Rupees : 0,
        Seconds = double.IsFinite(usage.Seconds) ? usage.Seconds : 0,
    }, Json);

    /// <summary>Reads the file's lines; a damaged line is skipped, not fatal.</summary>
    public static IReadOnlyList<UsageEvent> EventsFromLines(string text)
    {
        var events = new List<UsageEvent>();
        foreach (var line in text.Split('\n'))
        {
            if (line.Length is 0 or >= MaximumLineCharacters) continue;
            StoredEvent? stored;
            try { stored = JsonSerializer.Deserialize<StoredEvent>(line, Json); }
            catch (JsonException) { continue; }
            if (stored is not null && FromStored(stored) is { } usage) events.Add(usage);
        }
        return events;
    }

    private static UsageEvent? FromStored(StoredEvent stored)
    {
        // Outside these seconds there is no such date, and AddSeconds would throw.
        if (!(stored.At is >= -62_135_596_800 and < 253_402_300_800)) return null;
        if (KindFromRaw(stored.Kind) is not { } kind) return null;
        if (stored.Input < 0 || stored.Cached < 0 || stored.CacheWrite < 0 || stored.Output < 0) return null;
        if (!(stored.Rupees >= 0) || !(stored.Seconds >= 0)) return null;
        return new UsageEvent
        {
            At = DateTimeOffset.UnixEpoch.AddSeconds(stored.At),
            Kind = kind,
            Input = stored.Input,
            Cached = stored.Cached,
            CacheWrite = stored.CacheWrite,
            Output = stored.Output,
            Rupees = stored.Rupees,
            Seconds = stored.Seconds,
            // The page shows the label, so it stays as short as the ones written here.
            Error = stored.Error is { Length: > MaximumLabelCharacters } ? OtherError : stored.Error,
        };
    }

    private static string RawKind(UsageKind kind) => kind switch
    {
        UsageKind.Spoken => "spoken",
        UsageKind.Typed => "typed",
        _ => "practice",
    };

    private static UsageKind? KindFromRaw(string? raw) => raw switch
    {
        "spoken" => UsageKind.Spoken,
        "typed" => UsageKind.Typed,
        "practice" => UsageKind.Practice,
        _ => null,
    };

    /// <summary>Drops what is older than <see cref="KeptDays"/> and keeps at most <see cref="MaximumEvents"/>, newest last.</summary>
    public static IReadOnlyList<UsageEvent> Pruned(IReadOnlyList<UsageEvent> events, DateTimeOffset now) =>
        // A day ahead is a clock that was put right since; further than that is damage.
        events.Where(e => e.At >= now.AddDays(-KeptDays) && e.At <= now.AddDays(1)).OrderBy(e => e.At).TakeLast(MaximumEvents).ToArray();

    // ---------------------------------------------------------------- errors

    // Short, fixed descriptions of why an answer failed. Only the kind of failure is kept, never the
    // message (a service's error text can quote the request).
    public const string KeyRefused = "Key refused";
    public const string OutOfCredit = "Out of credit";
    public const string TimedOut = "Timed out";
    public const string TooLarge = "Request too large";
    public const string RateLimited = "Rate limited";
    public const string ServiceError = "Service error";
    public const string Offline = "Offline";
    public const string CannotReach = "Can't reach the service";
    public const string NotSecure = "Secure connection failed";
    public const string NetworkError = "Network error";
    public const string OtherError = "Other error";
    private const int MaximumLabelCharacters = 60;

    /// <summary>The label for an answer the server refused.</summary>
    public static string ErrorLabel(int status) => status switch
    {
        401 or 403 => KeyRefused,
        402 => OutOfCredit,
        408 => TimedOut,
        413 => TooLarge,
        429 => RateLimited,
        >= 400 and < 500 => $"Request refused ({status.ToString(CultureInfo.InvariantCulture)})",
        _ => ServiceError,
    };

    /// <summary>What the student can do about the failure that came most often; null when there is nothing to do.</summary>
    public static string? Advice(string? label) => label switch
    {
        KeyRefused => "Sign in to Thambi again in Settings.",
        OutOfCredit => "The Thambi server has run out of credit. Try again later.",
        RateLimited => "Too many questions at once. Wait a minute and ask again.",
        Offline or CannotReach => "Check the internet connection.",
        _ => null,
    };

    // ---------------------------------------------------------------- summaries for the Admin page

    /// <summary>The last <paramref name="count"/> days, oldest first, today last; days with nothing in them included.</summary>
    /// <param name="zone">The PC's own time zone unless a test says otherwise.</param>
    public static IReadOnlyList<UsageDay> Days(IReadOnlyList<UsageEvent> events, int count, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var here = zone ?? TimeZoneInfo.Local;
        DateOnly DayOf(DateTimeOffset time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, here).DateTime);
        var today = DayOf(now);
        var first = today.AddDays(1 - Math.Max(count, 1));
        var days = Enumerable.Range(0, Math.Max(count, 1)).Select(offset => new UsageDay(first.AddDays(offset))).ToArray();
        foreach (var usage in events)
        {
            var index = DayOf(usage.At).DayNumber - first.DayNumber;
            if (index < 0 || index >= days.Length) continue;
            var day = days[index];
            days[index] = day with
            {
                Answers = day.Answers + (usage.Error is null ? 1 : 0),
                Failures = day.Failures + (usage.Error is null ? 0 : 1),
                Tokens = day.Tokens + usage.TotalTokens,
                Rupees = day.Rupees + usage.Rupees,
            };
        }
        return days;
    }

    public static UsageTotals Totals(IReadOnlyList<UsageEvent> events, DateTimeOffset since)
    {
        var recent = events.Where(e => e.At >= since).ToArray();
        var arrived = recent.Where(e => e.Error is null).ToArray();
        return new UsageTotals
        {
            Answers = arrived.Length,
            Failures = recent.Length - arrived.Length,
            Rupees = recent.Sum(e => e.Rupees),
            InputTokens = recent.Sum(e => (long)e.Input + e.CacheWrite),
            CachedTokens = recent.Sum(e => (long)e.Cached),
            OutputTokens = recent.Sum(e => (long)e.Output),
            TotalSeconds = arrived.Sum(e => e.Seconds),
            ByKind = arrived.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => (Answers: g.Count(), Rupees: g.Sum(e => e.Rupees))),
        };
    }

    /// <summary>What today came to: the first number is every answer, whatever it was for.</summary>
    public static UsageDay Today(IReadOnlyList<UsageEvent> events, DateTimeOffset now, TimeZoneInfo? zone = null) => Days(events, 1, now, zone)[0];

    /// <summary>The first moment of the first of the last <paramref name="count"/> days, for <see cref="Totals"/> over the same days as <see cref="Days"/>.</summary>
    public static DateTimeOffset StartOf(int count, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var here = zone ?? TimeZoneInfo.Local;
        var first = TimeZoneInfo.ConvertTime(now, here).Date.AddDays(1 - Math.Max(count, 1));
        while (here.IsInvalidTime(first)) first = first.AddMinutes(1);
        return new DateTimeOffset(first, here.IsAmbiguousTime(first) ? here.GetAmbiguousTimeOffsets(first).Max() : here.GetUtcOffset(first));
    }

    /// <summary>Failures grouped by label, most frequent first.</summary>
    public static IReadOnlyList<UsageErrorCount> ErrorCounts(IReadOnlyList<UsageEvent> events, DateTimeOffset since) =>
        events.Where(e => e.At >= since && e.Error is not null).GroupBy(e => e.Error!)
            .Select(g => new UsageErrorCount(g.Key, g.Count(), g.Max(e => e.At)))
            .OrderByDescending(e => e.Count).ThenByDescending(e => e.Last).ThenBy(e => e.Label, StringComparer.Ordinal)
            .ToArray();

    /// <summary>"1.2M", "34k", "1.5k", "980".</summary>
    public static string CompactCount(long value) => value switch
    {
        >= 1_000_000 => OneDecimal(value, 1_000_000) + "M",
        >= 10_000 => $"{value / 1_000}k",
        >= 1_000 => OneDecimal(value, 1_000) + "k",
        _ => value.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>One decimal, left out when it is 0.</summary>
    private static string OneDecimal(long value, long unit)
    {
        // Exactly a quarter lies halfway between two decimals. The Mac's formatting takes the even one.
        var text = value % unit * 4 == unit ? $"{value / unit}.2" : ((double)value / unit).ToString("F1", CultureInfo.InvariantCulture);
        return text.EndsWith(".0", StringComparison.Ordinal) ? text[..^2] : text;
    }
}
