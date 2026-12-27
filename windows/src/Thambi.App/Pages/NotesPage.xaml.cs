using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Thambi.Core.Library;
using Windows.ApplicationModel.DataTransfer;

namespace Thambi.App.Pages;

/// <summary>The latest notes Thambi wrote; editable, copyable, and saved to the library as Markdown.</summary>
public sealed partial class NotesPage : Page
{
    private MainWindow? _window;

    public NotesPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _window = e.Parameter as MainWindow;
        Refresh();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        if (_window is not null) _window.NotesDraft = NotesBox.Text;
    }

    public void Refresh()
    {
        var mode = App.Host.Settings.StudyMode;
        ModeHint.Text = mode.MayWrite()
            ? "Notes Thambi writes when you ask it to. Edit them, copy them, or keep them in your library."
            : $"Study mode is {mode.Title()}: Thambi explains but does not write notes for you. You can still type your own here and save them.";
        NotesBox.Text = _window?.NotesDraft ?? NotesBox.Text;
        SavedText.Text = "";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var text = NotesBox.Text.Trim();
        if (text.Length == 0) return;
        var firstLine = text.Split(['\r', '\n'], 2)[0].TrimStart('#', '-', '*', ' ');
        var title = firstLine.Length > 0 ? firstLine : "Note " + DateTime.Now.ToString("d MMM HH.mm");
        var path = App.Host.Library.SaveNote(title, text);
        SavedText.Text = "Saved as " + System.IO.Path.GetFileName(path);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(NotesBox.Text);
        Clipboard.SetContent(package);
        SavedText.Text = "Copied";
    }
}
