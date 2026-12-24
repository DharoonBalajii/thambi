using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

/// <summary>
/// The student's answers (StudyInsightsStore.swift), in Practice\attempts.json in the Mac's format:
/// the notebook of mistakes and the topics that go wrong most.
/// </summary>
public sealed class InsightsStore : IPracticeInsights
{
    private readonly string _file;
    private readonly StudyLibraryStore _library;
    private readonly PlanStore _plans;
    private readonly IThambiLog _log;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _gate = new();
    private readonly List<StudyAttempt> _attempts = [];
    private bool _isLoaded;

    public InsightsStore(string practiceDirectory, StudyLibraryStore library, PlanStore plans, IThambiLog? log = null, Func<DateTimeOffset>? now = null)
    {
        _file = Path.Combine(practiceDirectory, "attempts.json");
        _library = library;
        _plans = plans;
        _log = log ?? NullLog.Instance;
        _now = now ?? (() => DateTimeOffset.Now);
        lock (_gate) LoadUnlocked();
    }

    public event Action? Changed;

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<StudyAttempt> Attempts { get { lock (_gate) return _attempts.ToArray(); } }

    // ---------------------------------------------------------------- recording

    /// <summary>Remembers one answer: from a quiz, a mistake tried again, a teach-back or one of its follow-up questions.</summary>
    /// <param name="materialTitle">The topic when the question belongs to no unit of the subject's plan.</param>
    public void Record(string subject, string question, string expected, string studentAnswer, AnswerVerdict verdict,
        string? materialTitle = null, string? sourceLabel = null, bool wasSure = false)
    {
        var attempt = new StudyAttempt
        {
            At = _now(),
            Subject = subject,
            Topic = TopicOf(subject, question + " " + expected, materialTitle),
            Question = question,
            Expected = expected,
            StudentAnswer = studentAnswer,
            Verdict = verdict,
            SourceLabel = sourceLabel,
            WasSure = wasSure,
        };
        Change(attempts =>
        {
            attempts.Add(attempt);
            if (attempts.Count > StudyInsights.MaximumAttempts) attempts.RemoveRange(0, attempts.Count - StudyInsights.MaximumAttempts);
        });
    }

    void IPracticeInsights.Record(PracticeAttempt attempt) => Record(attempt.Subject, attempt.Question, attempt.Expected, attempt.StudentAnswer,
        attempt.Verdict, attempt.MaterialTitle, attempt.SourceLabel, attempt.WasSure);

    /// <summary>"Got it now": the mistake leaves the notebook. The same question missed twice is one entry there, so both go.</summary>
    public void Resolve(Guid id) => Change(attempts =>
    {
        if (attempts.Find(a => a.Id == id) is not { } resolved) return;
        for (var i = 0; i < attempts.Count; i++)
            if (StudyInsights.IsSameQuestion(attempts[i], resolved)) attempts[i] = attempts[i] with { IsResolved = true };
    });

    /// <summary>Drops every answer of a subject, when the subject itself is taken out.</summary>
    public void Forget(string subject) => Change(attempts => attempts.RemoveAll(a => a.Subject == subject));

    // ---------------------------------------------------------------- reading

    public IReadOnlyList<StudyAttempt> Mistakes(string? subject = null) => StudyInsights.Mistakes(Attempts, subject);

    /// <summary>The weakest first. Cards forgotten in review count too.</summary>
    /// <param name="cards">All flashcards (PracticeStore.Cards()).</param>
    public IReadOnlyList<WeakTopic> WeakTopics(IReadOnlyList<StudyCard> cards, string? subject = null)
    {
        var titles = _library.Materials.DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.Title);
        var lapses = cards.Where(card => card.LapseCount > 0)
            .GroupBy(card => (card.Subject, Topic: TopicOf(card.Subject, card.Front + " " + card.Back, card.MaterialId is { } id ? titles.GetValueOrDefault(id) : null)))
            .Select(topic => new TopicLapses(topic.Key.Subject, topic.Key.Topic, topic.Sum(card => card.LapseCount)))
            .ToArray();
        return StudyInsights.WeakTopics(Attempts, _now(), lapses, subject);
    }

    /// <summary>When each subject was practised last.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> LastPractised => Attempts.GroupBy(a => a.Subject).ToDictionary(g => g.Key, g => g.Max(a => a.At));

    private string TopicOf(string subject, string text, string? materialTitle) =>
        StudyInsights.TopicOf(text, _plans.PlanFor(subject)?.Units ?? [], materialTitle ?? subject);

    // ---------------------------------------------------------------- file

    private void Change(Action<List<StudyAttempt>> change)
    {
        lock (_gate)
        {
            LoadUnlocked();
            change(_attempts);
            SaveUnlocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Reads the file once. One that is locked for a moment is tried again with the next answer, and not written over until then.</summary>
    private void LoadUnlocked()
    {
        if (_isLoaded) return;
        try
        {
            if (File.Exists(_file))
            {
                var stored = JsonSerializer.Deserialize<List<StoredAttempt?>>(File.ReadAllText(_file), StoredJson.Options) ?? [];
                var attempts = stored.Select(s => s?.ToAttempt()).ToArray();
                // What can't be used stays in the old file, which is kept. The rest is carried over.
                var isDamaged = attempts.Any(attempt => attempt is null);
                if (isDamaged && !DataFiles.MoveAside(_file, "Study answers", _log)) return;
                _attempts.InsertRange(0, attempts.OfType<StudyAttempt>());
                _isLoaded = true;
                if (isDamaged) SaveUnlocked();
            }
            _isLoaded = true;
        }
        catch (JsonException) { _isLoaded = DataFiles.MoveAside(_file, "Study answers", _log); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Study answers could not be read: {error.GetType().Name}");
        }
    }

    /// <summary>A full disk or a locked file is logged. The answers stay in memory, so the next save writes them all.</summary>
    private void SaveUnlocked()
    {
        if (!_isLoaded) return;
        try { DataFiles.Write(_file, JsonSerializer.Serialize(_attempts.Select(StoredAttempt.From).ToList(), StoredJson.Options)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Study answers could not be saved: {error.GetType().Name}");
        }
    }
}

/// <summary>An answer as the Mac writes it (Swift Codable).</summary>
internal sealed class StoredAttempt
{
    public string? Id { get; set; }
    public double At { get; set; } = double.NaN;
    public string? Subject { get; set; }
    public string? Topic { get; set; }
    public string? Question { get; set; }
    public string? Expected { get; set; }
    public string? StudentAnswer { get; set; }
    public string? Verdict { get; set; }
    public string? SourceLabel { get; set; }
    public bool WasSure { get; set; }
    public bool IsResolved { get; set; }

    public static StoredAttempt From(StudyAttempt attempt) => new()
    {
        Id = attempt.Id.ToString("D").ToUpperInvariant(),
        At = DataFiles.AppleSeconds(attempt.At),
        Subject = attempt.Subject,
        Topic = attempt.Topic,
        Question = attempt.Question,
        Expected = attempt.Expected,
        StudentAnswer = attempt.StudentAnswer,
        Verdict = attempt.Verdict switch { AnswerVerdict.Correct => "correct", AnswerVerdict.Partly => "partly", _ => "wrong" },
        SourceLabel = attempt.SourceLabel,
        WasSure = attempt.WasSure,
        IsResolved = attempt.IsResolved,
    };

    /// <summary>Null when something the Mac always writes is missing or makes no sense.</summary>
    public StudyAttempt? ToAttempt()
    {
        AnswerVerdict? verdict = Verdict switch { "correct" => AnswerVerdict.Correct, "partly" => AnswerVerdict.Partly, "wrong" => AnswerVerdict.Wrong, _ => null };
        if (!Guid.TryParse(Id, out var id) || DataFiles.FromAppleSeconds(At) is not { } at || verdict is not { } known
            || Subject is null || Topic is null || Question is null || Expected is null || StudentAnswer is null) return null;
        return new StudyAttempt
        {
            Id = id,
            At = at,
            Subject = Subject,
            Topic = Topic,
            Question = Question,
            Expected = Expected,
            StudentAnswer = StudentAnswer,
            Verdict = known,
            SourceLabel = SourceLabel,
            WasSure = WasSure,
            IsResolved = IsResolved,
        };
    }
}
