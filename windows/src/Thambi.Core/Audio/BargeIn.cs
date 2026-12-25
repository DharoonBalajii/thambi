namespace Thambi.Core.Audio;

/// <summary>
/// "Interrupt by talking": has someone been talking for long enough to stop the voice? The port of
/// BargeInDetector in BargeInMonitor.swift, with the same numbers. It is given how loud each piece
/// of sound was and how long it lasted, never the sound itself.
/// </summary>
public sealed class BargeInDetector
{
    /// <summary>Loudness (0 to 1, root mean square) from which a piece of sound counts as speech.</summary>
    public double SpeechLevelThreshold { get; init; } = 0.035;
    /// <summary>Speech has to go on this long, so a cough or a key press doesn't stop the answer.</summary>
    public double RequiredSpeechSeconds { get; init; } = 0.35;
    /// <summary>Short dips between syllables are forgiven for this long.</summary>
    public double AllowedGapSeconds { get; init; } = 0.18;
    /// <summary>Nothing counts during the first moment, while echo cancelling settles.</summary>
    public double SettleSeconds { get; init; } = 0.5;

    private double _elapsed;
    private double _speech;
    private double _gap;

    /// <summary>One piece of sound. True when the voice should stop.</summary>
    public bool Process(double level, double seconds)
    {
        _elapsed += seconds;
        if (_elapsed < SettleSeconds) return false;
        if (level >= SpeechLevelThreshold)
        {
            _speech += seconds;
            _gap = 0;
        }
        else
        {
            _gap += seconds;
            if (_gap > AllowedGapSeconds) _speech = 0;
        }
        return _speech >= RequiredSpeechSeconds;
    }
}

/// <summary>Whether "Interrupt by talking" can work with the sound devices in use now.</summary>
public enum BargeInSound
{
    Works,
    NoMicrophone,
    /// <summary>Opening a Bluetooth headset's microphone would turn what the student hears thin and quiet.</summary>
    BluetoothMicrophone,
    /// <summary>Loudspeakers, and Windows takes no echo out of this microphone: Thambi would hear itself.</summary>
    NeedsHeadphones,
}

/// <summary>When the microphone may open while Thambi speaks.</summary>
public static class BargeInRules
{
    /// <summary>How the endpoint the voice plays through is worn (EndpointFormFactor in mmdeviceapi.h):
    /// headphones, a headset or a handset. Nothing of it reaches the microphone.</summary>
    public static bool IsWorn(uint? formFactor) => formFactor is 3 or 5 or 6;

    public static BargeInSound SoundFor(InputDevice? microphone, bool isWorn, bool takesEchoOut) => microphone switch
    {
        null => BargeInSound.NoMicrophone,
        { IsBluetooth: true } => BargeInSound.BluetoothMicrophone,
        _ => isWorn || takesEchoOut ? BargeInSound.Works : BargeInSound.NeedsHeadphones,
    };

    /// <summary>Only while the voice speaks, only when the student turned it on, never in private mode,
    /// and never while the microphone is already open for a question.</summary>
    public static bool MayOpen(bool isOn, bool isPrivate, bool isSpeaking, bool isListening) => isOn && !isPrivate && isSpeaking && !isListening;

    /// <summary>What Settings says under the switch while it is on; null when it simply works.</summary>
    public static string? Problem(BargeInSound sound, bool isPrivate) => isPrivate
        ? "Off while private mode is on."
        : sound switch
        {
            BargeInSound.NoMicrophone => "No microphone was found. Connect one to use this.",
            BargeInSound.BluetoothMicrophone => "This does not work with a Bluetooth headset's microphone. Choose another microphone above.",
            BargeInSound.NeedsHeadphones => "This needs headphones here. Through the speakers, Thambi would hear its own voice.",
            _ => null,
        };
}
