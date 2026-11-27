using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Routing;
using Thambi.Services.Ai;
using Thambi.Services.Library;

namespace Thambi.Services.Practice;

public sealed record QuizResult(AnswerVerdict Verdict, string Feedback, bool AddedCard, bool MarkedByStudent);

public sealed record QuizSession(string Title, IReadOnlyList<QuizQuestion> Questions, IReadOnlyList<StudySource> Sources)
{
    public Dictionary<Guid, QuizResult> Results { get; } = [];
    public int CurrentIndex { get; internal set; }
    public double CostRupees { get; internal set; }

    public bool IsFinished => CurrentIndex >= Questions.Count;
    public (int Right, int Half, int Total) Score =>
        (Results.Values.Count(r => r.Verdict == AnswerVerdict.Correct), Results.Values.Count(r => r.Verdict == AnswerVerdict.Partly), Questions.Count);

    public StudySource? SourceOf(QuizQuestion question) =>
        question.SourceNumber is { } number ? Sources.FirstOrDefault(s => s.Number == number) : null;
}

/// <summary>
/// Flashcards and quizzes (StudyPracticeStore.swift): cards live in Practice\cards.json in the
/// Mac's format. Reviewing is free; a quiz, a check or a set of cards is one small AI call. Wrong
/// and half-right answers become cards, so what was missed comes back.
/// </summary>
public sealed class PracticeStore
{
    private readonly string _file;
    private readonly IAnswerModel _model;
    private readonly StudyLibraryStore _library;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private List<StudyCard> _cards = [];
    /// <summary>The cards file exists but could not be read: never overwritten.</summary>
    private bool _fileIsUnreadable;
    private int _isWorking;

    private readonly StudyProgressStore? _progress;

    public PracticeStore(string practiceDirectory, IAnswerModel model, StudyLibraryStore library, IThambiLog? log = null, StudyProgressStore? progress = null)
    {
        _progress = progress;
        _file = Path.Combine(practiceDirectory, "cards.json");
        _model = model;
        _library = library;
        _log = log ?? NullLog.Instance;
        Load();
    }

    public event Action? Changed;

    public QuizSession? Quiz { get; private set; }
    public string? ErrorText { get; private set; }
    public string? LastMadeSummary { get; private set; }
    public bool IsWorking => Volatile.Read(ref _isWorking) == 1;

    // ---------------------------------------------------------------- cards

    public IReadOnlyList<StudyCard> Cards(string? subject = null)
    {
        lock (_gate) return _cards.Where(c => subject is null || c.Subject == subject).ToArray();
    }

    public IReadOnlyList<StudyCard> DueCards(string? subject, DateTimeOffset now) =>
        Cards(subject).Where(c => c.Due <= now).OrderBy(c => c.Due).ToArray();

    public void Review(Guid id, StudyRating rating, DateTimeOffset now)
    {
        Replace(id, card => Fsrs.Review(card, rating, now));
        _progress?.RecordReview();
    }

    public void Update(Guid id, string front, string back) => Replace(id, card => card with { Front = front, Back = back });

    /// <summary>The same front in the same subject is one card. False when it was already there.</summary>
    public bool Add(StudyCard card)
    {
        lock (_gate)
        {
            if (_cards.Any(c => c.Subject == card.Subject && string.Equals(c.Front, card.Front, StringComparison.CurrentCultureIgnoreCase))) return false;
            _cards.Add(card);
        }
        Save();
        return true;
    }

    public void Delete(Guid id)
    {
        lock (_gate) _cards.RemoveAll(c => c.Id == id);
        Save();
    }

    private void Replace(Guid id, Func<StudyCard, StudyCard> change)
    {
        lock (_gate)
        {
            var index = _cards.FindIndex(c => c.Id == id);
            if (index < 0) return;
            _cards[index] = change(_cards[index]);
        }
        Save();
    }

    // ---------------------------------------------------------------- quiz

    /// <summary>Up to <paramref name="count"/> passages spread across the subject, skipping contents pages.</summary>
    public IReadOnlyList<StudySource> PracticeSources(string? subject, Guid? materialId, int count, ulong seed)
    {
        var worthy = _library.Passages(subject, materialId).Where(p => PracticeRules.IsQuizWorthy(p.Passage.Text)).ToArray();
        return PracticeRules.SpreadSample(worthy, count, seed)
            .Select((p, i) => new StudySource(i + 1, p.Material.Id, p.Material.Title, p.Material.Subject, p.Passage.Page, p.Passage.Text, 0))
            .ToArray();
    }

    public Task StartQuizAsync(string? subject, Guid? materialId = null, int count = 5, CancellationToken cancellationToken = default) =>
        WorkAsync(async () =>
        {
            var sources = PracticeSources(subject, materialId, Math.Min(8, count + 2), RandomSeed());
            if (sources.Count == 0)
            {
                ErrorText = $"There is nothing to quiz you on yet. Add notes or a textbook to {subject ?? "your library"} first.";
                return;
            }
            var reply = await CompleteAsync(PracticeRules.QuizSystemPrompt, PracticeRules.SourcesBlock(sources), PracticeRules.QuizPrompt(count), 1_000, cancellationToken).ConfigureAwait(false);
            var questions = PracticeRules.ParseQuiz(reply.Text, sources.Count).Take(count).ToArray();
            if (questions.Length == 0)
            {
                ErrorText = "Thambi couldn't make questions from these passages. Try another subject or material.";
                return;
            }
            var title = _library.Materials.FirstOrDefault(m => m.Id == materialId)?.Title ?? subject ?? "All subjects";
            Quiz = new QuizSession(title, questions, sources) { CostRupees = reply.Usage.Rupees };
        });

    /// <summary>The AI compares the answer with the expected one. A blank answer is wrong, for free.</summary>
    public Task CheckAnswerAsync(Guid questionId, string answer, CancellationToken cancellationToken = default) =>
        WorkAsync(async () =>
        {
            if (Quiz is not { } quiz || quiz.Questions.FirstOrDefault(q => q.Id == questionId) is not { } question) return;
            if (string.IsNullOrWhiteSpace(answer))
            {
                Record(quiz, question, AnswerVerdict.Wrong, "You left this one blank. Here is the answer to learn.", markedByStudent: false);
                return;
            }
            var prompt = PracticeRules.GradingPrompt(question.Question, question.Answer, quiz.SourceOf(question)?.Text, answer.Trim());
            var reply = await CompleteAsync(PracticeRules.GradingSystemPrompt, null, prompt, 220, cancellationToken).ConfigureAwait(false);
            quiz.CostRupees += reply.Usage.Rupees;
            if (PracticeRules.ParseVerdict(reply.Text) is { } parsed) Record(quiz, question, parsed.Verdict, parsed.Feedback, markedByStudent: false);
            else ErrorText = "Thambi's reply couldn't be read. Mark this one yourself.";
        });

    /// <summary>Free: the student sees the expected answer and says how they did.</summary>
    public void MarkMyself(Guid questionId, AnswerVerdict verdict)
    {
        if (Quiz is not { } quiz || quiz.Questions.FirstOrDefault(q => q.Id == questionId) is not { } question) return;
        Record(quiz, question, verdict, "", markedByStudent: true);
        Changed?.Invoke();
    }

    public void NextQuestion()
    {
        if (Quiz is { IsFinished: false } quiz) quiz.CurrentIndex++;
        Changed?.Invoke();
    }

    public void EndQuiz()
    {
        Quiz = null;
        Changed?.Invoke();
    }

    private void Record(QuizSession quiz, QuizQuestion question, AnswerVerdict verdict, string feedback, bool markedByStudent)
    {
        var source = quiz.SourceOf(question);
        var added = verdict != AnswerVerdict.Correct && Add(new StudyCard
        {
            Front = question.Question,
            Back = question.Answer,
            Subject = source?.Subject ?? quiz.Title,
            MaterialId = source?.MaterialId,
            SourceLabel = source?.PlaceLabel,
            Page = source?.Page,
            Origin = CardOrigin.Quiz,
        });
        quiz.Results[question.Id] = new QuizResult(verdict, feedback, added, markedByStudent);
        _progress?.RecordReview();
    }

    // ---------------------------------------------------------------- making cards

    public Task MakeCardsAsync(string? subject, Guid? materialId = null, int count = 12, CancellationToken cancellationToken = default) =>
        WorkAsync(async () =>
        {
            LastMadeSummary = null;
            var sources = PracticeSources(subject, materialId, 8, RandomSeed());
            if (sources.Count == 0)
            {
                ErrorText = $"There is nothing to make cards from yet. Add notes or a textbook to {subject ?? "your library"} first.";
                return;
            }
            var reply = await CompleteAsync(PracticeRules.CardsSystemPrompt, PracticeRules.SourcesBlock(sources), PracticeRules.CardsPrompt(count), 1_200, cancellationToken).ConfigureAwait(false);
            var isNote = _library.Materials.FirstOrDefault(m => m.Id == materialId)?.Kind == MaterialKind.Note;
            var added = 0;
            foreach (var card in PracticeRules.ParseCards(reply.Text, sources.Count).Take(count))
            {
                var source = card.SourceNumber is { } number ? sources.FirstOrDefault(s => s.Number == number) : null;
                if (Add(new StudyCard
                    {
                        Front = card.Front,
                        Back = card.Back,
                        Subject = source?.Subject ?? subject ?? sources[0].Subject,
                        MaterialId = source?.MaterialId,
                        SourceLabel = source?.PlaceLabel,
                        Page = source?.Page,
                        Origin = isNote ? CardOrigin.Note : CardOrigin.Material,
                    })) added++;
            }
            LastMadeSummary = added == 0
                ? "No new cards: these passages are already covered."
                : $"Added {added} {(added == 1 ? "card" : "cards")} ({StudyCost.Label(reply.Usage.Rupees)}).";
        });

    // ---------------------------------------------------------------- AI

    /// <summary>One request at a time; failures become a plain sentence.</summary>
    private async Task WorkAsync(Func<Task> work)
    {
        if (Interlocked.Exchange(ref _isWorking, 1) == 1) return;
        ErrorText = null;
        Changed?.Invoke();
        try { await work().ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            _log.Warn($"Practice request failed: {error.GetType().Name}");
            ErrorText = error is AnswerModelException { Status: HttpStatusCode.Unauthorized }
                ? "No AI key is set up yet. Add your OpenRouter key in Settings."
                : "Couldn't reach the AI service. Check your internet and try again.";
        }
        finally
        {
            Volatile.Write(ref _isWorking, 0);
            Changed?.Invoke();
        }
    }

    private Task<AnswerResult> CompleteAsync(string system, string? document, string prompt, int maximumOutputTokens, CancellationToken cancellationToken) =>
        _model.StreamAsync(new AnswerRequest
        {
            Model = ModelRouter.HaikuModelId,
            SystemPrompt = system,
            UserPrompt = prompt,
            DocumentText = document,
            CachesDocumentText = false,
            MaximumOutputTokens = maximumOutputTokens,
        }, null, cancellationToken);

    private static ulong RandomSeed() => unchecked((ulong)Random.Shared.NextInt64());

    // ---------------------------------------------------------------- file

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var stored = JsonSerializer.Deserialize<List<StoredCard>>(File.ReadAllText(_file), StoredJson.Options) ?? [];
            _cards = stored.Select(s => s.ToCard()).ToList();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            _fileIsUnreadable = true;
            _log.Warn($"Flashcards could not be read: {error.GetType().Name}");
        }
    }

    private void Save()
    {
        lock (_gate)
        {
            if (_fileIsUnreadable)
            {
                // Keep the unreadable file beside the new one instead of losing it.
                File.Copy(_file, _file + ".unreadable", overwrite: true);
                _fileIsUnreadable = false;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temporary = _file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_cards.Select(StoredCard.From).ToList(), StoredJson.Options));
            File.Move(temporary, _file, overwrite: true);
        }
        Changed?.Invoke();
    }
}

/// <summary>A card as the Mac writes it (Swift Codable).</summary>
internal sealed class StoredCard
{
    public string Id { get; set; } = "";
    public string Front { get; set; } = "";
    public string Back { get; set; } = "";
    public string Subject { get; set; } = "";
    [JsonPropertyName("materialID")] public string? MaterialId { get; set; }
    public string? SourceLabel { get; set; }
    public int? Page { get; set; }
    public string Origin { get; set; } = "material";
    public double CreatedAt { get; set; }
    public string State { get; set; } = "new";
    public double Stability { get; set; }
    public double Difficulty { get; set; }
    public double Due { get; set; }
    public double? LastReview { get; set; }
    public int ReviewCount { get; set; }
    public int LapseCount { get; set; }

    public static StoredCard From(StudyCard card) => new()
    {
        Id = card.Id.ToString("D").ToUpperInvariant(),
        Front = card.Front,
        Back = card.Back,
        Subject = card.Subject,
        MaterialId = card.MaterialId?.ToString("D").ToUpperInvariant(),
        SourceLabel = card.SourceLabel,
        Page = card.Page,
        Origin = card.Origin.ToString().ToLowerInvariant(),
        CreatedAt = Seconds(card.CreatedAt),
        State = card.State.ToString().ToLowerInvariant(),
        Stability = card.Stability,
        Difficulty = card.Difficulty,
        Due = Seconds(card.Due),
        LastReview = card.LastReview is { } last ? Seconds(last) : null,
        ReviewCount = card.ReviewCount,
        LapseCount = card.LapseCount,
    };

    public StudyCard ToCard() => new()
    {
        Id = Guid.TryParse(Id, out var id) ? id : Guid.NewGuid(),
        Front = Front,
        Back = Back,
        Subject = Subject,
        MaterialId = Guid.TryParse(MaterialId, out var material) ? material : null,
        SourceLabel = SourceLabel,
        Page = Page,
        Origin = Enum.TryParse<CardOrigin>(Origin, ignoreCase: true, out var origin) ? origin : CardOrigin.Material,
        CreatedAt = StoredJson.AppleReferenceDate.AddSeconds(CreatedAt),
        State = Enum.TryParse<CardState>(State, ignoreCase: true, out var state) ? state : CardState.New,
        Stability = Stability,
        Difficulty = Difficulty,
        Due = StoredJson.AppleReferenceDate.AddSeconds(Due),
        LastReview = LastReview is { } last ? StoredJson.AppleReferenceDate.AddSeconds(last) : null,
        ReviewCount = ReviewCount,
        LapseCount = LapseCount,
    };

    private static double Seconds(DateTimeOffset date) => (date - StoredJson.AppleReferenceDate).TotalSeconds;
}
