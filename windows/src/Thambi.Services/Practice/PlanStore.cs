using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Planner;
using Thambi.Core.Routing;
using Thambi.Core.Sync;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

/// <summary>One exam plan (SavedStudyPlan in StudyPlanStore.swift).</summary>
public sealed record SavedStudyPlan
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Subject { get; init; }
    public required DateOnly ExamDate { get; init; }
    public required IReadOnlyList<string> Units { get; init; }
    public IReadOnlyList<Guid> PaperMaterialIds { get; init; } = [];
    public IReadOnlyList<RepeatedQuestion> Questions { get; init; } = [];
    public IReadOnlyList<PlanDay> Days { get; init; } = [];
    public IReadOnlySet<string> DoneTaskIds { get; init; } = new HashSet<string>();
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

    public IReadOnlyList<WeightedUnit> WeightedUnits
    {
        get
        {
            var weights = StudyPapers.UnitWeights(Questions, Units).ToDictionary(w => w.Unit, w => w.Marks);
            return Units.Select(u => new WeightedUnit(u, weights.GetValueOrDefault(u))).ToArray();
        }
    }

    public IReadOnlyList<PlanTask> TasksOn(DateOnly day) => Days.FirstOrDefault(d => d.Date == day)?.Tasks ?? [];

    public (int Done, int Total) Progress
    {
        get
        {
            var ids = Days.SelectMany(d => d.Tasks.Select(t => t.IdOn(d.Key))).ToArray();
            return (ids.Count(DoneTaskIds.Contains), ids.Length);
        }
    }
}

public sealed record TodayTask(SavedStudyPlan Plan, PlanTask Task, bool IsDone);

/// <summary>
/// Exam plans (StudyPlanStore.swift), one per subject, in Practice\plans.json in the Mac's format.
/// Finding repeated questions and spreading the days is free and happens on this PC; sorting
/// questions into units with the AI is optional and one small call (questions and unit names only).
/// </summary>
public sealed class PlanStore
{
    public const int RepeatedQuestionsKept = 60;
    public const int QuestionsSortedByAi = 40;

    private readonly string _file;
    private readonly IAnswerModel _model;
    private readonly StudyLibraryStore _library;
    private readonly MaterialReader _reader;
    private readonly Func<DateOnly> _today;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private List<SavedStudyPlan> _plans = [];
    private bool _fileIsUnreadable;
    private readonly SavedItems<SavedStudyPlan> _saved = new();
    private int _isWorking;
    private readonly StudyProgressStore? _progress;

    public PlanStore(string practiceDirectory, IAnswerModel model, StudyLibraryStore library, MaterialReader reader,
        Func<DateOnly>? today = null, IThambiLog? log = null, StudyProgressStore? progress = null)
    {
        _progress = progress;
        _file = Path.Combine(practiceDirectory, "plans.json");
        _model = model;
        _library = library;
        _reader = reader;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        _log = log ?? NullLog.Instance;
        Load();
        _saved.Remember(_plans);
    }

    public event Action? Changed;

    public string? ErrorText { get; private set; }
    public bool IsWorking => Volatile.Read(ref _isWorking) == 1;

    public IReadOnlyList<SavedStudyPlan> Plans { get { lock (_gate) return _plans.ToArray(); } }

    public SavedStudyPlan? PlanFor(string subject) { lock (_gate) return _plans.FirstOrDefault(p => p.Subject == subject); }

    // ---------------------------------------------------------------- making a plan

    /// <summary>Reads the chosen papers again (stored passages overlap and would count a question twice) and builds the plan. Free.</summary>
    public async Task MakePlanAsync(string subject, DateOnly examDate, IReadOnlyList<string> units, IReadOnlyList<Guid> paperMaterialIds,
        CancellationToken cancellationToken = default)
    {
        if (units.Count == 0) return;
        if (StudyDay.DaysBetween(_today(), examDate) < 1)
        {
            ErrorText = "Choose an exam date after today.";
            Changed?.Invoke();
            return;
        }
        if (Interlocked.Exchange(ref _isWorking, 1) == 1) return;
        ErrorText = null;
        Changed?.Invoke();
        try
        {
            var papers = _library.Materials.Where(m => paperMaterialIds.Contains(m.Id)).ToArray();
            var found = new List<PaperQuestion>();
            foreach (var paper in papers)
            {
                try
                {
                    // Reading a long PDF takes seconds, and this is called from the window's thread.
                    var text = await Task.Run(() => _reader.ReadAsync(paper.SourcePath, paper.Kind, cancellationToken), cancellationToken).ConfigureAwait(false);
                    found.AddRange(StudyPapers.Questions(string.Join("\n", text.PageTexts), paper.Title));
                }
                // Whatever is wrong with one file: the plan is made from the others.
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _log.Warn($"A paper could not be read again: {error.GetType().Name}");
                }
            }
            var repeated = StudyPapers.RepeatedQuestions(found).Take(RepeatedQuestionsKept).ToArray();
            var plan = new SavedStudyPlan
            {
                Subject = subject,
                ExamDate = examDate,
                Units = units.ToArray(),
                PaperMaterialIds = paperMaterialIds.ToArray(),
                Questions = StudyUnits.MatchByWords(repeated, units),
            };
            plan = plan with { Days = StudyPlanBuilder.Plan(plan.WeightedUnits, _today(), examDate) };
            if (papers.Length > 0 && found.Count == 0)
                ErrorText = "No numbered questions were found in those papers, so every unit counts the same.";
            // Ticks on the same task and day survive a rebuilt plan.
            if (PlanFor(subject) is { } old) plan = plan with { Id = old.Id, DoneTaskIds = old.DoneTaskIds };
            lock (_gate)
            {
                _plans.RemoveAll(p => p.Subject == subject);
                _plans.Add(plan);
                _plans.Sort((a, b) => a.ExamDate.CompareTo(b.ExamDate));
            }
            Save();
        }
        catch (OperationCanceledException) { }
        finally
        {
            Volatile.Write(ref _isWorking, 0);
            Changed?.Invoke();
        }
    }

    /// <summary>One small AI call places the questions no unit name matched, then the days are spread again.</summary>
    public async Task SortQuestionsWithAiAsync(Guid planId, CancellationToken cancellationToken = default)
    {
        if (Plans.FirstOrDefault(p => p.Id == planId) is not { Questions.Count: > 0 } plan) return;
        if (Interlocked.Exchange(ref _isWorking, 1) == 1) return;
        ErrorText = null;
        Changed?.Invoke();
        try
        {
            var top = plan.Questions.Take(QuestionsSortedByAi).ToArray();
            var reply = await _model.StreamAsync(new AnswerRequest
            {
                Model = ModelRouter.HaikuModelId,
                SystemPrompt = StudyPapers.UnitMappingSystemPrompt,
                UserPrompt = StudyPapers.UnitMappingPrompt(top, plan.Units),
                MaximumOutputTokens = 1_200,
            }, null, cancellationToken).ConfigureAwait(false);
            var mapped = StudyPapers.ApplyUnitMapping(reply.Text, top, plan.Units);
            Change(planId, p =>
            {
                var updated = p with { Questions = [.. mapped, .. p.Questions.Skip(mapped.Count)] };
                return updated with { Days = CatchUpDays(updated) };
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            _log.Warn($"Sorting questions failed: {error.GetType().Name}");
            ErrorText = StudyAi.FriendlyError(error);
        }
        finally
        {
            Volatile.Write(ref _isWorking, 0);
            Changed?.Invoke();
        }
    }

    // ---------------------------------------------------------------- following it

    public void SetDone(Guid planId, PlanTask task, DateOnly day, bool isDone)
    {
        Change(planId, p =>
        {
            var done = p.DoneTaskIds.ToHashSet();
            if (isDone) done.Add(task.IdOn(StudyDay.Key(day))); else done.Remove(task.IdOn(StudyDay.Key(day)));
            return p with { DoneTaskIds = done };
        });
        if (isDone) _progress?.RecordReview();
    }

    public int MissedCount(SavedStudyPlan plan) => StudyPlanProgress.Missed(plan.Days, plan.DoneTaskIds, _today()).Count;

    /// <summary>Spreads what is left over the days that are left.</summary>
    public void CatchUp(Guid planId) => Change(planId, p => p with { Days = CatchUpDays(p) });

    public void Remove(Guid planId)
    {
        lock (_gate) _plans.RemoveAll(p => p.Id == planId);
        Save();
    }

    /// <summary>Today's tasks across every plan whose exam is still ahead.</summary>
    public IReadOnlyList<TodayTask> TodaysTasks()
    {
        var today = _today();
        return Plans.Where(p => p.ExamDate >= today)
            .SelectMany(p => p.TasksOn(today).Select(t => new TodayTask(p, t, p.DoneTaskIds.Contains(t.IdOn(StudyDay.Key(today))))))
            .ToArray();
    }

    /// <summary>The plan as an .ics file the student can open in any calendar.</summary>
    public string CalendarFile(SavedStudyPlan plan) => StudyPlanProgress.CalendarFile(plan.Subject, plan.Days, plan.ExamDate, DateTimeOffset.Now);

    private IReadOnlyList<PlanDay> CatchUpDays(SavedStudyPlan plan) =>
        StudyPlanProgress.CatchUp(plan.WeightedUnits, StudyPlanProgress.LearnedUnits(plan.Days, plan.DoneTaskIds), _today(), plan.ExamDate);

    private void Change(Guid planId, Func<SavedStudyPlan, SavedStudyPlan> edit)
    {
        lock (_gate)
        {
            var index = _plans.FindIndex(p => p.Id == planId);
            if (index < 0) return;
            _plans[index] = edit(_plans[index]);
        }
        Save();
    }

    // ---------------------------------------------------------------- the phone (Cloud/PhoneSyncStores.cs)

    /// <summary>How the plans file was found at the start.</summary>
    public StoreFile FileAtStart { get; private set; } = StoreFile.Read;

    /// <summary>
    /// Tasks that were ticked on the phone, or whose tick was taken back there. The phone counts them for
    /// the streak itself, so they are no review of this PC. Throws when the file can't be written, and
    /// then nothing has changed.
    /// </summary>
    public void TakeFromPhone(IReadOnlyList<SyncAction.SetTick> ticks)
    {
        var isChanged = false;
        lock (_gate)
        {
            var plans = _plans.ToList();
            foreach (var tick in ticks)
            {
                var index = plans.FindIndex(plan => SyncId.Text(plan.Id) == tick.Plan);
                if (index < 0 || plans[index].DoneTaskIds.Contains(tick.TaskId) == tick.Done) continue;
                var done = plans[index].DoneTaskIds.ToHashSet();
                if (tick.Done) done.Add(tick.TaskId); else done.Remove(tick.TaskId);
                plans[index] = plans[index] with { DoneTaskIds = done };
                isChanged = true;
            }
            if (isChanged)
            {
                WriteFile(plans);
                _plans = plans;
                _saved.Remember(plans);
            }
        }
        if (isChanged) Changed?.Invoke();
    }

    /// <summary>Whether the file holds every plan and tick there is now. What a failed save left out is written first.</summary>
    public bool IsSaved()
    {
        lock (_gate)
        {
            if (_saved.Are(_plans)) return true;
            try
            {
                if (!File.Exists(_file) || File.ReadAllText(_file) != FileText(_plans)) WriteFile(_plans);
                _saved.Remember(_plans);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Study plans are not saved yet: {error.GetType().Name}");
                return false;
            }
        }
    }

    private static string FileText(List<SavedStudyPlan> plans) => JsonSerializer.Serialize(plans.Select(StoredPlan.From).ToList(), StoredJson.Options);

    /// <summary>Call with <see cref="_gate"/> held. An unreadable file is kept beside the new one.</summary>
    private void WriteFile(List<SavedStudyPlan> plans)
    {
        if (_fileIsUnreadable && File.Exists(_file)) File.Copy(_file, _file + ".unreadable", overwrite: true);
        _fileIsUnreadable = false;
        DataFiles.Write(_file, FileText(plans));
    }

    // ---------------------------------------------------------------- file

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) { FileAtStart = StoreFile.Missing; return; }
            var stored = JsonSerializer.Deserialize<List<StoredPlan>>(DataFiles.ReadText(_file), StoredJson.Options) ?? [];
            _plans = stored.OfType<StoredPlan>().Select(s => s.ToPlan()).OfType<SavedStudyPlan>().OrderBy(p => p.ExamDate).ToList();
        }
        // Whatever a damaged file does to the reading of it, Thambi still has to start.
        catch (Exception error)
        {
            _fileIsUnreadable = true;
            FileAtStart = error is IOException or UnauthorizedAccessException ? StoreFile.OutOfReach : StoreFile.Damaged;
            _log.Warn($"Study plans could not be read: {error.GetType().Name}");
        }
    }

    private void Save()
    {
        lock (_gate)
        {
            WriteFile(_plans);
        }
        Changed?.Invoke();
    }
}

/// <summary>A plan as the Mac writes it (Swift Codable): dates are seconds since 2001, the exam date is local midnight.</summary>
internal sealed class StoredPlan
{
    public string Id { get; set; } = "";
    public string Subject { get; set; } = "";
    public double ExamDate { get; set; }
    public List<string> Units { get; set; } = [];
    [JsonPropertyName("paperMaterialIDs")] public List<string> PaperMaterialIds { get; set; } = [];
    public List<StoredQuestion> Questions { get; set; } = [];
    public List<StoredDay> Days { get; set; } = [];
    [JsonPropertyName("doneTaskIDs")] public List<string> DoneTaskIds { get; set; } = [];
    public double CreatedAt { get; set; }

    internal sealed class StoredQuestion
    {
        public string Text { get; set; } = "";
        public int AskedCount { get; set; }
        public List<string> Years { get; set; } = [];
        public int? Marks { get; set; }
        public string? Unit { get; set; }
        public string? Topic { get; set; }
    }

    internal sealed class StoredDay
    {
        public string DayKey { get; set; } = "";
        public List<StoredTask> Tasks { get; set; } = [];
    }

    internal sealed class StoredTask
    {
        public string Kind { get; set; } = "learn";
        public string? Unit { get; set; }
    }

    public static StoredPlan From(SavedStudyPlan plan) => new()
    {
        Id = plan.Id.ToString("D").ToUpperInvariant(),
        Subject = plan.Subject,
        ExamDate = Seconds(new DateTimeOffset(plan.ExamDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local))),
        Units = [.. plan.Units],
        PaperMaterialIds = plan.PaperMaterialIds.Select(id => id.ToString("D").ToUpperInvariant()).ToList(),
        Questions = plan.Questions.Select(q => new StoredQuestion
        {
            Text = q.Text, AskedCount = q.AskedCount, Years = [.. q.Years], Marks = q.Marks, Unit = q.Unit, Topic = q.Topic,
        }).ToList(),
        Days = plan.Days.Select(d => new StoredDay
        {
            DayKey = d.Key,
            Tasks = d.Tasks.Select(t => new StoredTask { Kind = PlanTask.RawKind(t.Kind), Unit = t.Unit }).ToList(),
        }).ToList(),
        DoneTaskIds = plan.DoneTaskIds.Order(StringComparer.Ordinal).ToList(),
        CreatedAt = Seconds(plan.CreatedAt),
    };

    public SavedStudyPlan? ToPlan()
    {
        if (!Guid.TryParse(Id, out var id)) return null;
        return new SavedStudyPlan
        {
            Id = id,
            // A damaged file can say null.
            Subject = Subject ?? "",
            ExamDate = DateOnly.FromDateTime((DataFiles.FromAppleSeconds(ExamDate) ?? StoredJson.AppleReferenceDate).ToLocalTime().DateTime),
            Units = Units ?? [],
            PaperMaterialIds = PaperMaterialIds.Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToArray(),
            Questions = Questions.Select(q => new RepeatedQuestion
            {
                Text = q.Text, AskedCount = q.AskedCount, Years = q.Years, Marks = q.Marks, Unit = q.Unit, Topic = q.Topic,
            }).ToArray(),
            Days = Days.Select(d => StudyDay.FromKey(d.DayKey) is { } date
                    ? new PlanDay(date, d.Tasks.Select(t => PlanTask.KindFromRaw(t.Kind) is { } kind ? new PlanTask(kind, t.Unit) : null).OfType<PlanTask>().ToArray())
                    : null)
                .OfType<PlanDay>().ToArray(),
            DoneTaskIds = DoneTaskIds.ToHashSet(),
            CreatedAt = DataFiles.FromAppleSeconds(CreatedAt) ?? StoredJson.AppleReferenceDate,
        };
    }

    private static double Seconds(DateTimeOffset date) => (date - StoredJson.AppleReferenceDate).TotalSeconds;
}
