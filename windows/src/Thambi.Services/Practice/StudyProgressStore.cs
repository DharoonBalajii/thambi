using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Planner;
using Thambi.Core.Sync;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

/// <summary>One day of <see cref="StudyProgressStore.Days"/>.</summary>
public sealed record StudyDayCount(DateOnly Date, int Minutes, int Reviews);

/// <summary>
/// Study days, reviews and focus minutes (StudyProgressStore.swift), in Practice\progress.json on
/// this PC. They leave it only when the student sends them to the phone (Cloud/PhoneSync.cs). The
/// streak counts days in a row with any study, here or on another device of the student.
/// </summary>
public sealed class StudyProgressStore
{
    private sealed class Stored
    {
        public List<string> ActiveDays { get; set; } = [];
        public Dictionary<string, int> ReviewsByDay { get; set; } = [];
        public Dictionary<string, int> MinutesByDay { get; set; } = [];
    }

    private readonly string _file;
    private readonly Func<DateOnly> _today;
    private readonly object _gate = new();
    private readonly IThambiLog _log;
    /// <summary>What was studied on this PC. Only this is saved, and sent.</summary>
    private Stored _own = new();
    private IReadOnlyList<SyncDay> _otherDevices = [];
    /// <summary>Both together: what the pages show.</summary>
    private Stored _data = new();
    /// <summary>The file is there and could not be read. It is moved aside before anything is written.</summary>
    private bool _isFileInTheWay;

    public StudyProgressStore(string practiceDirectory, Func<DateOnly>? today = null, IThambiLog? log = null)
    {
        _file = Path.Combine(practiceDirectory, "progress.json");
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        _log = log ?? NullLog.Instance;
        try
        {
            if (File.Exists(_file)) _own = JsonSerializer.Deserialize<Stored>(DataFiles.ReadText(_file)) ?? new();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            _isFileInTheWay = true;
            _log.Warn($"Study progress could not be read: {error.GetType().Name}");
        }
        // A damaged file can say null for each of them.
        _own = new Stored { ActiveDays = _own.ActiveDays ?? [], ReviewsByDay = _own.ReviewsByDay ?? [], MinutesByDay = _own.MinutesByDay ?? [] };
        _data = Together();
    }

    public event Action? Changed;

    public (int Current, int Longest) Streak { get { lock (_gate) return StudyStreak.Compute(_data.ActiveDays.ToHashSet(), _today()); } }
    public int ReviewsToday { get { lock (_gate) return _data.ReviewsByDay.GetValueOrDefault(StudyDay.Key(_today())); } }
    public int MinutesToday { get { lock (_gate) return _data.MinutesByDay.GetValueOrDefault(StudyDay.Key(_today())); } }

    /// <summary>The last <paramref name="count"/> days, oldest first, today last. A day without study is there with zeros.</summary>
    public IReadOnlyList<StudyDayCount> Days(int count)
    {
        lock (_gate)
        {
            var today = _today();
            return Enumerable.Range(0, Math.Max(count, 1)).Select(offset =>
            {
                var day = today.AddDays(offset - Math.Max(count, 1) + 1);
                var key = StudyDay.Key(day);
                return new StudyDayCount(day, Math.Max(0, _data.MinutesByDay.GetValueOrDefault(key)), Math.Max(0, _data.ReviewsByDay.GetValueOrDefault(key)));
            }).ToArray();
        }
    }

    public void RecordReview() => Record(_data => _data.ReviewsByDay, 1);

    public void RecordFocus(int minutes)
    {
        if (minutes > 0) Record(_data => _data.MinutesByDay, minutes);
    }

    /// <summary>Reviews and focus minutes of this PC alone, by day.</summary>
    public (IReadOnlyDictionary<string, int> Reviews, IReadOnlyDictionary<string, int> Minutes) OwnDays
    {
        get { lock (_gate) return (new Dictionary<string, int>(_own.ReviewsByDay), new Dictionary<string, int>(_own.MinutesByDay)); }
    }

    /// <summary>Study days of the student's phone and other computers. They are shown with this PC's own, and never saved or sent as its own.</summary>
    public void ShowOtherDevices(IReadOnlyCollection<SyncDay> days)
    {
        lock (_gate)
        {
            if (days.Count == _otherDevices.Count && days.ToHashSet().SetEquals(_otherDevices)) return;
            _otherDevices = days.ToArray();
            _data = Together();
        }
        Changed?.Invoke();
    }

    private Stored Together()
    {
        var all = new Stored { ActiveDays = [.. _own.ActiveDays], ReviewsByDay = new(_own.ReviewsByDay), MinutesByDay = new(_own.MinutesByDay) };
        foreach (var day in _otherDevices.Where(day => day.IsActive))
        {
            if (!all.ActiveDays.Contains(day.Day)) all.ActiveDays.Add(day.Day);
            all.ReviewsByDay[day.Day] = all.ReviewsByDay.GetValueOrDefault(day.Day) + day.Reviews;
            all.MinutesByDay[day.Day] = all.MinutesByDay.GetValueOrDefault(day.Day) + day.Minutes;
        }
        return all;
    }

    private void Record(Func<Stored, Dictionary<string, int>> counts, int amount)
    {
        lock (_gate)
        {
            var today = StudyDay.Key(_today());
            var map = counts(_own);
            map[today] = map.GetValueOrDefault(today) + amount;
            if (!_own.ActiveDays.Contains(today)) _own.ActiveDays.Add(today);
            _data = Together();
            if (_isFileInTheWay && !DataFiles.MoveAside(_file, "Study progress", _log)) throw new IOException("The old file is still in the way");
            _isFileInTheWay = false;
            DataFiles.Write(_file, JsonSerializer.Serialize(_own));
        }
        Changed?.Invoke();
    }
}

/// <summary>One focus session at a time: a countdown that, when it ends, adds its minutes to today.</summary>
public sealed class FocusTimer(StudyProgressStore progress, TimeProvider? clock = null) : IDisposable
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private ITimer? _timer;
    /// <summary>Counts the sessions, so a timer of one that was stopped can't end the next.</summary>
    private int _session;

    public event Action? Changed;
    /// <summary>The countdown came to its end by itself, with its minutes. Not raised by <see cref="Stop"/>.</summary>
    public event Action<int>? Finished;

    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? EndsAt { get; private set; }
    public string? Subject { get; private set; }
    public int Minutes { get; private set; } = 25;
    public int? LastFinishedMinutes { get; private set; }
    public bool IsRunning => EndsAt is not null;

    public int RemainingSeconds => EndsAt is { } end ? Math.Max(0, (int)Math.Ceiling((end - _clock.GetLocalNow()).TotalSeconds)) : 0;

    public void Start(int minutes, string? subject)
    {
        lock (_gate)
        {
            _timer?.Dispose();
            var session = ++_session;
            Minutes = Math.Clamp(minutes, 1, 240);
            Subject = subject;
            StartedAt = _clock.GetLocalNow();
            EndsAt = StartedAt.Value.AddMinutes(Minutes);
            LastFinishedMinutes = null;
            _timer = _clock.CreateTimer(_ => Finish(session), null, TimeSpan.FromMinutes(Minutes), Timeout.InfiniteTimeSpan);
        }
        Changed?.Invoke();
    }

    /// <summary>Stopping early still counts the whole minutes spent.</summary>
    public void Stop()
    {
        DateTimeOffset start;
        lock (_gate)
        {
            if (StartedAt is not { } started) return;
            start = started;
            Reset();
        }
        Count((int)(_clock.GetLocalNow() - start).TotalMinutes);
        Changed?.Invoke();
    }

    /// <summary>After the PC slept: a timer stands still while it does, the clock does not.</summary>
    public void LookAgain()
    {
        int session;
        lock (_gate)
        {
            if (EndsAt is not { } end || end > _clock.GetLocalNow()) return;
            session = _session;
        }
        Finish(session);
    }

    private void Finish(int session)
    {
        int minutes;
        lock (_gate)
        {
            if (session != _session || EndsAt is null) return;
            minutes = Minutes;
            Reset();
            LastFinishedMinutes = minutes;
        }
        Count(minutes);
        Changed?.Invoke();
        Finished?.Invoke(minutes);
    }

    /// <summary>A disk that is full must not end the app from a timer. The minutes are counted all the
    /// same and are saved with the next ones.</summary>
    private void Count(int minutes)
    {
        try { progress.RecordFocus(minutes); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Call with <see cref="_gate"/> held.</summary>
    private void Reset()
    {
        _timer?.Dispose();
        _timer = null;
        StartedAt = null;
        EndsAt = null;
        Subject = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _session++;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
