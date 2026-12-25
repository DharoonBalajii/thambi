using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Practice;
using Windows.Storage.Pickers;

namespace Thambi.App.Pages;

/// <summary>
/// Skills, routines and longer jobs (SkillsPage.swift on the Mac). The lists, the clock and the work
/// are in <see cref="SkillStore"/> and go on when the student leaves this page.
/// A skill only fills the question box of Ask, and a longer job starts only after the student has seen
/// what it does, how many questions it uses and what that costs.
/// </summary>
public sealed partial class SkillsPage : Page
{
    /// <summary>One line of a list. It stays when its item changes, so that the keyboard keeps its place.</summary>
    private sealed record Row<T>(Guid Id, UIElement View, Action<T> Show);

    private readonly List<Row<StudySkill>> _skillRows = [];
    private readonly List<Row<StudyRoutine>> _routineRows = [];
    private readonly List<Row<StudyJob>> _jobRows = [];
    /// <summary>Without the notes, which are no reading material for these (as on the Mac).</summary>
    private readonly string[] _subjects = Host.Library.Subjects.Where(subject => subject != "Notes").ToArray();
    /// <summary>False while routines and jobs could not run: another study mode, or not signed in.</summary>
    private bool _canRun;
    private bool _isPreparing;
    /// <summary>The questions pasted last, until a job is made of them.</summary>
    private string _pastedQuestions = "";
    private Task _changes = Task.CompletedTask;

    public SkillsPage()
    {
        InitializeComponent();
        RoutineSubjectBox.Items.Add("All subjects");
        foreach (var subject in _subjects)
        {
            RoutineSubjectBox.Items.Add(subject);
            var pack = new MenuFlyoutItem { Text = subject };
            pack.Click += async (_, _) => await RunAsync(() => PreparePackAsync(subject));
            PackMenu.Items.Add(pack);
        }
        RoutineSubjectBox.SelectedIndex = SubjectOfAsk;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Refresh();
    }

    private static ThambiHost Host => App.Host;
    private static SkillStore Store => App.Host.Skills;

    /// <summary>The place in a list of "All subjects" and the subjects of the one chosen on Ask, to begin with.</summary>
    private int SubjectOfAsk => Array.IndexOf(_subjects, Host.Chat.Subject) + 1;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come twice in a row.
        Store.Changed -= OnChanged;
        Store.Changed += OnChanged;
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Store.Changed -= OnChanged;

    // Raised on whichever thread made the change.
    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    // ---------------------------------------------------------------- what is shown

    private void Refresh()
    {
        if (Store.ErrorText is { } error)
        {
            // Said by the bar of the window, which is in sight wherever this page is scrolled to.
            App.Main.ShowNotice(error);
            Store.DismissError();
        }

        var mode = Host.Settings.StudyMode;
        var blocked = !mode.MayWrite() ? $"Study mode is {mode.Title()}, so Thambi doesn't write notes. Choose Write in Settings to use routines and longer jobs."
            : !Host.IsCloudReady ? "Sign in to Thambi in Settings to use routines and longer jobs."
            : null;
        _canRun = blocked is null;
        BlockedBar.Message = blocked ?? "";
        BlockedBar.IsOpen = blocked is not null;

        var skills = Store.Skills;
        Fill(SkillsList, _skillRows, skills, skill => skill.Id, SkillRow);
        NoSkillsText.Visibility = Shown(skills.Count == 0);
        ExportButton.IsEnabled = skills.Count > 0;
        Fill(RoutinesList, _routineRows, Store.Routines, routine => routine.Id, RoutineRow);
        ShowTypedRoutine();
        Fill(JobsList, _jobRows, Store.Jobs, job => job.Id, JobRow);
        PackButton.IsEnabled = _canRun && !_isPreparing && _subjects.Length > 0;
        BankButton.IsEnabled = _canRun;
    }

    private static void Fill<T>(Panel list, List<Row<T>> rows, IReadOnlyList<T> items, Func<T, Guid> idOf, Func<Guid, Row<T>> make)
    {
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            var id = rows[index].Id;
            if (!items.Any(item => idOf(item) == id)) RemoveAt(index);
        }
        for (var index = 0; index < items.Count; index++)
        {
            var id = idOf(items[index]);
            if (index >= rows.Count || rows[index].Id != id)
            {
                var row = make(id);
                rows.Insert(index, row);
                list.Children.Insert(index, row.View);
            }
            rows[index].Show(items[index]);
        }
        while (rows.Count > items.Count) RemoveAt(rows.Count - 1);

        void RemoveAt(int index)
        {
            rows.RemoveAt(index);
            list.Children.RemoveAt(index);
        }
    }

    private Row<StudySkill> SkillRow(Guid id)
    {
        var name = Strong();
        var prompt = new TextBlock { Style = Hint, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
        var use = Plain("Use");
        use.Click += (_, _) => { if (Skill(id) is { } skill) Use(skill); };
        var more = More(
            ("Edit", async () => { if (Skill(id) is { } skill) await EditAsync(skill); }),
            ("Remove", async () => { if (Skill(id) is { } skill && await MayRemoveAsync(skill)) await ChangeAsync(() => Store.RemoveSkill(id)); }));
        return new Row<StudySkill>(id, Line(null, Stack(name, prompt), use, more), skill =>
        {
            name.Text = skill.Name;
            prompt.Text = skill.Prompt;
            AutomationProperties.SetName(use, $"Use {skill.Name}");
            AutomationProperties.SetName(more, $"{skill.Name} options");
        });
    }

    private Row<StudyRoutine> RoutineRow(Guid id)
    {
        var isOn = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        // The page moves the switch too; then it already says what the store says.
        isOn.Toggled += async (_, _) =>
        {
            var on = isOn.IsOn;
            if (Routine(id) is { } routine && routine.IsOn != on) await ChangeAsync(() => Store.TurnRoutine(id, on));
        };
        var request = Strong();
        var detail = new TextBlock { Style = Hint };
        var run = Plain("Run now");
        run.Click += async (_, _) => await RunAsync(() => RunNowAsync(id));
        var more = More(("Remove", () => ChangeAsync(() => Store.RemoveRoutine(id))));
        return new Row<StudyRoutine>(id, Line(isOn, Stack(request, detail), run, more), routine =>
        {
            isOn.IsOn = routine.IsOn;
            request.Text = routine.Request;
            detail.Text = SkillWords.Detail(routine, DateTimeOffset.Now);
            var running = Store.RunningRoutineId;
            run.Content = running == id ? "Running" : "Run now";
            run.IsEnabled = _canRun && running is null;
            AutomationProperties.SetName(isOn, $"{routine.Request}, {routine.WhenText}");
            AutomationProperties.SetName(run, $"{run.Content}: {routine.Request}");
            AutomationProperties.SetName(more, $"{routine.Request} options");
        });
    }

    private Row<StudyJob> JobRow(Guid id)
    {
        var title = Strong();
        var bar = (ProgressBar)((DataTemplate)Resources["JobBar"]).LoadContent();
        var detail = new TextBlock { Style = Hint };
        var work = Plain("Carry on");
        work.Click += async (_, _) =>
        {
            if (Job(id) is not { } job) return;
            // A stop does not wait behind other changes.
            if (job.State == StudyJobState.Running) await RunAsync(() => Task.Run(() => Store.StopJob(id)));
            else await ChangeAsync(() => Store.StartJob(id));
        };
        var open = Plain("Open note");
        open.Click += (_, _) => { if (Job(id)?.NotePath is { } path) App.Main.Open("notes", new OpenNote(path)); };
        var more = More(("Remove from this list", () => RunAsync(() => Task.Run(() => Store.RemoveJob(id)))));
        return new Row<StudyJob>(id, Line(null, Stack(title, bar, detail), work, open, more), job =>
        {
            var isRunning = job.State == StudyJobState.Running;
            title.Text = job.Title;
            bar.Value = job.Progress;
            bar.Visibility = Shown(job.State != StudyJobState.Finished);
            detail.Text = SkillWords.Detail(job);
            work.Content = isRunning ? "Stop" : job.State == StudyJobState.Ready ? "Start" : "Carry on";
            work.Visibility = Shown(job.State != StudyJobState.Finished);
            work.IsEnabled = isRunning || (_canRun && Store.RunningJob is null);
            open.Visibility = Shown(job.NotePath is { } path && Host.Library.Materials.Any(material => material.SourcePath == path));
            AutomationProperties.SetName(bar, $"{job.DoneCount} of {job.Parts.Count} parts done");
            AutomationProperties.SetName(work, $"{work.Content}: {job.Title}");
            AutomationProperties.SetName(open, $"Open the note: {job.Title}");
            AutomationProperties.SetName(more, $"{job.Title} options");
        });
    }

    private static StudySkill? Skill(Guid id) => Store.Skills.FirstOrDefault(skill => skill.Id == id);
    private static StudyRoutine? Routine(Guid id) => Store.Routines.FirstOrDefault(routine => routine.Id == id);
    private static StudyJob? Job(Guid id) => Store.Jobs.FirstOrDefault(job => job.Id == id);

    // ---- Pieces of a row ----

    private Border Line(FrameworkElement? first, FrameworkElement words, params FrameworkElement[] buttons)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        if (first is not null) Add(first, GridLength.Auto);
        Add(words, new GridLength(1, GridUnitType.Star));
        foreach (var button in buttons) Add(button, GridLength.Auto);
        var border = (Border)((DataTemplate)Resources["RowBorder"]).LoadContent();
        border.Child = grid;
        return border;

        void Add(FrameworkElement part, GridLength width)
        {
            Grid.SetColumn(part, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            grid.Children.Add(part);
        }
    }

    private static StackPanel Stack(params UIElement[] lines)
    {
        var stack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var line in lines) stack.Children.Add(line);
        return stack;
    }

    private static Button Plain(string text) => new() { Content = text, VerticalAlignment = VerticalAlignment.Center };

    private Button More(params (string Text, Func<Task> Do)[] choices)
    {
        var menu = new MenuFlyout();
        foreach (var (text, work) in choices)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += async (_, _) => await RunAsync(work);
            menu.Items.Add(item);
        }
        return new Button { Content = new SymbolIcon(Symbol.More), Flyout = menu, VerticalAlignment = VerticalAlignment.Center };
    }

    private static TextBlock Strong() => new() { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] };
    private static Style Hint => (Style)Application.Current.Resources["ThambiHintStyle"];
    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    // ---------------------------------------------------------------- what the buttons start

    /// <summary>Runs what a button started. An error in it never ends the app.</summary>
    private static async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception error)
        {
            Host.Log.Warn($"The skills page: {error.GetType().Name}");
            App.Main.ShowNotice("That didn't work. Try again.");
        }
    }

    /// <summary>
    /// The store writes its file at every change, with the text of the jobs in it: away from the UI
    /// thread, and one after the other, so that the last change is the one that stays.
    /// </summary>
    private Task ChangeAsync(Action change)
    {
        return _changes = AfterAsync(_changes);

        async Task AfterAsync(Task before)
        {
            await before;
            await RunAsync(() => Task.Run(change));
        }
    }

    /// <summary>Shows a question over the page. Windows allows one at a time: a second one counts as "no".</summary>
    private async Task<ContentDialogResult> AskAsync(ContentDialog dialog)
    {
        // The student may have gone to another page while this one was being prepared.
        if (XamlRoot is null || !IsLoaded) return ContentDialogResult.None;
        dialog.XamlRoot = XamlRoot;
        dialog.RequestedTheme = ActualTheme;
        try { return await dialog.ShowAsync(); }
        catch (COMException) { return ContentDialogResult.None; }
    }

    // ---- Skills ----

    /// <summary>
    /// Goes to Ask with the skill in the question box: its name, to type a topic after, or its words when
    /// it needs none. It is sent there, by the student, under the study mode like any question.
    /// </summary>
    private static void Use(StudySkill skill) =>
        App.Main.Open("ask", new AskAbout(skill.NeedsTopic ? $"/{skill.Name} " : skill.Filled(null, Host.Chat.Subject)));

    private async void OnNewSkill(object sender, RoutedEventArgs e) => await RunAsync(() => EditAsync(null));

    private async Task EditAsync(StudySkill? skill)
    {
        if (skill is null && Store.Skills.Count >= StudySkill.MaximumSkills)
        {
            // Said before anything is typed, not after.
            App.Main.ShowNotice($"That's {StudySkill.MaximumSkills} skills. Remove one first.");
            return;
        }
        var name = new TextBox { Header = "Name", PlaceholderText = "For example Quiz me", MaxLength = StudySkill.MaximumNameCharacters, Text = skill?.Name ?? "" };
        var prompt = new TextBox
        {
            Header = "What to ask",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 190,
            MaxLength = StudySkill.MaximumPromptCharacters,
            Text = skill?.Prompt ?? "",
        };
        var content = Stack(name, prompt, new TextBlock
        {
            Style = Hint,
            Text = "Write what you would ask. {topic} becomes the words typed after the skill's name; {subject} becomes the chosen subject.",
        });
        content.Spacing = 12;
        content.MinWidth = 420;
        var dialog = new ContentDialog
        {
            Title = skill is null ? "New skill" : "Edit skill",
            Content = content,
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Save and use",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        name.TextChanged += (_, _) => Check();
        prompt.TextChanged += (_, _) => Check();
        Check();

        var answer = await AskAsync(dialog);
        if (answer == ContentDialogResult.None || Made() is not { } made) return;
        await ChangeAsync(() => Store.Keep(made));
        if (answer == ContentDialogResult.Secondary) Use(made);

        // A text box ends its lines with a carriage return alone.
        StudySkill? Made() => StudySkill.Make(name.Text, prompt.Text.Replace("\r\n", "\n").Replace('\r', '\n'), skill?.Id);

        void Check() => dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = Made() is not null;
    }

    private async Task<bool> MayRemoveAsync(StudySkill skill) => await AskAsync(new ContentDialog
    {
        Title = "Remove this skill?",
        Content = new TextBlock { Text = $"{skill.Name} and its wording are deleted. This can't be undone.", TextWrapping = TextWrapping.Wrap },
        PrimaryButtonText = "Remove",
        CloseButtonText = "Cancel",
        DefaultButton = ContentDialogButton.Close,
    }) == ContentDialogResult.Primary;

    private async void OnImport(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
        if (await picker.PickSingleFileAsync() is not { } file) return;
        var path = file.Path;
        var (added, error) = await Task.Run(() => (Store.ImportSkills(path), Store.ErrorText));
        if (added > 0) App.Main.ShowNotice(added == 1 ? "1 skill added." : $"{added} skills added.");
        else if (error is null) App.Main.ShowNotice("You already have the skills in that file.");
    });

    private async void OnExport(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = "Thambi skills" };
        picker.FileTypeChoices.Add("Skills", [".json"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
        if (await picker.PickSaveFileAsync() is not { } file) return;
        try
        {
            await File.WriteAllBytesAsync(file.Path, StudySkill.Exporting(Store.Skills));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Main.ShowNotice("The file couldn't be saved.");
        }
    });

    // ---- Routines ----

    /// <summary>What is typed, as a routine for the chosen subject, or null while it isn't one.</summary>
    private StudyRoutine? TypedRoutine()
    {
        var chosen = RoutineSubjectBox.SelectedIndex;
        return StudyRoutineParser.Parse(RoutineBox.Text, DateTimeOffset.Now) is { } routine
            ? routine with { Subject = chosen > 0 ? _subjects[chosen - 1] : null }
            : null;
    }

    private void ShowTypedRoutine()
    {
        var routine = TypedRoutine();
        AddRoutineButton.IsEnabled = _canRun && routine is not null;
        RoutineHint.Text = routine is not null ? $"{routine.WhenText}: {routine.Request}{(routine.Subject is { } subject ? $", in {subject}" : "")}"
            : RoutineBox.Text.Trim().Length > 12 ? "Say when, like \"every day at 7 pm\" or \"every Sunday at 10\", and what to do."
            : "";
        RoutineHint.Visibility = Shown(RoutineHint.Text.Length > 0);
    }

    private void OnRoutineTyped(object sender, TextChangedEventArgs e) => ShowTypedRoutine();

    private void OnRoutineSubjectChanged(object sender, SelectionChangedEventArgs e) => ShowTypedRoutine();

    private void OnRoutineKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        OnAddRoutine(sender, e);
    }

    private async void OnAddRoutine(object sender, RoutedEventArgs e)
    {
        if (!_canRun || TypedRoutine() is not { } routine) return;
        if (Store.Routines.Count >= StudyRoutine.MaximumRoutines)
        {
            // What was typed stays in the box.
            App.Main.ShowNotice($"That's {StudyRoutine.MaximumRoutines} routines. Remove one first.");
            return;
        }
        RoutineBox.Text = "";
        await ChangeAsync(() => Store.AddRoutine(routine));
    }

    private static async Task RunNowAsync(Guid id)
    {
        var before = Routine(id)?.LastRunAt;
        await Task.Run(() => Store.RunRoutineAsync(id));
        if (Routine(id) is { FailuresInARow: 0 } routine && routine.LastRunAt != before) App.Main.ShowNotice("The routine wrote a note. It is in Notes.");
    }

    // ---- Longer jobs ----

    private async Task PreparePackAsync(string subject)
    {
        _isPreparing = true;
        PackButton.IsEnabled = false;
        StudyJob? job;
        try
        {
            job = await Task.Run(() => Store.PrepareRevisionPack(subject));
        }
        finally
        {
            _isPreparing = false;
            PackButton.IsEnabled = _canRun;
        }
        if (job is null) App.Main.ShowNotice($"There is no readable material in {subject}.");
        else await StartAsync(job);
    }

    private async void OnQuestionBank(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var text = new TextBox { Header = "Questions", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220, MaxLength = 100_000, Text = _pastedQuestions };
        var subject = new ComboBox { Header = "Look in", MinWidth = 190 };
        subject.Items.Add("All subjects");
        foreach (var name in _subjects) subject.Items.Add(name);
        subject.SelectedIndex = SubjectOfAsk;
        var format = new ComboBox { Header = "Answers", MinWidth = 160 };
        foreach (var shape in StudyAnswerFormatRules.All) format.Items.Add(shape.Title());
        format.SelectedIndex = 0;
        var choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        choices.Children.Add(subject);
        choices.Children.Add(format);
        var found = new TextBlock { Style = Hint };
        var content = Stack(text, choices, found);
        content.Spacing = 12;
        content.MinWidth = 420;
        var dialog = new ContentDialog
        {
            Title = "Answer a question bank",
            Content = content,
            PrimaryButtonText = "Next",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        IReadOnlyList<string> questions = [];
        text.TextChanged += (_, _) => Count();
        Count();

        if (await AskAsync(dialog) != ContentDialogResult.Primary) return;
        _pastedQuestions = text.Text;
        var job = StudyJob.AnswerBank(subject.SelectedIndex > 0 ? _subjects[subject.SelectedIndex - 1] : null, questions,
            StudyAnswerFormatRules.All[Math.Max(format.SelectedIndex, 0)].Instruction(), DateTimeOffset.Now);
        if (job is not null && await StartAsync(job)) _pastedQuestions = "";

        void Count()
        {
            questions = StudyJob.Questions(text.Text);
            dialog.IsPrimaryButtonEnabled = questions.Count > 0;
            found.Text = questions.Count == 0 ? "Paste the questions, one on each line or numbered."
                : questions.Count > StudyJob.MaximumParts ? $"{questions.Count} questions found. The first {StudyJob.MaximumParts} are answered."
                : $"{SkillWords.Questions(questions.Count)} found.";
        }
    });

    /// <summary>What the job does, how many questions it uses and what that costs. It starts only when the student says so.</summary>
    private async Task<bool> StartAsync(StudyJob job)
    {
        var waits = Store.RunningJob is not null;
        var content = Stack(
            new TextBlock { Text = SkillWords.WhatItDoes(job), TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = SkillWords.WhatItCosts(job), TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = SkillWords.WhatIsSent(job), Style = Hint },
            new TextBlock { Text = SkillWords.PartTitles(job), Style = Hint });
        content.Spacing = 12;
        if (waits) content.Children.Add(new TextBlock { Text = "Another job is running. Start this one from the list when that one is done.", TextWrapping = TextWrapping.Wrap });
        var answer = await AskAsync(new ContentDialog
        {
            Title = job.Title,
            Content = new ScrollViewer { Content = content },
            PrimaryButtonText = waits ? "Add to the list" : "Start",
            CloseButtonText = "Cancel",
            // It costs money: Enter pressed by mistake must not start it.
            DefaultButton = ContentDialogButton.Close,
        });
        if (answer != ContentDialogResult.Primary) return false;
        await ChangeAsync(() => Store.AddJob(job));
        return true;
    }
}
