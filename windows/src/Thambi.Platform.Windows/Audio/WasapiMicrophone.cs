using NAudio.CoreAudioApi;
using NAudio.Wave;
using Thambi.Core;
using Thambi.Core.Audio;

namespace Thambi.Platform.Windows.Audio;

/// <summary>
/// The default microphone through WASAPI shared mode (NAudio, MIT), converted to 16 kHz mono
/// s16le by the portable <see cref="PcmConverter"/>. A fresh capture is opened for each hold, so a
/// headset plugged in between questions is picked up and nothing listens between holds.
/// </summary>
public sealed class WasapiMicrophone : IMicrophone, IDisposable
{
    private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private WasapiCapture? _capture;
    private PcmConverter? _converter;

    public WasapiMicrophone(IThambiLog? log = null) => _log = log ?? NullLog.Instance;

    public event Action<byte[]>? AudioAvailable;
    public event Action<double>? LevelChanged;
    public event Action? Disconnected;

    public void Start()
    {
        lock (_gate)
        {
            if (_capture is not null) return;
            // Throws when there is no microphone, or "Let desktop apps access your microphone" is off.
            var capture = new WasapiCapture { ShareMode = AudioClientShareMode.Shared };
            var format = capture.WaveFormat;
            var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
                || (format is WaveFormatExtensible extensible && extensible.SubFormat == IeeeFloatSubFormat);
            _converter = new PcmConverter(new CaptureFormat(format.SampleRate, format.Channels, isFloat, format.BitsPerSample));
            capture.DataAvailable += OnData;
            capture.RecordingStopped += OnStopped;
            _capture = capture;
            capture.StartRecording();
            _log.Info($"Microphone: {format.SampleRate} Hz, {format.Channels} ch, {format.BitsPerSample}-bit {(isFloat ? "float" : "int")}");
        }
    }

    public void Stop()
    {
        WasapiCapture? capture;
        lock (_gate)
        {
            capture = _capture;
            _capture = null;
        }
        // RecordingStopped disposes it once the last buffer has been delivered.
        capture?.StopRecording();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        PcmConverter? converter;
        lock (_gate) converter = ReferenceEquals(sender, _capture) || _capture is null ? _converter : null;
        if (converter is null || e.BytesRecorded == 0) return;
        var pcm = converter.Convert(e.Buffer.AsSpan(0, e.BytesRecorded));
        if (pcm.Length == 0) return;
        AudioAvailable?.Invoke(pcm);
        LevelChanged?.Invoke(PcmConverter.Loudness(pcm));
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        bool unexpected;
        lock (_gate)
        {
            unexpected = ReferenceEquals(sender, _capture);
            if (unexpected) _capture = null;
        }
        if (unexpected) Disconnected?.Invoke();
        if (e.Exception is not null) _log.Warn($"Microphone stopped with an error: {e.Exception.GetType().Name}");
        if (sender is WasapiCapture capture)
        {
            capture.DataAvailable -= OnData;
            capture.RecordingStopped -= OnStopped;
            capture.Dispose();
        }
    }

    public void Dispose() => Stop();
}
