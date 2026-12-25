using Thambi.Core;
using Thambi.Core.Library;

namespace Thambi.Services.Library;

/// <summary>How an import ended, for the page.</summary>
/// <param name="WithoutText">Titles of photos and scans in which nothing could be read.</param>
/// <param name="LeftOutText">What to say about files that were not looked at, or null.</param>
public sealed record ImportReport(int Added, IReadOnlyList<string> WithoutText, IReadOnlyList<(string File, string Reason)> NotAdded, int OtherFiles, string? LeftOutText, bool WasStopped)
{
    /// <summary>"Added 12 files. 2 couldn't be added."</summary>
    public string Title
    {
        get
        {
            if (Added == 0 && NotAdded.Count == 0 && !WasStopped) return "There is nothing in it that Thambi can read.";
            var added = Added switch { 0 => "Nothing was added.", 1 => "Added 1 file.", _ => $"Added {Added} files." };
            if (WasStopped) added = Added == 0 ? "Stopped. Nothing was added." : $"Stopped. {added}";
            return NotAdded.Count == 0 ? added : $"{added} {NotAdded.Count} couldn't be added.";
        }
    }

    /// <summary>One line for each thing the student may want to do something about.</summary>
    public IReadOnlyList<string> Details
    {
        get
        {
            var lines = NotAdded.Select(failed => $"{failed.File}: {failed.Reason}").ToList();
            lines.AddRange(WithoutText.Select(title => $"{title}: added, but no text could be read in it. Read it with AI from its menu."));
            if (LeftOutText is not null) lines.Add(LeftOutText);
            if (OtherFiles > 0) lines.Add(OtherFiles == 1 ? "1 other file is no study material and was skipped." : $"{OtherFiles} other files are no study material and were skipped.");
            return lines;
        }
    }
}

/// <summary>
/// Adding files and folders to the library. It belongs to the app and not to the page, so it goes on
/// while the student looks at another page. One import at a time.
/// </summary>
public sealed class LibraryImport(StudyLibraryStore library, IThambiLog? log = null)
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;
    private readonly object _gate = new();
    private CancellationTokenSource? _stop;

    /// <summary>May come from any thread.</summary>
    public event Action? Changed;

    public bool IsRunning { get { lock (_gate) return _stop is not null; } }

    /// <summary>Null while the folders are being looked through.</summary>
    public ImportProgress? Progress { get; private set; }

    /// <summary>How the last import ended, until it is dismissed or the next one starts.</summary>
    public ImportReport? Last { get; private set; }

    /// <summary>False when another import is running. Never throws.</summary>
    public async Task<bool> AddAsync(IReadOnlyList<string> paths, string? subject)
    {
        using var stop = new CancellationTokenSource();
        lock (_gate)
        {
            if (_stop is not null) return false;
            _stop = stop;
            (Progress, Last) = (null, null);
        }
        Changed?.Invoke();
        ImportReport? report = null;
        try
        {
            var found = await Task.Run(() => ImportSelection.Of(paths, subject, library.Materials, stop.Token), stop.Token).ConfigureAwait(false);
            var result = await library.AddAsync(found.Files, new Reporter(this), stop.Token).ConfigureAwait(false);
            report = new ImportReport(result.Added.Count, result.WithoutText.Select(material => material.Title).ToArray(), [.. found.NotAdded, .. result.Failed],
                found.OtherFiles, found.LeftOutText, result.WasStopped);
        }
        catch (OperationCanceledException) { report = new ImportReport(0, [], [], 0, null, WasStopped: true); }
        catch (Exception error)
        {
            _log.Warn($"An import failed: {error.GetType().Name}");
            report = new ImportReport(0, [], [("The files", "they couldn't be read. Try again, or add fewer at a time")], 0, null, WasStopped: false);
        }
        finally
        {
            lock (_gate)
            {
                _stop = null;
                (Progress, Last) = (null, report);
            }
            Changed?.Invoke();
        }
        return true;
    }

    /// <summary>What was added until now is kept.</summary>
    public void Stop()
    {
        CancellationTokenSource? stop;
        lock (_gate) stop = _stop;
        try { stop?.Cancel(); }
        catch (ObjectDisposedException) { /* it just finished */ }
    }

    public void DismissLast()
    {
        lock (_gate) Last = null;
        Changed?.Invoke();
    }

    /// <summary>Not Progress&lt;T&gt;: that one reports late, also after the end.</summary>
    private sealed class Reporter(LibraryImport import) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value)
        {
            lock (import._gate) if (import._stop is not null) import.Progress = value;
            import.Changed?.Invoke();
        }
    }
}
