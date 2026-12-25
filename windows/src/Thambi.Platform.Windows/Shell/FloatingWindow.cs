using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Shell;

/// <summary>Makes a window that floats over other apps: never takes the keyboard, not in Alt + Tab, left out of screenshots.</summary>
public static class FloatingWindow
{
    public static void Prepare(IntPtr hwnd)
    {
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        LeaveOutOfPictures(hwnd);
    }

    /// <summary>Only that: for a window the student types in, or finds with Alt + Tab.</summary>
    public static void LeaveOutOfPictures(IntPtr hwnd) => SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);

    public static (int X, int Y) PointerPosition() => GetCursorPos(out var point) ? (point.X, point.Y) : (0, 0);
}
