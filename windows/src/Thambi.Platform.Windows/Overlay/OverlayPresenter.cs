using System.Diagnostics;
using Thambi.Core;
using Thambi.Core.Pointing;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.Interop;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>
/// Thambi on screen (the Mac's OverlayWindow): the buddy that rides next to the mouse pointer,
/// flies to what it is talking about, points with an arrow and a label, draws boxes, underlines
/// and circles, and flies back. Everything runs on its own <see cref="Win32Thread"/> at up to 60
/// frames a second and only redraws when something changed. Frames are drawn by the portable
/// <see cref="OverlayRenderer"/> at each monitor's own scale.
/// Its eyes are closed while "Thambi can see my screen" is off.
/// </summary>
public sealed class OverlayPresenter : IOverlayPresenter, IDisposable
{
    private const double FlightSeconds = 0.55;
    private static readonly PointD CursorOffset = new(22, 20); // logical units right of and below the pointer
    private static readonly IntPtr TimerId = new(1);

    private readonly Win32Thread _thread;
    private readonly IThambiLog _log;
    private readonly Func<bool> _areEyesClosed;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private LayeredWindow? _buddyWindow;
    private readonly Dictionary<RectD, LayeredWindow> _markWindows = [];

    // State: only touched on the overlay thread.
    private BuddyStatus _status = BuddyStatus.Idle;
    private double _statusSince;
    private double _level;
    private Flight? _flight;
    private (PointerScene Scene, MonitorInfo Monitor)? _pointing;
    private readonly List<(ScreenMark Mark, MonitorInfo Monitor)> _marks = [];
    private bool _marksDirty;
    private string? _lastBuddyFrameKey;
    private bool _reduceMotion;
    private bool _visible = true;

    private sealed record Flight(PointD From, Func<PointD> To, double Start, Action OnArrival);

    /// <param name="areEyesClosed">Asked for every frame, so it must answer from memory.</param>
    public OverlayPresenter(IThambiLog? log = null, Func<bool>? areEyesClosed = null)
    {
        _log = log ?? NullLog.Instance;
        _areEyesClosed = areEyesClosed ?? (() => false);
        _thread = new Win32Thread("Thambi overlay");
        _thread.Post(() =>
        {
            _buddyWindow = new LayeredWindow();
            _reduceMotion = Monitors.ReduceMotion();
            _thread.MessageHandler = OnMessage;
            SetTimer(_thread.MessageWindow, TimerId, 16, IntPtr.Zero);
        });
    }

    /// <summary>Shows or hides the resting buddy next to the pointer (Settings → Show Thambi).</summary>
    public void SetVisible(bool visible) => _thread.Post(() =>
    {
        _visible = visible;
        _lastBuddyFrameKey = null;
    });

    public void SetStatus(BuddyStatus status) => _thread.Post(() =>
    {
        if (_status == status) return;
        _status = status;
        _statusSince = Now;
        if (status != BuddyStatus.Listening) _level = 0;
    });

    public void SetListeningLevel(double level) => _thread.Post(() => _level = Math.Clamp(level, 0, 1));

    public void PointAt(ResolvedPointTarget target, ScreenCapture capture) => _thread.Post(() =>
    {
        var monitor = new MonitorInfo(IntPtr.Zero, capture.MonitorBounds, capture.Scale, "");
        var scene = PointerScene.For(target.LocalPoint, target.Label, capture.LogicalSize, target.LayoutMap);
        var destination = monitor.ToPhysical(scene.Buddy);
        _pointing = null;
        StartFlight(() => destination, () => _pointing = (scene, monitor));
    });

    public void ShowMark(ScreenMark mark, ScreenCapture capture) => _thread.Post(() =>
    {
        _marks.Add((mark, new MonitorInfo(IntPtr.Zero, capture.MonitorBounds, capture.Scale, "")));
        _marksDirty = true;
    });

    public void ClearMarks() => _thread.Post(() =>
    {
        if (_marks.Count == 0) return;
        _marks.Clear();
        _marksDirty = true;
    });

    public void ReturnToCursor() => _thread.Post(() =>
    {
        if (_pointing is null && _flight is null) return;
        _pointing = null;
        StartFlight(CursorAnchor, () => { });
    });

    private double Now => _clock.Elapsed.TotalSeconds;

    private void StartFlight(Func<PointD> to, Action onArrival)
    {
        var from = CurrentBuddyPhysical();
        if (_reduceMotion)
        {
            _flight = null;
            onArrival();
            return;
        }
        _flight = new Flight(from, to, Now, onArrival);
    }

    private static PointD CursorAnchor()
    {
        var cursor = Monitors.CursorPosition();
        var scale = Monitors.At(cursor)?.Scale ?? 1;
        return new PointD(cursor.X + CursorOffset.X * scale, cursor.Y + CursorOffset.Y * scale);
    }

    private PointD CurrentBuddyPhysical()
    {
        if (_flight is { } flight)
        {
            var t = Math.Clamp((Now - flight.Start) / FlightSeconds, 0, 1);
            return Easing.Lerp(flight.From, flight.To(), Easing.InOutCubic(t));
        }
        if (_pointing is { } pointing) return pointing.Monitor.ToPhysical(pointing.Scene.Buddy);
        return CursorAnchor();
    }

    private IntPtr? OnMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WM_TIMER when wParam == TimerId:
                try { Tick(); }
                catch (Exception error) { _log.Warn($"Overlay frame failed: {error.GetType().Name}"); }
                return IntPtr.Zero;
            default:
                return null;
        }
    }

    private void Tick()
    {
        if (_flight is { } flight && Now - flight.Start >= FlightSeconds)
        {
            _flight = null;
            flight.OnArrival();
        }
        DrawBuddy();
        if (_marksDirty) DrawMarks();
    }

    private void DrawBuddy()
    {
        if (_buddyWindow is null) return;
        // Hidden next to the pointer, but it still flies out and points while answering.
        if (!_visible && _pointing is null && _flight is null && _status == BuddyStatus.Idle)
        {
            _buddyWindow.Hide();
            _lastBuddyFrameKey = null;
            return;
        }
        var physical = CurrentBuddyPhysical();
        var monitor = _pointing?.Monitor ?? Monitors.At(physical);
        if (monitor is null) return;

        var local = monitor.ToLocal(physical);
        var pointer = _flight is null ? _pointing?.Scene : null;
        var animating = _flight is not null || (!_reduceMotion && _status is BuddyStatus.Thinking or BuddyStatus.Listening);
        var eyesClosed = _areEyesClosed();
        var key = $"{physical.X:F1},{physical.Y:F1}|{monitor.Scale}|{_status}|{(pointer is null ? "" : "p")}|{_level:F2}|{eyesClosed}";
        if (!animating && key == _lastBuddyFrameKey) return;
        _lastBuddyFrameKey = key;

        var region = OverlayFrame.RegionFor(local, pointer, []);
        var frame = new OverlayFrame
        {
            Region = region,
            Scale = monitor.Scale,
            Buddy = local,
            Status = _status,
            ListeningLevel = _level,
            EyesClosed = eyesClosed,
            Pointer = pointer,
            AnimationTime = Now - _statusSince,
            ReduceMotion = _reduceMotion,
        };
        using var bitmap = OverlayRenderer.Render(frame);
        var origin = monitor.ToPhysical(new PointD(region.X, region.Y));
        _buddyWindow.Show(bitmap, (int)Math.Round(origin.X), (int)Math.Round(origin.Y));
    }

    private void DrawMarks()
    {
        _marksDirty = false;
        var byMonitor = _marks.GroupBy(m => m.Monitor.Bounds).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (bounds, window) in _markWindows.ToList())
        {
            if (byMonitor.ContainsKey(bounds)) continue;
            window.Hide();
        }
        foreach (var (bounds, marks) in byMonitor)
        {
            if (!_markWindows.TryGetValue(bounds, out var window)) _markWindows[bounds] = window = new LayeredWindow();
            var monitor = marks[0].Monitor;
            var region = OverlayFrame.RegionFor(null, null, marks.Select(m => m.Mark));
            using var bitmap = OverlayRenderer.Render(new OverlayFrame
            {
                Region = region,
                Scale = monitor.Scale,
                Marks = marks.Select(m => m.Mark).ToList(),
                ReduceMotion = _reduceMotion,
            });
            var origin = monitor.ToPhysical(new PointD(region.X, region.Y));
            window.Show(bitmap, (int)Math.Round(origin.X), (int)Math.Round(origin.Y));
        }
    }

    public void Dispose()
    {
        _thread.Post(() =>
        {
            KillTimer(_thread.MessageWindow, TimerId);
            _buddyWindow?.Dispose();
            foreach (var window in _markWindows.Values) window.Dispose();
            _markWindows.Clear();
        });
        _thread.Dispose();
    }
}
