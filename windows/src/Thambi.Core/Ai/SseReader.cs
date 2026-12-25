using System.Text.Json;
using Thambi.Core.Ask;

namespace Thambi.Core.Ai;

/// <summary>Token counts of one answer (for the log and cost checks). Counts only, never content.</summary>
public sealed record TokenUsage(int InputTokens = 0, int CachedInputTokens = 0, int CacheWriteTokens = 0, int OutputTokens = 0)
{
    /// <summary>The model that answered, and whether what it cached is kept for an hour: both change the price.</summary>
    public string? Model { get; init; }
    public bool IsHourCache { get; init; }
    public double Rupees => StudyCost.Rupees(InputTokens, CachedInputTokens, CacheWriteTokens, OutputTokens, Model, IsHourCache);
    public string Summary => $"input {InputTokens}, cached {CachedInputTokens}, cache-write {CacheWriteTokens}, output {OutputTokens}";
}

/// <summary>Port of StudyCost (StudyAnswerFormat.swift): US dollars per million tokens on OpenRouter, read from its price list on 2026-11-25.</summary>
public static class StudyCost
{
    /// <param name="CacheWriteHour">Kept for an hour instead of five minutes.</param>
    public sealed record Prices(double Input, double Cached, double CacheWrite, double CacheWriteHour, double Output);

    public static readonly Prices Haiku = new(0.10, 0.01, 0.125, 0.20, 0.50);
    /// <summary>Haiku costs five times as much once a request passes this many tokens.</summary>
    public static readonly Prices HaikuLong = new(0.50, 0.05, 0.625, 1.00, 2.50);
    public const int HaikuLongFrom = 100_000;
    public static readonly Prices Sonnet = new(2, 0.10, 2.5, 4, 10);
    /// <summary>DeepSeek V4 Flash 0731 (Thambi Cloud), read 2026-11-28. Hosts charge $0.045-0.13 input and
    /// $0.14-0.30 output; the top of each range is used, the same as the server's allowance.</summary>
    public static readonly Prices DeepSeekFlash = new(0.13, 0.035, 0.13, 0.13, 0.30);
    public const double RupeesPerDollar = 94.0;

    public static Prices PricesFor(string? model, int promptTokens) =>
        model?.Contains("sonnet", StringComparison.Ordinal) == true ? Sonnet
            : model?.StartsWith("deepseek/", StringComparison.Ordinal) == true ? DeepSeekFlash
            : promptTokens >= HaikuLongFrom ? HaikuLong : Haiku;

    public static double Dollars(int input, int cached, int cacheWrite, int output, string? model = null, bool isHourCache = false)
    {
        var prices = PricesFor(model, input + cached + cacheWrite);
        return (input * prices.Input + cached * prices.Cached + cacheWrite * (isHourCache ? prices.CacheWriteHour : prices.CacheWrite) + output * prices.Output) / 1_000_000;
    }

    public static double Rupees(int input, int cached, int cacheWrite, int output, string? model = null, bool isHourCache = false) =>
        Dollars(input, cached, cacheWrite, output, model, isHourCache) * RupeesPerDollar;

    /// <summary>"₹0.03", "under ₹0.01", "₹1.20".</summary>
    public static string Label(double rupees) =>
        rupees < 0.01 ? "under ₹0.01" : "₹" + rupees.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Reads the Anthropic messages stream (server-sent events): "data: {json}" lines. Keeps the
/// text deltas and the token counts, ignores everything else. Pure: fed one line at a time.
/// </summary>
public sealed class SseReader
{
    private readonly System.Text.StringBuilder _text = new();
    public string Text => _text.ToString();
    public TokenUsage Usage { get; private set; } = new();
    public bool IsDone { get; private set; }
    /// <summary>The stream said that the answer reached the most it may be long.</summary>
    public bool WasCutOff { get; private set; }
    /// <summary>An error event from the stream ("overloaded_error" ...), if one arrived.</summary>
    public string? ErrorType { get; private set; }

    /// <summary>Feeds one line. Returns the new text chunk, or null when the line carried none.</summary>
    public string? Feed(string line)
    {
        if (IsDone || !line.StartsWith("data: ", StringComparison.Ordinal)) return null;
        var json = line[6..];
        if (json == "[DONE]")
        {
            IsDone = true;
            return null;
        }
        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var typeElement)) return null;
            var type = typeElement.GetString();

            // Token counts arrive at the start (input) and at the end (output).
            JsonElement usage = default;
            var hasUsage = (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object && message.TryGetProperty("usage", out usage))
                || root.TryGetProperty("usage", out usage);
            if (hasUsage && usage.ValueKind == JsonValueKind.Object)
            {
                Usage = Usage with
                {
                    InputTokens = ReadInt(usage, "input_tokens") ?? Usage.InputTokens,
                    CachedInputTokens = ReadInt(usage, "cache_read_input_tokens") ?? Usage.CachedInputTokens,
                    CacheWriteTokens = ReadInt(usage, "cache_creation_input_tokens") ?? Usage.CacheWriteTokens,
                    OutputTokens = ReadInt(usage, "output_tokens") ?? Usage.OutputTokens,
                };
            }

            switch (type)
            {
                case "content_block_delta"
                    when root.TryGetProperty("delta", out var delta)
                         && delta.TryGetProperty("type", out var deltaType) && deltaType.GetString() == "text_delta"
                         && delta.TryGetProperty("text", out var chunk) && chunk.GetString() is { } text:
                    _text.Append(text);
                    return text;
                case "message_delta"
                    when root.TryGetProperty("delta", out var end) && end.ValueKind == JsonValueKind.Object
                         && end.TryGetProperty("stop_reason", out var reason) && reason.ValueKind == JsonValueKind.String
                         && reason.GetString() == CutOffAnswer.StopReason:
                    WasCutOff = true;
                    return null;
                case "message_stop":
                    IsDone = true;
                    return null;
                case "error":
                    ErrorType = root.TryGetProperty("error", out var error) && error.TryGetProperty("type", out var errorType)
                        ? errorType.GetString() : "error";
                    IsDone = true;
                    return null;
                default:
                    return null;
            }
        }
    }

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}
