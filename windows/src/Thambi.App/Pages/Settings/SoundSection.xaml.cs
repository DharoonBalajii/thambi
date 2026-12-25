using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Core.Audio;
using Thambi.Platform.Windows.Audio;
using Thambi.Services.Storage;

namespace Thambi.App.Pages.SettingsSections;

/// <summary>
/// Settings: which microphone hears you, a test for it, and talking over an answer. The test is the
/// only thing here that opens the microphone. It closes with the test, with the page or window, and
/// by itself after a minute.
///
/// A control that is set here raises the same event as one the student changed, so each handler
/// first compares with what is saved.
/// </summary>
public sealed partial class SoundSection : UserControl
{
    private static readonly TimeSpan LongestTest = TimeSpan.FromMinutes(1);

    /// <summary>What each line of the list stands for, in the same order.</summary>
    private readonly List<(string Id, MicrophoneChoice Choice)> _lines = [];
    private readonly DispatcherQueueTimer _testTimer;
    private WasapiMicrophone? _test;
    private DateTimeOffset _testStarted;
    /// <summary>The same rules as the check in the welcome.</summary>
    private MicrophoneCheck _level = new();
    private int _look;

    public SoundSection()
    {
        InitializeComponent();
        _testTimer = DispatcherQueue.CreateTimer();
        _testTimer.Interval = TimeSpan.FromSeconds(1);
        _testTimer.Tick += OnTestTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Unsubscribe(); // Loaded can come twice in a row
        App.Host.Microphones.Changed += OnDevicesChanged;
        App.Host.PrivateMode.Changed += OnPrivateModeChanged;
        App.Main.AppWindow.Changed += OnWindowChanged;
        InterruptToggle.IsOn = App.Host.Settings.Current.InterruptByTalking;
        ShowMicrophones();
        ShowInterruptProblem();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unsubscribe();
        StopTest();
    }

    private void Unsubscribe()
    {
        App.Host.Microphones.Changed -= OnDevicesChanged;
        App.Host.PrivateMode.Changed -= OnPrivateModeChanged;
        App.Main.AppWindow.Changed -= OnWindowChanged;
    }

    /// <summary>Closing the window only hides it, and this page with it.</summary>
    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidVisibilityChange || sender.IsVisible) return;
        StopTest();
        TestExpander.IsExpanded = false;
    }

    private void OnDevicesChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!IsLoaded) return;
        ShowMicrophones();
        ShowInterruptProblem();
        // Perhaps the chosen one is back.
        RestartTest();
    });

    private void OnPrivateModeChanged() => DispatcherQueue.TryEnqueue(ShowInterruptProblem);

    // ---------------------------------------------------------------- which one

    private void ShowMicrophones()
    {
        var settings = App.Host.Settings.Current;
        var list = App.Host.Microphones.Current;
        _lines.Clear();
        MicrophoneBox.Items.Clear();
        foreach (var choice in MicrophoneRules.All) Add("", choice, choice.MenuTitle());
        foreach (var device in list.Devices) Add(device.Id, settings.MicrophoneChoice, device.Name);
        // Kept, so that it is used again when it is back. Its name is not saved anywhere.
        if (settings.MicrophoneId.Length > 0 && list.With(settings.MicrophoneId) is null)
            Add(settings.MicrophoneId, settings.MicrophoneChoice, "The one you chose (not connected)");
        MicrophoneBox.SelectedIndex = _lines.FindIndex(line => line == (settings.MicrophoneId, settings.MicrophoneChoice));
        InUseText.Text = list.InUse(settings.MicrophoneId, settings.MicrophoneChoice) is { } used
            ? $"In use: {used.Name}"
            : "No microphone was found. Connect one, and it appears here.";
    }

    private void Add(string id, MicrophoneChoice choice, string title)
    {
        _lines.Add((id, choice));
        // An item of its own for each: two microphones can have the same name.
        MicrophoneBox.Items.Add(new ComboBoxItem { Content = title });
    }

    private void OnMicrophoneChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = MicrophoneBox.SelectedIndex;
        if (index < 0 || index >= _lines.Count) return;
        var (id, choice) = _lines[index];
        var settings = App.Host.Settings.Current;
        if (id == settings.MicrophoneId && choice == settings.MicrophoneChoice) return;
        Save(s => s with { MicrophoneId = id, MicrophoneChoice = choice });
        // Not while the list is still telling of its change.
        DispatcherQueue.TryEnqueue(() =>
        {
            ShowMicrophones();
            ShowInterruptProblem();
            RestartTest();
        });
    }

    private static bool Save(Func<ThambiSettings, ThambiSettings> change)
    {
        try
        {
            App.Host.Settings.Update(change);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Main.ShowNotice("That could not be saved. Check that the disk is not full, then try again.");
            return false;
        }
    }

    // ---------------------------------------------------------------- the test

    private void OnTestOpened(Expander sender, ExpanderExpandingEventArgs args) => _ = StartTestAsync();

    private void OnTestClosed(Expander sender, ExpanderCollapsedEventArgs args) => StopTest();

    private void OnTestAgain(object sender, RoutedEventArgs e) => _ = StartTestAsync();

    private void RestartTest()
    {
        if (_test is null) return;
        StopTest();
        _ = StartTestAsync();
    }

    private async Task StartTestAsync()
    {
        if (_test is not null) return;
        var microphone = App.Host.NewMicrophone();
        _test = microphone;
        _level = new MicrophoneCheck();
        _testStarted = DateTimeOffset.Now;
        AllowButton.Visibility = AgainButton.Visibility = Visibility.Collapsed;
        Tell("Say something.");
        microphone.LevelChanged += OnLevel;
        try
        {
            // Opening a sound device can take a moment.
            await Task.Run(microphone.Start);
        }
        catch (Exception error)
        {
            if (!ReferenceEquals(_test, microphone)) return;
            StopTest();
            var isForbidden = error is UnauthorizedAccessException;
            Tell(isForbidden
                ? "Windows does not let Thambi use the microphone. Turn on microphone access, also for desktop apps, then test again."
                : "The microphone could not be opened. Check that it is connected, or choose another one.");
            AllowButton.Visibility = isForbidden ? Visibility.Visible : Visibility.Collapsed;
            AgainButton.Visibility = Visibility.Visible;
            return;
        }
        // The test was closed while the microphone was still opening.
        if (!ReferenceEquals(_test, microphone)) microphone.Dispose();
        else _testTimer.Start();
    }

    /// <summary>Under the bar, and once in Narrator's voice.</summary>
    private void Tell(string text)
    {
        if (TestText.Text == text) return;
        TestText.Text = text;
        Announcement.Say(TestExpander, text);
    }

    private void StopTest()
    {
        _testTimer.Stop();
        LevelBar.Value = 0;
        if (_test is not { } microphone) return;
        _test = null;
        microphone.LevelChanged -= OnLevel;
        // Away from the window: it may still be opening.
        _ = Task.Run(microphone.Dispose);
    }

    /// <summary>Raised on the microphone's own thread.</summary>
    private void OnLevel(double level) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_test is null) return;
        var hadHeard = _level.HasHeard;
        _level.Hear(level);
        LevelBar.Value = _level.Bar;
        if (!hadHeard && _level.HasHeard) Tell("Thambi hears you.");
    });

    private void OnTestTick(DispatcherQueueTimer sender, object args)
    {
        var passed = DateTimeOffset.Now - _testStarted;
        if (passed >= LongestTest)
        {
            StopTest();
            Tell("The microphone is closed again.");
            AgainButton.Visibility = Visibility.Visible;
        }
        else if (_level.NeedsHelp(passed))
        {
            Tell("Nothing heard yet. Check that the microphone is not muted, or choose another one.");
        }
    }

    private void OnOpenWindowsSettings(object sender, RoutedEventArgs e)
    {
        if (!App.Host.OpenMicrophoneSettings()) App.Main.ShowNotice("Open Windows Settings, then Privacy, then Microphone.");
    }

    // ---------------------------------------------------------------- talking over an answer

    private void OnInterruptToggled(object sender, RoutedEventArgs e)
    {
        var isOn = InterruptToggle.IsOn;
        if (isOn == App.Host.Settings.Current.InterruptByTalking) return;
        if (!Save(s => s with { InterruptByTalking = isOn })) InterruptToggle.IsOn = !isOn;
        ShowInterruptProblem();
    }

    private void ShowInterruptProblem() => _ = ShowInterruptProblemAsync();

    /// <summary>What is in the way of it on this PC, with the sound devices in use now.</summary>
    private async Task ShowInterruptProblemAsync()
    {
        var look = ++_look;
        string? problem = null;
        if (App.Host.Settings.Current.InterruptByTalking)
        {
            var sound = await App.Host.CheckInterruptByTalkingAsync();
            if (look != _look) return; // a newer look is on its way
            problem = BargeInRules.Problem(sound, App.Host.PrivateMode.IsOn);
        }
        if (problem is not null && problem != InterruptProblem.Text && InterruptToggle.FocusState != FocusState.Unfocused) Announcement.Say(InterruptToggle, problem);
        InterruptProblem.Text = problem ?? "";
        InterruptProblem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
