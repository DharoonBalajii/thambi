using SherpaOnnx;
using Thambi.Core;

namespace Thambi.Services.Speech;

/// <summary>
/// Thambi's voice, made on this computer by Kyutai's Pocket TTS (through sherpa-onnx). It speaks
/// like the short reference recording it is given: a CC0 voice from Kyutai's voice-donation
/// project, shipped with Thambi. Runs on the CPU; nothing is sent anywhere.
/// </summary>
public sealed class PocketVoice : IDisposable
{
    private readonly string _modelFolder;
    private readonly string _referenceWav;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private OfflineTts? _tts;
    private (float[] Samples, int SampleRate)? _reference;
    private bool _disposed;

    public PocketVoice(string modelFolder, string referenceWav, IThambiLog? log = null)
    {
        _modelFolder = modelFolder;
        _referenceWav = referenceWav;
        _log = log ?? NullLog.Instance;
    }

    /// <summary>Loads the model now (about a second) so the first answer does not wait.</summary>
    public void WarmUp()
    {
        lock (_gate) Load();
    }

    /// <summary>One sentence as a 16-bit mono WAV file. <paramref name="speed"/> 1 is normal.</summary>
    public byte[] SpeakWav(string text, double speed)
    {
        lock (_gate)
        {
            var tts = Load();
            var reference = _reference!.Value;
            var config = new OfflineTtsGenerationConfig
            {
                Speed = (float)Math.Clamp(speed, 0.5, 2.0),
                ReferenceAudio = reference.Samples,
                ReferenceSampleRate = reference.SampleRate,
            };
            config.Extra["max_reference_audio_len"] = 12;
            var audio = tts.GenerateWithConfig(text, config, (_, _, _, _) => 1);
            try { return Wav.FromFloats(Wav.Leveled(audio.Samples, targetRms: 0.1f, peakLimit: 0.9f), audio.SampleRate); }
            finally { audio.Dispose(); }   // it has Dispose but is not IDisposable
        }
    }

    private OfflineTts Load()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_tts is not null) return _tts;
        var config = new OfflineTtsConfig();
        string File(string name) => Path.Combine(_modelFolder, name);
        config.Model.Pocket.LmFlow = File("lm_flow.int8.onnx");
        config.Model.Pocket.LmMain = File("lm_main.int8.onnx");
        config.Model.Pocket.Encoder = File("encoder.onnx");
        config.Model.Pocket.Decoder = File("decoder.int8.onnx");
        config.Model.Pocket.TextConditioner = File("text_conditioner.onnx");
        config.Model.Pocket.VocabJson = File("vocab.json");
        config.Model.Pocket.TokenScoresJson = File("token_scores.json");
        config.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        config.Model.Provider = "cpu";
        var (samples, sampleRate) = Wav.ReadMono(System.IO.File.ReadAllBytes(_referenceWav));
        // Pocket TTS copies the loudness of the recording it imitates, and a quiet recording gives a
        // voice too faint to hear or understand, so the recording is brought to a normal level first.
        _reference = (Wav.Leveled(samples, targetRms: 0.1f, peakLimit: 0.95f), sampleRate);
        _tts = new OfflineTts(config);
        _log.Info("Thambi's voice is loaded.");
        return _tts;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _tts?.Dispose();
            _tts = null;
        }
    }
}

/// <summary>Plain PCM WAV reading and writing, enough for Thambi's own files.</summary>
public static class Wav
{
    public static byte[] FromFloats(float[] samples, int sampleRate)
    {
        var data = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var value = (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue);
            data[i * 2] = (byte)value;
            data[i * 2 + 1] = (byte)(value >> 8);
        }
        using var stream = new MemoryStream(44 + data.Length);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + data.Length);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);          // PCM
        writer.Write((short)1);          // mono
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);    // bytes a second
        writer.Write((short)2);          // bytes a frame
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(data.Length);
        writer.Write(data);
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// The same sound, louder or softer so its average level is <paramref name="targetRms"/>, but never
    /// so loud that its highest point passes <paramref name="peakLimit"/>. Silence stays silence.
    /// </summary>
    public static float[] Leveled(float[] samples, float targetRms, float peakLimit)
    {
        if (samples.Length == 0) return samples;
        double sum = 0;
        float peak = 0;
        foreach (var sample in samples)
        {
            sum += sample * (double)sample;
            peak = Math.Max(peak, Math.Abs(sample));
        }
        var rms = Math.Sqrt(sum / samples.Length);
        if (rms < 1e-5 || peak < 1e-5) return samples;
        var gain = (float)Math.Min(targetRms / rms, peakLimit / peak);
        var leveled = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++) leveled[i] = samples[i] * gain;
        return leveled;
    }

    /// <summary>A 16-bit PCM WAV as floats; stereo is mixed down. Throws on anything else.</summary>
    public static (float[] Samples, int SampleRate) ReadMono(byte[] wav)
    {
        if (wav.Length < 44 || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wav.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a WAV file.");
        int channels = 0, sampleRate = 0, bits = 0;
        var position = 12;
        while (position + 8 <= wav.Length)
        {
            var id = wav.AsSpan(position, 4);
            var size = BitConverter.ToInt32(wav, position + 4);
            var body = position + 8;
            if (size < 0 || body + size > wav.Length) throw new InvalidDataException("A WAV chunk runs past the end.");
            if (id.SequenceEqual("fmt "u8))
            {
                if (BitConverter.ToInt16(wav, body) != 1) throw new InvalidDataException("Only plain PCM WAV is read.");
                channels = BitConverter.ToInt16(wav, body + 2);
                sampleRate = BitConverter.ToInt32(wav, body + 4);
                bits = BitConverter.ToInt16(wav, body + 14);
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (bits != 16 || channels is < 1 or > 2) throw new InvalidDataException("Only 16-bit mono or stereo WAV is read.");
                var frames = size / (2 * channels);
                var samples = new float[frames];
                for (var frame = 0; frame < frames; frame++)
                {
                    float sum = 0;
                    for (var channel = 0; channel < channels; channel++)
                        sum += BitConverter.ToInt16(wav, body + (frame * channels + channel) * 2) / 32768f;
                    samples[frame] = sum / channels;
                }
                return (samples, sampleRate);
            }
            position = body + size + (size & 1);
        }
        throw new InvalidDataException("The WAV file has no sound in it.");
    }
}
