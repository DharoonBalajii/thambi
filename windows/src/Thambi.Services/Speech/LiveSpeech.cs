using SherpaOnnx;
using Thambi.Services.Transcription;

namespace Thambi.Services.Speech;

/// <summary>Single audio worker. Keep a half-second of pre-roll so VAD never clips the first word.</summary>
public sealed class LiveSpeech : IDisposable
{
    public const int Frame = 512;
    private readonly OnlineRecognizer _asr;
    private readonly VoiceActivityDetector _vad;
    private readonly Queue<float[]> _lead = new();
    private readonly List<float> _utterance = [];
    private readonly MoonshineTranscriber? _finalizer;
    private OnlineStream? _stream;
    public event Action? Started;
    public event Action<string>? Partial;
    public event Action<string, double>? Final;

    public LiveSpeech(string root, MoonshineTranscriber? finalizer = null)
    {
        _finalizer = finalizer;
        string FileAt(string file) => Path.Combine(root, "zipformer", file);
        var config = new OnlineRecognizerConfig();
        config.ModelConfig.Transducer.Encoder = FileAt("encoder-epoch-99-avg-1.int8.onnx");
        config.ModelConfig.Transducer.Decoder = FileAt("decoder-epoch-99-avg-1.int8.onnx");
        config.ModelConfig.Transducer.Joiner = FileAt("joiner-epoch-99-avg-1.int8.onnx");
        config.ModelConfig.Tokens = FileAt("tokens.txt");
        config.ModelConfig.NumThreads = 2;
        _asr = new OnlineRecognizer(config);
        var vad = new VadModelConfig();
        vad.SileroVad.Model = Path.Combine(root, "silero_vad.onnx");
        vad.SileroVad.MinSilenceDuration = 0.288f;
        vad.SileroVad.MinSpeechDuration = 0.128f;
        vad.SileroVad.MaxSpeechDuration = 25;
        _vad = new VoiceActivityDetector(vad, 32);
    }

    public void Accept(float[] frame)
    {
        if (frame.Length != Frame) throw new ArgumentException("Expected 512 samples at 16 kHz.");
        _vad.AcceptWaveform(frame);
        if (_stream == null)
        {
            if (_lead.Count == 16) _lead.Dequeue();
            _lead.Enqueue(frame);
            if (!_vad.IsSpeechDetected() && _vad.IsEmpty()) return;
            Started?.Invoke();
            _stream = _asr.CreateStream();
            if (_stream.Handle == IntPtr.Zero) throw new InvalidOperationException("No online speech stream.");
            while (_lead.TryDequeue(out var lead)) Feed(lead);
        }
        else Feed(frame);
        var updated = false;
        while (_asr.IsReady(_stream)) { _asr.Decode(_stream); updated = true; }
        if (_vad.IsEmpty())
        {
            if (updated) Partial?.Invoke(_asr.GetResult(_stream).Text.Trim());
            return;
        }
        _vad.Pop();
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        string text;
        if (_finalizer != null)
        {
            text = _finalizer.Transcribe(_utterance.ToArray());
            _utterance.Clear();
        }
        else
        {
            _stream.AcceptWaveform(16000, new float[8000]);
            _stream.InputFinished();
            while (_asr.IsReady(_stream)) _asr.Decode(_stream);
            text = _asr.GetResult(_stream).Text.Trim();
        }
        _stream.Dispose();
        _stream = null;
        Final?.Invoke(text, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    private void Feed(float[] samples)
    {
        _stream!.AcceptWaveform(16000, samples);
        if (_finalizer != null) _utterance.AddRange(samples);
    }

    public void Reset()
    {
        _stream?.Dispose();
        _stream = null;
        _lead.Clear();
        _utterance.Clear();
        _vad.Reset();
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _asr.Dispose();
        _vad.Dispose();
    }
}

public sealed class KokoroVoice : IDisposable
{
    private readonly OfflineTts _engine;
    public KokoroVoice(string root)
    {
        string At(string file) => Path.Combine(root, LiveModels.Voice, file);
        var config = new OfflineTtsConfig();
        config.Model.NumThreads = 3;
        config.Model.Kokoro.Model = At("model.int8.onnx");
        config.Model.Kokoro.Voices = At("voices.bin");
        config.Model.Kokoro.Tokens = At("tokens.txt");
        config.Model.Kokoro.Lexicon = At("lexicon-us-en.txt");
        _engine = new OfflineTts(config);
    }

    public (float[] Samples, int Rate) Generate(string text, CancellationToken token)
    {
        lock (_engine)
        {
            token.ThrowIfCancellationRequested();
            var audio = _engine.Generate(text, 1, 0);
            try
            {
                token.ThrowIfCancellationRequested();
                if (audio.NumSamples == 0) throw new InvalidDataException("Empty speech.");
                return (audio.Samples, audio.SampleRate);
            }
            finally { audio.Dispose(); }
        }
    }
    public void Dispose() => _engine.Dispose();
}
