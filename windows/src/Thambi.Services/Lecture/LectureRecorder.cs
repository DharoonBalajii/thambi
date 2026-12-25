using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Thambi.Core;
using Thambi.Core.Audio;
using Thambi.Core.Notes;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Storage;
using Thambi.Services.Transcription;

namespace Thambi.Services.Lecture;

public enum LecturePhase
{
    Idle,
    /// <summary>The microphone is being opened.</summary>
    Starting,
    Recording,
    Paused,
    /// <summary>The microphone is closed; the last pieces are still being written down.</summary>
    Finishing,
}

/// <summary>What the lecture page shows. The time, the level and how far behind the PC is are asked for separately.</summary>
/// <param name="Segments">The words so far, in order.</param>
/// <param name="Notes">The notes made from them, or null.</param>
/// <param name="NotesAreComplete">False while parts of the lecture still have no notes.</param>
/// <param name="Message">What happened, when the student should know: a microphone that stopped, a disk that is full.</param>
public sealed record LectureState(LecturePhase Phase, IReadOnlyList<LectureSegment> Segments, string Subject, string Title,
    string? Notes, bool NotesAreComplete, bool IsMakingNotes, int NotesPartsDone, int NotesParts, double RupeesForTheRest, double SpentRupees, string? Message)
{
    /// <summary>There is something to save or to throw away.</summary>
    public bool HasLecture => Segments.Count > 0 || Notes is not null;
}

/// <summary>
/// Lecture to notes (LectureRecorder.swift): listens for an hour and a half, writes down what is said
/// on this PC, and makes notes from it when the student asks.
///
///  • The sound goes nowhere. The microphone's thread only hands it on; one task cuts it at the pauses
///    (<see cref="LectureCutter"/>), one thread turns each piece into words once, and then it is gone.
///    What the PC can't keep up with waits in <see cref="LectureQueue"/>.
///  • The words are saved after every piece in Practice\lecture-draft.json, in the Mac's own format, so a
///    crash loses less than a minute of them.
///  • Whatever stops the recording (sleep, a microphone that is gone, a full disk) keeps what there is and
///    leaves a sentence about it in <see cref="LectureState.Message"/>.
///
/// Everything here may be called from any thread. <see cref="Changed"/> may come from any thread.
/// </summary>
public sealed class LectureRecorder : IDisposable
{
    public const int MaximumTitleCharacters = 120;

    /// <summary>For the shortcut of spoken questions while <see cref="IsRecording"/>.</summary>
    public const string NoQuestionsNow = "A lecture is being recorded, so Thambi doesn't listen for questions. Pause the lecture first, or type your question.";
    /// <summary>For the shortcut of typing by voice.</summary>
    public const string NoTypingNow = "A lecture is being recorded. Pause it first to type by voice.";

    internal const string SleptMessage = "The PC went to sleep, so the recording stopped. What was said until then is kept.";
    internal const string MicrophoneGoneMessage = "The microphone stopped. What was said until then is kept.";
    /// <summary>The one message the page can help with: Windows' own page for it.</summary>
    public const string NoMicrophoneMessage = "The microphone couldn't be started. Check in Windows Settings, Privacy & security, Microphone that desktop apps may use it.";
    internal const string DiskMessage = "This PC's disk is full or can't be written to, so the recording stopped. What was said until then is kept.";
    internal const string TooSlowMessage = "This PC can't write as fast as the lecture goes, so the recording stopped. What was said until then is still being written down.";
    internal const string NoWordsMessage = "The words can't be written down any more, so the recording stopped. What was written until then is kept.";
    internal const string InterruptedMessage = "Thambi closed while this lecture was being recorded. What was written down until then is here.";
    internal const string NotSavedMessage = "The words couldn't be saved on this PC. Make some room on the disk, or copy them, before you close Thambi.";
    internal const string LostMessage = "A part of the sound couldn't be read back, so some words are missing.";

    /// <summary>The clock is looked at every second. When it jumps by this much the PC was asleep.</summary>
    private const long SleptMilliseconds = 15_000;
    /// <summary>A microphone that works gives sound many times a second, also when nobody speaks.</summary>
    private const long MicrophoneGoneMilliseconds = 4_000;
    /// <summary>A microphone that stops twice within this time is not started a third time.</summary>
    private const long RestartedMilliseconds = 20_000;
    private const long NothingHeardMilliseconds = 20_000;
    /// <summary>Softer than any room: a microphone that is muted.</summary>
    private const double Muted = 0.0003;
    /// <summary>About a minute of sound between the microphone and the task that cuts it. It is never more than one or two buffers, unless the disk hangs.</summary>
    private const int MostBuffers = 1_200;
    private const int FailuresBeforeGivingUp = 3;
    private const long MostDraftBytes = 8 * 1024 * 1024;
    private const int MostSegments = 20_000;

    private readonly IMicrophone _microphone;
    private readonly Func<bool> _canHear;
    private readonly Func<float[], string> _recognise;
    private readonly ILectureSeal _seal;
    private readonly IAnswerModel _model;
    private readonly StudyLibraryStore _library;
    private readonly Func<bool, string> _language;
    private readonly Func<IDisposable?> _keepAwake;
    private readonly Func<IDisposable>? _keepEars;
    private readonly Func<long> _milliseconds;
    private readonly TimeProvider _clock;
    private readonly IThambiLog _log;
    private readonly string _draftFile;
    /// <summary>The words of an earlier lecture are there and could not be read. They are kept beside the next ones.</summary>
    private bool _isDraftInTheWay;
    private readonly string _soundFolder;

    // Locks are taken in this order: _commandGate (starting and stopping, held while the microphone is
    // opened or closed), _saveGate (the draft file), _gate (what is below). The microphone's own thread
    // takes none of them, and Changed is never raised inside one.
    private readonly object _commandGate = new();
    private readonly object _saveGate = new();
    private readonly object _gate = new();
    private LecturePhase _phase = LecturePhase.Idle;
    private readonly List<LectureSegment> _segments = [];
    private readonly List<string> _noteParts = [];
    private bool _notesAreComplete;
    private string _subject = "";
    private string _title = "";
    private string? _message;
    private double _spentRupees;
    private double _seconds;
    private CancellationTokenSource? _making;
    private bool _isSaving;
    /// <summary>Only touched by the thread that writes the words down.</summary>
    private int _failedSaves;
    /// <summary>Thambi closed before the lecture was over.</summary>
    private bool _isCutShort;
    /// <summary>After this nothing is written any more.</summary>
    private bool _isClosed;
    private bool _isDisposed;

    private volatile Run? _run;
    private double _level;
    private long _heardAt;
    private long _loudAt;
    private long _tickedAt;
    private long? _restartedAt;

    /// <summary>One recording, from Start to Stop. Pauses are part of it.</summary>
    private sealed class Run(LectureQueue queue, LectureCutter cutter)
    {
        public LectureQueue Queue { get; } = queue;
        public LectureCutter Cutter { get; } = cutter;
        /// <summary>Sound from the microphone; null means that the piece ends here, for a pause.</summary>
        public Channel<byte[]?> Sound { get; } = Channel.CreateUnbounded<byte[]?>();
        public int Buffers;
        /// <summary>A piece could not be stored: what comes after it would leave a hole that nobody sees.</summary>
        public bool HasHole;
        /// <summary>How long the lecture is and how long the piece at the recogniser is, in seconds.</summary>
        public double Seconds = cutter.Seconds;
        public double AtWork;
        public volatile bool IsListening;
        public Thread? Hearing;
        public Timer? Watch;
        public IDisposable? Awake;
        /// <summary>Keeps the speech model in memory for the whole lecture, also in a long silence or a pause.</summary>
        public IDisposable? Ears;
    }

    /// <summary>The file: the Mac's three keys, and what only this app knows. A Mac ignores the rest.</summary>
    private sealed record Draft(string? Title, List<LectureSegment?>? Segments, string? Notes, string? Subject = null,
        List<string?>? NoteParts = null, bool? NotesAreIncomplete = null, double? Seconds = null, bool? IsRecording = null);

    /// <param name="microphone">One of its own, so that it is never shared with a spoken question.</param>
    /// <param name="ears">The speech model on this PC.</param>
    /// <param name="language">What is added to the prompt about the language of the notes (see <see cref="Practice.PracticeStore"/>).</param>
    /// <param name="keepAwake">Asks the PC not to sleep until what it gives back is disposed.</param>
    /// <param name="milliseconds">A clock that also counts while the PC sleeps.</param>
    /// <param name="mayRecord">False until the student has agreed to the privacy policy.</param>
    public LectureRecorder(IMicrophone microphone, MoonshineTranscriber ears, ILectureSeal seal, IAnswerModel model, StudyLibraryStore library,
        string practiceDirectory, string soundFolder, Func<bool, string> language, Func<IDisposable?> keepAwake, Func<long> milliseconds, Func<bool> mayRecord, IThambiLog? log = null)
        : this(microphone, () => mayRecord() && ears.IsReady, ears.Transcribe, seal, model, library, practiceDirectory, soundFolder, language, keepAwake, milliseconds, TimeProvider.System, log, ears.Keep) { }

    /// <summary>For the tests, which bring their own ears and clock.</summary>
    internal LectureRecorder(IMicrophone microphone, Func<bool> canHear, Func<float[], string> recognise, ILectureSeal seal, IAnswerModel model, StudyLibraryStore library,
        string practiceDirectory, string soundFolder, Func<bool, string> language, Func<IDisposable?> keepAwake, Func<long> milliseconds, TimeProvider clock, IThambiLog? log, Func<IDisposable>? keepEars = null)
    {
        _microphone = microphone;
        _canHear = canHear;
        _recognise = recognise;
        _seal = seal;
        _model = model;
        _library = library;
        _language = language;
        _keepAwake = keepAwake;
        _keepEars = keepEars;
        _milliseconds = milliseconds;
        _clock = clock;
        _log = log ?? NullLog.Instance;
        _draftFile = Path.Combine(practiceDirectory, "lecture-draft.json");
        _soundFolder = soundFolder;
        LectureQueue.Sweep(_soundFolder, _log);
        Load();
        _microphone.AudioAvailable += OnSound;
    }

    public event Action? Changed;

    public LectureState State
    {
        get
        {
            lock (_gate)
            {
                var parts = LectureText.Parts(_segments).Count;
                var toDo = _notesAreComplete ? 0 : Math.Max(parts - _noteParts.Count, 0);
                return new LectureState(_phase, _segments.ToArray(), _subject, _title, NotesUnlocked(), _notesAreComplete, _making is not null,
                    Math.Min(_noteParts.Count, parts), parts, parts == 0 ? 0 : LectureText.EstimatedRupees(_segments) * toDo / parts, _spentRupees, _message);
            }
        }
    }

    public LecturePhase Phase { get { lock (_gate) return _phase; } }

    /// <summary>The microphone is on for a lecture, so Thambi should not listen for anything else.</summary>
    public bool IsRecording => Phase is LecturePhase.Starting or LecturePhase.Recording;

    /// <summary>How long the lecture is so far, in seconds, without the pauses.</summary>
    public double Elapsed
    {
        get
        {
            if (_run is { } run) return Volatile.Read(ref run.Seconds);
            lock (_gate) return _seconds;
        }
    }

    /// <summary>How loud it is now, from 0 (silence) to 1 (as loud as it goes), for the bar on the page.</summary>
    public double Level => _run is { IsListening: true } ? MeterLevel(Volatile.Read(ref _level)) : 0;

    /// <summary>Sound that is not written down yet, in seconds. More than a minute or so means that the PC is catching up.</summary>
    public double SecondsBehind => _run is { } run ? run.Queue.Seconds + Volatile.Read(ref run.AtWork) : 0;

    /// <summary>The microphone gives sound, but nothing is in it: it is muted, or it is the wrong one.</summary>
    public bool HearsNothing => _run is { IsListening: true } && _milliseconds() - Volatile.Read(ref _loudAt) > NothingHeardMilliseconds;

    /// <summary>Loudness as people hear it: every ten decibels are the same step. A bar of the plain number would hardly move.</summary>
    internal static double MeterLevel(double loudness) => loudness <= 0 ? 0 : Math.Clamp((20 * Math.Log10(loudness) + 60) / 50, 0, 1);

    // ---------------------------------------------------------------- recording

    /// <summary>Starts, or goes on with a lecture that was stopped. Only ever called for a click of the student.</summary>
    public Task StartAsync() => Task.Run(Start);

    public Task PauseAsync() => Task.Run(Pause);
    public Task ResumeAsync() => Task.Run(Resume);

    /// <summary>Closes the microphone. The last pieces are written down after this; then the phase is Idle again.</summary>
    public Task StopAsync() => Task.Run(() => StopBecause(null));

    internal void Start()
    {
        lock (_commandGate) lock (_gate)
        {
            // Notes already made would not know about what is said from now on.
            if (_isDisposed || _phase != LecturePhase.Idle || _making is not null || _isSaving || _noteParts.Count > 0 || !_canHear()) return;
            _phase = LecturePhase.Starting;
            _message = null;
        }
        // Some microphones take a second or two to open, and the page should say so meanwhile.
        Changed?.Invoke();
        lock (_commandGate)
        {
            double start;
            lock (_gate)
            {
                // Thambi was closed in between.
                if (_isDisposed) { _phase = LecturePhase.Idle; return; }
                start = _seconds;
            }
            LectureQueue.Sweep(_soundFolder, _log);
            var run = new Run(new LectureQueue(_soundFolder, _seal, _log), new LectureCutter(start));
            _run = run;
            _restartedAt = null;
            if (Listen(run))
            {
                run.Awake = KeepAwake();
                run.Ears = _keepEars?.Invoke();
                lock (_gate) _phase = LecturePhase.Recording;
                _ = Task.Run(() => CutAsync(run));
                // Below normal, so that the PC stays quick for whatever else the student does with it.
                run.Hearing = new Thread(() => Hear(run)) { IsBackground = true, Name = "Thambi lecture", Priority = ThreadPriority.BelowNormal };
                run.Hearing.Start();
                run.Watch = new Timer(_ => Tick(), null, 1_000, 1_000);
                _log.Info("A lecture is being recorded.");
            }
            else
            {
                _run = null;
                lock (_gate) (_phase, _message) = (LecturePhase.Idle, NoMicrophoneMessage);
            }
        }
        SaveDraft();
        Changed?.Invoke();
    }

    /// <summary>Opens the microphone. False when there is none, or Windows doesn't allow it.</summary>
    private bool Listen(Run run)
    {
        var now = _milliseconds();
        _tickedAt = now;
        Volatile.Write(ref _heardAt, now);
        Volatile.Write(ref _loudAt, now);
        run.IsListening = true;
        try
        {
            _microphone.Start();
            // Opening some microphones takes seconds. That is not sleep, and not silence either.
            now = _milliseconds();
            _tickedAt = now;
            Volatile.Write(ref _heardAt, now);
            return true;
        }
        catch (Exception error)
        {
            run.IsListening = false;
            _log.Warn($"The microphone could not be opened for a lecture: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>A PC that can't be kept awake still records. If it falls asleep, that is noticed.</summary>
    private IDisposable? KeepAwake()
    {
        try { return _keepAwake(); }
        catch (Exception error)
        {
            _log.Warn($"The PC could not be kept awake: {error.GetType().Name}");
            return null;
        }
    }

    private void Deafen(Run run)
    {
        run.IsListening = false;
        try { _microphone.Stop(); }
        catch (Exception error) { _log.Warn($"The microphone could not be closed: {error.GetType().Name}"); }
    }

    internal void Pause()
    {
        lock (_commandGate)
        {
            if (_run is not { } run) return;
            lock (_gate)
            {
                if (_phase != LecturePhase.Recording) return;
                _phase = LecturePhase.Paused;
                _message = null;
            }
            Deafen(run);
            Interlocked.Increment(ref run.Buffers);
            run.Sound.Writer.TryWrite(null);
            // Nothing is lost by sleeping now.
            run.Awake?.Dispose();
            run.Awake = null;
        }
        Changed?.Invoke();
    }

    internal void Resume()
    {
        lock (_commandGate)
        {
            if (_run is not { } run) return;
            lock (_gate) if (_phase != LecturePhase.Paused) return;
            var hears = Listen(run);
            if (hears) run.Awake = KeepAwake();
            // Without a microphone it stays paused, so that the student can plug one in and try again.
            lock (_gate)
            {
                if (hears) _phase = LecturePhase.Recording;
                _message = hears ? null : NoMicrophoneMessage;
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Stops the recording and keeps what there is. <paramref name="message"/> is why, when it wasn't the student.</summary>
    private void StopBecause(string? message)
    {
        lock (_commandGate)
        {
            if (_run is not { } run) return;
            lock (_gate)
            {
                if (_phase is not (LecturePhase.Recording or LecturePhase.Paused)) return;
                _phase = LecturePhase.Finishing;
                _message = message;
            }
            Deafen(run);
            run.Sound.Writer.TryComplete();
            _log.Info(message is null ? "The lecture was stopped." : "The lecture stopped by itself.");
        }
        Changed?.Invoke();
    }

    /// <summary>Once a second while a lecture is recorded: was the PC asleep, and does the microphone still give sound?</summary>
    internal void Tick()
    {
        try
        {
            string? why = null;
            lock (_commandGate)
            {
                var now = _milliseconds();
                var since = now - _tickedAt;
                _tickedAt = now;
                if (_run is not { } run) return;
                lock (_gate) if (_phase != LecturePhase.Recording) return;
                if (since > SleptMilliseconds) why = SleptMessage;
                else if (now - Volatile.Read(ref _heardAt) > MicrophoneGoneMilliseconds)
                {
                    // A headset was unplugged: carry on once with whatever microphone is there now, as the Mac does.
                    if (_restartedAt is { } before && now - before < RestartedMilliseconds) why = MicrophoneGoneMessage;
                    else
                    {
                        _restartedAt = now;
                        Deafen(run);
                        if (!Listen(run)) why = MicrophoneGoneMessage;
                    }
                }
            }
            if (why is not null) StopBecause(why);
        }
        catch (Exception error)
        {
            // On a timer's thread an error would end the whole app.
            _log.Warn($"Looking after a lecture failed: {error.GetType().Name}");
        }
    }

    /// <summary>On the microphone's own thread, so it only looks at the sound and hands it on.</summary>
    private void OnSound(byte[] pcm)
    {
        if (_run is not { IsListening: true } run || pcm.Length == 0) return;
        var now = _milliseconds();
        var level = PcmConverter.Loudness(pcm);
        Volatile.Write(ref _heardAt, now);
        Volatile.Write(ref _level, level);
        if (level > Muted) Volatile.Write(ref _loudAt, now);
        if (Volatile.Read(ref run.Buffers) >= MostBuffers) return;
        Interlocked.Increment(ref run.Buffers);
        run.Sound.Writer.TryWrite(pcm);
    }

    private async Task CutAsync(Run run)
    {
        try
        {
            await foreach (var sound in run.Sound.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                Interlocked.Decrement(ref run.Buffers);
                if (sound is null) Hand(run, run.Cutter.Finish());
                else foreach (var piece in run.Cutter.Add(sound)) Hand(run, piece);
                Volatile.Write(ref run.Seconds, run.Cutter.Seconds);
            }
            Hand(run, run.Cutter.Finish());
        }
        catch (Exception error)
        {
            _log.Warn($"Cutting a lecture failed: {error.GetType().Name}");
            StopBecause(NoWordsMessage);
        }
        finally { run.Queue.Complete(); }
    }

    private void Hand(Run run, LecturePiece? piece)
    {
        if (piece is not { HasSpeech: true } || run.HasHole) return;
        var outcome = run.Queue.Add(piece);
        if (outcome == LectureQueue.Outcome.Added) return;
        run.HasHole = true;
        StopBecause(outcome == LectureQueue.Outcome.CannotStore ? DiskMessage : TooSlowMessage);
    }

    /// <summary>The one thread that turns sound into words, a piece at a time, until the lecture is over and all of it is written down.</summary>
    private void Hear(Run run)
    {
        var failures = 0;
        _failedSaves = 0;
        try
        {
            while (run.Queue.Take() is { } piece)
            {
                Volatile.Write(ref run.AtWork, piece.Seconds);
                var text = "";
                try
                {
                    text = LectureWords.Tidy(_recognise(MoonshineTranscriber.Pcm16ToFloats(piece.Pcm, piece.Pcm.Length)));
                    failures = 0;
                }
                catch (Exception error)
                {
                    _log.Warn($"A piece of a lecture could not be recognised: {error.GetType().Name}");
                    if (++failures == FailuresBeforeGivingUp) StopBecause(NoWordsMessage);
                }
                Array.Clear(piece.Pcm);
                Volatile.Write(ref run.AtWork, 0);
                if (text.Length > 0) Write(new LectureSegment(piece.Start, text));
            }
        }
        catch (Exception error)
        {
            _log.Warn($"Writing down a lecture failed: {error.GetType().Name}");
            StopBecause(NoWordsMessage);
        }
        finally { Finish(run); }
    }

    private void Write(LectureSegment segment)
    {
        lock (_gate)
        {
            if (_isClosed) return;
            _segments.Add(segment);
        }
        // The words are still in memory, and the next piece tries again. After the third time the student must know.
        if (SaveDraft()) _failedSaves = 0;
        else if (++_failedSaves == FailuresBeforeGivingUp) StopBecause(DiskMessage);
        Changed?.Invoke();
    }

    private void Finish(Run run)
    {
        // It gave up in the middle: what waits is not for anybody.
        run.Queue.Abandon();
        run.Watch?.Dispose();
        run.Awake?.Dispose();
        run.Ears?.Dispose();
        lock (_gate)
        {
            if (_run != run) return;
            _seconds = Volatile.Read(ref run.Seconds);
            _run = null;
            _phase = LecturePhase.Idle;
            if (run.Queue.LostSeconds > 0) _message = _message is null ? LostMessage : $"{_message} {LostMessage}";
        }
        LectureQueue.Sweep(_soundFolder, _log);
        if (!SaveDraft()) lock (_gate) _message = NotSavedMessage;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- the draft

    public void DismissMessage()
    {
        lock (_gate) _message = null;
        Changed?.Invoke();
    }

    /// <summary>What the student wrote on the page. Doesn't raise <see cref="Changed"/>, so the page may call it while they type.</summary>
    public void Describe(string subject, string title)
    {
        lock (_gate) (_subject, _title) = (Fitting(subject), Fitting(title));
    }

    private static string Fitting(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        if (line.Length <= MaximumTitleCharacters) return line;
        // Never half of a character that takes two places.
        return line[..(char.IsHighSurrogate(line[MaximumTitleCharacters - 1]) ? MaximumTitleCharacters - 1 : MaximumTitleCharacters)];
    }

    /// <summary>Throws the lecture away: the words, the notes and the file. Not while it is being recorded.</summary>
    public void Discard()
    {
        lock (_gate)
        {
            if (_phase != LecturePhase.Idle || _making is not null || _isSaving) return;
            ClearUnlocked();
        }
        SaveDraft();
        Changed?.Invoke();
    }

    private void ClearUnlocked()
    {
        _segments.Clear();
        _noteParts.Clear();
        _notesAreComplete = false;
        (_title, _message, _spentRupees, _seconds) = ("", null, 0, 0);
    }

    private string? NotesUnlocked() => _noteParts.Count > 0 ? string.Join("\n\n", _noteParts) : null;

    /// <summary>Saves what there is, or deletes the file when there is nothing. False when it could not be done.</summary>
    private bool SaveDraft()
    {
        lock (_saveGate)
        {
            string? json;
            lock (_gate)
            {
                if (_isClosed) return true;
                var isRecording = _isCutShort || _phase is not (LecturePhase.Idle or LecturePhase.Starting);
                json = _segments.Count == 0 && _noteParts.Count == 0 ? null : JsonSerializer.Serialize(
                    new Draft(_title, [.. _segments], NotesUnlocked(), _subject.Length > 0 ? _subject : null,
                        _noteParts.Count > 0 ? [.. _noteParts] : null, _noteParts.Count > 0 && !_notesAreComplete ? true : null,
                        _run is { } run ? Volatile.Read(ref run.Seconds) : _seconds, isRecording ? true : null), StoredJson.Options);
            }
            if (_isDraftInTheWay)
            {
                if (json is null) return true;
                if (File.Exists(_draftFile) && !DataFiles.MoveAside(_draftFile, "The words of a lecture", _log)) return false;
                _isDraftInTheWay = false;
            }
            try
            {
                if (json is not null) DataFiles.Write(_draftFile, json);
                else File.Delete(_draftFile);
                return true;
            }
            catch (DirectoryNotFoundException) when (json is null) { return true; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"The words of a lecture could not be saved: {error.GetType().Name}");
                return false;
            }
        }
    }

    /// <summary>A lecture that was not saved as a note comes back after a restart or a crash.</summary>
    private void Load()
    {
        Draft? draft;
        try
        {
            var file = new FileInfo(_draftFile);
            if (!file.Exists) return;
            draft = file.Length <= MostDraftBytes ? JsonSerializer.Deserialize<Draft>(DataFiles.ReadText(_draftFile), StoredJson.Options) : null;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException) { draft = null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The words of a lecture could not be read: {error.GetType().Name}");
            _isDraftInTheWay = true;
            return;
        }
        if (draft is null)
        {
            DataFiles.MoveAside(_draftFile, "The words of a lecture", _log);
            return;
        }
        foreach (var segment in draft.Segments ?? [])
        {
            if (segment is not { Text: not null } || !double.IsFinite(segment.Start) || segment.Start < 0 || _segments.Count >= MostSegments) continue;
            if (LectureWords.Tidy(segment.Text) is { Length: > 0 } text) _segments.Add(segment with { Text = text });
        }
        _segments.Sort((first, second) => first.Start.CompareTo(second.Start));
        if (draft.NoteParts is { } parts && draft.NotesAreIncomplete == true) _noteParts.AddRange(parts.OfType<string>().Where(part => part.Length > 0));
        else if (!string.IsNullOrWhiteSpace(draft.Notes))
        {
            _noteParts.Add(draft.Notes);
            _notesAreComplete = true;
        }
        if (_segments.Count == 0 && _noteParts.Count == 0) return;
        (_subject, _title) = (Fitting(draft.Subject ?? ""), Fitting(draft.Title ?? ""));
        // A lecture from a Mac doesn't say how long it is. Its last piece was less than a minute.
        var last = _segments.Count > 0 ? _segments[^1].Start : 0;
        _seconds = draft.Seconds is { } seconds && double.IsFinite(seconds) && seconds >= last ? seconds : last + (_segments.Count > 0 ? LectureChunker.LatestCut : 0);
        if (draft.IsRecording == true) _message = InterruptedMessage;
    }

    // ---------------------------------------------------------------- notes

    /// <summary>
    /// Makes the notes, one request for each part of the lecture. The cost is on the button that calls
    /// this. After an error or a stop it goes on with the first part that has no notes yet.
    /// </summary>
    public async Task MakeNotesAsync()
    {
        IReadOnlyList<string> parts;
        int done;
        string name;
        CancellationTokenSource stop;
        lock (_gate)
        {
            if (_isDisposed || _phase != LecturePhase.Idle || _making is not null || _isSaving || _notesAreComplete || _segments.Count == 0) return;
            parts = LectureText.Parts(_segments);
            done = _noteParts.Count;
            name = _title.Length > 0 ? _title : _subject.Length > 0 ? _subject : "lecture";
            _message = null;
            _making = stop = new CancellationTokenSource();
        }
        Changed?.Invoke();
        string? problem = null;
        try
        {
            for (var index = done; index < parts.Count; index++)
            {
                var (text, rupees) = await StudyAi.CompleteAsync(_model, LectureText.NotesSystemPrompt + _language(false), LectureText.TranscriptBlock(parts[index]),
                    LectureText.NotesPrompt(name, index + 1, parts.Count), LectureText.MaximumOutputTokens, stop.Token).ConfigureAwait(false);
                var notes = NotesRules.CleanedForWriting(text).Trim();
                lock (_gate)
                {
                    _spentRupees += rupees;
                    // Something has to stand for the part, or the next try would do this one again.
                    _noteParts.Add(notes.Length > 0 ? notes : "(There are no notes for this part.)");
                }
                SaveDraft();
                Changed?.Invoke();
            }
            lock (_gate) _notesAreComplete = true;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* the student stopped it, or Thambi is closing */ }
        catch (Exception error)
        {
            _log.Warn($"Notes of a lecture could not be made: {error.GetType().Name}");
            problem = StudyAi.FriendlyError(error);
        }
        lock (_gate)
        {
            _making = null;
            if (problem is not null) _message = _noteParts.Count > 0 ? $"{problem} The notes written so far are kept." : problem;
        }
        stop.Dispose();
        SaveDraft();
        Changed?.Invoke();
    }

    public void StopMakingNotes()
    {
        CancellationTokenSource? making;
        lock (_gate) making = _making;
        // Outside the lock: whatever waits for the answer may go on right here.
        try { making?.Cancel(); }
        catch (ObjectDisposedException) { /* it just finished */ }
    }

    /// <summary>
    /// Saves the lecture as a note, with the transcript, and starts afresh. The path of the note, or null
    /// when it could not be written: then nothing is lost, and <see cref="LectureState.Message"/> says so.
    /// </summary>
    public async Task<string?> SaveAsync()
    {
        string name, body;
        LectureSegment[] segments;
        lock (_gate)
        {
            if (_isDisposed || _phase != LecturePhase.Idle || _making is not null || _isSaving || (_segments.Count == 0 && _noteParts.Count == 0)) return null;
            _isSaving = true;
            _message = null;
            var now = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _clock.LocalTimeZone);
            name = _title.Length > 0 ? _title : $"{(_subject.Length > 0 ? _subject + " lecture" : "Lecture")} {now.ToString("d MMM HH:mm", CultureInfo.CurrentCulture)}";
            // Every note is filed under Notes, so the subject stands in the text, where a search finds it.
            var about = $"{(_subject.Length > 0 ? _subject + ", l" : "L")}ecture of {now.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)}, {LectureText.Clock(_seconds)} long.";
            body = NotesUnlocked() is { } notes ? $"{about}\n\n{notes}" : about;
            segments = [.. _segments];
        }
        string? path = null;
        try { path = await Task.Run(() => _library.SaveNote(name, LectureText.Document(name, body, segments))).ConfigureAwait(false); }
        catch (Exception error)
        {
            _log.Warn($"The note of a lecture could not be saved: {error.GetType().Name}");
        }
        lock (_gate)
        {
            _isSaving = false;
            if (path is null) _message = "The note couldn't be saved. Is the disk full?";
            else ClearUnlocked();
        }
        SaveDraft();
        Changed?.Invoke();
        return path;
    }

    // ---------------------------------------------------------------- closing

    /// <summary>"Erase everything": stops at once, forgets the words and deletes what waits. After this nothing is written any more.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _isClosed = true;
            ClearUnlocked();
        }
        Close(TimeSpan.Zero);
        try { File.Delete(_draftFile); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The words of a lecture could not be deleted: {error.GetType().Name}"); }
    }

    /// <summary>
    /// Thambi is closing. A lecture that is being recorded gets a few seconds to write down the last
    /// words. What still waits after that is deleted, and the next start says that the recording was cut short.
    /// </summary>
    public void Dispose() => Close(TimeSpan.FromSeconds(4));

    private void Close(TimeSpan patience)
    {
        Run? run;
        lock (_commandGate)
        {
            lock (_gate)
            {
                if (_isDisposed) return;
                _isDisposed = true;
                _isCutShort = _phase is LecturePhase.Recording or LecturePhase.Paused;
            }
            _microphone.AudioAvailable -= OnSound;
            run = _run;
            if (run is not null)
            {
                Deafen(run);
                run.Sound.Writer.TryComplete();
            }
        }
        StopMakingNotes();
        // Not inside a lock: the thread that writes the words needs them all.
        if (run?.Hearing is { } hearing && !hearing.Join(patience))
        {
            run.Queue.Abandon();
            lock (_gate) _isCutShort = true;
            // One piece at the most is still at the recogniser. If that takes long its words are lost.
            hearing.Join(TimeSpan.FromMilliseconds(500));
        }
        SaveDraft();
        lock (_saveGate) lock (_gate) _isClosed = true;
        LectureQueue.Sweep(_soundFolder, _log);
    }
}
