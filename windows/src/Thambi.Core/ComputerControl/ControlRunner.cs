using Thambi.Core.Pointing;
using Thambi.Core.Ai;
using Thambi.Core.Drawing;
using Thambi.Core.Library;
using Thambi.Core.Routing;

namespace Thambi.Core.ComputerControl;

/// <summary>The "Do it for me" settings.</summary>
public interface IControlSettings
{
    bool ControlEnabled { get; }
    ControlApprovalMode ControlApprovalMode { get; }
    /// <summary>More steps, and the stronger model on web pages. Costs more.</summary>
    bool ControlLongTasks { get; }
}

/// <summary>Doing things when asked, as the ask flow sees it.</summary>
public interface IComputerControl
{
    bool IsSwitchedOn { get; }
    Task<ControlOutcome> RunAsync(string task, CancellationToken cancellationToken);
}

/// <summary>Asks the model for each step: the screenshot goes to the same AI service as a normal question, on the cheaper model, with a short reply.</summary>
public sealed class ControlRunner(ControlAgent agent, IAnswerModel model, IControlSettings settings) : IComputerControl
{
    public ControlAgent Agent => agent;
    public bool IsSwitchedOn => settings.ControlEnabled;

    public Task<ControlOutcome> RunAsync(string task, CancellationToken cancellationToken) =>
        agent.RunAsync(task, settings.ControlApprovalMode, settings.ControlLongTasks, DecideAsync, cancellationToken);

    private async Task<ControlReplyText> DecideAsync(ScreenCapture capture, string prompt, ControlApp? front, CancellationToken cancellationToken)
    {
        // Web pages are busy, so the stronger model reads them when the student allowed it.
        var usesStrongModel = settings.ControlLongTasks && ControlRules.IsBrowser(front?.Process);
        var answer = await model.StreamAsync(new AnswerRequest
        {
            Model = usesStrongModel ? ModelRouter.SonnetModelId : ModelRouter.HaikuModelId,
            SystemPrompt = ControlRules.SystemPrompt,
            UserPrompt = prompt,
            Images = [new LabeledImage(capture.ImageData, $"the user's screen right now (image dimensions: {capture.ScreenshotWidth}x{capture.ScreenshotHeight} pixels)")],
            MaximumOutputTokens = usesStrongModel ? 700 : 220,
        }, null, cancellationToken).ConfigureAwait(false);
        return new ControlReplyText(answer.Text, answer.Usage.Rupees);
    }

    /// <summary>"do it" leans on what was just said, so the last exchange rides along as background.</summary>
    public static string TaskText(string transcript, ConversationTurn? last)
    {
        if (last is null || transcript.Length >= 40 || !System.Text.RegularExpressions.Regex.IsMatch(transcript, @"\b(it|this|that)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return transcript;
        static string Cut(string text, int limit) => text.Length > limit ? text[..limit] : text;
        return $"{transcript}\n(background, for what \"it\" means only. just before this the user said: \"{Cut(last.UserText, 200)}\" and you answered: \"{Cut(last.AssistantText, 300)}\")";
    }

    /// <summary>Whether a question may become a task at all: switched on, Write mode, and not a drawing.</summary>
    public static bool MayOperate(IComputerControl? control, StudyMode mode, string transcript) =>
        control is { IsSwitchedOn: true } && mode.MayOperate() && !DrawingRules.UserAskedToDraw(transcript);
}
