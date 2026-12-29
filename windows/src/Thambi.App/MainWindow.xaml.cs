using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Thambi.App.Pages;
using Thambi.Platform.Windows.Hosting;

namespace Thambi.App;

/// <summary>The study window: Ask, Library, Notes, Practice, Exam plan, Friends, Settings. Closing it hides it to the tray.</summary>
public sealed partial class MainWindow : Window
{
    private bool _closingForReal;

    public MainWindow(ThambiHost host)
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Thambi.ico"));
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(980, 720));
        AppWindow.Closing += OnClosing;
        AppWindow.Changed += (window, _) =>
        {
            if (window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }
                && ContentFrame.Content is VoicePage voice) voice.EndSession();
        };

        if (host.StartupProblem is { } problem) ShowNotice(problem);

        Navigation.SelectedItem = AskItem;
    }

    // The frame recreates pages on navigation. Keep edits in memory until the window exits.
    internal Thambi.Services.Rendering.StudyBoard Board { get; } = new();
    internal string NotesDraft { get; set; } = "";

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (ContentFrame.Content is VoicePage voice) voice.EndSession();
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

    public void ShowBrowserResult(string text, bool setup)
    {
        ShowAndFocus(false);
        Navigation.SelectedItem = setup ? SettingsItem : AskItem;
        if (setup) ShowNotice(text);
        else if (ContentFrame.Content is AskPage page) page.ShowBrowserAnswer(text);
    }

    public void ShowNotes(string notes)
    {
        NotesDraft = notes;
        if (ContentFrame.Content is NotesPage page) page.Refresh();
        else ShowNotice("Thambi wrote notes for you. Open Notes to see them.");
    }

    public void ShowHeardQuestion(string text)
    {
        if (ContentFrame.Content is AskPage page) page.ShowHeardQuestion(text);
    }

    public void ShowNotice(string text)
    {
        NoticeBar.Message = text;
        NoticeBar.IsOpen = true;
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = (args.SelectedItem as NavigationViewItem)?.Tag switch
        {
            "voice" => typeof(VoicePage),
            "library" => typeof(LibraryPage),
            "notes" => typeof(NotesPage),
            "board" => typeof(BoardPage),
            "practice" => typeof(PracticePage),
            "plan" => typeof(PlanPage),
            "friends" => typeof(FriendsPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(AskPage),
        };
        if (ContentFrame.CurrentSourcePageType == page) return;
        NavigationTransitionInfo transition = new global::Windows.UI.ViewManagement.UISettings().AnimationsEnabled
            ? new EntranceNavigationTransitionInfo()
            : new SuppressNavigationTransitionInfo();
        ContentFrame.Navigate(page, this, transition);
        ContentFrame.BackStack.Clear();
    }
}
