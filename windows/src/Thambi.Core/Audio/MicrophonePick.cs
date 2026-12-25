namespace Thambi.Core.Audio;

/// <summary>What Windows says about one microphone (its property store), before any decision.</summary>
/// <param name="Enumerator">The bus it was found on: "HDAUDIO", "USB", "BTHENUM" and so on.</param>
/// <param name="FormFactor">EndpointFormFactor in mmdeviceapi.h.</param>
/// <param name="JackSubType">The kind of jack, as text with a GUID in it.</param>
public sealed record MicrophoneFacts(string Id, string Name, string? Enumerator, uint? FormFactor, string? JackSubType)
{
    /// <summary>EndpointFormFactor.Microphone. A headset is another one, and so is a line in.</summary>
    private const uint MicrophoneFormFactor = 4;
    /// <summary>KSNODETYPE_MICROPHONE_ARRAY in ksmedia.h: the row of small microphones in a laptop's lid.</summary>
    private const string MicrophoneArray = "DFF21BE5-F70F-11D0-B917-00A0C9223196";

    /// <summary>BTHENUM, BTHHFENUM, BTHLEENUM: every Bluetooth bus of Windows starts the same way.</summary>
    public bool IsBluetooth => Enumerator?.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) == true;

    public bool IsArray => JackSubType?.Contains(MicrophoneArray, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>On the PC's own sound chip. ROOT is a program that only looks like a microphone.</summary>
    public bool IsBuiltIn => FormFactor == MicrophoneFormFactor && !IsBluetooth && Enumerator is { Length: > 0 } bus
        && !bus.StartsWith("USB", StringComparison.OrdinalIgnoreCase) && !bus.Equals("ROOT", StringComparison.OrdinalIgnoreCase);

    public InputDevice Device => new(Id, Name, IsBuiltIn, IsBluetooth);

    /// <summary>The bus out of the path of the sound card a microphone belongs to: "{1}.USB\VID_…" is on USB.
    /// For a device that does not name its bus.</summary>
    public static string? BusOf(string? controllerPath)
    {
        if (controllerPath is null) return null;
        var start = controllerPath.IndexOf("}.", StringComparison.Ordinal) is var bracket and >= 0 ? bracket + 2 : 0;
        var end = controllerPath.IndexOf('\\', start);
        return end > start ? controllerPath[start..end] : null;
    }
}

/// <summary>The microphones connected now, and which of them Windows itself would use.</summary>
public sealed record MicrophoneList(IReadOnlyList<InputDevice> Devices, string? SystemDefaultId)
{
    public static readonly MicrophoneList Empty = new([], null);

    /// <summary>The microphones in a laptop's lid come before one in the PC's jack.</summary>
    public static MicrophoneList From(IEnumerable<MicrophoneFacts> found, string? systemDefaultId) =>
        new(found.OrderByDescending(m => m.IsArray).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).Select(m => m.Device).ToArray(), systemDefaultId);

    public InputDevice? SystemDefault => With(SystemDefaultId);
    public InputDevice? BuiltIn => Devices.FirstOrDefault(d => d.IsBuiltIn);
    public InputDevice? With(string? id) => string.IsNullOrEmpty(id) ? null : Devices.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// The microphone to listen with; null means whichever Windows uses. One chosen by name wins
    /// while it is connected. Unplugged, the rules of <see cref="MicrophoneRules"/> decide until it
    /// is back, so nothing has to be chosen again.
    /// </summary>
    /// <param name="chosenId">The microphone picked in Settings; empty when none was.</param>
    /// <param name="failedId">A microphone that would not open just now.</param>
    public InputDevice? Preferred(string? chosenId, MicrophoneChoice choice, string? failedId = null)
    {
        if (With(chosenId) is { } chosen && chosen.Id != failedId) return chosen;
        var next = MicrophoneRules.PreferredDevice(choice, SystemDefault, BuiltIn, failedId is not null && failedId == SystemDefaultId);
        // The built-in one was preferred and would not open: Windows' own choice is what is left.
        return next?.Id == failedId ? null : next;
    }

    /// <summary>The same, with Windows' own choice filled in. Null when there is no microphone.</summary>
    public InputDevice? InUse(string? chosenId, MicrophoneChoice choice) => Preferred(chosenId, choice) ?? SystemDefault;

    /// <summary>For the log: the kind of microphone, never its name.</summary>
    public string LogLabel(InputDevice? used, string? chosenId) =>
        used is not null && used.Id == chosenId ? "the one chosen in Settings" : MicrophoneRules.LogLabel(used, SystemDefault);
}
