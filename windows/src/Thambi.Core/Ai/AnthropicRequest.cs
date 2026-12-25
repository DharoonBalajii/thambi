using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Thambi.Core.Ask;
using Thambi.Core.Routing;

namespace Thambi.Core.Ai;

/// <summary>An image sent with the question, with the label that tells the model what it is.</summary>
public sealed record LabeledImage(byte[] Data, string Label);

/// <summary>A past exchange, replayed so the model remembers the conversation.</summary>
public sealed record ConversationTurn(string UserText, string AssistantText);

/// <summary>
/// Everything one question sends. Built by the ask pipeline, turned into JSON by <see cref="AnthropicRequest.Json"/>.
///
/// The six texts stand in the request in the order they have here. That order is what makes keeping
/// work: what the AI service has kept is only found again when everything before it is letter for
/// letter the same.
/// </summary>
public sealed record AnswerRequest
{
    public required string Model { get; init; }
    /// <summary>1. The app's own instructions, the same for every student. Kept. Nothing that differs
    /// between two students may be in here.</summary>
    public required string SystemPrompt { get; init; }
    /// <summary>2. What differs between students or settings. Never kept on its own.</summary>
    public string? PersonalInstructions { get; init; }
    /// <summary>3. A subject the student keeps in memory. Kept for an hour.</summary>
    public string? SubjectMemoryText { get; init; }
    /// <summary>4. A document that stays the same for the next questions. Kept.</summary>
    public string? DocumentText { get; init; }
    /// <summary>5. Instructions only some questions need (drawing, marks). Kept if there is room.</summary>
    public string? ExtraInstructions { get; init; }
    /// <summary>6. Passages picked from the library, or other text sent for this one question. Always last, never kept.</summary>
    public string? PassagesText { get; init; }
    public required string UserPrompt { get; init; }
    public IReadOnlyList<LabeledImage> Images { get; init; } = [];
    /// <summary>Oldest first.</summary>
    public IReadOnlyList<ConversationTurn> History { get; init; } = [];
    /// <summary>Lets the AI service keep the conversation up to here, for the next question.</summary>
    public bool MarksEndOfHistory { get; init; }
    public int MaximumOutputTokens { get; init; } = AnthropicRequest.MaximumOutputTokens;
}

/// <summary>
/// Port of AnthropicRequest.swift: which text goes into which block of the request, and which blocks the
/// AI service may keep between questions (a kept block is read again at a tenth of the price). The limits
/// used to live in a proxy; they are enforced here so no request can bill a model or a length the app did
/// not choose.
/// </summary>
public static class AnthropicRequest
{
    public static readonly IReadOnlySet<string> AllowedModels = new HashSet<string> { ModelRouter.HaikuModelId, ModelRouter.SonnetModelId };
    public const string DefaultModel = ModelRouter.HaikuModelId;
    /// <summary>Long spoken answers fit comfortably; one bad request cannot run up cost.</summary>
    public const int MaximumOutputTokens = 1500;
    /// <summary>The most any request may ask for: a 16-mark exam answer is longer than a spoken one.</summary>
    public const int HardMaximumOutputTokens = 3000;

    /// <summary>
    /// The request as it is sent. With pictures it is one to three megabytes, so it is written once, straight
    /// into the bytes that go out, and never on the window's thread.
    /// </summary>
    /// <param name="sentModel">The model named to a server that chooses for itself. Null: the one asked for.</param>
    public static ReadOnlyMemory<byte> Json(AnswerRequest request, string? sentModel = null)
    {
        // Only the two approved models can ever be billed.
        var model = AllowedModels.Contains(request.Model) ? request.Model : DefaultModel;
        // An exchange without an answer, or without a question, tells the AI nothing, and an empty text is
        // refused: it would make every later question fail.
        var history = request.History.Where(turn => !string.IsNullOrWhiteSpace(turn.UserText) && !string.IsNullOrWhiteSpace(turn.AssistantText)).ToArray();

        var all = new (CacheMarks.Place? Place, string? Text)[]
        {
            (CacheMarks.Place.Common, request.SystemPrompt), (null, request.PersonalInstructions), (CacheMarks.Place.Subject, request.SubjectMemoryText),
            (CacheMarks.Place.Document, request.DocumentText), (CacheMarks.Place.Extra, request.ExtraInstructions), (null, request.PassagesText),
        };
        var blocks = all.Where(block => !string.IsNullOrWhiteSpace(block.Text)).ToArray();
        var wanted = blocks.Select(block => block.Place).OfType<CacheMarks.Place>().ToList();
        if (request.MarksEndOfHistory && history.Length > 0) wanted.Add(CacheMarks.Place.History);
        var marked = CacheMarks.Kept(wanted);

        var buffer = new ArrayBufferWriter<byte>(Room(request));
        using var writer = new Utf8JsonWriter(buffer);

        void TextBlock(string text, CacheMarks.Place? place)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "text");
            writer.WriteString("text", text);
            if (place is { } known && marked.Contains(known))
            {
                writer.WriteStartObject("cache_control");
                writer.WriteString("type", "ephemeral");
                // Blocks kept for an hour must come before blocks kept for five minutes, so with a subject in
                // memory the instructions in front of it are kept for an hour too.
                if (known is CacheMarks.Place.Common or CacheMarks.Place.Subject && marked.Contains(CacheMarks.Place.Subject)) writer.WriteString("ttl", "1h");
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }

        void Message(string role, string text, bool isMarked = false)
        {
            writer.WriteStartObject();
            writer.WriteString("role", role);
            if (isMarked)
            {
                writer.WriteStartArray("content");
                TextBlock(text, CacheMarks.Place.History);
                writer.WriteEndArray();
            }
            else writer.WriteString("content", text);
            writer.WriteEndObject();
        }

        writer.WriteStartObject();
        writer.WriteString("model", sentModel ?? model);
        writer.WriteNumber("max_tokens", Math.Min(request.MaximumOutputTokens, HardMaximumOutputTokens));
        writer.WriteBoolean("stream", true);
        // Haiku's hidden reasoning only adds cost and delay to short spoken answers
        // (Sonnet 5.5 rejects this setting, so it is Haiku-only).
        if (model == DefaultModel)
        {
            writer.WriteStartObject("thinking");
            writer.WriteString("type", "disabled");
            writer.WriteEndObject();
        }

        writer.WriteStartArray("system");
        foreach (var (place, text) in blocks) TextBlock(text ?? "", place);
        writer.WriteEndArray();

        writer.WriteStartArray("messages");
        for (var i = 0; i < history.Length; i++)
        {
            Message("user", history[i].UserText);
            Message("assistant", history[i].AssistantText, isMarked: i == history.Length - 1 && marked.Contains(CacheMarks.Place.History));
        }
        writer.WriteStartObject();
        writer.WriteString("role", "user");
        writer.WriteStartArray("content");
        foreach (var image in request.Images)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "image");
            writer.WriteStartObject("source");
            writer.WriteString("type", "base64");
            writer.WriteString("media_type", DetectImageMediaType(image.Data));
            writer.WriteBase64String("data", image.Data);
            writer.WriteEndObject();
            writer.WriteEndObject();
            TextBlock(image.Label, null);
        }
        TextBlock(request.UserPrompt, null);
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return buffer.WrittenMemory;
    }

    /// <summary>The same request to look into, for the tests.</summary>
    public static JsonObject Build(AnswerRequest request) => JsonNode.Parse(Json(request).Span)!.AsObject();

    /// <summary>Enough bytes for the whole request, so the buffer is not made anew, and copied, while it is
    /// written. The writer asks for three bytes for each letter before it writes a text.</summary>
    private static int Room(AnswerRequest request)
    {
        var letters = new[] { request.SystemPrompt, request.PersonalInstructions, request.SubjectMemoryText, request.DocumentText, request.ExtraInstructions, request.PassagesText, request.UserPrompt }
            .Sum(text => (long)(text?.Length ?? 0)) + request.History.Sum(turn => (long)turn.UserText.Length + turn.AssistantText.Length);
        var pictures = request.Images.Sum(image => (image.Data.Length + 2L) / 3 * 4 + image.Label.Length + 256);
        return (int)Math.Min(letters * 3 + pictures + 4_096, 64 * 1024 * 1024);
    }

    /// <summary>The API rejects a declared media type that does not match the bytes.</summary>
    public static string DetectImageMediaType(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 ? "image/png" : "image/jpeg";
}
