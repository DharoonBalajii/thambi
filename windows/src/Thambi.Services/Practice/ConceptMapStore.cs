using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Drawing;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

/// <summary>
/// Draws the concept map of a subject and keeps it (ConceptMapStore.swift): ConceptMaps\, one file a
/// subject, in the Mac's format. Drawing it is one question of the day; opening it again is free.
/// </summary>
public sealed class ConceptMapStore : IDisposable
{
    public const string CouldNotSave = "The map couldn't be saved on this PC, so it is only here until Thambi closes. Check there is free space.";

    /// <summary>How long each part of a new map stands before the next one comes.</summary>
    private static readonly TimeSpan PartTime = TimeSpan.FromSeconds(1.4);

    private readonly string _directory;
    private readonly IAnswerModel _model;
    private readonly StudyLibraryStore _library;
    private readonly PracticeStore _practice;
    private readonly DrawingBoard _drawings;
    private readonly Func<bool> _showsAllAtOnce;
    private readonly IThambiLog _log;
    private readonly Func<bool, string> _language;
    private readonly Func<TimeSpan, Task> _delay;
    private readonly object _gate = new();
    /// <summary>The text of the drawing, by subject.</summary>
    private readonly Dictionary<string, string> _maps = new(StringComparer.Ordinal);
    private CancellationTokenSource? _stop;
    private bool _isDisposed;

    private sealed class StoredConceptMap
    {
        public string? Subject { get; set; }
        public string? Source { get; set; }
        public double MadeAt { get; set; }
    }

    /// <param name="showsAllAtOnce">Windows' animations are off: a new map is there whole, and does not build up.</param>
    /// <param name="language">What is added to a prompt about the language of the reply (see <see cref="PracticeStore"/>).</param>
    /// <param name="delay">Tests pass their own; the app passes null.</param>
    public ConceptMapStore(string directory, IAnswerModel model, StudyLibraryStore library, PracticeStore practice, DrawingBoard drawings,
        Func<bool>? showsAllAtOnce = null, IThambiLog? log = null, Func<bool, string>? language = null, Func<TimeSpan, Task>? delay = null)
    {
        _directory = directory;
        _model = model;
        _library = library;
        _practice = practice;
        _drawings = drawings;
        _showsAllAtOnce = showsAllAtOnce ?? (() => false);
        _log = log ?? NullLog.Instance;
        _language = language ?? AnswerLanguage.Instruction;
        _delay = delay ?? Task.Delay;
        Load();
    }

    /// <summary>A map was begun, is there, or could not be made. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>The subject whose map is being drawn, or null. One at a time.</summary>
    public string? SubjectBeingDrawn { get; private set; }

    /// <summary>Why the last map could not be drawn or opened, for the student, or null.</summary>
    public string? ErrorText { get; private set; }

    /// <summary>A map is kept, so <see cref="Open"/> shows it for free.</summary>
    public bool HasMap(string subject) { lock (_gate) return _maps.ContainsKey(subject); }

    /// <summary>A map needs text to be drawn from.</summary>
    public bool CanDraw(string subject) => _library.Materials.Any(material => material.Subject == subject && material.PassageCount > 0);

    /// <summary>Shows the kept map in the drawing window. Asks nothing.</summary>
    public void Open(string subject)
    {
        string? source;
        lock (_gate) source = _maps.GetValueOrDefault(subject);
        var drawing = source is null ? null : ConceptMap.FromKept(source);
        lock (_gate)
        {
            // Damaged: the page offers to draw it again, and says that this is a question.
            if (drawing is null) _maps.Remove(subject);
            ErrorText = drawing is null ? $"The kept map of {subject} can't be read any more. You can draw it again." : null;
        }
        if (drawing is not null) _drawings.Show(drawing, buildsUp: false);
        Changed?.Invoke();
    }

    /// <summary>One question. The map that is kept already stays until the new one is there. Never throws; <see cref="ErrorText"/> says what went wrong.</summary>
    public async Task DrawAsync(string subject)
    {
        CancellationTokenSource stop;
        lock (_gate)
        {
            if (_isDisposed || SubjectBeingDrawn is not null) return;
            (SubjectBeingDrawn, ErrorText) = (subject, null);
            _stop = stop = new CancellationTokenSource();
        }
        Changed?.Invoke();
        string? problem = null;
        // Choosing the passages goes through thousands of them, so not on the page's thread.
        try { problem = await Task.Run(() => MakeAsync(subject, stop.Token)).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* the student pressed Stop */ }
        catch (Exception error)
        {
            _log.Warn($"A concept map could not be drawn: {error.GetType().Name}");
            problem = StudyAi.FriendlyError(error);
        }
        lock (_gate) (_stop, SubjectBeingDrawn, ErrorText) = (null, null, problem);
        Changed?.Invoke();
    }

    /// <returns>What to say to the student, or null.</returns>
    private async Task<string?> MakeAsync(string subject, CancellationToken cancellationToken)
    {
        var sources = _practice.PracticeSources(subject, null, ConceptMap.PassageCount, (ulong)Random.Shared.NextInt64());
        if (sources.Count == 0) return $"There is too little text in {subject} to draw a map from. Add notes or a textbook first.";
        var reply = await StudyAi.CompleteAsync(_model, ConceptMap.SystemPrompt + _language(false), PracticeRules.SourcesBlock(sources),
            ConceptMap.Prompt(subject), ConceptMap.MaximumOutputTokens, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (ConceptMap.Read(reply.Text) is not { Source: { } source } drawing) return ConceptMap.Unreadable;
        var isKept = Keep(subject, source);
        _ = ShowPartByPartAsync(drawing);
        return isKept ? null : CouldNotSave;
    }

    /// <summary>For a drawing the voice doesn't talk about: it builds up by itself, until it is whole or another drawing takes its place.</summary>
    private async Task ShowPartByPartAsync(DrawingDescription drawing)
    {
        _drawings.Show(drawing, buildsUp: !_showsAllAtOnce());
        while (ReferenceEquals(_drawings.Drawing, drawing) && _drawings.PartsShown is not null)
        {
            _drawings.RevealNextStep();
            await _delay(PartTime).ConfigureAwait(false);
        }
    }

    public void Stop() { lock (_gate) _stop?.Cancel(); }

    /// <summary>The student read it.</summary>
    public void DismissError()
    {
        lock (_gate) ErrorText = null;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- files

    /// <summary>False when it could not be written. Then it is there until Thambi closes.</summary>
    private bool Keep(string subject, string source)
    {
        lock (_gate)
        {
            _maps[subject] = source;
            // After Dispose nothing is written: the folder may be about to be erased.
            if (_isDisposed) return true;
            var stored = new StoredConceptMap { Subject = subject, Source = source, MadeAt = DataFiles.AppleSeconds(DateTimeOffset.Now) };
            try
            {
                DataFiles.Write(Path.Combine(_directory, ConceptMap.FileName(subject)), JsonSerializer.Serialize(stored, StoredJson.Options));
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"A concept map could not be saved: {error.GetType().Name}");
                return false;
            }
        }
    }

    private void Load()
    {
        try
        {
            if (!Directory.Exists(_directory)) return;
            foreach (var file in Directory.GetFiles(_directory, "*.json"))
            {
                try
                {
                    if (JsonSerializer.Deserialize<StoredConceptMap>(File.ReadAllText(file), StoredJson.Options) is { Subject: { } subject, Source: { } source }
                        && ConceptMap.FileName(subject) == Path.GetFileName(file)) _maps[subject] = source;
                }
                catch (JsonException) { DataFiles.MoveAside(file, "A concept map", _log); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The concept maps could not be read: {error.GetType().Name}"); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _stop?.Cancel();
        }
    }
}
