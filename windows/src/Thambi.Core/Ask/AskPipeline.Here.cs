using Thambi.Core.Speech;

namespace Thambi.Core.Ask;

/// <summary>What was answered on this PC (<see cref="LocalReply"/>) and only has to be said. It is said like
/// any answer, so Escape, Stop, talking over it and a new question end it the same way.</summary>
public sealed partial class AskPipeline
{
    /// <summary>Says something and returns when it was said, or stopped. It never throws.</summary>
    /// <param name="speak">Speaks the pieces: <see cref="ISpeechOutput.SpeakAsync"/>, or the slower one of
    /// <see cref="RememberingSpeech"/>.</param>
    public async Task SayHereAsync(string words, Func<IReadOnlyList<SpeechChunk>, CancellationToken, Task> speak)
    {
        Stop();
        var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        lock (_gate)
        {
            _current?.Cancel();
            _current = cancellation;
        }
        IsAnswerInProgress = true;
        _overlay.SetStatus(BuddyStatus.Speaking);
        try { await speak(SpeechChunker.MakeChunks([new SpokenSegment(words)]), token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { /* something else was asked, or Escape */ }
        catch (Exception error) { _log.Warn($"The voice failed: {error.GetType().Name}"); }
        finally
        {
            lock (_gate)
            {
                if (_current == cancellation)
                {
                    _current = null;
                    IsAnswerInProgress = false;
                    _overlay.SetStatus(BuddyStatus.Idle);
                    _overlay.ReturnToCursor();
                }
            }
            cancellation.Dispose();
        }
    }

    /// <summary>A sum goes into what the AI is told of the conversation: the next question may be about it.</summary>
    public void RememberHere(string question, string answer) => Remember(question, answer);
}
