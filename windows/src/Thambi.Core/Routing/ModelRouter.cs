using System.Text.RegularExpressions;

namespace Thambi.Core.Routing;

/// <summary>
/// Port of ThambiModelRouter.swift: decides per question whether to use Haiku (cheap, default) or
/// Sonnet (stronger on multi-step reasoning, roughly 20-40x the cost per question).
///
/// Rules for "auto" (instant, no extra API call):
///   1. The user is correcting or retrying ("that's wrong", "try again") -> Sonnet.
///   2. The question asks for deep reasoning ("step by step", "derive", "solve") -> Sonnet.
///   3. A long, multi-part question (over 40 words) -> Sonnet.
///   4. Everything else -> Haiku.
/// </summary>
public static class ModelRouter
{
    public const string HaikuModelId = "anthropic/claude-haiku-5.5";
    public const string SonnetModelId = "anthropic/claude-sonnet-5.5";
    public const string AutoModeIdentifier = "auto";

    public sealed record Decision(string ModelId, string Reason);

    /// <summary>Thambi Cloud: the app never chooses a model. Every question asks for the same
    /// placeholder and the server's owner decides which model answers (`thambi-admin model`).</summary>
    public static readonly Decision ServerChosen = new(HaikuModelId, "chosen by the Thambi server");

    private static readonly string[] CorrectionOrRetryPhrases =
    [
        "that's wrong", "that is wrong", "you're wrong", "you are wrong", "not right",
        "incorrect", "are you sure", "try again", "doesn't make sense", "does not make sense",
        "still confused", "i still don't", "i don't understand", "i do not understand",
        "explain again", "that's not what", "that is not what", "not what i asked",
    ];

    private static readonly string[] DeepReasoningPhrases =
    [
        "step by step", "step-by-step", "in detail", "in depth", "in-depth", "detailed",
        "derive", "derivation", "prove", "proof", "solve", "calculate", "compute",
        "work through", "walk me through", "go deeper", "elaborate", "more detail",
        "thoroughly", "compare and contrast", "pros and cons", "trade-off", "tradeoff",
        "analyze", "analyse", "evaluate", "critique",
    ];

    private const int LongQuestionWordCountThreshold = 40;

    /// <param name="transcript">What the user just said.</param>
    /// <param name="selectedMode"><see cref="AutoModeIdentifier"/>, <see cref="HaikuModelId"/> or <see cref="SonnetModelId"/>.</param>
    public static Decision ChooseModel(string transcript, string selectedMode)
    {
        if (selectedMode == HaikuModelId) return new Decision(HaikuModelId, "fixed by user: Haiku");
        if (selectedMode == SonnetModelId) return new Decision(SonnetModelId, "fixed by user: Sonnet");

        var normalized = transcript.ToLowerInvariant().Replace('’', '\'');

        if (FirstWholeWordMatch(normalized, CorrectionOrRetryPhrases) is { } correction)
            return new Decision(SonnetModelId, $"correction/retry (\"{correction}\")");
        if (FirstWholeWordMatch(normalized, DeepReasoningPhrases) is { } deep)
            return new Decision(SonnetModelId, $"deep reasoning (\"{deep}\")");

        var wordCount = normalized.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (wordCount > LongQuestionWordCountThreshold)
            return new Decision(SonnetModelId, $"long multi-part question ({wordCount} words)");

        return new Decision(HaikuModelId, "everyday question");
    }

    /// <summary>Whole-word match so "prove" does not fire on "improve", nor "solve" on "resolved".</summary>
    private static string? FirstWholeWordMatch(string text, IEnumerable<string> phrases)
    {
        foreach (var phrase in phrases)
        {
            var pattern = "(?<![a-z0-9'])" + Regex.Escape(phrase) + "(?![a-z0-9'])";
            if (Regex.IsMatch(text, pattern)) return phrase;
        }
        return null;
    }
}
