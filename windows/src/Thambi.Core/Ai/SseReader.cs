using System.Text.Json;

namespace Thambi.Core.Ai;

/// <summary>Token counts of one answer (for the log and cost checks). Counts only, never content.</summary>
public sealed record TokenUsage(int InputTokens = 0, int CachedInputTokens = 0, int CacheWriteTokens = 0, int OutputTokens = 0)
{
    public double Rupees => StudyCost.Rupees(InputTokens, CachedInputTokens, CacheWriteTokens, OutputTokens);
    public string Summary => $"input {InputTokens}, cached {CachedInputTokens}, cache-write {CacheWriteTokens}, output {OutputTokens}";
}

/// <summary>Port of StudyCost (StudyAnswerFormat.swift): Haiku 5.5 prices on OpenRouter.</summary>
public static class StudyCost
{
    public const double InputPerMillion = 0.10;
    public const double CachedInputPerMillion = 0.01;
    public const double CacheWritePerMillion = 0.125;
    public const double OutputPerMillion = 0.50;
    public const double RupeesPerDollar = 94.0;

    public static double Dollars(int input, int cached, int cacheWrite, int output) =>
        (input * InputPerMillion + cached * CachedInputPerMillion + cacheWrite * CacheWritePerMillion + output * OutputPerMillion) / 1_000_000;

    public static double Rupees(int input, int cached, int cacheWrite, int output) => Dollars(input, cached, cacheWrite, output) * RupeesPerDollar;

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
