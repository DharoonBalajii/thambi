using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Thambi.Core;
using Thambi.Core.Study;

namespace Thambi.App;

/// <summary>
/// Windows' own notifications: the daily reminder and the end of a focus session. They say numbers,
/// never a subject, because others can read them over the student's shoulder. A click opens Today.
///
/// Works installed (Package.appxmanifest names the same program for the click) and unpackaged. Not
/// when Thambi was started as administrator: Windows shows none then, and Settings says so.
/// </summary>
public sealed class AppNotifications(IThambiLog log)
{
    private bool _isRegistered;

    /// <summary>One was clicked. Raised on a background thread.</summary>
    public event Action? Clicked;

    /// <summary>Once, as Thambi starts. A click that started Thambi needs nothing more: it opens on Today.</summary>
    public void Start()
    {
        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                log.Info("Notifications: not available here.");
                return;
            }
            // In this order: Windows refuses a listener that comes after Register.
            AppNotificationManager.Default.NotificationInvoked += OnInvoked;
            AppNotificationManager.Default.Register();
            _isRegistered = true;
        }
        catch (Exception error) { log.Warn($"Notifications could not be set up: {error.GetType().Name}"); }
    }

    /// <summary>Why a notification would not show now, for the student; null when it would.</summary>
    public (string Text, bool CanBeChanged)? Problem()
    {
        if (!_isRegistered) return ("Windows can't show notifications from Thambi right now. If you started Thambi as administrator, quit it and open it normally.", false);
        try
        {
            return AppNotificationManager.Default.Setting switch
            {
                AppNotificationSetting.Enabled => null,
                AppNotificationSetting.DisabledForApplication => ("Notifications from Thambi are off in Windows, so the reminder can't show.", true),
                AppNotificationSetting.DisabledForUser => ("Notifications are off in Windows, so the reminder can't show.", true),
                AppNotificationSetting.DisabledByGroupPolicy => ("This PC is set up without notifications, so the reminder can't show.", false),
                _ => ("Windows can't show notifications from Thambi, so the reminder can't show.", false),
            };
        }
        catch (Exception error)
        {
            log.Warn($"Notifications could not be checked: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>The daily reminder. Tomorrow it would say the wrong numbers, so it goes at midnight.</summary>
    public void ShowReminder(StudyReminderNote note) =>
        Show("reminder", StudyReminderPlan.Title, note.Body, new DateTimeOffset(DateTime.Today.AddDays(1)));

    public void ShowFocusDone(int minutes) =>
        Show("focus", $"{minutes} {(minutes == 1 ? "minute" : "minutes")} done", "Take a short break.", DateTimeOffset.Now.AddHours(1));

    private void Show(string tag, string title, string body, DateTimeOffset until)
    {
        if (!_isRegistered) return;
        try
        {
            // The same tag: a new one takes the place of the last.
            var notification = new AppNotificationBuilder().AddArgument("open", "today").AddText(title).AddText(body).SetTag(tag).BuildNotification();
            notification.Expiration = until;
            notification.ExpiresOnReboot = true;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception error) { log.Warn($"A notification could not be shown: {error.GetType().Name}"); }
    }

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) => Clicked?.Invoke();

    /// <summary>As Thambi quits: a click after this starts it again.</summary>
    public void Stop()
    {
        if (!_isRegistered) return;
        _isRegistered = false;
        try
        {
            AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception error) { log.Warn($"Notifications could not be closed: {error.GetType().Name}"); }
    }
}
