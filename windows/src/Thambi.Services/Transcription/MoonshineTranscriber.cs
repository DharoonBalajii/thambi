using SherpaOnnx;
using Thambi.Core;
using Thambi.Services.Speech;

namespace Thambi.Services.Transcription;

/// <summary>What turns sound into words. The real one is native code, so the tests bring their own.</summary>
internal interface IHearingEngine : IDisposable
{
    /// <param name="samples">16,000 a second, from -1 to 1.</param>
    string Read(float[] samples);
}

/// <summary>
/// Speech to text on this computer with Moonshine v2 Base (English, MIT), through sherpa-onnx.
/// Nothing leaves the PC and no Windows setting is needed. The words are worked out when the keys
/// are let go: Moonshine reads a whole question at once, which takes a fraction of a second.
///
/// The model is in memory only while it is needed (<see cref="IdleModel{T}"/>): it loads while the student
/// is still talking, and stays for as long as something is being listened to.
/// </summary>
public sealed class MoonshineTranscriber : ITranscriber, IDisposable
{
    /// <summary>Longest stretch kept: dictation can run on, and memory must not.</summary>
    private const int MaximumSeconds = 5 * 60;
    internal const int SampleRate = 16_000;

    private readonly Func<string?> _modelFolder;
    private readonly IdleModel<IHearingEngine> _model;
    private readonly IThambiLog _log;

    public MoonshineTranscriber(Func<string?> modelFolder, IThambiLog? log = null)
        : this(modelFolder, folder => new MoonshineEngine(folder), TimeProvider.System, log) { }

    /// <summary>For the tests, which bring their own ears and clock.</summary>
    internal MoonshineTranscriber(Func<string?> modelFolder, Func<string, IHearingEngine> load, TimeProvider clock, IThambiLog? log = null)
    {
        _modelFolder = modelFolder;
        _log = log ?? NullLog.Instance;
        _model = new IdleModel<IHearingEngine>("speech recognition",
            () => load(modelFolder() ?? throw new InvalidOperationException("The speech model is still being fetched.")), clock, _log);
    }

    /// <summary>The model is on this computer.</summary>
    public bool IsReady => _modelFolder() is not null;

    /// <summary>Starts listening, and loads the model meanwhile. This is only asked for when the words will
    /// really be worked out here: "Hear questions on this PC" is on, or the cloud can't listen.</summary>
    public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken)
    {
        if (_modelFolder() is null) throw new InvalidOperationException("The speech model is still being fetched.");
        var session = new Session(this);
        _ = Task.Run(() =>
        {
            try { _model.WarmUp(); }
            // The same thing happens again when the words are wanted, and is told to the student then.
            catch (Exception error) { _log.Warn($"The speech recognition model could not be loaded early: {error.GetType().Name}"); }
        }, CancellationToken.None);
        return Task.FromResult<ITranscriptionSession>(session);
    }

    /// <summary>Keeps the model in memory, once it is there, until what this gives back is disposed: for a
    /// lecture, which can be silent or paused for longer than an unused model stays.</summary>
    public IDisposable Keep() => _model.Keep();

    internal string Transcribe(float[] samples) =>
        samples.Length < SampleRate / 10 ? "" : _model.Use(engine => engine.Read(samples)).Trim();

    /// <summary>Waits at most half a second for words that are being worked out.</summary>
    public void Dispose() => _model.Dispose();

    private sealed class Session(MoonshineTranscriber owner) : ITranscriptionSession
    {
        private readonly MemoryStream _audio = new();
        private readonly object _gate = new();
        private readonly IDisposable _kept = owner._model.Keep();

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
            _kept.Dispose();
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

/// <summary>Moonshine itself.</summary>
internal sealed class MoonshineEngine : IHearingEngine
{
    private readonly OfflineRecognizer _recognizer;

    public MoonshineEngine(string folder)
    {
        string File(string name)
        {
            var path = Path.Combine(folder, name);
            // Native code would end the whole app over a file that has gone since Thambi started.
            if (!System.IO.File.Exists(path)) throw new FileNotFoundException("A file of the speech recognition model is missing.");
            return path;
        }
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = MoonshineTranscriber.SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Moonshine.Encoder = File("encoder_model.ort");
        config.ModelConfig.Moonshine.MergedDecoder = File("decoder_model_merged.ort");
        config.ModelConfig.Tokens = File("tokens.txt");
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        _recognizer = new OfflineRecognizer(config);
    }

    public string Read(float[] samples)
    {
        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(MoonshineTranscriber.SampleRate, samples);
        _recognizer.Decode(stream);
        return stream.Result.Text ?? "";
    }

    public void Dispose() => _recognizer.Dispose();
}
