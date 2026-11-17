using System.Runtime.InteropServices;
using SkiaSharp;
using Thambi.Platform.Windows.Interop;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Shell;

/// <summary>
/// Thambi's notification-area icon (the Mac's menu-bar item): click to open the study window,
/// right-click for a short menu. Re-adds itself when Explorer restarts. The icon is the mascot
/// drawn in code, so there is no image file to license.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = WM_APP + 10;
    private const int OpenCommand = 1;
    private const int QuitCommand = 2;

    private readonly Win32Thread _thread;
    private readonly string _tooltip;
    private IntPtr _window;
    private IntPtr _icon;
    private uint _taskbarCreatedMessage;

    public event Action? OpenRequested;
    public event Action? QuitRequested;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    public TrayIcon(string tooltip)
    {
        _tooltip = tooltip;
        _thread = new Win32Thread("Thambi tray");
        _thread.Invoke(() =>
        {
            // A hidden top-level window: menus need a window that can come to the foreground.
            _window = CreateWindowEx(WS_EX_TOOLWINDOW, Win32Thread.WindowClassName, "Thambi tray", WS_POPUP, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
            _icon = CreateMascotIcon(32);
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
        hIcon = _icon,
        szTip = _tooltip,
        szInfo = "",
        szInfoTitle = "",
    };

    private void Add()
    {
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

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

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, MF_STRING, new UIntPtr(OpenCommand), "Open Thambi");
            AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenu(menu, MF_STRING, new UIntPtr(QuitCommand), "Quit Thambi");
            GetCursorPos(out var point);
            SetForegroundWindow(_window); // without this the menu does not close when clicking elsewhere
            var command = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, point.X, point.Y, 0, _window, IntPtr.Zero);
            if (command == OpenCommand) OpenRequested?.Invoke();
            else if (command == QuitCommand) QuitRequested?.Invoke();
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>An HICON with per-pixel alpha from the mascot art.</summary>
    private static unsafe IntPtr CreateMascotIcon(int size)
    {
        var (r, g, b) = Thambi.Core.Design.DesignTokens.Rgb(Thambi.Core.Design.DesignTokens.OverlayCursorBlue);
        using var decoded = SKBitmap.Decode(MascotArt.IconPng(size, new SKColor(r, g, b)));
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
            return true;
        });
        _thread.Dispose();
    }
}
