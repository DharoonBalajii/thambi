using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Library;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace Thambi.App.Pages;

/// <summary>
/// The student's materials by subject (LibraryPage.swift): add files and folders, open, practise,
/// move, read with AI, remove. Adding and reading go on in the background (LibraryImport and
/// PageReader), so this page only shows them and can be left meanwhile. Notes have their own page.
/// </summary>
public sealed partial class LibraryPage : Page, IMadeAgain
{
    /// <summary>With more materials than this the subjects start closed, so that the page opens at once.</summary>
    private const int MostShownAtOnce = 60;

    /// <summary>Which subjects the student opened or closed, until Thambi is closed.</summary>
    private static readonly Dictionary<string, bool> Opened = [];

    /// <summary>A subject on the page. Its rows are made when it is opened, and again when its materials changed.</summary>
    private sealed class SubjectPart
    {
        public required string Subject { get; init; }
        public required Expander Box { get; init; }
        public required TextBlock Counts { get; init; }
        public required StackPanel Rows { get; init; }
        public MapChoice? Map { get; set; }
        public IReadOnlyList<StudyMaterial> Materials { get; set; } = [];
        public bool HasRows { get; set; }
    }

    /// <summary>The buttons for the concept map of a subject. They stay when a map is drawn, so the keyboard keeps its place.</summary>
    private sealed record MapChoice(StackPanel Box, Button Open, Button Draw);

    private readonly List<SubjectPart> _parts = [];
    private readonly DispatcherQueueTimer _later;
    /// <summary>1 while the list is about to be shown again: an import changes the library with every file.</summary>
    private int _isRefreshComing;
    private ImportReport? _announcedImport;
    private PageReadResult? _announcedReading;
    /// <summary>A sentence of this page itself, such as "The original file couldn't be opened".</summary>
    private string? _problem;
    /// <summary>That sentence only says what is going on, so there is nothing to answer.</summary>
    private bool _isLooking;

    public LibraryPage()
    {
        InitializeComponent();
        _later = DispatcherQueue.CreateTimer();
        _later.Interval = TimeSpan.FromSeconds(1);
        _later.IsRepeating = false;
        _later.Tick += (_, _) => ShowMaterials();
        // What ended while the student was elsewhere is on the page, and needs no announcement.
        _announcedImport = Host.Import.Last;
        _announcedReading = Host.Pages.Last;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ShowMaterials();
        ShowImport();
        ShowReading();
    }

    public bool IsAsNew => SubjectBox.Text.Length == 0 && _problem is null && !_isLooking;

    private static ThambiHost Host => App.Host;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come again without an Unloaded in between.
        StopListening();
        Host.Library.Changed += OnLibraryChanged;
        Host.Import.Changed += OnImportChanged;
        Host.Pages.Changed += OnReadingChanged;
        Host.ConceptMaps.Changed += OnMapsChanged;
        ShowMaterials();
        ShowMaps();
        ShowImport();
        ShowReading();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopListening();

    private void StopListening()
    {
        _later.Stop();
        Host.Library.Changed -= OnLibraryChanged;
        Host.Import.Changed -= OnImportChanged;
        Host.Pages.Changed -= OnReadingChanged;
        Host.ConceptMaps.Changed -= OnMapsChanged;
    }

    // These come from any thread.
    private void OnLibraryChanged()
    {
        if (Interlocked.Exchange(ref _isRefreshComing, 1) == 1) return;
        var isQueued = DispatcherQueue.TryEnqueue(() =>
        {
            if (Host.Import.IsRunning && IsLoaded) _later.Start();
            else ShowMaterials();
        });
        if (!isQueued) Volatile.Write(ref _isRefreshComing, 0);
    }

    private void OnImportChanged() => DispatcherQueue.TryEnqueue(ShowImport);
    private void OnReadingChanged() => DispatcherQueue.TryEnqueue(ShowReading);
    private void OnMapsChanged() => DispatcherQueue.TryEnqueue(ShowMaps);

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    // ---- The materials ----

    private void ShowMaterials()
    {
        // First, so that a change from here on asks for another time.
        Volatile.Write(ref _isRefreshComing, 0);
        var materials = Host.Library.Materials.Where(material => material.Kind != MaterialKind.Note).ToArray();
        SummaryText.Text = materials.Length == 0 ? "Thambi answers from what you add here and says where each answer came from." : LibraryText.Summary(materials);

        var subjects = materials.GroupBy(material => material.Subject).OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase).ToArray();
        foreach (var gone in _parts.Where(part => subjects.All(group => group.Key != part.Subject)).ToArray())
        {
            _parts.Remove(gone);
            SubjectList.Children.Remove(gone.Box);
        }
        for (var place = 0; place < subjects.Length; place++)
        {
            var subject = subjects[place].Key;
            var shown = subjects[place].OrderBy(material => material.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var part = _parts.Find(known => known.Subject == subject);
            if (part is null)
            {
                part = NewPart(subject, Opened.GetValueOrDefault(subject, materials.Length <= MostShownAtOnce));
                _parts.Insert(place, part);
                SubjectList.Children.Insert(place, part.Box);
            }
            // Rows that are still right stay, and with them the keyboard's place.
            else if (part.Materials.SequenceEqual(shown)) continue;
            part.Materials = shown;
            part.Counts.Text = LibraryText.Counts(shown);
            part.HasRows = false;
            if (part.Box.IsExpanded) ShowRows(part);
            else
            {
                part.Rows.Children.Clear();
                part.Map = null;
            }
        }
        ShowIfEmpty();
    }

    private void ShowIfEmpty() => EmptyPart.Visibility = Shown(_parts.Count == 0 && !Host.Import.IsRunning);

    private SubjectPart NewPart(string subject, bool isOpen)
    {
        var counts = new TextBlock { Style = HintStyle };
        var header = new StackPanel { Padding = new Thickness(0, 8, 0, 8) };
        header.Children.Add(new TextBlock { Text = subject, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
        header.Children.Add(counts);
        var rows = new StackPanel { Spacing = 12 };
        var box = new Expander
        {
            Header = header,
            Content = rows,
            IsExpanded = isOpen,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(box, subject);
        var part = new SubjectPart { Subject = subject, Box = box, Counts = counts, Rows = rows };
        box.Expanding += (_, _) =>
        {
            Opened[subject] = true;
            ShowRows(part);
        };
        box.Collapsed += (_, _) => Opened[subject] = false;
        return part;
    }

    private static Style HintStyle => (Style)Application.Current.Resources["ThambiHintStyle"];

    private void ShowRows(SubjectPart part)
    {
        if (part.HasRows) return;
        part.HasRows = true;
        part.Rows.Children.Clear();
        foreach (var material in part.Materials) part.Rows.Children.Add(Row(material));
        part.Map = NewMapChoice(part.Subject);
        ShowMap(part);
        part.Rows.Children.Add(part.Map.Box);
        part.Rows.Children.Add(MemoryChoice(part.Subject));
    }

    // ---- The concept map of a subject ----

    private static MapChoice NewMapChoice(string subject)
    {
        var open = SmallButton("Open concept map", $"Open the concept map of {subject}", () => Host.ConceptMaps.Open(subject));
        var draw = SmallButton("", "", () => _ = Host.ConceptMaps.DrawAsync(subject));
        var buttons = new WrapRow();
        buttons.Children.Add(open);
        buttons.Children.Add(draw);
        var box = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
        box.Children.Add(buttons);
        box.Children.Add(new TextBlock { Text = "Drawing a map uses one question. Opening it again is free.", Style = HintStyle });
        return new MapChoice(box, open, draw);
    }

    private void ShowMaps()
    {
        foreach (var part in _parts) ShowMap(part);
    }

    /// <summary>Only for a subject with something to draw a map from, or with a map that is kept.</summary>
    private static void ShowMap(SubjectPart part)
    {
        if (part.Map is not { } map) return;
        var (hasMap, canDraw) = (Host.ConceptMaps.HasMap(part.Subject), Host.ConceptMaps.CanDraw(part.Subject));
        map.Box.Visibility = Shown(hasMap || canDraw);
        map.Open.Visibility = Shown(hasMap);
        map.Draw.Visibility = Shown(canDraw);
        map.Draw.Content = hasMap ? "Draw it again" : "Draw a concept map";
        map.Draw.IsEnabled = Host.ConceptMaps.SubjectBeingDrawn is null;
        AutomationProperties.SetName(map.Draw, $"{(hasMap ? "Draw the concept map again" : "Draw a concept map")} of {part.Subject}, uses one question");
    }

    private Grid Row(StudyMaterial material)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = material.Title, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock { Text = LibraryText.Detail(material), Style = HintStyle });
        if (material.LooksGarbled && PageReader.CanRead(material))
        {
            var read = new HyperlinkButton { Content = "Text looks unreadable. Read it with AI", Padding = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(read, $"Read {material.Title} with AI. Its text looks unreadable.");
            read.Click += (_, _) => AskToRead(material);
            words.Children.Add(read);
        }
        row.Children.Add(words);

        Place(row, 1, SmallButton("Open", $"Open {material.Title}", () => App.Main.Open("source", new OpenSource(material.Id, null, ""))));
        var quiz = SmallButton("Quiz me", $"Quiz me on {material.Title}", () => App.Main.Open("practice", new StartQuiz(material.Subject, material.Id)));
        quiz.IsEnabled = material.PassageCount > 0;
        Place(row, 2, quiz);

        var more = new Button { Content = new SymbolIcon(Symbol.More), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(more, $"More for {material.Title}");
        ToolTipService.SetToolTip(more, "More");
        // Made when it is opened, so that it knows the subjects of that moment.
        more.Click += (_, _) => Menu(material).ShowAt(more);
        Place(row, 3, more);
        return row;
    }

    private static Button SmallButton(string text, string name, Action action)
    {
        var button = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static void Place(Grid row, int column, FrameworkElement element)
    {
        Grid.SetColumn(element, column);
        row.Children.Add(element);
    }

    /// <summary>Everything else that can be done with a material. A new one is one more line here.</summary>
    private MenuFlyout Menu(StudyMaterial material)
    {
        var menu = new MenuFlyout();
        void Add(string text, Action action, bool isEnabled = true)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = isEnabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Make flashcards", () => App.Main.Open("practice", new StartCards(material.Id)), material.PassageCount > 0);
        var mayWrite = material.PassageCount > 0 && Host.Revisions.TitleBeingWritten is null;
        void Write() => _ = Host.Revisions.WriteAsync(material);
        if (Host.Revisions.NoteFor(material) is { } revision)
        {
            Add("Listen to a revision", () => Host.Revisions.Read(revision));
            Add("Make a new one (uses one question)", Write, mayWrite);
        }
        else Add("Listen to a revision (uses one question)", Write, mayWrite);
        if (PageReader.CanRead(material)) Add("Read pages with AI", () => AskToRead(material), Host.Pages.Current is null);
        if (StudyLibrary.MayOpenInProgram(Path.GetExtension(material.SourcePath))) Add("Open in the usual program", () => OpenInProgram(material));

        var move = new MenuFlyoutSubItem { Text = "Move to" };
        foreach (var subject in Host.Library.Subjects.Where(subject => subject != material.Subject))
        {
            var item = new MenuFlyoutItem { Text = subject };
            item.Click += (_, _) => Change(() => Host.Library.Move(material.Id, subject));
            move.Items.Add(item);
        }
        if (move.Items.Count > 0) move.Items.Add(new MenuFlyoutSeparator());
        var another = new MenuFlyoutItem { Text = "Another subject" };
        another.Click += (_, _) => AskForSubject(material);
        move.Items.Add(another);
        menu.Items.Add(move);

        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Remove from library", () => AskToRemove(material));
        return menu;
    }

    private void OpenInProgram(StudyMaterial material)
    {
        if (!Host.OpenInUsualProgram(material.SourcePath))
            App.Main.ShowNotice($"{material.Title} couldn't be opened. If you moved the file, open it here and choose it again.");
    }

    /// <summary>The library writes its files with every change, so not on the UI thread; and that can fail.</summary>
    private static async void Change(Action change)
    {
        try { await Task.Run(change); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Host.Log.Warn($"A change to the library could not be saved: {error.GetType().Name}");
            App.Main.ShowNotice("That couldn't be saved. Check there is free space, then try again.");
        }
    }

    private async void AskForSubject(StudyMaterial material)
    {
        var name = new TextBox { Header = "Subject", PlaceholderText = "For example DBMS or Physics", MaxLength = 40 };
        var answer = await PageDialog.ShowAsync(this, new ContentDialog
        {
            Title = $"Move {material.Title}",
            Content = name,
            PrimaryButtonText = "Move",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        });
        var subject = name.Text.Trim();
        if (answer == ContentDialogResult.Primary && subject.Length > 0) Change(() => Host.Library.Move(material.Id, subject));
    }

    private async void AskToRemove(StudyMaterial material)
    {
        if (await PageDialog.ConfirmAsync(this, $"Remove {material.Title} from your library?",
                "Its passages are deleted from Thambi, so answers and quizzes no longer use it. The original file stays where it is, and so do the flashcards made from it.", "Remove"))
            Change(() => Host.Library.Remove(material.Id));
    }

    /// <summary>"Keep DBMS in memory": every question about the subject then sees all of it.</summary>
    private static StackPanel MemoryChoice(string subject)
    {
        var isKept = Host.Settings.Current.MemorySubjects.Contains(subject);
        var explanation = new TextBlock { Text = LibraryText.MemoryExplanation(subject, isKept), Style = HintStyle };
        var box = new CheckBox { Content = new TextBlock { Text = $"Keep {subject} in memory", TextWrapping = TextWrapping.Wrap }, IsChecked = isKept };
        AutomationProperties.SetName(box, $"Keep {subject} in memory");
        // Click, not Checked: that one also comes when the box is put back below.
        box.Click += (_, _) =>
        {
            var keep = box.IsChecked == true;
            try
            {
                Host.Settings.Update(s => s with
                {
                    MemorySubjects = keep ? s.MemorySubjects.Append(subject).Distinct().ToList() : s.MemorySubjects.Where(other => other != subject).ToList(),
                });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                keep = !keep;
                box.IsChecked = keep;
                App.Main.ShowNotice("That choice couldn't be saved. Check there is free space, then try again.");
            }
            explanation.Text = LibraryText.MemoryExplanation(subject, keep);
        };
        var part = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        part.Children.Add(box);
        part.Children.Add(explanation);
        return part;
    }

    // ---- Adding ----

    private async void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var type in new[] { ".pdf", ".pptx", ".docx", ".rtf", ".odt", ".txt", ".md", ".csv", ".html", ".htm", ".png", ".jpg", ".jpeg", ".heic", ".webp", ".tiff", ".bmp", ".gif" })
            picker.FileTypeFilter.Add(type);
        IReadOnlyList<string> paths;
        try
        {
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
            paths = (await picker.PickMultipleFilesAsync() ?? []).Select(file => file.Path).ToArray();
        }
        catch (Exception error)
        {
            CouldNotChoose(error);
            return;
        }
        Import(paths);
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        // Windows refuses to show the picker without a filter.
        picker.FileTypeFilter.Add("*");
        string? path;
        try
        {
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
            path = (await picker.PickSingleFolderAsync())?.Path;
        }
        catch (Exception error)
        {
            CouldNotChoose(error);
            return;
        }
        if (path is not null) Import([path]);
    }

    private static void CouldNotChoose(Exception error)
    {
        // An async void handler that throws takes the whole app down.
        Host.Log.Warn($"Choosing files failed: {error.GetType().Name}");
        App.Main.ShowNotice("Windows couldn't show the files. Drop them on this page instead.");
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Host.Import.IsRunning || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Add to your library";
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (Host.Import.IsRunning || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        IReadOnlyList<string> paths;
        try { paths = (await e.DataView.GetStorageItemsAsync()).Select(item => item.Path).ToArray(); }
        catch (Exception error)
        {
            Host.Log.Warn($"Dropped files could not be taken: {error.GetType().Name}");
            App.Main.ShowNotice("Those files couldn't be taken. Save them on this PC first, then add them.");
            return;
        }
        finally { deferral.Complete(); }
        Import(paths);
    }

    private void Import(IReadOnlyList<string> paths)
    {
        // A picture dragged out of a browser has no place on this PC.
        var files = paths.Where(path => !string.IsNullOrEmpty(path)).ToArray();
        if (files.Length == 0)
        {
            if (paths.Count > 0) App.Main.ShowNotice("Those files couldn't be taken. Save them on this PC first, then add them.");
            return;
        }
        // Never throws, and says how it went in Host.Import.Last.
        _ = Host.Import.AddAsync(files, string.IsNullOrWhiteSpace(SubjectBox.Text) ? null : SubjectBox.Text.Trim());
    }

    private void ShowImport()
    {
        var isRunning = Host.Import.IsRunning;
        var progress = Host.Import.Progress;
        var report = Host.Import.Last;
        ImportPart.Visibility = Shown(isRunning || report is not null);
        AddButton.IsEnabled = AddFolderButton.IsEnabled = !isRunning;
        ImportBar.Visibility = Shown(isRunning);
        if (isRunning)
        {
            ImportBar.IsIndeterminate = progress is null;
            ImportBar.Value = progress is { Total: > 0 } ? (double)progress.Done / progress.Total : 0;
            ImportTitle.Text = progress is null ? "Looking for files" : $"Adding {progress.Total} {(progress.Total == 1 ? "file" : "files")}, {progress.Done} done";
            ImportText.Text = progress is { CurrentFile.Length: > 0 } ? $"Reading {progress.CurrentFile}" : "";
            ImportButton.Content = "Stop";
        }
        else if (report is not null)
        {
            ImportTitle.Text = report.Title;
            ImportText.Text = string.Join('\n', report.Details);
            ImportButton.Content = "OK";
            if (!ReferenceEquals(report, _announcedImport)) Announcement.Say(SubjectBox, report.Title);
        }
        _announcedImport = report;
        ImportText.Visibility = Shown(ImportText.Text.Length > 0);
        ShowIfEmpty();
    }

    private void OnImportButton(object sender, RoutedEventArgs e)
    {
        if (Host.Import.IsRunning) Host.Import.Stop();
        else Host.Import.DismissLast();
    }

    // ---- Reading pages with AI ----

    private async void AskToRead(StudyMaterial material)
    {
        try { await AskToReadAsync(material); }
        catch (Exception error)
        {
            Host.Log.Warn($"Reading pages with AI could not be prepared: {error.GetType().Name}");
            Say("The pages couldn't be looked at. Try again.");
        }
    }

    /// <summary>First how many pages, about what they cost and what they use of the day. Nothing is sent before the student agrees.</summary>
    private async Task AskToReadAsync(StudyMaterial material)
    {
        if (Host.Pages.Current is not null) return;
        if (!Host.IsCloudReady)
        {
            Say("Sign in to Thambi in Settings to read pages with AI.");
            return;
        }
        Say($"Looking at the pages of {material.Title}", isLooking: true);
        var limits = Host.DailyLimitsAsync();
        var pages = await Host.Pages.PagesAsync(material);
        if (pages.Problem is { } problem)
        {
            Say(problem);
            return;
        }
        // The limits are good to know, not worth a long wait.
        int? picturesLeft = null;
        if (await Task.WhenAny(limits, Task.Delay(TimeSpan.FromSeconds(3))) == limits && limits.IsCompletedSuccessfully) picturesLeft = limits.Result?.PicturesLeft;
        Say(null);

        var chosen = pages.PicturePages.Count > 0 ? pages.PicturePages : pages.AllPages;
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = "Pictures of these pages go to the AI service, which writes out their text. Use it for Tamil, Hindi and other Indian scripts, or handwriting this PC couldn't read. Up to 30 pages at a time.",
            TextWrapping = TextWrapping.Wrap,
        });
        var uses = new TextBlock { TextWrapping = TextWrapping.Wrap };
        void ShowUse() => uses.Text = LibraryText.PicturesUsed(Math.Min(chosen.Count, StudyPageReading.MaximumPagesAtOnce), picturesLeft);
        void Offer(string? title, IReadOnlyList<int> these)
        {
            if (title is null) return;
            var choice = new RadioButton { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }, GroupName = "PagesToSend", IsChecked = ReferenceEquals(these, chosen) };
            AutomationProperties.SetName(choice, title);
            choice.Checked += (_, _) =>
            {
                chosen = these;
                ShowUse();
            };
            content.Children.Add(choice);
        }
        Offer(pages.PicturePagesTitle, pages.PicturePages);
        Offer(pages.AllPagesTitle, pages.AllPages);
        ShowUse();
        content.Children.Add(uses);

        var answer = await PageDialog.ShowAsync(this, new ContentDialog
        {
            Title = $"Read {material.Title} with AI?",
            Content = new ScrollViewer { Content = content },
            PrimaryButtonText = "Send",
            IsPrimaryButtonEnabled = picturesLeft is not <= 0,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        });
        if (answer != ContentDialogResult.Primary) return;
        var most = picturesLeft is { } left ? Math.Min(left, StudyPageReading.MaximumPagesAtOnce) : StudyPageReading.MaximumPagesAtOnce;
        // It goes on when the student leaves this page; how it ended is in Host.Pages.Last.
        await Host.Pages.ReadAsync(material.Id, chosen.Take(most).ToArray());
    }

    private void Say(string? problem, bool isLooking = false)
    {
        (_problem, _isLooking) = (problem, isLooking);
        ShowReading();
    }

    private void ShowReading()
    {
        var current = Host.Pages.Current;
        var last = Host.Pages.Last;
        ReadingPart.Visibility = Shown(current is not null || last is not null || _problem is not null);
        ReadingBar.Visibility = Shown(current is not null);
        ReadingButton.Visibility = Shown(current is not null || !_isLooking);
        if (current is not null)
        {
            (_problem, _isLooking) = (null, false);
            ReadingBar.Value = current.Count == 0 ? 0 : (double)(current.Number - 1) / current.Count;
            ReadingTitle.Text = $"Reading {current.Text}";
            ReadingText.Text = "What was read is kept when you stop.";
            ReadingButton.Content = "Stop";
        }
        else if (_problem is not null)
        {
            ReadingTitle.Text = _problem;
            ReadingText.Text = "";
            ReadingButton.Content = "OK";
        }
        else if (last is not null)
        {
            ReadingTitle.Text = last.Message ?? $"{last.Title}: {last.PagesRead} {(last.PagesRead == 1 ? "page" : "pages")} read.";
            ReadingText.Text = last.Rupees > 0 ? $"This cost about {StudyCost.Label(last.Rupees)}." : "";
            ReadingButton.Content = "OK";
            if (!ReferenceEquals(last, _announcedReading)) Announcement.Say(SubjectBox, ReadingTitle.Text);
        }
        _announcedReading = last;
        ReadingText.Visibility = Shown(ReadingText.Text.Length > 0);
    }

    private void OnReadingButton(object sender, RoutedEventArgs e)
    {
        if (Host.Pages.Current is not null) Host.Pages.Stop();
        else if (_problem is not null) Say(null);
        else Host.Pages.DismissLast();
    }
}
