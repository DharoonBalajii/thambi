namespace Thambi.Core.Audio;

/// <summary>Which microphone Thambi listens with (MicrophoneRouter.swift).</summary>
public enum MicrophoneChoice
{
    /// <summary>The PC's own microphone whenever the system microphone is a Bluetooth headset; otherwise the system one.</summary>
    Automatic,
    /// <summary>Always whatever is chosen in Windows Settings, System, Sound, Input.</summary>
    SystemDefault,
}

/// <param name="Id">The system's own id for the device, the same each time it is plugged in.</param>
public sealed record InputDevice(string Id, string Name, bool IsBuiltIn, bool IsBluetooth);

/// <summary>
/// The choice itself, with no audio calls. It matters with Bluetooth headphones: the moment an app
/// opens a headset's microphone, the headset switches to call mode and everything you hear turns
/// thin and quiet. Listening with the PC's built-in microphone keeps the headphones in their normal
/// mode, so Thambi's voice (and your music) still sounds right.
/// </summary>
public static class MicrophoneRules
{
    public static readonly IReadOnlyList<MicrophoneChoice> All = Enum.GetValues<MicrophoneChoice>();

    public static string MenuTitle(this MicrophoneChoice choice) => choice switch
    {
        MicrophoneChoice.Automatic => "Automatic",
        _ => "System input",
    };

    /// <summary>The device to listen with. Null means the system default.</summary>
    /// <param name="mustAvoidSystemDefault">The system microphone just failed.</param>
    public static InputDevice? PreferredDevice(MicrophoneChoice choice, InputDevice? systemDefault, InputDevice? builtIn, bool mustAvoidSystemDefault)
    {
        // The system microphone just failed: use the PC's own, if it is a different device.
        if (mustAvoidSystemDefault) return HasFallback(systemDefault, builtIn) ? builtIn : null;
        return choice == MicrophoneChoice.Automatic && systemDefault is { IsBluetooth: true } ? builtIn : null;
    }

    /// <summary>True when there is a different microphone to fall back to.</summary>
    public static bool HasFallback(InputDevice? systemDefault, InputDevice? builtIn) =>
        builtIn is not null && builtIn.Id != systemDefault?.Id;

    /// <summary>For the log: the kind of microphone, never its name. Headsets are often named after their owner.</summary>
    public static string LogLabel(InputDevice? chosen, InputDevice? systemDefault)
    {
        if (chosen is null && systemDefault is null) return "no microphone found";
        if (chosen is null || chosen.Id == systemDefault?.Id) return "system input";
        return systemDefault is { IsBluetooth: true } ? "built-in microphone instead of a Bluetooth headset" : "built-in microphone instead of the system input";
    }
}
