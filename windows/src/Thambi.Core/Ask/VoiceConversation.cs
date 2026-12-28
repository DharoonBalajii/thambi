using System.Threading.Channels;
using Thambi.Core.Ai;

namespace Thambi.Core.Ask;

/// <summary>Input is the full response so far, as reported by CloudAnswerModel.</summary>
public sealed class VoiceBuffer
{
    private int _offset;

    public IEnumerable<string> Take(string text, bool final = false)
    {
        for (int i = _offset; i < text.Length; i++)
        {
            var c = text[i];
            bool boundary = c == '\n' || (c is '.' or '?' or '!' && i + 1 < text.Length && char.IsWhiteSpace(text[i + 1]));
            if (!boundary && !(i - _offset >= 120 && char.IsWhiteSpace(c)) && i - _offset < 240) continue;
            if (char.IsHighSurrogate(c)) continue;
            var part = text[_offset..(i + 1)].Trim();
            _offset = i + 1;
            if (part.Length != 0) yield return part;
        }
        if (final && text.Length > _offset)
        {
            var part = text[_offset..].Trim();
            _offset = text.Length;
            if (part.Length > 0) yield return part;
        }
    }
}

/// <summary>Only the latest turn owns playback. No screen, microphone bytes or saved documents enter the request.</summary>
public sealed class VoiceConversation(IAnswerModel model)
{
    private readonly object _gate = new();
    private readonly List<ConversationTurn> _history = [];
    private CancellationTokenSource? _response;
    private long _turn;
    public long Turn => Interlocked.Read(ref _turn);

    public void Interrupt()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _turn);
            _response?.Cancel();
        }
    }

    public Task RespondAsync(string question, Func<string, CancellationToken, Task> speak,
        Action<long, string> display, CancellationToken session) =>
        RespondStreamAsync(question, async (sentences, token) =>
        {
            await foreach (var part in sentences.WithCancellation(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                await speak(part, token).ConfigureAwait(false);
            }
        }, display, session);

    public async Task RespondStreamAsync(string question, Func<IAsyncEnumerable<string>, CancellationToken, Task> play,
        Action<long, string> display, CancellationToken session)
    {
        using var current = CancellationTokenSource.CreateLinkedTokenSource(session);
        var token = current.Token;
        long id;
        ConversationTurn[] history;
        lock (_gate)
        {
            id = Interlocked.Increment(ref _turn);
            _response?.Cancel();
            _response = current;
            history = _history.ToArray();
        }
        var queue = Channel.CreateUnbounded<string>(new() { SingleReader = true, SingleWriter = true });
        var buffer = new VoiceBuffer();
        void Push(string text, bool final)
        {
            if (id != Turn || token.IsCancellationRequested) return;
            display(id, text);
            foreach (var part in buffer.Take(text, final)) queue.Writer.TryWrite(part);
        }
        async Task Play()
        {
            try
            {
                await play(queue.Reader.ReadAllAsync(token), token).ConfigureAwait(false);
            }
            catch { current.Cancel(); throw; }
        }
        var playback = Play();
        try
        {
            token.ThrowIfCancellationRequested();
            var result = await model.StreamAsync(new AnswerRequest
            {
                Model = AnthropicRequest.DefaultModel,
                SystemPrompt = "You are Thambi, an English voice tutor. Use short spoken sentences. Answer directly in plain English without markup, tool calls, tags or lists. Spell out numbers and symbols for speech.",
                UserPrompt = question, History = history, MaximumOutputTokens = 320
            }, text => Push(text, false), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(result.Text)) throw new InvalidDataException("Empty voice answer.");
            Push(result.Text, true);
            queue.Writer.TryComplete();
            await playback.ConfigureAwait(false);
            lock (_gate)
            {
                if (_turn != id || token.IsCancellationRequested) return;
                _history.Add(new ConversationTurn(question, result.Text));
                if (_history.Count > 5) _history.RemoveAt(0);
            }
        }
        finally
        {
            queue.Writer.TryComplete();
            lock (_gate) if (_response == current) _response = null;
            current.Cancel();
            try { await playback.ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }
    }
}
