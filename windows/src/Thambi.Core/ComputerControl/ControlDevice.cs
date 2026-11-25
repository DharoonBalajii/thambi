using Thambi.Core.Pointing;
namespace Thambi.Core.ComputerControl;

/// <summary>A running program with a window.</summary>
/// <param name="Process">File name without ".exe", lower case.</param>
public sealed record ControlApp(int Id, string Name, string Process, bool IsOwn = false, bool IsElevated = false);

/// <summary>A program that can be opened by name.</summary>
/// <param name="Launch">What the device needs to open it: opaque to the core.</param>
public sealed record InstalledApp(string Name, string? Process, string Launch);

/// <summary>What accessibility says is at a spot. Names and labels only, never what a text field holds.</summary>
public sealed record ControlElement(string? Role, string? Label, bool IsSecure = false);

/// <summary>A named control and its centre, in physical screen pixels.</summary>
public sealed record ScreenControl(string Name, string Role, PointD Center);

public enum OpenResult { InFront, NotInFront, Failed }

/// <summary>The screen, the mouse, the keyboard and accessibility. Points are physical screen pixels.</summary>
public interface IControlDevice
{
    Task<IReadOnlyList<ScreenCapture>> CaptureAsync(CancellationToken cancellationToken);
    /// <summary>A typed task leaves Thambi's own window in front: give the keyboard back to the student's app.</summary>
    Task HandKeyboardBackAsync(CancellationToken cancellationToken);
    ControlApp? FrontApp { get; }
    ControlApp? AppAt(PointD point);
    bool IsCoveredByOwnWindow(PointD point);
    ControlElement ElementAt(PointD point);
    /// <summary>Named, clickable controls in the app's front window, limited in number and time.</summary>
    IReadOnlyList<ScreenControl> Controls(ControlApp app, int limit);
    /// <summary>The address of the page in a browser's front window, or null when it can't be told.</summary>
    string? WebAddress(ControlApp app);
    bool IsPasswordFocused { get; }
    bool IsTextBoxFocused { get; }
    InstalledApp? FindApp(string name);

    Task ClickAsync(PointD point, bool isDouble, CancellationToken cancellationToken);
    Task ScrollAsync(PointD point, ScrollDirection direction, int amount, CancellationToken cancellationToken);
    /// <summary>False when nothing took the text.</summary>
    Task<bool> TypeAsync(string text, bool oneKeyAtATime, CancellationToken cancellationToken);
    Task PressAsync(ControlKeyCombo combo, CancellationToken cancellationToken);
    Task<OpenResult> OpenAsync(InstalledApp app, CancellationToken cancellationToken);
}

/// <summary>Where a task stands, for the card.</summary>
public abstract record ControlPhase
{
    public sealed record Idle : ControlPhase;
    public sealed record Looking(int Step) : ControlPhase;
    public sealed record WaitingForApproval(int Step, string Description, string Why, bool IsRisky) : ControlPhase;
    public sealed record Acting(int Step, string Description) : ControlPhase;
    public sealed record Finished(string Message, bool Succeeded) : ControlPhase;
    public bool IsRunning => this is Looking or WaitingForApproval or Acting;
}

public abstract record ControlOutcome
{
    public sealed record Finished(string Say) : ControlOutcome;
    public sealed record CouldNot(string Say) : ControlOutcome;
    public sealed record NotATask : ControlOutcome;
    public sealed record Stopped : ControlOutcome;
}

/// <summary>The model's raw reply, and what it cost.</summary>
public sealed record ControlReplyText(string Text, double Rupees);

/// <summary>Asks for the next action from a screenshot and the prompt.</summary>
public delegate Task<ControlReplyText> ControlDecider(ScreenCapture capture, string prompt, ControlApp? frontApp, CancellationToken cancellationToken);
