using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Thambi.App.Controls;
using Thambi.Core.Ask;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Privacy;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Ask;
using Thambi.Services.Storage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using VirtualKey = Windows.System.VirtualKey;

namespace Thambi.App.Pages;

/// <summary>
/// A typed conversation (AskPage.swift): with the library, answered here with numbered sources, or
/// about the screen, spoken with pointing exactly like the shortcut. The conversation itself is in
/// <see cref="StudyChatSession"/>, so going to another page while an answer is written loses nothing.
/// This page shows it and passes on what the student does.
/// </summary>
public sealed partial class AskPage : Page, IShowsRequest, IMadeAgain
{
    /// <summary>Closer to the end than this counts as being at the end.</summary>
    private const double EndMargin = 40;
    private const int MostSkills = 7;

    private MainWindow? _window;
    private readonly Dictionary<Guid, AskPageMessage> _rows = [];
    private IReadOnlyList<string> _subjects = [];
    private IReadOnlyList<string>? _recentFiles;
    private bool _hasMaterials;
    private bool _wasAnswering;
    /// <summary>An answer changes many times a second, more often than it has to be shown.</summary>
    private readonly AnswerPace _pace = new();
    private readonly DispatcherQueueTimer _refreshLater;
    /// <summary>The end of the conversation is kept in view, until the student scrolls up.</summary>
    private bool _followsEnd = true;
    private double _lastOffset;
    /// <summary>True while the page itself moves the switch.</summary>
    private bool _isShowingKeep;
    private bool _isHistoryShown;
    private int _historySearches;
    private SavedConversation? _deleted;

    public AskPage()
    {
        InitializeComponent();
        foreach (var format in StudyAnswerFormatRules.All) FormatBox.Items.Add(format.Title());
        foreach (var language in StudyLanguageRules.All) LanguageBox.Items.Add(language.Title());
        _refreshLater = DispatcherQueue.CreateTimer();
        _refreshLater.IsRepeating = false;
        _refreshLater.Tick += (_, _) => Refresh();
        ShortcutHint.Text = $"Hold {Host.Settings.Shortcut.DisplayText()} anywhere and ask out loud. Thambi looks at your screen, answers and points. {PushToTalkShortcut.TypeQuestionShortcutDisplayText} opens this box.";
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ShowMaterials();
        Refresh();
    }

    private static ThambiHost Host => App.Host;
    private static StudyChatSession Chat => App.Host.Chat;

    protected override void OnNavigatedTo(NavigationEventArgs e) => _window = e.Parameter as MainWindow;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come again without an Unloaded in between.
        StopListening();
        Chat.Changed += OnChatChanged;
        Host.Library.Changed += OnLibraryChanged;
        Host.Settings.Changed += OnSettingsChanged;
        Host.Eye.Changed += OnChatChanged;
        Host.Conversations.Changed += OnConversationsChanged;
        ShowMaterials();
        Refresh();
        ShowKeptNotice();
        FocusQuestionBox();
        // Needed for the list, and so that a new conversation knows how many there are.
        _ = Host.Conversations.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopListening();

    private void StopListening()
    {
        _refreshLater.Stop();
        Chat.Changed -= OnChatChanged;
        Host.Library.Changed -= OnLibraryChanged;
        Host.Settings.Changed -= OnSettingsChanged;
        Host.Eye.Changed -= OnChatChanged;
        Host.Conversations.Changed -= OnConversationsChanged;
    }

    /// <summary>The conversation is in the session, and a page that is made again shows its end. A question about
    /// the screen that fails comes back into the box, so an answer has to be there first.</summary>
    public bool IsAsNew => QuestionBox.Text.Length == 0 && !_isHistoryShown && _followsEnd && !Chat.IsAnswering;

    // ---- What other pages and the shortcut ask of it ----

    public void FocusQuestionBox() => QuestionBox.Focus(FocusState.Programmatic);

    /// <summary>What <see cref="ShowHeardQuestion"/> shows, or null.</summary>
    public string? HeardQuestion => HeardPart.Visibility == Visibility.Visible ? HeardText.Text : null;

    public void ShowHeardQuestion(string text)
    {
        HeardText.Text = text;
        HeardPart.Visibility = Visibility.Visible;
    }

    public void Show(object what)
    {
        switch (what)
        {
            // Put in the box, not sent: a question costs the student one of the day's. Sent only when
            // they wrote it themselves and pressed Ask on Today.
            case AskAbout about:
                if (about.Subject is { } subject && Host.Library.Subjects.Contains(subject)) Chat.Subject = subject;
                ShowHistory(false);
                PutInBox(about.Question);
                if (about.AskNow) AskNotes();
                break;
            case OpenConversation open:
                _ = OpenAsync(open.Id);
                break;
        }
    }

    private async Task OpenAsync(Guid id)
    {
        await Host.Conversations.LoadAsync();
        if (Host.Conversations.Find(id) is not { } conversation) return;
        ShowHistory(false);
        _followsEnd = true;
        Chat.Open(conversation);
        FocusQuestionBox();
    }

    private void PutInBox(string text)
    {
        QuestionBox.Text = text;
        QuestionBox.SelectionStart = QuestionBox.Text.Length;
        FocusQuestionBox();
    }

    // ---- Showing the conversation ----

    // These come from any thread.
    private void OnChatChanged()
    {
        if (_pace.Changed()) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RefreshInTime);
    }

    /// <summary>At once, but not more than twelve times a second while an answer is being written.</summary>
    private void RefreshInTime()
    {
        var wait = Chat.IsAnswering ? _pace.Wait() : TimeSpan.Zero;
        if (wait == TimeSpan.Zero)
        {
            Refresh();
            return;
        }
        _refreshLater.Interval = wait;
        _refreshLater.Start();
    }

    private void OnSettingsChanged(ThambiSettings settings) => OnChatChanged();

    private void OnLibraryChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        ShowMaterials();
        Refresh();
    });

    private void OnConversationsChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        ShowKeptNotice();
        if (_isHistoryShown) _ = ShowEarlierAsync();
    });

    // ---- When conversations can't be opened or saved ----

    private void ShowKeptNotice()
    {
        var notice = Host.Conversations.Notice;
        KeptBar.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        KeptBar.IsOpen = notice is not null;
        if (notice is not { } shown) return;
        KeptBar.Message = shown.Words();
        KeptBar.IsClosable = shown.CanBeDismissed();
        StartAgainButton.Visibility = shown == KeptConversationsNotice.NotOpenNow ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnKeptBarClosed(InfoBar sender, object args) => Host.Conversations.DismissNotice();

    private async void OnStartAgain(object sender, RoutedEventArgs e)
    {
        var question = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Start a new list?",
            Content = "Do this only if they still can't be opened after Windows was started again. The saved conversations, and your friends and messages on this PC, stay in Thambi's folder, but Thambi won't open them any more. New ones are kept from now on.",
            PrimaryButtonText = "Start a new list",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        try { if (await question.ShowAsync() != ContentDialogResult.Primary) return; }
        catch (COMException) { return; /* another question was already open */ }
        if (!await Host.Conversations.StartAgainAsync()) App.Main.ShowNotice("That didn't work. Try again in a moment.");
    }

    private void Refresh()
    {
        _refreshLater.Stop();
        _pace.Showing();
        var messages = Chat.Messages;
        var isAnswering = Chat.IsAnswering;
        var settings = Host.Settings.Current;

        var there = messages.Select(message => message.Id).ToHashSet();
        foreach (var gone in _rows.Keys.Where(id => !there.Contains(id)).ToArray())
        {
            Conversation.Children.Remove(_rows[gone]);
            _rows.Remove(gone);
        }
        // New ones only ever come at the end.
        foreach (var message in messages)
        {
            if (!_rows.TryGetValue(message.Id, out var row))
            {
                row = new AskPageMessage();
                _rows.Add(message.Id, row);
                Conversation.Children.Add(row);
            }
            row.Show(message, Chat.MayAskAgain(message.Id), Chat.MayGoOn(message.Id), settings.StudyMode.MayWrite(), _hasMaterials);
        }

        // It appears word by word, so Narrator is told once when it is whole.
        if (_wasAnswering && !isAnswering && messages.Count > 0 && !messages[^1].IsStudent)
            Announcement.Say(QuestionBox, messages[^1].ErrorText ?? (messages[^1].Text.Length > 0 ? "Answer ready" : "Stopped"));
        _wasAnswering = isAnswering;

        AskNotesButton.IsEnabled = AskScreenButton.IsEnabled = !isAnswering;
        StopButton.Visibility = Shown(isAnswering);
        NewButton.IsEnabled = messages.Count > 0;
        ShowParts(messages.Count == 0);
        ShowChoices(settings);
        ShowFile(settings);
        ScreenHint.Text = $"{ScreenEye.ClosedStatus}. To ask about it, turn on \"{ScreenEye.Title}\" in Settings.";
        ScreenHint.Visibility = Shown(Host.Eye.IsClosed);
        KeysHint.Text = "Enter asks your notes, Ctrl + Enter asks about your screen. " + settings.StudyMode switch
        {
            StudyMode.Restricted => "Restricted: only your materials, hints not finished work.",
            StudyMode.Read => "Read: Thambi explains, it doesn't save anything.",
            _ => "Write: you can save answers as notes.",
        };
        QuestionBox.PlaceholderText = settings.StudyMode == StudyMode.Restricted ? "Ask about your materials" : "Ask a question";
    }

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowParts(bool isEmpty)
    {
        HistoryPart.Visibility = Shown(_isHistoryShown);
        Scroller.Visibility = Shown(!_isHistoryShown && !isEmpty);
        EmptyPart.Visibility = Shown(!_isHistoryShown && isEmpty);
        HistoryButton.Content = _isHistoryShown ? "Back" : "Earlier";
        AutomationProperties.SetName(HistoryButton, _isHistoryShown ? "Back to the conversation" : "Earlier conversations");
    }

    /// <summary>What depends on the library: the subjects to choose from, and the words around them.</summary>
    private void ShowMaterials()
    {
        var materials = Host.Library.Materials;
        _hasMaterials = materials.Count > 0;
        var subjects = Host.Library.Subjects;
        if (Chat.Subject is { } chosen && !subjects.Contains(chosen)) Chat.Subject = null;
        if (SubjectBox.Items.Count == 0 || !subjects.SequenceEqual(_subjects))
        {
            _subjects = subjects.ToArray();
            SubjectBox.Items.Clear();
            SubjectBox.Items.Add("All subjects");
            foreach (var subject in _subjects) SubjectBox.Items.Add(subject);
        }
        ShowScope();
        EmptyTitle.Text = _hasMaterials ? "What are you studying?" : "Add what you study, then ask";
        AddMaterialsButton.Visibility = Shown(!_hasMaterials);
    }

    private void ShowScope()
    {
        var subject = Chat.Subject;
        var count = Host.Library.Materials.Count(material => subject is null || material.Subject == subject);
        ScopeText.Text = count == 0
            ? $"Searching {subject ?? "your library"}: nothing added yet"
            : $"Searching {subject ?? "all subjects"}: {count} material{(count == 1 ? "" : "s")}";
        EmptyText.Text = _hasMaterials
            ? $"Answers come from {subject ?? "your library"}, with the page. Type / for a skill."
            : "Answers come from your own notes and books, with the page each one is from.";
    }

    /// <summary>The three choices, as the conversation and the settings have them now.</summary>
    private void ShowChoices(ThambiSettings settings)
    {
        var subject = 0;
        for (var index = 0; index < _subjects.Count; index++)
            if (_subjects[index] == Chat.Subject) subject = index + 1;
        if (SubjectBox.SelectedIndex != subject) SubjectBox.SelectedIndex = subject;
        var format = PlaceOf(StudyAnswerFormatRules.All, Chat.Format);
        if (FormatBox.SelectedIndex != format) FormatBox.SelectedIndex = format;
        var language = PlaceOf(StudyLanguageRules.All, settings.AnswerLanguage);
        if (LanguageBox.SelectedIndex != language) LanguageBox.SelectedIndex = language;
    }

    private static int PlaceOf<T>(IReadOnlyList<T> all, T wanted) where T : struct, Enum
    {
        for (var index = 0; index < all.Count; index++)
            if (EqualityComparer<T>.Default.Equals(all[index], wanted)) return index;
        return 0;
    }

    // The boxes raise these also when the page sets them. Then nothing differs, and nothing is saved.

    private void OnSubjectChosen(object sender, SelectionChangedEventArgs e)
    {
        var index = SubjectBox.SelectedIndex;
        if (index < 0 || index > _subjects.Count) return;
        var subject = index == 0 ? null : _subjects[index - 1];
        if (subject != Chat.Subject) Chat.Subject = subject;
        // Also when the search or another page chose it: the line above the conversation names it.
        ShowScope();
    }

    private void OnFormatChosen(object sender, SelectionChangedEventArgs e)
    {
        if (FormatBox.SelectedIndex < 0) return;
        var format = StudyAnswerFormatRules.All[FormatBox.SelectedIndex];
        if (format != Chat.Format) Chat.Format = format;
    }

    private void OnLanguageChosen(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedIndex < 0) return;
        var language = StudyLanguageRules.All[LanguageBox.SelectedIndex];
        if (language != Host.Settings.Current.AnswerLanguage) Save(s => s with { AnswerLanguage = language });
    }

    private static bool Save(Func<ThambiSettings, ThambiSettings> change)
    {
        try
        {
            Host.Settings.Update(change);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Main.ShowNotice("That choice couldn't be saved. Check there is free space, then try again.");
            return false;
        }
    }

    // ---- Keeping the end in view ----

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        // By direction: the answer can grow between a move and this event, and then the end is far
        // away although nobody scrolled up.
        var offset = Scroller.VerticalOffset;
        if (offset < _lastOffset - 1) _followsEnd = false;
        if (offset >= Scroller.ScrollableHeight - EndMargin) _followsEnd = true;
        _lastOffset = offset;
    }

    private void OnConversationGrew(object sender, SizeChangedEventArgs e)
    {
        // The scroll viewer learns the new height only after this, so the move waits for it.
        if (_followsEnd) DispatcherQueue.TryEnqueue(() => Scroller.ChangeView(null, Scroller.ScrollableHeight, null, true));
    }

    // ---- Asking ----

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>Before the box sees the key, or Enter would already have made a new line.</summary>
    private void OnQuestionKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || IsDown(VirtualKey.Shift)) return;
        e.Handled = true;
        if (IsDown(VirtualKey.Control)) OnAskScreen(sender, e);
        else AskNotes();
    }

    private void OnAskNotes(object sender, RoutedEventArgs e) => AskNotes();

    private void AskNotes()
    {
        if (Chat.IsAnswering) return;
        var (question, completed) = StudyChatRules.OnEnter(QuestionBox.Text, Host.Skills.Skills, Chat.Subject);
        if (completed is not null) PutInBox(completed);
        if (question is not null) Ask(question);
    }

    private void Ask(string question)
    {
        GetReady();
        _ = Chat.AskAsync(question);
        SayAnswerFromHere();
    }

    /// <summary>An answer from this PC is there at once, so <see cref="Refresh"/> never sees it being written.</summary>
    private void SayAnswerFromHere()
    {
        if (Chat.Messages is [.., { HereLine: not null } answer]) Announcement.Say(QuestionBox, answer.IsSum ? answer.Text : "Answer ready");
    }

    private void GetReady()
    {
        QuestionBox.Text = "";
        HeardPart.Visibility = Visibility.Collapsed;
        ShowHistory(false);
        _followsEnd = true;
    }

    private async void OnAskScreen(object sender, RoutedEventArgs e)
    {
        var typed = QuestionBox.Text;
        if (Chat.IsAnswering || string.IsNullOrWhiteSpace(typed)) return;
        if (Host.Eye.IsClosed)
        {
            // The line above the keys says it already. Nothing is sent, so no question is used up.
            Announcement.Say(QuestionBox, ScreenHint.Text);
            return;
        }
        GetReady();
        var before = Chat.Messages;
        await Chat.AskAboutScreenAsync(typed);
        // "Open my notes" and other commands leave nothing here.
        if (ReferenceEquals(before, Chat.Messages)) return;
        SayAnswerFromHere();
        // Nothing came back, so the words are there to ask again.
        if (Chat.Messages is [.., { IsAboutScreen: true, ErrorText: not null }] && QuestionBox.Text.Length == 0) QuestionBox.Text = typed;
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        Chat.Stop();
        // The button goes away, and the keyboard needs somewhere to be.
        FocusQuestionBox();
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        Chat.StartNew();
        ShowHistory(false);
        _followsEnd = true;
        FocusQuestionBox();
    }

    private void OnAddMaterials(object sender, RoutedEventArgs e) => App.Main.Open("library");

    // ---- Skills ----

    private void OnQuestionChanged(object sender, TextChangedEventArgs e)
    {
        var typed = QuestionBox.Text;
        SkillsList.Children.Clear();
        foreach (var skill in (StudySkill.Matches(typed, Host.Skills.Skills) ?? []).Take(MostSkills))
        {
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = skill.Name, TextWrapping = TextWrapping.Wrap });
            words.Children.Add(new TextBlock
            {
                Text = skill.NeedsTopic ? "then type a topic" : skill.Prompt,
                Style = (Style)Application.Current.Resources["ThambiHintStyle"],
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var row = new Button { Content = words, Style = (Style)Application.Current.Resources["ThambiRowButtonStyle"] };
            AutomationProperties.SetName(row, "Skill: " + skill.Name);
            row.Click += (_, _) => Use(skill);
            SkillsList.Children.Add(row);
        }
        SkillsPart.Visibility = Shown(SkillsList.Children.Count > 0);
    }

    private void Use(StudySkill skill)
    {
        var topic = skill.TopicIn(QuestionBox.Text);
        // One that needs a topic waits for it.
        if (topic is null && skill.NeedsTopic) PutInBox($"/{skill.Name} ");
        else if (!Chat.IsAnswering) Ask(skill.Filled(topic, Chat.Subject));
    }

    // ---- A file that goes along ----

    private void ShowFile(ThambiSettings settings)
    {
        var file = Chat.Attachment;
        var reading = Chat.ReadingName;
        FilePart.Visibility = Shown(file is not null || reading is not null);
        FileName.Text = reading ?? file?.Name ?? "";
        FileDetail.Text = reading is not null ? "Reading it on this PC" : file is null ? "" : $"{file.Detail}, goes with each question until you take it off";
        FileToLibraryButton.Visibility = Shown(reading is null && file is not null
            && !Host.Library.Materials.Any(m => string.Equals(m.SourcePath, file.Path, StringComparison.OrdinalIgnoreCase)));
        FileProblem.Text = Chat.AttachmentProblem ?? "";
        FileProblem.Visibility = Shown(FileProblem.Text.Length > 0);

        if (_recentFiles is not null && _recentFiles.SequenceEqual(settings.RecentAskFiles)) return;
        _recentFiles = settings.RecentAskFiles;
        FileMenu.Items.Clear();
        var choose = new MenuFlyoutItem { Text = "Choose a PDF or picture" };
        choose.Click += OnChooseFile;
        FileMenu.Items.Add(choose);
        if (_recentFiles.Count > 0) FileMenu.Items.Add(new MenuFlyoutSeparator());
        foreach (var path in _recentFiles)
        {
            var again = new MenuFlyoutItem { Text = System.IO.Path.GetFileName(path) };
            again.Click += (_, _) => _ = Chat.AttachAsync(path);
            FileMenu.Items.Add(again);
        }
    }

    private async void OnChooseFile(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            foreach (var type in new[] { ".pdf", ".png", ".jpg", ".jpeg", ".webp", ".heic", ".bmp", ".gif", ".tif", ".tiff" }) picker.FileTypeFilter.Add(type);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window ?? App.Main));
            if (await picker.PickSingleFileAsync() is { } file) await Chat.AttachAsync(file.Path);
        }
        catch (Exception) { App.Main.ShowNotice("Windows couldn't open the file list. Try again, or drop the file on this page."); }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        if (e.DragUIOverride is { } look) look.Caption = "Add to your questions";
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        try
        {
            var paths = (await e.DataView.GetStorageItemsAsync()).OfType<StorageFile>().Select(file => file.Path).Where(path => path.Length > 0).ToArray();
            // One at a time. Of several, the first that can go along; none of them says why not.
            var path = Array.Find(paths, StudyChatSession.CanAttach) ?? paths.FirstOrDefault();
            if (path is not null) await Chat.AttachAsync(path);
        }
        catch (Exception) { App.Main.ShowNotice("That file couldn't be read. Try \"Add a file\" instead."); }
    }

    private void OnRemoveFile(object sender, RoutedEventArgs e)
    {
        Chat.RemoveAttachment();
        FocusQuestionBox();
    }

    private async void OnFileToLibrary(object sender, RoutedEventArgs e)
    {
        if (Chat.Attachment is not { } file) return;
        FileToLibraryButton.IsEnabled = false;
        try
        {
            var result = await Host.Library.AddFilesAsync([file.Path], Chat.Subject, null, CancellationToken.None);
            if (result.Added.Count > 0) App.Main.ShowNotice($"{file.Name} is in your library now.");
            else if (result.Failed.Count > 0) App.Main.ShowNotice($"{file.Name} wasn't added: {result.Failed[0].Reason}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Main.ShowNotice("Couldn't save to the library. Check there is free space, then try again.");
        }
        finally { FileToLibraryButton.IsEnabled = true; }
    }

    // ---- Earlier conversations ----

    private void OnHistory(object sender, RoutedEventArgs e)
    {
        ShowHistory(!_isHistoryShown);
        if (_isHistoryShown) HistorySearch.Focus(FocusState.Programmatic);
        else FocusQuestionBox();
    }

    private void ShowHistory(bool isShown)
    {
        if (_isHistoryShown == isShown) return;
        _isHistoryShown = isShown;
        DeletedBar.IsOpen = false;
        _deleted = null;
        _isShowingKeep = true;
        KeepToggle.IsOn = Host.Conversations.IsKeeping;
        _isShowingKeep = false;
        ShowParts(Chat.Messages.Count == 0);
        if (isShown) _ = ShowEarlierAsync();
    }

    private void OnHistorySearch(object sender, TextChangedEventArgs e) => _ = ShowEarlierAsync();

    private async Task ShowEarlierAsync()
    {
        var search = ++_historySearches;
        var words = HistorySearch.Text;
        // Reading three hundred conversations and looking through them is not for the window's thread.
        var (kept, groups) = await Task.Run(async () =>
        {
            await Host.Conversations.LoadAsync();
            var all = Host.Conversations.Conversations;
            return (all.Count, ConversationRules.Grouped(ConversationRules.Search(words, all), DateTimeOffset.Now));
        });
        if (search != _historySearches) return;
        DeleteAllButton.IsEnabled = kept > 0 || Host.Conversations.Notice is not null;
        HistoryList.Children.Clear();
        if (groups.Count == 0)
            HistoryList.Children.Add(new TextBlock
            {
                Text = kept == 0 ? "Conversations you have on Ask collect here." : "No conversation has those words.",
                Style = (Style)Application.Current.Resources["ThambiHintStyle"],
                Margin = new Thickness(0, 12, 0, 0),
            });
        foreach (var (title, items) in groups)
        {
            HistoryList.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["ThambiSectionTitleStyle"] });
            foreach (var conversation in items) HistoryList.Children.Add(EarlierRow(conversation));
        }
    }

    private Grid EarlierRow(SavedConversation conversation)
    {
        var questions = conversation.Messages.Count(message => message.IsStudent);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = conversation.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock
        {
            Text = $"{conversation.Subject ?? "All subjects"}, {questions} question{(questions == 1 ? "" : "s")}",
            Style = (Style)Application.Current.Resources["ThambiHintStyle"],
        });
        var open = new Button { Content = words, Style = (Style)Application.Current.Resources["ThambiRowButtonStyle"] };
        AutomationProperties.SetName(open, "Open: " + conversation.Title);
        open.Click += (_, _) => _ = OpenAsync(conversation.Id);

        var delete = new Button { Content = new SymbolIcon(Symbol.Delete), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(delete, "Delete: " + conversation.Title);
        ToolTipService.SetToolTip(delete, "Delete");
        delete.Click += (_, _) => Delete(conversation);

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(open);
        Grid.SetColumn(delete, 1);
        row.Children.Add(delete);
        return row;
    }

    private void Delete(SavedConversation conversation)
    {
        var isGone = Chat.Delete(conversation.Id);
        _deleted = isGone ? conversation : null;
        DeletedBar.Message = isGone ? $"Deleted: {conversation.Title}" : "That conversation couldn't be deleted. Try again in a moment.";
        UndoButton.Visibility = Shown(isGone);
        DeletedBar.IsOpen = true;
        // Its row is gone, and with it the button the keyboard was on.
        if (isGone) UndoButton.Focus(FocusState.Programmatic);
    }

    private void OnUndoDelete(object sender, RoutedEventArgs e)
    {
        if (_deleted is { } conversation) Host.Conversations.PutBack(conversation);
        _deleted = null;
        DeletedBar.IsOpen = false;
        HistorySearch.Focus(FocusState.Programmatic);
    }

    private void OnKeepToggled(object sender, RoutedEventArgs e)
    {
        var keeps = KeepToggle.IsOn;
        if (_isShowingKeep || keeps == Host.Conversations.IsKeeping || Save(s => s with { KeepConversations = keeps })) return;
        // It couldn't be saved: the switch goes back to what is true.
        _isShowingKeep = true;
        KeepToggle.IsOn = !keeps;
        _isShowingKeep = false;
    }

    private async void OnDeleteAll(object sender, RoutedEventArgs e)
    {
        var question = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Delete every saved conversation?",
            Content = "This can't be undone. Notes you saved from answers stay.",
            PrimaryButtonText = "Delete all",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        try { if (await question.ShowAsync() != ContentDialogResult.Primary) return; }
        catch (COMException) { return; /* another question was already open */ }
        DeletedBar.IsOpen = false;
        _deleted = null;
        if (!Chat.DeleteAll()) App.Main.ShowNotice("Some conversations couldn't be deleted. Try again in a moment.");
    }
}
