using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Pages;
using Thambi.Platform.Windows.Hosting;

namespace Thambi.App;

/// <summary>The study window: Ask, Library, Notes, Practice, Exam plan, Friends, Settings. Closing it hides it to the tray.</summary>
public sealed partial class MainWindow : Window
{
    private readonly ThambiHost _host;
    private bool _closingForReal;
    private readonly List<string> _notes = [];

    public MainWindow(ThambiHost host)
    {
        _host = host;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Thambi.ico"));
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(980, 720));
        AppWindow.Closing += OnClosing;

        if (host.StartupProblem is { } problem) ShowNotice(problem);
        else if (!host.HasOpenRouterKey) ShowNotice("Add your OpenRouter key in Settings to start asking.");

        Navigation.SelectedItem = host.HasOpenRouterKey ? AskItem : SettingsItem;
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

    public void ShowNotice(string text)
    {
        NoticeBar.Message = text;
        NoticeBar.IsOpen = true;
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = (args.SelectedItem as NavigationViewItem)?.Tag as string switch
        {
            "library" => typeof(LibraryPage),
            "notes" => typeof(NotesPage),
            "practice" => typeof(PracticePage),
            "plan" => typeof(PlanPage),
            "friends" => typeof(FriendsPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(AskPage),
        };
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page, this);
    }
}
