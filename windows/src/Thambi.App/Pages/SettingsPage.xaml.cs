using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Thambi.App.Controls;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Privacy;
using Thambi.Core.Sync;

namespace Thambi.App.Pages;

/// <summary>Thambi account, keys, shortcut, study mode, voice speed, privacy, memory files. Every change is saved at once.</summary>
public sealed partial class SettingsPage : Page
{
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
        PrivateWindowsToggle.IsOn = settings.LeaveOutPrivateWindows;
        CrashReportsToggle.IsOn = settings.CrashReportsEnabled;
        // The tray menu and the end of the hour change this one while the page is open.
        App.Host.Eye.Changed += OnScreenEyeChanged;
        Unloaded += (_, _) => App.Host.Eye.Changed -= OnScreenEyeChanged;
        ShowScreenEye();
        // Private mode changes some of these while the page is open.
        App.Host.PrivateMode.Changed += OnPrivateModeChanged;
        Unloaded += (_, _) => App.Host.PrivateMode.Changed -= OnPrivateModeChanged;
        OnDeviceText.Text = HearingOnDevice.ExplanationFor(App.Host.CanHearByItself, App.Host.HearsByItself) + " Typing by voice always works this way.";
        _ = FillOpenAppsAsync();
        ShowNeverCapture();
        ShowKeyStates();
        _ = ShowLimitsAsync();
        _loading = false;
    }

    private MainWindow? _window;

    protected override void OnNavigatedTo(NavigationEventArgs e) => _window = e.Parameter as MainWindow;

    private void OnWhatLeaves(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(WhatLeavesPage), _window);

    private void OnShowWelcome(object sender, RoutedEventArgs e) => App.Main.ShowWelcome();

    /// <summary>The switches private mode opens and closes, as they are now.</summary>
    private void OnPrivateModeChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        var settings = App.Host.Settings.Current;
        _loading = true;
        OnDeviceToggle.IsOn = settings.QuestionSpeechOnDevice;
        CleanupBox.SelectedIndex = Math.Max(0, Array.FindIndex(Cleanups, c => c.Mode == settings.DictationCleanup));
        CrashReportsToggle.IsOn = settings.CrashReportsEnabled;
        FriendsToggle.IsOn = settings.FriendsEnabled;
        _loading = false;
    });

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
        var name = App.Host.CloudAccountName;
        if (!_signingIn) AccountState.Text = name is not null ? $"Signed in as {name}." : hasToken ? "Ready to ask with your access token." : "Not signed in.";
        SignInButton.Visibility = name is null ? Visibility.Visible : Visibility.Collapsed;
        SignOutButton.Visibility = hasToken ? Visibility.Visible : Visibility.Collapsed;
        // Pairing a phone needs this PC's own sign-in (its access token).
        PhoneSection.Visibility = hasToken ? Visibility.Visible : Visibility.Collapsed;
        if (!hasToken) LimitsText.Visibility = Visibility.Collapsed;
#if DEBUG
        OwnSpeechKeyRow.Visibility = AssemblyAIState.Visibility = Visibility.Visible;
#endif
        AssemblyAIState.Text = App.Host.HasAssemblyAIKey ? "saved" : "not saved: Thambi Cloud is used";
    }

    private async void OnConnectPhone(object sender, RoutedEventArgs e)
    {
        ConnectPhoneButton.IsEnabled = false;
        try { await ConnectPhoneDialog.ShowAsync(this); }
        catch (Exception error) { App.Host.Log.Warn($"Connect phone could not open: {error.GetType().Name}"); }
        finally { ConnectPhoneButton.IsEnabled = true; }
        // The account can be deleted there, or another one signed in.
        ShowKeyStates();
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

    private void OnSaveCloudToken(object sender, RoutedEventArgs e)
    {
        var token = CloudTokenBox.Password.Trim();
        if (token.Length > 0 && !ThambiCloud.IsPlausibleToken(token))
        {
            CloudTokenBox.Password = "";
            CloudTokenState.Text = "that doesn't look like an access token (it starts with thb_)";
            return;
        }
        CloudTokenBox.Password = "";
        if (token.Length == 0) return;
        try { App.Host.SaveAccessToken(token); }
        catch (InvalidOperationException) { CloudTokenState.Text = "could not be saved"; return; }
        ShowKeyStates();
        _ = ShowLimitsAsync();
    }

    private void OnForgetCloudToken(object sender, RoutedEventArgs e)
    {
        App.Host.SignOut();
        ShowKeyStates();
    }

    private bool _signingIn;

    private void OnSignIn(object sender, RoutedEventArgs e) => _ = SignInAsync(null, null);

    private void OnSignInWithInvite(object sender, RoutedEventArgs e) => _ = SignInAsync(InviteBox.Text, UsernameBox.Text);

    /// <summary>Opens the sign-in page in the browser and waits for it to hand the sign-in back.</summary>
    private async Task SignInAsync(string? invite, string? username)
    {
        if (_signingIn) return;
        _signingIn = true;
        SignInButton.IsEnabled = InviteButton.IsEnabled = false;
        CancelSignInButton.Visibility = Visibility.Visible;
        AccountState.Text = "Finish in your browser, then come back here.";
        try
        {
            var reply = await App.Host.SignInAsync(invite, username);
            switch (reply)
            {
                case ThambiCloud.AccountReply.Connected connected:
                    InvitePanel.Visibility = Visibility.Collapsed;
                    InviteBox.Text = "";
                    AccountState.Text = connected.IsNewAccount ? $"Welcome, {connected.Name}. You can ask now." : $"Signed in as {connected.Name}.";
                    break;
                case ThambiCloud.AccountReply.NeedsInvite:
                    InvitePanel.Visibility = Visibility.Visible;
                    AccountState.Text = "This account is new to Thambi.";
                    break;
                case ThambiCloud.AccountReply.SignInAgain:
                    AccountState.Text = "That sign-in ended. Sign in again.";
                    break;
                case ThambiCloud.AccountReply.Problem problem:
                    AccountState.Text = problem.Message;
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            AccountState.Text = "Sign-in stopped.";
        }
        catch (Exception)
        {
            AccountState.Text = "Something went wrong signing in. Try again.";
        }
        finally
        {
            _signingIn = false;
            CancelSignInButton.Visibility = Visibility.Collapsed;
            SignInButton.IsEnabled = InviteButton.IsEnabled = true;
            var said = AccountState.Text;
            ShowKeyStates();
            AccountState.Text = said;
            _ = ShowLimitsAsync();
        }
    }

    private void OnCancelSignIn(object sender, RoutedEventArgs e) => App.Host.CancelSignIn();

    private void OnSignOut(object sender, RoutedEventArgs e)
    {
        App.Host.SignOut();
        InvitePanel.Visibility = Visibility.Collapsed;
        ShowKeyStates();
    }

    /// <summary>Today's limits under the account row, once the server says them.</summary>
    private async Task ShowLimitsAsync()
    {
        try
        {
            var limits = App.Host.IsCloudReady ? await App.Host.DailyLimitsAsync() : null;
            LimitsText.Text = limits is null ? "" : ThambiCloud.DailyLimitsText(limits);
            LimitsText.Visibility = limits is null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception) { LimitsText.Visibility = Visibility.Collapsed; }
    }

    private void ShowNeverCapture()
    {
        NeverCaptureList.ItemsSource = App.Host.Settings.Current.NeverCaptureApps.ToList();
    }

    /// <summary>True while the page itself moves the switch, which is not the student's click.</summary>
    private bool _showingScreenEye;

    private void OnScreenEyeChanged() => DispatcherQueue.TryEnqueue(ShowScreenEye);

    private void ShowScreenEye()
    {
        var state = App.Host.Eye.State;
        _showingScreenEye = true;
        ScreenEyeToggle.IsOn = state.IsOn;
        _showingScreenEye = false;
        ScreenEyeText.Text = state.IsOn
            ? "While this is off, Thambi takes no pictures of your screen and doesn't point at anything. It still answers from what you say. Only you can turn it back on."
            : ScreenEye.StatusText(ScreenEye.EndTime(state)) + ". You can still ask it questions.";
        ScreenEyeOtherButton.Content = state.End is null ? ScreenEye.OffForAnHourTitle : ScreenEye.OffUntilTurnedOnTitle;
        ScreenEyeOtherButton.Visibility = state.IsOn ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnScreenEyeToggled(object sender, RoutedEventArgs e)
    {
        // Only a click makes the page and the switch differ, so nothing else can get past this line.
        if (_loading || _showingScreenEye || ScreenEyeToggle.IsOn == App.Host.Eye.State.IsOn) return;
        if (ScreenEyeToggle.IsOn) App.Host.Eye.StudentTurnedOn();
        else App.Host.Eye.StudentTurnedOff(forAnHour: false);
    }

    private void OnScreenEyeOther(object sender, RoutedEventArgs e)
    {
        var state = App.Host.Eye.State;
        // It came on by itself just before the click: the page is about to show that.
        if (!state.IsOn) App.Host.Eye.StudentTurnedOff(forAnHour: state.End is null);
    }

    private void OnPrivateWindowsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.Settings.Update(s => s with { LeaveOutPrivateWindows = PrivateWindowsToggle.IsOn });
    }

    private void OnCrashReportsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.PrivateMode.Set(PrivateMode.Item.CrashReports, open: CrashReportsToggle.IsOn);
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
            Title = "Erase everything Thambi keeps on this PC?",
            Content = "This deletes your library, notes, flashcards, plans, friends and messages, settings, your access token, keys and your chat key, and removes you from online friends. Your own files (PDFs, slides) are not touched. This can't be undone. Thambi closes afterwards."
                + (App.Host.PhoneSync.Status.HasSent ? " " + PhoneSyncWords.ErasingKeeps : ""),
            PrimaryButtonText = "Erase everything",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await PageDialog.ShowAsync(this, confirm) != ContentDialogResult.Primary) return;
        if (await App.Host.EraseEverythingAsync(evenIfOffline: false)) return;
        var offline = new ContentDialog
        {
            Title = "Can't reach the Thambi server",
            Content = "Your online friends profile (your name, friend list and any messages waiting for you) would stay on the server, and without your access token you couldn't remove it later. Try again when you are online, or ask whoever runs your Thambi server to remove it.",
            PrimaryButtonText = "Erase this PC anyway",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await PageDialog.ShowAsync(this, offline) == ContentDialogResult.Primary) await App.Host.EraseEverythingAsync(evenIfOffline: true);
    }

    private void OnRemoveAssemblyAI(object sender, RoutedEventArgs e)
    {
        App.Host.Secrets.Delete(SecretKind.AssemblyAI);
        ShowKeyStates();
    }

    private void OnOnDeviceToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.PrivateMode.Set(PrivateMode.Item.CloudHearing, open: !OnDeviceToggle.IsOn);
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
        if (mode == DictationCleanupMode.Ai) App.Host.PrivateMode.Set(PrivateMode.Item.CloudTidying, open: true);
        else App.Host.Settings.Update(s => s with { DictationCleanup = mode });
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

    private static void Open(ProcessStartInfo what)
    {
        try { using var started = Process.Start(what); }
        catch (Exception error)
        {
            App.Host.Log.Warn($"Settings could not open a file: {error.GetType().Name}");
            App.Main.ShowNotice("Couldn't open it. Try again.");
        }
    }

    private void OnEditMemory(object sender, RoutedEventArgs e) => Open(new ProcessStartInfo("notepad.exe", $"\"{App.Host.Paths.MemoryFile}\"") { UseShellExecute = false });
    private void OnEditDictionary(object sender, RoutedEventArgs e) => Open(new ProcessStartInfo("notepad.exe", $"\"{App.Host.Paths.DictionaryFile}\"") { UseShellExecute = false });
    private void OnOpenFolder(object sender, RoutedEventArgs e) => Open(new ProcessStartInfo(App.Host.Paths.Root) { UseShellExecute = true });

    private void OnFriendsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.PrivateMode.Set(PrivateMode.Item.WifiFriends, open: FriendsToggle.IsOn);
    }
}
