using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Thambi.Core;
using Thambi.Core.Audio;
using Thambi.Services.Storage;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;
using Windows.Media.Effects;
using MediaCategory = Windows.Media.Capture.MediaCategory;

namespace Thambi.Platform.Windows.Audio;

/// <summary>
/// "Interrupt by talking" (BargeInMonitor.swift): start talking while Thambi speaks and it stops.
///
/// Off unless the student turned it on. The microphone is open only while the voice plays. The sound
/// is measured for loudness here and thrown away: it is never kept, turned into text or sent.
///
/// Thambi's own voice must not count as the student. With headphones on it can't reach the
/// microphone. Through loudspeakers, Windows has to take it out of the sound (echo cancelling).
/// Whether it does depends on the PC: Windows says which effects a microphone gets for a kind of
/// use. "Speech" is asked for first, because a "communications" stream makes Windows turn other
/// sounds down. Where neither has it, the microphone stays closed and Settings says why.
/// </summary>
public sealed class BargeInMonitor : IDisposable
{
    private const int LookEveryMilliseconds = 20;
    /// <summary>How much sound Windows holds for Thambi: a fifth of a second, in units of 100 nanoseconds.</summary>
    private const long BufferDuration = 2_000_000;

    /// <summary>The kinds of use to ask about, for the question to Windows and for the microphone itself.</summary>
    private static readonly (MediaCategory Question, AudioStreamCategory Stream)[] Uses =
        [(MediaCategory.Speech, AudioStreamCategory.Speech), (MediaCategory.Communications, AudioStreamCategory.Communications)];

    private readonly MicrophoneDevices _devices;
    private readonly Func<ThambiSettings> _settings;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private CancellationTokenSource? _listening;

    public BargeInMonitor(MicrophoneDevices devices, Func<ThambiSettings> settings, IThambiLog? log = null)
    {
        _devices = devices;
        _settings = settings;
        _log = log ?? NullLog.Instance;
    }

    /// <summary>What the sound devices in use now allow. <see cref="Path"/> and <see cref="Stream"/> are
    /// set when the microphone has to be opened in a special way for its echo to be taken out.</summary>
    private sealed record Setup(BargeInSound Sound, string? MicrophoneId = null, string? Path = null, AudioStreamCategory Stream = AudioStreamCategory.Other);

    /// <summary>For Settings: would it work now? Opens no microphone.</summary>
    public async Task<BargeInSound> CheckAsync() => (await Task.Run(SetupAsync).ConfigureAwait(false)).Sound;

    /// <summary>Opens the microphone, and calls back once when the student talks over the voice. Does
    /// nothing while it is already listening.</summary>
    public void Start(Action startedTalking)
    {
        CancellationTokenSource listening;
        lock (_gate)
        {
            if (_listening is not null) return;
            _listening = listening = new CancellationTokenSource();
        }
        _ = Task.Run(() => ListenAsync(listening, startedTalking));
    }

    /// <summary>The voice stopped: the microphone closes at once.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _listening?.Cancel();
            _listening = null;
        }
    }

    private async Task ListenAsync(CancellationTokenSource listening, Action startedTalking)
    {
        var heard = false;
        try
        {
            var setup = await SetupAsync().ConfigureAwait(false);
            if (setup.Sound != BargeInSound.Works || setup.MicrophoneId is not { } microphone)
            {
                _log.Info($"Interrupt by talking: not listening ({setup.Sound})");
                // Stays "listening" until the voice stops, so it does not look again for each sentence.
                return;
            }
            if (listening.IsCancellationRequested) return;
            using (var client = await OpenAsync(microphone, setup).ConfigureAwait(false))
                heard = await HearsAsync(client, listening.Token).ConfigureAwait(false);
        }
        catch (Exception error) { _log.Warn($"Interrupt by talking: the microphone could not be used: {error.GetType().Name}"); }
        // The microphone is closed by now.
        lock (_gate)
        {
            heard = heard && ReferenceEquals(_listening, listening);
            if (heard) _listening = null;
        }
        if (heard) startedTalking();
    }

    private async Task<bool> HearsAsync(AudioClient client, CancellationToken token)
    {
        var format = client.MixFormat;
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, BufferDuration, 0, format, Guid.Empty);
        var converter = new PcmConverter(CaptureFormats.Of(format));
        var detector = new BargeInDetector();
        var capture = client.AudioCaptureClient;
        var loudest = 0.0;
        client.Start();
        try
        {
            while (!token.IsCancellationRequested)
            {
                while (capture.GetNextPacketSize() > 0)
                {
                    var (level, frames) = Loudness(capture, converter, format.BlockAlign);
                    loudest = Math.Max(loudest, level);
                    if (detector.Process(level, (double)frames / format.SampleRate)) return true;
                }
                await Task.Delay(LookEveryMilliseconds, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            return false;
        }
        finally
        {
            client.Stop();
            // A number only, to set the threshold by.
            _log.Info(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Interrupt by talking: microphone closed (loudest {loudest:0.000})"));
        }
    }

    /// <summary>Reads one packet, keeps how loud it was and drops the rest.</summary>
    private static (double Level, int Frames) Loudness(AudioCaptureClient capture, PcmConverter converter, int bytesPerFrame)
    {
        var sound = capture.GetBuffer(out var frames, out AudioClientBufferFlags flags);
        try
        {
            if (frames == 0 || (flags & AudioClientBufferFlags.Silent) != 0) return (0, frames);
            var bytes = new byte[frames * bytesPerFrame];
            Marshal.Copy(sound, bytes, 0, bytes.Length);
            return (PcmConverter.Loudness(converter.Convert(bytes)), frames);
        }
        finally { capture.ReleaseBuffer(frames); }
    }

    private static async Task<AudioClient> OpenAsync(string microphoneId, Setup setup)
    {
        if (setup.Path is not { } path)
        {
            using var device = MicrophoneDevices.Open(microphoneId);
            return device.AudioClient;
        }
        return await AudioClient.ActivateAsync(path, new AudioClientProperties
        {
            cbSize = (uint)Marshal.SizeOf<AudioClientProperties>(),
            bIsOffload = 0,
            eCategory = setup.Stream,
            Options = AudioClientStreamOptions.None,
        }).ConfigureAwait(false);
    }

    private async Task<Setup> SetupAsync()
    {
        var settings = _settings();
        var microphone = _devices.Current.InUse(settings.MicrophoneId, settings.MicrophoneChoice);
        var isWorn = _devices.IsVoiceInTheEars();
        // Only loudspeakers need the longer question.
        var echo = microphone is { IsBluetooth: false } && !isWorn ? await EchoCancellingAsync(microphone.Id).ConfigureAwait(false) : null;
        return new Setup(BargeInRules.SoundFor(microphone, isWorn, echo is not null), microphone?.Id, echo?.Path, echo?.Stream ?? AudioStreamCategory.Other);
    }

    /// <summary>The first kind of use for which Windows takes the echo out of this microphone; null when there is none.</summary>
    private async Task<EchoFree?> EchoCancellingAsync(string microphoneId)
    {
        try
        {
            // The long name that WinRT and ActivateAudioInterfaceAsync use has Windows' id for the device inside it.
            var found = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioCaptureSelector()).AsTask().ConfigureAwait(false);
            if (found.FirstOrDefault(d => d.Id.Contains(microphoneId, StringComparison.OrdinalIgnoreCase))?.Id is not { } path) return null;
            foreach (var (question, stream) in Uses)
            {
                var effects = AudioEffectsManager.CreateAudioCaptureEffectsManager(path, question).GetAudioCaptureEffects();
                if (effects.Any(effect => effect.AudioEffectType == AudioEffectType.AcousticEchoCancellation)) return new EchoFree(path, stream);
            }
        }
        catch (Exception error) { _log.Warn($"The microphone's effects could not be read: {error.GetType().Name}"); }
        return null;
    }

    private sealed record EchoFree(string Path, AudioStreamCategory Stream);

    public void Dispose() => Stop();
}
