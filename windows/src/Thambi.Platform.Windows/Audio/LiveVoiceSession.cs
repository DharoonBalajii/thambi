using System.Buffers.Binary;
using System.Diagnostics;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Thambi.Core;
using Thambi.Core.Ask;
using Thambi.Core.Speech;
using Thambi.Platform.Windows.Speech;
using Thambi.Services.Speech;
using Thambi.Services.Transcription;

namespace Thambi.Platform.Windows.Audio;

public enum VoiceField { Status, Question, Answer }

/// <summary>One visible, user-started conversation. The microphone never waits on inference.</summary>
public sealed class LiveVoiceSession(string root, IAnswerModel model, MoonshineTranscriber finalizer,
    string voiceId, double speed)
{
    private readonly VoiceConversation _conversation = new(model);
    private long _mutedUntil;

    public void Interrupt() => _conversation.Interrupt();

    public async Task RunAsync(bool neural, bool headset, bool localCheck, Action<VoiceField, string> update,
        CancellationToken token)
    {
        void Status(string text) => update(VoiceField.Status, text);
        Status("Checking speech models…");
        await LiveModels.EnsureAsync(root, neural, Status, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        Status("Warming up speech…");
        using var ears = new LiveSpeech(root, finalizer);
        using var kokoro = neural ? new KokoroVoice(root) : null;
        var useKokoro = false;
        if (kokoro != null)
        {
            var clock = Stopwatch.StartNew();
            var sample = kokoro.Generate("Ready to begin.", token);
            useKokoro = clock.Elapsed.TotalSeconds < sample.Samples.Length * .9 / sample.Rate;
        }
        using var mic = new WasapiMicrophone();
        var input = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
            { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        mic.AudioAvailable += pcm =>
        {
            if (!headset && Environment.TickCount64 < Volatile.Read(ref _mutedUntil)) return;
            input.Writer.TryWrite(pcm);
        };
        mic.Disconnected += () => input.Writer.TryComplete(new IOException("Microphone disconnected."));
        var pending = new List<Task>();
        var ready = localCheck ? "Listening · local mic test" :
            useKokoro ? "Listening · Kokoro" : "Listening · Windows voice";
        static async IAsyncEnumerable<SpeechChunk> Chunks(IAsyncEnumerable<string> parts)
        {
            await foreach (var text in parts.ConfigureAwait(false))
                yield return new SpeechChunk(text, text, 0, null);
        }
        async Task Speak(IAsyncEnumerable<string> parts, CancellationToken ct)
        {
            bool speaking = false;
            void Started(string _)
            {
                if (speaking || ct.IsCancellationRequested) return;
                speaking = true;
                Status("Speaking");
                Volatile.Write(ref _mutedUntil, long.MaxValue);
            }
            try
            {
                if (!useKokoro)
                {
                    await ContinuousVoice.PlayAsync(Chunks(parts), voiceId == ContinuousVoice.Pocket ? ContinuousVoice.Calm : voiceId,
                        speed, Started, ct).ConfigureAwait(false);
                    return;
                }
                await foreach (var text in parts.WithCancellation(ct).ConfigureAwait(false))
                {
                    var audio = kokoro!.Generate(text, ct);
                    Started(text);
                    await PlayAsync(audio.Samples, audio.Rate, ct).ConfigureAwait(false);
                }
            }
            finally { if (speaking) Volatile.Write(ref _mutedUntil, Environment.TickCount64 + 180); }
        }
        async Task Answer(string question)
        {
            try
            {
                if (localCheck)
                {
                    update(VoiceField.Answer, "Local check · " + question);
                    Status(ready);
                    return;
                }
                Status("Thinking");
                await _conversation.RespondStreamAsync(question, Speak, (id, text) =>
                {
                    if (id == _conversation.Turn) update(VoiceField.Answer, text);
                }, token).ConfigureAwait(false);
                Status(ready);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Status(ex is IUserFacingError error ? error.UserMessage : "Answer unavailable. Check your connection or try Lite."); }
        }
        ears.Started += () => { Interrupt(); Status("Hearing you…"); };
        ears.Partial += text => { if (text.Length > 0) update(VoiceField.Question, text); };
        ears.Final += (question, _) =>
        {
            if (question.Length == 0) { Status(ready); return; }
            update(VoiceField.Question, question);
            pending.RemoveAll(t => t.IsCompleted);
            pending.Add(Answer(question));
        };
        var frame = new float[LiveSpeech.Frame];
        int used = 0;
        token.ThrowIfCancellationRequested();
        try
        {
            mic.Start();
            Status(ready);
            await foreach (var pcm in input.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i + 1 < pcm.Length; i += 2)
                {
                    frame[used++] = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2)) / 32768f;
                    if (used < frame.Length) continue;
                    ears.Accept(frame);
                    frame = new float[LiveSpeech.Frame];
                    used = 0;
                }
            }
        }
        finally
        {
            mic.Stop();
            Interrupt();
            await Task.WhenAll(pending).ConfigureAwait(false);
        }
    }

    private static async Task PlayAsync(float[] samples, int rate, CancellationToken token)
    {
        using var stream = new RawSourceWaveStream(new MemoryStream(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()).ToArray()),
            WaveFormat.CreateIeeeFloatWaveFormat(rate, 1));
        using var player = new WasapiOut(AudioClientShareMode.Shared, true, 40);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is { } problem) done.TrySetException(problem);
            else done.TrySetResult();
        };
        player.Init(stream);
        token.ThrowIfCancellationRequested();
        player.Play();
        try { await done.Task.WaitAsync(token).ConfigureAwait(false); }
        finally { player.Stop(); }
    }
}
