using Thambi.Core.Study;

namespace Thambi.Services.Practice;

/// <summary>
/// Waits for the next daily reminder. Thambi runs in the notification area anyway, so it keeps one
/// timer set to the next reminder of <see cref="StudyReminderPlan"/>, and nothing in between.
/// <see cref="LookAgain"/> is called when a card, a plan or a setting changed, and when the PC woke
/// up: timers stand still while it sleeps. A reminder slept through shows on waking, the same day only.
/// </summary>
/// <param name="upcoming">The reminders after a moment, soonest first; none while they are off.</param>
public sealed class StudyReminderTimer(Func<DateTimeOffset, IReadOnlyList<StudyReminderNote>> upcoming, TimeProvider? clock = null) : IDisposable
{
    /// <summary>With nothing due in the days the plan looks at, when to look again.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(StudyReminderPlan.DaysAhead - 1);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private ITimer? _timer;
    private DateTimeOffset? _next;
    private int _look;
    private bool _isDisposed;

    /// <summary>It is time. Raised on a background thread, with what is due now.</summary>
    public event Action<StudyReminderNote>? Due;

    /// <summary>When the next one shows; null when nothing is due in the coming days or reminders are off.</summary>
    public DateTimeOffset? Next { get { lock (_gate) return _next; } }

    public void LookAgain()
    {
        var now = _clock.GetLocalNow();
        DateTimeOffset? passed = null;
        int look;
        lock (_gate)
        {
            if (_isDisposed) return;
            look = ++_look;
            if (_next is { } at && at <= now)
            {
                _next = null; // taken: a second look at the same moment does not show it again
                passed = at;
            }
        }
        // Outside the lock: this reads the cards and the plans.
        if (passed is { } time && time.Date == now.Date)
        {
            // Worked out now, not when the timer was set: cards reviewed since don't count.
            foreach (var note in upcoming(time.AddTicks(-1)))
                if (note.At == time) Due?.Invoke(note);
        }
        var following = upcoming(now);
        lock (_gate)
        {
            if (_isDisposed || look != _look) return; // a later look knows better
            _next = following.Count > 0 ? following[0].At : null;
            var wait = _next is { } next ? next - now + TimeSpan.FromMilliseconds(50) : LongestWait;
            _timer?.Dispose();
            _timer = _clock.CreateTimer(_ => LookAgain(), null, wait, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
