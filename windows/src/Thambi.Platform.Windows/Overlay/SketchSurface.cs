using System.Runtime.InteropServices;
using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Privacy;
using Thambi.Core.Sketch;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.Interop;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>
/// Draw while talking (StudentSketchController on the Mac): while the talk keys are held, one
/// almost-clear window per monitor catches the mouse so the student can circle or underline
/// something without clicking the program underneath. The windows never take focus and are left
/// out of every screenshot (the strokes are drawn into the picture separately, by
/// <see cref="SketchStamper"/>). When the keys are let go the windows let the mouse through again
/// and keep showing the strokes until a few seconds after the answer.
/// While "Thambi can see my screen" is off nothing is drawn: there is no picture the strokes could go into.
/// </summary>
public sealed class SketchSurface : IStudentSketches, IDisposable
{
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP_ = 0x0202;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_RBUTTONUP_ = 0x0205;
    private const uint WM_MBUTTONDOWN = 0x0207;
    private const uint WM_MBUTTONUP = 0x0208;
    private const uint WM_SETCURSOR = 0x0020;
    private const uint WM_MOUSEACTIVATE = 0x0021;
    private const uint WM_CAPTURECHANGED = 0x0215;
    private const uint WM_TIMER_ = 0x0113;
    private const int MA_NOACTIVATE = 3;
    private const int MK_LBUTTON = 0x0001;
    private const int IDC_CROSS = 32515;
    private static readonly IntPtr TimerId = new(7);
    private static readonly TimeSpan FadeAfter = TimeSpan.FromSeconds(5);

    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);

    private sealed class Surface(LayeredWindow window, MonitorInfo monitor, SKBitmap bitmap)
    {
        public LayeredWindow Window { get; } = window;
        public MonitorInfo Monitor { get; } = monitor;
        public SKBitmap Bitmap { get; } = bitmap;
        public List<PointD> Stroke { get; } = [];
        public bool Dirty { get; set; } = true;
    }

    private readonly Win32Thread _thread;
    private readonly IScreenEye _eye;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private readonly List<StudentSketch> _sketches = [];
    private long _generation;

    // Only touched on the window thread.
    private readonly List<Surface> _surfaces = [];
    private bool _catching;

    public SketchSurface(IScreenEye eye, IThambiLog? log = null)
    {
        _eye = eye;
        _log = log ?? NullLog.Instance;
        _thread = new Win32Thread("Thambi drawing");
        _thread.Post(() => _thread.MessageHandler = (message, wParam, _) =>
        {
            if (message != WM_TIMER_ || wParam != TimerId) return null;
            RenderDirty();
            return IntPtr.Zero;
        });
    }

    /// <summary>The talk keys went down: the marks from before go, and the mouse draws.</summary>
    public void Begin()
    {
        Interlocked.Increment(ref _generation);
        _thread.Post(() =>
        {
            ClearNow();
            // Asked here, on the drawing thread: Drop (the switch went off) comes through the same queue,
            // so a drawing can't start just after it and stay.
            if (!_eye.IsOpenNow()) return;
            try
            {
                foreach (var monitor in Monitors.All())
                {
                    var width = (int)monitor.Bounds.Width;
                    var height = (int)monitor.Bounds.Height;
                    var surface = new Surface(new LayeredWindow(clickThrough: false), monitor, new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul)));
                    var captured = surface;
                    Win32Thread.RegisterHandler(surface.Window.Handle, (message, wParam, lParam) => OnMouse(captured, message, wParam, lParam));
                    _surfaces.Add(surface);
                }
                _catching = true;
                RenderDirty();
                SetTimer(_thread.MessageWindow, TimerId, 16, IntPtr.Zero);
            }
            catch (Exception error)
            {
                _log.Warn($"Drawing surface could not open: {error.GetType().Name}");
                ClearNow();
            }
        });
    }

    /// <summary>The talk keys came up: a stroke still being drawn is kept, and the mouse goes back to
    /// the page. If no answer follows (nothing was heard), the marks go after two minutes anyway.</summary>
    public void End()
    {
        ClearAfter(ScreenSketchRules.FreshFor);
        _thread.Post(EndOnThread);
    }

    private void EndOnThread()
    {
        if (_surfaces.Count == 0) return;
        ReleaseCapture();
        foreach (var surface in _surfaces) Finish(surface);
        _catching = false;
        bool any;
        lock (_gate) any = _sketches.Count > 0;
        if (!any)
        {
            ClearNow();
            return;
        }
        foreach (var surface in _surfaces)
        {
            surface.Window.SetClickThrough(true);
            surface.Dirty = true;
        }
        RenderDirty();
    }

    /// <summary>The screen was switched off: the marks go at once, and the mouse goes back to the page.</summary>
    public void Drop()
    {
        Interlocked.Increment(ref _generation);
        _thread.Post(ClearNow);
    }

    public IReadOnlyList<StudentSketch> Snapshot()
    {
        lock (_gate) return _sketches.ToArray();
    }

    public void ClearSoon() => ClearAfter(FadeAfter);

    private void ClearAfter(TimeSpan delay)
    {
        var generation = Interlocked.Increment(ref _generation);
        _ = Task.Delay(delay).ContinueWith(_ =>
        {
            if (Interlocked.Read(ref _generation) == generation) _thread.Post(ClearNow);
        }, TaskScheduler.Default);
    }

    private IntPtr? OnMouse(Surface surface, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WM_MOUSEACTIVATE:
                return new IntPtr(MA_NOACTIVATE);
            case WM_SETCURSOR when _catching:
                SetCursor(LoadCursor(IntPtr.Zero, new IntPtr(IDC_CROSS)));
                return new IntPtr(1);
            case WM_LBUTTONDOWN when _catching:
                Finish(surface);
                SetCapture(surface.Window.Handle);
                Add(surface, lParam);
                return IntPtr.Zero;
            case WM_MOUSEMOVE when _catching && (wParam.ToInt64() & MK_LBUTTON) != 0:
                Add(surface, lParam);
                return IntPtr.Zero;
            case WM_LBUTTONUP_ when _catching:
                Add(surface, lParam);
                Finish(surface);
                ReleaseCapture();
                return IntPtr.Zero;
            case WM_CAPTURECHANGED:
                Finish(surface);
                return IntPtr.Zero;
            // Nothing underneath is clicked, and no menu opens, while the keys are held.
            case WM_RBUTTONDOWN or WM_RBUTTONUP_ or WM_MBUTTONDOWN or WM_MBUTTONUP when _catching:
                return IntPtr.Zero;
            default:
                return null;
        }
    }

    private static void Add(Surface surface, IntPtr lParam)
    {
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        var point = new PointD(surface.Monitor.Bounds.X + x, surface.Monitor.Bounds.Y + y);
        if (surface.Stroke.Count > 0)
        {
            var last = surface.Stroke[^1];
            if (Math.Abs(point.X - last.X) + Math.Abs(point.Y - last.Y) < 1.5 * surface.Monitor.Scale) return;
        }
        surface.Stroke.Add(point);
        surface.Dirty = true;
    }

    private void Finish(Surface surface)
    {
        if (surface.Stroke.Count == 0) return;
        // A rough circle or box is kept as a clean one.
        if (ScreenSketchRules.Finished(surface.Stroke) is { } stroke)
        {
            lock (_gate) _sketches.Add(new StudentSketch(stroke, surface.Monitor.Bounds));
        }
        surface.Stroke.Clear();
        surface.Dirty = true;
    }

    private void RenderDirty()
    {
        if (_surfaces.Count == 0) return;
        var sketches = Snapshot();
        foreach (var surface in _surfaces.Where(s => s.Dirty))
        {
            surface.Dirty = false;
            // Almost clear while catching: fully clear pixels would let the clicks fall through.
            surface.Bitmap.Erase(_catching ? new SKColor(0, 0, 0, 1) : SKColors.Transparent);
            using (var canvas = new SKCanvas(surface.Bitmap))
            {
                var width = (float)(3.5 * surface.Monitor.Scale);
                foreach (var sketch in sketches.Where(s => s.MonitorBounds == surface.Monitor.Bounds)) Draw(canvas, surface, sketch.Points, width);
                Draw(canvas, surface, surface.Stroke, width);
            }
            try { surface.Window.Show(surface.Bitmap, (int)surface.Monitor.Bounds.X, (int)surface.Monitor.Bounds.Y); }
            catch (Exception error) { _log.Warn($"Drawing surface could not draw: {error.GetType().Name}"); }
        }
    }

    private static void Draw(SKCanvas canvas, Surface surface, IReadOnlyList<PointD> points, float width)
    {
        if (points.Count < 2) return;
        using var path = new SKPath();
        path.MoveTo((float)(points[0].X - surface.Monitor.Bounds.X), (float)(points[0].Y - surface.Monitor.Bounds.Y));
        for (var i = 1; i < points.Count; i++) path.LineTo((float)(points[i].X - surface.Monitor.Bounds.X), (float)(points[i].Y - surface.Monitor.Bounds.Y));
        SketchStamper.DrawStroke(canvas, path, width);
    }

    private void ClearNow()
    {
        lock (_gate) _sketches.Clear();
        KillTimer(_thread.MessageWindow, TimerId);
        _catching = false;
        foreach (var surface in _surfaces)
        {
            Win32Thread.UnregisterHandler(surface.Window.Handle);
            surface.Window.Hide();
            surface.Window.Dispose();
            surface.Bitmap.Dispose();
        }
        _surfaces.Clear();
    }

    public void Dispose()
    {
        _thread.Post(ClearNow);
        _thread.Dispose();
    }
}
