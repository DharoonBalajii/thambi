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
/// window per monitor that can't be seen (<see cref="MouseCatcher"/>) catches the mouse so the student can
/// circle or underline something without clicking the program underneath. The windows never take focus and
/// are left out of every screenshot (the strokes are drawn into the picture separately, by
/// <see cref="SketchStamper"/>). With Shift held a stroke is a straight line; Escape takes the last one
/// back; two or more carry the numbers they have in the question. When the keys are let go those windows
/// go, and the strokes stay until a few seconds after the answer.
///
/// Most questions are asked without drawing. So the picture of a monitor, 33 MB on a 4K screen, is only made
/// when the mouse button first goes down there. It is kept, hidden, for a minute after the strokes went,
/// for the next question. Only the part that changed is drawn again (<see cref="SketchPaint"/>).
///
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
    private const int MK_SHIFT = 0x0004;
    private const int IDC_CROSS = 32515;
    private static readonly IntPtr TimerId = new(7);
    private static readonly IntPtr KeepTimerId = new(8);
    private static readonly TimeSpan FadeAfter = TimeSpan.FromSeconds(5);
    private const uint KeptMilliseconds = 60_000;

    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);

    /// <summary>One monitor.</summary>
    private sealed class Surface(MonitorInfo monitor)
    {
        public MonitorInfo Monitor { get; } = monitor;
        /// <summary>Only while the talk keys are held.</summary>
        public MouseCatcher? Catcher { get; set; }
        /// <summary>What is shown there, from the first time the button went down.</summary>
        public LayeredWindow? Window { get; set; }
        public SKSurface? Picture { get; set; }

        public List<PointD> Stroke { get; } = [];
        /// <summary>Shift is held: the stroke is the straight line between its ends.</summary>
        public bool IsStraight { get; set; }
        /// <summary>Escape took the stroke back while the button was down: the rest of the drag draws nothing.</summary>
        public bool IsCancelled { get; set; }

        /// <summary>The stroke being drawn has changed.</summary>
        public bool StrokeChanged { get; set; }
        /// <summary>The finished strokes, or their numbers, have changed.</summary>
        public bool SketchesChanged { get; set; }
        /// <summary>What the last drawing covered, so that it can be taken away again.</summary>
        public RectD? StrokeArea { get; set; }
        public RectD? SketchesArea { get; set; }
    }

    private readonly Win32Thread _thread;
    private readonly IScreenEye _eye;
    private readonly IThambiLog _log;
    private readonly Func<bool> _canUseShift;
    private readonly object _gate = new();
    private readonly List<StudentSketch> _sketches = [];
    private long _generation;

    // Only touched on the window thread.
    private readonly List<Surface> _surfaces = [];
    private volatile bool _catching; // also asked by the keyboard hook
    /// <summary>How many strokes the last drawing had. An old one leaves the question by itself.</summary>
    private int _shown;

    /// <param name="canUseShift">False when Shift is one of the keys held to talk.</param>
    public SketchSurface(IScreenEye eye, IThambiLog? log = null, Func<bool>? canUseShift = null)
    {
        _eye = eye;
        _canUseShift = canUseShift ?? (() => true);
        _log = log ?? NullLog.Instance;
        _thread = new Win32Thread("Thambi drawing");
        _thread.Post(() => _thread.MessageHandler = (message, wParam, _) =>
        {
            if (message != WM_TIMER_) return null;
            if (wParam == TimerId) RenderDirty();
            // One last tick can still come after the timer was stopped, and then a new question has begun.
            else if (wParam == KeepTimerId && !_catching) LetAllGo();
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
            KillTimer(_thread.MessageWindow, KeepTimerId);
            try
            {
                var monitors = Monitors.All();
                // One that was unplugged, moved or scaled since the last question.
                foreach (var gone in _surfaces.Where(surface => !monitors.Contains(surface.Monitor)).ToList()) LetGo(gone);
                foreach (var monitor in monitors)
                    if (!_surfaces.Exists(surface => surface.Monitor == monitor)) _surfaces.Add(new Surface(monitor));
                foreach (var surface in _surfaces)
                {
                    surface.Catcher = new MouseCatcher(surface.Monitor.Bounds);
                    Win32Thread.RegisterHandler(surface.Catcher.Handle, (message, wParam, lParam) => OnMouse(surface, message, wParam, lParam));
                }
                _catching = true;
            }
            catch (Exception error)
            {
                _log.Warn($"Drawing surface could not open: {error.GetType().Name}");
                ClearNow();
            }
        });
    }

    /// <summary>Escape while drawing: the stroke being drawn goes, or else the last finished one. False, at
    /// once, when the student is not drawing: then the key means something else.</summary>
    public bool TakeBack()
    {
        if (!_catching) return false;
        _thread.Post(() =>
        {
            if (_surfaces.Find(surface => surface.Stroke.Count > 0) is { } drawing)
            {
                drawing.Stroke.Clear();
                drawing.IsCancelled = true;
                drawing.StrokeChanged = true;
            }
            else
            {
                lock (_gate)
                {
                    if (_sketches.Count == 0) return;
                    _sketches.RemoveAt(_sketches.Count - 1);
                }
                // One that is left alone loses its number, on whichever monitor it is.
                foreach (var surface in _surfaces) surface.SketchesChanged = true;
            }
            RenderDirty();
        });
        return true;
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
        KillTimer(_thread.MessageWindow, TimerId);
        _catching = false;
        LetTheMouseGo();
        bool any;
        lock (_gate) any = _sketches.Count > 0;
        if (!any)
        {
            ClearNow();
            return;
        }
        RenderDirty();
    }

    private void LetTheMouseGo()
    {
        foreach (var surface in _surfaces)
        {
            if (surface.Catcher is not { } catcher) continue;
            surface.Catcher = null;
            Win32Thread.UnregisterHandler(catcher.Handle);
            catcher.Dispose();
        }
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
                surface.IsCancelled = false;
                if (surface.Catcher is { } catcher) SetCapture(catcher.Handle);
                Add(surface, wParam, lParam);
                MakePicture(surface);
                // The only time something moves here is while the button is down.
                SetTimer(_thread.MessageWindow, TimerId, 16, IntPtr.Zero);
                return IntPtr.Zero;
            case WM_MOUSEMOVE when _catching && (wParam.ToInt64() & MK_LBUTTON) != 0:
                Add(surface, wParam, lParam);
                return IntPtr.Zero;
            case WM_LBUTTONUP_ when _catching:
                Add(surface, wParam, lParam);
                FinishAndRest(surface);
                ReleaseCapture();
                return IntPtr.Zero;
            case WM_CAPTURECHANGED:
                FinishAndRest(surface);
                return IntPtr.Zero;
            // Nothing underneath is clicked, and no menu opens, while the keys are held.
            case WM_RBUTTONDOWN or WM_RBUTTONUP_ or WM_MBUTTONDOWN or WM_MBUTTONUP when _catching:
                return IntPtr.Zero;
            default:
                return null;
        }
    }

    private void Add(Surface surface, IntPtr wParam, IntPtr lParam)
    {
        if (surface.IsCancelled) return;
        var wasStraight = surface.IsStraight;
        surface.IsStraight = (wParam.ToInt64() & MK_SHIFT) != 0 && _canUseShift();
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        var point = new PointD(surface.Monitor.Bounds.X + x, surface.Monitor.Bounds.Y + y);
        if (surface.Stroke.Count > 0 && surface.IsStraight == wasStraight)
        {
            var last = surface.Stroke[^1];
            if (Math.Abs(point.X - last.X) + Math.Abs(point.Y - last.Y) < 1.5 * surface.Monitor.Scale) return;
        }
        surface.Stroke.Add(point);
        surface.StrokeChanged = true;
    }

    /// <summary>The student draws on this monitor, so it gets a picture. Without one the strokes are still in
    /// the question, they only aren't seen.</summary>
    private void MakePicture(Surface surface)
    {
        if (surface.Picture is not null) return;
        try
        {
            var bounds = surface.Monitor.Bounds;
            surface.Window ??= new LayeredWindow();
            surface.Picture = surface.Window.OpenPicture((int)bounds.Width, (int)bounds.Height, (int)bounds.X, (int)bounds.Y);
            surface.SketchesChanged = true;
        }
        catch (Exception error) { _log.Warn($"Drawing surface could not open: {error.GetType().Name}"); }
    }

    private void Finish(Surface surface)
    {
        if (surface.Stroke.Count == 0) return;
        // A rough circle or box is kept as a clean one.
        if (ScreenSketchRules.Finished(surface.Stroke, surface.IsStraight) is { } stroke)
        {
            lock (_gate) _sketches.Add(new StudentSketch(stroke, surface.Monitor.Bounds));
            // With the second one the first gets its number too, on whichever monitor it is.
            foreach (var other in _surfaces) other.SketchesChanged = true;
        }
        surface.Stroke.Clear();
        surface.StrokeChanged = true;
    }

    /// <summary>The button is up: the stroke is shown as it is kept, and nothing moves any more.</summary>
    private void FinishAndRest(Surface surface)
    {
        Finish(surface);
        KillTimer(_thread.MessageWindow, TimerId);
        RenderDirty();
    }

    private void RenderDirty()
    {
        if (!_surfaces.Exists(surface => surface.StrokeChanged || surface.SketchesChanged)) return;
        var sketches = ScreenSketchRules.Numbered(Snapshot(), DateTimeOffset.Now);
        var hasOtherSketches = sketches.Count != _shown;
        _shown = sketches.Count;
        foreach (var surface in _surfaces)
        {
            surface.SketchesChanged |= hasOtherSketches;
            try { Render(surface, sketches); }
            catch (Exception error) { _log.Warn($"Drawing surface could not draw: {error.GetType().Name}"); }
        }
    }

    /// <summary>Draws the part of a monitor's picture that has changed, and shows it.</summary>
    private static void Render(Surface surface, IReadOnlyList<StudentSketch> sketches)
    {
        if (surface is not { Window: { } window, Picture: { } picture } || !(surface.StrokeChanged || surface.SketchesChanged)) return;
        var bounds = surface.Monitor.Bounds;
        var width = (float)(3.5 * surface.Monitor.Scale);
        var here = sketches.Where(sketch => sketch.MonitorBounds == bounds).ToList();
        var stroke = surface.IsStraight ? SketchShapes.Straightened(surface.Stroke) : surface.Stroke;

        // Where something was the last time, and where something is now.
        var strokeArea = SketchPaint.StrokeArea(stroke, bounds, width);
        var changed = SketchPaint.Together(surface.StrokeArea, strokeArea);
        if (surface.SketchesChanged)
        {
            var sketchesArea = here.Aggregate((RectD?)null, (area, sketch) => SketchPaint.Together(area, SketchPaint.SketchArea(sketch, width)));
            changed = SketchPaint.Together(changed, SketchPaint.Together(surface.SketchesArea, sketchesArea));
            surface.SketchesArea = sketchesArea;
        }
        surface.StrokeArea = strokeArea;
        (surface.StrokeChanged, surface.SketchesChanged) = (false, false);
        if (SketchPaint.WholePixels(changed, (int)bounds.Width, (int)bounds.Height) is not { } part) return;

        var canvas = picture.Canvas;
        canvas.Save();
        canvas.ClipRect(new SKRect(part.Left, part.Top, part.Right, part.Bottom));
        canvas.Clear(SKColors.Transparent);
        foreach (var sketch in here) Draw(canvas, surface, sketch.Points, width);
        Draw(canvas, surface, stroke, width);
        // The numbers come last, so no stroke crosses one.
        foreach (var sketch in here)
            if (sketch.Number is { } number && SketchPaint.Badge(sketch) is { } badge) SketchStamper.DrawNumber(canvas, number, badge, width);
        canvas.Restore();
        window.ShowPart(part.Left, part.Top, part.Right, part.Bottom);
    }

    private static void Draw(SKCanvas canvas, Surface surface, IReadOnlyList<PointD> points, float width)
    {
        if (points.Count < 2) return;
        using var path = new SKPath();
        path.MoveTo((float)(points[0].X - surface.Monitor.Bounds.X), (float)(points[0].Y - surface.Monitor.Bounds.Y));
        for (var i = 1; i < points.Count; i++) path.LineTo((float)(points[i].X - surface.Monitor.Bounds.X), (float)(points[i].Y - surface.Monitor.Bounds.Y));
        SketchStamper.DrawStroke(canvas, path, width);
    }

    /// <summary>Takes every stroke away. The pictures are emptied and hidden, and go after a minute.</summary>
    private void ClearNow()
    {
        lock (_gate) _sketches.Clear();
        KillTimer(_thread.MessageWindow, TimerId);
        _catching = false;
        LetTheMouseGo();
        foreach (var surface in _surfaces)
        {
            surface.Stroke.Clear();
            (surface.StrokeChanged, surface.SketchesChanged) = (true, true);
        }
        RenderDirty();
        foreach (var surface in _surfaces) surface.Window?.Hide();
        _surfaces.RemoveAll(surface => surface.Window is null);
        if (_surfaces.Count > 0) SetTimer(_thread.MessageWindow, KeepTimerId, KeptMilliseconds, IntPtr.Zero);
    }

    private void LetAllGo()
    {
        KillTimer(_thread.MessageWindow, KeepTimerId);
        foreach (var surface in _surfaces.ToList()) LetGo(surface);
    }

    private void LetGo(Surface surface)
    {
        surface.Picture?.Dispose();
        surface.Window?.Dispose();
        _surfaces.Remove(surface);
    }

    public void Dispose()
    {
        _thread.Post(() =>
        {
            ClearNow();
            LetAllGo();
        });
        _thread.Dispose();
    }
}
