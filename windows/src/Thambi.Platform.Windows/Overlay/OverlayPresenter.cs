using System.Diagnostics;
using System.Runtime.InteropServices;
using Thambi.Core;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.Interop;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>The marks that can be saved as a picture just now, and how to paint them.</summary>
public sealed record MarksToSave(IReadOnlyList<MarkedScreen> Screens, MarkOptions Options, bool IncreaseContrast);

/// <summary>
/// Thambi on screen (the Mac's OverlayWindow): the buddy that rides next to the mouse pointer,
/// flies to what it is talking about, points with an arrow and a label, draws marks, and flies back.
/// What the marks do is decided by <see cref="MarkController"/>, and <see cref="MarkWindows"/> shows them.
/// Everything runs on its own <see cref="Win32Thread"/>. There is a clock of up to 60 ticks a second only
/// while something moves (<see cref="Tick"/>); otherwise the next tick is set for when a mark is due
/// to go, or the mouse wakes the buddy. Frames are drawn by the portable <see cref="OverlayRenderer"/>
/// at each monitor's own scale. Its eyes are closed while "Thambi can see my screen" is off.
/// </summary>
public sealed class OverlayPresenter : IOverlayPresenter, IDisposable
{
    private const double FlightSeconds = 0.55;
    private const uint FrameMilliseconds = 16;
    /// <summary>How long the clock goes on after the mouse has stopped.</summary>
    private const double StillAfter = 0.2;
    /// <summary>A touch, or another program, can move the pointer without the mouse: a look now and then is enough for that.</summary>
    private const double LookAgainAfter = 1;
    /// <summary>He waits beside the last mark this long before he goes home.</summary>
    private const double WaitsBesideMark = 1.5;
    private static readonly PointD CursorOffset = new(22, 20); // logical units right of and below the pointer
    private static readonly IntPtr ClockId = new(1);
    private static readonly IntPtr FrontPageId = new(2);

    private readonly Win32Thread _thread;
    private readonly IThambiLog _log;
    private readonly Func<bool> _areEyesClosed;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    // State: only touched on the overlay thread.
    private readonly MarkController _marks = new(MarkPainter.LabelRect);
    private readonly MarkWindows _markWindows;
    private readonly FrontPageWatch _frontPage;
    private readonly MonitorMemory _monitors = new();
    private LayeredWindow? _buddyWindow;
    private BuddyStatus _status = BuddyStatus.Idle;
    private double _statusSince;
    private double _level;
    private Flight? _flight;
    private (PointerScene Scene, MonitorInfo Monitor, double Since)? _pointing;
    /// <summary>Where he was when he left for the mark he draws (<see cref="MarkController.Drawing"/>), in that monitor's logical units.</summary>
    private (PointD From, double At) _takeoff;
    private double? _goesHomeAt;
    private string? _lastBuddyFrameKey;
    private bool _reduceMotion;
    private bool _increaseContrast;
    private bool _visible = true;
    private PointD _cursor;
    private double _cursorMovedAt = double.NegativeInfinity;
    private bool _hearsTheMouse;
    /// <summary>What the clock is set to, in milliseconds. 0 while it is off.</summary>
    private uint _clock;
    private bool _isLookingAtFrontPage;
    private bool _hasFailed;

    // Asked from other threads.
    private volatile bool _isShowingMarks;
    private volatile bool _canSaveMarks;
    private volatile bool _followsPageKeys;

    private sealed record Flight(PointD From, Func<PointD> To, double Start, Action OnArrival);

    /// <param name="areEyesClosed">Asked for every frame, so it must answer from memory.</param>
    public OverlayPresenter(IThambiLog? log = null, Func<bool>? areEyesClosed = null)
    {
        _log = log ?? NullLog.Instance;
        _areEyesClosed = areEyesClosed ?? (() => false);
        _markWindows = new MarkWindows(_marks, ClearMarks);
        _frontPage = new FrontPageWatch(LookAtFrontPageSoon);
        _thread = new Win32Thread("Thambi overlay");
        Do(() =>
        {
            _thread.MessageHandler = OnMessage;
            _buddyWindow = new LayeredWindow();
            // News for every window (another scale, animations switched off) only reaches real ones.
            Win32Thread.RegisterHandler(_buddyWindow.Handle, OnNews);
            ReadWindowsSettings();
            RAWINPUTDEVICE[] mouse = [new RAWINPUTDEVICE { usUsagePage = HID_USAGE_PAGE_GENERIC, usUsage = HID_USAGE_GENERIC_MOUSE, dwFlags = RIDEV_INPUTSINK, hwndTarget = _thread.MessageWindow }];
            _hearsTheMouse = RegisterRawInputDevices(mouse, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        });
    }

    private double Now => _stopwatch.Elapsed.TotalSeconds;

    /// <summary>Runs something on the overlay's thread, then draws what has changed. One failed change must not
    /// end the overlay, and nothing may be thrown into Windows.</summary>
    private void Do(Action change) => _thread.Post(() =>
    {
        try { change(); }
        catch (Exception error) { _log.Warn($"Overlay change failed: {error.GetType().Name}"); }
        Tick();
    });

    private void ReadWindowsSettings()
    {
        _reduceMotion = Monitors.ReduceMotion();
        _increaseContrast = Monitors.IncreaseContrast();
        _monitors.Forget();
    }

    // ------------------------------------------------------------------ what the app tells it

    /// <summary>Shows or hides the resting buddy next to the pointer (Settings → Show Thambi).</summary>
    public void SetVisible(bool visible) => Do(() =>
    {
        _visible = visible;
        _lastBuddyFrameKey = null;
    });

    /// <summary>Settings, "Highlighting".</summary>
    public void SetMarkOptions(MarkOptions options) => Do(() => _marks.OptionsChanged(options, Now));

    /// <summary>"Thambi can see my screen" was switched: his eyes open or close.</summary>
    public void EyesChanged() => Do(() => _lastBuddyFrameKey = null);

    public void SetStatus(BuddyStatus status) => Do(() =>
    {
        if (_status == status) return;
        _status = status;
        _statusSince = Now;
        if (status != BuddyStatus.Listening) _level = 0;
    });

    public void SetListeningLevel(double level) => Do(() => _level = Math.Clamp(level, 0, 1));

    public void PointAt(ResolvedPointTarget target, ScreenCapture capture) => Do(() =>
    {
        var monitor = new MonitorInfo(IntPtr.Zero, capture.MonitorBounds, capture.Scale, "");
        var scene = PointerScene.For(target.LocalPoint, target.Label, capture.LogicalSize, target.LayoutMap);
        var destination = monitor.ToPhysical(scene.Buddy);
        FlyFrom(BuddyPlace(), () => destination, () => _pointing = (scene, monitor, Now));
    });

    public void ReturnToCursor() => Do(() =>
    {
        // He finishes the mark he is drawing, and waits a moment beside it.
        if (_marks.Drawing is { } drawing) _goesHomeAt = Math.Max(Now, drawing.RestsFrom + WaitsBesideMark);
        else if (_pointing is not null || _flight is not null) FlyHome(BuddyPlace());
    });

    // ------------------------------------------------------------------ marks

    public bool IsShowingMarks => _isShowingMarks;
    /// <summary>There are marks on the screen that belong to a picture still in memory.</summary>
    public bool CanSaveMarks => _canSaveMarks;
    /// <summary>The keys that turn a slideshow's page matter just now. Answers at once, from any thread.</summary>
    public bool FollowsPageKeys => _followsPageKeys;

    public MarkPage? PageInFront() => FrontPage.Now();

    public Task<string?> MarksForQuestionAsync(IReadOnlyList<ScreenCapture> captures, IReadOnlyList<ScreenBusynessMap?> maps, MarkPage? page, bool looksAgain = false)
    {
        var note = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(() =>
        {
            try
            {
                ReadWindowsSettings();
                // Switched off while the question was on its way: no picture is kept.
                var isClosed = _areEyesClosed();
                ChangeMarks(() => note.TrySetResult(_marks.QuestionAsked(isClosed ? [] : captures, isClosed ? [] : maps, page, Now, looksAgain)));
            }
            finally { note.TrySetResult(null); } // the question goes on without the line
        });
        return note.Task;
    }

    public void ExpectMarks(int count) => Do(() => _marks.Expects(count));

    public void ShowMark(ScreenMark mark, ScreenBusynessMap? layoutMap, bool withBuddy) => Do(() =>
    {
        if (_areEyesClosed()) return;
        var place = BuddyPlace();
        var from = MarkWindows.MonitorOf(mark.Monitor, mark.ScreenSize).ToLocal(place);
        var now = Now;
        if (_marks.Show(mark, layoutMap, withBuddy ? from : null, _reduceMotion, now) != MarkOutcome.Drawn || _marks.Drawing?.Id != mark.Id) return;
        // He is on his way to this one, wherever he was going.
        _takeoff = (from, now);
        _flight = null;
        _pointing = null;
        _goesHomeAt = null;
    });

    public void AnswerEnded() => Do(() => ChangeMarks(() => _marks.AnswerEnded(Now)));
    public void AnswerStopped() => Do(() => ChangeMarks(() => _marks.AnswerStopped(Now)));
    public void AnswerInterrupted() => Do(() => ChangeMarks(() => _marks.AnswerInterrupted(Now)));

    public void ClearMarks() => Do(() =>
    {
        ChangeMarks(() => _marks.Clear(Now));
        // The student switched "Thambi can see my screen" off: nothing that came from looking stays.
        if (_areEyesClosed()) _marks.ForgetPictures();
    });

    /// <summary>A key that turns the page of a slideshow was pressed. Only in a window that fills a monitor,
    /// and not while something is typed there: anywhere else it is an ordinary key.</summary>
    public async Task PageKeyPressedAsync()
    {
        if (FrontPage.Now() is not { FillsAScreen: true }) return;
        if (await FrontPage.IsTakingTextAsync().ConfigureAwait(false) != false) return;
        Do(() => _marks.PageTurned(Now));
    }

    /// <summary>The question's pictures with the marks that are on them now, for "Save as picture". The screen
    /// is not looked at again.</summary>
    public Task<MarksToSave> MarksToSaveAsync()
    {
        var found = new TaskCompletionSource<MarksToSave>(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(() =>
        {
            try { found.TrySetResult(new MarksToSave(_marks.MarkedScreens(), _marks.Options, _increaseContrast)); }
            finally { found.TrySetResult(new MarksToSave([], MarkOptions.Usual, false)); }
        });
        return found.Task;
    }

    /// <summary>He was drawing and now has nothing left to draw (stopped, cleared, asked something new): he flies home from where he is.</summary>
    private void ChangeMarks(Action change)
    {
        var place = _marks.Drawing is null ? (PointD?)null : BuddyPlace();
        change();
        if (place is { } from && _marks.Drawing is null) FlyHome(from);
    }

    // ------------------------------------------------------------------ the window in front

    private void LookAtFrontPageSoon()
    {
        // A window that is dragged tells of every step. One look a moment later is enough for all of them.
        if (_isLookingAtFrontPage) return;
        _isLookingAtFrontPage = SetTimer(_thread.MessageWindow, FrontPageId, 100, IntPtr.Zero) != IntPtr.Zero;
    }

    private void LookAtFrontPage()
    {
        KillTimer(_thread.MessageWindow, FrontPageId);
        _isLookingAtFrontPage = false;
        Do(() =>
        {
            if (!_frontPage.IsOn) return;
            _frontPage.FollowFrontWindow();
            if (FrontPage.Now() is { } page) _marks.PageIs(page, Now);
        });
    }

    // ------------------------------------------------------------------ where he is

    private void FlyFrom(PointD from, Func<PointD> to, Action onArrival)
    {
        _marks.BuddyIsDone();
        _goesHomeAt = null;
        _pointing = null;
        _flight = null;
        if (_reduceMotion) onArrival();
        else _flight = new Flight(from, to, Now, onArrival);
    }

    private void FlyHome(PointD from) => FlyFrom(from, CursorAnchor, () => { });

    private PointD CursorAnchor()
    {
        var cursor = Monitors.CursorPosition();
        var scale = _monitors.At(cursor)?.Scale ?? 1;
        return new PointD(cursor.X + CursorOffset.X * scale, cursor.Y + CursorOffset.Y * scale);
    }

    /// <summary>The middle of his head, in physical pixels.</summary>
    private PointD BuddyPlace()
    {
        if (_marks.Drawing is { } drawing && _marks.Marks.FirstOrDefault(shown => shown.Mark.Id == drawing.Id) is { } shown)
            return MarkWindows.MonitorOf(drawing.Monitor, shown.Mark.ScreenSize).ToPhysical(drawing.BuddyAt(Now, _takeoff.From, _takeoff.At));
        if (_flight is { } flight)
            return Easing.Lerp(flight.From, flight.To(), Easing.InOutCubic(Math.Clamp((Now - flight.Start) / FlightSeconds, 0, 1)));
        if (_pointing is { } pointing) return pointing.Monitor.ToPhysical(pointing.Scene.Buddy);
        return CursorAnchor();
    }

    /// <summary>He stands beside the pointer and goes where it goes.</summary>
    private bool RidesThePointer => _marks.Drawing is null && _flight is null && _pointing is null && (_visible || _status != BuddyStatus.Idle);

    // ------------------------------------------------------------------ the clock

    private IntPtr? OnMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WM_TIMER when wParam == ClockId:
                Tick();
                return IntPtr.Zero;
            case WM_TIMER when wParam == FrontPageId:
                LookAtFrontPage();
                return IntPtr.Zero;
            case WM_INPUT:
                // The mouse moved. What it did is not read; it only wakes the buddy beside it.
                if (_clock != FrameMilliseconds && RidesThePointer) Tick();
                return null; // Windows wants to clean up after it
            default:
                return null;
        }
    }

    private IntPtr? OnNews(uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message is WM_SETTINGCHANGE or WM_DISPLAYCHANGE or WM_DPICHANGED)
        {
            Do(() =>
            {
                ReadWindowsSettings();
                _lastBuddyFrameKey = null;
            });
            if (_frontPage.IsOn) LookAtFrontPageSoon(); // other monitors are another page
        }
        return null;
    }

    /// <summary>Does what is due, draws what has changed, and decides when to look again.</summary>
    private void Tick()
    {
        var now = Now;
        try
        {
            ChangeMarks(() => _marks.Advance(now));
            // His mark went while he was at it (another window came to the front), or he has waited beside it long enough.
            if (_marks.Drawing is { } drawing && (_goesHomeAt <= now || !_marks.Marks.Any(shown => shown.Mark.Id == drawing.Id && !shown.IsLeaving))) FlyHome(BuddyPlace());
            if (_flight is { } flight && now - flight.Start >= FlightSeconds)
            {
                _flight = null;
                flight.OnArrival();
            }
            if (Monitors.CursorPosition() is var cursor && cursor != _cursor)
            {
                _cursor = cursor;
                _cursorMovedAt = now;
            }
            DrawBuddy(now);
            if (_markWindows.Draw(now, _increaseContrast))
            {
                _markWindows.Raise();
                _buddyWindow?.Raise();
                _markWindows.RaiseChip();
            }
            _hasFailed = false;
        }
        catch (Exception error)
        {
            // Said once, not sixty times a second.
            if (!_hasFailed) _log.Warn($"Overlay frame failed: {error.GetType().Name}");
            _hasFailed = true;
        }
        _isShowingMarks = _marks.IsShowing;
        _canSaveMarks = _marks.HasPicture;
        _followsPageKeys = _marks.FollowsPageKeys;
        if (_marks.FollowsFrontPage) _frontPage.Start();
        else _frontPage.Stop();
        SetClock(NextTick(now) - now);
    }

    /// <summary>When something moves again by itself: now, later, or never (then only news brings the next tick).</summary>
    private double NextTick(double now)
    {
        var next = Math.Min(_marks.NextChange(now) ?? double.PositiveInfinity, _goesHomeAt ?? double.PositiveInfinity);
        if (_flight is not null || (_marks.Drawing is { } drawing && now < drawing.RestsFrom)) return now;
        if (!_reduceMotion && _status is BuddyStatus.Listening or BuddyStatus.Thinking) return now;
        if (_pointing is { } pointing && !OverlayFrame.PointerIsStill(now - pointing.Since, _reduceMotion)) return now;
        if (!RidesThePointer) return next;
        return !_hearsTheMouse || now - _cursorMovedAt < StillAfter ? now : Math.Min(next, now + LookAgainAfter);
    }

    private void SetClock(double seconds)
    {
        var milliseconds = double.IsPositiveInfinity(seconds) ? 0 : (uint)Math.Clamp(Math.Ceiling(seconds * 1000), FrameMilliseconds, 60_000);
        // A clock that is running for the frames goes on running.
        if (milliseconds == _clock && milliseconds is 0 or FrameMilliseconds) return;
        if (milliseconds == 0) KillTimer(_thread.MessageWindow, ClockId);
        else SetTimer(_thread.MessageWindow, ClockId, milliseconds, IntPtr.Zero);
        _clock = milliseconds;
    }

    // ------------------------------------------------------------------ drawing him

    private void DrawBuddy(double now)
    {
        if (_buddyWindow is null) return;
        // Hidden next to the pointer, but it still flies out, points and draws while answering.
        if (!_visible && _pointing is null && _flight is null && _marks.Drawing is null && _status == BuddyStatus.Idle)
        {
            _buddyWindow.Hide();
            _lastBuddyFrameKey = null;
            return;
        }
        var physical = BuddyPlace();
        var monitor = _pointing?.Monitor ?? _monitors.At(physical);
        if (monitor is null) return;

        var local = monitor.ToLocal(physical);
        var pointer = _flight is null ? _pointing?.Scene : null;
        var pointerTime = _pointing is { } pointing ? now - pointing.Since : 0;
        var animating = !_reduceMotion && (_status is BuddyStatus.Thinking or BuddyStatus.Listening || (pointer is not null && !OverlayFrame.PointerIsStill(pointerTime, _reduceMotion)));
        var eyesClosed = _areEyesClosed();
        var key = $"{physical.X:F1},{physical.Y:F1}|{monitor.Scale}|{_status}|{(pointer is null ? "" : "p")}|{animating}|{_level:F2}|{eyesClosed}|{_reduceMotion}";
        if (!animating && key == _lastBuddyFrameKey) return;
        _lastBuddyFrameKey = key;

        var region = OverlayFrame.RegionFor(local, pointer);
        var frame = new OverlayFrame
        {
            Region = region,
            Scale = monitor.Scale,
            Buddy = local,
            Status = _status,
            ListeningLevel = _level,
            EyesClosed = eyesClosed,
            Pointer = pointer,
            PointerTime = pointerTime,
            AnimationTime = now - _statusSince,
            ReduceMotion = _reduceMotion,
        };
        using var bitmap = OverlayRenderer.Render(frame);
        var origin = monitor.ToPhysical(new PointD(region.X, region.Y));
        _buddyWindow.Show(bitmap, (int)Math.Round(origin.X), (int)Math.Round(origin.Y));
    }

    public void Dispose()
    {
        _thread.Post(() =>
        {
            KillTimer(_thread.MessageWindow, ClockId);
            KillTimer(_thread.MessageWindow, FrontPageId);
            _frontPage.Dispose();
            _markWindows.Dispose();
            if (_buddyWindow is null) return;
            Win32Thread.UnregisterHandler(_buddyWindow.Handle);
            _buddyWindow.Dispose();
            _buddyWindow = null;
        });
        _thread.Dispose();
    }
}
