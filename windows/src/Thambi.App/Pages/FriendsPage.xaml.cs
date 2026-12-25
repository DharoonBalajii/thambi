using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.App.Controls;
using Thambi.Core.Privacy;
using Thambi.Core.Social;
using Thambi.Services.Social;

namespace Thambi.App.Pages;

/// <summary>Turn friends on, accept requests, see who is studying, chat and share notes, drawings and cards.</summary>
public sealed partial class FriendsPage : Page
{
    private Guid? _selected;
    private bool _loading = true;

    public FriendsPage()
    {
        InitializeComponent();
        App.Host.Friends.Changed += OnChanged;
        Unloaded += (_, _) => App.Host.Friends.Changed -= OnChanged;
        EnabledToggle.IsOn = App.Host.Friends.IsEnabled;
        NameBox.Text = App.Host.Friends.Profile.Name;
        ModeBar.SelectedItem = App.Host.Settings.Current.FriendsPageMode == "wifi" ? WifiItem : OnlineItem;
        ShowMode();
        _loading = false;
        Refresh();
    }

    private static FriendsStore Store => App.Host.Friends;
    private static Style Hint => (Style)Application.Current.Resources["ThambiHintStyle"];

    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void OnModeChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        ShowMode();
        if (_loading) return;
        var mode = ModeBar.SelectedItem == WifiItem ? "wifi" : "online";
        App.Host.Settings.Update(s => s with { FriendsPageMode = mode });
    }

    /// <summary>Online friends (through the Thambi server) or friends on the same Wi-Fi (PC to PC).</summary>
    private void ShowMode()
    {
        var wifi = ModeBar.SelectedItem == WifiItem;
        WifiPanel.Visibility = wifi ? Visibility.Visible : Visibility.Collapsed;
        OnlinePanel.Visibility = wifi ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnEnabledToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) App.Host.PrivateMode.Set(PrivateMode.Item.WifiFriends, open: EnabledToggle.IsOn);
    }

    private void OnNameChanged(object sender, RoutedEventArgs e) => Store.SetName(NameBox.Text);

    private void Refresh()
    {
        var on = Store.IsEnabled;
        // Private mode, or another page, can switch it too.
        _loading = true;
        EnabledToggle.IsOn = on;
        _loading = false;
        NameBox.IsEnabled = true;

        if (Store.Invitation is { } invitation)
        {
            InvitationText.Text = $"{invitation.From.Name} invites you to focus{(invitation.Subject is null ? "" : $" on {invitation.Subject}")} for {invitation.Minutes} min.";
            InvitationText.Visibility = InvitationButtons.Visibility = Visibility.Visible;
        }
        else InvitationText.Visibility = InvitationButtons.Visibility = Visibility.Collapsed;

        RequestsList.Children.Clear();
        var requests = Store.IncomingRequests;
        RequestsTitle.Visibility = requests.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var request in requests)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = $"{request.Name} wants to be friends", VerticalAlignment = VerticalAlignment.Center });
            var accept = new Button { Content = "Accept", Style = (Style)Application.Current.Resources["ThambiPrimaryButtonStyle"] };
            accept.Click += (_, _) => Store.Answer(request, true);
            var decline = new Button { Content = "Decline" };
            decline.Click += (_, _) => Store.Answer(request, false);
            row.Children.Add(accept);
            row.Children.Add(decline);
            RequestsList.Children.Add(row);
        }

        var friends = Store.Friends;
        FriendsList.SelectionChanged -= OnFriendSelected;
        FriendsList.Items.Clear();
        foreach (var friend in friends)
        {
            var item = new ListViewItem { Tag = friend.Id };
            var text = new StackPanel();
            var unread = Store.UnreadCount(friend.Id);
            text.Children.Add(new TextBlock { Text = unread > 0 ? $"{friend.Name} ({unread} new)" : friend.Name });
            text.Children.Add(new TextBlock { Text = StatusLine(friend), Style = Hint });
            item.Content = text;
            FriendsList.Items.Add(item);
            if (friend.Id == _selected) FriendsList.SelectedItem = item;
        }
        FriendsList.SelectionChanged += OnFriendSelected;
        if (friends.Count == 0) FriendsList.Items.Add(new TextBlock { Text = on ? "No friends yet. Add someone nearby." : "Turn on Study with friends to begin.", Style = Hint, TextWrapping = TextWrapping.Wrap });

        NearbyList.Children.Clear();
        if (on)
        {
            var nearby = Store.NearbyStrangers;
            if (nearby.Count == 0) NearbyList.Children.Add(new TextBlock { Text = "Looking for people on this Wi-Fi who turned this on.", Style = Hint, TextWrapping = TextWrapping.Wrap });
            foreach (var person in nearby)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = person.Name, VerticalAlignment = VerticalAlignment.Center });
                var add = new Button { Content = Store.HasSentRequest(person.Id) ? "Asked" : "Add friend", IsEnabled = !Store.HasSentRequest(person.Id) };
                add.Click += (_, _) => Store.SendFriendRequest(person);
                row.Children.Add(add);
                NearbyList.Children.Add(row);
            }
        }

        ShowConversation();
    }

    private string StatusLine(StudyFriend friend) =>
        Store.IsOnline(friend) && friend.Status is { } status ? status.Line(DateTimeOffset.Now)
        : friend.LastSeen is { } seen ? $"Seen {StudySocial.AgoLabel(seen, DateTimeOffset.Now)}" : "Not seen yet";

    private void OnFriendSelected(object sender, SelectionChangedEventArgs e)
    {
        _selected = (FriendsList.SelectedItem as ListViewItem)?.Tag as Guid?;
        if (_selected is { } id) Store.MarkRead(id);
        ShowConversation();
    }

    private void ShowConversation()
    {
        if (_selected is not { } id || Store.Friend(id) is not { } friend)
        {
            ConversationPanel.Visibility = Visibility.Collapsed;
            return;
        }
        ConversationPanel.Visibility = Visibility.Visible;
        // It is being read, unless the window is closed or the online friends are in front.
        if (WifiPanel.Visibility == Visibility.Visible && App.Main.AppWindow.IsVisible) Store.MarkRead(id);
        FriendNameText.Text = friend.Name;
        FriendStatusText.Text = StatusLine(friend);
        ShareDrawingButton.IsEnabled = Store.LastDrawing is not null;
        MessagesList.Children.Clear();
        var me = Store.Profile.Id;
        foreach (var message in Store.Conversation(id)) MessagesList.Children.Add(Bubble(message, message.From == me));
        MessagesScroller.ChangeView(null, double.MaxValue, null);
    }

    private UIElement Bubble(StudyMessage message, bool mine)
    {
        var panel = new StackPanel { Spacing = 4, MaxWidth = 460, HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        if (message.Text.Length > 0) panel.Children.Add(new TextBlock { Text = message.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (message.Attachment is { } item)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = $"{item.KindTitle}: {item.DisplayTitle}", VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
            if (!mine)
            {
                var use = new Button
                {
                    Content = item switch { StudySharedItem.Note => "Save to Notes", StudySharedItem.Drawing => "Open", _ => "Add to my cards" },
                };
                use.Click += (_, _) =>
                {
                    switch (item)
                    {
                        case StudySharedItem.Note note: Store.SaveSharedNote(note.Title, note.Markdown); use.Content = "Saved"; break;
                        case StudySharedItem.Drawing drawing: Store.OpenSharedDrawing(drawing.Source); break;
                        case StudySharedItem.Cards cards: use.Content = $"Added {Store.AddSharedCards(cards.Subject, cards.List)}"; break;
                    }
                };
                row.Children.Add(use);
            }
            panel.Children.Add(row);
        }
        var when = message.SentAt.ToLocalTime().ToString("t");
        panel.Children.Add(new TextBlock { Text = mine ? $"{when}, {(message.IsDelivered ? "delivered" : "waiting")}" : when, Style = Hint });
        return new Border
        {
            Child = panel,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[mine ? "SubtleFillColorSecondaryBrush" : "CardBackgroundFillColorDefaultBrush"],
        };
    }

    private void OnSend(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } id) return;
        Store.Send(MessageBox.Text, id);
        MessageBox.Text = "";
    }

    private void OnMessageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        OnSend(sender, e);
    }

    private void OnStudyTogether(object sender, RoutedEventArgs e)
    {
        if (_selected is { } id) Store.InviteToStudy(id, App.Host.Library.Subjects.FirstOrDefault(), 25);
    }

    private async void OnShareCards(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } id) return;
        var subjects = App.Host.Practice.Cards().Select(c => c.Subject).Distinct().Order().ToArray();
        if (subjects.Length == 0) return;
        var box = new ComboBox { ItemsSource = subjects, SelectedIndex = 0, MinWidth = 240 };
        var dialog = new ContentDialog
        {
            Title = "Share flashcards", Content = box,
            PrimaryButtonText = "Share", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
        };
        if (await PageDialog.ShowAsync(this, dialog) != ContentDialogResult.Primary || box.SelectedItem is not string subject) return;
        var cards = App.Host.Practice.Cards(subject).Take(StudySocial.MaximumSharedCards).Select(c => new SharedCard(c.Front, c.Back)).ToArray();
        Store.Send("", id, new StudySharedItem.Cards(subject, cards));
    }

    private void OnShareDrawing(object sender, RoutedEventArgs e)
    {
        if (_selected is { } id && Store.LastDrawing is { } drawing) Store.Send("", id, new StudySharedItem.Drawing(drawing.Title, drawing.Source));
    }

    private async void OnRemoveFriend(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } id || Store.Friend(id) is not { } friend) return;
        var dialog = new ContentDialog
        {
            Title = $"Remove {friend.Name}?", Content = "Your messages with them are deleted from this PC.",
            PrimaryButtonText = "Remove", CloseButtonText = "Keep", DefaultButton = ContentDialogButton.Close,
        };
        if (await PageDialog.ShowAsync(this, dialog) != ContentDialogResult.Primary) return;
        _selected = null;
        Store.Remove(id);
    }

    private void OnJoin(object sender, RoutedEventArgs e) => Store.AcceptInvitation();
    private void OnDecline(object sender, RoutedEventArgs e) => Store.DeclineInvitation();
}
