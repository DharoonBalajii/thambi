using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Thambi.Core.Speech;
using Windows.Media.SpeechSynthesis;

namespace Thambi.Platform.Windows.Speech;

/// <summary>One audio device per response. Generate the next sentences while the current sentence plays.</summary>
public static class ContinuousVoice
{
    public const string Calm = "calm";
    public const string Pocket = "pocket";
    public const string Default = "default";
    public static VoiceInformation[] English => SpeechSynthesizer.AllVoices
        .Where(v => v.Language.StartsWith("en-", StringComparison.OrdinalIgnoreCase)).ToArray();

    public static SpeechSynthesizer Create(string id, double speed)
    {
        var synth = new SpeechSynthesizer();
        var voices = English;
        var chosen = id == Calm ? voices.Where(v => v.Gender == VoiceGender.Female)
            .OrderByDescending(v => v.DisplayName.Contains("Hazel", StringComparison.OrdinalIgnoreCase)).FirstOrDefault()
            : voices.FirstOrDefault(v => v.Id == id);
        if (chosen != null) synth.Voice = chosen;
        synth.Options.SpeakingRate = Math.Clamp(speed, .5, 1.5);
        if (id == Calm)
        {
            synth.Options.AudioPitch = .97;
            synth.Options.SpeakingRate = Math.Max(.5, synth.Options.SpeakingRate * .96);
        }
        return synth;
    }

    public static async Task<(ReadOnlyMemory<byte> Pcm, int Rate)> RenderAsync(SpeechSynthesizer synth,
        string text, bool phrase, CancellationToken token)
    {
        using var wav = await synth.SynthesizeTextToStreamAsync(text).AsTask(token).ConfigureAwait(false);
        using var input = wav.AsStreamForRead();
        using var reader = new WaveFileReader(input);
        var format = reader.WaveFormat;
        if (format.BitsPerSample != 16 || format.Channels != 1 || format.Encoding != WaveFormatEncoding.Pcm)
            throw new InvalidDataException("Expected mono Windows speech.");
        var bytes = new byte[checked((int)reader.Length)];
        reader.ReadExactly(bytes);
        return (SpeechPadding.Trim(bytes, format.SampleRate, phrase), format.SampleRate);
    }

    public static async Task PlayAsync(IAsyncEnumerable<SpeechChunk> chunks, string id, double speed,
        Action<string> started, CancellationToken token)
    {
        using var synth = Create(id, speed);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = Channel.CreateBounded<(ReadOnlyMemory<byte> Data, SpeechChunk Chunk)>(2);
        using var output = new WasapiOut(AudioClientShareMode.Shared, true, 40);
        output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception != null) done.TrySetException(e.Exception);
            else done.TrySetResult();
            queue.Writer.TryComplete(e.Exception);
        };
        var playing = false;
        try
        {
            await foreach (var chunk in chunks.WithCancellation(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var (data, rate) = await RenderAsync(synth, chunk.Text,
                    chunk.GapAfterSeconds == SpeechChunker.GapAfterPhraseSeconds, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (data.IsEmpty) { chunk.OnStartedSpeaking?.Invoke(); continue; }
                await queue.Writer.WriteAsync((data, chunk), token).ConfigureAwait(false);
                if (playing) continue;
                output.Init(new PcmQueue(rate, queue.Reader, started, token));
                token.ThrowIfCancellationRequested();
                output.Play();
                playing = true;
            }
            queue.Writer.TryComplete();
            if (playing) await done.Task.WaitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            queue.Writer.TryComplete();
            if (playing) output.Stop();
        }
    }

    private sealed class PcmQueue(int rate, ChannelReader<(ReadOnlyMemory<byte> Data, SpeechChunk Chunk)> reader,
        Action<string> started, CancellationToken token) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(rate, 16, 1);
        private ReadOnlyMemory<byte> _current;

        public int Read(byte[] buffer, int offset, int count)
        {
            var written = 0;
            while (written < count && !token.IsCancellationRequested)
            {
                if (_current.IsEmpty)
                {
                    if (!reader.TryRead(out var next))
                    {
                        if (reader.Completion.IsCompleted) break;
                        // Waiting on the network. Never block the audio thread.
                        Array.Clear(buffer, offset + written, count - written);
                        return count;
                    }
                    _current = next.Data;
                    next.Chunk.OnStartedSpeaking?.Invoke();
                    started(next.Chunk.DisplayText);
                }
                var take = Math.Min(count - written, _current.Length);
                _current.Span[..take].CopyTo(buffer.AsSpan(offset + written));
                _current = _current[take..];
                written += take;
            }
            return written;
        }
    }
}
