using Thambi.Core.Ai;
using Thambi.Core.Input;
using Thambi.Core.Memory;
using Thambi.Core.Routing;

namespace Thambi.Core.Dictation;

/// <summary>Types into the app in front.</summary>
public interface ITextTyper
{
    bool IsPasswordFocused { get; }
    /// <summary>Types the words, looking again before every few characters (<see cref="GuardedTyping"/>).</summary>
    Task<TypingOutcome> TypeAsync(string text, CancellationToken cancellationToken);
}

/// <summary>
/// Type anywhere by voice (CompanionManager+Dictation.swift): hold the keys, speak, let go, and the
/// words are typed into the app in front. The clipboard is left alone, and the words are never logged.
/// </summary>
public sealed class DictationSession
{
    /// <summary>How long the keys are held before listening starts, so a shortcut that passes through them records nothing.</summary>
    public static readonly TimeSpan HoldDelay = TimeSpan.FromMilliseconds(250);

    private readonly ITranscriber _transcriber;
    private readonly ITextTyper _typer;
    private readonly ITextFileStore _dictionary;
    private readonly Func<DictationCleanupMode> _cleanup;
    private readonly IAnswerModel _model;
    private readonly IOverlayPresenter _overlay;
    private readonly Action _stopAnswer;
    private readonly IThambiLog _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly object _gate = new();
    private CancellationTokenSource? _utterance;
    private Task<ITranscriptionSession?>? _opening;
    private bool _hasBegun;

    public DictationSession(ITranscriber transcriber, ITextTyper typer, ITextFileStore dictionary, Func<DictationCleanupMode> cleanup, IAnswerModel model,
        IOverlayPresenter overlay, Action stopAnswer, IThambiLog? log = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _transcriber = transcriber;
        _typer = typer;
        _dictionary = dictionary;
        _cleanup = cleanup;
        _model = model;
        _overlay = overlay;
        _stopAnswer = stopAnswer;
        _log = log ?? NullLog.Instance;
        _delay = delay ?? Task.Delay;
    }

    /// <summary>A short line about what happened ("Typed 12 words").</summary>
    public event Action<string>? Status;

    /// <summary>The keys are held.</summary>
    public bool IsListening { get { lock (_gate) return _utterance is not null; } }

    public Task Handle(ShortcutSignal signal) => signal switch
    {
        ShortcutSignal.Pressed => BeginAsync(),
        ShortcutSignal.Released => FinishAsync(),
        ShortcutSignal.Cancelled => CancelAsync(),
        _ => Task.CompletedTask,
    };

    private Task BeginAsync()
    {
        lock (_gate)
        {
            if (_utterance is not null) return Task.CompletedTask;
            _utterance = new CancellationTokenSource();
            _hasBegun = false;
            return _opening = OpenAsync(_utterance.Token);
        }
    }

    private async Task<ITranscriptionSession?> OpenAsync(CancellationToken token)
    {
        try
        {
            await _delay(HoldDelay, token).ConfigureAwait(false);
            lock (_gate)
            {
                token.ThrowIfCancellationRequested();
                _hasBegun = true;
            }
            // The microphone would only hear Thambi's own voice: stop any answer first.
            _stopAnswer();
            _overlay.SetStatus(BuddyStatus.Listening);
            return await _transcriber.OpenAsync(DictionaryRules.Keyterms(_dictionary.Load()), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception error)
        {
            _log.Warn($"Dictation could not listen: {error.GetType().Name}");
            Status?.Invoke(error is IUserFacingError facing ? facing.UserMessage : "Windows speech recognition isn't available. Turn it on in Windows Settings, Privacy, Speech.");
            return null;
        }
    }

    private (CancellationTokenSource?, Task<ITranscriptionSession?>?) Take()
    {
        lock (_gate)
        {
            var taken = (_utterance, _opening);
            _utterance = null;
            _opening = null;
            return taken;
        }
    }

    private async Task FinishAsync()
    {
        var (utterance, opening) = Take();
        if (utterance is null || opening is null) return;
        // Let go before listening began: a shortcut passing through, nothing was said.
        bool hasBegun;
        lock (_gate) if (!(hasBegun = _hasBegun)) utterance.Cancel();
        // The recogniser may still be opening.
        if (hasBegun) utterance.CancelAfter(TimeSpan.FromSeconds(2));
        var session = await opening.ConfigureAwait(false);
        if (session is null)
        {
            Rest();
            utterance.Dispose();
            return;
        }
        var transcript = "";
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            transcript = await session.FinishAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (Exception error) { _log.Warn($"Dictation was not heard: {error.GetType().Name}"); }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(false);
            utterance.Dispose();
        }
        try { await TypeAsync(transcript).ConfigureAwait(false); }
        catch (Exception error)
        {
            _log.Warn($"Dictation could not type: {error.GetType().Name}");
            Status?.Invoke("Couldn't type there");
        }
        finally { Rest(); }
    }

    private async Task CancelAsync()
    {
        var (utterance, opening) = Take();
        if (utterance is null) return;
        await utterance.CancelAsync().ConfigureAwait(false);
        if (opening is not null && await opening.ConfigureAwait(false) is { } session) await session.DisposeAsync().ConfigureAwait(false);
        utterance.Dispose();
        Rest();
    }

    private void Rest()
    {
        _overlay.SetStatus(BuddyStatus.Idle);
        _overlay.ReturnToCursor();
    }

    private async Task TypeAsync(string transcript)
    {
        if (DictationText.Prepared(transcript, _dictionary.Load()) is not { } prepared) return;
        var text = await TidiedAsync(prepared).ConfigureAwait(false);
        var outcome = _typer.IsPasswordFocused ? TypingOutcome.PasswordField : await _typer.TypeAsync(text, CancellationToken.None).ConfigureAwait(false);
        var count = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        _log.Info($"Dictation: {(outcome == TypingOutcome.Typed ? "typed" : "did not finish typing")} {count} word(s)");
        Status?.Invoke(outcome switch
        {
            TypingOutcome.Typed => $"Typed {count} word{(count == 1 ? "" : "s")}",
            TypingOutcome.PasswordField => "Stopped typing: that is a password field",
            TypingOutcome.MovedAway => "Stopped typing: you moved to another app",
            _ => "Couldn't type there",
        });
    }

    /// <summary>Never holds the words back for long: when the AI is slow, unreachable or changes what was said, they are typed as they are.</summary>
    private async Task<string> TidiedAsync(string text)
    {
        var mode = _cleanup();
        if (mode == DictationCleanupMode.Off) return text;
        var ending = text.EndsWith('\n') ? "\n" : " ";
        var simple = DictationCleanup.Simple(text);
        if (simple.Length == 0) return text;
        if (mode != DictationCleanupMode.Ai || !DictationCleanup.WantsAI(simple)) return simple + ending;
        _overlay.SetStatus(BuddyStatus.Thinking);
        try
        {
            using var deadline = new CancellationTokenSource(DictationCleanup.LongestWait);
            var reply = await _model.StreamAsync(new AnswerRequest
            {
                Model = ModelRouter.HaikuModelId,
                SystemPrompt = DictationCleanup.SystemPrompt,
                UserPrompt = DictationCleanup.Prompt(simple),
                MaximumOutputTokens = Math.Min(1200, 60 + simple.Length / 2),
            }, null, deadline.Token).ConfigureAwait(false);
            return (DictationCleanup.Accepted(reply.Text, simple) ?? simple) + ending;
        }
        catch (Exception error)
        {
            _log.Info($"Dictation tidying skipped: {error.GetType().Name}");
            return simple + ending;
        }
    }
}
