using NAudio.CoreAudioApi;
using NAudio.Wave;
using Thambi.Core;
using Thambi.Core.Audio;
using Thambi.Services.Storage;

namespace Thambi.Platform.Windows.Audio;

/// <summary>
/// The microphone through WASAPI shared mode (NAudio, MIT), converted to 16 kHz mono s16le by the
/// portable <see cref="PcmConverter"/>. A fresh capture is opened for each hold, so a headset
/// plugged in between questions is picked up and nothing listens between holds.
///
/// Which microphone: the one picked in Settings while it is connected, otherwise the rules of
/// <see cref="MicrophoneRules"/>. One that will not open, or is pulled out in the middle of a
/// question, is replaced by the next best, once.
/// </summary>
public sealed class WasapiMicrophone : IMicrophone, IDisposable
{
    private readonly MicrophoneDevices _devices;
    private readonly Func<ThambiSettings> _settings;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private WasapiCapture? _capture;
    private PcmConverter? _converter;
    /// <summary>The microphone in use; null is Windows' own choice.</summary>
    private InputDevice? _device;
    private bool _hasMoved;

    public WasapiMicrophone(MicrophoneDevices devices, Func<ThambiSettings> settings, IThambiLog? log = null)
    {
        _devices = devices;
        _settings = settings;
        _log = log ?? NullLog.Instance;
    }

    public event Action<byte[]>? AudioAvailable;
    public event Action<double>? LevelChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_capture is not null) return;
            _hasMoved = false;
            var list = _devices.Current;
            var settings = _settings();
            var preferred = list.Preferred(settings.MicrophoneId, settings.MicrophoneChoice);
            // Throws when there is no microphone, or "Let desktop apps access your microphone" is off.
            try { Open(preferred); }
            catch (Exception error) when (HasAnother(list, settings, preferred, out var next))
            {
                _log.Warn($"A microphone would not open, trying the next one: {error.GetType().Name}");
                _hasMoved = true;
                Open(next);
            }
            _log.Info("Microphone: " + list.LogLabel(_device, settings.MicrophoneId));
        }
    }

    /// <summary>What to try when <paramref name="failed"/> would not open. Null, for either, is Windows' own choice.</summary>
    private static bool HasAnother(MicrophoneList list, ThambiSettings settings, InputDevice? failed, out InputDevice? next)
    {
        next = null;
        if ((failed?.Id ?? list.SystemDefaultId) is not { } failedId) return false;
        next = list.Preferred(settings.MicrophoneId, settings.MicrophoneChoice, failedId);
        return next is not null || failedId != list.SystemDefaultId;
    }

    /// <summary>Call with <see cref="_gate"/> held.</summary>
    private void Open(InputDevice? device)
    {
        var capture = device is null ? new WasapiCapture() : new WasapiCapture(MicrophoneDevices.Open(device.Id));
        try
        {
            capture.ShareMode = AudioClientShareMode.Shared;
            var format = CaptureFormats.Of(capture.WaveFormat);
            _converter = new PcmConverter(format);
            capture.DataAvailable += OnData;
            capture.RecordingStopped += OnStopped;
            _capture = capture;
            _device = device;
            capture.StartRecording();
            _log.Info($"Microphone: {format.SampleRate} Hz, {format.Channels} ch, {format.BitsPerSample}-bit {(format.IsFloat ? "float" : "int")}");
        }
        catch
        {
            _capture = null;
            capture.DataAvailable -= OnData;
            capture.RecordingStopped -= OnStopped;
            capture.Dispose();
            throw;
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
        if (e.Exception is not null) _log.Warn($"Microphone stopped with an error: {e.Exception.GetType().Name}");
        if (sender is not WasapiCapture capture) return;
        capture.DataAvailable -= OnData;
        capture.RecordingStopped -= OnStopped;
        capture.Dispose();
        GoOnWithAnother(capture);
    }

    /// <summary>It was pulled out while the student was speaking: the rest of the question is heard by
    /// the microphone that is left.</summary>
    private void GoOnWithAnother(WasapiCapture lost)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_capture, lost)) return; // stopped on purpose
            _capture = null;
            if (_hasMoved) return;
            _hasMoved = true;
            try
            {
                var list = _devices.LookAgain();
                var settings = _settings();
                Open(list.Preferred(settings.MicrophoneId, settings.MicrophoneChoice, _device?.Id));
                _log.Info("Microphone: went on with " + list.LogLabel(_device, settings.MicrophoneId));
            }
            catch (Exception error) { _log.Warn($"No other microphone took over: {error.GetType().Name}"); }
        }
    }

    public void Dispose() => Stop();
}
