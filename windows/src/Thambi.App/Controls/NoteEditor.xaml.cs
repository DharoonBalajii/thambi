using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.App.Pages;
using Thambi.Core.Notes;
using Thambi.Core.Study;
using Thambi.Core.Sync;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Library;
using Windows.UI.ViewManagement;
using VirtualKey = Windows.System.VirtualKey;

namespace Thambi.App.Controls;

/// <summary>
/// Writes and shows the note that lies on the <see cref="NoteDesk"/>. Every key goes to the desk at
/// once and to the file two seconds after the last one, so this control can go away at any moment
/// without losing a word. Two views: the Markdown to write, and the note to read.
/// </summary>
public sealed partial class NoteEditor : UserControl
{
    private static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(2);
    /// <summary>Who never stops typing is saved in between too.</summary>
    private static readonly TimeSpan LongestUnsaved = TimeSpan.FromSeconds(20);

    /// <summary>The view the student chose last, also after the page was left.</summary>
    private static bool _isReading;

    private readonly DispatcherQueueTimer _save;
    /// <summary>The note in the boxes (<see cref="NoteOnDesk.Sheet"/>). 0 is none.</summary>
    private int _sheet;
    /// <summary>What the boxes held when they were last filled from the desk or given to it.</summary>
    private string _knownTitle = "", _knownText = "";
    private DateTimeOffset _typedAt;
    private DateTimeOffset? _unsavedSince;
    /// <summary>Said once below the note, such as "Copied", until something else happens.</summary>
    private string? _said;
    private bool _isListening;
    private bool _isSwitching;

    private static readonly bool MayAnimate = new UISettings().AnimationsEnabled;
    /// <summary>What is on the page while this note is read aloud, or null.</summary>
    private IReadOnlyList<RevisionPart>? _spoken;
    private int _spokenPart;

    public NoteEditor()
    {
        InitializeComponent();
        _save = DispatcherQueue.CreateTimer();
        _save.Interval = SaveAfter;
        _save.IsRepeating = false;
        _save.Tick += OnTimeToSave;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ViewBar.SelectedItem = _isReading ? ReadItem : WriteItem;
        ShowView();
        Refresh();
    }

    private static ThambiHost Host => App.Host;
    private static NoteDesk Desk => App.Host.Desk;

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The student is writing at this moment, so nothing else may take the place of this note.</summary>
    public bool IsBeingTyped => Desk.HasUnsaved || DateTimeOffset.Now - _typedAt < TimeSpan.FromSeconds(10);

    /// <summary>The cursor is where it is when a note is opened.</summary>
    public bool IsAtStart => WritingBox.SelectionStart == 0 && WritingBox.SelectionLength == 0;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come again without an Unloaded in between.
        if (!_isListening)
        {
            Desk.Changed += OnDeskChanged;
            Host.Revisions.Changed += OnRevisionChanged;
        }
        _isListening = true;
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Desk.Changed -= OnDeskChanged;
        Host.Revisions.Changed -= OnRevisionChanged;
        _isListening = false;
        SaveInBackground();
    }

    // It comes from the thread that saved.
    private void OnDeskChanged() => DispatcherQueue.TryEnqueue(Refresh);

    /// <summary>Shows what is on the desk. The boxes are only filled again when the text came from elsewhere than the keyboard.</summary>
    private void Refresh()
    {
        if (Desk.Current is { } note)
        {
            if (note.Sheet != _sheet) Fill(note);
            else if (note.Title != _knownTitle && TitleBox.Text == _knownTitle)
            {
                // Both versions of a note were kept, and this one has another name now.
                TitleBox.Text = note.Title;
                _knownTitle = TitleBox.Text;
            }
        }
        else if (_sheet != 0) Fill(new NoteOnDesk(0, null, "", "", IsEdited: false));
        // Without a note there is nothing that could keep what is typed.
        TitleBox.IsReadOnly = WritingBox.IsReadOnly = _isSwitching || Desk.Current is null;
        var isUnsaved = Desk.HasUnsaved;
        ProblemBar.Message = Desk.Problem ?? "";
        ProblemBar.IsClosable = !isUnsaved;
        TryAgainButton.Visibility = Shown(isUnsaved);
        ProblemBar.IsOpen = Desk.Problem is not null;
        MessageBar.Message = Desk.Message ?? "";
        MessageBar.IsOpen = Desk.Message is not null;
        ShowSpoken();
        ShowStatus();
    }

    private void Fill(NoteOnDesk note)
    {
        _sheet = note.Sheet;
        TitleBox.Text = note.Title;
        WritingBox.Text = note.Text;
        // As the boxes give them back: line ends are "\r" there. Without this, opening would count as typing.
        (_knownTitle, _knownText) = (TitleBox.Text, WritingBox.Text);
        (_said, _unsavedSince) = (null, null);
        if (_isReading) Reader.Markdown = note.Text;
    }

    private void ShowStatus() => StatusText.Text = _said ?? (Desk.Current is not { } note ? "" : note.IsEdited ? "Not saved yet" : note.Id is null ? "" : "Saved");

    private void Say(string text)
    {
        _said = text;
        ShowStatus();
        Announcement.Say(MoreButton, text);
    }

    // ---- Typing and saving ----

    private void OnTyped(object sender, TextChangedEventArgs e)
    {
        // Filling the boxes raises this too. Then there is nothing new in them.
        if (!GiveToDesk()) return;
        _said = null;
        _typedAt = DateTimeOffset.Now;
        _unsavedSince ??= _typedAt;
        ShowStatus();
        if (_save.IsRunning && _typedAt - _unsavedSince > LongestUnsaved) return;
        _save.Stop();
        _save.Start();
    }

    /// <summary>False when the desk has all of it already.</summary>
    private bool GiveToDesk()
    {
        var (title, text) = (TitleBox.Text, WritingBox.Text);
        if (_sheet == 0 || (title == _knownTitle && text == _knownText)) return false;
        (_knownTitle, _knownText) = (title, text);
        Desk.Edit(_sheet, title, text);
        return true;
    }

    private void OnTimeToSave(DispatcherQueueTimer sender, object args) => SaveInBackground();

    /// <summary>Without waiting for it: what goes wrong is said by the desk, and tried again.</summary>
    public void SaveInBackground() => _ = SaveAsync();

    /// <summary>True when nothing is left that is only in memory.</summary>
    public async Task<bool> SaveAsync()
    {
        _save.Stop();
        _unsavedSince = null;
        GiveToDesk();
        if (!Desk.HasUnsaved || Host.IsErasing) return true;
        try { return await Task.Run(() => Desk.Save()); }
        catch (Exception error)
        {
            Host.Log.Warn($"Saving a note failed: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>Puts another note on the desk, off the UI thread. Meanwhile nothing can be typed that would belong to neither.</summary>
    public async Task<bool> SwitchAsync(Func<bool> change)
    {
        _save.Stop();
        GiveToDesk();
        _isSwitching = TitleBox.IsReadOnly = WritingBox.IsReadOnly = true;
        try { return await Task.Run(change); }
        catch (Exception error)
        {
            Host.Log.Warn($"A note could not be opened: {error.GetType().Name}");
            return false;
        }
        finally
        {
            _isSwitching = false;
            Refresh();
        }
    }

    private void OnTryAgain(object sender, RoutedEventArgs e) => SaveInBackground();

    private void OnMessageRead(InfoBar sender, object args) => Desk.DismissMessage();

    // ---- The two views ----

    public void ShowToRead() => ViewBar.SelectedItem = ReadItem;

    /// <summary>For a new note, and for a new name.</summary>
    public void WriteTitle()
    {
        ViewBar.SelectedItem = WriteItem;
        // The editor may have been hidden until now.
        if (!TitleBox.Focus(FocusState.Programmatic)) DispatcherQueue.TryEnqueue(() => TitleBox.Focus(FocusState.Programmatic));
        TitleBox.SelectAll();
    }

    private void OnViewChosen(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        _isReading = ReferenceEquals(sender.SelectedItem, ReadItem);
        ShowView();
    }

    private void ShowView()
    {
        var isSpoken = _spoken is not null;
        FormatPart.Visibility = WritingBox.Visibility = Shown(!_isReading && !isSpoken);
        ReadingPart.Visibility = Shown(_isReading && !isSpoken);
        ViewBar.Visibility = Shown(!isSpoken);
        SpokenView.Visibility = Shown(isSpoken);
        if (_isReading) Reader.Markdown = PlainText;
    }

    // ---- A revision, while it is read aloud ----

    private void OnRevisionChanged() => DispatcherQueue.TryEnqueue(ShowSpoken);

    /// <summary>The parts of the note with the one the voice is in marked, and followed. The boxes come back when it ends.</summary>
    private void ShowSpoken()
    {
        var reading = Desk.Current?.Id is { } id && Host.Revisions.Playing is { } playing && playing.NoteId == id ? playing.Reading : null;
        if (!ReferenceEquals(reading?.Parts, _spoken))
        {
            (_spoken, _spokenPart) = (reading?.Parts, -1);
            SpokenRows.Children.Clear();
            foreach (var part in _spoken ?? [])
            {
                var words = new TextBlock { Text = part.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                SpokenRows.Children.Add(new Border { Child = words, Style = (Style)Resources["SpokenPartStyle"] });
            }
            ShowView();
        }
        if (reading is null || reading.Part == _spokenPart) return;
        _spokenPart = reading.Part;
        for (var place = 0; place < SpokenRows.Children.Count; place++)
        {
            var row = (Border)SpokenRows.Children[place];
            var isNow = place == _spokenPart;
            row.Style = (Style)Resources[isNow ? "SpokenNowStyle" : "SpokenPartStyle"];
            AutomationProperties.SetItemStatus(row.Child, isNow ? "Being read" : "");
        }
        // After the rows are laid out, or there is nowhere to scroll to yet.
        var now = (Border)SpokenRows.Children[_spokenPart];
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => now.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = MayAnimate }));
    }

    private string PlainText => WritingBox.Text.Replace("\r\n", "\n").Replace('\r', '\n');

    private void OnLink(object? sender, string address)
    {
        if (!Host.OpenNoteLink(address)) Say("Windows couldn't open this link.");
    }

    // ---- Heading, bold, list, table ----

    private void OnHeading(object sender, RoutedEventArgs e) => Format(NoteEditing.ToggleHeading);
    private void OnBold(object sender, RoutedEventArgs e) => Format(NoteEditing.ToggleBold);
    private void OnList(object sender, RoutedEventArgs e) => Format(NoteEditing.ToggleList);
    private void OnTable(object sender, RoutedEventArgs e) => Format(NoteEditing.InsertTable);

    private void Format(Func<string, int, int, EditedNote> button)
    {
        // "\r" to "\n" keeps every place where it is.
        var before = WritingBox.Text.Replace('\r', '\n');
        var edited = button(before, WritingBox.SelectionStart, WritingBox.SelectionStart + WritingBox.SelectionLength);
        var after = edited.Text;
        // Only the part that differs is written, so that Ctrl + Z takes back this and nothing else.
        var most = Math.Min(before.Length, after.Length);
        var start = 0;
        while (start < most && before[start] == after[start]) start++;
        var end = 0;
        while (end < most - start && before[^(end + 1)] == after[^(end + 1)]) end++;
        WritingBox.Select(start, before.Length - end - start);
        WritingBox.SelectedText = after[start..(after.Length - end)];
        WritingBox.Select(edited.Start, edited.End - edited.Start);
        WritingBox.Focus(FocusState.Programmatic);
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Alt Gr is Ctrl + Alt, and types a letter on many keyboards.
        if (!IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu)) return;
        if (e.Key == VirtualKey.S)
        {
            e.Handled = true;
            SaveInBackground();
        }
        else if (e.Key == VirtualKey.B && WritingBox.FocusState != FocusState.Unfocused)
        {
            e.Handled = true;
            Format(NoteEditing.ToggleBold);
        }
    }

    // ---- What can be done with the note ----

    private string TitleNow => string.IsNullOrWhiteSpace(TitleBox.Text) ? NoteFileRules.UntitledTitle : TitleBox.Text.Trim();
    private string DocumentNow => NoteFileRules.Document(TitleNow, PlainText);

    private void OnCopy(object sender, RoutedEventArgs e) =>
        Say(ClipboardCopy.CopyFormatted(DocumentNow) ? "Copied. Paste it in Google Docs, Word or Mail." : "Couldn't copy. Try again.");

    private async void OnKeepOnTop(object sender, RoutedEventArgs e)
    {
        // Saved first, because the box follows a note by its id. It opens also when that fails.
        await SaveAsync();
        App.Main.KeepOnTop(Desk.Current?.Id, TitleNow, PlainText, takesKeyboard: true);
    }

    /// <summary>Everything else. A new one is one more line here.</summary>
    private void OnMore(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        void Add(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Copy for Notion", () => Say(ClipboardCopy.Copy(DocumentNow) ? "Copied. Paste it into a Notion page." : "Couldn't copy. Try again."));
        Add("Save as Markdown", SaveAsMarkdown);
        Add("Save as PDF", SaveAsPdf);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Ask about this note", () => WithSavedNote((_, subject) => App.Main.Open("ask", new AskAbout($"About my note \u201C{TitleNow}\u201D: ", subject))));
        Add("Quiz me on this", () => WithSavedNote((id, subject) => App.Main.Open("practice", new StartQuiz(subject, id))));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Rename", WriteTitle);
        Add("Delete note", () => AskToDelete(Desk.Current?.Id, TitleNow));
        menu.ShowAt(MoreButton);
    }

    /// <summary>Questions and quizzes find a note only in its file.</summary>
    private async void WithSavedNote(Action<Guid, string> action)
    {
        if (!await SaveAsync()) return; // the desk says why
        if (Desk.Current?.Id is not { } id || Host.Library.Materials.FirstOrDefault(m => m.Id == id) is not { } note) Say("Write something in this note first.");
        else action(id, note.Subject);
    }

    private async void SaveAsMarkdown()
    {
        var document = DocumentNow;
        if (await SaveWindow.SaveAsync(TitleNow, "Markdown", ".md", () => Task.FromResult(Encoding.UTF8.GetBytes(document))) is { } said) Say(said);
    }

    /// <summary>An A4 page like the one on the Mac. Made on this PC.</summary>
    private async void SaveAsPdf()
    {
        var (document, title) = (DocumentNow, TitleNow);
        if (await SaveWindow.SaveAsync(title, "PDF", ".pdf", () => ThambiHost.NoteAsPdfAsync(document, title)) is { } said) Say(said);
    }

    private static bool IsSentToPhone => Host.PhoneSync.Status is { IsOn: true } sending && sending.Kinds.Contains(SyncGroup.Notes);

    /// <param name="id">Null for the new note on the desk that was never saved.</param>
    public async void AskToDelete(Guid? id, string title)
    {
        if (!await PageDialog.ConfirmAsync(this, $"Delete {title}?",
                id is null ? "This note was not saved as a file yet, so it can't be brought back." : PhoneSyncWords.NoteDeletion(IsSentToPhone), "Delete note")) return;
        // The desk says when it doesn't work.
        await SwitchAsync(() => Desk.Delete(id));
    }
}
