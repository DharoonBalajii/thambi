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
    private CancellationTokenSource? _recording;
    private bool _active;

    public NotesPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _active = true;
        _window = e.Parameter as MainWindow;
        Refresh();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _active = false;
        _recording?.Cancel();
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

    private void OnCancelAudio(object sender, RoutedEventArgs e) => _recording?.Cancel();

    private async void OnTranscribe(object sender, RoutedEventArgs e)
    {
        if (_window is null || _recording is not null) return;
        if (!App.Host.CanTranscribeRecording)
        {
            SavedText.Text = "Local English recognition is unavailable. Check speech downloads in Settings.";
            return;
        }
        using var cancellation = new CancellationTokenSource();
        _recording = cancellation;
        Transcribe.IsEnabled = false;
        try
        {
            var consent = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Transcribe an English recording",
                Content = "Choose only a recording you have permission to transcribe. Audio stays on this PC. The draft may contain errors. Saving to Library makes the text available to future AI questions.",
                PrimaryButtonText = "Choose recording", CloseButtonText = "Cancel"
            };
            if (await consent.ShowAsync() != ContentDialogResult.Primary || !_active) return;
            var picker = new global::Windows.Storage.Pickers.FileOpenPicker();
            foreach (var type in new[] { ".wav", ".mp3", ".m4a" }) picker.FileTypeFilter.Add(type);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window));
            if (await picker.PickSingleFileAsync() is not { } file || !_active) return;
            SavedText.Text = "Transcribing on this PC. Stay on Notes to continue.";
            CancelAudio.Visibility = Visibility.Visible;
            var progress = new Progress<int>(seconds =>
            {
                if (_recording == cancellation) SavedText.Text = $"Transcribed {seconds / 60}:{seconds % 60:00} on this PC.";
            });
            var result = await App.Host.TranscribeRecordingAsync(file.Path, progress, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (result.Length == 0) { SavedText.Text = "No speech detected."; return; }
            NotesBox.Text = string.IsNullOrWhiteSpace(NotesBox.Text) ? result : NotesBox.Text + "\r\n\r\n" + result;
            SavedText.Text = "Transcript added. Check names and technical terms before saving.";
        }
        catch (OperationCanceledException) { SavedText.Text = "Transcription cancelled."; }
        catch (Exception) { SavedText.Text = "Could not transcribe this recording. Try a local PCM WAV file."; }
        finally
        {
            _recording = null;
            CancelAudio.Visibility = Visibility.Collapsed;
            Transcribe.IsEnabled = true;
        }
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
