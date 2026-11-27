using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Planner;

namespace Thambi.Services.Practice;

/// <summary>
/// Study days, reviews and focus minutes (StudyProgressStore.swift), in Practice\progress.json on
/// this PC only. The streak counts days in a row with any study.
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
    private Stored _data = new();

    public StudyProgressStore(string practiceDirectory, Func<DateOnly>? today = null, IThambiLog? log = null)
    {
        _file = Path.Combine(practiceDirectory, "progress.json");
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        try
        {
            if (File.Exists(_file)) _data = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_file)) ?? new();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            (log ?? NullLog.Instance).Warn($"Study progress could not be read: {error.GetType().Name}");
        }
    }

    public event Action? Changed;

    public (int Current, int Longest) Streak { get { lock (_gate) return StudyStreak.Compute(_data.ActiveDays.ToHashSet(), _today()); } }
    public int ReviewsToday { get { lock (_gate) return _data.ReviewsByDay.GetValueOrDefault(StudyDay.Key(_today())); } }
    public int MinutesToday { get { lock (_gate) return _data.MinutesByDay.GetValueOrDefault(StudyDay.Key(_today())); } }

    public void RecordReview() => Record(_data => _data.ReviewsByDay, 1);

    public void RecordFocus(int minutes)
    {
        if (minutes > 0) Record(_data => _data.MinutesByDay, minutes);
    }

    private void Record(Func<Stored, Dictionary<string, int>> counts, int amount)
    {
        lock (_gate)
        {
            var today = StudyDay.Key(_today());
            var map = counts(_data);
            map[today] = map.GetValueOrDefault(today) + amount;
            if (!_data.ActiveDays.Contains(today)) _data.ActiveDays.Add(today);
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temporary = _file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_data));
            File.Move(temporary, _file, overwrite: true);
        }
        Changed?.Invoke();
    }
}

/// <summary>One focus session at a time: a countdown that, when it ends, adds its minutes to today.</summary>
public sealed class FocusTimer(StudyProgressStore progress, TimeProvider? clock = null) : IDisposable
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private ITimer? _timer;

    public event Action? Changed;

    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? EndsAt { get; private set; }
    public string? Subject { get; private set; }
    public int Minutes { get; private set; } = 25;
    public int? LastFinishedMinutes { get; private set; }
    public bool IsRunning => EndsAt is not null;

    public int RemainingSeconds => EndsAt is { } end ? Math.Max(0, (int)Math.Ceiling((end - _clock.GetLocalNow()).TotalSeconds)) : 0;

    public void Start(int minutes, string? subject)
    {
        _timer?.Dispose();
        Minutes = Math.Clamp(minutes, 1, 240);
        Subject = subject;
        StartedAt = _clock.GetLocalNow();
        EndsAt = StartedAt.Value.AddMinutes(Minutes);
        LastFinishedMinutes = null;
        _timer = _clock.CreateTimer(_ => Finish(), null, TimeSpan.FromMinutes(Minutes), Timeout.InfiniteTimeSpan);
        Changed?.Invoke();
    }

    /// <summary>Stopping early still counts the whole minutes spent.</summary>
    public void Stop()
    {
        if (StartedAt is { } start) progress.RecordFocus((int)(_clock.GetLocalNow() - start).TotalMinutes);
        Reset();
    }

    private void Finish()
    {
        progress.RecordFocus(Minutes);
        var finished = Minutes;
        Reset();
        LastFinishedMinutes = finished;
        Changed?.Invoke();
    }

    private void Reset()
    {
        _timer?.Dispose();
        _timer = null;
        StartedAt = null;
        EndsAt = null;
        Subject = null;
        Changed?.Invoke();
    }

    public void Dispose() => _timer?.Dispose();
}
