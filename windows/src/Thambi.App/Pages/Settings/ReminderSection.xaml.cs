using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Services.Storage;

namespace Thambi.App.Pages.SettingsSections;

/// <summary>
/// Settings: the daily study reminder, off until the student turns it on. When Windows would not
/// show it, the page says so. A control that is set here raises the same event as one the student
/// changed, so each handler first compares with what is saved.
/// </summary>
public sealed partial class ReminderSection : UserControl
{
    public ReminderSection()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come twice in a row.
        App.Main.Activated -= OnWindowActivated;
        App.Main.Activated += OnWindowActivated;
        ShowSettings();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => App.Main.Activated -= OnWindowActivated;

    /// <summary>Back from Windows' settings: it may work now.</summary>
    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) ShowProblem();
    }

    private void ShowSettings()
    {
        var settings = App.Host.Settings.Current;
        ReminderToggle.IsOn = settings.StudyReminderOn;
        TimeBox.SelectedTime = TimeSpan.FromMinutes(settings.StudyReminderMinutes);
        TimePanel.Visibility = settings.StudyReminderOn ? Visibility.Visible : Visibility.Collapsed;
        ShowProblem();
    }

    private void ShowProblem()
    {
        var problem = App.Host.Settings.Current.StudyReminderOn ? App.Notifications.Problem() : null;
        if (problem is { } found && found.Text != ProblemText.Text && ReminderToggle.FocusState != FocusState.Unfocused) Announcement.Say(ReminderToggle, found.Text);
        ProblemText.Text = problem?.Text ?? "";
        ProblemText.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        WindowsSettingsButton.Visibility = problem?.CanBeChanged == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnReminderToggled(object sender, RoutedEventArgs e)
    {
        var isOn = ReminderToggle.IsOn;
        if (isOn != App.Host.Settings.Current.StudyReminderOn) Save(s => s with { StudyReminderOn = isOn });
    }

    private void OnTimeChanged(TimePicker sender, TimePickerSelectedValueChangedEventArgs args)
    {
        if (args.NewTime is not { } time) return;
        var minutes = (int)time.TotalMinutes;
        if (minutes != App.Host.Settings.Current.StudyReminderMinutes) Save(s => s with { StudyReminderMinutes = minutes });
    }

    private void Save(Func<ThambiSettings, ThambiSettings> change)
    {
        try { App.Host.Settings.Update(change); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Main.ShowNotice("That could not be saved. Check that the disk is not full, then try again.");
        }
        // The controls show what is saved, also when saving failed.
        ShowSettings();
    }

    private void OnOpenWindowsSettings(object sender, RoutedEventArgs e)
    {
        if (!App.Host.OpenWindowsSettings("notifications")) App.Main.ShowNotice("Open Windows Settings, then System, then Notifications.");
    }
}
