using System.Runtime.InteropServices;
using SkiaSharp;
using Thambi.Platform.Windows.Interop;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>
/// A click-through, always-on-top, never-focused window that shows one premultiplied BGRA bitmap
/// with per-pixel alpha (UpdateLayeredWindow). It is only as large as what it draws, is left out of
/// every screen capture, and never appears in Alt + Tab or the taskbar. Must be used on the
/// <see cref="Win32Thread"/> that created it.
/// </summary>
internal sealed class LayeredWindow : IDisposable
{
    private readonly IntPtr _hwnd;
    private IntPtr _memoryDc;
    private IntPtr _dib;
    private IntPtr _dibBits;
    private IntPtr _previousObject;
    private int _width;
    private int _height;
    private bool _visible;

    /// <param name="clickThrough">False for a window that catches the mouse (the drawing surface).</param>
    public LayeredWindow(bool clickThrough = true)
    {
        Win32Thread.EnsureWindowClass();
        _hwnd = CreateWindowEx(WS_EX_LAYERED | (clickThrough ? WS_EX_TRANSPARENT : 0) | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
            Win32Thread.WindowClassName, "Thambi overlay", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) throw new InvalidOperationException($"Overlay window could not be created ({Marshal.GetLastWin32Error()})");
        // Our own drawings must never end up in the screenshot sent to the model.
        SetWindowDisplayAffinity(_hwnd, WDA_EXCLUDEFROMCAPTURE);
        _memoryDc = CreateCompatibleDC(IntPtr.Zero);
    }

    public IntPtr Handle => _hwnd;

    /// <summary>Lets the mouse through to what is underneath, or catches it.</summary>
    public void SetClickThrough(bool clickThrough)
    {
        var style = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, clickThrough ? style | WS_EX_TRANSPARENT : style & ~WS_EX_TRANSPARENT);
    }

    /// <summary>Shows <paramref name="bitmap"/> with its top-left corner at a physical virtual-screen point.</summary>
    public unsafe void Show(SKBitmap bitmap, int x, int y)
    {
        if (bitmap.ColorType != SKColorType.Bgra8888 || bitmap.AlphaType != SKAlphaType.Premul)
            throw new ArgumentException("UpdateLayeredWindow needs premultiplied BGRA", nameof(bitmap));
        EnsureSurface(bitmap.Width, bitmap.Height);

        var source = bitmap.GetPixelSpan();
        var destination = new Span<byte>((void*)_dibBits, _width * _height * 4);
        var rowBytes = _width * 4;
        for (var row = 0; row < _height; row++)
            source.Slice(row * bitmap.RowBytes, rowBytes).CopyTo(destination.Slice(row * rowBytes, rowBytes));

        var position = new POINT(x, y);
        var size = new SIZE(_width, _height);
        var origin = new POINT(0, 0);
        var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
        UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref position, ref size, _memoryDc, ref origin, 0, ref blend, ULW_ALPHA);
        if (!_visible)
        {
            ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            _visible = true;
        }
    }

    public bool Move(int x, int y) => _visible &&
        SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    public void Hide()
    {
        if (!_visible) return;
        ShowWindow(_hwnd, SW_HIDE);
        _visible = false;
    }

    private void EnsureSurface(int width, int height)
    {
        if (width == _width && height == _height && _dib != IntPtr.Zero) return;
        ReleaseSurface();
        var header = BITMAPINFOHEADER.TopDown32(width, height);
        _dib = CreateDIBSection(_memoryDc, ref header, DIB_RGB_COLORS, out _dibBits, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero) throw new InvalidOperationException($"CreateDIBSection failed ({Marshal.GetLastWin32Error()})");
        _previousObject = SelectObject(_memoryDc, _dib);
        _width = width;
        _height = height;
    }

    private void ReleaseSurface()
    {
        if (_dib == IntPtr.Zero) return;
        SelectObject(_memoryDc, _previousObject);
        DeleteObject(_dib);
        _dib = IntPtr.Zero;
        _dibBits = IntPtr.Zero;
    }

    public void Dispose()
    {
        ReleaseSurface();
        if (_memoryDc != IntPtr.Zero) DeleteDC(_memoryDc);
        _memoryDc = IntPtr.Zero;
        DestroyWindow(_hwnd);
    }
}
