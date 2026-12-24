using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Pages;
using Thambi.Platform.Windows.Hosting;

namespace Thambi.App;

/// <summary>The study window: Today, Ask, Library, Notes, Practice, Exam plan, Skills, Friends, Usage, Settings. Closing it hides it to the tray.</summary>
public sealed partial class MainWindow : Window
{
    private readonly ThambiHost _host;
    private bool _closingForReal;
    private readonly List<string> _notes = [];

    public MainWindow(ThambiHost host)
    {
        _host = host;
        // Set first: the first page is made below, and pages may use App.Main.
        App.Main = this;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Thambi.ico"));
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(980, 720));
        AppWindow.Closing += OnClosing;

        if (host.StartupProblem is { } problem) ShowNotice(problem);
        else if (!host.IsCloudReady) ShowNotice("Sign in to Thambi in Settings to start asking.");

        Navigation.SelectedItem = host.IsCloudReady ? AskItem : SettingsItem;
    }

    public IReadOnlyList<string> Notes => _notes;

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closingForReal) return;
        // Thambi keeps listening for the shortcut from the tray.
        args.Cancel = true;
        sender.Hide();
    }

    public void CloseForReal()
    {
        _closingForReal = true;
        Close();
    }

    /// <param name="typedQuestion">Ctrl + Alt + T: go to Ask with the question box focused.</param>
    public void ShowAndFocus(bool typedQuestion)
    {
        AppWindow.Show();
        Activate();
        if (typedQuestion)
        {
            Navigation.SelectedItem = AskItem;
            (ContentFrame.Content as AskPage)?.FocusQuestionBox();
        }
    }

    public void ShowNotes(string notes)
    {
        _notes.Insert(0, notes);
        if (ContentFrame.Content is NotesPage page) page.Refresh();
        else ShowNotice("Thambi wrote notes for you. Open Notes to see them.");
    }

    public void ShowHeardQuestion(string text)
    {
        if (ContentFrame.Content is AskPage page) page.ShowHeardQuestion(text);
    }

    /// <summary>"Set up in Friends" on the "What leaves this PC" page.</summary>
    public void OpenFriends() =>
        Navigation.SelectedItem = Navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => item.Tag as string == "friends");

    public void ShowNotice(string text)
    {
        // The page about private mode says this itself.
        if (ContentFrame.Content is WhatLeavesPage && text == _host.PrivateMode.Notice) return;
        NoticeBar.Message = text;
        NoticeBar.IsOpen = true;
    }

    /// <summary>
    /// Goes to a page and hands it what to show (see <see cref="IShowsRequest"/>). The tags are the
    /// ones in the list, and "source" and "lecture", which are opened from other pages.
    /// </summary>
    public void Open(string tag, object? what = null)
    {
        AppWindow.Show();
        Activate();
        var item = Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag as string == tag);
        if (item is not null) Navigation.SelectedItem = item;
        GoTo(tag);
        if (what is not null && ContentFrame.Content is IShowsRequest page) page.Show(what);
    }

    /// <summary>Back to the page before, for pages that are not in the list.</summary>
    public void GoBack()
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }

    private void GoTo(string? tag)
    {
        var page = tag switch
        {
            "today" => typeof(TodayPage),
            "library" => typeof(LibraryPage),
            "notes" => typeof(NotesPage),
            "practice" => typeof(PracticePage),
            "plan" => typeof(PlanPage),
            "skills" => typeof(SkillsPage),
            "friends" => typeof(FriendsPage),
            "usage" => typeof(UsagePage),
            "settings" => typeof(SettingsPage),
            "source" => typeof(SourcePage),
            "lecture" => typeof(LecturePage),
            _ => typeof(AskPage),
        };
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page, this);
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args) =>
        GoTo((args.SelectedItem as NavigationViewItem)?.Tag as string);

    /// <summary>A click on the place that is already chosen raises no selection change, but the
    /// frame may be showing a source or a lecture opened from there.</summary>
    private void OnNavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args) =>
        GoTo(args.InvokedItemContainer?.Tag as string);
}
