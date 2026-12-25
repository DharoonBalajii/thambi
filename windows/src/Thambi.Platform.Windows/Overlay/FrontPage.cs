using System.Runtime.InteropServices;
using System.Windows.Automation;
using Thambi.Core;
using Thambi.Core.Marks;
using Thambi.Platform.Windows.Capture;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>
/// Which window is in front and where it is, without looking at the screen (FrontPage.swift): marks
/// belong to the page they were drawn on, and go when it goes (<see cref="MarkPage"/>). Titles and
/// contents are not read. Can be asked from any thread.
/// </summary>
internal static class FrontPage
{
    /// <summary>Parts of Windows itself that come to the front for a moment: the taskbar, its menus, and the
    /// picture of all windows while Alt + Tab is held. A click on Thambi's own icon goes through them.</summary>
    private static readonly HashSet<string> Passing =
    [
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", "ForegroundStaging",
    ];

    /// <summary>What is in front now. Null when it is Thambi himself, or a passing part of Windows: then
    /// nothing is claimed about the page.</summary>
    public static MarkPage? Now()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        if (GetWindowThreadProcessId(window, out var process) == 0 || process == (uint)Environment.ProcessId) return null;
        var name = new char[64];
        if (Passing.Contains(new string(name, 0, Math.Max(0, GetClassName(window, name, name.Length))))) return null;
        // Without the see-through border Windows counts to a window.
        var rect = DwmGetWindowAttribute(window, DWMWA_EXTENDED_FRAME_BOUNDS, out var frame, Marshal.SizeOf<RECT>()) == 0 ? frame
            : GetWindowRect(window, out var outer) ? outer : default;
        return new MarkPage(window.ToInt64(), RectD.FromEdges(rect.Left, rect.Top, rect.Right, rect.Bottom), Monitors.All().Select(monitor => monitor.Bounds).ToArray());
    }

    /// <summary>The keyboard is in a text field: an arrow or a space is typing there, also when the window
    /// fills the screen. Only the kind of the field is read, never what is in it. Null when Windows
    /// does not say in time.</summary>
    public static async Task<bool?> IsTakingTextAsync()
    {
        try { return await Task.Run(IsTakingText).WaitAsync(TimeSpan.FromMilliseconds(400)).ConfigureAwait(false); }
        catch (Exception) { return null; } // too slow, or the program in front has just gone
    }

    private static bool IsTakingText()
    {
        if (AutomationElement.FocusedElement is not { } focused) return false;
        var kind = focused.Current.ControlType;
        if (kind == ControlType.Edit || kind == ControlType.ComboBox) return true;
        if (kind != ControlType.Document) return false;
        // A page in a browser is a document that can't be written in. One in Word can.
        return !(focused.TryGetCurrentPattern(ValuePattern.Pattern, out var value) && value is ValuePattern { Current.IsReadOnly: true });
    }
}

/// <summary>
/// Tells when another window comes to the front, or the one in front is moved or resized. Windows
/// tells it, so nothing here asks over and over, and only while <see cref="IsOn"/>. Belongs to the
/// overlay's thread: that is where Windows calls back.
/// </summary>
internal sealed class FrontPageWatch : IDisposable
{
    private readonly Action _somethingChanged;
    private readonly WinEventProc _callback; // kept alive: Windows holds only a raw pointer
    private IntPtr _frontHook;
    private IntPtr _placeHook;
    private IntPtr _followed;

    /// <param name="somethingChanged">Called many times while a window is dragged, so it must only make a note.</param>
    public FrontPageWatch(Action somethingChanged)
    {
        _somethingChanged = somethingChanged;
        _callback = OnEvent;
    }

    public bool IsOn { get; private set; }

    public void Start()
    {
        if (IsOn) return;
        IsOn = true;
        _frontHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        FollowFrontWindow();
        // It may have changed between the question and now.
        _somethingChanged();
    }

    public void Stop()
    {
        if (!IsOn) return;
        IsOn = false;
        if (_frontHook != IntPtr.Zero) UnhookWinEvent(_frontHook);
        _frontHook = IntPtr.Zero;
        LetGo();
    }

    /// <summary>Hears of every step of the window in front, and only of the program it belongs to.</summary>
    public void FollowFrontWindow()
    {
        if (!IsOn) return;
        var window = GetForegroundWindow();
        if (window == _followed) return;
        LetGo();
        var thread = GetWindowThreadProcessId(window, out var process);
        if (thread == 0 || process == (uint)Environment.ProcessId) return;
        _placeHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _callback, process, thread, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _followed = window;
    }

    private void LetGo()
    {
        if (_placeHook != IntPtr.Zero) UnhookWinEvent(_placeHook);
        _placeHook = IntPtr.Zero;
        _followed = IntPtr.Zero;
    }

    private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int objectId, int childId, uint eventThread, uint eventTime)
    {
        // The text cursor and every button inside the window tell of their places too.
        if (!IsOn || (eventType == EVENT_OBJECT_LOCATIONCHANGE && (objectId != OBJID_WINDOW || hwnd != _followed))) return;
        _somethingChanged();
    }

    public void Dispose() => Stop();
}
