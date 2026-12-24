using Thambi.Core.Sketch;
using Thambi.Core.Ai;
using Thambi.Core.Cloud;
using Thambi.Core.ComputerControl;
using Thambi.Core.Drawing;
using Thambi.Core.Library;
using Thambi.Core.Memory;
using Thambi.Core.Notes;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Core.Routing;
using Thambi.Core.Speech;
using Thambi.Core.Tags;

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
}

/// <summary>A typed study-window answer: markdown with [n] citations and the sources they point to.</summary>
public sealed record StudyChatOutcome(string AnswerMarkdown, IReadOnlyList<StudySource> Sources, IReadOnlyList<int> CitedNumbers, TokenUsage Usage);

/// <summary>
/// The ask flow: the port of CompanionManager.sendTranscriptToClaudeWithScreenshot. Platform-free,
/// so the order of events below is unit-tested with fakes:
///   screenshot of every monitor → busy-areas maps (in parallel with the model call) → model
///   routing → memory, marks and library passages → one streamed answer → tags pulled out
///   (drawing, [STEP]/[MARK], memory, dictionary, notes, [POINT]) → the answer cut into pieces,
///   each carrying what happens when the voice reaches it → spoken → marks cleared, notes shown.
/// A new question cancels the one in flight.
///
/// A question can also go without a picture: the student has switched off "Thambi can see my screen",
/// or today's pictures are used up. The answer then comes from the words alone, nothing is pointed at
/// or marked, and the student hears why (<see cref="MissingPictures"/>). The pipeline can ask the
/// switch, never change it.
/// </summary>
public sealed class AskPipeline
{
    public const int QuestionScreenshotMaxDimension = 1152;
    public const int MaximumHistoryExchanges = 10;
    public const int MaximumHistoryAnswerCharacters = 600;
    public static readonly TimeSpan MarksLingerAfterSpeech = TimeSpan.FromSeconds(7);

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
    private readonly IThambiLog _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private CancellationTokenSource? _marksClear;
    private readonly List<ConversationTurn> _history = [];

    public AskPipeline(
        IScreenCapturer capturer, IBusynessMapBuilder busynessMaps, IAnswerModel model, ISpeechOutput speech,
        IOverlayPresenter overlay, IStudyLibrarySearch library, ITextFileStore memory, ITextFileStore dictionary,
        IAskSettings settings, INotesPresenter notes, IThambiLog? log = null, Func<TimeSpan, CancellationToken, Task>? delay = null,
        IDrawingPresenter? drawings = null, IComputerControl? control = null,
        IStudentSketches? sketches = null, ISketchStamper? stamper = null,
        IScreenEye? eye = null, DailyAllowance? allowance = null, IAnswerModel? typedModel = null)
    {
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
        _delay = delay ?? Task.Delay;
    }

    public bool IsAnswerInProgress { get; private set; }
    public IReadOnlyList<ConversationTurn> History { get { lock (_gate) return _history.ToArray(); } }

    /// <summary>Stop button, Escape, or a new press of the keys.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _current?.Cancel();
            _current = null;
        }
        _speech.Stop();
        IsAnswerInProgress = false;
        // The stopped ask's own finally no longer owns the overlay (_current is cleared above),
        // so reset it here or the buddy would stay on "speaking".
        ClearMarksNow();
        _overlay.SetStatus(BuddyStatus.Idle);
        _overlay.ReturnToCursor();
    }

    /// <summary>A spoken (or Ctrl + Alt + T typed) question about the screen. Returns null when cancelled.</summary>
    public async Task<AskOutcome?> AskAsync(string transcript, CancellationToken externalCancellation = default)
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
        ClearMarksNow();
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
        catch (Exception error)
        {
            _log.Warn($"Ask failed: {error.GetType().Name}");
            if (!token.IsCancellationRequested)
            {
                // A server limit or a missing token is said in its own words; anything else gets the general sentence.
                var sentence = error is IUserFacingError facing ? facing.UserMessage : Prompts.ErrorFallbackSentence;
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
                    _overlay.SetStatus(BuddyStatus.Idle);
                    _overlay.ReturnToCursor();
                }
            }
            cancellation.Dispose();
        }
    }

    /// <summary>Does the task. False when it turned out to be a question.</summary>
    private async Task<bool> OperateAsync(string transcript, CancellationToken token)
    {
        ConversationTurn? last;
        lock (_gate) last = _history.Count == 0 ? null : _history[^1];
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

    private void Remember(string transcript, string answer)
    {
        lock (_gate)
        {
            _history.Add(new ConversationTurn(transcript, ShortenedForHistory(answer)));
            if (_history.Count > MaximumHistoryExchanges) _history.RemoveRange(0, _history.Count - MaximumHistoryExchanges);
        }
    }

    /// <summary>False from the moment the student switches the screen off, also halfway through an answer.
    /// The capturer has the switch too and refuses on its own.</summary>
    private bool MaySeeTheScreen => _eye?.IsOpenNow() != false;

    /// <summary>Pictures of every monitor for a question, or null while the screen is switched off.</summary>
    private async Task<IReadOnlyList<ScreenCapture>?> CapturesForQuestionAsync(CancellationToken token)
    {
        if (MaySeeTheScreen)
        {
            try { return await _capturer.CaptureAllAsync(QuestionScreenshotMaxDimension, token).ConfigureAwait(false); }
            catch (ScreenEyeClosedException) { /* switched off while the pictures were being taken */ }
        }
        _log.Info("The screen is switched off: answering from the words alone");
        return null;
    }

    /// <param name="mayHandOver">The model may reply [OPERATE]; then the result is null and the words are a task.</param>
    private async Task<AskOutcome?> AnswerAsync(string transcript, bool mayHandOver, CancellationToken token)
    {
        // 1. See: every monitor, cursor monitor first. Busy-areas maps are built while the model thinks.
        var taken = await CapturesForQuestionAsync(token).ConfigureAwait(false);
        var captures = taken ?? [];
        token.ThrowIfCancellationRequested();
        var mapsTask = Task.Run(() => captures.Select(capture => SafeBuild(capture)).ToArray(), token);
        // Draw while talking: the student's strokes go into their screen's picture, and the question says where.
        var now = DateTimeOffset.Now;
        var sketches = ScreenSketchRules.Numbered(_sketches?.Snapshot() ?? [], now);
        var images = captures.Select(c =>
        {
            var marks = ScreenSketchRules.On(sketches, c.MonitorBounds, now);
            var data = marks.Count == 0 || _stamper is null ? c.ImageData : _stamper.Stamp(marks, c.ImageData, c.MonitorBounds) ?? c.ImageData;
            return new LabeledImage(data, c.LabelForModel);
        }).ToArray();
        var sketchNote = ScreenSketchRules.PromptNote(sketches, captures, now);
        if (sketchNote is not null) _log.Info("Your marks go with the screenshot");

        // 2. Think: model, instructions, memory, library.
        var decision = ModelRouter.ServerChosen;
        _log.Info($"Model routing: {decision.ModelId} ({decision.Reason})");
        var memoryFile = _memory.Load();
        // "Draw a circle around the mistake" is about the screen, so that is a mark instead of a drawing.
        var userAskedForDrawing = DrawingRules.UserAskedToDraw(transcript) && !TimedTags.UserAskedToDrawOnScreen(transcript);
        var studyMode = _settings.StudyMode;
        var systemPrompt = Prompts.VoiceSystemPrompt + TimedTags.MarkPromptSection + ControlRules.PromptSection(mayHandOver, _control?.IsSwitchedOn == true && studyMode.MayOperate()) + MemoryRules.PromptSection(memoryFile);

        string? librarySection = null;
        string? subjectMemory = null;
        var librarySourceCount = 0;
        if (!_library.IsEmpty || studyMode.UsesOnlyMaterials())
        {
            var (sources, isRelevant) = await _library.FindSourcesAsync(transcript, null, 4, token).ConfigureAwait(false);
            if (isRelevant || studyMode.UsesOnlyMaterials())
            {
                librarySection = StudyLibrary.PromptSection(sources, studyMode, isSpoken: true);
                subjectMemory = _library.SubjectMemoryFor(null, sources);
                librarySourceCount = sources.Count;
                _log.Info($"Library: {sources.Count} passage(s){(subjectMemory is null ? "" : ", subject kept in memory")}");
            }
        }
        token.ThrowIfCancellationRequested();

        List<ConversationTurn> history;
        lock (_gate) history = _history.ToList();

        AnswerRequest Request(IReadOnlyList<LabeledImage> pictures, MissingPicture? without)
        {
            var extraInstructions = new List<string>();
            if (userAskedForDrawing) extraInstructions.Add(DrawingRules.PromptSection);
            // Nothing can be marked in a picture the model doesn't have.
            if (without is null && TimedTags.UserAskedToMark(transcript) && !userAskedForDrawing) extraInstructions.Add(TimedTags.MarkRequestSection);
            return new AnswerRequest
            {
                Model = decision.ModelId,
                SystemPrompt = systemPrompt,
                // "Prefer marks to the pointer" goes with the question, never into the cached instructions.
                UserPrompt = transcript + MissingPictures.NoteFor(transcript, without, (sketchNote ?? "") + (_settings.MarkOptions.PrefersMarks ? TimedTags.PreferMarksNote : "")),
                Images = pictures,
                History = history,
                SubjectMemoryText = subjectMemory,
                DocumentText = librarySection,
                // Passages picked for one question change every time: caching them only adds the surcharge.
                CachesDocumentText = false,
                ExtraInstructions = extraInstructions.Count == 0 ? null : string.Join("\n\n", extraInstructions),
            };
        }

        // Decided here, right before sending: pictures taken before the student switched the screen off a
        // moment ago stay on this PC. Near the end of today's pictures as many go as are left, the monitor
        // with the pointer first.
        var plan = MissingPictures.Plan(taken is not null && MaySeeTheScreen, images.Length, _allowance?.UploadsLeft);
        var missing = plan.Missing;
        AnswerResult answer;
        try
        {
            answer = await _model.StreamAsync(Request(images.Take(plan.PicturesToSend).ToArray(), missing), null, token).ConfigureAwait(false);
        }
        catch (Exception error) when (plan.PicturesToSend > 0 && error is IRefusedQuestion { IsOnlyThePictures: true })
        {
            // Ask again with the words alone.
            _log.Info("Today's pictures are used up: asking again without the screen");
            token.ThrowIfCancellationRequested();
            missing = MissingPicture.UsedUp;
            answer = await _model.StreamAsync(Request([], missing), null, token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        _log.Info($"Tokens: {answer.Usage.Summary} ({StudyCost.Label(answer.Usage.Rupees)})");

        if (mayHandOver && answer.Text.Contains(ControlRules.HandoffTag, StringComparison.Ordinal))
        {
            _log.Info("Handed over: the words are something to do");
            return null;
        }

        // 3. Read the answer. Nothing below is spoken unless it survives every gate.
        var raw = answer.Text.Replace(ControlRules.HandoffTag, "", StringComparison.Ordinal);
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
        var askedForWriting = NotesRules.UserAskedToWrite(transcript) || NotesRules.UserAskedToDraft(transcript);
        var notesToShow = askedForWriting && studyMode.MayWrite() ? notes.Notes : null;
        if (notes.Notes is not null && notesToShow is null) _log.Info("Notes dropped: the question didn't ask to write, or the mode doesn't allow it");

        var pointing = PointTagParser.Parse(notes.SpokenText);
        var spokenText = TimedTags.Stripped(pointing.SpokenText);
        // The maps are ready long before the answer. They also say where a page is light or dark.
        var maps = await mapsTask.ConfigureAwait(false);
        // Without a picture the model was told not to point or draw on the screen: a place it gave anyway is a guess.
        var mayDrawOnScreen = missing is null;
        var marks = new Dictionary<int, ScreenMark>();
        for (var i = 0; mayDrawOnScreen && i < timed.Events.Count; i++)
            if (timed.Events[i] is TimedEvent.Mark { Tag: var tag } && ScreenMapping.Resolve(tag, captures, maps) is { } mark) marks[i] = mark;

        // 4. Point: each target fires when the voice reaches its sentence.
        var speaking = false;
        void MarkSpeaking()
        {
            if (speaking) return;
            speaking = true;
            _overlay.SetStatus(BuddyStatus.Speaking);
        }
        void FireEvent(int index)
        {
            if (index < timed.Events.Count && timed.Events[index] is TimedEvent.Mark && marks.TryGetValue(index, out var mark))
            {
                if (MaySeeTheScreen) _overlay.ShowMark(mark, captures[mark.MonitorIndex]);
            }
            else if (index < timed.Events.Count && timed.Events[index] is TimedEvent.RevealStep)
                _drawings.RevealNextStep();
        }

        var segments = new List<SpokenSegment>();
        var targetCount = 0;
        foreach (var segment in pointing.SpeechSegments)
        {
            var resolved = segment.Target is null || !mayDrawOnScreen ? null : ScreenMapping.Resolve(segment.Target, captures, maps);
            if (resolved is not null) targetCount++;
            var pieces = TimedTags.Split(segment.Text);
            if (pieces.Count == 0) pieces = [new TimedPiece(segment.Text, [])];
            for (var p = 0; p < pieces.Count; p++)
            {
                var target = p == 0 ? resolved : null;
                var events = pieces[p].EventIndexes;
                segments.Add(new SpokenSegment(pieces[p].Text, () =>
                {
                    MarkSpeaking();
                    if (target is not null && MaySeeTheScreen) _overlay.PointAt(target, captures[target.MonitorIndex]);
                    foreach (var index in events) FireEvent(index);
                }));
            }
        }
        _log.Info($"Pointing: {targetCount} target(s), {marks.Count} mark(s) synced to the voice");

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
        if (spokenText.Trim().Length == 0)
        {
            // A tag-only answer: point and mark straight away instead of waiting for a voice.
            foreach (var segment in segments) segment.OnStartedSpeaking?.Invoke();
        }
        else
        {
            // Said first when the answer went without the screen, so the student knows why. The closed eye
            // is said once each time it is closed, counted from when the voice says it.
            if (missing?.SpokenNote(_eye?.IsClosedLineSaid == true) is { } note)
            {
                segments.Insert(0, new SpokenSegment(note, () =>
                {
                    MarkSpeaking();
                    if (missing == MissingPicture.EyeClosed) _eye?.ClosedLineWasSaid();
                }));
            }
            var chunks = SpeechChunker.MakeChunks(segments);
            await _speech.SpeakAsync(chunks, token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();

        // Marks stay a little while after the voice stops, long enough to look once more.
        ClearMarksSoon();
        if (notesToShow is not null) _notes.ShowNotes(notesToShow);

        return new AskOutcome(spokenText, notesToShow, targetCount, marks.Count, librarySourceCount, decision.ModelId, answer.Usage, memoryChanged, dictionaryChanged)
        {
            WentWithoutPicture = missing,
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
    public async Task<StudyChatOutcome> StudyChatAsync(string typedQuestion, string? subjectScope, CancellationToken token = default)
    {
        var question = Prompts.PreparedTypedQuestion(typedQuestion) ?? throw new ArgumentException("Empty question", nameof(typedQuestion));
        var studyMode = _settings.StudyMode;
        var (sources, _) = await _library.FindSourcesAsync(question, subjectScope, 6, token).ConfigureAwait(false);
        var section = StudyLibrary.PromptSection(sources, studyMode, isSpoken: false);
        var subjectMemory = _library.SubjectMemoryFor(subjectScope, sources);
        var writeRule = studyMode.MayWrite()
            ? ""
            : "\n- study mode is " + studyMode.Title().ToLowerInvariant() + ": explain and give hints; do not write finished notes, assignments or essays for them to hand in.";
        var system = Prompts.StudyChatSystemPrompt + writeRule + MemoryRules.PromptSection(_memory.Load());
        var decision = ModelRouter.ServerChosen;
        var answer = await _typedModel.StreamAsync(new AnswerRequest
        {
            Model = decision.ModelId,
            SystemPrompt = system,
            // No picture is part of this chat. The note is only for a question about the switch itself.
            UserPrompt = question + MissingPictures.NoteFor(question, null, null),
            SubjectMemoryText = subjectMemory,
            DocumentText = section,
            CachesDocumentText = false,
        }, null, token).ConfigureAwait(false);
        var cleaned = StudyLibrary.WithoutUnknownCitations(TimedTags.WithoutLeakedReasoning(answer.Text), sources.Count);
        return new StudyChatOutcome(cleaned, sources, StudyLibrary.CitedSourceNumbers(cleaned, sources.Count), answer.Usage);
    }

    public static string ShortenedForHistory(string answer) =>
        answer.Length <= MaximumHistoryAnswerCharacters ? answer : answer[..MaximumHistoryAnswerCharacters] + " ... (shortened)";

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

    private void ClearMarksNow()
    {
        lock (_gate)
        {
            _marksClear?.Cancel();
            _marksClear = null;
        }
        _overlay.ClearMarks();
    }

    private void ClearMarksSoon()
    {
        CancellationTokenSource source;
        lock (_gate)
        {
            _marksClear?.Cancel();
            _marksClear = source = new CancellationTokenSource();
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await _delay(MarksLingerAfterSpeech, source.Token).ConfigureAwait(false);
                if (!source.IsCancellationRequested) _overlay.ClearMarks();
            }
            catch (OperationCanceledException) { }
        });
    }
}
