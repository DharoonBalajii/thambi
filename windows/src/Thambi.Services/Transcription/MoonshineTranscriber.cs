using SherpaOnnx;
using Thambi.Core;

namespace Thambi.Services.Transcription;

/// <summary>
/// Speech to text on this computer with Moonshine v2 Base (English, MIT), through sherpa-onnx.
/// Nothing leaves the PC and no Windows setting is needed. The words are worked out when the keys
/// are let go: Moonshine reads a whole question at once, which takes a fraction of a second.
/// </summary>
public sealed class MoonshineTranscriber : ITranscriber, IDisposable
{
    /// <summary>Longest stretch kept: dictation can run on, and memory must not.</summary>
    private const int MaximumSeconds = 5 * 60;
    private const int SampleRate = 16_000;

    private readonly Func<string?> _modelFolder;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private OfflineRecognizer? _recognizer;
    private string? _loadedFrom;
    private bool _disposed;

    public MoonshineTranscriber(Func<string?> modelFolder, IThambiLog? log = null)
    {
        _modelFolder = modelFolder;
        _log = log ?? NullLog.Instance;
    }

    /// <summary>The model is on this computer.</summary>
    public bool IsReady => _modelFolder() is not null;

    public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
    {
        if (_modelFolder() is null) throw new InvalidOperationException("The speech model is still being fetched.");
        return Task.FromResult<ITranscriptionSession>(new Session(this));
    }

    /// <summary>Loads the model now so the first question does not wait for it.</summary>
    public void WarmUp()
    {
        lock (_gate) Load();
    }

    internal string Transcribe(float[] samples)
    {
        if (samples.Length < SampleRate / 10) return "";
        lock (_gate)
        {
            var recognizer = Load();
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(SampleRate, samples);
            recognizer.Decode(stream);
            return (stream.Result.Text ?? "").Trim();
        }
    }

    private OfflineRecognizer Load()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var folder = _modelFolder() ?? throw new InvalidOperationException("The speech model is still being fetched.");
        if (_recognizer is not null && _loadedFrom == folder) return _recognizer;
        _recognizer?.Dispose();
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Moonshine.Encoder = Path.Combine(folder, "encoder_model.ort");
        config.ModelConfig.Moonshine.MergedDecoder = Path.Combine(folder, "decoder_model_merged.ort");
        config.ModelConfig.Tokens = Path.Combine(folder, "tokens.txt");
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        _recognizer = new OfflineRecognizer(config);
        _loadedFrom = folder;
        _log.Info("The speech recognition model is loaded.");
        return _recognizer;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _recognizer?.Dispose();
            _recognizer = null;
        }
    }

    private sealed class Session(MoonshineTranscriber owner) : ITranscriptionSession
    {
        private readonly MemoryStream _audio = new();
        private readonly object _gate = new();

        public void SendAudio(byte[] pcm)
        {
            lock (_gate)
            {
                if (_audio.Length + pcm.Length > MaximumSeconds * SampleRate * 2) return;
                _audio.Write(pcm);
            }
        }

        public async Task<string> FinishAsync(CancellationToken cancellationToken)
        {
            float[] samples;
            lock (_gate) samples = Pcm16ToFloats(_audio.GetBuffer(), (int)_audio.Length);
            return await Task.Run(() => owner.Transcribe(samples), cancellationToken).ConfigureAwait(false);
        }

        public ValueTask DisposeAsync()
        {
            lock (_gate) _audio.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    internal static float[] Pcm16ToFloats(byte[] pcm, int length)
    {
        var samples = new float[length / 2];
        for (var i = 0; i < samples.Length; i++) samples[i] = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8)) / 32768f;
        return samples;
    }
}
