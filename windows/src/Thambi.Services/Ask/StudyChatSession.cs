using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Library;
using Thambi.Core.Notes;
using Thambi.Core.Privacy;
using Thambi.Core.Study;
using Thambi.Services.Ai;
using Thambi.Services.Library;
using Thambi.Services.Storage;

namespace Thambi.Services.Ask;

/// <summary>A file the student added to the questions they type: a PDF's text, or a picture.</summary>
public sealed record ChatAttachment(string Path, string Name, OpenDocumentText? Document, LabeledImage? Picture)
{
    /// <summary>"12 pages", or "picture".</summary>
    public string Detail => Document?.PagesLabel ?? "picture";
}

/// <summary>
/// The conversation on the Ask page (StudyChatModel in StudyChat.swift). It lives here and not in the
/// page: the page is made anew each time it is opened, and an answer that is on its way, and already
/// counted, must not be lost because the student looked at another page.
///
/// Answers from the notes are kept after each one (ConversationStore). Everything here can be called
/// from the window's thread; <see cref="Changed"/> can come from any thread.
/// </summary>
public sealed class StudyChatSession : IDisposable
{
    /// <summary>AskPipeline.StudyChatAsync.</summary>
    public delegate Task<StudyChatOutcome> NotesQuestion(string question, string? subject, StudyChatContext context, CancellationToken token);
    /// <summary>A question about the screen: spoken, with pointing. Null when there was no answer, and then
    /// <paramref name="failed"/> got the reason, unless it was stopped.</summary>
    public delegate Task<AskOutcome?> ScreenQuestion(string question, Action<string> failed);

    public const string NoAnswerText = "No answer came back. Try asking it differently.";
    public const string PointedText = "Thambi pointed at it without saying anything.";
    private const string PictureLabel = "a picture the student added to this question";

    private readonly NotesQuestion _askNotes;
    private readonly ScreenQuestion _askScreen;
    private readonly Action _stopScreen;
    private readonly SettingsStore _settings;
    private readonly StudyLibraryStore _library;
    private readonly ConversationStore _conversations;
    private readonly MaterialReader _reader;
    private readonly IPagePictures _pictures;
    private readonly TimeProvider _time;
    private readonly IThambiLog _log;
    private readonly Func<string, Task<bool>>? _command;

    private readonly object _gate = new();
    private IReadOnlyList<StudyChatMessage> _messages = [];
    private Guid _conversationId = Guid.NewGuid();
    private DateTimeOffset _startedAt;
    /// <summary>The answer on its way, or null. A stopped one that still finishes is not the one in charge any more.</summary>
    private Guid? _answering;
    private bool _answeringAboutScreen;
    private CancellationTokenSource? _stop;
    private string? _subject;
    private StudyAnswerFormat _format;
    private ChatAttachment? _attachment;
    private CancellationTokenSource? _reading;
    private string? _readingName;
    private string? _attachmentProblem;

    /// <param name="command">Does a command that needs no AI, like "stop" or "open my notes" (<see cref="LocalReplies.TryAsync"/>).
    /// False when it was none after all.</param>
    public StudyChatSession(NotesQuestion askNotes, ScreenQuestion askScreen, Action stopScreen, SettingsStore settings, StudyLibraryStore library,
        ConversationStore conversations, MaterialReader reader, IPagePictures pictures, TimeProvider? time = null, IThambiLog? log = null,
        Func<string, Task<bool>>? command = null)
    {
        _command = command;
        _askNotes = askNotes;
        _askScreen = askScreen;
        _stopScreen = stopScreen;
        _settings = settings;
        _library = library;
        _conversations = conversations;
        _reader = reader;
        _pictures = pictures;
        _time = time ?? TimeProvider.System;
        _log = log ?? NullLog.Instance;
        _startedAt = _time.GetLocalNow();
    }

    /// <summary>Something here changed. While an answer is written this comes many times a second.</summary>
    public event Action? Changed;

    public IReadOnlyList<StudyChatMessage> Messages { get { lock (_gate) return _messages; } }
    public bool IsAnswering { get { lock (_gate) return _answering is not null; } }
    public Guid ConversationId { get { lock (_gate) return _conversationId; } }

    /// <summary>Null means every subject. It counts from the next question on.</summary>
    public string? Subject
    {
        get { lock (_gate) return _subject; }
        set { lock (_gate) _subject = value; Changed?.Invoke(); }
    }

    /// <summary>The marks the next answers are written for. "for 5 marks" in a question wins.</summary>
    public StudyAnswerFormat Format
    {
        get { lock (_gate) return _format; }
        set { lock (_gate) _format = value; Changed?.Invoke(); }
    }

    // ---------------------------------------------------------------- asking

    /// <summary>
    /// Asks the notes, with the earlier turns, the chosen language and marks, and the added file.
    /// Sends a request, so only when the student pressed something that says so. Nothing is sent for a sum,
    /// or for a question that has an answer from before. The task ends when the answer is there; it never throws.
    /// </summary>
    public Task AskAsync(string typed) => AskAsync(typed, asksTheAi: false);

    private Task AskAsync(string typed, bool asksTheAi)
    {
        if (Prompts.PreparedTypedQuestion(typed.ReplaceLineEndings("\n")) is not { } question) return Task.CompletedTask;
        if (!asksTheAi && AnswerHere(question, mayBeEarlier: true)) return Task.CompletedTask;
        var mode = _settings.StudyMode;
        var language = _settings.Current.AnswerLanguage;
        Guid answerId;
        string? subject;
        StudyChatContext context;
        CancellationToken token;
        bool isFirst;
        lock (_gate)
        {
            if (_answering is not null) return Task.CompletedTask;
            subject = _subject;
            isFirst = IsFirstUnlocked;
            // The rest of a long answer gets as much room as its beginning had.
            var goesOn = GoOn.IsAsked(question);
            var format = goesOn && _messages.Count > 0 ? _messages[^1].Format : _format;
            context = new StudyChatContext
            {
                History = StudyChatRules.History(_messages, keepsTheEndOfTheLast: goesOn),
                EarlierQuestions = QuestionsUnlocked(_messages.Count),
                Language = language,
                Format = format,
                AttachedText = _attachment?.Document is { } document ? OpenDocument.PromptSection(document) : null,
                Pictures = _attachment?.Picture is { } picture ? [picture] : [],
            };
            (answerId, token) = BeginUnlocked(question, mode, StudyChatRules.FormatFor(question, format), isAboutScreen: false);
        }
        context = context with
        {
            OnSources = found => Update(answerId, message => message with { Sources = found }),
            OnText = text => Update(answerId, message => message with { Text = text }),
        };
        Changed?.Invoke();
        NoteAsked();
        return AnswerFromNotesAsync(answerId, question, subject, mode, context, isFirst ? AskedWithNow(subject) : null, token);
    }

    /// <summary>Asks about the screen. The answer is spoken and Thambi points; the words come here too.
    /// A sum is only shown, and a command is only done: it leaves nothing in the conversation.</summary>
    public async Task AskAboutScreenAsync(string typed)
    {
        if (Prompts.PreparedTypedQuestion(typed.ReplaceLineEndings("\n")) is not { } question || IsAnswering) return;
        if (HasAgreed && LocalReply.Match(question) is { } reply)
        {
            if (reply is LocalReply.Sum)
            {
                if (AnswerHere(question, mayBeEarlier: false)) return;
            }
            // Not work for the window's thread: it may load the voice.
            else if (_command is { } command && await Task.Run(() => command(question)).ConfigureAwait(false)) return;
        }
        Guid answerId;
        CancellationToken token;
        lock (_gate)
        {
            if (_answering is not null) return;
            (answerId, token) = BeginUnlocked(question, _settings.StudyMode, StudyAnswerFormat.Normal, isAboutScreen: true);
        }
        Changed?.Invoke();
        await AnswerAboutScreenAsync(answerId, question, token).ConfigureAwait(false);
    }

    private bool HasAgreed => ThambiPrivacy.HasAccepted(_settings.Current.AcceptedLegalVersion);

    /// <summary>The next question begins the conversation, and nothing goes with it that is not kept: only
    /// then is its answer the same another time.</summary>
    private bool IsFirstUnlocked => _messages.Count == 0 && _attachment is null;

    private AskedWith AskedWithNow(string? subject) =>
        AskedWith.Now(_time.GetUtcNow(), _settings.StudyMode, _settings.Current.AnswerLanguage, _library.Materials.Where(m => subject is null || m.Subject == subject));

    /// <summary>A sum, or a question with an answer from before: shown at once, and nothing is sent. False
    /// when the AI has to answer.</summary>
    private bool AnswerHere(string question, bool mayBeEarlier)
    {
        if (!HasAgreed) return false;
        var mode = _settings.StudyMode;
        string? subject;
        StudyAnswerFormat format;
        lock (_gate)
        {
            mayBeEarlier &= IsFirstUnlocked;
            subject = _subject;
            format = StudyChatRules.FormatFor(question, _format);
        }
        StudyChatMessage answer;
        // Restricted promises answers from the materials only.
        if (!mode.UsesOnlyMaterials() && LocalSum.Parse(question) is { } sum)
            answer = new StudyChatMessage { IsStudent = false, Text = sum.Page, ModeUsed = mode, Subject = subject, IsSum = true };
        else if (mayBeEarlier && EarlierAnswer.Find(question, subject, format, AskedWithNow(subject), _conversations.Conversations) is { AskedWith: { } asked } earlier)
            answer = new StudyChatMessage
            {
                IsStudent = false,
                Text = earlier.Text,
                Sources = earlier.Sources,
                CitedNumbers = earlier.CitedNumbers,
                ModeUsed = mode,
                Subject = subject,
                Format = format,
                SavedNotePath = earlier.SavedNotePath is { } path && File.Exists(path) ? path : null,
                WrittenAt = asked.At,
            };
        else return false;
        lock (_gate)
        {
            if (_answering is not null) return false;
            _messages = [.. _messages, new StudyChatMessage { IsStudent = true, Text = question, ModeUsed = mode, Subject = subject }, answer];
        }
        Keep();
        Changed?.Invoke();
        return true;
    }

    private (Guid AnswerId, CancellationToken Token) BeginUnlocked(string question, StudyMode mode, StudyAnswerFormat format, bool isAboutScreen)
    {
        var asked = new StudyChatMessage { IsStudent = true, Text = question, ModeUsed = mode, Subject = isAboutScreen ? null : _subject, IsAboutScreen = isAboutScreen };
        var answer = asked with { Id = Guid.NewGuid(), IsStudent = false, Text = "", IsStreaming = true, Format = format };
        _messages = [.. _messages, asked, answer];
        _answering = answer.Id;
        _answeringAboutScreen = isAboutScreen;
        _stop?.Dispose();
        _stop = new CancellationTokenSource();
        return (answer.Id, _stop.Token);
    }

    /// <param name="askedWith">With the first question of a conversation: kept with its answer.</param>
    private async Task AnswerFromNotesAsync(Guid answerId, string question, string? subject, StudyMode mode, StudyChatContext context, AskedWith? askedWith,
        CancellationToken token)
    {
        try
        {
            // Searching a big library and writing the request are not work for the window's thread.
            var outcome = await Task.Run(() => _askNotes(question, subject, context, token), token).ConfigureAwait(false);
            var isEmpty = string.IsNullOrWhiteSpace(outcome.AnswerMarkdown);
            var isMine = Finish(answerId, message => message with
            {
                Text = outcome.AnswerMarkdown,
                Sources = outcome.Sources,
                CitedNumbers = outcome.CitedNumbers,
                CostRupees = outcome.Usage.Rupees,
                ErrorText = isEmpty ? NoAnswerText : null,
                WasCutOff = !isEmpty && outcome.WasCutOff,
                // Half an answer is not one to show again another day.
                AskedWith = isEmpty || outcome.WasCutOff ? null : askedWith,
            });
            // Write mode, and the student asked for notes: kept without another press.
            if (isMine && !isEmpty && mode.MayWrite() && NotesRules.UserAskedToWrite(question)) await SaveAsNoteAsync(answerId).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // Stop has already ended it.
            if (token.IsCancellationRequested) return;
            _log.Warn($"A typed question failed: {error.GetType().Name}");
            Finish(answerId, message => message with { ErrorText = StudyAi.FriendlyError(error) });
        }
    }

    private async Task AnswerAboutScreenAsync(Guid answerId, string question, CancellationToken token)
    {
        // Shown at once: the voice only starts to say it now, and that takes a few seconds.
        void ShowFailure(string sentence) => Update(answerId, message => message with { ErrorText = sentence });
        try
        {
            var outcome = await Task.Run(() => _askScreen(question, ShowFailure), token).ConfigureAwait(false);
            Finish(answerId, message => outcome is null
                ? message
                : message with
                {
                    Text = string.IsNullOrWhiteSpace(outcome.SpokenText) ? PointedText : outcome.SpokenText,
                    CostRupees = outcome.Usage.Rupees,
                    WasCutOff = outcome.WasCutOff,
                });
        }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) return;
            _log.Warn($"A typed question about the screen failed: {error.GetType().Name}");
            Finish(answerId, message => message with { ErrorText = StudyAi.FriendlyError(error) });
        }
    }

    /// <summary>Changes the answer that is on its way. One that was stopped stays as it was.</summary>
    private void Update(Guid answerId, Func<StudyChatMessage, StudyChatMessage> change)
    {
        lock (_gate)
        {
            if (_answering != answerId) return;
            ChangeUnlocked(answerId, change);
        }
        Changed?.Invoke();
    }

    /// <summary>The answer is whole, or failed. False when it was stopped before.</summary>
    private bool Finish(Guid answerId, Func<StudyChatMessage, StudyChatMessage> change)
    {
        lock (_gate)
        {
            if (_answering != answerId) return false;
            ChangeUnlocked(answerId, message => change(message) with { IsStreaming = false });
            _answering = null;
        }
        Keep();
        Changed?.Invoke();
        return true;
    }

    private void ChangeUnlocked(Guid id, Func<StudyChatMessage, StudyChatMessage> change) =>
        _messages = _messages.Select(message => message.Id == id ? change(message) : message).ToArray();

    /// <summary>Ends the answer that is on its way. What is written of it stays.</summary>
    public void Stop()
    {
        CancellationTokenSource? stop;
        bool isAboutScreen;
        lock (_gate)
        {
            if (_answering is not { } answerId) return;
            isAboutScreen = _answeringAboutScreen;
            ChangeUnlocked(answerId, message => message with { IsStreaming = false });
            _answering = null;
            stop = _stop;
            _stop = null;
        }
        stop?.Cancel();
        stop?.Dispose();
        if (isAboutScreen) _stopScreen();
        Keep();
        Changed?.Invoke();
    }

    /// <summary>The last answer once more, from the start, with the marks chosen now. Costs another question.</summary>
    public Task AskAgainAsync(Guid answerId)
    {
        string question;
        lock (_gate)
        {
            if (!MayAskAgainUnlocked(answerId)) return Task.CompletedTask;
            question = _messages[^2].Text;
            _subject = _messages[^1].Subject;
            _messages = _messages.Take(_messages.Count - 2).ToArray();
        }
        return AskAsync(question, asksTheAi: true);
    }

    /// <summary>Only the last answer, and only one from the notes: the screen has moved on since, and a sum stays the same.</summary>
    public bool MayAskAgain(Guid answerId) { lock (_gate) return MayAskAgainUnlocked(answerId); }

    private bool MayAskAgainUnlocked(Guid answerId) =>
        _answering is null && _messages.Count >= 2 && _messages[^1] is { IsStudent: false, IsAboutScreen: false, IsSum: false } last && last.Id == answerId && _messages[^2].IsStudent;

    /// <summary>The rest of an answer that was cut off, from the same materials or about the screen as before.
    /// It is the student's next question.</summary>
    public Task GoOnAsync(Guid answerId)
    {
        bool isAboutScreen;
        lock (_gate)
        {
            if (!MayGoOnUnlocked(answerId)) return Task.CompletedTask;
            isAboutScreen = _messages[^1].IsAboutScreen;
            if (!isAboutScreen) _subject = _messages[^1].Subject;
        }
        return isAboutScreen ? AskAboutScreenAsync(GoOn.Question) : AskAsync(GoOn.Question, asksTheAi: true);
    }

    /// <summary>Only the last answer can be continued.</summary>
    public bool MayGoOn(Guid answerId) { lock (_gate) return MayGoOnUnlocked(answerId); }

    private bool MayGoOnUnlocked(Guid answerId) => _answering is null && _messages.Count > 0 && _messages[^1] is { WasCutOff: true } last && last.Id == answerId;

    /// <summary>What the student asked before this place in the conversation, oldest first.</summary>
    private string[] QuestionsUnlocked(int before) => _messages.Take(before).Where(message => message.IsStudent).Select(message => message.Text).ToArray();

    /// <summary>The guided start on Today ticks "ask a question".</summary>
    private void NoteAsked()
    {
        if (_settings.Current.GuideDidAsk) return;
        try { _settings.Update(s => s with { GuideDidAsk = true }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The guided start could not be saved: {error.GetType().Name}"); }
    }

    // ---------------------------------------------------------------- conversations

    /// <summary>A new, empty conversation. The one before stays in the list.</summary>
    public void StartNew()
    {
        Stop();
        lock (_gate) StartNewUnlocked();
        RemoveAttachment();
    }

    private void StartNewUnlocked()
    {
        _messages = [];
        _conversationId = Guid.NewGuid();
        _startedAt = _time.GetLocalNow();
    }

    /// <summary>Puts a kept conversation back on the page. The next question carries on from it.</summary>
    public void Open(SavedConversation conversation)
    {
        lock (_gate) if (conversation.Id == _conversationId && _messages.Count > 0) return;
        Stop();
        var messages = StudyChatRules.Opened(conversation, File.Exists);
        var subject = conversation.Subject is { } name && _library.Subjects.Contains(name) ? name : null;
        lock (_gate)
        {
            _messages = messages;
            _conversationId = conversation.Id;
            _startedAt = conversation.CreatedAt;
            _subject = subject;
        }
        RemoveAttachment();
    }

    /// <summary>Deletes a kept conversation. When it is the one on the page, the page starts a new one:
    /// the next answer would otherwise bring it back. False when its file could not be deleted.</summary>
    public bool Delete(Guid conversationId)
    {
        bool isOnPage;
        lock (_gate) isOnPage = conversationId == _conversationId;
        if (isOnPage) Stop();
        if (!_conversations.Delete(conversationId)) return false;
        if (isOnPage) StartNew();
        return true;
    }

    /// <summary>Deletes every kept conversation, and starts a new one. False when a file is still there.</summary>
    public bool DeleteAll()
    {
        Stop();
        var isGone = _conversations.DeleteAll();
        StartNew();
        return isGone;
    }

    private void Keep()
    {
        SavedConversation? kept;
        lock (_gate) kept = StudyChatRules.Kept(_conversationId, _startedAt, _time.GetLocalNow(), _messages);
        if (kept is not null) _conversations.Save(kept);
    }

    /// <summary>
    /// Saves an answer as a note with the question as its title. Again, it replaces that note. Only in
    /// Write mode, now or when it was asked. False when it was not saved.
    /// </summary>
    public async Task<bool> SaveAsNoteAsync(Guid answerId)
    {
        StudyChatMessage answer;
        string question;
        lock (_gate)
        {
            var index = IndexUnlocked(answerId);
            if (index < 1) return false;
            answer = _messages[index];
            // The rest of an answer is filed under the question it continues, not under "go on".
            question = GoOn.SearchQuestion(_messages[index - 1].Text, QuestionsUnlocked(index - 1));
        }
        if (answer.IsStudent || answer.Text.Length == 0 || !(_settings.StudyMode.MayWrite() || answer.ModeUsed.MayWrite())) return false;
        var (title, markdown) = StudyChatRules.AsNote(question, answer);
        string path;
        try
        {
            path = await Task.Run(() =>
            {
                var before = _library.Materials.FirstOrDefault(m => m.Kind == MaterialKind.Note && string.Equals(m.SourcePath, answer.SavedNotePath, StringComparison.OrdinalIgnoreCase));
                return _library.SaveNote(title, markdown, before?.Id);
            }).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"An answer could not be saved as a note: {error.GetType().Name}");
            return false;
        }
        lock (_gate)
        {
            // The student may have opened another conversation meanwhile. The note is saved all the same.
            if (IndexUnlocked(answerId) < 0) return true;
            ChangeUnlocked(answerId, message => message with { SavedNotePath = path });
        }
        Keep();
        Changed?.Invoke();
        return true;
    }

    private int IndexUnlocked(Guid id)
    {
        for (var index = 0; index < _messages.Count; index++)
            if (_messages[index].Id == id) return index;
        return -1;
    }

    // ---------------------------------------------------------------- an added file

    /// <summary>The file that goes with each question until it is taken off.</summary>
    public ChatAttachment? Attachment { get { lock (_gate) return _attachment; } }

    /// <summary>The name of the file being read now, or null.</summary>
    public string? ReadingName { get { lock (_gate) return _readingName; } }

    /// <summary>Why a file could not be added, for the student, until the next one.</summary>
    public string? AttachmentProblem { get { lock (_gate) return _attachmentProblem; } }

    /// <summary>The kinds a question can take along.</summary>
    public static bool CanAttach(string path) => StudyLibrary.KindForFileExtension(Path.GetExtension(path)) is MaterialKind.Pdf or MaterialKind.Image;

    /// <summary>
    /// Reads a PDF or a picture on this PC, to go with the next questions. Nothing is sent before a
    /// question is asked, and nothing is added to the library. It takes the place of the file before.
    /// </summary>
    public async Task AttachAsync(string path)
    {
        var name = Path.GetFileName(path);
        CancellationToken token;
        CancellationTokenSource mine;
        lock (_gate)
        {
            _reading?.Cancel();
            _reading = mine = new CancellationTokenSource();
            token = mine.Token;
            _readingName = name;
            _attachmentProblem = null;
        }
        Changed?.Invoke();

        ChatAttachment? attachment = null;
        string? problem = null;
        try { (attachment, problem) = await Task.Run(() => ReadAsync(path, name, token), token).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* taken off, or another file came */ }
        catch (MaterialReadException error) { problem = $"{name} can't be added: {error.Reason}."; }
        catch (Exception error)
        {
            _log.Warn($"A file could not be added to a question: {error.GetType().Name}");
            problem = $"{name} couldn't be opened.";
        }
        lock (_gate)
        {
            if (_reading == mine)
            {
                _reading = null;
                _readingName = null;
                _attachmentProblem = problem;
                if (attachment is not null) _attachment = attachment;
            }
            else attachment = null;
        }
        mine.Dispose();
        if (attachment is not null) Remember(path);
        Changed?.Invoke();
    }

    private async Task<(ChatAttachment? Attachment, string? Problem)> ReadAsync(string path, string name, CancellationToken token)
    {
        var kind = StudyLibrary.KindForFileExtension(Path.GetExtension(path));
        if (kind == MaterialKind.Pdf)
        {
            var pages = await _reader.ReadAsync(path, MaterialKind.Pdf, token, OpenDocument.MaximumPages).ConfigureAwait(false);
            if (OpenDocument.From(name, pages.PageCount ?? pages.PageTexts.Count, pages.PageTexts) is not { } document)
                return (null, $"There is no text to read in {name}. Add it to your library, where scanned pages can be read with AI.");
            return (new ChatAttachment(path, name, document, null), null);
        }
        if (kind == MaterialKind.Image)
        {
            var photo = await _pictures.PhotoAsync(path, token).ConfigureAwait(false);
            if (photo is null) return (null, $"{name} couldn't be opened.");
            return (new ChatAttachment(path, name, null, new LabeledImage(photo, PictureLabel)), null);
        }
        return (null, "A question can take a PDF or a picture along. Put other files in your library.");
    }

    public void RemoveAttachment()
    {
        lock (_gate)
        {
            _reading?.Cancel();
            _reading = null;
            _readingName = null;
            _attachment = null;
            _attachmentProblem = null;
        }
        Changed?.Invoke();
    }

    private void Remember(string path)
    {
        try { _settings.Update(s => s with { RecentAskFiles = RecentFiles.With(path, s.RecentAskFiles) }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The recent files could not be saved: {error.GetType().Name}"); }
    }

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            _reading?.Cancel();
            _reading = null;
        }
    }
}
