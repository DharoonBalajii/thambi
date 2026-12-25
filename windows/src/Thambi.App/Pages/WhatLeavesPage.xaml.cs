using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Thambi.Core.Privacy;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Storage;

namespace Thambi.App.Pages;

/// <summary>
/// "What leaves this PC" (WhatLeavesPage.swift on the Mac): private mode, then one row for each
/// reason Thambi opens a connection, saying what is sent, to whom, and when that last happened. The
/// switches are the same settings that Settings and the Friends page change, never copies of them.
/// The reasons and their words are in NetworkDoor.cs.
/// </summary>
public sealed partial class WhatLeavesPage : Page
{
    /// <summary>The parts of a row that change. Which of the last three is there depends on the settings.</summary>
    private sealed record Row(NetworkDoor.Purpose Purpose, TextBlock Sentence, TextBlock Extra, TextBlock LastUsed,
        ToggleSwitch Switch, Button SetUp, TextBlock Reason);

    private readonly List<Row> _rows = [];
    /// <summary>"5 minutes ago" goes on counting while the page is open.</summary>
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(15) };
    private MainWindow? _window;
    /// <summary>True while the page itself sets the switches.</summary>
    private bool _loading;

    public WhatLeavesPage()
    {
        InitializeComponent();
        IntroductionText.Text = NetworkDoor.PageIntroduction;
        PrivateTitle.Text = PrivateMode.Title;
        PrivateExplanation.Text = PrivateMode.Explanation;
        PrivateStillWorks.Text = PrivateMode.StillWorks;
        PrivateScreen.Text = PrivateMode.ScreenStillSent;
        AutomationProperties.SetName(PrivateToggle, PrivateMode.Title);
        // There is no model that answers on the PC itself in Thambi for Windows.
        foreach (var purpose in NetworkDoor.Purposes)
            if (purpose != NetworkDoor.Purpose.LocalModel) AddRow(purpose);

        _clock.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            // Loaded can come twice in a row.
            Host.PrivateMode.Changed -= OnChanged;
            Host.Settings.Changed -= OnSettingsChanged;
            Host.PrivateMode.Changed += OnChanged;
            Host.Settings.Changed += OnSettingsChanged;
            _clock.Start();
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            Host.PrivateMode.Changed -= OnChanged;
            Host.Settings.Changed -= OnSettingsChanged;
            _clock.Stop();
        };
        Refresh();
        _ = ShowCloudFolderAsync();
    }

    private static ThambiHost Host => App.Host;
    private static Style Hint => (Style)Application.Current.Resources["ThambiHintStyle"];

    protected override void OnNavigatedTo(NavigationEventArgs e) => _window = e.Parameter as MainWindow;

    private void OnBack(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(SettingsPage), _window);

    // Raised on whichever thread made the change.
    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);
    private void OnSettingsChanged(ThambiSettings settings) => OnChanged();

    // ---- Private mode ----

    private void OnPrivateToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) Host.PrivateMode.SetOn(PrivateToggle.IsOn);
    }

    private void OnNoticeRead(InfoBar sender, object args) => Host.PrivateMode.DismissNotice();

    // ---- The rows ----

    private void AddRow(NetworkDoor.Purpose purpose)
    {
        var title = NetworkDoor.Title(purpose);
        var row = new Row(purpose, new TextBlock { Style = Hint }, new TextBlock { Style = Hint }, new TextBlock { Style = Hint },
            new ToggleSwitch(), new Button(), new TextBlock { Style = Hint });
        _rows.Add(row);

        var words = new StackPanel { Spacing = 4 };
        words.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        words.Children.Add(row.Sentence);
        words.Children.Add(row.Extra);
        words.Children.Add(row.LastUsed);

        // The one switch that keeps something here when it is on, so it says its own name.
        if (purpose == NetworkDoor.Purpose.Speech) row.Switch.Header = HearingOnDevice.Title;
        else AutomationProperties.SetName(row.Switch, title);
        row.Switch.Toggled += (_, _) =>
        {
            if (_loading || ItemFor(purpose) is not { } item) return;
            Host.PrivateMode.Set(item, open: item == PrivateMode.Item.CloudHearing ? !row.Switch.IsOn : row.Switch.IsOn);
        };
        row.Reason.Text = NetworkDoor.WithoutSwitch(purpose) ?? "";
        if (purpose == NetworkDoor.Purpose.Friends)
        {
            row.SetUp.Content = "Set up in Friends";
            row.SetUp.Click += (_, _) =>
            {
                Host.Settings.Update(s => s with { FriendsPageMode = "online" });
                _window?.OpenFriends();
            };
        }
        else if (purpose == NetworkDoor.Purpose.Phone)
        {
            row.SetUp.Content = "Connect phone";
            row.SetUp.Click += async (_, _) =>
            {
                row.SetUp.IsEnabled = false;
                try { await ConnectPhoneDialog.ShowAsync(this); }
                catch (Exception error) { Host.Log.Warn($"Connect phone could not open: {error.GetType().Name}"); }
                finally { row.SetUp.IsEnabled = true; }
                // The account can be deleted there.
                Refresh();
            };
        }

        var control = new StackPanel { Spacing = 6, Width = 190 };
        control.Children.Add(row.Switch);
        control.Children.Add(row.SetUp);
        control.Children.Add(row.Reason);

        var grid = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 12, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(control, 1);
        grid.Children.Add(words);
        grid.Children.Add(control);
        Rows.Children.Add(grid);
    }

    /// <summary>The switch a row has, if it has one.</summary>
    private static PrivateMode.Item? ItemFor(NetworkDoor.Purpose purpose) => purpose switch
    {
        NetworkDoor.Purpose.Speech => PrivateMode.Item.CloudHearing,
        NetworkDoor.Purpose.Friends => PrivateMode.Item.OnlineFriends,
        NetworkDoor.Purpose.LocalNetwork => PrivateMode.Item.WifiFriends,
        NetworkDoor.Purpose.CrashReports => PrivateMode.Item.CrashReports,
        NetworkDoor.Purpose.Phone => PrivateMode.Item.PhoneSync,
        _ => null,
    };

    /// <summary>Whether the switch can do something now. Online friends needs a name first, and
    /// sending to a phone is turned on where the student chooses what to send.</summary>
    private static bool ShowsSwitch(NetworkDoor.Purpose purpose) => purpose switch
    {
        NetworkDoor.Purpose.Speech or NetworkDoor.Purpose.LocalNetwork or NetworkDoor.Purpose.CrashReports => true,
        NetworkDoor.Purpose.Friends => Host.OnlineFriends.IsEnabled || (Host.OnlineFriends.Name.Length > 0 && Host.OnlineFriends.HasCloud),
        NetworkDoor.Purpose.Phone => Host.PrivateMode.IsOpen(PrivateMode.Item.PhoneSync),
        _ => false,
    };

    /// <summary>Something that is true only with the settings as they are now.</summary>
    private static string? ExtraSentence(NetworkDoor.Purpose purpose) => purpose switch
    {
        NetworkDoor.Purpose.Answers when Host.PrivateMode.IsOpen(PrivateMode.Item.CloudTidying) => "Words you type by voice go too, because Tidy up is set to AI.",
        NetworkDoor.Purpose.Speech => Host.PrivateMode.IsOpen(PrivateMode.Item.CloudHearing)
            ? HearingOnDevice.WhileOff(Host.CanHearByItself, Host.HearsByItself)
            : HearingOnDevice.WhileOn(Host.CanHearByItself, Host.HearsByItself, Host.PrivateMode.IsOn),
        _ => null,
    };

    private void Refresh()
    {
        _loading = true;
        PrivateToggle.IsOn = Host.PrivateMode.IsOn;
        PrivateScreen.Visibility = Shown(!Host.PrivateMode.Controls(PrivateMode.Item.ScreenEye));
        PrivateNotice.Message = Host.PrivateMode.Notice ?? "";
        PrivateNotice.IsOpen = Host.PrivateMode.Notice is not null;

        var now = DateTimeOffset.Now;
        foreach (var row in _rows)
        {
            row.Sentence.Text = NetworkDoor.Sentence(row.Purpose, sendsToPhone: Host.PrivateMode.IsOpen(PrivateMode.Item.PhoneSync));
            var extra = ExtraSentence(row.Purpose);
            row.Extra.Text = extra ?? "";
            row.Extra.Visibility = Shown(extra is not null);
            row.LastUsed.Text = NetworkDoor.LastUsedText(Host.NetworkUses.LastUsed(row.Purpose), now);

            var showsSwitch = ShowsSwitch(row.Purpose);
            row.Switch.Visibility = Shown(showsSwitch);
            if (ItemFor(row.Purpose) is { } item) row.Switch.IsOn = Host.PrivateMode.IsOpen(item) != (item == PrivateMode.Item.CloudHearing);
            // Connecting a phone needs this PC's own sign-in, as in Settings.
            row.SetUp.Visibility = Shown(!showsSwitch && (row.Purpose == NetworkDoor.Purpose.Friends || (row.Purpose == NetworkDoor.Purpose.Phone && Host.IsCloudReady)));
            row.Reason.Visibility = Shown(!showsSwitch && row.Reason.Text.Length > 0);
        }
        _loading = false;
    }

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    // ---- The data folder ----

    private async Task ShowCloudFolderAsync()
    {
        var folder = Host.Paths.Root;
        if (await Task.Run(() => DataFolder.ServiceCopying(folder)) is not { } service) return;
        CloudFolderText.Text = CloudFolder.Warning(service);
        CloudFolderText.Visibility = Visibility.Visible;
    }
}
