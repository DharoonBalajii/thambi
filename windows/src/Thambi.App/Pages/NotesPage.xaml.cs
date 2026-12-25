using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Library;

namespace Thambi.App.Pages;

/// <summary>
/// The student's notes (NotesPage.swift): the list with the newest first, and the editor beside it.
/// The note being written lies on the <see cref="NoteDesk"/> and not on this page, so leaving the
/// page loses nothing. Notes Thambi wrote on request are in the list like any other.
/// </summary>
public sealed partial class NotesPage : Page, IShowsRequest, IMadeAgain
{
    /// <summary>A note in the list. Changed in place, so that saving moves neither the keyboard nor the place in the list.</summary>
    private sealed record Row(ListViewItem Item, TextBlock Title, TextBlock Words, TextBlock Date);

    private readonly Dictionary<Guid, Row> _rows = [];
    private readonly DispatcherQueueTimer _search;
    /// <summary>Counts the time on the lecture button, only while one is recorded.</summary>
    private readonly DispatcherQueueTimer _lecture;
    /// <summary>Files that were not there when they were to be opened.</summary>
    private readonly HashSet<Guid> _gone = [];
    private bool _isListening;
    /// <summary>The list is being made, and whether something changed meanwhile.</summary>
    private bool _isListing, _listAgain;
    /// <summary>This page chooses a row itself, so nothing is to be opened.</summary>
    private bool _isChoosing;
    /// <summary>What to put on the desk next. Only the last of several quick clicks counts.</summary>
    private Func<bool>? _next;
    private bool _isOpening;

    public NotesPage()
    {
        InitializeComponent();
        _search = DispatcherQueue.CreateTimer();
        _search.Interval = TimeSpan.FromMilliseconds(250);
        _search.IsRepeating = false;
        _search.Tick += OnTimeToSearch;
        _lecture = DispatcherQueue.CreateTimer();
        _lecture.Interval = TimeSpan.FromSeconds(1);
        _lecture.Tick += OnLectureSecond;
        EmptyText.Text = Host.Settings.StudyMode.MayWrite()
            ? "Write your own, or ask Thambi to make notes and save the answer."
            : "Write your own. In Write mode Thambi can save notes for you too.";
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static ThambiHost Host => App.Host;
    private static NoteDesk Desk => App.Host.Desk;

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The student is writing here, so another note must not take the place of this one.</summary>
    public bool IsBeingTyped => Editor.IsBeingTyped;

    /// <summary>The note is on the desk and in its file. The place in it where the student was writing is only here.</summary>
    public bool IsAsNew => SearchBox.Text.Length == 0 && !_isOpening && !IsBeingTyped && Editor.IsAtStart;

    /// <summary>Before the window goes away.</summary>
    public Task<bool> SaveAsync() => Editor.SaveAsync();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come again without an Unloaded in between.
        StopListening();
        _isListening = true;
        Host.Library.Changed += OnLibraryChanged;
        Host.Lecture.Changed += OnLectureChanged;
        Desk.Changed += OnDeskChanged;
        App.Main.Activated += OnWindowActivated;
        ShowLecture();
        ShowList();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopListening();

    private void StopListening()
    {
        _isListening = false;
        _search.Stop();
        _lecture.Stop();
        Host.Library.Changed -= OnLibraryChanged;
        Host.Lecture.Changed -= OnLectureChanged;
        Desk.Changed -= OnDeskChanged;
        App.Main.Activated -= OnWindowActivated;
    }

    // These come from any thread.
    private void OnLibraryChanged() => DispatcherQueue.TryEnqueue(ShowList);
    private void OnLectureChanged() => DispatcherQueue.TryEnqueue(ShowLecture);
    private void OnDeskChanged() => DispatcherQueue.TryEnqueue(ShowDesk);

    /// <summary>The student went to another program, where they may change the file, or came back from there.</summary>
    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) Editor.SaveInBackground();
        else ShowList();
    }

    // ---- The list ----

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        _search.Stop();
        _search.Start();
    }

    private void OnTimeToSearch(DispatcherQueueTimer sender, object args) => ShowList();

    /// <summary>Makes the list again. The library can hold thousands of passages, so not on this thread; one at a time.</summary>
    private async void ShowList()
    {
        _listAgain = true;
        if (_isListing) return;
        _isListing = true;
        try
        {
            while (_listAgain && _isListening)
            {
                _listAgain = false;
                var query = SearchBox.Text;
                var notes = await Task.Run(() =>
                {
                    // Another program may have changed the note that is open.
                    Desk.LookAtDisk();
                    return Host.Notes.List(query);
                });
                if (_isListening) ShowRows(notes, query.Trim());
            }
        }
        catch (Exception error) { Host.Log.Warn($"The notes could not be listed: {error.GetType().Name}"); }
        finally { _isListing = false; }
    }

    private void ShowRows(IReadOnlyList<NoteSummary> notes, string query)
    {
        _isChoosing = true;
        try
        {
            foreach (var id in _rows.Keys.Except(notes.Select(note => note.Id)).ToArray())
            {
                NoteList.Items.Remove(_rows[id].Item);
                _rows.Remove(id);
            }
            for (var place = 0; place < notes.Count; place++)
            {
                var note = notes[place];
                if (!_rows.TryGetValue(note.Id, out var row)) _rows[note.Id] = row = NewRow(note.Id);
                var saved = note.SavedAt.ToLocalTime();
                var date = $"{saved:d MMM}, {saved:t}";
                (row.Title.Text, row.Words.Text, row.Date.Text) = (note.Title, note.FirstWords, date);
                row.Words.Visibility = Shown(note.FirstWords.Length > 0);
                AutomationProperties.SetName(row.Item, $"{note.Title}, {date}");
                if (place < NoteList.Items.Count && ReferenceEquals(NoteList.Items[place], row.Item)) continue;
                NoteList.Items.Remove(row.Item);
                NoteList.Items.Insert(place, row.Item);
            }
        }
        finally { _isChoosing = false; }

        NothingFoundText.Visibility = Shown(notes.Count == 0 && query.Length > 0);
        // The newest rather than an empty editor.
        if (Desk.Current is null && !_isOpening && query.Length == 0 && notes.FirstOrDefault(note => !_gone.Contains(note.Id)) is { } newest) Open(newest.Id);
        else ShowDesk();
    }

    private Row NewRow(Guid id)
    {
        var hint = (Style)Application.Current.Resources["ThambiHintStyle"];
        var title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        var words = new TextBlock { Style = hint, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2 };
        var date = new TextBlock { Style = hint };
        var text = new StackPanel { Spacing = 2, Padding = new Thickness(0, 8, 0, 8) };
        text.Children.Add(title);
        text.Children.Add(words);
        text.Children.Add(date);

        var menu = new MenuFlyout();
        var rename = new MenuFlyoutItem { Text = "Rename" };
        rename.Click += async (_, _) =>
        {
            if (await OpenAsync(() => Desk.Open(id))) Editor.WriteTitle();
        };
        var delete = new MenuFlyoutItem { Text = "Delete note" };
        delete.Click += (_, _) => Editor.AskToDelete(id, title.Text);
        menu.Items.Add(rename);
        menu.Items.Add(delete);
        return new Row(new ListViewItem { Tag = id, Content = text, ContextFlyout = menu, HorizontalContentAlignment = HorizontalAlignment.Stretch }, title, words, date);
    }

    /// <summary>Marks the note that is open, and shows the editor or what this page is for.</summary>
    private void ShowDesk()
    {
        var note = Desk.Current;
        _isChoosing = true;
        NoteList.SelectedItem = note?.Id is { } id && _rows.TryGetValue(id, out var row) ? row.Item : null;
        _isChoosing = false;
        // A problem is said in the editor, so that has to be there then.
        var hasSomething = note is not null || _isOpening || _rows.Count > 0 || SearchBox.Text.Length > 0 || Desk.Problem is not null;
        NotesPart.Visibility = Shown(hasSomething);
        EmptyPart.Visibility = Shown(!hasSomething);
    }

    // ---- Opening ----

    private void OnNoteChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!_isChoosing && (NoteList.SelectedItem as ListViewItem)?.Tag is Guid id) Open(id);
    }

    private async void Open(Guid id)
    {
        if (await OpenAsync(() => Desk.Open(id)) || Desk.Current is not null) return;
        // Its file is gone, and nothing else is open: the next one then.
        _gone.Add(id);
        ShowList();
    }

    /// <returns>Whether this is on the desk now; false also when another one was asked for meanwhile.</returns>
    private async Task<bool> OpenAsync(Func<bool> open)
    {
        _next = open;
        if (_isOpening) return false;
        _isOpening = true;
        var isOpen = false;
        Func<bool>? last = null;
        try
        {
            while (_next is { } next)
            {
                (_next, last) = (null, next);
                isOpen = await Editor.SwitchAsync(next);
            }
        }
        finally { _isOpening = false; }
        ShowDesk();
        return isOpen && ReferenceEquals(last, open);
    }

    private async void OnNewNote(object sender, RoutedEventArgs e)
    {
        if (await OpenAsync(Desk.New)) Editor.WriteTitle();
    }

    /// <summary>From an answer, the search or a lecture: the note with this file.</summary>
    public void Show(object what)
    {
        if (what is not OpenNote request) return;
        var name = NameOf(request.Path);
        var notes = Host.Library.Materials.Where(material => material.Kind == MaterialKind.Note).ToArray();
        var note = notes.FirstOrDefault(material => string.Equals(material.SourcePath, request.Path, StringComparison.OrdinalIgnoreCase))
            // A note of a library that was brought from another PC.
            ?? notes.FirstOrDefault(material => string.Equals(NameOf(material.SourcePath), name, StringComparison.OrdinalIgnoreCase));
        if (note is null) App.Main.ShowNotice(NoteDesk.FileIsGone);
        else Open(note.Id);
    }

    private static string NameOf(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>Notes Thambi just wrote, to read.</summary>
    public async void ShowWritten(Guid id)
    {
        if (await OpenAsync(() => Desk.Open(id))) Editor.ShowToRead();
    }

    // ---- Lecture to notes ----

    private void OnRecordLecture(object sender, RoutedEventArgs e) => App.Main.Open("lecture");

    private void OnLectureSecond(DispatcherQueueTimer sender, object args) => ShowLecture();

    private void ShowLecture()
    {
        var isRecording = Host.Lecture.IsRecording;
        LectureButton.Content = isRecording ? "Recording " + LectureText.Clock(Host.Lecture.Elapsed) : "Record a lecture";
        if (!isRecording || !_isListening) _lecture.Stop();
        else if (!_lecture.IsRunning) _lecture.Start();
    }
}
