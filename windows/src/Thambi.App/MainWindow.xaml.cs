using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Thambi.App.Pages;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Privacy;
using Thambi.Core.Sync;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.Hosting;

namespace Thambi.App;

/// <summary>The study window: Today, Ask, Library, Notes, Practice, Exam plan, Skills, Friends, Usage, Settings. Closing it hides it to the tray.</summary>
public sealed partial class MainWindow : Window
{
    private readonly ThambiHost _host;
    private bool _closingForReal;

    public MainWindow(ThambiHost host)
    {
        _host = host;
        // Set first: the first page is made below, and pages may use App.Main.
        App.Main = this;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Thambi.ico"));
        FirstSize(AppWindow, 980, 720);
        AppWindow.Closing += OnClosing;
        StartNotes();
        StartExtras();

        ShowAppearance();
        // Changed comes from any thread.
        host.Settings.Changed += _ => DispatcherQueue.TryEnqueue(ShowAppearance);
        // What was changed on the phone meanwhile.
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) host.PhoneSync.Sync(PhoneSyncReason.Window);
        };

        if (host.StartupProblem is { } problem) ShowNotice(problem);
        var opening = WelcomePath.AtStart(host.Settings.Current.WelcomeStep, host.Settings.Current.AcceptedLegalVersion);
        // Behind the welcome there is no page yet: the first one is made when that closes.
        if (opening == WelcomePath.Opening.None) ShowFirstPage();
        else ShowFront(opening);
    }

    private void ShowFirstPage()
    {
        if (!_host.IsCloudReady && !NoticeBar.IsOpen) ShowNotice("Sign in to Thambi in Settings to start asking.");
        Navigation.SelectedItem = TodayItem;
    }

    private ThambiAppearance? _appearance;

    /// <summary>Light, dark or as Windows is set, with the buttons in the title bar.</summary>
    private void ShowAppearance()
    {
        var appearance = _host.Settings.Current.Appearance;
        if (_appearance == appearance) return;
        _appearance = appearance;
        (Root.RequestedTheme, AppWindow.TitleBar.PreferredTheme) = ThemesOf(appearance);
    }

    /// <summary>The same for the notes box.</summary>
    internal static (ElementTheme Page, TitleBarTheme TitleBar) ThemesOf(ThambiAppearance appearance) => appearance switch
    {
        ThambiAppearance.Light => (ElementTheme.Light, TitleBarTheme.Light),
        ThambiAppearance.Dark => (ElementTheme.Dark, TitleBarTheme.Dark),
        _ => (ElementTheme.Default, TitleBarTheme.UseDefaultAppMode),
    };

    /// <summary>
    /// The size a window opens with. AppWindow counts in pixels of the screen, so at 150 % a window that
    /// isn't scaled opens with two thirds of the room its page needs.
    /// </summary>
    internal static void FirstSize(AppWindow window, double width, double height)
    {
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
        var scale = Monitors.At(new PointD(area.X + area.Width / 2.0, area.Y + area.Height / 2.0))?.Scale ?? 1;
        var (wide, high) = (Math.Min((int)(width * scale), area.Width), Math.Min((int)(height * scale), area.Height));
        // Windows chose the place before it knew the size.
        var left = Math.Clamp(window.Position.X, area.X, area.X + area.Width - wide);
        var top = Math.Clamp(window.Position.Y, area.Y, area.Y + area.Height - high);
        window.MoveAndResize(new global::Windows.Graphics.RectInt32(left, top, wide, high));
    }

    // ---- The welcome and the agreement, in front of the pages ----

    /// <param name="what">A <see cref="WelcomePath.Opening"/>, or the step to begin at.</param>
    private void ShowFront(object what)
    {
        Palette.Close();
        FrontFrame.Navigate(typeof(WelcomePage), what);
        FrontFrame.BackStack.Clear();
        FrontFrame.Visibility = Visibility.Visible;
        Navigation.Visibility = Visibility.Collapsed;
    }

    /// <summary>"Show the welcome again" in Settings: from the beginning.</summary>
    public void ShowWelcome() => ShowFront(WelcomeStep.About);

    /// <summary>To the pages, unless the privacy policy still has to be agreed to: then nothing else can be reached.</summary>
    /// <returns>Whether the pages are there now.</returns>
    public bool CloseWelcome()
    {
        if (!_host.HasAgreed) return false;
        if (FrontFrame.Visibility == Visibility.Collapsed) return true;
        FrontFrame.Content = null;
        FrontFrame.Visibility = Visibility.Collapsed;
        Navigation.Visibility = Visibility.Visible;
        if (Navigation.SelectedItem is null) ShowFirstPage();
        return true;
    }

    // ---- Revisions and concept maps ----

    private void StartExtras()
    {
        ExtrasBar.ReadingBegan += note =>
        {
            // Started from the library: the text comes with the voice. On another page, and while the
            // student works in another program, it stays out of the way.
            if (_isActive && FrontFrame.Visibility == Visibility.Collapsed && ContentFrame.Content is LibraryPage) ShowTextOf(note);
        };
        ExtrasBar.TextWanted += ShowTextOf;
        ContentFrame.Navigated += (_, _) => ExtrasBar.PageChanged(isNotes: ContentFrame.Content is NotesPage);
    }

    private void ShowTextOf(Guid note)
    {
        if (_host.Library.NoteFile(note) is { } path) Open("notes", new OpenNote(path));
    }

    // ---- Search ----

    /// <summary>The places in the list, for the search.</summary>
    public IReadOnlyList<(string Title, string Tag)> Places =>
        Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>()
            .Select(item => (Title: item.Content as string ?? "", Tag: item.Tag as string ?? ""))
            .Where(place => place.Tag != "search").ToArray();

    private void OnSearchShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (Palette.IsOpen) Palette.Close();
        else OpenSearch();
    }

    private void OpenSearch()
    {
        if (FrontFrame.Visibility == Visibility.Visible) return;
        // It would open under a question that waits for an answer.
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(popup => popup.Child is ContentDialog)) return;
        Palette.Open();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closingForReal) return;
        // Thambi keeps listening for the shortcut from the tray.
        args.Cancel = true;
        // The microphone check does not go on where nobody sees it.
        (FrontFrame.Content as WelcomePage)?.Rest();
        // Nor does explaining by voice. What was said until now is kept.
        if (_host.Voice.IsListening) _ = _host.Voice.StopAsync();
        _ = SaveNotesAsync();
        // Its controls are in this window.
        _host.Revisions.SetWindowOpen(false);
        sender.Hide();
        RestSoon();
    }

    private void ShowWindow()
    {
        AppWindow.Show();
        Activate();
        _host.Revisions.SetWindowOpen(true);
    }

    public void CloseForReal()
    {
        _closingForReal = true;
        Close();
    }

    /// <param name="typedQuestion">Ctrl + Alt + T: go to Ask with the question box focused.</param>
    public void ShowAndFocus(bool typedQuestion)
    {
        EndRest();
        ShowWindow();
        if (typedQuestion && CloseWelcome())
        {
            Palette.Close();
            Navigation.SelectedItem = AskItem;
            // Ask may be chosen already, with a source or a lecture in front of it.
            GoTo("ask");
            (ContentFrame.Content as AskPage)?.FocusQuestionBox();
        }
    }

    public void ShowHeardQuestion(string text)
    {
        if (FrontFrame.Content is WelcomePage welcome) welcome.ShowHeardQuestion(text);
        else if (ContentFrame.Content is AskPage page) page.ShowHeardQuestion(text);
        else if (_restingPage == typeof(AskPage)) _heardQuestion = text;
    }

    /// <summary>"Set up in Friends" on the "What leaves this PC" page.</summary>
    public void OpenFriends()
    {
        Navigation.SelectedItem = Navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => item.Tag as string == "friends");
        // Friends may be chosen already, with that page in front of it.
        GoTo("friends");
    }

    public void ShowNotice(string text)
    {
        // The page about private mode says this itself.
        if (ContentFrame.Content is WhatLeavesPage && text == _host.PrivateMode.Notice) return;
        NoticeBar.Message = text;
        NoticeBar.IsOpen = true;
    }

    private string? _questionProblem;

    /// <summary>Why a question got no answer. Null: there is a newer question, so that is over. Any other
    /// notice stays.</summary>
    public void ShowQuestionProblem(string? text)
    {
        if (text is not null) ShowNotice(text);
        else if (_questionProblem is not null && NoticeBar.Message == _questionProblem) NoticeBar.IsOpen = false;
        _questionProblem = text;
    }

    /// <summary>
    /// Goes to a page and hands it what to show (see <see cref="IShowsRequest"/>). The tags are the
    /// ones in the list, and "source", "lecture" and "leaves", which are opened from other pages.
    /// </summary>
    public void Open(string tag, object? what = null)
    {
        EndRest();
        ShowWindow();
        if (!CloseWelcome()) return;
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
        EndRest();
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
            "leaves" => typeof(WhatLeavesPage),
            _ => typeof(AskPage),
        };
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page, this);
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args) =>
        GoTo((args.SelectedItem as NavigationViewItem)?.Tag as string);

    /// <summary>A click on the place that is already chosen raises no selection change, but the
    /// frame may be showing a source or a lecture opened from there.</summary>
    private void OnNavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        var tag = args.InvokedItemContainer?.Tag as string;
        if (tag == "search") OpenSearch();
        else GoTo(tag);
    }
}
