using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.Platform.Windows.Hosting;

namespace Thambi.App.Controls;

/// <summary>
/// Below every page while a concept map is drawn, a revision is written or read aloud, or one of
/// them could not be made (RevisionView.swift). It goes on while another page is open, so the
/// controls are not on a page.
/// </summary>
public sealed partial class StudyExtrasBar : UserControl
{
    private int _isRefreshComing;
    private string? _saidMap, _saidRevision;
    /// <summary>The note whose reading this bar has shown already.</summary>
    private Guid? _seen;

    public StudyExtrasBar()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        Host.ConceptMaps.Changed += OnChanged;
        Host.Revisions.Changed += OnChanged;
    }

    private static ThambiHost Host => App.Host;

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A revision begins to be read. The window shows its text when the student is in the library.</summary>
    public event Action<Guid>? ReadingBegan;

    /// <summary>The student wants to see the text of the revision that is read.</summary>
    public event Action<Guid>? TextWanted;

    /// <summary>On the Notes page "Show the text" is not needed.</summary>
    public void PageChanged(bool isNotes) => ShowTextButton.Visibility = Shown(!isNotes);

    /// <summary>Comes from any thread, and with every sentence.</summary>
    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _isRefreshComing, 1) == 1) return;
        if (!DispatcherQueue.TryEnqueue(Refresh)) Volatile.Write(ref _isRefreshComing, 0);
    }

    private void Refresh()
    {
        // First, so that a change from here on asks for another time.
        Volatile.Write(ref _isRefreshComing, 0);
        var (maps, revisions) = (Host.ConceptMaps, Host.Revisions);
        var drawing = maps.SubjectBeingDrawn is { } subject ? $"Drawing the concept map of {subject}" : null;
        var writing = revisions.TitleBeingWritten is { } title ? $"Writing a revision of {title}" : null;
        var playing = revisions.Playing;

        Visibility = Shown(drawing is not null || writing is not null || playing is not null || maps.ErrorText is not null || revisions.ErrorText is not null);
        ShowProblem(MapProblem, maps.ErrorText);
        ShowProblem(RevisionProblem, revisions.ErrorText);
        ShowWork(MapWork, MapRing, MapWorkText, drawing, ref _saidMap);
        ShowWork(RevisionWork, RevisionRing, RevisionWorkText, writing, ref _saidRevision);

        Player.Visibility = Shown(playing is not null);
        if (playing is not null)
        {
            PlayingTitle.Text = playing.Title;
            PlayingPlace.Text = playing.Reading.Label;
            PauseButton.Content = playing.Reading.IsPaused ? "Go on" : "Pause";
            NextButton.IsEnabled = !playing.Reading.IsAtLastPart;
        }
        if (_seen == playing?.NoteId) return;
        _seen = playing?.NoteId;
        if (playing is not null) ReadingBegan?.Invoke(playing.NoteId);
    }

    /// <summary>An InfoBar tells Narrator itself when it opens.</summary>
    private static void ShowProblem(InfoBar bar, string? text)
    {
        if (text is not null) bar.Message = text;
        bar.IsOpen = text is not null;
    }

    private void ShowWork(Border line, ProgressRing ring, TextBlock words, string? text, ref string? said)
    {
        line.Visibility = Shown(text is not null);
        ring.IsActive = text is not null;
        words.Text = text ?? "";
        if (said == text) return;
        said = text;
        // From where the keyboard is: this line was hidden until now.
        if (text is not null && XamlRoot is { } root && FocusManager.GetFocusedElement(root) is FrameworkElement focused) Announcement.Say(focused, text);
    }

    private void OnMapProblemRead(InfoBar sender, object args) => Host.ConceptMaps.DismissError();
    private void OnRevisionProblemRead(InfoBar sender, object args) => Host.Revisions.DismissError();
    private void OnStopMap(object sender, RoutedEventArgs e) => Host.ConceptMaps.Stop();
    private void OnStopWriting(object sender, RoutedEventArgs e) => Host.Revisions.StopWriting();

    private void OnShowText(object sender, RoutedEventArgs e)
    {
        if (Host.Revisions.Playing is { } playing) TextWanted?.Invoke(playing.NoteId);
    }

    private void OnBack(object sender, RoutedEventArgs e) => Host.Revisions.Back();
    private void OnNext(object sender, RoutedEventArgs e) => Host.Revisions.Next();
    private void OnStop(object sender, RoutedEventArgs e) => Host.Revisions.Stop();

    private void OnPause(object sender, RoutedEventArgs e)
    {
        if (Host.Revisions.Playing?.Reading.IsPaused == true) Host.Revisions.GoOn();
        else Host.Revisions.Pause();
    }
}
