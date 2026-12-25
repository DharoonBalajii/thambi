using System.Runtime.InteropServices;
using Thambi.Core;
using Thambi.Platform.Windows.Interop;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>
/// A window over one monitor that catches the mouse and can't be seen: all of it has the lowest opacity
/// there is above nothing at all, where the clicks would fall through. No picture is made for it, so it can
/// be opened each time the talk keys go down, whether the student then draws or not. Must be used on the
/// <see cref="Win32Thread"/> that created it, which gets its messages.
/// </summary>
internal sealed class MouseCatcher : IDisposable
{
    public MouseCatcher(RectD area)
    {
        Win32Thread.EnsureWindowClass();
        Handle = CreateWindowEx(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, Win32Thread.WindowClassName, "Thambi drawing", WS_POPUP,
            (int)area.X, (int)area.Y, (int)area.Width, (int)area.Height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new InvalidOperationException($"The window that catches the mouse could not be created ({Marshal.GetLastWin32Error()})");
        SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE);
        if (!SetLayeredWindowAttributes(Handle, 0, 1, LWA_ALPHA))
        {
            var error = Marshal.GetLastWin32Error();
            DestroyWindow(Handle);
            throw new InvalidOperationException($"The window that catches the mouse could not be made clear ({error})");
        }
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        SetWindowPos(Handle, HWND_TOPMOST, (int)area.X, (int)area.Y, (int)area.Width, (int)area.Height, SWP_NOACTIVATE);
    }

    public IntPtr Handle { get; }

    public void Dispose() => DestroyWindow(Handle);
}
