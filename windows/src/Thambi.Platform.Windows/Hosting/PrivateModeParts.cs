using Thambi.Core.Dictation;
using Thambi.Core.Privacy;
using Thambi.Services.Diagnostics;

namespace Thambi.Platform.Windows.Hosting;

/// <summary>
/// What private mode really closes in the app (PrivateModeParts.swift on the Mac): each part names
/// its own setting and the store that owns it. Opening or closing a part here is the same as the
/// student doing it, so the settings, the stores and every switch agree. A part that is already
/// as asked does nothing.
/// </summary>
internal static class PrivateModeParts
{
    public static IReadOnlyDictionary<PrivateMode.Item, PrivateModeControl.Part> For(ThambiHost host)
    {
        var settings = host.Settings;
        return new Dictionary<PrivateMode.Item, PrivateModeControl.Part>
        {
            [PrivateMode.Item.CloudHearing] = new(
                () => !settings.Current.QuestionSpeechOnDevice,
                open => { if (settings.Current.QuestionSpeechOnDevice == open) settings.Update(s => s with { QuestionSpeechOnDevice = !open }); }),
            [PrivateMode.Item.CloudTidying] = new(
                () => settings.Current.DictationCleanup == DictationCleanupMode.Ai,
                open =>
                {
                    if ((settings.Current.DictationCleanup == DictationCleanupMode.Ai) != open)
                        settings.Update(s => s with { DictationCleanup = open ? DictationCleanupMode.Ai : DictationCleanupMode.Simple });
                }),
            [PrivateMode.Item.CrashReports] = new(
                () => settings.Current.CrashReportsEnabled,
                open =>
                {
                    // Sentry stops before the setting is saved, and starts only after it is.
                    if (!open) CrashReports.SetEnabled(false);
                    if (settings.Current.CrashReportsEnabled != open) settings.Update(s => s with { CrashReportsEnabled = open });
                    // The door knows whether the privacy policy has been agreed to, too.
                    if (open) CrashReports.SetEnabled(host.Door.IsOpen(NetworkDoor.Purpose.CrashReports));
                }),
            [PrivateMode.Item.OnlineFriends] = new(
                () => host.OnlineFriends.IsEnabled,
                open =>
                {
                    if (host.OnlineFriends.IsEnabled == open) return;
                    if (open) host.OnlineFriends.TurnOn(host.OnlineFriends.Name); else host.OnlineFriends.TurnOff();
                }),
            [PrivateMode.Item.WifiFriends] = new(() => host.Friends.IsEnabled, host.Friends.SetEnabled),
            [PrivateMode.Item.PhoneSync] = new(
                () => settings.Current.PhoneSyncEnabled,
                open => { if (settings.Current.PhoneSyncEnabled != open) settings.Update(s => s with { PhoneSyncEnabled = open }); }),
            // The screen's own switch ("Thambi can see my screen"). The other way round, turning that
            // switch on ends private mode: ThambiHost.EyeChanged.
            [PrivateMode.Item.ScreenEye] = new(
                () => !host.Eye.IsClosed,
                open =>
                {
                    if (!open) host.Eye.StudentTurnedOff(forAnHour: false);
                    else if (host.Eye.IsClosed) host.Eye.StudentTurnedOn();
                }),
        };
    }
}
