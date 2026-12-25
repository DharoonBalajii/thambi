using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Speech;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

/// <summary>The revision that is being read, or is paused.</summary>
public sealed record RevisionPlaying(Guid NoteId, string Title, RevisionReading Reading);

/// <summary>What a <see cref="RevisionStore"/> has to know about the rest of Thambi.</summary>
public sealed record RevisionSurroundings
{
    /// <summary>Ends an answer that is being spoken: there is one voice.</summary>
    public Action EndAnswer { get; init; } = () => { };
    /// <summary>The student is asking something, or an answer is on its way. Then a revision that is ready waits.</summary>
    public Func<bool> IsBusy { get; init; } = () => false;
    /// <summary>Why nothing may be read aloud just now, for the student: a lecture is being recorded. Null when it may.</summary>
    public Func<string?> WhyNot { get; init; } = () => null;
}

/// <summary>
/// Has a revision of a file written, keeps it as a note, and reads it aloud (RevisionStore.swift).
/// Writing one is one question of the day; reading it again is free and stays on this PC.
/// <para>A revision may be made in every study mode, Restricted too: it only retells the student's own
/// material, and is kept as a note because the student pressed the button for it.</para>
/// <para>It shares the one voice with the answers. When something else speaks, or the microphone
/// opens, the voice is taken away, and the revision then waits at the sentence it was in.</para>
/// </summary>
public sealed class RevisionStore : IDisposable
{
    public const string CouldNotSave = "The revision couldn't be saved. Check there is free space, then try again.";
    public const string NothingToRead = "There is nothing to read in this note.";
    public const string VoiceFailed = "The voice stopped working. Press Go on to try again.";
    public const string NotInALecture = "A lecture is being recorded, and the voice would be in it. Listen when that is done.";

    private readonly string _file;
    private readonly IAnswerModel _model;
    private readonly StudyLibraryStore _library;
    private readonly NotesStore _notes;
    private readonly PracticeStore _practice;
    private readonly ISpeechOutput _speech;
    private readonly RevisionSurroundings _around;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    /// <summary>Held while the voice is handed its text, so that of two quick presses the later one is heard. Taken before <see cref="_gate"/>.</summary>
    private readonly object _starting = new();
    private IReadOnlyList<SavedRevision> _saved = [];
    private CancellationTokenSource? _writing;
    /// <summary>What the voice is saying now. Another one, or none, when that was ended here.</summary>
    private CancellationTokenSource? _speaking;
    private RevisionPlaying? _playing;
    private bool _isWindowOpen;
    private bool _isDisposed;

    private sealed class StoredRevision
    {
        [JsonPropertyName("materialID")] public Guid MaterialId { get; set; }
        [JsonPropertyName("noteID")] public Guid NoteId { get; set; }
        public string? NoteFile { get; set; }
        public int Pages { get; set; }
        public int Passages { get; set; }
        public int Characters { get; set; }
        public double MadeAt { get; set; }
    }

    public RevisionStore(string file, IAnswerModel model, StudyLibraryStore library, NotesStore notes, PracticeStore practice, ISpeechOutput speech,
        RevisionSurroundings? around = null, IThambiLog? log = null)
    {
        _file = file;
        _model = model;
        _library = library;
        _notes = notes;
        _practice = practice;
        _speech = speech;
        _around = around ?? new RevisionSurroundings();
        _log = log ?? NullLog.Instance;
        Load();
        _library.Changed += OnLibraryChanged;
    }

    /// <summary>Another sentence, part or state. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>The revision the voice is reading, or paused in. Null when it ended or was stopped.</summary>
    public RevisionPlaying? Playing { get { lock (_gate) return _playing; } }

    /// <summary>The file a revision is being written of, or null. One at a time.</summary>
    public string? TitleBeingWritten { get; private set; }

    /// <summary>Why there is no revision, for the student, or null.</summary>
    public string? ErrorText { get; private set; }

    /// <summary>
    /// The controls are in the study window. Without it nothing is read: a revision that is still
    /// being written then becomes a note, and that is all.
    /// </summary>
    public void SetWindowOpen(bool isOpen)
    {
        lock (_gate) _isWindowOpen = isOpen;
        if (!isOpen) Stop();
    }

    /// <summary>The note with the revision of a file, if there is one and the file has not changed since.</summary>
    public Guid? NoteFor(StudyMaterial material)
    {
        SavedRevision? revision;
        lock (_gate) revision = _saved.FirstOrDefault(saved => saved.MaterialId == material.Id);
        if (revision is null || !revision.IsCurrent(material.PageCount, material.PassageCount, material.CharacterCount)) return null;
        var notes = _library.Materials.Where(known => known.Kind == MaterialKind.Note).ToArray();
        return (notes.FirstOrDefault(note => note.Id == revision.NoteId)
            ?? notes.FirstOrDefault(note => string.Equals(FileNameOf(note), revision.NoteFile, StringComparison.OrdinalIgnoreCase)))?.Id;
    }

    /// <summary>A library that was brought from a Mac has its paths.</summary>
    private static string FileNameOf(StudyMaterial note) => note.SourcePath[(note.SourcePath.LastIndexOfAny(['/', '\\']) + 1)..];

    // ---------------------------------------------------------------- writing

    /// <summary>One question. A revision that is there already stays a note of its own. Never throws; <see cref="ErrorText"/> says what went wrong.</summary>
    public async Task WriteAsync(StudyMaterial material)
    {
        CancellationTokenSource stop;
        lock (_gate)
        {
            if (_isDisposed || TitleBeingWritten is not null) return;
            (TitleBeingWritten, ErrorText) = (material.Title, null);
            _writing = stop = new CancellationTokenSource();
        }
        Changed?.Invoke();
        string? problem = null;
        Guid? note = null;
        // Choosing the passages and saving the note are not for the page's thread.
        try { (note, problem) = await Task.Run(() => MakeAsync(material, stop.Token)).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* the student pressed Stop */ }
        catch (Exception error)
        {
            _log.Warn($"A revision could not be written: {error.GetType().Name}");
            problem = StudyAi.FriendlyError(error);
        }
        bool reads;
        lock (_gate)
        {
            (_writing, TitleBeingWritten, ErrorText) = (null, null, problem);
            reads = _isWindowOpen && !_isDisposed;
        }
        Changed?.Invoke();
        if (note is { } written && reads) Read(written, waits: _around.IsBusy());
    }

    private async Task<(Guid? Note, string? Problem)> MakeAsync(StudyMaterial material, CancellationToken cancellationToken)
    {
        var sources = _practice.PracticeSources(null, material.Id, StudyRevision.PassageCount, (ulong)Random.Shared.NextInt64());
        if (sources.Count == 0) return (null, $"There is too little text in {material.Title} for a revision.");
        var reply = await StudyAi.CompleteAsync(_model, StudyRevision.Instructions, PracticeRules.SourcesBlock(sources), StudyRevision.Prompt(material.Title),
            StudyRevision.MaximumOutputTokens, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (StudyRevision.Script(reply.Text) is not { } script) return (null, StudyRevision.Unreadable);
        lock (_gate)
        {
            // Once Thambi is closing nothing is written any more: the folder may be about to be erased.
            if (_isDisposed) return (null, null);
        }
        if (_notes.Save(StudyRevision.NoteTitle(material.Title), script) is not { } id) return (null, CouldNotSave);
        Remember(material, id);
        return (id, null);
    }

    public void StopWriting() { lock (_gate) _writing?.Cancel(); }

    // ---------------------------------------------------------------- reading

    /// <summary>Reads a note from its beginning. Free.</summary>
    /// <param name="waits">Paused at first: something else is being said.</param>
    public void Read(Guid noteId, bool waits = false)
    {
        Stop();
        var problem = _around.WhyNot();
        RevisionReading? reading = null;
        var title = "";
        if (problem is null)
        {
            var document = _notes.Document(noteId) ?? "";
            reading = RevisionReading.Of(StudyRevision.Parts(document));
            title = StudyRevision.TitleOf(document) ?? _notes.TitleOf(noteId) ?? "";
            if (reading is null) problem = NothingToRead;
        }
        lock (_gate)
        {
            ErrorText = problem;
            if (reading is not null && !_isDisposed) _playing = new RevisionPlaying(noteId, title, waits ? reading.Pause() : reading);
        }
        Changed?.Invoke();
        if (!waits) Speak();
    }

    /// <summary>Says what is left, unless the revision is paused or over.</summary>
    private void Speak()
    {
        var mine = new CancellationTokenSource();
        RevisionReading reading;
        CancellationTokenSource? before;
        lock (_gate)
        {
            if (_playing is not { Reading: { IsPaused: false } left }) return;
            reading = left;
            (before, _speaking) = (_speaking, mine);
        }
        before?.Cancel();
        _around.EndAnswer();
        _ = SpeakAsync(reading, mine);
    }

    private async Task SpeakAsync(RevisionReading reading, CancellationTokenSource mine)
    {
        string? problem = null;
        try
        {
            var chunks = SpeechChunker.MakeChunks(reading.Left.Select(place => new SpokenSegment(place.Text, () => Reached(place, mine))).ToArray());
            Task speech;
            lock (_starting)
            {
                lock (_gate) if (_speaking != mine) return;
                speech = _speech.SpeakAsync(chunks, mine.Token);
            }
            await speech.ConfigureAwait(false);
            lock (_gate)
            {
                if (_speaking != mine) return;
                (_speaking, _playing) = (null, null);
            }
            Changed?.Invoke();
            return;
        }
        catch (OperationCanceledException) { /* ended here, or something else speaks or listens now */ }
        catch (Exception error)
        {
            _log.Warn($"A revision could not be read aloud: {error.GetType().Name}");
            problem = VoiceFailed;
        }
        lock (_gate)
        {
            if (_speaking != mine) return;
            _speaking = null;
            if (_playing is { } playing) _playing = playing with { Reading = playing.Reading.Pause() };
            ErrorText = problem;
        }
        Changed?.Invoke();
    }

    private void Reached(RevisionReading.Place place, CancellationTokenSource mine)
    {
        lock (_gate)
        {
            if (_speaking != mine || _playing is not { } playing) return;
            _playing = playing with { Reading = playing.Reading.Reached(place.Part, place.Sentence) };
        }
        Changed?.Invoke();
    }

    /// <summary>Also when a lecture begins to be recorded: the voice would be in it.</summary>
    public void Pause() => Move(reading => reading.IsPaused ? reading : reading.Pause());

    public void GoOn()
    {
        if (_around.WhyNot() is { } reason)
        {
            lock (_gate) ErrorText = reason;
            Changed?.Invoke();
            return;
        }
        lock (_gate) ErrorText = null;
        Move(reading => reading.IsPaused ? reading.GoOn() : reading);
    }

    public void Next() => Move(reading => reading.Next());
    public void Back() => Move(reading => reading.Back());

    /// <summary>To another place or state, and the voice with it.</summary>
    private void Move(Func<RevisionReading, RevisionReading> change)
    {
        lock (_gate)
        {
            if (_playing is not { } playing) return;
            var reading = change(playing.Reading);
            if (ReferenceEquals(reading, playing.Reading)) return;
            _playing = playing with { Reading = reading };
        }
        Silence();
        Changed?.Invoke();
        Speak();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_playing is null) return;
            _playing = null;
        }
        Silence();
        Changed?.Invoke();
    }

    /// <summary>Only what is said for a revision: while one is paused, the voice may be giving an answer.</summary>
    private void Silence()
    {
        CancellationTokenSource? speaking;
        lock (_gate) (speaking, _speaking) = (_speaking, null);
        if (speaking is null) return;
        speaking.Cancel();
        _speech.Stop();
    }

    /// <summary>The note that is read was deleted.</summary>
    private void OnLibraryChanged()
    {
        if (Playing is { } playing && _library.Materials.All(material => material.Id != playing.NoteId)) Stop();
    }

    /// <summary>The student read it.</summary>
    public void DismissError()
    {
        lock (_gate) ErrorText = null;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- the list

    private void Remember(StudyMaterial material, Guid noteId)
    {
        var notes = _library.Materials.Where(known => known.Kind == MaterialKind.Note).ToArray();
        if (notes.FirstOrDefault(note => note.Id == noteId) is not { } written) return;
        lock (_gate)
        {
            _saved = SavedRevision.Adding(_saved, new SavedRevision(material.Id, noteId, FileNameOf(written), material.PageCount, material.PassageCount,
                material.CharacterCount, DateTimeOffset.Now), notes.Select(note => note.Id).ToHashSet());
            if (_isDisposed) return;
            var stored = _saved.Select(saved => new StoredRevision
            {
                MaterialId = saved.MaterialId,
                NoteId = saved.NoteId,
                NoteFile = saved.NoteFile,
                Pages = saved.Pages,
                Passages = saved.Passages,
                Characters = saved.Characters,
                MadeAt = DataFiles.AppleSeconds(saved.MadeAt),
            }).ToArray();
            // The note is there either way. Without this file only the way to it is forgotten.
            try { DataFiles.Write(_file, JsonSerializer.Serialize(stored, StoredJson.Options)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The list of revisions could not be saved: {error.GetType().Name}"); }
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var stored = JsonSerializer.Deserialize<List<StoredRevision?>>(DataFiles.ReadText(_file), StoredJson.Options) ?? [];
            _saved = stored.OfType<StoredRevision>().Select(saved => new SavedRevision(saved.MaterialId, saved.NoteId, saved.NoteFile ?? "", saved.Pages, saved.Passages,
                saved.Characters, DataFiles.FromAppleSeconds(saved.MadeAt) ?? StoredJson.AppleReferenceDate)).ToArray();
        }
        catch (JsonException) { DataFiles.MoveAside(_file, "The list of revisions", _log); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The list of revisions could not be read: {error.GetType().Name}"); }
    }

    public void Dispose()
    {
        _library.Changed -= OnLibraryChanged;
        lock (_gate)
        {
            _isDisposed = true;
            _writing?.Cancel();
        }
        Stop();
    }
}
