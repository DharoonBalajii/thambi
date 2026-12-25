namespace Thambi.Core.Speech;

/// <summary>
/// Plays the chunks of an answer one after the other. The sound of the next one is made while the voice
/// says the one before, so there is no gap, and the answer may still be arriving meanwhile: when the
/// next chunk is late, the voice is quiet until it is there. How a sound is made and played is the
/// voice's business.
/// </summary>
public static class SpeechPlayback
{
    /// <param name="make">Makes the sound of a chunk.</param>
    /// <param name="play">Plays it, and returns when it has been heard.</param>
    /// <param name="began">Called just before a chunk is played, after its own action.</param>
    public static async Task RunAsync<TSound>(IAsyncEnumerable<SpeechChunk> chunks, Func<string, CancellationToken, Task<TSound>> make,
        Func<TSound, CancellationToken, Task> play, Action<SpeechChunk> began, CancellationToken cancellationToken) where TSound : class, IDisposable
    {
        // Ends with this method, also when it fails: nobody will hear the chunk after that one.
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = stop.Token;
        var coming = chunks.GetAsyncEnumerator(token);
        var next = NextAsync(coming, make, token);
        try
        {
            while (await next.ConfigureAwait(false) is { } now)
            {
                using var sound = now.Sound;
                next = NextAsync(coming, make, token);
                token.ThrowIfCancellationRequested();
                now.Chunk.OnStartedSpeaking?.Invoke();
                began(now.Chunk);
                await play(sound, token).ConfigureAwait(false);
                if (now.Chunk.GapAfterSeconds > 0) await Task.Delay(TimeSpan.FromSeconds(now.Chunk.GapAfterSeconds), token).ConfigureAwait(false);
            }
        }
        finally
        {
            stop.Cancel();
            _ = DropAsync(next, coming, stop);
        }
    }

    private sealed record Ready<TSound>(SpeechChunk Chunk, TSound Sound);

    /// <summary>The next chunk with its sound. Null after the last one.</summary>
    private static async Task<Ready<TSound>?> NextAsync<TSound>(IAsyncEnumerator<SpeechChunk> coming, Func<string, CancellationToken, Task<TSound>> make, CancellationToken token)
        where TSound : class, IDisposable
    {
        if (!await coming.MoveNextAsync().ConfigureAwait(false)) return null;
        var chunk = coming.Current;
        return new Ready<TSound>(chunk, await make(chunk.Text, token).ConfigureAwait(false));
    }

    /// <summary>A sound nobody will hear. Whoever stopped the voice does not wait for it.</summary>
    private static async Task DropAsync<TSound>(Task<Ready<TSound>?> unheard, IAsyncEnumerator<SpeechChunk> coming, CancellationTokenSource stop) where TSound : class, IDisposable
    {
        try { (await unheard.ConfigureAwait(false))?.Sound.Dispose(); }
        catch (Exception) { /* cancelled before there was any sound, or what already went wrong for the listener */ }
        try { await coming.DisposeAsync().ConfigureAwait(false); }
        catch (Exception) { /* nothing left to give back */ }
        stop.Dispose();
    }

    /// <summary>An answer that is there already.</summary>
    public static async IAsyncEnumerable<SpeechChunk> Whole(IReadOnlyList<SpeechChunk> chunks)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        foreach (var chunk in chunks) yield return chunk;
    }
}
