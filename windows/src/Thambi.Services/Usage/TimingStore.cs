using System.Diagnostics;
using Thambi.Core;
using Thambi.Core.Usage;
using Thambi.Services.Storage;

namespace Thambi.Services.Usage;

public enum StartStep { Icon, Window }

/// <summary>
/// Measures how long the student waits and keeps the last 200 waits in timings.json
/// (TimingStore.swift): milliseconds and the kind of question, never a word of it, never sent
/// anywhere. The rules are in <see cref="TimingLog"/>. Any thread may report; the file is read and
/// written in order on a background thread, so an answer never waits for the disk.
/// </summary>
/// <param name="processStart">When Windows started this process. Tests pass their own.</param>
public sealed class TimingStore(string path, IThambiLog? log = null, TimeProvider? time = null, Func<DateTimeOffset>? processStart = null) : IQuestionTimes, IDisposable
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Func<DateTimeOffset> _processStart = processStart ?? OwnStart;
    private readonly object _gate = new();
    private readonly QuestionStopwatch _stopwatch = new();
    private Task _last = Task.CompletedTask;
    private bool _isClosed;

    /// <summary>A wait was added, or all of them went. Raised on a background thread.</summary>
    public event Action? Changed;

    /// <summary>In seconds. This clock never goes back, whatever happens to the time of day.</summary>
    private double Clock => _time.GetTimestamp() / (double)_time.TimestampFrequency;

    public void Began(TimedKind kind)
    {
        lock (_gate) _stopwatch.Began(kind, _time.GetUtcNow().ToUnixTimeSeconds(), Clock);
    }

    public void Reached(TimedStep step)
    {
        TimedQuestion? question;
        lock (_gate) question = _stopwatch.Reached(step, Clock);
        if (question is not null) Change(records => records.Adding(question));
    }

    public void Forget()
    {
        lock (_gate) _stopwatch.Forget();
    }

    /// <summary>Counted from the moment Windows started the process, before the first line of Thambi's code.</summary>
    public void StartReached(StartStep step)
    {
        DateTimeOffset began;
        try { began = _processStart(); }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception) { return; }
        if (TimingLog.Milliseconds(0, (_time.GetUtcNow() - began).TotalSeconds) is not { } milliseconds) return;
        var start = new TimedStart(began.ToUnixTimeSeconds(), step == StartStep.Icon ? milliseconds : null, step == StartStep.Window ? milliseconds : null);
        Change(records => records.Adding(start));
    }

    private static DateTimeOffset OwnStart()
    {
        using var process = Process.GetCurrentProcess();
        return process.StartTime;
    }

    public Task<TimingRecords> LoadAsync() => InOrder("read", ReadKept, TimingRecords.Empty);

    /// <summary>Deletes the file. False when it is still there.</summary>
    public Task<bool> ClearAsync() => InOrder("deleted", () =>
    {
        // Delete throws when the folder isn't there yet.
        if (File.Exists(path)) File.Delete(path);
        Changed?.Invoke();
        return true;
    }, false);

    private void Change(Func<TimingRecords, TimingRecords> add) => _ = InOrder("saved", () =>
    {
        DataFiles.Write(path, TimingLog.Write(add(ReadKept())));
        Changed?.Invoke();
        return true;
    }, false);

    private TimingRecords ReadKept()
    {
        if (!File.Exists(path)) return TimingRecords.Empty;
        if (TimingLog.Read(File.ReadAllText(path)) is { } records) return records;
        // Still in its place means it can't be replaced either; an empty list would write over it.
        if (!DataFiles.MoveAside(path, "Waiting times", _log)) throw new IOException("The file of waiting times is in use.");
        return TimingRecords.Empty;
    }

    /// <summary>One thing after the other. A full disk or a locked file costs that one thing, never an answer.</summary>
    private Task<T> InOrder<T>(string done, Func<T> work, T otherwise)
    {
        lock (_gate)
        {
            if (_isClosed) return Task.FromResult(otherwise);
            var next = _last.ContinueWith(_ =>
            {
                try { return work(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    _log.Warn($"Waiting times could not be {done}: {error.GetType().Name}");
                    return otherwise;
                }
            }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
            _last = next;
            return next;
        }
    }

    /// <summary>Waits a moment for what is still being written. Nothing is written after it, so the data folder can be erased.</summary>
    public void Dispose()
    {
        Task last;
        lock (_gate)
        {
            _isClosed = true;
            last = _last;
        }
        Task.WaitAny([last], TimeSpan.FromSeconds(2));
    }
}
