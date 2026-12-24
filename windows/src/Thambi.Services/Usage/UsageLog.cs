using Thambi.Core;
using Thambi.Core.Usage;
using Thambi.Services.Storage;

namespace Thambi.Services.Usage;

/// <summary>
/// Keeps the counts of each answer in usage.jsonl (ThambiUsageLog.swift): one line per answer, never
/// sent anywhere. Everything happens in order on a background thread, so an answer never waits for
/// the disk.
/// </summary>
public sealed class UsageLog(string path, IThambiLog? log = null, Func<DateTimeOffset>? now = null) : IDisposable
{
    /// <summary>Rewritten without its old lines once it passes this size.</summary>
    private const long CompactAfterBytes = 1_000_000;
    /// <summary>Thambi never lets the file grow to this. Such a file is not read.</summary>
    private const long MaximumBytes = 20_000_000;

    private readonly IThambiLog _log = log ?? NullLog.Instance;
    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.Now);
    private readonly object _gate = new();
    private Task _last = Task.CompletedTask;
    private bool _isClosed;

    /// <summary>A line was added, or all of them went. Raised on a background thread.</summary>
    public event Action? Changed;

    public void Record(UsageEvent usage)
    {
        var line = ThambiUsage.Line(usage) + "\n";
        _ = InOrder("saved", () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, line);
            if (new FileInfo(path).Length > CompactAfterBytes) DataFiles.Write(path, string.Concat(ReadKept().Select(e => ThambiUsage.Line(e) + "\n")));
            Changed?.Invoke();
            return true;
        }, false);
    }

    /// <summary>The last <see cref="ThambiUsage.KeptDays"/> days, oldest first.</summary>
    public Task<IReadOnlyList<UsageEvent>> LoadAsync() => InOrder("read", ReadKept, []);

    /// <summary>Deletes the file. False when it is still there.</summary>
    public Task<bool> ClearAsync() => InOrder("deleted", () =>
    {
        // Delete throws when the folder isn't there yet.
        if (File.Exists(path)) File.Delete(path);
        Changed?.Invoke();
        return true;
    }, false);

    /// <summary>Done once everything recorded so far is on the disk.</summary>
    public Task FlushAsync() => InOrder("saved", () => true, true);

    private IReadOnlyList<UsageEvent> ReadKept() =>
        File.Exists(path) && new FileInfo(path).Length < MaximumBytes ? ThambiUsage.Pruned(ThambiUsage.EventsFromLines(File.ReadAllText(path)), _now()) : [];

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
                    _log.Warn($"Usage counts could not be {done}: {error.GetType().Name}");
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
