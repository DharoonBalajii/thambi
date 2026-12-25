using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Thambi.App.Controls;
using Thambi.Core.Ai;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Lecture;

namespace Thambi.App.Pages;

/// <summary>
/// Lecture to notes (LectureView.swift on the Mac), opened from Notes. The recorder is in
/// <see cref="LectureRecorder"/> and goes on when the student leaves this page; the page only shows it.
/// Nothing here starts by itself: not the microphone, not the download, not the notes.
/// </summary>
public sealed partial class LecturePage : Page
{
    /// <summary>With less than this still to write down the PC keeps up: the words always come a little later.</summary>
    private const double CatchingUpSeconds = 60;

    /// <summary>The time, the level and how far behind the PC is change without an event.</summary>
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool _hasLoaded;
    private bool _isFetching;
    private bool _couldNotFetch;
    private string? _shownNotes;
    private LecturePhase _shownPhase = Recorder.Phase;
    private bool _wasMakingNotes;

    public LecturePage()
    {
        InitializeComponent();
        foreach (var subject in Host.Library.Subjects)
            if (subject != "Notes") SubjectBox.Items.Add(subject);
        _clock.Tick += (_, _) => ShowMeters();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Refresh();
    }

    private static ThambiHost Host => App.Host;
    private static LectureRecorder Recorder => App.Host.Lecture;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come twice in a row.
        Stop();
        Recorder.Changed += OnChanged;
        Host.HearingChanged += OnChanged;
        _clock.Start();
        if (!_hasLoaded)
        {
            _hasLoaded = true;
            var state = Recorder.State;
            if (SubjectBox.Items.Contains(state.Subject)) SubjectBox.SelectedItem = state.Subject;
            else if (state.Subject.Length > 0) SubjectBox.Text = state.Subject;
            TitleBox.Text = state.Title;
        }
        Refresh();
        // Coming back to a lecture that goes on: the newest words are at the end.
        if (Recorder.Phase != LecturePhase.Idle) ScrollToTheEnd();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Stop();
        if (_hasLoaded) Describe();
    }

    private void Stop()
    {
        Recorder.Changed -= OnChanged;
        Host.HearingChanged -= OnChanged;
        _clock.Stop();
    }

    // Raised on whichever thread made the change.
    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    /// <summary>What the student typed goes to the recorder, which saves it with the words.</summary>
    private void Describe() => Recorder.Describe(SubjectBox.Text is { Length: > 0 } typed ? typed : SubjectBox.SelectedItem as string ?? "", TitleBox.Text);

    // ---------------------------------------------------------------- what is shown

    private void Refresh()
    {
        var state = Recorder.State;
        var isIdle = state.Phase == LecturePhase.Idle;
        var hears = Host.HearsByItself;

        MessageBar.Message = state.Message ?? "";
        MessageBar.IsOpen = state.Message is not null;
        MicrophoneButton.Visibility = Shown(state.Message == LectureRecorder.NoMicrophoneMessage);

        ShowFiles(isShown: isIdle && !hears);
        AboutPanel.Visibility = Shown(!isIdle || hears || state.HasLecture);
        StartPanel.Visibility = Shown(isIdle && hears && !state.HasLecture);
        StartButton.IsEnabled = true;
        ShowRecording(state.Phase);
        ShowDone(state, hears);

        NotesPanel.Visibility = Shown(state.Notes is not null);
        if (state.Notes != _shownNotes)
        {
            _shownNotes = state.Notes;
            NotesView.Markdown = state.Notes ?? "";
        }
        ShowWords(state.Segments);
        ShowMeters();

        // Never while the microphone is on: what Narrator says would be in the lecture.
        if (isIdle && _shownPhase == LecturePhase.Finishing) Announcement.Say(TitleBox, "The lecture is written down.");
        if (isIdle && _wasMakingNotes && !state.IsMakingNotes) Announcement.Say(TitleBox, state.NotesAreComplete ? "The notes are ready." : "Making notes has stopped.");
        _shownPhase = state.Phase;
        _wasMakingNotes = state.IsMakingNotes;
    }

    private void ShowFiles(bool isShown)
    {
        FilesPanel.Visibility = Shown(isShown);
        if (!isShown) return;
        var canHear = Host.CanHearByItself;
        FilesText.Text = canHear
            ? "Thambi needs its speech files to turn speech into text on this PC. They are downloaded once, from GitHub, and stay here."
            : "This kind of PC can't turn speech into text by itself yet, so Thambi can't record a lecture here.";
        var fraction = Host.HearingDownload;
        var isFetching = canHear && (_isFetching || fraction is not null);
        DownloadButton.Content = $"Download ({ThambiHost.HearingDownloadBytes / 1_000_000} MB)";
        DownloadButton.Visibility = Shown(canHear && !isFetching);
        DownloadBar.Visibility = Shown(isFetching);
        DownloadBar.Value = fraction ?? 0;
        DownloadText.Text = isFetching
            ? fraction >= 1 ? "Checking and unpacking the files" : $"Downloading the speech files, {(int)((fraction ?? 0) * 100)}%"
            : "The speech files couldn't be downloaded. Check your internet and try again.";
        DownloadText.Visibility = Shown(isFetching || (canHear && _couldNotFetch));
    }

    private void ShowRecording(LecturePhase phase)
    {
        RecordingPanel.Visibility = Shown(phase != LecturePhase.Idle);
        RecordingMark.Visibility = Shown(phase == LecturePhase.Recording);
        PhaseText.Text = phase switch
        {
            LecturePhase.Starting => "Opening the microphone",
            LecturePhase.Recording => "Recording",
            LecturePhase.Paused => "Paused",
            LecturePhase.Finishing => "Writing down the end",
            _ => "",
        };
        var isOpen = phase is LecturePhase.Recording or LecturePhase.Paused;
        StopButton.IsEnabled = isOpen;
        PauseButton.IsEnabled = isOpen;
        PauseButton.Content = phase == LecturePhase.Paused ? "Go on" : "Pause";
        LevelBar.Visibility = Shown(phase is LecturePhase.Starting or LecturePhase.Recording);
        RecordingHint.Visibility = LevelBar.Visibility;
    }

    private void ShowDone(LectureState state, bool hears)
    {
        DonePanel.Visibility = Shown(state.Phase == LecturePhase.Idle && state.HasLecture);
        var canMake = state.Segments.Count > 0 && !state.NotesAreComplete;
        MakeButton.Visibility = Shown(canMake && !state.IsMakingNotes);
        MakeButton.IsEnabled = Host.IsCloudReady;
        MakeButton.Content = $"{(state.Notes is null ? "Make notes" : "Make the rest of the notes")}, about {StudyCost.Label(state.RupeesForTheRest)}";
        SignInText.Visibility = Shown(canMake && !Host.IsCloudReady);
        SaveButton.Content = state.Notes is null ? "Save transcript" : "Save notes";
        SaveButton.IsEnabled = !state.IsMakingNotes;
        // One amber button at a time: once there are notes, saving them is what comes next.
        if (canMake) SaveButton.ClearValue(StyleProperty);
        else SaveButton.Style = (Style)Application.Current.Resources["ThambiPrimaryButtonStyle"];

        MakingPanel.Visibility = Shown(state.IsMakingNotes);
        MakingRing.IsActive = state.IsMakingNotes;
        MakingText.Text = state.NotesParts > 1 ? $"Making notes, part {Math.Min(state.NotesPartsDone + 1, state.NotesParts)} of {state.NotesParts}" : "Making notes";

        // With notes made, what is said from now on would be missing in them.
        GoOnButton.Visibility = Shown(hears && state.Notes is null);
        GoOnButton.IsEnabled = !state.IsMakingNotes;
        DiscardButton.IsEnabled = !state.IsMakingNotes;
    }

    private void ShowWords(IReadOnlyList<LectureSegment> segments)
    {
        WordsPanel.Visibility = Shown(segments.Count > 0);
        var words = LectureText.WordCount(segments);
        CountText.Text = words == 1 ? "1 word" : $"{words:N0} words";
        if (segments.Count < Words.Children.Count) Words.Children.Clear();
        if (segments.Count == Words.Children.Count) return;

        // Whoever scrolled up to read something is left there.
        var followsTheEnd = WordsScroller.VerticalOffset >= WordsScroller.ScrollableHeight - 40;
        for (var index = Words.Children.Count; index < segments.Count; index++) Words.Children.Add(Line(segments[index]));
        if (followsTheEnd) ScrollToTheEnd();
    }

    private void ScrollToTheEnd()
    {
        // The new lines count only once they have been laid out.
        WordsScroller.UpdateLayout();
        WordsScroller.ChangeView(null, WordsScroller.ScrollableHeight, null, disableAnimation: true);
    }

    private static Grid Line(LectureSegment segment)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 56 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock
        {
            Text = LectureText.Clock(segment.Start),
            Style = (Style)Application.Current.Resources["ThambiHintStyle"],
            FontFamily = (FontFamily)Application.Current.Resources["ThambiMonoFont"],
            Margin = new Thickness(0, 3, 0, 0),
        });
        var text = new TextBlock { Text = segment.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private void ShowMeters()
    {
        if (RecordingPanel.Visibility == Visibility.Collapsed) return;
        ElapsedText.Text = LectureText.Clock(Recorder.Elapsed);
        LevelBar.Value = Recorder.Level;
        SilentText.Visibility = Shown(Recorder.HearsNothing);
        var behind = Recorder.SecondsBehind;
        BehindText.Visibility = Shown(behind >= CatchingUpSeconds);
        if (behind < CatchingUpSeconds) return;
        var minutes = Math.Max((int)Math.Round(behind / 60), 1);
        BehindText.Text = $"Catching up. About {(minutes == 1 ? "1 minute" : $"{minutes} minutes")} of sound still has to be written down. It waits on this PC, locked for your Windows account, and is deleted as soon as it is read.";
    }

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    // ---------------------------------------------------------------- buttons

    /// <summary>Runs what a button started. An error in it never ends the app.</summary>
    private async Task RunAsync(Func<Task> work)
    {
        try { await work(); }
        catch (Exception error)
        {
            Host.Log.Warn($"The lecture page: {error.GetType().Name}");
            App.Main.ShowNotice("That didn't work. Try again.");
        }
        Refresh();
    }

    private void OnBack(object sender, RoutedEventArgs e) => App.Main.Open("notes");

    private void OnMessageRead(InfoBar sender, object args) => Recorder.DismissMessage();

    // When it can't be opened, the message above the button already says where to look.
    private void OnMicrophoneSettings(object sender, RoutedEventArgs e) => Host.OpenMicrophoneSettings();

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        _isFetching = true;
        _couldNotFetch = false;
        Refresh();
        await RunAsync(async () =>
        {
            try { _couldNotFetch = !await Host.FetchHearingAsync(); }
            finally { _isFetching = false; }
        });
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        Describe();
        StartButton.IsEnabled = false;
        GoOnButton.IsEnabled = false;
        await RunAsync(Recorder.StartAsync);
        // The button that was pressed is gone, and with it the keyboard's place on the page.
        if (Recorder.IsRecording) StopButton.Focus(FocusState.Programmatic);
    }

    private async void OnPause(object sender, RoutedEventArgs e)
    {
        PauseButton.IsEnabled = false;
        await RunAsync(Recorder.Phase == LecturePhase.Paused ? Recorder.ResumeAsync : Recorder.PauseAsync);
    }

    private async void OnStop(object sender, RoutedEventArgs e)
    {
        StopButton.IsEnabled = false;
        await RunAsync(Recorder.StopAsync);
    }

    private async void OnMakeNotes(object sender, RoutedEventArgs e)
    {
        Describe();
        await RunAsync(Recorder.MakeNotesAsync);
    }

    private void OnStopMaking(object sender, RoutedEventArgs e) => Recorder.StopMakingNotes();

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        Describe();
        SaveButton.IsEnabled = false;
        await RunAsync(async () =>
        {
            if (await Recorder.SaveAsync() is not { } path) return;
            TitleBox.Text = "";
            App.Main.ShowNotice("Saved in Notes, with the transcript.");
            App.Main.Open("notes", new OpenNote(path));
        });
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var state = Recorder.State;
        var title = TitleBox.Text.Trim();
        CopiedText.Text = ClipboardCopy.Copy(LectureText.Document(title.Length > 0 ? title : "Lecture", state.Notes, state.Segments)) ? "Copied" : "Couldn't copy. Try again.";
        Announcement.Say(CopyButton, CopiedText.Text);
    }

    private async void OnDiscard(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Discard this lecture?",
            Content = "The transcript and notes that aren't saved are deleted.",
            PrimaryButtonText = "Discard",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        try { if (await confirm.ShowAsync() != ContentDialogResult.Primary) return; }
        catch (COMException) { return; /* another question was already open */ }
        TitleBox.Text = "";
        CopiedText.Text = "";
        Recorder.Discard();
    });
}
