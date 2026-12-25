using Thambi.Core.Audio;
using Thambi.Core.Memory;

namespace Thambi.Core.Dictation;

/// <summary>
/// Explaining something by voice on a page: one press starts listening, the next one stops, and the
/// words go where the student was writing. Heard by the same recogniser as the ask shortcut. Nothing
/// is asked, and what was said is never logged.
/// </summary>
public sealed class SpokenAnswer
{
    /// <summary>Then it stops by itself and the words are kept: a forgotten microphone must not listen for an hour, or be paid for.</summary>
    public static readonly TimeSpan LongestTurn = TimeSpan.FromMinutes(3);
    /// <summary>Three minutes of speech take an older PC a while to write out.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private const string NoMicrophone = "The microphone couldn't be opened. Check it in Windows Settings, Privacy, Microphone, or type instead.";
    private const string NoListening = "Listening isn't possible right now. Type instead, or try again later.";
    private const string NothingHeard = "Nothing was heard. Check the microphone, then try again.";

    private readonly IMicrophone _microphone;
    private readonly ITranscriber _transcriber;
    private readonly ITextFileStore _dictionary;
    private readonly Action _stopVoice;
    private readonly IThambiLog _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<string?>? _whyNot;
    private readonly object _gate = new();
    private volatile AudioHandoffBuffer _audio = new();
    private Turn? _turn;

    /// <summary>One press to the next.</summary>
    private sealed record Turn(CancellationTokenSource Ending, Task<ITranscriptionSession?> Opening, Action<string> Heard);

    /// <param name="stopVoice">Silences an answer: the microphone would only hear Thambi.</param>
    /// <param name="whyNot">Why it can't listen just now, for the student: a lecture is being recorded. Null when it can.</param>
    public SpokenAnswer(IMicrophone microphone, ITranscriber transcriber, ITextFileStore dictionary, Action stopVoice, IThambiLog? log = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null, Func<string?>? whyNot = null)
    {
        _microphone = microphone;
        _transcriber = transcriber;
        _dictionary = dictionary;
        _stopVoice = stopVoice;
        _log = log ?? NullLog.Instance;
        _delay = delay ?? Task.Delay;
        _whyNot = whyNot;
        _microphone.AudioAvailable += pcm => _audio.Write(pcm);
    }

    /// <summary>Listening began or ended. May come from any thread.</summary>
    public event Action? Changed;

    public bool IsListening { get; private set; }

    /// <summary>The last words are being written out.</summary>
    public bool IsFinishing { get; private set; }

    /// <summary>Why nothing came of it, for the student, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Starts listening. The task ends when listening does.</summary>
    /// <param name="heard">Gets the words, once, from any thread. Not called when there were none.</param>
    public async Task StartAsync(Action<string> heard)
    {
        if (_whyNot?.Invoke() is { } reason)
        {
            Problem = reason;
            Changed?.Invoke();
            return;
        }
        Turn turn;
        CancellationToken token;
        lock (_gate)
        {
            if (_turn is not null || IsFinishing) return;
            Problem = null;
            var ending = new CancellationTokenSource();
            token = ending.Token;
            var audio = new AudioHandoffBuffer();
            _audio = audio;
            // Opening the microphone can take a moment, so not on the page's thread.
            _turn = turn = new Turn(ending, Task.Run(() => OpenAsync(audio, token), CancellationToken.None), heard);
            IsListening = true;
        }
        Changed?.Invoke();
        if (await turn.Opening.ConfigureAwait(false) is not null)
        {
            try { await _delay(LongestTurn, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
        await EndAsync(turn, keepsWords: true).ConfigureAwait(false);
    }

    /// <summary>Null when it could not be opened; then <see cref="Problem"/> says why.</summary>
    private async Task<ITranscriptionSession?> OpenAsync(AudioHandoffBuffer audio, CancellationToken token)
    {
        try
        {
            _stopVoice();
            _microphone.Start();
            // Ended before the microphone was open: that Stop came too early to close it.
            bool isOver;
            lock (_gate) isOver = _turn is null;
            if (isOver)
            {
                _microphone.Stop();
                return null;
            }
        }
        catch (Exception error)
        {
            _log.Warn($"Microphone failed to start: {error.GetType().Name}");
            Problem = NoMicrophone;
            return null;
        }
        try
        {
            var session = await _transcriber.OpenAsync(DictionaryRules.Keyterms(_dictionary.Load()), token).ConfigureAwait(false);
            // What was said while it opened goes first.
            audio.Attach(session.SendAudio);
            return session;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception error)
        {
            _log.Warn($"Speech-to-text failed to open: {error.GetType().Name}");
            Problem = error is IUserFacingError facing ? facing.UserMessage : NoListening;
            return null;
        }
    }

    /// <summary>The student is done: the words are written out and handed over.</summary>
    public Task StopAsync() => EndAsync(Current(), keepsWords: true);

    /// <summary>Drops what was said.</summary>
    public Task CancelAsync() => EndAsync(Current(), keepsWords: false);

    private Turn? Current() { lock (_gate) return _turn; }

    private async Task EndAsync(Turn? turn, bool keepsWords)
    {
        lock (_gate)
        {
            // Ended already, by the student or by the longest turn.
            if (turn is null || _turn != turn) return;
            _turn = null;
            (IsListening, IsFinishing) = (false, true);
        }
        try { _microphone.Stop(); }
        catch (Exception error) { _log.Warn($"Microphone failed to stop: {error.GetType().Name}"); }
        Changed?.Invoke();

        var transcript = "";
        try
        {
            // The recogniser may still be opening.
            if (keepsWords) turn.Ending.CancelAfter(TimeSpan.FromSeconds(8));
            else await turn.Ending.CancelAsync().ConfigureAwait(false);
            if (await turn.Opening.ConfigureAwait(false) is { } session)
            {
                try
                {
                    using var deadline = new CancellationTokenSource(LongestWait);
                    if (keepsWords) transcript = await session.FinishAsync(deadline.Token).ConfigureAwait(false);
                }
                finally { await session.DisposeAsync().ConfigureAwait(false); }
            }
            transcript = DictionaryRules.Applying(_dictionary.Load(), transcript).Trim();
            if (transcript.Length > 0) turn.Heard(transcript);
            else if (keepsWords) Problem ??= NothingHeard;
        }
        catch (Exception error)
        {
            _log.Warn($"Speech-to-text failed: {error.GetType().Name}");
            Problem = NoListening;
        }
        finally
        {
            // Ends the wait for the longest turn.
            await turn.Ending.CancelAsync().ConfigureAwait(false);
            turn.Ending.Dispose();
            lock (_gate) IsFinishing = false;
            Changed?.Invoke();
        }
    }
}
