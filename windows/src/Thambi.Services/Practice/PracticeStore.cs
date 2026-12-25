using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Core.Sync;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Practice;

public sealed record QuizResult(AnswerVerdict Verdict, string Feedback, bool AddedCard, bool MarkedByStudent);

public sealed record QuizSession(string Title, IReadOnlyList<QuizQuestion> Questions, IReadOnlyList<StudySource> Sources)
{
    /// <summary>Read by the page while a check in the background adds to it.</summary>
    public ConcurrentDictionary<Guid, QuizResult> Results { get; } = new();
    /// <summary>What the student wrote, by question.</summary>
    public ConcurrentDictionary<Guid, string> Answers { get; } = new();
    /// <summary>Questions the student said they were sure of before checking.</summary>
    public HashSet<Guid> Sure { get; } = [];
    /// <summary>Retrying mistakes: the notebook entry each question came from.</summary>
    public IReadOnlyDictionary<Guid, MissedQuestion> Mistakes { get; init; } = new Dictionary<Guid, MissedQuestion>();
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
/// and half-right answers become cards, so what was missed comes back. Teach-back runs here too: the
/// student explains a topic, one small AI call says what was left out.
/// </summary>
public sealed class PracticeStore
{
    public const string CouldNotSave = "Your cards couldn't be saved on this PC. Check there is free space. Thambi keeps them and tries again.";

    private readonly string _file;
    private readonly IAnswerModel _model;
    private readonly StudyLibraryStore _library;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private List<StudyCard> _cards = [];
    /// <summary>The cards file exists but could not be read: never overwritten.</summary>
    private bool _fileIsUnreadable;
    private readonly SavedItems<StudyCard> _saved = new();
    private int _isWorking;

    private readonly StudyProgressStore? _progress;
    private readonly IPracticeInsights? _insights;
    private readonly Func<bool, string> _language;

    /// <param name="insights">Keeps answered questions for the weak topics and the mistake notebook.</param>
    /// <param name="language">What is added to a prompt about the language of the reply. Its argument is
    /// true for a reply to the student's own words, false for material Thambi makes on its own.</param>
    public PracticeStore(string practiceDirectory, IAnswerModel model, StudyLibraryStore library, IThambiLog? log = null, StudyProgressStore? progress = null,
        IPracticeInsights? insights = null, Func<bool, string>? language = null)
    {
        _progress = progress;
        _insights = insights;
        _language = language ?? AnswerLanguage.Instruction;
        _file = Path.Combine(practiceDirectory, "cards.json");
        _model = model;
        _library = library;
        _log = log ?? NullLog.Instance;
        Load();
        _saved.Remember(_cards);
    }

    public event Action? Changed;

    /// <summary>A quiz question was answered. The guided start on Today ticks "take a quiz" off with it.</summary>
    public event Action? QuizAnswered;

    public QuizSession? Quiz { get; private set; }
    public TeachBackSession? TeachBack { get; private set; }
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
            var reply = await CompleteAsync(PracticeRules.QuizSystemPrompt + _language(false), PracticeRules.SourcesBlock(sources), PracticeRules.QuizPrompt(count), 1_000, cancellationToken).ConfigureAwait(false);
            var questions = PracticeRules.ParseQuiz(reply.Text, sources.Count).Take(count).ToArray();
            if (questions.Length == 0)
            {
                ErrorText = "Thambi couldn't make questions from these passages. Try another subject or material.";
                return;
            }
            var title = _library.Materials.FirstOrDefault(m => m.Id == materialId)?.Title ?? subject ?? "All subjects";
            Quiz = new QuizSession(title, questions, sources) { CostRupees = reply.Rupees };
        });

    /// <summary>Missed questions again, marked by the student. Free. One answered correctly leaves the notebook.</summary>
    public void StartMistakeQuiz(IReadOnlyList<MissedQuestion> mistakes)
    {
        if (mistakes.Count == 0) return;
        var questions = mistakes.Select(mistake => new QuizQuestion(mistake.Question, mistake.Expected, null)).ToArray();
        ErrorText = null;
        Quiz = new QuizSession("Your mistakes", questions, [])
        {
            Mistakes = questions.Zip(mistakes).ToDictionary(pair => pair.First.Id, pair => pair.Second),
        };
        Changed?.Invoke();
    }

    /// <summary>"I'm sure" before checking: a confident miss is worth the most attention.</summary>
    public void SetSure(Guid questionId, bool isSure)
    {
        if (Quiz is not { } quiz) return;
        lock (_gate)
        {
            if (isSure) quiz.Sure.Add(questionId);
            else quiz.Sure.Remove(questionId);
        }
    }

    /// <summary>Keeps what is typed, so it is still there when the student comes back to the page.</summary>
    public void SetAnswer(Guid questionId, string text)
    {
        if (Quiz is not { } quiz) return;
        lock (_gate) quiz.Answers[questionId] = text;
    }

    /// <summary>The AI compares the answer with the expected one. A blank answer is wrong, for free.</summary>
    public Task CheckAnswerAsync(Guid questionId, string answer, CancellationToken cancellationToken = default) =>
        WorkAsync(async () =>
        {
            if (Quiz is not { } quiz || quiz.Questions.FirstOrDefault(q => q.Id == questionId) is not { } question) return;
            SetAnswer(questionId, answer);
            if (string.IsNullOrWhiteSpace(answer))
            {
                Record(quiz, question, AnswerVerdict.Wrong, "You left this one blank. Here is the answer to learn.", markedByStudent: false);
                return;
            }
            var prompt = PracticeRules.GradingPrompt(question.Question, question.Answer, quiz.SourceOf(question)?.Text, answer.Trim());
            var reply = await CompleteAsync(PracticeRules.GradingSystemPrompt + _language(false), null, prompt, 220, cancellationToken).ConfigureAwait(false);
            // The quiz was ended while it was being checked.
            if (!ReferenceEquals(Quiz, quiz)) return;
            quiz.CostRupees += reply.Rupees;
            if (PracticeRules.ParseVerdict(reply.Text) is { } parsed) Record(quiz, question, parsed.Verdict, parsed.Feedback, markedByStudent: false);
            else ErrorText = "Thambi's reply couldn't be read. Mark this one yourself.";
        });

    /// <summary>Free: the student sees the expected answer and says how they did.</summary>
    /// <param name="answer">What they had written, for the notebook. Null keeps what <see cref="SetAnswer"/> was given.</param>
    public void MarkMyself(Guid questionId, AnswerVerdict verdict, string? answer = null)
    {
        if (Quiz is not { } quiz || quiz.Questions.FirstOrDefault(q => q.Id == questionId) is not { } question) return;
        if (answer is not null) SetAnswer(questionId, answer);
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
        string written;
        bool wasSure;
        lock (_gate)
        {
            // Checked by the AI and marked by hand at the same moment: the first one counts.
            if (!quiz.Results.TryAdd(question.Id, new QuizResult(verdict, feedback, AddedCard: false, markedByStudent))) return;
            written = quiz.Answers.GetValueOrDefault(question.Id, "");
            wasSure = quiz.Sure.Contains(question.Id);
        }
        var source = quiz.SourceOf(question);
        var mistake = quiz.Mistakes.GetValueOrDefault(question.Id);
        var subject = mistake?.Subject ?? source?.Subject ?? quiz.Title;
        var added = verdict != AnswerVerdict.Correct && Add(new StudyCard
        {
            Front = question.Question,
            Back = question.Answer,
            Subject = subject,
            MaterialId = source?.MaterialId,
            SourceLabel = source?.PlaceLabel ?? mistake?.SourceLabel,
            Page = source?.Page,
            Origin = CardOrigin.Quiz,
        });
        if (added) lock (_gate) quiz.Results[question.Id] = new QuizResult(verdict, feedback, AddedCard: true, markedByStudent);
        _insights?.Record(new PracticeAttempt
        {
            Subject = subject,
            Question = question.Question,
            Expected = question.Answer,
            StudentAnswer = written,
            Verdict = verdict,
            MaterialTitle = mistake?.Topic ?? source?.MaterialTitle,
            SourceLabel = source?.PlaceLabel ?? mistake?.SourceLabel,
            WasSure = wasSure,
        });
        if (verdict == AnswerVerdict.Correct && mistake is not null) _insights?.Resolve(mistake.Id);
        _progress?.RecordReview();
        QuizAnswered?.Invoke();
    }

    // ---------------------------------------------------------------- teach-back

    /// <summary>A fresh page to explain a topic on. Also "Explain it again".</summary>
    public void StartTeachBack(string topic, string? subject)
    {
        ErrorText = null;
        lock (_gate) TeachBack = new TeachBackSession(topic, subject);
        Changed?.Invoke();
    }

    public void EndTeachBack()
    {
        ErrorText = null;
        lock (_gate) TeachBack = null;
        Changed?.Invoke();
    }

    /// <summary>Keeps what is typed. <see cref="Changed"/> is not raised: the text box shows it already.</summary>
    public void EditTeachBack(string topic, string explanation) => EditTeachBack(session => session with { Topic = topic, Explanation = explanation });

    private void EditTeachBack(Func<TeachBackSession, TeachBackSession> change)
    {
        lock (_gate) if (TeachBack is { } session) TeachBack = change(session);
    }

    /// <summary>One small AI call (about ₹0.03): the explanation and the passages about the topic.</summary>
    public Task ReviewExplanationAsync(CancellationToken cancellationToken = default) =>
        WorkAsync(async () =>
        {
            if (TeachBack is not { } session) return;
            var topic = session.Topic.Trim();
            var explanation = session.Explanation.Trim();
            if (TeachBackRules.Problem(topic, explanation) is { } problem)
            {
                ErrorText = problem;
                return;
            }
            var (sources, _) = await _library.FindSourcesAsync(topic, session.Subject, TeachBackRules.MaximumSources, cancellationToken).ConfigureAwait(false);
            var reply = await CompleteAsync(TeachBackRules.SystemPrompt + _language(true), sources.Count == 0 ? null : PracticeRules.SourcesBlock(sources),
                TeachBackRules.Prompt(topic, explanation), TeachBackRules.MaximumOutputTokens, cancellationToken).ConfigureAwait(false);
            var review = TeachBackRules.Parse(reply.Text);
            lock (_gate)
            {
                // Ended, or another topic begun, while it was being read.
                if (TeachBack is not { } current || current.Id != session.Id) return;
                TeachBack = current with
                {
                    CostRupees = current.CostRupees + reply.Rupees,
                    Review = review ?? current.Review,
                    Sources = review is null ? current.Sources : sources,
                    // New follow-ups are new questions.
                    FollowUpAnswers = review is null ? current.FollowUpAnswers : new Dictionary<int, string>(),
                    FollowUpMarks = review is null ? current.FollowUpMarks : new Dictionary<int, AnswerVerdict>(),
                };
            }
            if (review is null)
            {
                ErrorText = "Thambi's reply couldn't be read. Try once more.";
                return;
            }
            var source = sources.FirstOrDefault();
            _insights?.Record(new PracticeAttempt
            {
                Subject = source?.Subject ?? session.Subject ?? "General",
                Question = $"Explain {topic}",
                Expected = string.Join(' ', review.Missing.Concat(review.Wrong)),
                StudentAnswer = explanation,
                Verdict = review.Verdict,
                MaterialTitle = source?.MaterialTitle,
                SourceLabel = source?.PlaceLabel,
            });
            _progress?.RecordReview();
        });

    /// <summary>Keeps what is typed under a follow-up question. <see cref="Changed"/> is not raised.</summary>
    public void SetFollowUpAnswer(int index, string text) =>
        EditTeachBack(session => session with { FollowUpAnswers = new Dictionary<int, string>(session.FollowUpAnswers) { [index] = text } });

    /// <summary>Follow-ups are marked by the student against the expected answer: free, and once each. A missed one becomes a flashcard.</summary>
    public void MarkFollowUp(int index, AnswerVerdict verdict)
    {
        TeachBackSession session;
        TeachBackRules.FollowUp followUp;
        lock (_gate)
        {
            if (TeachBack is not { Review: { } review } current || index < 0 || index >= review.FollowUps.Count || current.FollowUpMarks.ContainsKey(index)) return;
            session = current with { FollowUpMarks = new Dictionary<int, AnswerVerdict>(current.FollowUpMarks) { [index] = verdict } };
            TeachBack = session;
            followUp = review.FollowUps[index];
        }
        var source = session.Sources.FirstOrDefault();
        var subject = source?.Subject ?? session.Subject ?? "General";
        _insights?.Record(new PracticeAttempt
        {
            Subject = subject,
            Question = followUp.Question,
            Expected = followUp.Answer,
            StudentAnswer = session.FollowUpAnswers.GetValueOrDefault(index, ""),
            Verdict = verdict,
            MaterialTitle = source?.MaterialTitle,
            SourceLabel = source?.PlaceLabel,
        });
        if (verdict != AnswerVerdict.Correct)
        {
            Add(new StudyCard
            {
                Front = followUp.Question,
                Back = followUp.Answer,
                Subject = subject,
                MaterialId = source?.MaterialId,
                SourceLabel = source?.PlaceLabel,
                Page = source?.Page,
                Origin = CardOrigin.Quiz,
            });
        }
        Changed?.Invoke();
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
            var reply = await CompleteAsync(PracticeRules.CardsSystemPrompt + _language(false), PracticeRules.SourcesBlock(sources), PracticeRules.CardsPrompt(count), 1_200, cancellationToken).ConfigureAwait(false);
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
                : $"Added {added} {(added == 1 ? "card" : "cards")} ({StudyCost.Label(reply.Rupees)}).";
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
            ErrorText = StudyAi.FriendlyError(error);
        }
        finally
        {
            Volatile.Write(ref _isWorking, 0);
            Changed?.Invoke();
        }
    }

    private Task<(string Text, double Rupees)> CompleteAsync(string system, string? document, string prompt, int maximumOutputTokens, CancellationToken cancellationToken) =>
        StudyAi.CompleteAsync(_model, system, document, prompt, maximumOutputTokens, cancellationToken);

    private static ulong RandomSeed() => unchecked((ulong)Random.Shared.NextInt64());

    // ---------------------------------------------------------------- the phone (Cloud/PhoneSyncStores.cs)

    /// <summary>How the cards file was found at the start.</summary>
    public StoreFile FileAtStart { get; private set; } = StoreFile.Read;

    /// <summary>
    /// Puts in what was changed on the phone. It is no review of this PC, and a card may have the same
    /// front as another one: both sides go by the id. All of it is saved, or nothing is changed: false when
    /// one of these cards is no longer as sync saw it. Throws when the file can't be written.
    /// </summary>
    /// <param name="seen">The cards sync decided with, by id.</param>
    public bool TakeFromPhone(IReadOnlyList<SyncCard> changed, IReadOnlyCollection<string> removed, IReadOnlyDictionary<string, SyncCard> seen)
    {
        if (changed.Count == 0 && removed.Count == 0) return true;
        lock (_gate)
        {
            var cards = _cards.ToList();
            var places = new Dictionary<string, int>();
            for (var i = 0; i < cards.Count; i++) places.TryAdd(SyncId.Text(cards[i].Id), i);
            foreach (var id in changed.Select(card => card.Id).Concat(removed))
                if ((places.TryGetValue(id, out var place) ? SyncCard.From(cards[place]) : null) != seen.GetValueOrDefault(id)) return false;
            foreach (var card in changed)
            {
                var isHere = places.TryGetValue(card.Id, out var place);
                if (card.ToStudyCard(isHere ? cards[place] : null) is not { } fresh) continue;
                if (isHere) cards[place] = fresh;
                else
                {
                    places[card.Id] = cards.Count;
                    cards.Add(fresh);
                }
            }
            cards.RemoveAll(card => removed.Contains(SyncId.Text(card.Id)));
            WriteFile(cards);
            _cards = cards;
            _saved.Remember(cards);
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Whether the file holds every card there is now. What a failed save left out is written first.</summary>
    public bool IsSaved()
    {
        lock (_gate)
        {
            if (_saved.Are(_cards)) return true;
            try
            {
                if (!File.Exists(_file) || File.ReadAllText(_file) != FileText(_cards)) WriteFile(_cards);
                _saved.Remember(_cards);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Flashcards are not saved yet: {error.GetType().Name}");
                return false;
            }
        }
    }

    private static string FileText(List<StudyCard> cards) => JsonSerializer.Serialize(cards.Select(StoredCard.From).ToList(), StoredJson.Options);

    /// <summary>Call with <see cref="_gate"/> held. An unreadable file is kept beside the new one.</summary>
    private void WriteFile(List<StudyCard> cards)
    {
        if (_fileIsUnreadable && File.Exists(_file)) File.Copy(_file, _file + ".unreadable", overwrite: true);
        _fileIsUnreadable = false;
        DataFiles.Write(_file, FileText(cards));
    }

    // ---------------------------------------------------------------- file

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) { FileAtStart = StoreFile.Missing; return; }
            var stored = JsonSerializer.Deserialize<List<StoredCard>>(DataFiles.ReadText(_file), StoredJson.Options) ?? [];
            _cards = stored.OfType<StoredCard>().Select(s => s.ToCard()).ToList();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            _fileIsUnreadable = true;
            FileAtStart = error is JsonException ? StoreFile.Damaged : StoreFile.OutOfReach;
            _log.Warn($"Flashcards could not be read: {error.GetType().Name}");
        }
    }

    /// <summary>
    /// Writes all cards. A full disk or a virus scanner is said on the page, not thrown: this runs from
    /// buttons, the cards are still here, and the next save that works writes them all.
    /// </summary>
    private void Save()
    {
        try
        {
            lock (_gate) WriteFile(_cards);
            if (ErrorText == CouldNotSave) ErrorText = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Flashcards could not be saved: {error.GetType().Name}");
            ErrorText = CouldNotSave;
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
        CreatedAt = DataFiles.FromAppleSeconds(CreatedAt) ?? StoredJson.AppleReferenceDate,
        State = Enum.TryParse<CardState>(State, ignoreCase: true, out var state) ? state : CardState.New,
        Stability = Stability,
        Difficulty = Difficulty,
        // A damaged date means now: the card is asked, and gets a good one.
        Due = DataFiles.FromAppleSeconds(Due) ?? StoredJson.AppleReferenceDate,
        LastReview = LastReview is { } last ? DataFiles.FromAppleSeconds(last) : null,
        ReviewCount = ReviewCount,
        LapseCount = LapseCount,
    };

    private static double Seconds(DateTimeOffset date) => (date - StoredJson.AppleReferenceDate).TotalSeconds;
}
