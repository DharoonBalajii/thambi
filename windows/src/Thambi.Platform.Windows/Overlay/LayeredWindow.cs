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
    private POINT _position;

    /// <param name="clickThrough">False for a window that catches the mouse (the "Clear" button).</param>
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
    public bool IsVisible => _visible;

    /// <summary>Shows <paramref name="bitmap"/> with its top-left corner at a physical virtual-screen point.</summary>
    /// <param name="opacity">Of the whole picture, 0 to 1.</param>
    public unsafe void Show(SKBitmap bitmap, int x, int y, double opacity = 1)
    {
        if (bitmap.ColorType != SKColorType.Bgra8888 || bitmap.AlphaType != SKAlphaType.Premul)
            throw new ArgumentException("UpdateLayeredWindow needs premultiplied BGRA", nameof(bitmap));
        EnsureSurface(bitmap.Width, bitmap.Height);

        var source = bitmap.GetPixelSpan();
        var destination = new Span<byte>((void*)_dibBits, _width * _height * 4);
        var rowBytes = _width * 4;
        for (var row = 0; row < _height; row++)
            source.Slice(row * bitmap.RowBytes, rowBytes).CopyTo(destination.Slice(row * rowBytes, rowBytes));

        _position = new POINT(x, y);
        SetOpacity(opacity);
        Appear();
    }

    private void Appear()
    {
        if (_visible) return;
        ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
        Raise();
        _visible = true;
    }

    /// <summary>An empty picture that is drawn straight into the window's own memory, for one as large as a
    /// screen: there is no second copy of it, and only what changes is handed on (<see cref="ShowPart"/>).
    /// Dispose it before the window.</summary>
    public SKSurface OpenPicture(int width, int height, int x, int y)
    {
        ReleaseSurface();   // new memory from Windows is empty
        EnsureSurface(width, height);
        _position = new POINT(x, y);
        return SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), _dibBits, width * 4)
            ?? throw new InvalidOperationException("The picture of a window could not be opened");
    }

    /// <summary>Shows what was drawn into <see cref="OpenPicture"/>. Outside this part nothing has changed.</summary>
    public unsafe void ShowPart(int left, int top, int right, int bottom)
    {
        if (_dib == IntPtr.Zero) return;
        if (_visible)
        {
            var position = _position;
            var size = new SIZE(_width, _height);
            var origin = new POINT(0, 0);
            var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            var part = new RECT { Left = left, Top = top, Right = right, Bottom = bottom };
            var update = new UPDATELAYEREDWINDOWINFO
            {
                cbSize = (uint)sizeof(UPDATELAYEREDWINDOWINFO),
                pptDst = &position,
                psize = &size,
                hdcSrc = _memoryDc,
                pptSrc = &origin,
                pblend = &blend,
                dwFlags = ULW_ALPHA,
                prcDirty = &part,
            };
            if (UpdateLayeredWindowIndirect(_hwnd, ref update)) return;
        }
        // The first time, or when Windows would not take a part: all of it.
        SetOpacity(1);
        Appear();
    }

    /// <summary>The picture it has, more or less see-through. Nothing is drawn again.</summary>
    public void SetOpacity(double opacity)
    {
        if (_dib == IntPtr.Zero) return;
        var size = new SIZE(_width, _height);
        var origin = new POINT(0, 0);
        var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), AlphaFormat = AC_SRC_ALPHA };
        UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref _position, ref size, _memoryDc, ref origin, 0, ref blend, ULW_ALPHA);
    }

    /// <summary>Puts it above everything else, Thambi's own windows too.</summary>
    public void Raise() => SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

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
