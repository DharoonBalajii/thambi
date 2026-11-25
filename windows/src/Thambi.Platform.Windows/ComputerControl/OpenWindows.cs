using System.Diagnostics;
using System.Runtime.InteropServices;
using Thambi.Core.ComputerControl;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.ComputerControl;

/// <summary>Which program a window belongs to, in the words the safety rules use.</summary>
internal static class OpenWindows
{
    public static string ClassOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        return new string(buffer, 0, Math.Max(0, GetClassName(hwnd, buffer, buffer.Length)));
    }

    public static string TitleOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        return new string(buffer, 0, Math.Max(0, GetWindowText(hwnd, buffer, buffer.Length)));
    }

    public static ControlApp? AppOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out var id);
        if (id == 0) return null;
        if (id == (uint)Environment.ProcessId) return new ControlApp((int)id, "Thambi", "thambi", IsOwn: true);

        var title = TitleOf(hwnd);
        var windowClass = ClassOf(hwnd);
        var path = PathOf(id);
        var process = Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant();
        string? name = null;

        if (process == "applicationframehost")
        {
            // Store apps (Settings, Calculator) live inside a frame that another program owns.
            name = title;
            var frame = id;
            var inner = 0u;
            EnumChildWindows(hwnd, (child, _) =>
            {
                GetWindowThreadProcessId(child, out var childId);
                if (childId == frame || childId == 0) return true;
                inner = childId;
                return false;
            }, IntPtr.Zero);
            if (inner != 0)
            {
                id = inner;
                path = PathOf(inner);
                process = Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant();
            }
        }
        // A console window belongs to whatever runs inside it, so it is known by its kind instead.
        if (windowClass is "ConsoleWindowClass" or "PseudoConsoleWindow") process = "conhost";
        else if (windowClass == "CASCADIA_HOSTING_WINDOW_CLASS") process = "windowsterminal";
        else if (windowClass.Equals("mintty", StringComparison.OrdinalIgnoreCase)) process = "mintty";

        if (process == "explorer")
        {
            // Explorer also owns the desktop, the taskbar and the Run box (in any language).
            name = windowClass switch
            {
                "Progman" or "WorkerW" => "Desktop",
                "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" => "Taskbar",
                "#32770" => "Run",
                _ => "File Explorer",
            };
        }
        if (string.IsNullOrWhiteSpace(name)) name = DescriptionOf(path);
        if (string.IsNullOrWhiteSpace(name)) name = title.Length > 0 ? title : process;
        return new ControlApp((int)id, name!, process, IsElevated: IsElevated(id));
    }

    private static string? PathOf(uint processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally { CloseHandle(handle); }
    }

    private static string? DescriptionOf(string? path)
    {
        if (path is null) return null;
        try { return FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ExternalException) { return null; }
    }

    /// <summary>Runs as administrator while Thambi doesn't, or can't be told: then it is treated as if it does.</summary>
    private static bool IsElevated(uint processId) => !Environment.IsPrivilegedProcess && HasElevatedToken(processId);

    private static bool HasElevatedToken(uint processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero) return true;
        try
        {
            if (!OpenProcessToken(handle, TOKEN_QUERY, out var token)) return true;
            try { return !GetTokenInformation(token, TokenElevation, out var elevated, sizeof(int), out _) || elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>Ordinary windows, front to back.</summary>
    public static IEnumerable<IntPtr> FrontToBack()
    {
        var windows = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) == 0 && TitleOf(hwnd).Length > 0) windows.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return windows;
    }
}
