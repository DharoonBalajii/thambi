using Microsoft.Win32;
using Thambi.Core;
using Thambi.Core.Study;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Platform.Windows.Shell;

/// <summary>
/// The daily reminder on this PC (StudyReminder.swift). Thambi stays in the notification area, so it
/// waits for the time itself (<see cref="StudyReminderTimer"/>) and needs nothing scheduled with
/// Windows: that works the same installed and unpackaged, and what it says is counted when it shows.
/// The other side of it: no reminder while Thambi is not running, and Settings says so.
///
/// Showing it is the app's part: Windows' notifications come with the Windows App SDK.
/// </summary>
public sealed class StudyReminder : IDisposable
{
    private readonly SettingsStore _settings;
    private readonly PracticeStore _practice;
    private readonly PlanStore _plans;
    private readonly FocusTimer _focus;
    private readonly IThambiLog _log;
    private readonly StudyReminderTimer _timer;
    private readonly object _gate = new();
    private (bool On, int Minutes) _asked;
    private bool _isWatching;
    private bool _isDisposed;

    public StudyReminder(SettingsStore settings, PracticeStore practice, PlanStore plans, FocusTimer focus, IThambiLog? log = null)
    {
        _settings = settings;
        _practice = practice;
        _plans = plans;
        _focus = focus;
        _log = log ?? NullLog.Instance;
        _asked = (settings.Current.StudyReminderOn, settings.Current.StudyReminderMinutes);
        _timer = new StudyReminderTimer(Upcoming);
        _timer.Due += Show;
        _settings.Changed += OnSettingsChanged;
        _practice.Changed += LookAgain;
        _plans.Changed += LookAgain;
        // Not on the window's thread: SystemEvents calls back through the thread's own way of
        // waiting for calls, and WinUI's refuses that.
        _ = Task.Run(Watch);
    }

    /// <summary>Time to study. Raised on a background thread.</summary>
    public event Action<StudyReminderNote>? Due;

    private IReadOnlyList<StudyReminderNote> Upcoming(DateTimeOffset now)
    {
        var settings = _settings.Current;
        if (!settings.StudyReminderOn) return [];
        return StudyReminderPlan.Upcoming(_practice.Cards().Select(card => card.Due).ToArray(),
            StudyReminderPlan.OpenTasks(_plans.Plans.Select(plan => (plan.Days, plan.DoneTaskIds))),
            settings.StudyReminderMinutes / 60, settings.StudyReminderMinutes % 60, now);
    }

    private void Show(StudyReminderNote note)
    {
        _log.Info("The daily reminder is due.");
        try { Due?.Invoke(note); }
        catch (Exception error) { _log.Warn($"The daily reminder could not be shown: {error.GetType().Name}"); }
    }

    private void OnSettingsChanged(ThambiSettings settings)
    {
        lock (_gate)
        {
            var asked = (settings.StudyReminderOn, settings.StudyReminderMinutes);
            if (asked == _asked) return;
            _asked = asked;
        }
        LookAgain();
    }

    private void LookAgain()
    {
        try { _timer.LookAgain(); }
        catch (Exception error) { _log.Warn($"The next reminder could not be worked out: {error.GetType().Name}"); }
    }

    private void Watch()
    {
        LookAgain();
        lock (_gate)
        {
            if (_isDisposed) return;
            try
            {
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
                SystemEvents.SessionSwitch += OnSessionSwitch;
                SystemEvents.TimeChanged += OnTimeChanged;
                _isWatching = true;
            }
            catch (Exception error) { _log.Warn($"Waking up is not watched: {error.GetType().Name}"); }
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) TimePassed();
    }

    /// <summary>PCs that only doze say nothing when they wake, but the student signs in again.</summary>
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock) TimePassed();
    }

    /// <summary>The clock was put right, or the student is in another time zone.</summary>
    private void OnTimeChanged(object? sender, EventArgs e)
    {
        TimeZoneInfo.ClearCachedData();
        TimePassed();
    }

    /// <summary>Timers stand still while a PC sleeps: both of Thambi's look at the clock again.</summary>
    private void TimePassed()
    {
        LookAgain();
        _focus.LookAgain();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            if (_isWatching)
            {
                // Static events: they would keep this object, and call it, for as long as the app runs.
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.TimeChanged -= OnTimeChanged;
            }
        }
        _settings.Changed -= OnSettingsChanged;
        _practice.Changed -= LookAgain;
        _plans.Changed -= LookAgain;
        _timer.Dispose();
    }
}
