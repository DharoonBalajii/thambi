using System.Net;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Routing;
using Thambi.Core.Tags;

namespace Thambi.Services.Ai;

/// <summary>One small AI request outside the chat: the study features each send one and read its text (StudyAI on the Mac).</summary>
internal static class StudyAi
{
    /// <summary>One answer from Haiku.</summary>
    /// <param name="document">The student's text this is about. It changes every time, so it is never kept by the AI service.</param>
    public static async Task<(string Text, double Rupees)> CompleteAsync(IAnswerModel model, string system, string? document, string prompt,
        int maximumOutputTokens, CancellationToken cancellationToken, IReadOnlyList<LabeledImage>? images = null)
    {
        var reply = await model.StreamAsync(new AnswerRequest
        {
            Model = ModelRouter.HaikuModelId,
            SystemPrompt = system,
            UserPrompt = prompt,
            Images = images ?? [],
            PassagesText = document,
            MaximumOutputTokens = maximumOutputTokens,
        }, null, cancellationToken).ConfigureAwait(false);
        return (TimedTags.WithoutLeakedReasoning(reply.Text), reply.Usage.Rupees);
    }

    /// <summary>A plain sentence for a failed request. The server's own limit sentence is passed on, nothing else of the error is.</summary>
    public static string FriendlyError(Exception error) => error switch
    {
        IUserFacingError facing => facing.UserMessage,
        AnswerModelException { Status: HttpStatusCode.Unauthorized } => "Set up Thambi Cloud in Settings first.",
        _ => "Couldn't reach the AI service. Check your internet and try again.",
    };
}
