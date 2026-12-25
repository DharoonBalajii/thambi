using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Thambi.App.Controls;
using Thambi.Core.Planner;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Practice;
using Thambi.Services.Storage;
using Windows.UI.ViewManagement;

namespace Thambi.App.Pages;

/// <summary>
/// Today (TodayPage.swift on the Mac): a question right away, what is due, today's plan, the focus
/// timer and how the week went. The first time, it walks the student through adding a file, asking
/// and taking a quiz. What there is nothing of is left out.
///
/// What it shows is read in one go away from the window (TodayOverview), and its words are in
/// TodayWords. Nothing here asks the AI by itself.
/// </summary>
public sealed partial class TodayPage : Page, IMadeAgain
{
    /// <summary>In a page this wide the focus timer and the week stand beside the rest.</summary>
    private const double WideFrom = 700;
    private const double SideWidth = 264;
    private const double RingSize = 112;
    private const double BarsHeight = 72;

    /// <summary>The student's text size in Windows, 1 to 2.25: what holds text grows with it.</summary>
    private readonly double _textScale = new UISettings().TextScaleFactor;
    private readonly DispatcherQueueTimer _clock;
    private TodayOverview? _shown;
    private IReadOnlyList<string> _focusSubjects = [];
    private int _look;
    /// <summary>1 while a refresh is on its way: ticking one task changes the plan, the streak and the week.</summary>
    private int _isRefreshComing;
    /// <summary>True while the page itself sets the ticks.</summary>
    private bool _isShowing;

    public TodayPage()
    {
        InitializeComponent();
        FocusRing.Width = FocusRing.Height = RingSize * _textScale;
        foreach (var minutes in StudyTimerRules.FocusChoices) MinutesBox.Items.Add(StudyTimerRules.DurationLabel(minutes));
        MinutesBox.SelectedIndex = UsualMinutes;
        FocusSubjectBox.Items.Add("No subject");
        FocusSubjectBox.SelectedIndex = 0;
        ShowDate(DateOnly.FromDateTime(DateTime.Now), Host.Progress.Streak.Current);
        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) => ShowFocus();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public bool IsAsNew => QuestionBox.Text.Length == 0 && FocusSubjectBox.SelectedIndex <= 0 && MinutesBox.SelectedIndex == UsualMinutes;

    private static int UsualMinutes => Math.Max(0, StudyTimerRules.FocusChoices.ToList().IndexOf(Host.Focus.Minutes));

    private static ThambiHost Host => App.Host;
    private static Style StyleOf(string key) => (Style)Application.Current.Resources[key];
    private static Style Hint => StyleOf("ThambiHintStyle");
    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Unsubscribe(); // Loaded can come twice in a row
        Host.Library.Changed += OnChanged;
        Host.Practice.Changed += OnChanged;
        Host.Plans.Changed += OnChanged;
        Host.Insights.Changed += OnChanged;
        Host.Progress.Changed += OnChanged;
        Host.Focus.Changed += OnChanged;
        Host.Friends.Changed += OnChanged;
        Host.Settings.Changed += OnSettingsChanged;
        App.Main.Activated += OnWindowActivated;
        _ = RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unsubscribe();
        _clock.Stop();
    }

    private void Unsubscribe()
    {
        Host.Library.Changed -= OnChanged;
        Host.Practice.Changed -= OnChanged;
        Host.Plans.Changed -= OnChanged;
        Host.Insights.Changed -= OnChanged;
        Host.Progress.Changed -= OnChanged;
        Host.Focus.Changed -= OnChanged;
        Host.Friends.Changed -= OnChanged;
        Host.Settings.Changed -= OnSettingsChanged;
        App.Main.Activated -= OnWindowActivated;
    }

    // ---------------------------------------------------------------- showing

    /// <summary>Raised on whichever thread made the change.</summary>
    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _isRefreshComing, 1) == 1) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            Volatile.Write(ref _isRefreshComing, 0);
            _ = RefreshAsync();
        });
    }

    private void OnSettingsChanged(ThambiSettings settings) => OnChanged();

    /// <summary>Hours may have passed since the student last looked: other cards are due, or it is another day.</summary>
    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) OnChanged();
    }

    private async Task RefreshAsync()
    {
        var look = ++_look;
        var host = Host;
        var today = await Task.Run(() => TodayOverview.Read(host.Library, host.Practice, host.Plans, host.Insights, host.Progress, host.Settings.Current, DateTimeOffset.Now));
        // A newer look is on its way, or the student has gone to another page.
        if (look != _look || !IsLoaded) return;
        _isShowing = true;
        try { Show(today); }
        finally { _isShowing = false; }
    }

    private void Show(TodayOverview today)
    {
        var before = _shown;
        _shown = today;
        ShowDate(today.Day, today.Streak);
        QuestionBox.PlaceholderText = today.HasMaterials ? "Ask about your materials" : "Ask a question";
        ShowGuide(today);
        EmptyPart.Visibility = Shown(!today.HasAnythingToDo && !today.ShowsGuide);
        ShowSteps(today, before);
        ShowTasks(today, before);
        ShowExams(today);
        PlanLink.Visibility = Shown(today.Tasks.Count > 0 || today.Exams.Count > 0);
        LastPart.Visibility = Shown(today.LastStudied is not null);
        LastSubject.Text = today.LastStudied?.Subject ?? "";
        LastWhen.Text = today.LastStudied is { } last ? TodayWords.Ago(last.DaysAgo) : "";
        AutomationProperties.SetName(LastButton, $"Practise {LastSubject.Text}");
        ShowWeek(today);
        ShowFriends();
        ShowFocusSubjects(today.Subjects);
        ShowFocus();
    }

    private void ShowDate(DateOnly today, int streak)
    {
        GreetingText.Text = TodayWords.Greeting(DateTime.Now.Hour);
        DateText.Text = TodayWords.Subtitle(today, streak);
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var isWide = e.NewSize.Width >= WideFrom * _textScale;
        SideColumn.Width = new GridLength(isWide ? SideWidth * _textScale : 0);
        Columns.ColumnSpacing = isWide ? 40 : 0;
        Grid.SetColumn(SidePart, isWide ? 1 : 0);
        Grid.SetRow(SidePart, isWide ? 0 : 1);
    }

    /// <summary>Words on the left, a button or a number on the right, a thin line above.</summary>
    private static Grid Row(FrameworkElement words, FrameworkElement right, Style? style)
    {
        var row = new Grid();
        if (style is not null) row.Style = style;
        else row.ColumnSpacing = 16;
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        row.Children.Add(words);
        row.Children.Add(right);
        return row;
    }

    // ---------------------------------------------------------------- a question

    private void OnQuestionChanged(object sender, TextChangedEventArgs e) => AskButton.IsEnabled = !string.IsNullOrWhiteSpace(QuestionBox.Text);

    private void OnQuestionKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        Ask();
    }

    private void OnAsk(object sender, RoutedEventArgs e) => Ask();

    /// <summary>The answer arrives on the Ask page.</summary>
    private void Ask()
    {
        var question = QuestionBox.Text.Trim();
        if (question.Length == 0) return;
        QuestionBox.Text = "";
        // A skill ("/quiz osmosis") is finished in the Ask box, which knows the skills.
        App.Main.Open("ask", new AskAbout(question, AskNow: !question.StartsWith('/')));
    }

    // ---------------------------------------------------------------- the guided start

    private void ShowGuide(TodayOverview today)
    {
        GuidePart.Visibility = Shown(today.ShowsGuide);
        RemoveSampleButton.Visibility = Shown(today.HasSample);
        AddSampleButton.Visibility = Shown(!today.HasSample);
        AddButtons.Visibility = Shown(!today.HasMaterials);
        GuideAskButton.Visibility = Shown(!today.DidAsk);
        GuideQuizButton.Visibility = Shown(!today.DidQuiz);
        GuideAskButton.IsEnabled = GuideQuizButton.IsEnabled = today.HasMaterials;
        ShowGuideStep(AddMark, AddFileButton, 1, today.HasMaterials, isNext: !today.HasMaterials);
        ShowGuideStep(AskMark, GuideAskButton, 2, today.DidAsk, isNext: today.HasMaterials && !today.DidAsk);
        ShowGuideStep(QuizMark, GuideQuizButton, 3, today.DidQuiz, isNext: today.HasMaterials && today.DidAsk && !today.DidQuiz);
    }

    /// <summary>One amber button at a time: the step that comes next.</summary>
    private static void ShowGuideStep(TextBlock mark, Button button, int number, bool isDone, bool isNext)
    {
        mark.Text = isDone ? "✓" : number.ToString(CultureInfo.InvariantCulture);
        AutomationProperties.SetName(mark, isDone ? $"Step {number}, done" : $"Step {number}");
        button.Style = StyleOf(isNext ? "ThambiPrimaryButtonStyle" : "DefaultButtonStyle");
    }

    /// <summary>The library asks which file, and for which subject.</summary>
    private void OnAddFile(object sender, RoutedEventArgs e) => App.Main.Open("library");

    private async void OnAddSample(object sender, RoutedEventArgs e)
    {
        AddSampleButton.IsEnabled = EmptySampleButton.IsEnabled = false;
        var isAdded = false;
        try { isAdded = await Task.Run(() => Host.Sample.AddAsync()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* said below */ }
        AddSampleButton.IsEnabled = EmptySampleButton.IsEnabled = true;
        if (!isAdded) App.Main.ShowNotice("The sample subject could not be added. Check that the disk is not full, then try again.");
    }

    private async void OnRemoveSample(object sender, RoutedEventArgs e)
    {
        RemoveSampleButton.IsEnabled = false;
        try { await Task.Run(() => Host.Sample.Remove()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Main.ShowNotice("The sample subject could not be deleted completely. Try again in a moment.");
        }
        RemoveSampleButton.IsEnabled = true;
    }

    /// <summary>With the sample, a question that it answers waits in the box. The student sends it.</summary>
    private void OnGuideAsk(object sender, RoutedEventArgs e) =>
        App.Main.Open("ask", _shown?.HasSample == true ? new AskAbout(StudyGuide.SampleQuestion, StudySample.Subject) : null);

    private void OnGuideQuiz(object sender, RoutedEventArgs e) =>
        App.Main.Open("practice", new StartQuiz(_shown?.HasSample == true ? StudySample.Subject : null));

    private void OnSkipGuide(object sender, RoutedEventArgs e)
    {
        try { Host.Settings.Update(s => s with { GuideHidden = true }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SayNotSaved(); }
    }

    private static void SayNotSaved() => App.Main.ShowNotice("That could not be saved. Check that the disk is not full, then try again.");

    // ---------------------------------------------------------------- what to do next

    private void ShowSteps(TodayOverview today, TodayOverview? before)
    {
        StepsPart.Visibility = Shown(today.HasMaterials || today.DueCards > 0);
        // Made again only when they say something else, so the keyboard keeps its place.
        if (before is not null && before.ShowsGuide == today.ShowsGuide && before.Suggestions.SequenceEqual(today.Suggestions)) return;
        StepRows.Children.Clear();
        foreach (var suggestion in today.Suggestions)
        {
            var step = TodayWords.Step(suggestion);
            var words = new StackPanel { Spacing = 2 };
            words.Children.Add(new TextBlock { Text = step.Title, TextWrapping = TextWrapping.Wrap, Style = StyleOf("BodyStrongTextBlockStyle") });
            words.Children.Add(new TextBlock { Text = step.Detail, Style = Hint });
            var button = new Button { Content = step.Button, VerticalAlignment = VerticalAlignment.Center };
            // The guided start has the page's one amber button while it is there.
            if (StepRows.Children.Count == 0 && !today.ShowsGuide) button.Style = StyleOf("ThambiPrimaryButtonStyle");
            AutomationProperties.SetName(button, $"{step.Button}: {step.Title}");
            button.Click += (_, _) => Open(suggestion);
            StepRows.Children.Add(Row(words, button, (Style)Resources["TodayRowStyle"]));
        }
    }

    private static void Open(StudySuggestion suggestion)
    {
        switch (suggestion)
        {
            case StudySuggestion.Review:
                App.Main.Open("practice", new StartReview(null));
                break;
            case StudySuggestion.WeakTopic weak:
                Host.Practice.StartTeachBack(weak.Topic, weak.Subject);
                App.Main.Open("practice");
                break;
            case StudySuggestion.Quiz quiz:
                App.Main.Open("practice", new StartQuiz(quiz.Subject));
                break;
            default:
                App.Main.Open("library");
                break;
        }
    }

    private void OnOpenLast(object sender, RoutedEventArgs e)
    {
        if (_shown?.LastStudied is { } last) App.Main.Open("practice", new StartQuiz(last.Subject));
    }

    // ---------------------------------------------------------------- the plan

    private void ShowTasks(TodayOverview today, TodayOverview? before)
    {
        TasksPart.Visibility = Shown(today.Tasks.Count > 0);
        if (before is not null && Ids(before).SequenceEqual(Ids(today)))
        {
            for (var index = 0; index < today.Tasks.Count; index++)
                if (TaskRows.Children[index] is CheckBox known) known.IsChecked = today.Tasks[index].IsDone;
            return;
        }
        TaskRows.Children.Clear();
        foreach (var (plan, task, isDone) in today.Tasks)
        {
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = task.Title, TextWrapping = TextWrapping.Wrap });
            words.Children.Add(new TextBlock { Text = plan.Subject, Style = Hint });
            var box = new CheckBox { Content = words, IsChecked = isDone };
            AutomationProperties.SetName(box, $"{task.Title}, {plan.Subject}");
            box.Checked += (_, _) => Tick(plan.Id, task, today.Day, true);
            box.Unchecked += (_, _) => Tick(plan.Id, task, today.Day, false);
            TaskRows.Children.Add(box);
        }
    }

    private static IEnumerable<(Guid Plan, string Task)> Ids(TodayOverview today) =>
        today.Tasks.Select(item => (item.Plan.Id, item.Task.IdOn(StudyDay.Key(today.Day))));

    private void Tick(Guid planId, PlanTask task, DateOnly day, bool isDone)
    {
        if (_isShowing) return;
        try { Host.Plans.SetDone(planId, task, day, isDone); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SayNotSaved();
            OnChanged(); // the tick shows what is saved
        }
    }

    private void ShowExams(TodayOverview today)
    {
        ExamsPart.Visibility = Shown(today.Exams.Count > 0);
        ExamRows.Children.Clear();
        foreach (var (subject, days) in today.Exams)
        {
            ExamRows.Children.Add(Row(new TextBlock { Text = subject, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = TodayWords.In(days), FontFamily = (FontFamily)Application.Current.Resources["ThambiMonoFont"] }, null));
        }
    }

    private void OnOpenPlan(object sender, RoutedEventArgs e) => App.Main.Open("plan");

    // ---------------------------------------------------------------- focus

    private void ShowFocusSubjects(IReadOnlyList<string> subjects)
    {
        if (_focusSubjects.SequenceEqual(subjects)) return;
        var chosen = FocusSubjectBox.SelectedIndex > 0 ? _focusSubjects[FocusSubjectBox.SelectedIndex - 1] : null;
        _focusSubjects = subjects;
        FocusSubjectBox.Items.Clear();
        FocusSubjectBox.Items.Add("No subject");
        foreach (var subject in subjects) FocusSubjectBox.Items.Add(subject);
        FocusSubjectBox.SelectedIndex = chosen is null ? 0 : subjects.ToList().IndexOf(chosen) + 1;
    }

    /// <summary>Once a second while a session runs and this page is there. The session itself goes on
    /// without either (FocusTimer).</summary>
    private void ShowFocus()
    {
        var focus = Host.Focus;
        var seconds = focus.RemainingSeconds;
        var isRunning = focus.IsRunning;
        Columns.Visibility = Shown(isRunning || _shown?.HasAnythingToDo == true);
        FocusIdle.Visibility = Shown(!isRunning);
        FocusRunning.Visibility = Shown(isRunning);
        FocusDoneText.Text = !isRunning && focus.LastFinishedMinutes is { } done ? TodayWords.FocusDone(done) : "";
        FocusDoneText.Visibility = Shown(FocusDoneText.Text.Length > 0);
        var minutesToday = Host.Progress.MinutesToday;
        FocusTodayText.Text = minutesToday > 0 ? $"{StudyTimerRules.DurationLabel(minutesToday)} today" : "";
        FocusTodayText.Visibility = Shown(minutesToday > 0);
        if (!isRunning)
        {
            // It ended while this page was open: said once.
            if (_clock.IsRunning && FocusDoneText.Text.Length > 0) Announcement.Say(GreetingText, FocusDoneText.Text);
            _clock.Stop();
            return;
        }
        FocusRing.Value = 100.0 * seconds / (focus.Minutes * 60);
        FocusClock.Text = StudyTimerRules.ClockLabel(seconds);
        // Minutes, not seconds: a name that changes each second would be read out each second.
        var name = TodayWords.TimeLeft(seconds);
        if (AutomationProperties.GetName(FocusClock) != name) AutomationProperties.SetName(FocusClock, name);
        FocusSubject.Text = focus.Subject ?? "";
        FocusSubject.Visibility = Shown(FocusSubject.Text.Length > 0);
        if (IsLoaded && !_clock.IsRunning) _clock.Start();
    }

    private void OnStartFocus(object sender, RoutedEventArgs e)
    {
        var minutes = StudyTimerRules.FocusChoices[Math.Max(0, MinutesBox.SelectedIndex)];
        Host.Focus.Start(minutes, FocusSubjectBox.SelectedIndex > 0 ? _focusSubjects[FocusSubjectBox.SelectedIndex - 1] : null);
        ShowFocus();
        // The button that was pressed is gone, and the keyboard needs somewhere to be.
        UpdateLayout();
        StopFocusButton.Focus(FocusState.Programmatic);
    }

    private void OnStopFocus(object sender, RoutedEventArgs e)
    {
        Host.Focus.Stop();
        ShowFocus();
        UpdateLayout();
        StartFocusButton.Focus(FocusState.Programmatic);
    }

    // ---------------------------------------------------------------- the week and friends

    private void ShowWeek(TodayOverview today)
    {
        var minutes = today.Week.Sum(day => day.Minutes);
        var words = TodayWords.Week(minutes, today.Week.Sum(day => day.Reviews), today.QuizAnswers.Right, today.QuizAnswers.Total);
        WeekPart.Visibility = Shown(words is not null);
        WeekText.Text = words ?? "";
        WeekBars.Visibility = Shown(minutes > 0);
        WeekBars.Children.Clear();
        WeekBars.ColumnDefinitions.Clear();
        var most = Math.Max(1, today.Week.Max(day => day.Minutes));
        for (var index = 0; index < today.Week.Count; index++)
        {
            var day = today.Week[index];
            var said = $"{day.Date.ToString("dddd", CultureInfo.CurrentCulture)}: {StudyTimerRules.DurationLabel(day.Minutes)}";
            WeekBars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (day.Minutes > 0)
            {
                var bar = new Rectangle { Style = (Style)Resources["WeekBarStyle"], Height = Math.Max(3, BarsHeight * day.Minutes / most) };
                ToolTipService.SetToolTip(bar, said);
                Grid.SetColumn(bar, index);
                WeekBars.Children.Add(bar);
            }
            // A picture says nothing to Narrator: the day under the bar says the number.
            var name = new TextBlock { Text = CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(day.Date.DayOfWeek), Style = Hint, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(name, said);
            Grid.SetColumn(name, index);
            Grid.SetRow(name, 1);
            WeekBars.Children.Add(name);
        }
    }

    private void ShowFriends()
    {
        var now = DateTimeOffset.Now;
        var friends = Host.Friends.IsEnabled ? Host.Friends.Friends.Where(Host.Friends.IsOnline).Take(TodayWords.MostFriends).ToArray() : [];
        FriendsPart.Visibility = Shown(friends.Length > 0);
        FriendRows.Children.Clear();
        foreach (var friend in friends)
        {
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = friend.Name, TextWrapping = TextWrapping.Wrap });
            words.Children.Add(new TextBlock { Text = friend.Status?.Line(now) ?? "online", Style = Hint });
            FriendRows.Children.Add(words);
        }
    }

    private void OnOpenFriends(object sender, RoutedEventArgs e) => App.Main.Open("friends");
}
