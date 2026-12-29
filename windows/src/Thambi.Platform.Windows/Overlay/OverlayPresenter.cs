using System.Diagnostics;
using System.Windows.Automation;
using Thambi.Services.Storage;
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
/// </summary>
public sealed class OverlayPresenter : IOverlayPresenter, IDisposable
{
    private const double RevealSeconds = 0.20;
    private static readonly PointD CursorOffset = new(22, 20); // logical units right of and below the pointer
    private static readonly IntPtr TimerId = new(1);

    private readonly Win32Thread _thread;
    private readonly IThambiLog _log;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private LayeredWindow? _buddyWindow;
    private readonly Dictionary<RectD, LayeredWindow> _markWindows = [];

    // State: only touched on the overlay thread.
    private BuddyStatus _status = BuddyStatus.Idle;
    private double _statusSince;
    private double _level;
    private double _displayLevel;
    private double _lastTick;
    private PointD? _idleCursor;
    private double _nextMonitorCheck;
    private double _landedAt;
    private Flight? _flight;
    private (PointerScene Scene, MonitorInfo Monitor)? _pointing;
    private readonly List<(ScreenMark Mark, MonitorInfo Monitor, double Since)> _marks = [];
    private bool _marksDirty;
    private (int X, int Y, double Scale, BuddyStatus Status, int Level, PointerScene? Pointer)? _lastFrame;
    private bool _reduceMotion;
    private bool _visible = true;
    private bool _numberSteps;
    private bool _snap;
    private bool _lowPower;
    private int _step;
    private Task<RectD?>? _lookup;

    private sealed record Flight(PointD From, Func<PointD> To, double Start, double Duration, Action OnArrival);

    public OverlayPresenter(IThambiLog? log = null)
    {
        _log = log ?? NullLog.Instance;
        _thread = new Win32Thread("Thambi overlay");
        _thread.Post(() =>
        {
            _buddyWindow = new LayeredWindow();
            _reduceMotion = Monitors.ReduceMotion() || _lowPower;
            _thread.MessageHandler = OnMessage;
            SetTimer(_thread.MessageWindow, TimerId, 16, IntPtr.Zero);
        });
    }

    /// <summary>Shows or hides the resting buddy next to the pointer (Settings → Show Thambi).</summary>
    public void Configure(ThambiSettings settings) => _thread.Post(() =>
    {
        _visible = settings.ShowBuddy;
        _snap = settings.SnapToControls;
        _numberSteps = settings.NumberSteps;
        _lowPower = settings.LowPower;
        _reduceMotion = Monitors.ReduceMotion() || _lowPower;
        SetTimer(_thread.MessageWindow, TimerId, _lowPower ? 40u : 16u, IntPtr.Zero);
        _lastFrame = null;
    });

    public void SetStatus(BuddyStatus status) => _thread.Post(() =>
    {
        if (_status == status) return;
        _status = status;
        if (status == BuddyStatus.Idle) _step = 0;
        _statusSince = Now;
        if (status != BuddyStatus.Listening) _level = 0;
    });

    public void SetListeningLevel(double level) => _thread.Post(() => _level = Math.Clamp(level, 0, 1));

    public void PointAt(ResolvedPointTarget target, ScreenCapture capture) => Aim(target, capture, true);
    public void PointExactlyAt(ResolvedPointTarget target, ScreenCapture capture) => Aim(target, capture, false);

    private static RectD? ControlAt(MonitorInfo monitor, PointD target, SizeD size)
    {
        try
        {
            var p = monitor.ToPhysical(target);
            var element = AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y));
            if (element is null) return null;
            var info = element.Current;
            if (info.IsPassword || info.IsOffscreen || info.ProcessId == Environment.ProcessId) return null;
            var type = info.ControlType;
            if (type != ControlType.Button && type != ControlType.CheckBox && type != ControlType.RadioButton &&
                type != ControlType.MenuItem && type != ControlType.TabItem) return null;
            var r = info.BoundingRectangle;
            if (r.IsEmpty) return null;
            var start = monitor.ToLocal(new PointD(r.X, r.Y));
            return PointerScene.NearbyControl(target, new RectD(start.X, start.Y, r.Width / monitor.Scale, r.Height / monitor.Scale), size);
        }
        catch (Exception) { return null; } // An inaccessible or closed window leaves the original point intact.
    }

    private void Aim(ResolvedPointTarget target, ScreenCapture capture, bool teaching) => _thread.Post(() =>
    {
        var monitor = new MonitorInfo(IntPtr.Zero, capture.MonitorBounds, capture.Scale, "");
        var size = capture.LogicalSize;
        var label = teaching && _numberSteps ? $"{++_step}  {target.Label}".Trim() : target.Label;
        var scene = PointerScene.For(target.LocalPoint, label, size, target.LayoutMap);
        // Only use a result ready by landing. Never block animation or queue multiple UIA calls.
        Task<RectD?>? lookup = null;
        if (teaching && _snap && !_lowPower && !_reduceMotion && _lookup is not { IsCompleted: false })
            lookup = _lookup = Task.Run(() => ControlAt(monitor, target.LocalPoint, size));
        var destination = monitor.ToPhysical(scene.Buddy);
        StartFlight(() => destination, () =>
        {
            if (_snap && lookup is { IsCompletedSuccessfully: true, Result: { } ring })
            {
                var (tail, head) = TargetArrowLayout.ArrowEndpoints(ring.Center, scene.Buddy);
                scene = scene with { FocusRing = ring, Target = ring.Center, ArrowTail = tail, ArrowHead = head };
            }
            _pointing = (scene, monitor);
            _landedAt = Now;
        });
    });

    public void ShowMark(ScreenMark mark, ScreenCapture capture) => _thread.Post(() =>
    {
        _marks.Add((mark, new MonitorInfo(IntPtr.Zero, capture.MonitorBounds, capture.Scale, ""), Now));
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
        StartFlight(CursorAnchor, () => { });
    });

    private double Now => _clock.Elapsed.TotalSeconds;

    private void StartFlight(Func<PointD> to, Action onArrival)
    {
        // Sample before clearing the old target, including when a flight is interrupted.
        var from = CurrentBuddyPhysical();
        _pointing = null;
        _lastFrame = null;
        _reduceMotion = Monitors.ReduceMotion() || _lowPower;
        if (_reduceMotion)
        {
            _flight = null;
            onArrival();
            return;
        }
        var duration = Easing.FlightSeconds(from, to(), Monitors.At(from)?.Scale ?? 1);
        _flight = new Flight(from, to, Now, duration, onArrival);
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
            return Easing.FlightPosition(flight.From, flight.To(), (Now - flight.Start) / flight.Duration);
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
        var now = Now;
        var elapsed = now - _lastTick;
        _lastTick = now;
        // Fast attack, softer release. Use elapsed time so skipped ticks don't change the response.
        _displayLevel = _reduceMotion || _status != BuddyStatus.Listening ? 0 :
            _displayLevel + (_level - _displayLevel) * (1 - Math.Exp(-elapsed / (_level > _displayLevel ? 0.035 : 0.12)));
        if (_flight is { } flight && now - flight.Start >= flight.Duration)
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
            _lastFrame = null;
            return;
        }
        if (_status == BuddyStatus.Idle && _flight is null && _pointing is null)
        {
            var cursor = Monitors.CursorPosition();
            if (_lastFrame is { Status: BuddyStatus.Idle, Pointer: null } && cursor == _idleCursor && Now < _nextMonitorCheck) return;
            _idleCursor = cursor;
            _nextMonitorCheck = Now + 0.5;
        }
        else _idleCursor = null;
        var physical = CurrentBuddyPhysical();
        var monitor = _pointing?.Monitor ?? Monitors.At(physical);
        if (monitor is null) return;

        var local = monitor.ToLocal(physical);
        var pointer = _flight is null ? _pointing?.Scene : null;
        var reveal = pointer is null || _reduceMotion ? 1 : Math.Clamp((Now - _landedAt) / RevealSeconds, 0, 1);
        var animating = reveal < 1 || (!_reduceMotion && _status == BuddyStatus.Thinking);
        var region = OverlayFrame.RegionFor(local, pointer, []);
        var origin = monitor.ToPhysical(new PointD(region.X, region.Y));
        var x = (int)Math.Round(origin.X);
        var y = (int)Math.Round(origin.Y);
        var level = (int)Math.Round(_displayLevel * 1000);
        var key = (x, y, monitor.Scale, _status, level, pointer);
        if (!animating && _lastFrame is { } previous)
        {
            if (previous == key) return;
            // A moving cursor or a flight changes only the position of a static face.
            // Reuse the layered window's pixels until the artwork or DPI changes.
            if (pointer is null && previous.Pointer is null && previous.Scale == monitor.Scale &&
                previous.Status == _status && previous.Level == level && _buddyWindow.Move(x, y))
            {
                _lastFrame = key;
                return;
            }
        }
        var frame = new OverlayFrame
        {
            Region = region,
            Scale = monitor.Scale,
            Buddy = local,
            Status = _status,
            ListeningLevel = _reduceMotion ? 0.10 : _displayLevel,
            PointerProgress = reveal,
            Pointer = pointer,
            AnimationTime = Now - _statusSince,
            ReduceMotion = _reduceMotion,
        };
        using var bitmap = OverlayRenderer.Render(frame);
        _buddyWindow.Show(bitmap, x, y);
        _lastFrame = animating ? null : key;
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
            var screen = new SizeD(bounds.Width / monitor.Scale, bounds.Height / monitor.Scale);
            // Bound animation work on large multi-mark regions. One 4K surface per tick is costly.
            var now = Now;
            var area = OverlayFrame.RegionFor(null, null, marks.Select(m => m.Mark));
            var animate = !_reduceMotion && area.Width * area.Height * monitor.Scale * monitor.Scale <= 1_500_000;
            var placed = OverlayFrame.LayoutMarks(marks.Select(m => m.Mark with
            {
                Progress = animate ? Easing.InOutCubic((now - m.Since) / 0.28) : 1
            }).ToList(), screen);
            if (placed.Any(mark => mark.Progress < 1)) _marksDirty = true;
            var region = OverlayFrame.RegionFor(null, null, placed);
            using var bitmap = OverlayRenderer.Render(new OverlayFrame
            {
                Region = region,
                Scale = monitor.Scale,
                Marks = placed,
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
