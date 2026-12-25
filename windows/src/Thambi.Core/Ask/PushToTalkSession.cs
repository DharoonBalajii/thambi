using Thambi.Core.Audio;
using Thambi.Core.Input;
using Thambi.Core.Memory;
using Thambi.Core.Usage;

namespace Thambi.Core.Ask;

/// <summary>
/// Hold the keys, speak, let go. The port of CompanionManager.handleShortcutTransition and
/// BuddyDictationManager's push-to-talk path:
///  • Pressed: stop any answer, open the microphone at once (audio is buffered), warm the voice,
///    and open the speech-to-text session in parallel;
///  • Released: close the microphone, look at the screen while the last words are still on their way,
///    wait for the final text, fix it with the dictionary, ask;
///  • Cancelled: another key was pressed while held; everything is dropped, nothing is sent;
///  • Escape and Ctrl + Alt + X: the answer stops, or the marks go.
/// Signals come from the keyboard hook thread; the work runs on the thread pool.
/// </summary>
public sealed class PushToTalkSession
{
    private readonly IMicrophone _microphone;
    private readonly ITranscriber _transcriber;
    private readonly AskPipeline _pipeline;
    private readonly ISpeechOutput _speech;
    private readonly IOverlayPresenter _overlay;
    private readonly ITextFileStore _dictionary;
    private readonly IThambiLog _log;
    private readonly IQuestionTimes? _times;
    private readonly Func<string, Task<bool>>? _answerHere;
    private readonly Func<string, bool>? _isAnsweredHere;
    /// <summary>
    /// A fresh buffer per question. With one shared buffer, a quick second press was spoiled by the
    /// first question's finish resetting it (and by the first socket still attached to it).
    /// </summary>
    private volatile AudioHandoffBuffer _audio = new();
    private readonly object _gate = new();

    private CancellationTokenSource? _utterance;
    private Task<ITranscriptionSession?>? _opening;

    /// <param name="answerHere">Does or answers on this PC what needs no AI (<see cref="LocalReply"/>). False when it goes to the AI.</param>
    /// <param name="isAnsweredHere">Whether it would, without doing it: the words may not all be there yet.</param>
    public PushToTalkSession(IMicrophone microphone, ITranscriber transcriber, AskPipeline pipeline, ISpeechOutput speech,
        IOverlayPresenter overlay, ITextFileStore dictionary, IThambiLog? log = null, IQuestionTimes? times = null,
        Func<string, Task<bool>>? answerHere = null, Func<string, bool>? isAnsweredHere = null)
    {
        _isAnsweredHere = isAnsweredHere;
        _times = times;
        _answerHere = answerHere;
        _microphone = microphone;
        _transcriber = transcriber;
        _pipeline = pipeline;
        _speech = speech;
        _overlay = overlay;
        _dictionary = dictionary;
        _log = log ?? NullLog.Instance;
        _microphone.AudioAvailable += pcm => _audio.Write(pcm);
        _microphone.LevelChanged += level => _overlay.SetListeningLevel(level);
    }

    /// <summary>Raised with the final transcript just before it is asked (the study window shows it).</summary>
    public event Action<string>? TranscriptReady;

    /// <summary>Raised when nothing can listen and there is a sentence for the student about it.</summary>
    public event Action<string>? CannotListen;

    /// <summary>Raised when Ctrl + Alt + T asks for the typed-question box.</summary>
    public event Action? TypeQuestionRequested;

    public bool IsListening { get { lock (_gate) return _utterance is not null; } }

    /// <summary>Feeds one signal from <see cref="KeyboardStateMachine"/>. Returns the task doing the work (tests await it).</summary>
    public Task Handle(ShortcutSignal signal) => signal switch
    {
        ShortcutSignal.Pressed => BeginAsync(),
        ShortcutSignal.Released => FinishAsync(),
        ShortcutSignal.Cancelled => CancelAsync(),
        ShortcutSignal.Escape => StopOrClearAsync(),
        ShortcutSignal.ClearMarks => ClearMarksAsync(),
        ShortcutSignal.TypeQuestion => RaiseTypeQuestion(),
        _ => Task.CompletedTask,
    };

    private Task RaiseTypeQuestion()
    {
        TypeQuestionRequested?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Escape stops the answer while there is one, and otherwise takes the marks off the screen: a
    /// second Escape clears what the first one left. The key still reaches the app in front.</summary>
    private Task StopOrClearAsync()
    {
        if (!_pipeline.IsAnswerInProgress) return ClearMarksAsync();
        _pipeline.Stop();
        return Task.CompletedTask;
    }

    private Task ClearMarksAsync()
    {
        if (_overlay.IsShowingMarks) _overlay.ClearMarks();
        return Task.CompletedTask;
    }

    private Task BeginAsync()
    {
        CancellationTokenSource utterance;
        lock (_gate)
        {
            if (_utterance is not null) return Task.CompletedTask;
            _utterance = utterance = new CancellationTokenSource();
        }
        // Talking to Thambi again always stops whatever it was saying. What it marked stays a while.
        _pipeline.Interrupt();
        var audio = new AudioHandoffBuffer();
        _audio = audio;
        _overlay.SetStatus(BuddyStatus.Listening);
        _speech.WarmUp();
        try { _microphone.Start(); }
        catch (Exception error)
        {
            _log.Warn($"Microphone failed to start: {error.GetType().Name}");
        }

        var keyterms = DictionaryRules.Keyterms(_dictionary.Load());
        var opening = OpenTranscriptionAsync(keyterms, audio, utterance.Token);
        lock (_gate) _opening = opening;
        return opening;
    }

    private async Task<ITranscriptionSession?> OpenTranscriptionAsync(IReadOnlyList<string> keyterms, AudioHandoffBuffer audio, CancellationToken token)
    {
        try
        {
            var session = await _transcriber.OpenAsync(keyterms, token).ConfigureAwait(false);
            audio.Attach(session.SendAudio);
            return session;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception error)
        {
            _log.Warn($"Speech-to-text failed to open: {error.GetType().Name}");
            if (error is IUserFacingError facing) CannotListen?.Invoke(facing.UserMessage);
            return null;
        }
    }

    private async Task FinishAsync()
    {
        CancellationTokenSource? utterance;
        Task<ITranscriptionSession?>? opening;
        lock (_gate)
        {
            utterance = _utterance;
            opening = _opening;
            _utterance = null;
            _opening = null;
        }
        if (utterance is null || opening is null) return;
        _times?.Began(TimedKind.Spoken);
        _microphone.Stop();
        _overlay.SetStatus(BuddyStatus.Thinking);
        // Before anything is waited for: a next press drops these pictures, so they must not come after it.
        if (opening.IsCompletedSuccessfully && opening.Result is { HeardSoFar: { Length: > 0 } heard } && _isAnsweredHere?.Invoke(heard) != true) _pipeline.LookAhead(heard);

        string transcript = "";
        var session = await opening.ConfigureAwait(false);
        if (session is not null)
        {
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(utterance.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(8));
                transcript = await session.FinishAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { _log.Warn("Speech-to-text timed out"); }
            catch (Exception error) { _log.Warn($"Speech-to-text failed: {error.GetType().Name}"); }
            finally { await session.DisposeAsync().ConfigureAwait(false); }
        }
        utterance.Dispose();

        // The learned dictionary fixes names and course terms the recogniser got wrong.
        var fixedTranscript = DictionaryRules.Applying(_dictionary.Load(), transcript).Trim();
        // Pressed again while this one was still being heard: the newer question wins: this one
        // must not speak over it, nor set the buddy back to idle while the new one listens.
        bool superseded;
        lock (_gate) superseded = _utterance is not null;
        if (superseded)
        {
            _log.Info("Transcript dropped: a newer question started");
            return;
        }
        if (fixedTranscript.Length == 0)
        {
            _pipeline.DropEarlyLook();
            _overlay.SetStatus(BuddyStatus.Idle);
            _overlay.ReturnToCursor();
            return;
        }
        _log.Info($"Transcript ready ({fixedTranscript.Length} chars)");
        _times?.Reached(TimedStep.Transcript);
        TranscriptReady?.Invoke(fixedTranscript);
        if (_answerHere is not null && await _answerHere(fixedTranscript).ConfigureAwait(false)) return;
        await _pipeline.AskAsync(fixedTranscript).ConfigureAwait(false);
    }

    private async Task CancelAsync()
    {
        CancellationTokenSource? utterance;
        Task<ITranscriptionSession?>? opening;
        lock (_gate)
        {
            utterance = _utterance;
            opening = _opening;
            _utterance = null;
            _opening = null;
        }
        if (utterance is null) return;
        _microphone.Stop();
        utterance.Cancel();
        if (opening is not null && await opening.ConfigureAwait(false) is { } session) await session.DisposeAsync().ConfigureAwait(false);
        utterance.Dispose();
        _overlay.SetStatus(BuddyStatus.Idle);
        _overlay.ReturnToCursor();
        _log.Info("Push-to-talk cancelled: another key was pressed while held");
    }
}
