namespace Thambi.Core.Privacy;

/// <summary>
/// The words beside "Hear questions on this PC" (HearingOnDevice.swift on the Mac). The switch
/// promises that no voice leaves the PC. Thambi's own speech model keeps that promise; while it is
/// not on this PC, Windows does the listening and can send the voice to Microsoft, and the row says so.
/// </summary>
public static class HearingOnDevice
{
    public const string Title = "Hear questions on this PC";
    public const string Explanation = "Your voice is turned into text on this PC and never sent. It is a little less accurate with unusual words.";

    /// <summary>The model is still being downloaded, or could not be.</summary>
    public const string WindowsForNow = "Thambi's own speech model isn't on this PC yet. Until it is, Windows does the listening and may send your voice to Microsoft.";
    /// <summary>PCs with an Arm processor.</summary>
    public const string WindowsAlways = "Thambi's own speech model doesn't run on this kind of PC, so Windows does the listening and may send your voice to Microsoft.";
    /// <summary>Typing by voice never goes to the cloud service, so without the model it is Windows that listens.</summary>
    public const string WindowsHearsTyping = "When you type by voice, Windows does the listening and may send your voice to Microsoft.";
    /// <summary>Private mode promises that nothing but questions leaves, so Windows is not asked to listen.</summary>
    public const string NotInPrivateMode = "Private mode is on, and this PC can't turn speech into text by itself yet. Type your question instead.";

    /// <summary>Null when Thambi hears by itself, so there is nothing to add.</summary>
    /// <param name="canRunModel">The speech engine runs on this kind of PC.</param>
    /// <param name="hasModel">The model is downloaded.</param>
    public static string? Note(bool canRunModel, bool hasModel) =>
        !canRunModel ? WindowsAlways : hasModel ? null : WindowsForNow;

    /// <summary>What the switch says about itself. It never promises more than is true on this PC.</summary>
    public static string ExplanationFor(bool canRunModel, bool hasModel) => Note(canRunModel, hasModel) ?? Explanation;

    /// <summary>The line on the "Spoken questions" row while the switch is off, or null when there is nothing to add.</summary>
    public static string? WhileOff(bool canRunModel, bool hasModel) => canRunModel && hasModel ? null : WindowsHearsTyping;

    /// <summary>The line on the "Spoken questions" row while the switch is on.</summary>
    /// <param name="isPrivate">Private mode is on, so Windows is not asked either.</param>
    public static string WhileOn(bool canRunModel, bool hasModel, bool isPrivate) =>
        Note(canRunModel, hasModel) is not { } note ? "Off. Your questions are heard on this PC."
        : isPrivate ? "Off. This PC can't turn speech into text by itself yet, so type your questions while private mode is on."
        : note;
}
