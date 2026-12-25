using Thambi.Core.Sketch;
using Thambi.Core.Ai;
using Thambi.Core.Cloud;
using Thambi.Core.ComputerControl;
using Thambi.Core.Drawing;
using Thambi.Core.Library;
using Thambi.Core.Marks;
using Thambi.Core.Memory;
using Thambi.Core.Notes;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Core.Routing;
using Thambi.Core.Speech;
using Thambi.Core.Study;
using Thambi.Core.Tags;
using Thambi.Core.Usage;

namespace Thambi.Core.Ask;

/// <summary>What one question produced (for the study window and for tests).</summary>
public sealed record AskOutcome(
    string SpokenText,
    string? Notes,
    int PointTargetCount,
    int MarkCount,
    int LibrarySourceCount,
    string ModelId,
    TokenUsage Usage,
    bool MemoryChanged,
    bool DictionaryChanged)
{
    /// <summary>Why the question went without a picture of the screen; null when it had one.</summary>
    public MissingPicture? WentWithoutPicture { get; init; }
    /// <summary>The answer reached the most it may be long, and there is more to say.</summary>
    public bool WasCutOff { get; init; }
}

/// <summary>A typed study-window answer: markdown with [n] citations and the sources they point to.</summary>
public sealed record StudyChatOutcome(string AnswerMarkdown, IReadOnlyList<StudySource> Sources, IReadOnlyList<int> CitedNumbers, TokenUsage Usage)
{
    /// <summary>The answer reached the most it may be long, so it stops in the middle.</summary>
    public bool WasCutOff { get; init; }
}

/// <summary>
/// The ask flow: the port of CompanionManager.sendTranscriptToClaudeWithScreenshot. Platform-free,
/// so the order of events below is unit-tested with fakes:
///   pictures of the monitors that matter → model routing → memory, library passages, the part of the
///   conversation that goes along → marks → one streamed answer (asked once more when the AI wants to see
///   the other monitors), whose opening may be spoken while the rest arrives → tags pulled out
///   (drawing, [STEP]/[MARK], memory, dictionary, notes, [POINT]) → the answer cut into pieces,
///   each carrying what happens when the voice reaches it → spoken → notes shown. How long marks stay is
///   the overlay's business (<see cref="MarkController"/>).
/// A new question cancels the one in flight. AskPipeline.Screens.cs is the part that looks,
/// AskPipeline.Speaking.cs the part between the text and the voice.
///
/// A question can also go without a picture: the student has switched off "Thambi can see my screen",
/// or today's pictures are used up. The answer then comes from the words alone, nothing is pointed at
/// or marked, and the student hears why (<see cref="MissingPictures"/>). The pipeline can ask the
/// switch, never change it.
/// </summary>
public sealed partial class AskPipeline
{
    public const int QuestionScreenshotMaxDimension = 1152;

    private readonly IScreenCapturer _capturer;
    private readonly IBusynessMapBuilder _busynessMaps;
    private readonly IAnswerModel _model;
    private readonly IAnswerModel _typedModel;
    private readonly ISpeechOutput _speech;
    private readonly IOverlayPresenter _overlay;
    private readonly IStudyLibrarySearch _library;
    private readonly ITextFileStore _memory;
    private readonly ITextFileStore _dictionary;
    private readonly IAskSettings _settings;
    private readonly INotesPresenter _notes;
    private readonly IDrawingPresenter _drawings;
    private readonly IComputerControl? _control;
    private readonly IStudentSketches? _sketches;
    private readonly ISketchStamper? _stamper;
    private readonly IScreenEye? _eye;
    private readonly DailyAllowance? _allowance;
    private readonly ITextLineFinder? _textLines;
    private readonly IQuestionTimes? _times;
    private readonly TimeProvider _clock;
    private readonly IThambiLog _log;

    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    /// <summary>The spoken conversation, with whole answers, oldest first.</summary>
    private readonly List<(ConversationTurn Turn, DateTimeOffset AnsweredAt)> _history = [];

    public AskPipeline(
        IScreenCapturer capturer, IBusynessMapBuilder busynessMaps, IAnswerModel model, ISpeechOutput speech,
        IOverlayPresenter overlay, IStudyLibrarySearch library, ITextFileStore memory, ITextFileStore dictionary,
        IAskSettings settings, INotesPresenter notes, IThambiLog? log = null,
        IDrawingPresenter? drawings = null, IComputerControl? control = null,
        IStudentSketches? sketches = null, ISketchStamper? stamper = null,
        IScreenEye? eye = null, DailyAllowance? allowance = null, IAnswerModel? typedModel = null,
        ITextLineFinder? textLines = null, IQuestionTimes? times = null, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _textLines = textLines;
        _times = times;
        _eye = eye;
        _allowance = allowance;
        _control = control;
        _sketches = sketches;
        _stamper = stamper;
        _drawings = drawings ?? new DrawingBoard();
        _capturer = capturer;
        _busynessMaps = busynessMaps;
        _model = model;
        // The same service. The app passes one that counts typed questions apart from spoken ones.
        _typedModel = typedModel ?? model;
        _speech = speech;
        _overlay = overlay;
        _library = library;
        _memory = memory;
        _dictionary = dictionary;
        _settings = settings;
        _notes = notes;
        _log = log ?? NullLog.Instance;
    }

    public bool IsAnswerInProgress { get; private set; }
    public IReadOnlyList<ConversationTurn> History { get { lock (_gate) return _history.Select(exchange => exchange.Turn).ToArray(); } }

    /// <summary>Stop button, or Escape.</summary>
    public void Stop()
    {
        End(_overlay.AnswerStopped);
        _sketches?.Drop();
    }

    /// <summary>The student holds the talk keys again: the answer says nothing more. Its marks stay as long
    /// as they would have after its last word.</summary>
    public void Interrupt() => End(_overlay.AnswerInterrupted);

    private void End(Action tellAboutTheMarks)
    {
        lock (_gate)
        {
            _current?.Cancel();
            _current = null;
        }
        DropEarlyLook();
        _times?.Forget();
        _speech.Stop();
        IsAnswerInProgress = false;
        // The stopped ask's own finally no longer owns the overlay (_current is cleared above),
        // so reset it here or the buddy would stay on "speaking".
        tellAboutTheMarks();
        _overlay.SetStatus(BuddyStatus.Idle);
        _overlay.ReturnToCursor();
    }

    /// <summary>Tells the overlay something about this question's marks, unless the question has been
    /// stopped or overtaken: what is said here can never arrive after <see cref="Stop"/>.</summary>
    private void WhileInCharge(CancellationToken token, Action tell)
    {
        lock (_gate)
        {
            if (!token.IsCancellationRequested) tell();
        }
    }

    /// <summary>A spoken (or Ctrl + Alt + T typed) question about the screen. Returns null when cancelled, or when it failed.</summary>
    /// <param name="failed">Gets the sentence that is said when there is no answer, just before it is said,
    /// so a page can show why. Not called when the student stopped it.</param>
    public async Task<AskOutcome?> AskAsync(string transcript, CancellationToken externalCancellation = default, Action<string>? failed = null)
    {
        var question = transcript.Trim();
        if (question.Length == 0) return null;

        CancellationTokenSource cancellation;
        lock (_gate)
        {
            _current?.Cancel();
            _current = cancellation = CancellationTokenSource.CreateLinkedTokenSource(externalCancellation);
        }
        var token = cancellation.Token;
        _speech.Stop();
        _overlay.AnswerInterrupted();
        IsAnswerInProgress = true;
        _overlay.SetStatus(BuddyStatus.Thinking);

        try
        {
            var mayOperate = ControlRunner.MayOperate(_control, _settings.StudyMode, question);
            if (mayOperate && ControlRules.UserAskedToOperate(question) && await OperateAsync(question, token).ConfigureAwait(false)) return null;
            // A task the words alone don't show ("turn this into bold") is handed over by the answering model itself.
            var outcome = await AnswerAsync(question, mayOperate && !ControlRules.UserAskedToOperate(question), token).ConfigureAwait(false);
            if (outcome is not null || await OperateAsync(question, token).ConfigureAwait(false)) return outcome;
            // It was a question after all: answer it the normal way.
            return await AnswerAsync(question, false, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return null; // the user spoke again, pressed Escape or Stop: an interruption, not an error
        }
        catch (BrokeOffException broken)
        {
            _log.Warn($"Ask failed after the opening: {broken.InnerException?.GetType().Name}");
            _times?.Forget();
            var sentence = SentenceFor(broken.InnerException);
            failed?.Invoke(sentence);
            AnswerBrokeOff?.Invoke(sentence);
            return null;
        }
        catch (Exception error)
        {
            _log.Warn($"Ask failed: {error.GetType().Name}");
            if (!token.IsCancellationRequested)
            {
                _times?.Forget(); // the sentence below is no answer
                var sentence = SentenceFor(error);
                failed?.Invoke(sentence);
                try { await _speech.SpeakAsync([new SpeechChunk(sentence, sentence, 0, null)], token).ConfigureAwait(false); }
                catch (Exception) { /* the voice itself is down; the status shows idle */ }
            }
            return null;
        }
        finally
        {
            // Whatever the voice has not shown by the time it ends is shown then.
            _drawings.RevealAll();
            lock (_gate)
            {
                if (_current == cancellation)
                {
                    // Only the ask still in charge fades the marks: a newer question may have new ones.
                    _sketches?.ClearSoon();
                    _current = null;
                    IsAnswerInProgress = false;
                    _overlay.AnswerEnded();
                    _overlay.SetStatus(BuddyStatus.Idle);
                    _overlay.ReturnToCursor();
                }
            }
            cancellation.Dispose();
        }
    }

    /// <summary>A server limit or a missing token is said in its own words; anything else gets the general sentence.</summary>
    private static string SentenceFor(Exception? error) => error is IUserFacingError facing ? facing.UserMessage : Prompts.ErrorFallbackSentence;

    /// <summary>Does the task. False when it turned out to be a question.</summary>
    private async Task<bool> OperateAsync(string transcript, CancellationToken token)
    {
        ConversationTurn? last;
        lock (_gate) last = _history.Count == 0 ? null : _history[^1].Turn;
        var outcome = await _control!.RunAsync(ControlRunner.TaskText(transcript, last), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        string line;
        switch (outcome)
        {
            case ControlOutcome.NotATask: return false;
            case ControlOutcome.Stopped: return true;
            case ControlOutcome.Finished done: line = done.Say.Length == 0 ? "done." : done.Say; break;
            case ControlOutcome.CouldNot could: line = could.Say.Length == 0 ? "sorry, i couldn't finish that." : could.Say; break;
            default: return true;
        }
        Remember(transcript, line);
        _overlay.SetStatus(BuddyStatus.Speaking);
        await _speech.SpeakAsync(SpeechChunker.MakeChunks([new SpokenSegment(line, null)]), token).ConfigureAwait(false);
        return true;
    }

    /// <summary>Adds an exchange to the conversation. One without an answer is of no use to the next question.</summary>
    private void Remember(string transcript, string answer)
    {
        if (string.IsNullOrWhiteSpace(answer)) return;
        lock (_gate)
        {
            _history.Add((new ConversationTurn(transcript, answer), _clock.GetUtcNow()));
            _history.RemoveRange(0, HistoryWindow.Trimmed(_history.Count));
        }
    }

    /// <summary>The part of the conversation that goes along with this question. What a long pause makes useless
    /// is forgotten here.</summary>
    private (IReadOnlyList<ConversationTurn> Turns, bool MarksTheEnd) ConversationFor(string question, bool sendsPassages)
    {
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            var plan = HistoryPlan.For(question,
                _history.Select(e => new HistoryPlan.Exchange(e.Turn.UserText, e.Turn.AssistantText, (now - e.AnsweredAt).TotalSeconds)).ToArray(), sendsPassages);
            _history.RemoveRange(0, plan.Forget);
            var sent = _history.TakeLast(plan.Send).Select(e => e.Turn).ToArray();
            for (var i = 0; i < sent.Length; i++)
                sent[i] = sent[i] with { AssistantText = HistoryPlan.Shortened(sent[i].AssistantText, plan.KeepsTheEndOfTheLastAnswer && i == sent.Length - 1) };
            _log.Info($"Conversation: {sent.Length} of {_history.Count} exchange(s) go along");
            return (sent, plan.MarksTheEnd);
        }
    }

    /// <param name="mayHandOver">The model may reply [OPERATE]; then the result is null and the words are a task.</param>
    private async Task<AskOutcome?> AnswerAsync(string transcript, bool mayHandOver, CancellationToken token)
    {
        // The first sentence may be spoken while the rest still arrives.
        var early = new EarlyVoice();
        try { return await AnswerAsync(transcript, mayHandOver, early, token).ConfigureAwait(false); }
        catch (Exception error) when (early.HasBegun && !token.IsCancellationRequested)
        {
            await early.EndAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            throw new BrokeOffException(error);
        }
        finally { early.Close(); }
    }

    private async Task<AskOutcome?> AnswerAsync(string transcript, bool mayHandOver, EarlyVoice early, CancellationToken token)
    {
        // 1. See: only the monitors that matter. None while the screen is switched off, or when the question
        // has nothing to do with it: it then goes on its own.
        var look = await LookAsync(transcript, token).ConfigureAwait(false);
        if (look.Captures.Count > 0) _times?.Reached(TimedStep.Pictures);

        // 2. Think: model, instructions, memory, library.
        var decision = ModelRouter.ServerChosen;
        _log.Info($"Model routing: {decision.ModelId} ({decision.Reason})");
        var memoryFile = _memory.Load();
        // "Draw a circle around the mistake" is about the screen, so that is a mark instead of a drawing.
        var userAskedForDrawing = DrawingRules.UserAskedToDraw(transcript) && !TimedTags.UserAskedToDrawOnScreen(transcript);
        var askedForWriting = NotesRules.UserAskedToWrite(transcript) || NotesRules.UserAskedToDraft(transcript);
        var studyMode = _settings.StudyMode;
        // The same for every student, so everyone's questions read one kept copy of it. What differs between
        // students or settings follows in its own block.
        var commonInstructions = Prompts.VoiceSystemPrompt + TimedTags.MarkPromptSection;
        var personalInstructions = Prompts.WindowsFacts + ControlRules.PromptSection(mayHandOver, _control?.IsSwitchedOn == true && studyMode.MayOperate()) + MemoryRules.PromptSection(memoryFile);

        string? librarySection = null;
        string? subjectMemory = null;
        var librarySourceCount = 0;
        if (!_library.IsEmpty || studyMode.UsesOnlyMaterials())
        {
            // "Go on" is about the same passages as the question before it.
            var search = GoOn.SearchQuestion(transcript, History.Select(turn => turn.UserText));
            var (sources, isRelevant) = await _library.FindSourcesAsync(search, null, 4, token, dropsWeakOnes: !studyMode.UsesOnlyMaterials()).ConfigureAwait(false);
            if (isRelevant || studyMode.UsesOnlyMaterials())
            {
                librarySection = StudyLibrary.PromptSection(sources, studyMode, isSpoken: true);
                subjectMemory = _library.SubjectMemoryFor(null, sources);
                librarySourceCount = sources.Count;
                _log.Info($"Library: {sources.Count} passage(s){(subjectMemory is null ? "" : ", subject kept in memory")}");
            }
        }
        token.ThrowIfCancellationRequested();
        var (history, marksEndOfHistory) = ConversationFor(transcript, sendsPassages: librarySection is not null);

        // Sends the question with what "look" holds now.
        async Task<(AnswerResult Answer, Telling Telling)> AskOnceAsync(bool looksAgain)
        {
            // Marks of earlier answers: they go, or stay, or turn out to belong to another page. The question
            // says which are left, since they are not in the picture. The picture is only looked at (which
            // takes a moment) when there are any.
            var places = new BusyPlaces(look.Captures, SafeBuild, token);
            IReadOnlyList<ScreenBusynessMap?> mapsUnderMarks = _overlay.IsShowingMarks ? await places.MapsAsync().ConfigureAwait(false) : [];
            var asked = Task.FromResult<string?>(null);
            WhileInCharge(token, () => asked = _overlay.MarksForQuestionAsync(look.Captures, mapsUnderMarks, look.Page, looksAgain));
            var keptMarksNote = await asked.WaitAsync(token).ConfigureAwait(false);
            // Draw while talking: the student's strokes go into their screen's picture, and the question says where.
            var now = DateTimeOffset.Now;
            var sketches = ScreenSketchRules.Numbered(_sketches?.Snapshot() ?? [], now);
            var sketchNote = ScreenSketchRules.PromptNote(sketches, look.Captures, now);
            if (sketchNote is not null) _log.Info("Your marks go with the screenshot");
            var pictures = LabelledPictures(look.Captures, sketches, now);
            token.ThrowIfCancellationRequested();

            // Asked once more right before sending: pictures taken before the student switched the screen off a
            // moment ago stay on this PC.
            if (look.Captures.Count > 0 && !MaySeeTheScreen) look = Without(look, MissingPicture.EyeClosed);
            // "Prefer marks to the pointer" goes with the question, never into the cached instructions.
            var withPictureNote = (sketchNote ?? "") + (keptMarksNote ?? "") + (_settings.MarkOptions.PrefersMarks ? TimedTags.PreferMarksNote : "");

            async Task<(AnswerResult, Telling)> SendAsync()
            {
                var extraInstructions = new List<string>();
                if (userAskedForDrawing) extraInstructions.Add(DrawingRules.PromptSection);
                // Nothing can be marked in a picture the model doesn't have.
                if (look.CapturesToDrawOn.Count > 0 && TimedTags.UserAskedToMark(transcript) && !userAskedForDrawing) extraInstructions.Add(TimedTags.MarkRequestSection);
                early.Listen(AnswerOpening.IsAllowed(userAskedForDrawing, askedForWriting, ControlRules.UserAskedToOperate(transcript), mayHandOver,
                    look.LeavesScreensOut, look.Missing?.SpokenNote(_eye?.IsClosedLineSaid == true) is not null));
                var telling = new Telling(this, places, look.CapturesToDrawOn, token);
                _times?.Reached(TimedStep.Sent);
                var answer = await _model.StreamAsync(new AnswerRequest
                {
                    Model = decision.ModelId,
                    SystemPrompt = commonInstructions,
                    PersonalInstructions = personalInstructions,
                    UserPrompt = transcript + MissingPictures.NoteFor(transcript, look.Missing, look.Captures.Count == 0 ? null : withPictureNote)
                        + (look.MayAskForOthers ? ScreenChoice.LeftOutNote(look.ScreenCount) : ""),
                    Images = look.Captures.Count == 0 ? [] : pictures,
                    History = history,
                    MarksEndOfHistory = marksEndOfHistory,
                    SubjectMemoryText = subjectMemory,
                    ExtraInstructions = extraInstructions.Count == 0 ? null : string.Join("\n\n", extraInstructions),
                    PassagesText = librarySection,
                }, textSoFar =>
                {
                    _times?.Reached(TimedStep.FirstText);
                    telling.Hear(textSoFar, early);
                }, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                _log.Info($"Tokens: {answer.Usage.Summary} ({StudyCost.Label(answer.Usage.Rupees)})");
                return (answer, telling);
            }
            try { return await SendAsync().ConfigureAwait(false); }
            catch (Exception error) when (look.Captures.Count > 0 && error is IRefusedQuestion { IsOnlyThePictures: true })
            {
                // Ask again with the words alone.
                look = Without(look, MissingPicture.UsedUp);
                token.ThrowIfCancellationRequested();
                return await SendAsync().ConfigureAwait(false);
            }
        }

        var (answer, telling) = await AskOnceAsync(looksAgain: false).ConfigureAwait(false);
        if (look.MayAskForOthers && ScreenChoice.AsksForOtherScreens(answer.Text))
        {
            // What the student means is on a monitor that was left out: once more with all of them.
            _log.Info("The AI asks for the other screens");
            look = await LookAtOtherScreensAsync(look, token).ConfigureAwait(false);
            (answer, telling) = await AskOnceAsync(looksAgain: true).ConfigureAwait(false);
        }

        if (mayHandOver && answer.Text.Contains(ControlRules.HandoffTag, StringComparison.Ordinal))
        {
            _log.Info("Handed over: the words are something to do");
            _times?.Forget();
            WhileInCharge(token, _overlay.AnswerEnded);
            return null;
        }

        // 3. Read the answer. Nothing below is spoken unless it survives every gate.
        var raw = ScreenChoice.WithoutTag(answer.Text).Replace(ControlRules.HandoffTag, "", StringComparison.Ordinal);
        // The answer reached its longest length: the voice ends with a whole sentence and says so. Notes or a
        // drawing that were cut in the middle are shown as far as they go.
        var saysThereIsMore = answer.WasCutOff && !CutOffAnswer.EndsInsideNotesOrDrawing(raw);
        if (saysThereIsMore) raw = CutOffAnswer.ToLastSentence(raw);
        var drawing = DrawingRules.ExtractDrawing(raw);
        // Drawn only when the user asked for one. The reply forgot the drawing but the words named a ready-made model: show it anyway.
        var picture = userAskedForDrawing && drawing.Source is not null ? DrawingParser.Parse(drawing.Source) : null;
        if (picture is null && userAskedForDrawing && DrawingRules.ModelNamed(transcript) is { } modelId) picture = DrawingParser.Parse($"type: model\nmodel: {modelId}");
        if (picture is null && drawing.Source is not null) _log.Info(userAskedForDrawing ? "Drawing dropped: it could not be read" : "Drawing dropped: the question didn't ask for one");
        var timed = TimedTags.Extract(TimedTags.WithoutLeakedReasoning(drawing.SpokenText));

        // Memory and dictionary change only when the user's own words asked for it.
        var memoryTags = MemoryRules.ExtractTags(timed.Text);
        var dictionaryTags = DictionaryRules.ExtractTags(memoryTags.Text);
        var dictionaryChanged = false;
        if (dictionaryTags.Learn.Count > 0)
        {
            var before = _dictionary.Load();
            var after = DictionaryRules.Adding(dictionaryTags.Learn.Take(3), before, allowCorrections: DictionaryRules.UserAskedToTeach(transcript));
            if (DictionaryRules.Parse(after) is var parsedAfter && !SameEntries(DictionaryRules.Parse(before), parsedAfter))
            {
                _dictionary.Save(after);
                dictionaryChanged = true;
            }
        }
        var updatedMemory = memoryFile;
        if (memoryTags.Forget.Count > 0 && MemoryRules.UserAskedToForget(transcript)) updatedMemory = MemoryRules.Removing(memoryTags.Forget, updatedMemory);
        if (memoryTags.Remember.Count > 0 && MemoryRules.UserAskedToRemember(transcript)) updatedMemory = MemoryRules.Adding(memoryTags.Remember, updatedMemory);
        var memoryChanged = updatedMemory != memoryFile;
        if (memoryChanged) _memory.Save(updatedMemory);

        // Notes: never spoken; shown only if the user said "write" (or asked for a draft), in Write mode.
        var notes = NotesRules.ExtractNotes(dictionaryTags.Text);
        var notesToShow = askedForWriting && studyMode.MayWrite() ? notes.Notes : null;
        if (notes.Notes is not null && notesToShow is null) _log.Info("Notes dropped: the question didn't ask to write, or the mode doesn't allow it");

        var pointing = PointTagParser.Parse(notes.SpokenText);
        var spokenText = TimedTags.Stripped(pointing.SpokenText);
        // Without a picture the model was told not to point or draw on the screen: a place it gave anyway is a guess.
        // The maps also say where a page is light or dark.
        if (look.CapturesToDrawOn.Count > 0 && AheadOfTime.NamesAPlace(answer.Text)) await telling.Places.MapsAsync().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        // 4. Point: each target fires when the voice reaches its sentence.
        var pieces = SpokenPieces(pointing, timed.Events);
        var things = pieces.SelectMany(piece => piece.Shows).ToArray();
        var targetCount = things.Count(thing => telling.TargetOf(thing) is not null);
        var markCount = things.Count(thing => telling.MarkOf(thing) is not null);
        if (early.HasBegun) pieces = AnswerOpening.Remaining(early.Pieces, pieces);
        var segments = telling.Segments(pieces);

        if (picture is not null)
        {
            // A drawing in parts always builds up. [STEP] tags set the timing; without them the parts are spread over the sentences.
            var buildsUp = picture.StepCount > 1;
            _drawings.Show(picture, buildsUp);
            _log.Info($"Drawing shown ({picture.StepCount} part(s))");
            if (buildsUp && !timed.Events.Any(e => e is TimedEvent.RevealStep)) SpreadParts(segments, picture.StepCount);
        }

        Remember(transcript, (notesToShow is null ? spokenText : spokenText + "\n[NOTES]\n" + notesToShow + "\n[/NOTES]")
            + (picture is null ? "" : $" (you also showed a drawing titled \"{picture.Title}\")"));

        // 5. Speak.
        if (spokenText.Trim().Length == 0 && !early.HasBegun)
        {
            // A tag-only answer: point and mark straight away instead of waiting for a voice.
            _times?.Forget();
            foreach (var segment in segments) segment.OnStartedSpeaking?.Invoke();
        }
        else
        {
            // Said first when the answer went without the screen, so the student knows why. The closed eye
            // is said once each time it is closed, counted from when the voice says it.
            if (!early.HasBegun && look.Missing is { } missing && missing.SpokenNote(_eye?.IsClosedLineSaid == true) is { } note)
            {
                segments.Insert(0, new SpokenSegment(note, () =>
                {
                    telling.VoiceIsHeard();
                    if (missing == MissingPicture.EyeClosed) _eye?.ClosedLineWasSaid();
                }));
            }
            if (saysThereIsMore) segments.Add(new SpokenSegment(CutOffAnswer.SpokenNote));
            if (early.HasBegun) await early.FinishAsync(segments).ConfigureAwait(false);
            else await _speech.SpeakAsync(SpeechChunker.MakeChunks(segments), token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();

        if (notesToShow is not null) _notes.ShowNotes(notesToShow);

        return new AskOutcome(spokenText, notesToShow, targetCount, markCount, librarySourceCount, decision.ModelId, answer.Usage, memoryChanged, dictionaryChanged)
        {
            WentWithoutPicture = look.Missing,
            WasCutOff = saysThereIsMore,
        };
    }

    /// <summary>One sentence per piece, so each part of a drawing can arrive with its own.</summary>
    private void SpreadParts(List<SpokenSegment> segments, int partCount)
    {
        var pieces = new List<SpokenSegment>();
        foreach (var segment in segments)
        {
            var sentences = SentenceSplitter.Sentences(segment.Text);
            if (sentences.Count <= 1) { pieces.Add(segment); continue; }
            for (var i = 0; i < sentences.Count; i++) pieces.Add(new SpokenSegment(sentences[i], i == 0 ? segment.OnStartedSpeaking : null));
        }
        for (var part = 0; part < partCount && pieces.Count > 0; part++)
        {
            var index = Math.Min(pieces.Count - 1, part * pieces.Count / partCount);
            var existing = pieces[index].OnStartedSpeaking;
            pieces[index] = pieces[index] with { OnStartedSpeaking = () => { existing?.Invoke(); _drawings.RevealNextStep(); } };
        }
        segments.Clear();
        segments.AddRange(pieces);
    }

    /// <summary>A typed question in the study window: no screenshot, answered in markdown with numbered sources.</summary>
    /// <param name="context">What goes along: earlier turns, language, marks, a file the student added.</param>
    public async Task<StudyChatOutcome> StudyChatAsync(string typedQuestion, string? subjectScope, StudyChatContext? context = null, CancellationToken token = default)
    {
        context ??= new StudyChatContext();
        var question = Prompts.PreparedTypedQuestion(typedQuestion) ?? throw new ArgumentException("Empty question", nameof(typedQuestion));
        var studyMode = _settings.StudyMode;
        var goesOn = GoOn.IsAsked(question);
        var format = StudyChatRules.FormatFor(question, context.Format);
        // "Go on" is about the same passages as the question before it.
        var searchText = await SearchTextAsync(GoOn.SearchQuestion(question, context.EarlierQuestions), token).ConfigureAwait(false);
        var (sources, _) = await _library.FindSourcesAsync(searchText, subjectScope, 6, token, dropsWeakOnes: !studyMode.UsesOnlyMaterials()).ConfigureAwait(false);
        var subjectMemory = _library.SubjectMemoryFor(subjectScope, sources);
        if (subjectMemory is not null) sources = sources.Take(StudyChatRules.SourcesWithSubjectMemory).ToArray();
        context.OnSources?.Invoke(sources);
        var passages = _library.IsEmpty && !studyMode.UsesOnlyMaterials() ? null : StudyLibrary.PromptSection(sources, studyMode, isSpoken: false);
        var personalInstructions = context.Language.Instruction(answeringStudent: true)
            + (studyMode.MayWrite() ? "" : StudyChatRules.NoWritingRule) + MemoryRules.PromptSection(_memory.Load());
        var decision = ModelRouter.ServerChosen;
        var answer = await _typedModel.StreamAsync(new AnswerRequest
        {
            Model = decision.ModelId,
            SystemPrompt = Prompts.StudyChatSystemPrompt,
            PersonalInstructions = personalInstructions,
            // The note is only for a question about the switch "Thambi can see my screen" itself.
            // The rest of an answer is not a second full answer of the chosen length.
            UserPrompt = (goesOn ? question : StudyChatRules.UserPrompt(question, format)) + MissingPictures.NoteFor(question, null, null),
            Images = context.Pictures,
            History = context.History,
            SubjectMemoryText = subjectMemory,
            // An added file stays the same for the next questions, so the AI service may keep it. The
            // passages change with each question.
            DocumentText = context.AttachedText,
            PassagesText = passages,
            MaximumOutputTokens = format.MaximumOutputTokens(),
        }, context.OnText, token).ConfigureAwait(false);
        var cleaned = StudyLibrary.WithoutUnknownCitations(TimedTags.WithoutLeakedReasoning(answer.Text), sources.Count);
        return new StudyChatOutcome(cleaned, sources, StudyLibrary.CitedSourceNumbers(cleaned, sources.Count), answer.Usage) { WasCutOff = answer.WasCutOff };
    }

    /// <summary>
    /// English notes can't be searched with Tamil or Hindi words, so those become English search words
    /// first (one tiny request, well under a paisa). When that fails the question is searched as typed.
    /// </summary>
    private async Task<string> SearchTextAsync(string question, CancellationToken token)
    {
        if (_library.IsEmpty || !StudyLanguageRules.IsMostlyIndianScript(question)) return question;
        try
        {
            var reply = await _typedModel.StreamAsync(new AnswerRequest
            {
                Model = ModelRouter.HaikuModelId,
                SystemPrompt = StudyLanguageRules.SearchTranslationPrompt,
                UserPrompt = question,
                MaximumOutputTokens = 60,
            }, null, token).ConfigureAwait(false);
            var words = TimedTags.WithoutLeakedReasoning(reply.Text).Trim();
            return words.Length == 0 ? question : $"{question} {words}";
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            _log.Warn($"Search words for a question could not be made: {error.GetType().Name}");
            return question;
        }
    }

    private ScreenBusynessMap? SafeBuild(ScreenCapture capture)
    {
        try { return _busynessMaps.Build(capture); }
        catch (Exception error)
        {
            _log.Warn($"Busy-areas map failed: {error.GetType().Name}");
            return null; // pointing falls back to the simple up-left placement
        }
    }

    private static bool SameEntries(DictionaryRules.Entries a, DictionaryRules.Entries b) =>
        a.Terms.SequenceEqual(b.Terms) && a.Corrections.SequenceEqual(b.Corrections);
}
