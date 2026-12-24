using System.Globalization;
using Thambi.Core.Tray;

namespace Thambi.Core.Privacy;

/// <summary>
/// The switch "Thambi can see my screen" in the tray menu.
/// </summary>
public static class ScreenEyeTrayLines
{
    public const string TurnOffForAnHour = "Turn off for 1 hour";
    public const string TurnOffUntilTurnedOn = "Turn off until I turn it on";
    public const string TurnOn = "Turn on";

    /// <summary>The zone and the culture are this PC's own unless a test names others.</summary>
    public static IReadOnlyList<TrayMenuItem> For(ScreenEyeControl eye, TimeZoneInfo? zone = null, CultureInfo? culture = null)
    {
        // Looks at the clock first, so an hour that ended a second ago counts.
        _ = eye.IsOpenNow();
        var state = eye.State;
        if (state.IsOn)
        {
            return
            [
                new TrayMenuItem(ScreenEye.Title, () => eye.StudentTurnedOff(forAnHour: false), IsTicked: true),
                new TrayMenuItem(TurnOffForAnHour, () => eye.StudentTurnedOff(forAnHour: true)),
                new TrayMenuItem(TurnOffUntilTurnedOn, () => eye.StudentTurnedOff(forAnHour: false)),
            ];
        }
        var lines = new List<TrayMenuItem> { new(ScreenEye.Title, eye.StudentTurnedOn) };
        // Only an hour of "off" has something to add: when it is over.
        if (ScreenEye.EndTime(state, zone, culture) is { } end) lines.Add(new TrayMenuItem(ScreenEye.StatusText(end), IsEnabled: false));
        lines.Add(new TrayMenuItem(TurnOn, eye.StudentTurnedOn));
        return lines;
    }
}
