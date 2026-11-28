using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.Core;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Routing;

namespace Thambi.App.Pages;

/// <summary>Keys, shortcut, study mode, model, voice speed, memory files. Every change is saved at once.</summary>
public sealed partial class SettingsPage : Page
{
    private static readonly (string Id, string Title)[] Models =
    [
        (ModelRouter.AutoModeIdentifier, "Auto (Haiku, Sonnet for hard questions)"),
        (ModelRouter.HaikuModelId, "Haiku 5.5 (fast, cheapest)"),
        (ModelRouter.SonnetModelId, "Sonnet 5.5 (best reasoning)"),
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
        ShowKeyStates();
        _loading = false;
    }

    private void ShowKeyStates()
    {
        // Whether a key is saved, never the key itself.
        OpenRouterState.Text = App.Host.HasOpenRouterKey ? "saved" : "not saved";
        AssemblyAIState.Text = App.Host.HasAssemblyAIKey ? "saved" : "not saved: Windows speech recognition is used";
    }

    private void SaveKey(SecretKind kind, PasswordBox box)
    {
        var value = box.Password.Trim();
        box.Password = "";
        if (value.Length == 0) return;
        try { App.Host.Secrets.Write(kind, value); }
        catch (InvalidOperationException) { (kind == SecretKind.OpenRouter ? OpenRouterState : AssemblyAIState).Text = "could not be saved"; return; }
        ShowKeyStates();
    }

    private void OnSaveOpenRouter(object sender, RoutedEventArgs e) => SaveKey(SecretKind.OpenRouter, OpenRouterBox);
    private void OnSaveAssemblyAI(object sender, RoutedEventArgs e) => SaveKey(SecretKind.AssemblyAI, AssemblyAIBox);

    private void OnRemoveOpenRouter(object sender, RoutedEventArgs e)
    {
        App.Host.Secrets.Delete(SecretKind.OpenRouter);
        ShowKeyStates();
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
