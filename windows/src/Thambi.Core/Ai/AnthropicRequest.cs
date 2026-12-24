using System.Text.Json.Nodes;
using Thambi.Core.Routing;

namespace Thambi.Core.Ai;

/// <summary>An image sent with the question, with the label that tells the model what it is.</summary>
public sealed record LabeledImage(byte[] Data, string Label);

/// <summary>A past exchange, replayed so the model remembers the conversation.</summary>
public sealed record ConversationTurn(string UserText, string AssistantText);

/// <summary>Everything one question sends. Built by the ask pipeline, turned into JSON by <see cref="AnthropicRequest.Build"/>.</summary>
public sealed record AnswerRequest
{
    public required string Model { get; init; }
    public required string SystemPrompt { get; init; }
    public required string UserPrompt { get; init; }
    public IReadOnlyList<LabeledImage> Images { get; init; } = [];
    public IReadOnlyList<ConversationTurn> History { get; init; } = [];
    /// <summary>A subject the student keeps in memory: cached for an hour.</summary>
    public string? SubjectMemoryText { get; init; }
    /// <summary>Library passages or an open document.</summary>
    public string? DocumentText { get; init; }
    /// <summary>False for passages picked per question (they change every time; caching them only costs).</summary>
    public bool CachesDocumentText { get; init; } = true;
    /// <summary>Instructions only some questions need (drawing, marks), in their own last block.</summary>
    public string? ExtraInstructions { get; init; }
    public int MaximumOutputTokens { get; init; } = AnthropicRequest.MaximumOutputTokens;
}

/// <summary>
/// Port of ClaudeAPI.makeRequestBody (Mac). These rules used to live in a proxy; they are
/// enforced here so no request can bill a model or a length the app did not choose.
/// </summary>
public static class AnthropicRequest
{
    public static readonly IReadOnlySet<string> AllowedModels = new HashSet<string> { ModelRouter.HaikuModelId, ModelRouter.SonnetModelId };
    public const string DefaultModel = ModelRouter.HaikuModelId;
    /// <summary>Long spoken answers fit comfortably; one bad request cannot run up cost.</summary>
    public const int MaximumOutputTokens = 1500;
    /// <summary>The most any request may ask for: a 16-mark exam answer is longer than a spoken one.</summary>
    public const int HardMaximumOutputTokens = 3000;

    public static JsonObject Build(AnswerRequest request)
    {
        // Only the two approved models can ever be billed.
        var model = AllowedModels.Contains(request.Model) ? request.Model : DefaultModel;

        // Prompt caching: the long, unchanging instructions are billed at ~10% when re-sent soon.
        var systemBlocks = new JsonArray { TextBlock(request.SystemPrompt, Ephemeral()) };
        if (!string.IsNullOrEmpty(request.SubjectMemoryText))
        {
            // Blocks cached for an hour must come before five-minute blocks, so the instructions
            // in front of the subject are kept for an hour too.
            systemBlocks[0] = TextBlock(request.SystemPrompt, Ephemeral("1h"));
            systemBlocks.Add(TextBlock(request.SubjectMemoryText, Ephemeral("1h")));
        }
        if (!string.IsNullOrEmpty(request.DocumentText))
            systemBlocks.Add(request.CachesDocumentText ? TextBlock(request.DocumentText, Ephemeral()) : TextBlock(request.DocumentText, null));
        if (!string.IsNullOrEmpty(request.ExtraInstructions))
            systemBlocks.Add(TextBlock(request.ExtraInstructions, Ephemeral()));

        var messages = new JsonArray();
        foreach (var turn in request.History)
        {
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = turn.UserText });
            messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = turn.AssistantText });
        }
        var content = new JsonArray();
        foreach (var image in request.Images)
        {
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject
                {
                    ["type"] = "base64",
                    ["media_type"] = DetectImageMediaType(image.Data),
                    ["data"] = Convert.ToBase64String(image.Data),
                },
            });
            content.Add(new JsonObject { ["type"] = "text", ["text"] = image.Label });
        }
        content.Add(new JsonObject { ["type"] = "text", ["text"] = request.UserPrompt });
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = content });

        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = Math.Min(request.MaximumOutputTokens, HardMaximumOutputTokens),
            ["stream"] = true,
            ["system"] = systemBlocks,
            ["messages"] = messages,
        };
        // Haiku's hidden reasoning only adds cost and delay to short spoken answers
        // (Sonnet 5.5 rejects this setting, so it is Haiku-only).
        if (model == DefaultModel) body["thinking"] = new JsonObject { ["type"] = "disabled" };
        return body;
    }

    private static JsonObject Ephemeral(string? ttl = null)
    {
        var control = new JsonObject { ["type"] = "ephemeral" };
        if (ttl is not null) control["ttl"] = ttl;
        return control;
    }

    private static JsonObject TextBlock(string text, JsonObject? cacheControl)
    {
        var block = new JsonObject { ["type"] = "text", ["text"] = text };
        if (cacheControl is not null) block["cache_control"] = cacheControl;
        return block;
    }

    /// <summary>The API rejects a declared media type that does not match the bytes.</summary>
    public static string DetectImageMediaType(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 ? "image/png" : "image/jpeg";
}
