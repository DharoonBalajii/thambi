using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Thambi.App.Controls;
using Thambi.Core.Cloud;
using Thambi.Core.Sync;
using Thambi.Services.Cloud;

namespace Thambi.App.Pages;

/// <summary>
/// Connect phone (the Mac's ConnectPhoneWindow): a single-use pairing code as a QR code and as
/// text with a 5-minute countdown, a check every 3 seconds that says when the phone joined, and the
/// phones on this account with Remove. Under them "Send to my phone" (<see cref="PhoneSyncPanel"/>).
/// Built in code, like <see cref="OnlineFriendsPanel"/>. Only one ContentDialog can be open at a time in
/// WinUI, so Remove asks in a flyout.
/// </summary>
public static class ConnectPhoneDialog
{
    private static Style Hint => (Style)Application.Current.Resources["ThambiHintStyle"];
    private static Style Section => (Style)Application.Current.Resources["ThambiSectionTitleStyle"];
    private static Style Primary => (Style)Application.Current.Resources["ThambiPrimaryButtonStyle"];
    private static FontFamily Mono => (FontFamily)Application.Current.Resources["ThambiMonoFont"];
    private static Style Good => (Style)Application.Current.Resources["ThambiGoodTitleStyle"];
    private static Style Problem => (Style)Application.Current.Resources["ThambiProblemTextStyle"];

    /// <param name="page">The page it was opened from.</param>
    public static async Task ShowAsync(FrameworkElement page)
    {
        var view = new View();
        var dialog = new ContentDialog
        {
            Title = "Connect your phone",
            Content = view.Root,
            CloseButtonText = "Done",
            DefaultButton = ContentDialogButton.Close,
        };
        // A question in it has its own buttons, and Enter must not mean "Done" then.
        view.AskingChanged += isAsking => dialog.DefaultButton = isAsking ? ContentDialogButton.None : ContentDialogButton.Close;
        dialog.Opened += (_, _) => view.Start();
        try { await PageDialog.ShowAsync(page, dialog); }
        finally { view.Stop(); }
    }

    private sealed class View
    {
        /// <summary>It is taller than a small window, so it moves. The room on the right is for the scroll bar.</summary>
        public readonly ScrollViewer Root = new() { MinWidth = 420, Padding = new Thickness(0, 0, 16, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        /// <summary>Everything about the code and the phones.</summary>
        private readonly StackPanel _pairing = new() { Spacing = 12 };
        private readonly PhoneSyncPanel _sending = new() { Margin = new Thickness(0, 12, 0, 0) };
        private readonly Border _qrBox = new()
        {
            Width = 214, Height = 214, CornerRadius = new CornerRadius(12),
            // Always white, in light and dark mode, so every phone camera reads it.
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
        };
        private readonly Image _qr = new() { Width = 198, Height = 198, Stretch = Stretch.Uniform };
        private readonly StackPanel _right = new() { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _code = new() { FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, IsTextSelectionEnabled = true };
        private readonly TextBlock _countdown = new();
        private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        private readonly StackPanel _phones = new() { Spacing = 6 };
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private ThambiPhone.PairCode? _pairCode;
        private ThambiPhone.Device? _joined;
        private IReadOnlyList<ThambiPhone.Device> _devices = [];
        private bool _busy, _isStopped, _isAsking;
        private int _tick;

        /// <summary>"Send to my phone" asks something, or has its answer.</summary>
        public event Action<bool>? AskingChanged;

        private static string Server => App.Host.CloudServer;

        public View()
        {
            _code.FontFamily = Mono;
            _countdown.Style = Hint;
            _countdown.FontFamily = Mono;
            _problem.Style = Problem;
            _qrBox.Child = _qr;
            AutomationProperties.SetName(_qr, "The code to scan with your phone");

            _pairing.Children.Add(new TextBlock { Text = "Your exams, reminders and the notes Thambi writes here, on your phone too.", Style = Hint, TextWrapping = TextWrapping.Wrap });
            var row = new Grid { ColumnSpacing = 20 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(_qrBox);
            Grid.SetColumn(_right, 1);
            row.Children.Add(_right);
            _pairing.Children.Add(row);
            _pairing.Children.Add(_problem);
            _pairing.Children.Add(_phones);
            _pairing.Children.Add(new TextBlock { Text = "The code works once, for 5 minutes. Each phone gets its own pass, so this PC stays signed in.", Style = Hint, TextWrapping = TextWrapping.Wrap });
            var all = new StackPanel();
            all.Children.Add(_pairing);
            all.Children.Add(_sending);
            Root.Content = all;
            _timer.Tick += (_, _) => OnTick();
            _sending.Refreshed += OnSendingRefreshed;
        }

        public void Start()
        {
            ShowRight();
            App.Host.PhoneSync.Sync(PhoneSyncReason.Window);
            _ = StartAsync();
        }

        public void Stop()
        {
            _isStopped = true;
            _timer.Stop();
        }

        /// <summary>A question of "Send to my phone" has the window for itself. After "Delete my account" there is nothing to connect a phone to.</summary>
        private void OnSendingRefreshed()
        {
            _pairing.Visibility = !_sending.IsAsking && App.Host.IsCloudReady ? Visibility.Visible : Visibility.Collapsed;
            if (_joined is not null) ShowRight();
            if (_isAsking == _sending.IsAsking) return;
            _isAsking = _sending.IsAsking;
            AskingChanged?.Invoke(_isAsking);
        }

        private async Task StartAsync()
        {
            await RefreshDevicesAsync();
            await MakeCodeAsync();
        }

        private async Task MakeCodeAsync()
        {
            if (_busy) return;
            _busy = true;
            _joined = null;
            ShowRight();
            var result = await PhoneDevices.MakePairCodeAsync(Server, App.Host.Secrets, gate: App.Host.Door);
            _busy = false;
            if (result.Value is { } code)
            {
                _pairCode = code;
                SetProblem(null);
                await ShowQrAsync(code.QrText);
                if (!_isStopped) _timer.Start();
            }
            else
            {
                _pairCode = null;
                SetProblem(result.Problem);
            }
            ShowRight();
        }

        private async Task ShowQrAsync(string text)
        {
            try
            {
                var png = PhoneDevices.QrPng(text);
                using var stream = new MemoryStream(png);
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                _qr.Source = bitmap;
            }
            catch (Exception) { _qr.Source = null; }   // the typed code still works
        }

        private void OnTick()
        {
            _tick++;
            if (_pairCode is not { } code || !App.Host.IsCloudReady) { _timer.Stop(); return; }
            var now = DateTimeOffset.UtcNow;
            if (code.ExpiresAt <= now) { _timer.Stop(); ShowRight(); return; }
            _countdown.Text = "Works for " + ThambiPhone.CountdownText(code.ExpiresAt, now);
            // Look for the new phone every 3 seconds while the code is still good.
            if (_tick % 3 == 0) _ = WatchForThePhoneAsync();
        }

        private async Task WatchForThePhoneAsync()
        {
            var before = _devices;
            await RefreshDevicesAsync();
            if (ThambiPhone.NewlyConnected(before, _devices).LastOrDefault() is { } joined)
            {
                // The code is used up now: the server deleted it.
                _joined = joined;
                _pairCode = null;
                _timer.Stop();
                ShowRight();
            }
        }

        private async Task RefreshDevicesAsync()
        {
            var result = await PhoneDevices.ListAsync(Server, App.Host.Secrets, gate: App.Host.Door);
            if (result.Value is { } list) { _devices = list; ShowPhones(); }
        }

        private void SetProblem(string? text)
        {
            _problem.Text = text ?? "";
            _problem.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ShowRight()
        {
            _right.Children.Clear();
            var expired = _pairCode is { } c && c.ExpiresAt <= DateTimeOffset.UtcNow;
            _qr.Visibility = _pairCode is not null && !expired ? Visibility.Visible : Visibility.Collapsed;

            if (_joined is { } joined)
            {
                _right.Children.Add(new TextBlock { Text = $"{joined.Name} is connected", Style = Good, TextWrapping = TextWrapping.Wrap });
                _right.Children.Add(new TextBlock
                {
                    Text = App.Host.PhoneSync.Status.IsOn ? "Your exams and notes will appear on it after the next sync." : "To see your notes and exams on it, turn on Send to my phone below.",
                    Style = Hint, TextWrapping = TextWrapping.Wrap,
                });
                _right.Children.Add(Button("Connect another phone", primary: false, () => _ = MakeCodeAsync()));
                return;
            }
            _right.Children.Add(new TextBlock { Text = "1  Open Thambi on your phone.", TextWrapping = TextWrapping.Wrap });
            _right.Children.Add(new TextBlock { Text = "2  Tap Scan the code and point it here.", TextWrapping = TextWrapping.Wrap });
            if (_pairCode is { } code)
            {
                _right.Children.Add(new TextBlock { Text = "Or type this code", Style = Hint });
                _code.Text = code.Code;
                _code.TextDecorations = expired ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None;
                _code.Opacity = expired ? 0.5 : 1;
                _right.Children.Add(_code);
                if (expired)
                {
                    _right.Children.Add(new TextBlock { Text = "This code has run out.", Style = Hint });
                    _right.Children.Add(Button("New code", primary: true, () => _ = MakeCodeAsync()));
                }
                else
                {
                    _countdown.Text = "Works for " + ThambiPhone.CountdownText(code.ExpiresAt, DateTimeOffset.UtcNow);
                    _right.Children.Add(_countdown);
                }
            }
            else if (_busy)
            {
                _right.Children.Add(new ProgressRing { IsActive = true, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left });
            }
            else
            {
                _right.Children.Add(Button("Show a code", primary: true, () => _ = MakeCodeAsync()));
            }
        }

        private void ShowPhones()
        {
            _phones.Children.Clear();
            if (_devices.Count == 0) return;
            _phones.Children.Add(new TextBlock { Text = "Phones on this account", Style = Section, Margin = new Thickness(0, 8, 0, 0) });
            var now = DateTimeOffset.UtcNow;
            foreach (var device in _devices)
            {
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = device.Name });
                text.Children.Add(new TextBlock { Text = ThambiPhone.LastSeenText(device.LastSeen, now) + (device.HasNotifications ? ", reminders on" : ", reminders off"), Style = Hint });
                row.Children.Add(text);
                var remove = new Button { Content = "Remove", VerticalAlignment = VerticalAlignment.Center };
                remove.Flyout = RemoveFlyout(device);
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                _phones.Children.Add(row);
            }
        }

        private Flyout RemoveFlyout(ThambiPhone.Device device)
        {
            var flyout = new Flyout();
            var panel = new StackPanel { Spacing = 8, MaxWidth = 280 };
            panel.Children.Add(new TextBlock { Text = $"Remove {device.Name}?", Style = Section });
            panel.Children.Add(new TextBlock { Text = "It is signed out of Thambi and stops getting reminders. Its copy of your notes is deleted the next time it opens.", Style = Hint, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(Button("Remove", primary: true, async () =>
            {
                flyout.Hide();
                var problem = await PhoneDevices.RemoveAsync(Server, device.Id, App.Host.Secrets, gate: App.Host.Door);
                SetProblem(problem);
                if (problem is null)
                {
                    _devices = _devices.Where(d => d.Id != device.Id).ToList();
                    if (_joined?.Id == device.Id) { _joined = null; ShowRight(); }
                    ShowPhones();
                }
            }));
            flyout.Content = panel;
            return flyout;
        }

        private static Button Button(string title, bool primary, Action onClick)
        {
            var button = new Button { Content = title };
            if (primary) button.Style = Primary;
            button.Click += (_, _) => onClick();
            return button;
        }
    }
}
