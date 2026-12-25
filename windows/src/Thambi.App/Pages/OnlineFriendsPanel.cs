using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Thambi.App.Controls;
using Thambi.Core.Chat;
using Thambi.Core.Privacy;
using Thambi.Services.Social;

namespace Thambi.App.Pages;

/// <summary>
/// Online friends on the Friends page (the Mac's OnlineFriendsView): a friend code, requests,
/// friends with who is online, and an end-to-end encrypted conversation with safety codes.
/// Built in code so the layout follows the store's state without a second XAML page.
/// </summary>
public sealed partial class OnlineFriendsPanel : UserControl
{
    private static OnlineFriendsStore Store => App.Host.OnlineFriends;
    private static Style Hint => (Style)Application.Current.Resources["ThambiHintStyle"];
    private static Style Section => (Style)Application.Current.Resources["ThambiSectionTitleStyle"];
    private static Style Primary => (Style)Application.Current.Resources["ThambiPrimaryButtonStyle"];
    private static FontFamily Mono => (FontFamily)Application.Current.Resources["ThambiMonoFont"];

    private readonly StackPanel _side = new() { Spacing = 10 };
    private readonly Grid _conversation = new() { RowSpacing = 8, Visibility = Visibility.Collapsed };
    private readonly InfoBar _notice = new() { IsClosable = true, Severity = InfoBarSeverity.Warning };
    private readonly TextBox _messageBox = new() { PlaceholderText = "Message", AcceptsReturn = false, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _counter = new();
    private readonly Button _send = new() { Content = "Send" };
    private readonly StackPanel _messages = new() { Spacing = 8 };
    private readonly ScrollViewer _messagesScroller = new();
    // Rebuilt only when what they show changes, so a text box never loses focus mid-typing.
    private readonly TextBlock _status = new();
    private readonly StackPanel _codeRow = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly TextBlock _addProblem = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _requests = new() { Spacing = 6 };
    private readonly StackPanel _friends = new() { Spacing = 6 };
    private readonly StackPanel _friendNames = new() { Spacing = 2 };
    private readonly Button _safety = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _banner = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private bool? _builtEnabled;
    private string? _builtFor;
    private string? _selected;

    public OnlineFriendsPanel()
    {
        var root = new Grid { ColumnSpacing = 24 };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sideScroller = new ScrollViewer { Content = _side };
        root.Children.Add(sideScroller);
        Grid.SetColumn(_conversation, 1);
        root.Children.Add(_conversation);
        Content = root;

        _counter.Style = Hint;
        _status.Style = Hint;
        _addProblem.Style = Hint;
        _safety.Click += async (_, _) =>
        {
            if (_selected is { } code && Store.Person(code) is { } friend) await ShowSafetyCodeAsync(friend);
        };
        _counter.Visibility = Visibility.Collapsed;
        _send.Style = Primary;
        _send.Click += (_, _) => Send();
        _messageBox.KeyDown += OnMessageKeyDown;
        _messageBox.TextChanged += (_, _) => UpdateCounter();
        _notice.Closed += (_, _) => _notice.IsOpen = false;
        _messagesScroller.Content = _messages;

        Loaded += (_, _) =>
        {
            // Loaded can come twice in a row.
            Store.Changed -= OnChanged;
            Store.Notice -= OnNotice;
            Store.Changed += OnChanged;
            Store.Notice += OnNotice;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            Store.Changed -= OnChanged;
            Store.Notice -= OnNotice;
        };
    }

    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void OnNotice(string text) => DispatcherQueue.TryEnqueue(() =>
    {
        _notice.Message = text;
        _notice.IsOpen = true;
    });

    // ---- The left column ----

    private void Refresh()
    {
        var enabled = Store.IsEnabled;
        if (_builtEnabled != enabled)
        {
            _builtEnabled = enabled;
            _side.Children.Clear();
            _side.Children.Add(_notice);
            if (enabled) BuildFriends();
            else BuildTurnOn();
        }
        if (enabled) UpdateFriends();
        ShowConversation();
    }

    private void BuildTurnOn()
    {
        _side.Children.Add(new TextBlock
        {
            Style = Hint,
            Text = "Chat with friends anywhere through your Thambi server. Messages are encrypted on this PC and only your friend can read them; the server sees who you talk to, never what you say.",
        });
        var name = new TextBox { Header = "Your name, as friends see it", Text = Store.Name, MaxLength = 40 };
        _side.Children.Add(name);
        var turnOn = new Button { Content = "Turn on online friends", Style = Primary, IsEnabled = Store.HasCloud };
        turnOn.Click += (_, _) =>
        {
            if (name.Text.Trim().Length == 0) { OnNotice("Type your name first."); return; }
            // Private mode ends first, or the door stays shut.
            App.Host.PrivateMode.Opened(PrivateMode.Item.OnlineFriends);
            Store.TurnOn(name.Text);
        };
        _side.Children.Add(turnOn);
        if (!Store.HasCloud) _side.Children.Add(new TextBlock { Style = Hint, Text = "Set up Thambi Cloud in Settings first." });
    }

    private void BuildFriends()
    {
        _side.Children.Add(_status);
        _side.Children.Add(new TextBlock { Text = "Your friend code", Style = Section });
        _side.Children.Add(_codeRow);
        _side.Children.Add(new TextBlock { Style = Hint, Text = "Give this code to a friend, or type theirs below." });

        var addRow = new Grid { ColumnSpacing = 8 };
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var addBox = new TextBox { PlaceholderText = "Friend code, like K7QM-2XPA", FontFamily = Mono, MaxLength = 12 };
        var add = new Button { Content = "Add" };
        Grid.SetColumn(add, 1);
        addRow.Children.Add(addBox);
        addRow.Children.Add(add);
        add.Click += async (_, _) =>
        {
            add.IsEnabled = false;
            var problem = await Store.AddFriendAsync(addBox.Text);
            add.IsEnabled = true;
            _addProblem.Text = problem ?? "";
            _addProblem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            if (problem is null) addBox.Text = "";
        };
        _side.Children.Add(addRow);
        _side.Children.Add(_addProblem);
        _side.Children.Add(_requests);
        _side.Children.Add(new TextBlock { Text = "Your friends", Style = Section });
        _side.Children.Add(_friends);

        _side.Children.Add(new TextBlock { Text = "You", Style = Section });
        var nameBox = new TextBox { Header = "Your name, as friends see it", Text = Store.Name, MaxLength = 40 };
        nameBox.LostFocus += (_, _) => Store.Rename(nameBox.Text);
        _side.Children.Add(nameBox);
        var showOnline = new ToggleSwitch { Header = "Show friends when I'm online", IsOn = Store.ShowOnline };
        showOnline.Toggled += (_, _) => Store.SetShowOnline(showOnline.IsOn);
        _side.Children.Add(showOnline);
        var off = new Button { Content = "Turn off" };
        off.Click += (_, _) => Store.TurnOff();
        var leave = new Button { Content = "Leave and delete" };
        leave.Click += async (_, _) => await LeaveAsync();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(off);
        buttons.Children.Add(leave);
        _side.Children.Add(buttons);
        _side.Children.Add(new TextBlock { Style = Hint, Text = "Turn off keeps your friends for later. Leave and delete removes you from the server and deletes your messages and chat key from this PC." });
    }

    private void UpdateFriends()
    {
        _status.Text = Store.Connection switch
        {
            OnlineConnection.Live => "Connected",
            OnlineConnection.Problem => Store.Problem ?? "Can't reach the server. Trying again.",
            _ => "Connecting",
        };

        var code = Store.Me?.Code;
        if (_codeRow.Tag as string != code)
        {
            _codeRow.Tag = code;
            _codeRow.Children.Clear();
            _codeRow.Children.Add(new TextBlock { Text = code ?? "Waiting for the server", FontFamily = Mono, FontSize = 20, VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true });
            if (code is not null)
            {
                var copy = new Button { Content = "Copy" };
                copy.Click += (_, _) => copy.Content = ClipboardCopy.Copy(code) ? "Copied" : "Try again";
                _codeRow.Children.Add(copy);
            }
        }

        _requests.Children.Clear();
        var incoming = Store.Incoming;
        var outgoing = Store.Outgoing;
        if (incoming.Count + outgoing.Count > 0) _requests.Children.Add(new TextBlock { Text = "Requests", Style = Section });
        foreach (var person in incoming)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = $"{person.Name} wants to be friends", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 150 });
            var accept = new Button { Content = "Accept", Style = Primary };
            accept.Click += async (_, _) => await Store.AnswerAsync(person.Code, true);
            var decline = new Button { Content = "Decline" };
            decline.Click += async (_, _) => await Store.AnswerAsync(person.Code, false);
            row.Children.Add(accept);
            row.Children.Add(decline);
            _requests.Children.Add(row);
        }
        foreach (var person in outgoing)
            _requests.Children.Add(new TextBlock { Style = Hint, Text = $"Waiting for {person.Name} ({person.Code}) to accept" });

        _friends.Children.Clear();
        var friends = Store.Friends;
        if (friends.Count == 0)
        {
            _friends.Children.Add(new TextBlock { Style = Hint, Text = "No friends yet. Swap codes with someone to begin." });
            return;
        }
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single };
        foreach (var friend in friends)
        {
            var item = new ListViewItem { Tag = friend.Code };
            var text = new StackPanel();
            var unread = Store.UnreadCount(friend.Code);
            text.Children.Add(new TextBlock { Text = unread > 0 ? $"{friend.Name} ({unread} new)" : friend.Name });
            text.Children.Add(new TextBlock { Text = OnlineChat.StatusLine(friend, DateTimeOffset.Now), Style = Hint });
            item.Content = text;
            list.Items.Add(item);
            if (friend.Code == _selected) list.SelectedItem = item;
        }
        list.SelectionChanged += (_, _) =>
        {
            _selected = (list.SelectedItem as ListViewItem)?.Tag as string;
            if (_selected is not null) Store.MarkRead(_selected);
            ShowConversation();
        };
        _friends.Children.Add(list);
    }

    private async Task LeaveAsync()
    {
        var confirm = new ContentDialog
        {
            Title = "Leave online friends?",
            Content = "Your profile, friend list and waiting messages are removed from the server, and your messages and chat key are deleted from this PC. This can't be undone.",
            PrimaryButtonText = "Leave and delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await PageDialog.ShowAsync(this, confirm) != ContentDialogResult.Primary) return;
        _selected = null;
        await Store.LeaveAndForgetAsync();
    }

    // ---- The conversation ----

    private void ShowConversation()
    {
        if (!Store.IsEnabled || _selected is not { } code || Store.Person(code) is not { State: "friend" } friend)
        {
            _conversation.Visibility = Visibility.Collapsed;
            _builtFor = null;
            return;
        }
        _conversation.Visibility = Visibility.Visible;
        if (_builtFor != code)
        {
            _builtFor = code;
            _messageBox.Text = "";
            BuildConversation(friend);
        }

        _friendNames.Children.Clear();
        _friendNames.Children.Add(new TextBlock { Text = friend.Name, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], FontSize = 18 });
        _friendNames.Children.Add(new TextBlock { Text = $"{friend.Code}, {OnlineChat.StatusLine(friend, DateTimeOffset.Now)}", Style = Hint });
        _safety.Content = Store.IsChecked(friend) ? "Safety code checked" : "Check safety code";
        _banner.Content = Store.KeyChanged(friend) ? new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = InfoBarSeverity.Warning,
            Title = $"{friend.Name}'s safety code changed",
            Message = "They may have reinstalled Thambi or moved to a new PC. Check the new code with them before sharing anything private.",
        } : null;

        var lines = Store.Conversation(friend.Code);
        var atBottom = _messagesScroller.VerticalOffset >= _messagesScroller.ScrollableHeight - 24;
        _messages.Children.Clear();
        foreach (var line in lines) _messages.Children.Add(Bubble(line));
        if (lines.Count == 0) _messages.Children.Add(new TextBlock { Style = Hint, Text = $"Say hello to {friend.Name}." });
        if (atBottom)
        {
            _messagesScroller.UpdateLayout();
            _messagesScroller.ChangeView(null, double.MaxValue, null);
        }
        Store.MarkRead(friend.Code);
    }

    private void BuildConversation(OnlineChat.Person friend)
    {
        _conversation.Children.Clear();
        _conversation.RowDefinitions.Clear();
        for (var i = 0; i < 5; i++) _conversation.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (_friendNames.Parent is Panel namesParent) namesParent.Children.Remove(_friendNames);
        header.Children.Add(_friendNames);
        if (_safety.Parent is Panel safetyParent) safetyParent.Children.Remove(_safety);
        Grid.SetColumn(_safety, 1);
        header.Children.Add(_safety);
        var remove = new Button { Content = "Remove friend", VerticalAlignment = VerticalAlignment.Center };
        var code = friend.Code;
        remove.Click += async (_, _) =>
        {
            if (Store.Person(code) is { } current) await RemoveAsync(current);
        };
        Grid.SetColumn(remove, 2);
        header.Children.Add(remove);
        _conversation.Children.Add(header);

        Grid.SetRow(_banner, 1);
        _conversation.Children.Add(_banner);
        Grid.SetRow(_messagesScroller, 2);
        _conversation.Children.Add(_messagesScroller);

        var compose = new Grid { ColumnSpacing = 8 };
        compose.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        compose.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (_messageBox.Parent is Panel boxParent) boxParent.Children.Remove(_messageBox);
        if (_send.Parent is Panel sendParent) sendParent.Children.Remove(_send);
        compose.Children.Add(_messageBox);
        Grid.SetColumn(_send, 1);
        compose.Children.Add(_send);
        Grid.SetRow(compose, 3);
        _conversation.Children.Add(compose);
        Grid.SetRow(_counter, 4);
        _conversation.Children.Add(_counter);
        UpdateCounter();
        _messagesScroller.ChangeView(null, double.MaxValue, null);
    }

    private UIElement Bubble(OnlineLine line)
    {
        var panel = new StackPanel { Spacing = 4, MaxWidth = 460 };
        if (line.State == OnlineLineState.Unreadable)
        {
            panel.Children.Add(new TextBlock { Text = "A message arrived that couldn't be opened. It may have been sealed for an old key.", Style = Hint });
        }
        else panel.Children.Add(new TextBlock { Text = line.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });

        var when = line.At.ToLocalTime().ToString("t");
        var state = line.State switch
        {
            OnlineLineState.Sending => $"{when}, sending",
            OnlineLineState.Sent => $"{when}, sent",
            OnlineLineState.Delivered => $"{when}, delivered",
            OnlineLineState.Failed => $"{when}, not sent",
            _ => when,
        };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        footer.Children.Add(new TextBlock { Text = state, Style = Hint, VerticalAlignment = VerticalAlignment.Center });
        if (line.State == OnlineLineState.Failed)
        {
            var retry = new HyperlinkButton { Content = "Try again", Padding = new Thickness(0) };
            retry.Click += (_, _) => Store.Retry(line.Id);
            footer.Children.Add(retry);
        }
        panel.Children.Add(footer);
        return new Border
        {
            Child = panel,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = line.IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Background = (Brush)Application.Current.Resources[line.IsMine ? "SubtleFillColorSecondaryBrush" : "CardBackgroundFillColorDefaultBrush"],
        };
    }

    private void UpdateCounter()
    {
        var count = OnlineChat.TextElements(_messageBox.Text.Trim());
        var over = count > OnlineChat.MaximumTextLength;
        _send.IsEnabled = count > 0 && !over;
        _counter.Visibility = count > OnlineChat.MaximumTextLength - 200 ? Visibility.Visible : Visibility.Collapsed;
        _counter.Text = over ? $"{count} of {OnlineChat.MaximumTextLength} characters. Make it shorter to send." : $"{count} of {OnlineChat.MaximumTextLength} characters";
    }

    private void Send()
    {
        if (_selected is not { } code || !_send.IsEnabled) return;
        // Kept in the box when it could not be sent, so nothing typed is lost.
        if (Store.Send(_messageBox.Text, code)) _messageBox.Text = "";
    }

    private void OnMessageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        Send();
    }

    private async Task ShowSafetyCodeAsync(OnlineChat.Person friend)
    {
        if (Store.SafetyCode(friend) is not { } safetyCode)
        {
            OnNotice("The safety code can't be shown right now. Try again in a moment.");
            return;
        }
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new TextBlock { Text = safetyCode, FontFamily = Mono, FontSize = 28, IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Center });
        body.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"{friend.Name} sees the same code on their screen. Compare them in person or on a call. If they match, nobody is in the middle of your chat.",
        });
        var dialog = new ContentDialog
        {
            Title = $"Safety code with {friend.Name}",
            Content = body,
            PrimaryButtonText = Store.IsChecked(friend) ? "" : "They match",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await PageDialog.ShowAsync(this, dialog) == ContentDialogResult.Primary) Store.MarkChecked(friend);
    }

    private async Task RemoveAsync(OnlineChat.Person friend)
    {
        var dialog = new ContentDialog
        {
            Title = $"Remove {friend.Name}?",
            Content = "Your messages with them are deleted from this PC.",
            PrimaryButtonText = "Remove",
            CloseButtonText = "Keep",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await PageDialog.ShowAsync(this, dialog) != ContentDialogResult.Primary) return;
        _selected = null;
        await Store.RemoveAsync(friend.Code);
    }
}
