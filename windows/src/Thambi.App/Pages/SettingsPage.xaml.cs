using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Routing;

namespace Thambi.App.Pages;

/// <summary>Thambi Cloud, keys, shortcut, study mode, model, voice speed, privacy, memory files. Every change is saved at once.</summary>
public sealed partial class SettingsPage : Page
{
    private static readonly (string Id, string Title)[] Models =
    [
        (ModelRouter.AutoModeIdentifier, "Auto (Haiku, DeepSeek for hard questions)"),
        (ModelRouter.HaikuModelId, "Haiku 5.5 (fast, sees pictures)"),
        // Through Thambi Cloud the stronger model's place goes to DeepSeek, which reads text only;
        // the server still answers anything with a screenshot with Haiku.
        (ModelRouter.SonnetModelId, "DeepSeek V4 Flash (text only)"),
    ];
    private static readonly StudyMode[] Modes = [StudyMode.Write, StudyMode.Read, StudyMode.Restricted];

    private static readonly (ControlApprovalMode Mode, string Title)[] Approvals =
    [
        (ControlApprovalMode.EveryStep, "Every step"),
        (ControlApprovalMode.OncePerTask, "The first step and risky ones"),
        (ControlApprovalMode.Never, "Only risky steps"),
    ];

    private static readonly (DictationCleanupMode Mode, string Title)[] Cleanups =
        [(DictationCleanupMode.Off, "Off"), (DictationCleanupMode.Simple, "Simple"), (DictationCleanupMode.Ai, "AI")];

    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        var settings = App.Host.Settings.Current;

        foreach (var option in PushToTalkShortcut.MenuOrder) ShortcutBox.Items.Add(option.MenuTitle());
        ShortcutBox.SelectedIndex = PushToTalkShortcut.MenuOrder.ToList().IndexOf(settings.Shortcut);

        foreach (var mode in Modes) ModeButtons.Items.Add(mode.Title());
        ModeButtons.SelectedIndex = Array.IndexOf(Modes, settings.StudyMode);
        ModeExplanation.Text = settings.StudyMode.Explanation();

        foreach (var model in Models) ModelBox.Items.Add(model.Title);
        ModelBox.SelectedIndex = Math.Max(0, Array.FindIndex(Models, m => m.Id == settings.SelectedModel));

        SpeedSlider.Value = settings.VoiceSpeed;
        SpeedText.Text = settings.VoiceSpeed.ToString("0.00", CultureInfo.InvariantCulture) + "×";
        OnDeviceToggle.IsOn = settings.QuestionSpeechOnDevice;
        BuddyToggle.IsOn = settings.ShowBuddy;
        CaptionsToggle.IsOn = settings.CaptionsEnabled;
        DrawToggle.IsOn = settings.DrawWhileTalking;
        foreach (var option in DictationShortcut.MenuOrder) DictationBox.Items.Add(option.MenuTitle());
        DictationBox.SelectedIndex = DictationShortcut.MenuOrder.ToList().IndexOf(settings.DictationShortcut);
        foreach (var cleanup in Cleanups) CleanupBox.Items.Add(cleanup.Title);
        CleanupBox.SelectedIndex = Math.Max(0, Array.FindIndex(Cleanups, c => c.Mode == settings.DictationCleanup));
        ControlSection.Visibility = ThambiFeatures.ComputerControl ? Visibility.Visible : Visibility.Collapsed;
        ControlToggle.IsOn = settings.ControlEnabled;
        foreach (var approval in Approvals) ControlApprovalBox.Items.Add(approval.Title);
        ControlApprovalBox.SelectedIndex = Math.Max(0, Array.FindIndex(Approvals, a => a.Mode == settings.ControlApprovalMode));
        ControlLongToggle.IsOn = settings.ControlLongTasks;
        ControlStepsToggle.IsOn = settings.ControlStepsVisible;
        FriendsToggle.IsOn = settings.FriendsEnabled;
        ServerBox.Text = App.Host.CloudServer;
        PrivateWindowsToggle.IsOn = settings.LeaveOutPrivateWindows;
        _ = FillOpenAppsAsync();
        ShowNeverCapture();
        ShowKeyStates();
        _loading = false;
    }

    /// <summary>Listing programs can take a moment, so it happens away from the window.</summary>
    private async Task FillOpenAppsAsync()
    {
        try
        {
            var names = await Task.Run(App.Host.OpenAppNames);
            foreach (var app in names) NeverCaptureBox.Items.Add(app);
        }
        catch (Exception) { /* the box still takes a typed name */ }
    }

    private void ShowKeyStates()
    {
        // Whether a key is saved, never the key itself.
        var hasToken = !string.IsNullOrWhiteSpace(App.Host.Secrets.Read(SecretKind.ThambiCloud));
        CloudTokenState.Text = hasToken ? (App.Host.IsCloudReady ? "saved: ready to answer" : "saved") : "not saved";
        ServerState.Text = ThambiCloud.AddressProblem(App.Host.CloudServer) ?? "";
#if DEBUG
        OwnSpeechKeyRow.Visibility = AssemblyAIState.Visibility = Visibility.Visible;
#endif
        AssemblyAIState.Text = App.Host.HasAssemblyAIKey ? "saved" : "not saved: Thambi Cloud is used";
    }

    private void SaveKey(SecretKind kind, PasswordBox box)
    {
        var value = box.Password.Trim();
        box.Password = "";
        if (value.Length == 0) return;
        try { App.Host.Secrets.Write(kind, value); }
        catch (InvalidOperationException) { (kind == SecretKind.ThambiCloud ? CloudTokenState : AssemblyAIState).Text = "could not be saved"; return; }
        ShowKeyStates();
    }

    private void OnSaveAssemblyAI(object sender, RoutedEventArgs e) => SaveKey(SecretKind.AssemblyAI, AssemblyAIBox);

    private void OnSaveServer(object sender, RoutedEventArgs e)
    {
        var address = ServerBox.Text.Trim();
        if (ThambiCloud.AddressProblem(address) is { } problem) { ServerState.Text = problem; return; }
        App.Host.Settings.Update(s => s with { CloudServer = address });
        ShowKeyStates();
        ServerState.Text = "saved";
    }

    private void OnSaveCloudToken(object sender, RoutedEventArgs e)
    {
        var token = CloudTokenBox.Password.Trim();
        if (token.Length > 0 && !ThambiCloud.IsPlausibleToken(token))
        {
            CloudTokenBox.Password = "";
            CloudTokenState.Text = "that doesn't look like an access token (it starts with thb_)";
            return;
        }
        SaveKey(SecretKind.ThambiCloud, CloudTokenBox);
    }

    private void OnForgetCloudToken(object sender, RoutedEventArgs e)
    {
        App.Host.Secrets.Delete(SecretKind.ThambiCloud);
        ShowKeyStates();
    }

    private async void OnSignUp(object sender, RoutedEventArgs e)
    {
        var address = ServerBox.Text.Trim();
        SignUpButton.IsEnabled = false;
        SignUpState.Text = "signing up…";
        try
        {
            var problem = await App.Host.SignUpAsync(address, InviteBox.Text, UsernameBox.Text);
            SignUpState.Text = problem ?? "Signed up. Your access token is saved; you can ask now.";
            if (problem is null) InviteBox.Text = "";
        }
        finally { SignUpButton.IsEnabled = true; ShowKeyStates(); }
    }

    private void ShowNeverCapture()
    {
        NeverCaptureList.ItemsSource = App.Host.Settings.Current.NeverCaptureApps.ToList();
    }

    private void OnPrivateWindowsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Settings.Update(s => s with { LeaveOutPrivateWindows = PrivateWindowsToggle.IsOn });
    }

    private void OnAddNeverCapture(object sender, RoutedEventArgs e)
    {
        var name = (NeverCaptureBox.Text ?? NeverCaptureBox.SelectedItem as string ?? "").Trim();
        if (Thambi.Core.Privacy.ScreenPrivacy.NormalizedAppName(name) is not { } app) return;
        App.Host.Settings.Update(s => s with { NeverCaptureApps = [.. s.NeverCaptureApps, app] });
        NeverCaptureBox.Text = "";
        ShowNeverCapture();
    }

    private void OnRemoveNeverCapture(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string app) return;
        App.Host.Settings.Update(s => s with { NeverCaptureApps = s.NeverCaptureApps.Where(a => a != app).ToList() });
        ShowNeverCapture();
    }

    private async void OnEraseEverything(object sender, RoutedEventArgs e)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Erase everything Thambi keeps on this PC?",
            Content = "This deletes your library, notes, flashcards, plans, friends and messages, settings, your access token, keys and your chat key, and removes you from online friends. Your own files (PDFs, slides) are not touched. This can't be undone. Thambi closes afterwards.",
            PrimaryButtonText = "Erase everything",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
        if (await App.Host.EraseEverythingAsync(evenIfOffline: false)) return;
        var offline = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Can't reach the Thambi server",
            Content = "Your online friends profile (your name, friend list and any messages waiting for you) would stay on the server, and without your access token you couldn't remove it later. Try again when you are online, or ask whoever runs your Thambi server to remove it.",
            PrimaryButtonText = "Erase this PC anyway",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await offline.ShowAsync() == ContentDialogResult.Primary) await App.Host.EraseEverythingAsync(evenIfOffline: true);
    }

    private void OnRemoveAssemblyAI(object sender, RoutedEventArgs e)
    {
        App.Host.Secrets.Delete(SecretKind.AssemblyAI);
        ShowKeyStates();
    }

    private void OnOnDeviceToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Host.Settings.Update(s => s with { QuestionSpeechOnDevice = OnDeviceToggle.IsOn });
    }

    private void OnShortcutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ShortcutBox.SelectedIndex < 0) return;
        var option = PushToTalkShortcut.MenuOrder[ShortcutBox.SelectedIndex];
        App.Host.Settings.Update(s => s with { Shortcut = option });
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModeButtons.SelectedIndex < 0) return;
        var mode = Modes[ModeButtons.SelectedIndex];
        ModeExplanation.Text = mode.Explanation();
        if (_loading) return;
        App.Host.Settings.Update(s => s with { StudyMode = mode });
    }

    private void OnModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ModelBox.SelectedIndex < 0) return;
        var id = Models[ModelBox.SelectedIndex].Id;
        App.Host.Settings.Update(s => s with { SelectedModel = id });
    }

    private void OnSpeedChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (SpeedText is not null) SpeedText.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture) + "×";
        if (_loading) return;
        App.Host.Settings.Update(s => s with { VoiceSpeed = e.NewValue });
    }

    private void OnBuddyToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Host.Settings.Update(s => s with { ShowBuddy = BuddyToggle.IsOn });
    }

    private void OnDrawToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Settings.Update(s => s with { DrawWhileTalking = DrawToggle.IsOn });
    }

    private void OnCaptionsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Settings.Update(s => s with { CaptionsEnabled = CaptionsToggle.IsOn });
    }

    private void OnDictationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DictationBox.SelectedIndex < 0) return;
        var option = DictationShortcut.MenuOrder[DictationBox.SelectedIndex];
        App.Host.Settings.Update(s => s with { DictationShortcut = option });
    }

    private void OnCleanupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CleanupBox.SelectedIndex < 0) return;
        var mode = Cleanups[CleanupBox.SelectedIndex].Mode;
        App.Host.Settings.Update(s => s with { DictationCleanup = mode });
    }

    private void OnControlToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Settings.Update(s => s with { ControlEnabled = ControlToggle.IsOn });
    }

    private void OnControlApprovalChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ControlApprovalBox.SelectedIndex < 0) return;
        var mode = Approvals[ControlApprovalBox.SelectedIndex].Mode;
        App.Host.Settings.Update(s => s with { ControlApprovalMode = mode });
    }

    private void OnControlLongToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Settings.Update(s => s with { ControlLongTasks = ControlLongToggle.IsOn });
    }

    private void OnControlStepsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Settings.Update(s => s with { ControlStepsVisible = ControlStepsToggle.IsOn });
    }

    private static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    private void OnEditMemory(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("notepad.exe", $"\"{App.Host.Paths.MemoryFile}\"") { UseShellExecute = false });
    private void OnEditDictionary(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("notepad.exe", $"\"{App.Host.Paths.DictionaryFile}\"") { UseShellExecute = false });
    private void OnOpenFolder(object sender, RoutedEventArgs e) => Open(App.Host.Paths.Root);

    private void OnFriendsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Friends.SetEnabled(FriendsToggle.IsOn);
    }
}
