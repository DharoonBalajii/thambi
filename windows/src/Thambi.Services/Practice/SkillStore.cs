using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Ask;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

/// <summary>
/// Saved skills, routines and longer jobs, and what runs them (StudySkillStore.swift). The rules are
/// in Core's StudySkills.cs; everything is kept in Practice\skills.json in the Mac's own format.
///  • Nothing runs unless the student made it. Routines run only while Thambi is open.
///  • Each part of a job is one request; the job stops at the limit shown when it was started, can be
///    stopped at any time, and carries on from where it was, also after quitting.
/// Everything here may be called from any thread. <see cref="Changed"/> may come from any thread.
/// </summary>
public sealed class SkillStore : IDisposable
{
    public const int MaximumJobs = 20;
    private const int RoutineOutputTokens = 1_200;
    private const int SourcesPerRequest = 6;
    private const int FailuresBeforeGivingUp = 3;
    private static readonly string NoRoomForSkills = $"That's {StudySkill.MaximumSkills} skills. Remove one first.";
    private const string MayNotWrite = "Study mode doesn't let Thambi write. Choose Write in Settings.";

    private readonly string _file;
    private readonly IAnswerModel _model;
    private readonly StudyLibraryStore _library;
    private readonly Func<StudyMode> _studyMode;
    private readonly Func<bool, string> _language;
    private readonly IThambiLog _log;
    private readonly TimeProvider _clock;

    // Locks are taken in this order: _noteGate (a note being written), _saveGate (the file), _gate (the
    // lists). Nothing of the caller's runs inside _gate.
    private readonly object _noteGate = new();
    private readonly object _saveGate = new();
    private readonly object _gate = new();
    private List<StudySkill> _skills = [];
    private List<StudyRoutine> _routines = [];
    private List<StudyJob> _jobs = [];
    private Guid? _runningRoutine;
    private JobRun? _run;
    private ITimer? _timer;
    private readonly CancellationTokenSource _closing = new();
    /// <summary>The file is there but could not be read: kept under another name before anything is saved.</summary>
    private bool _fileIsUnreadable;
    private volatile bool _isDisposed;

    /// <summary>One go at a job. A job stopped and carried on is another go, so the first can't write into the second.</summary>
    private sealed class JobRun(Guid jobId)
    {
        public Guid JobId { get; } = jobId;
        public CancellationTokenSource Stop { get; } = new();
    }

    private sealed class SkillException(string message) : Exception(message), IUserFacingError
    {
        public string UserMessage => Message;
    }

    /// <param name="studyMode">The study mode now. Routines and jobs write notes, so they only run in Write mode.</param>
    /// <param name="clock">Tests pass their own; the app passes null.</param>
    /// <param name="language">What is added to a prompt about the language of the reply (see <see cref="PracticeStore"/>).</param>
    public SkillStore(string practiceDirectory, IAnswerModel model, StudyLibraryStore library, Func<StudyMode> studyMode,
        IThambiLog? log = null, TimeProvider? clock = null, Func<bool, string>? language = null)
    {
        _file = Path.Combine(practiceDirectory, "skills.json");
        _model = model;
        _library = library;
        _studyMode = studyMode;
        _language = language ?? AnswerLanguage.Instruction;
        _log = log ?? NullLog.Instance;
        _clock = clock ?? TimeProvider.System;
        Load();
    }

    /// <summary>After a part or a routine fails, how long to wait before the next try, times the failures in a row.</summary>
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The job at work, for tests to wait for.</summary>
    internal Task JobWork { get; private set; } = Task.CompletedTask;

    public event Action? Changed;

    public IReadOnlyList<StudySkill> Skills { get { lock (_gate) return _skills.ToArray(); } }
    public IReadOnlyList<StudyRoutine> Routines { get { lock (_gate) return _routines.ToArray(); } }
    /// <summary>Newest first.</summary>
    public IReadOnlyList<StudyJob> Jobs { get { lock (_gate) return _jobs.ToArray(); } }
    public StudyJob? RunningJob { get { lock (_gate) return _run is { } run ? _jobs.Find(job => job.Id == run.JobId) : null; } }
    public Guid? RunningRoutineId { get { lock (_gate) return _runningRoutine; } }
    /// <summary>What went wrong with the last thing the student did here, or null.</summary>
    public string? ErrorText { get; private set; }

    public void DismissError() => Say(null);

    private void Say(string? error)
    {
        ErrorText = error;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- skills

    /// <summary>Adds a skill, or changes the one with the same id. False when there is no room for another.</summary>
    public bool Keep(StudySkill skill)
    {
        bool isKept;
        lock (_gate) isKept = KeepUnlocked(skill);
        ErrorText = isKept ? null : NoRoomForSkills;
        Save();
        return isKept;
    }

    private bool KeepUnlocked(StudySkill skill)
    {
        var index = _skills.FindIndex(own => own.Id == skill.Id);
        if (index < 0 && _skills.Count >= StudySkill.MaximumSkills) return false;
        if (index < 0) _skills.Add(skill);
        else _skills[index] = skill;
        return true;
    }

    public void RemoveSkill(Guid id)
    {
        lock (_gate) _skills.RemoveAll(skill => skill.Id == id);
        Save();
    }

    /// <summary>Adds the skills of a shared file that the student doesn't have yet, by name. How many were added.</summary>
    public int ImportSkills(string path)
    {
        IReadOnlyList<StudySkill> found = [];
        try
        {
            // Looked at first, so a film chosen by mistake is not read into memory.
            if (new FileInfo(path) is { Exists: true, Length: <= StudySkill.MaximumFileBytes }) found = StudySkill.Importing(File.ReadAllBytes(path));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"A skill file could not be read: {problem.GetType().Name}");
        }
        if (found.Count == 0)
        {
            Say("No skills were found in that file.");
            return 0;
        }
        var added = 0;
        string? error = null;
        lock (_gate)
        {
            var have = _skills.Select(skill => skill.Name.ToLowerInvariant()).ToHashSet();
            foreach (var skill in found.Where(shared => have.Add(shared.Name.ToLowerInvariant())))
            {
                if (KeepUnlocked(skill))
                {
                    added++;
                    continue;
                }
                error = NoRoomForSkills;
                break;
            }
        }
        ErrorText = error;
        Save();
        return added;
    }

    // ---------------------------------------------------------------- routines

    /// <summary>Starts watching the clock. Free; a routine only runs when its time comes.</summary>
    public void StartRoutines()
    {
        lock (_gate)
        {
            if (_timer is not null || _isDisposed) return;
            _timer = _clock.CreateTimer(state => { _ = RunDueRoutineAsync(); }, null, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        }
    }

    /// <summary>False when there is no room for another.</summary>
    public bool AddRoutine(StudyRoutine routine)
    {
        bool hasRoom;
        lock (_gate)
        {
            hasRoom = _routines.Count < StudyRoutine.MaximumRoutines;
            if (hasRoom) _routines.Add(routine);
        }
        ErrorText = hasRoom ? null : $"That's {StudyRoutine.MaximumRoutines} routines. Remove one first.";
        Save();
        return hasRoom;
    }

    public void RemoveRoutine(Guid id)
    {
        lock (_gate) _routines.RemoveAll(routine => routine.Id == id);
        Save();
    }

    public void TurnRoutine(Guid id, bool on) => ChangeRoutine(id, routine => routine.Turned(on, _clock.GetUtcNow()));

    private void ChangeRoutine(Guid id, Func<StudyRoutine, StudyRoutine> change)
    {
        lock (_gate)
        {
            var index = _routines.FindIndex(routine => routine.Id == id);
            if (index < 0) return;
            _routines[index] = change(_routines[index]);
        }
        Save();
    }

    /// <summary>Runs the first routine whose time has come. Called every minute; nothing happens when none is due.</summary>
    internal async Task RunDueRoutineAsync()
    {
        var due = Routines.FirstOrDefault(routine => routine.IsDue(_clock.GetUtcNow(), _clock.LocalTimeZone));
        if (due is not null) await RunRoutineAsync(due.Id).ConfigureAwait(false);
    }

    /// <summary>Runs a routine now, also "Run now" on the page. One at a time; the answer becomes a note. Never throws.</summary>
    public async Task RunRoutineAsync(Guid id)
    {
        StudyRoutine? routine;
        lock (_gate)
        {
            routine = _routines.Find(r => r.Id == id);
            if (routine is null || _runningRoutine is not null || _isDisposed) return;
            _runningRoutine = id;
        }
        Changed?.Invoke();
        try
        {
            if (!_studyMode().MayWrite()) throw new SkillException(MayNotWrite);
            var (text, rupees) = await AnswerAsync(routine.Request, routine.Subject, null, RoutineOutputTokens, _closing.Token).ConfigureAwait(false);
            var now = _clock.GetLocalNow();
            var title = routine.NoteTitle(now);
            try
            {
                lock (_noteGate)
                {
                    if (_isDisposed) return;
                    _library.SaveNote(title, $"# {title}\n\n{text}");
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"The note of a routine could not be saved: {error.GetType().Name}");
                throw new SkillException("The note couldn't be saved.");
            }
            ChangeRoutine(id, r => r.Finished(now, rupees));
            _log.Info("Routine: done");
        }
        catch (Exception) when (_isDisposed)
        {
            // Thambi is closing. The routine is still due, and runs when it is opened again in time.
        }
        catch (Exception error)
        {
            _log.Warn($"Routine: failed ({error.GetType().Name})");
            ChangeRoutine(id, r => r.Failed(_clock.GetUtcNow(), StudyAi.FriendlyError(error)));
        }
        finally
        {
            lock (_gate) _runningRoutine = null;
            Changed?.Invoke();
        }
    }

    // ---------------------------------------------------------------- longer jobs

    /// <summary>
    /// The parts of a revision pack over a subject, to show with their cost before <see cref="AddJob"/>.
    /// Null when there is nothing to read in it. A moment's work for a large subject: not on the UI thread.
    /// </summary>
    public StudyJob? PrepareRevisionPack(string subject) => StudyJob.RevisionPack(subject,
        _library.Passages(subject, null).Where(p => p.Material.Kind != MaterialKind.Note).Select(p => (p.Material.Title, p.Passage.Page, p.Passage.Text)),
        _clock.GetUtcNow());

    /// <summary>Keeps a job the student has seen the cost of, and starts it.</summary>
    public void AddJob(StudyJob job)
    {
        lock (_gate)
        {
            _jobs.Insert(0, job);
            // Old finished jobs go; their notes stay.
            while (_jobs.Count > MaximumJobs)
            {
                var last = _jobs.FindLastIndex(old => old.State is StudyJobState.Finished or StudyJobState.Failed);
                if (last < 0) break;
                _jobs.RemoveAt(last);
            }
        }
        Save();
        StartJob(job.Id);
    }

    /// <summary>Starts a job or carries on with it. One at a time; nothing happens while another is running.</summary>
    public void StartJob(Guid id)
    {
        var mayWrite = _studyMode().MayWrite();
        JobRun? run = null;
        lock (_gate)
        {
            var index = _jobs.FindIndex(j => j.Id == id);
            if (_isDisposed || _run is not null || index < 0 || _jobs[index].State == StudyJobState.Finished) return;
            var job = _jobs[index];
            if (!mayWrite)
            {
                _jobs[index] = job with { State = StudyJobState.Stopped, Message = MayNotWrite };
            }
            else
            {
                _jobs[index] = job with
                {
                    State = StudyJobState.Running,
                    Message = null,
                    // Carrying on tries the parts that failed again.
                    Parts = job.Parts.Select(part => part.Result is null ? part with { Failures = 0 } : part).ToArray(),
                    LimitRupees = job.WouldPassLimit ? Math.Ceiling(job.SpentRupees * 2) : job.LimitRupees,
                };
                _run = run = new JobRun(id);
            }
        }
        Save();
        if (run is not null) JobWork = Task.Run(() => WorkAsync(run));
    }

    /// <summary>Stops a running job at once. What is done becomes its note; the task ends when that is written.</summary>
    public Task StopJob(Guid id)
    {
        JobRun run;
        StudyJob stopped;
        lock (_gate)
        {
            if (_run is not { } current || current.JobId != id) return Task.CompletedTask;
            run = current;
            _run = null;
            var index = _jobs.FindIndex(job => job.Id == id);
            if (index < 0) return Task.CompletedTask;
            stopped = _jobs[index] = _jobs[index] with { State = StudyJobState.Stopped, Message = "Stopped. It can carry on from here." };
        }
        run.Stop.Cancel();
        Save();
        return Task.Run(() => WriteNote(stopped));
    }

    /// <summary>Takes a job off the list. Its note stays.</summary>
    public Task RemoveJob(Guid id)
    {
        var stopping = StopJob(id);
        lock (_gate) _jobs.RemoveAll(job => job.Id == id);
        Save();
        return stopping;
    }

    /// <summary>The job of a run, or null once that run was stopped.</summary>
    private StudyJob? JobOf(JobRun run)
    {
        lock (_gate) return ReferenceEquals(_run, run) ? _jobs.Find(job => job.Id == run.JobId) : null;
    }

    /// <summary>Changes the job of a run. Null, and nothing changed, once that run was stopped.</summary>
    private StudyJob? ChangeJob(JobRun run, Func<StudyJob, StudyJob> change, bool ends = false)
    {
        StudyJob changed;
        lock (_gate)
        {
            if (!ReferenceEquals(_run, run)) return null;
            if (ends) _run = null;
            var index = _jobs.FindIndex(job => job.Id == run.JobId);
            if (index < 0) return null;
            changed = change(_jobs[index]);
            _jobs[index] = changed;
        }
        Save();
        return changed;
    }

    private void EndJob(JobRun run, StudyJobState state, string? message)
    {
        if (ChangeJob(run, job => job with { State = state, Message = message }, ends: true) is not { } ended) return;
        WriteNote(ended);
        _log.Info($"Job: {ended.DoneCount} of {ended.Parts.Count} parts");
    }

    private async Task WorkAsync(JobRun run)
    {
        try
        {
            var failuresInARow = 0;
            while (JobOf(run) is { NextPart: { } partIndex } job)
            {
                if (job.WouldPassLimit)
                {
                    EndJob(run, StudyJobState.Stopped, $"Stopped at its limit of ₹{job.LimitRupees.ToString("0", CultureInfo.InvariantCulture)}. Carry on to raise it.");
                    return;
                }
                var part = job.Parts[partIndex];
                try
                {
                    var (text, rupees) = await AnswerAsync(part.Request, job.Subject, part.Document, StudyJob.OutputTokensPerPart, run.Stop.Token).ConfigureAwait(false);
                    failuresInARow = 0;
                    ChangeJob(run, j => j.WithPart(partIndex, p => p with { Result = text, Rupees = p.Rupees + rupees }));
                }
                catch (Exception) when (run.Stop.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception error)
                {
                    failuresInARow++;
                    _log.Warn($"A part of a job failed: {error.GetType().Name}");
                    ChangeJob(run, j => j.WithPart(partIndex, p => p with { Failures = p.Failures + 1 }));
                    if (failuresInARow >= FailuresBeforeGivingUp)
                    {
                        EndJob(run, StudyJobState.Failed, $"{StudyAi.FriendlyError(error)} It can carry on from here.");
                        return;
                    }
                    await Task.Delay(RetryDelay * failuresInARow, run.Stop.Token).ConfigureAwait(false);
                }
            }
            if (JobOf(run) is not { } done) return;
            var missing = done.Parts.Count - done.DoneCount;
            EndJob(run, missing == 0 ? StudyJobState.Finished : StudyJobState.Failed,
                missing == 0 ? null : $"{missing} of {done.Parts.Count} parts couldn't be done. Carry on tries them again.");
        }
        catch (OperationCanceledException) when (run.Stop.IsCancellationRequested)
        {
            // Stopped while waiting to try again. Whoever stopped it has already said so.
        }
        catch (Exception error)
        {
            // Never leave a job that says it is running when it isn't.
            _log.Warn($"A job ended early: {error.GetType().Name}");
            EndJob(run, StudyJobState.Failed, "Something went wrong. It can carry on from here.");
        }
    }

    /// <summary>What is done so far, kept as one note that grows.</summary>
    private void WriteNote(StudyJob snapshot)
    {
        lock (_noteGate)
        {
            StudyJob? kept;
            lock (_gate) kept = _jobs.Find(j => j.Id == snapshot.Id);
            var job = kept ?? snapshot; // taken off the list meanwhile: its note is still written
            if (job.DoneCount == 0 || _isDisposed) return;
            string path;
            try
            {
                path = job.NotePath is { } existing && _library.UpdateNote(existing, job.Markdown) ? existing : _library.SaveNote(job.Title, job.Markdown);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"The note of a job could not be saved: {error.GetType().Name}");
                Note(job.Id, j => j with { Message = "The note couldn't be saved. Is the disk full?" });
                return;
            }
            if (path != job.NotePath) Note(job.Id, j => j with { NotePath = path });
        }

        void Note(Guid id, Func<StudyJob, StudyJob> change)
        {
            lock (_gate)
            {
                var index = _jobs.FindIndex(j => j.Id == id);
                if (index < 0) return;
                _jobs[index] = change(_jobs[index]);
            }
            Save();
        }
    }

    // ---------------------------------------------------------------- one request

    /// <summary>The student's own materials searched for one request (or the text of one part), then one answer.</summary>
    private async Task<(string Text, double Rupees)> AnswerAsync(string request, string? subject, string? document, int maximumOutputTokens, CancellationToken cancellationToken)
    {
        IReadOnlyList<StudySource> sources = [];
        string? material = null;
        if (document is not null)
        {
            material = StudySkillRequest.MaterialBlock(document);
        }
        else
        {
            (sources, _) = await _library.FindSourcesAsync(request, subject, SourcesPerRequest, cancellationToken).ConfigureAwait(false);
            if (!_library.IsEmpty) material = StudyLibrary.PromptSection(sources, _studyMode(), isSpoken: false);
        }
        var reply = await StudyAi.CompleteAsync(_model, Prompts.StudyChatSystemPrompt + _language(true), material, request, maximumOutputTokens, cancellationToken).ConfigureAwait(false);
        var text = reply.Text.Trim();
        if (text.Length == 0) throw new SkillException("The AI gave no answer.");
        return (document is null ? StudySkillRequest.WithSourceNames(text, sources) : text, reply.Rupees);
    }

    // ---------------------------------------------------------------- file

    private void Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                var stored = JsonSerializer.Deserialize<StoredSkills>(DataFiles.ReadText(_file), StoredJson.Options) ?? throw new JsonException();
                (_skills, _routines, _jobs) = stored.Read();
                return;
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            _fileIsUnreadable = true;
            _log.Warn($"Skills could not be read: {error.GetType().Name}");
        }
        _skills = StudySkill.Starters.ToList();
    }

    /// <summary>
    /// Saves everything. A full disk or a locked file is logged, not thrown: it is called from button
    /// handlers, and all of it is still in memory, so the next save that works writes it.
    /// </summary>
    private void Save()
    {
        lock (_saveGate)
        {
            // Once Thambi is closing nothing is written any more: the folder may be about to be erased.
            if (_isDisposed) return;
            StoredSkills stored;
            lock (_gate) stored = StoredSkills.From(_skills, _routines, _jobs);
            var temporary = $"{_file}.{Guid.NewGuid():N}.tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                if (_fileIsUnreadable)
                {
                    // Kept beside the new one instead of written over. When it can't be moved, nothing is saved.
                    if (File.Exists(_file)) File.Move(_file, $"{_file}.bad-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: false);
                    _fileIsUnreadable = false;
                }
                DataFiles.WriteToDisk(temporary, JsonSerializer.Serialize(stored, StoredJson.Options));
                File.Move(temporary, _file, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Skills could not be saved: {error.GetType().Name}");
                ErrorText = "What you changed in Skills couldn't be saved. Is the disk full?";
                try { File.Delete(temporary); } catch (Exception delete) when (delete is IOException or UnauthorizedAccessException) { }
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Stops everything. After this nothing is written any more.</summary>
    public void Dispose()
    {
        // Waits for a note or a save that is under way.
        lock (_noteGate)
            lock (_saveGate) _isDisposed = true;
        JobRun? run;
        lock (_gate)
        {
            run = _run;
            _run = null;
            _timer?.Dispose();
        }
        // The job stays "running" in the file; it is shown as stopped when Thambi opens again.
        run?.Stop.Cancel();
        _closing.Cancel();
    }
}

/// <summary>skills.json as the Mac writes it (Swift Codable): camelCase keys, dates as seconds since 1 January 2001.</summary>
internal sealed class StoredSkills
{
    public List<StoredSkill>? Skills { get; set; }
    public List<StoredRoutine>? Routines { get; set; }
    public List<StoredJob>? Jobs { get; set; }

    public static StoredSkills From(IEnumerable<StudySkill> skills, IEnumerable<StudyRoutine> routines, IEnumerable<StudyJob> jobs) => new()
    {
        Skills = skills.Select(StoredSkill.From).ToList(),
        Routines = routines.Select(StoredRoutine.From).ToList(),
        Jobs = jobs.Select(StoredJob.From).ToList(),
    };

    /// <summary>
    /// Throws <see cref="JsonException"/> when anything in it is not what it should be, as the Mac does:
    /// the whole file is then kept aside, rather than some of it dropped without a word.
    /// </summary>
    public (List<StudySkill> Skills, List<StudyRoutine> Routines, List<StudyJob> Jobs) Read() =>
        (Needed(Skills).Select(skill => Needed(skill).ToSkill()).ToList(),
         Needed(Routines).Select(routine => Needed(routine).ToRoutine()).ToList(),
         Needed(Jobs).Select(job => Needed(job).ToJob()).ToList());

    public static T Needed<T>(T? value) where T : class => value ?? throw new JsonException();

    public static string Id(Guid id) => id.ToString("D").ToUpperInvariant();
    public static Guid Id(string? text) => Guid.TryParse(text, out var id) ? id : throw new JsonException();

    public static double Seconds(DateTimeOffset date) => (date - StoredJson.AppleReferenceDate).TotalSeconds;
    public static DateTimeOffset Date(double seconds)
    {
        // Such a date is no date: AddSeconds would throw something else.
        if (!(Math.Abs(seconds) < 6e10)) throw new JsonException();
        return StoredJson.AppleReferenceDate.AddSeconds(seconds);
    }

    /// <summary>"RevisionPack" is "revisionPack" in the file.</summary>
    public static string Name<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
    public static T Value<T>(string? name) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
            if (Name(value) == name) return value;
        throw new JsonException();
    }
}

internal sealed class StoredSkill
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Prompt { get; set; }

    public static StoredSkill From(StudySkill skill) => new() { Id = StoredSkills.Id(skill.Id), Name = skill.Name, Prompt = skill.Prompt };

    public StudySkill ToSkill() => new(StoredSkills.Id(Id), StoredSkills.Needed(Name), StoredSkills.Needed(Prompt));
}

internal sealed class StoredRoutine
{
    public string? Id { get; set; }
    public string? Request { get; set; }
    public string? Subject { get; set; }
    public string? Repeats { get; set; }
    public int Weekday { get; set; } = 2;
    public int MinutesOfDay { get; set; }
    public bool IsOn { get; set; }
    public double CreatedAt { get; set; }
    public double? LastRunAt { get; set; }
    public int FailuresInARow { get; set; }
    public string? PausedBecause { get; set; }
    public double SpentRupees { get; set; }

    public static StoredRoutine From(StudyRoutine routine) => new()
    {
        Id = StoredSkills.Id(routine.Id),
        Request = routine.Request,
        Subject = routine.Subject,
        Repeats = StoredSkills.Name(routine.Repeats),
        Weekday = routine.Weekday,
        MinutesOfDay = routine.MinutesOfDay,
        IsOn = routine.IsOn,
        CreatedAt = StoredSkills.Seconds(routine.CreatedAt),
        LastRunAt = routine.LastRunAt is { } last ? StoredSkills.Seconds(last) : null,
        FailuresInARow = routine.FailuresInARow,
        PausedBecause = routine.PausedBecause,
        SpentRupees = routine.SpentRupees,
    };

    public StudyRoutine ToRoutine() => new()
    {
        Id = StoredSkills.Id(Id),
        Request = StoredSkills.Needed(Request),
        Subject = Subject,
        Repeats = StoredSkills.Value<RoutineRepeats>(Repeats),
        Weekday = Weekday,
        MinutesOfDay = MinutesOfDay,
        IsOn = IsOn,
        CreatedAt = StoredSkills.Date(CreatedAt),
        LastRunAt = LastRunAt is { } last ? StoredSkills.Date(last) : null,
        FailuresInARow = FailuresInARow,
        PausedBecause = PausedBecause,
        SpentRupees = SpentRupees,
    };
}

internal sealed class StoredJob
{
    public string? Id { get; set; }
    public string? Kind { get; set; }
    public string? Title { get; set; }
    public string? Subject { get; set; }
    public List<StoredJobPart>? Parts { get; set; }
    public string? State { get; set; }
    public double LimitRupees { get; set; }
    public double CreatedAt { get; set; }
    public string? Message { get; set; }
    public string? NotePath { get; set; }

    public static StoredJob From(StudyJob job) => new()
    {
        Id = StoredSkills.Id(job.Id),
        Kind = StoredSkills.Name(job.Kind),
        Title = job.Title,
        Subject = job.Subject,
        Parts = job.Parts.Select(StoredJobPart.From).ToList(),
        State = StoredSkills.Name(job.State),
        LimitRupees = job.LimitRupees,
        CreatedAt = StoredSkills.Seconds(job.CreatedAt),
        Message = job.Message,
        NotePath = job.NotePath,
    };

    public StudyJob ToJob()
    {
        var state = StoredSkills.Value<StudyJobState>(State);
        // A job cut off by quitting waits to be carried on; it never restarts by itself.
        var wasCutOff = state == StudyJobState.Running;
        return new StudyJob
        {
            Id = StoredSkills.Id(Id),
            Kind = StoredSkills.Value<StudyJobKind>(Kind),
            Title = StoredSkills.Needed(Title),
            Subject = Subject,
            Parts = StoredSkills.Needed(Parts).Select(part => StoredSkills.Needed(part).ToPart()).ToArray(),
            State = wasCutOff ? StudyJobState.Stopped : state,
            LimitRupees = LimitRupees,
            CreatedAt = StoredSkills.Date(CreatedAt),
            Message = wasCutOff ? "Stopped when Thambi quit. It can carry on from here." : Message,
            NotePath = NotePath,
        };
    }
}

internal sealed class StoredJobPart
{
    public string? Title { get; set; }
    public string? Request { get; set; }
    public string? Document { get; set; }
    public string? Result { get; set; }
    public double Rupees { get; set; }
    public int Failures { get; set; }

    public static StoredJobPart From(StudyJobPart part) => new()
    {
        Title = part.Title,
        Request = part.Request,
        Document = part.Document,
        Result = part.Result,
        Rupees = part.Rupees,
        Failures = part.Failures,
    };

    public StudyJobPart ToPart() => new(StoredSkills.Needed(Title), StoredSkills.Needed(Request), Document) { Result = Result, Rupees = Rupees, Failures = Failures };
}
