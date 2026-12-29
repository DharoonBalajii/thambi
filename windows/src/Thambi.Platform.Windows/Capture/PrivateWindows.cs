using System.Runtime.InteropServices;
using System.Windows.Automation;
using Thambi.Core;
using Thambi.Core.Privacy;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Capture;

/// <summary>
/// Finds what must be left out of a screenshot right now (ScreenPrivacy on the Mac): the windows on
/// screen front to back, which program each belongs to, and whether a password field has the keyboard.
/// </summary>
internal static class PrivateWindows
{
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    /// <summary>For each window to leave out, the pieces to paint over, in virtual-screen pixels.</summary>
    public static IReadOnlyList<IReadOnlyList<RectD>> Find(PrivacyRules rules, IThambiLog log)
    {
        var windows = OnScreen();
        int? passwordProcess = null;
        if (PasswordFieldProcess(log) is { } id) passwordProcess = id;
        return ScreenPrivacy.AreasToHide(windows, rules, passwordProcess);
    }

    private static List<ScreenWindow> OnScreen()
    {
        var own = (uint)Environment.ProcessId;
        var names = new Dictionary<uint, string?>();
        var windows = new List<ScreenWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;   // another desktop, or hidden
            GetWindowThreadProcessId(hwnd, out var processId);
            if (processId == 0 || processId == own) return true;   // Thambi's own windows are kept out by Windows
            var rect = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) == 0 ? frame
                : GetWindowRect(hwnd, out var outer) ? outer : default;
            var bounds = RectD.FromEdges(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (bounds.IsEmpty) return true;
            if (!names.TryGetValue(processId, out var exe)) names[processId] = exe = ExeName(processId);
            var style = GetWindowLong(hwnd, GWL_EXSTYLE);
            // A window that may be see-through or click-through never hides what is behind it.
            var covers = (style & (WS_EX_LAYERED | WS_EX_TRANSPARENT)) == 0;
            windows.Add(new ScreenWindow((int)processId, exe, OpenWindowsTitle(hwnd), bounds, covers));
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    private static string OpenWindowsTitle(IntPtr hwnd)
    {
        var buffer = new char[512];
        return new string(buffer, 0, Math.Max(0, GetWindowText(hwnd, buffer, buffer.Length)));
    }

    internal static bool IsBrowser(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return pid != 0 && ScreenPrivacy.IsBrowser(ExeName(pid));
    }

    internal static RectD? BrowserBounds(IntPtr window, PrivacyRules rules)
    {
        if (window == IntPtr.Zero || GetForegroundWindow() != window || IsIconic(window)) return null;
        GetWindowThreadProcessId(window, out var pid);
        var name = ExeName(pid);
        var title = OpenWindowsTitle(window);
        if (!ScreenPrivacy.IsBrowser(name) || string.IsNullOrWhiteSpace(title)
            || ScreenPrivacy.IsLeftOut(name, rules.NeverCapture)
            || ScreenPrivacy.IsPrivateBrowserWindow(name, title)
            || DwmGetWindowAttribute(window, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) != 0)
            return null;
        return RectD.FromEdges(frame.Left, frame.Top, frame.Right, frame.Bottom);
    }

    private static string? ExeName(uint processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? Path.GetFileName(new string(buffer, 0, (int)size)) : null;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>The first accessibility call is slow; making it early keeps the first question from waiting.</summary>
    public static void WarmUp() => _ = Task.Run(() =>
    {
        try { _ = AutomationElement.FocusedElement; } catch (Exception) { /* asked again at capture time */ }
    });

    /// <summary>The program whose password field has the keyboard. When Windows can't say in time,
    /// the program in front is treated as if it had one: a blank window is the safer mistake.</summary>
    private static int? PasswordFieldProcess(IThambiLog log)
    {
        var foreground = GetForegroundWindow();
        try
        {
            var task = Task.Run(() =>
            {
                var focused = AutomationElement.FocusedElement;
                if (focused is null) throw new InvalidOperationException("No focused element");
                return focused.Current.IsPassword ? focused.Current.ProcessId : (int?)null;
            });
            // Focus can move from a normal field to a password in the same window.
            // A previous negative result must never authorize a later screenshot.
            if (task.Wait(700) && foreground == GetForegroundWindow())
                return task.Result is { } id && id != Environment.ProcessId ? id : (int?)null;
            foreground = GetForegroundWindow();
            log.Info("Accessibility did not say in time whether a password is being typed; leaving out the window in front.");
        }
        catch (Exception error)
        {
            log.Info($"Accessibility did not answer: {error.GetBaseException().GetType().Name}; leaving out the window in front.");
        }
        GetWindowThreadProcessId(foreground, out var front);
        return front == 0 || front == (uint)Environment.ProcessId ? null : (int)front;
    }
}
