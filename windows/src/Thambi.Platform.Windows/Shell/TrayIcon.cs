using System.Runtime.InteropServices;
using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Tray;
using Thambi.Platform.Windows.Interop;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Shell;

/// <summary>
/// Thambi's notification-area icon (the Mac's menu-bar item): click to open the study window,
/// right-click for a short menu. Re-adds itself when Explorer restarts. The icon is the mascot
/// drawn in code, so there is no image file to license.
///
/// It knows nothing about what is in the menu: the lines are asked for each time it opens, and how
/// the icon looks each time <see cref="Refresh"/> is called. Both are asked for on the tray's own thread.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = WM_APP + 10;

    private readonly Win32Thread _thread;
    private readonly Func<TrayLook> _look;
    private readonly Func<IReadOnlyList<TrayMenuItem>> _lines;
    private readonly IThambiLog _log;
    private IntPtr _window;
    private uint _taskbarCreatedMessage;

    // Only touched on the tray thread.
    private TrayLook _shown;
    private IntPtr _icon;
    private IntPtr _eyesClosedIcon;

    /// <summary>The icon was clicked.</summary>
    public event Action? OpenRequested;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    public TrayIcon(Func<TrayLook> look, Func<IReadOnlyList<TrayMenuItem>> lines, IThambiLog? log = null)
    {
        _look = look;
        _lines = lines;
        _log = log ?? NullLog.Instance;
        _shown = look();
        _thread = new Win32Thread("Thambi tray");
        _thread.Invoke(() =>
        {
            // A hidden top-level window: menus need a window that can come to the foreground.
            _window = CreateWindowEx(WS_EX_TOOLWINDOW, Win32Thread.WindowClassName, "Thambi tray", WS_POPUP, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
            _icon = CreateMascotIcon(32, eyesClosed: false);
            _eyesClosedIcon = CreateMascotIcon(32, eyesClosed: true);
            Win32Thread.RegisterHandler(_window, OnMessage);
            Add();
            return true;
        });
    }

    private NOTIFYICONDATA Data(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _shown.EyesClosed ? _eyesClosedIcon : _icon,
        szTip = _shown.Tooltip,
        szInfo = "",
        szInfoTitle = "",
    };

    private void Add()
    {
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

    /// <summary>What the icon shows may have changed: the eyes, or the words when the pointer rests on it.</summary>
    public void Refresh() => _thread.Post(() =>
    {
        var look = _look();
        if (look == _shown) return;
        _shown = look;
        var data = Data(NIF_ICON | NIF_TIP);
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    });

    private IntPtr? OnMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            Add(); // Explorer restarted: the icon is gone until it is added again
            return IntPtr.Zero;
        }
        if (message != CallbackMessage) return null;
        switch ((int)lParam)
        {
            case WM_LBUTTONUP:
                OpenRequested?.Invoke();
                break;
            case WM_RBUTTONUP:
            case WM_CONTEXTMENU:
                ShowMenu();
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>Nothing a line does may end the app: this runs inside a call from Windows, where an
    /// error has nobody above it to catch it.</summary>
    private void ShowMenu()
    {
        try { Chosen(TrayMenu.Tidied(_lines()))?.Action?.Invoke(); }
        catch (Exception error) { _log.Warn($"The tray menu failed: {error.GetType().Name}"); }
    }

    /// <summary>Shows the lines and waits for a click; null when the menu was closed without one.</summary>
    private TrayMenuItem? Chosen(IReadOnlyList<TrayMenuItem> lines)
    {
        var menu = CreatePopupMenu();
        try
        {
            // A line's command is its place in the list, counted from 1: 0 means nothing was chosen.
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                if (line.IsSeparator) AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                else AppendMenu(menu, MF_STRING | (line.IsTicked ? MF_CHECKED : 0) | (line.IsEnabled ? 0 : MF_GRAYED), new UIntPtr((uint)index + 1), TrayMenu.MenuText(line.Text));
            }
            GetCursorPos(out var point);
            SetForegroundWindow(_window); // without this the menu does not close when clicking elsewhere
            var command = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, point.X, point.Y, 0, _window, IntPtr.Zero);
            return command > 0 && command <= lines.Count ? lines[command - 1] : null;
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>An HICON with per-pixel alpha from the mascot art.</summary>
    private static unsafe IntPtr CreateMascotIcon(int size, bool eyesClosed)
    {
        var (r, g, b) = Thambi.Core.Design.DesignTokens.Rgb(Thambi.Core.Design.DesignTokens.OverlayCursorBlue);
        using var decoded = SKBitmap.Decode(MascotArt.IconPng(size, new SKColor(r, g, b), eyesClosed));
        using var bgra = decoded.Copy(SKColorType.Bgra8888);
        var header = BITMAPINFOHEADER.TopDown32(size, size);
        var color = CreateDIBSection(IntPtr.Zero, ref header, DIB_RGB_COLORS, out var bits, IntPtr.Zero, 0);
        var pixels = bgra.GetPixelSpan();
        var destination = new Span<byte>((void*)bits, size * size * 4);
        for (var row = 0; row < size; row++) pixels.Slice(row * bgra.RowBytes, size * 4).CopyTo(destination.Slice(row * size * 4, size * 4));
        var mask = CreateBitmap(size, size, 1, 1, IntPtr.Zero);
        var info = new ICONINFO { fIcon = true, hbmColor = color, hbmMask = mask };
        var icon = CreateIconIndirect(ref info);
        DeleteObject(color);
        DeleteObject(mask);
        return icon;
    }

    public void Dispose()
    {
        _thread.Invoke(() =>
        {
            var data = Data(0);
            Shell_NotifyIcon(NIM_DELETE, ref data);
            Win32Thread.UnregisterHandler(_window);
            DestroyWindow(_window);
            if (_icon != IntPtr.Zero) DestroyIcon(_icon);
            if (_eyesClosedIcon != IntPtr.Zero) DestroyIcon(_eyesClosedIcon);
            return true;
        });
        _thread.Dispose();
    }
}
