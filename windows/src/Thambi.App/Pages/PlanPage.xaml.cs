using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Thambi.Core.Planner;
using Thambi.Services.Practice;
using Windows.Storage.Pickers;

namespace Thambi.App.Pages;

/// <summary>Exam plans: today's tasks, a new plan from units and past papers, catch-up and calendar export.</summary>
public sealed partial class PlanPage : Page
{
    private MainWindow? _window;
    private readonly HashSet<Guid> _chosenPapers = [];

    public PlanPage()
    {
        InitializeComponent();
        App.Host.Plans.Changed += OnChanged;
        Unloaded += (_, _) => App.Host.Plans.Changed -= OnChanged;
        foreach (var subject in App.Host.Library.Subjects) SubjectBox.Items.Add(subject);
        ExamDatePicker.MinDate = DateTimeOffset.Now.AddDays(1);
        Refresh();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e) => _window = e.Parameter as MainWindow;

    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private string Subject => (SubjectBox.SelectedItem as string ?? SubjectBox.Text ?? "").Trim();

    private void OnSubjectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (App.Host.Plans.PlanFor(Subject) is { } plan)
        {
            UnitsBox.Text = string.Join("\n", plan.Units);
            ExamDatePicker.Date = new DateTimeOffset(plan.ExamDate.ToDateTime(TimeOnly.MinValue));
            _chosenPapers.Clear();
            _chosenPapers.UnionWith(plan.PaperMaterialIds);
        }
        RefreshPapers();
    }

    private void Refresh()
    {
        var store = App.Host.Plans;
        MakeButton.IsEnabled = !store.IsWorking;
        ErrorBar.Message = store.ErrorText ?? "";
        ErrorBar.IsOpen = store.ErrorText is not null;

        TodayList.Children.Clear();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var tasks = store.TodaysTasks();
        if (tasks.Count == 0) TodayList.Children.Add(new TextBlock { Text = "Nothing planned for today.", Style = Hint });
        foreach (var item in tasks) TodayList.Children.Add(TaskBox(item.Plan, item.Task, today, item.IsDone, $"{item.Plan.Subject}: {item.Task.Title}"));

        PlansList.Children.Clear();
        foreach (var plan in store.Plans) PlansList.Children.Add(PlanCard(plan));
        RefreshPapers();
    }

    private void RefreshPapers()
    {
        PapersList.Children.Clear();
        var materials = App.Host.Library.Materials.Where(m => m.Subject == Subject).OrderBy(m => m.Title).ToArray();
        if (materials.Length == 0) PapersList.Children.Add(new TextBlock { Text = "Add past papers to this subject in Library first. A plan works without them too.", Style = Hint, TextWrapping = TextWrapping.Wrap });
        foreach (var material in materials)
        {
            var box = new CheckBox { Content = material.Title, IsChecked = _chosenPapers.Contains(material.Id) };
            box.Checked += (_, _) => _chosenPapers.Add(material.Id);
            box.Unchecked += (_, _) => _chosenPapers.Remove(material.Id);
            PapersList.Children.Add(box);
        }
    }

    private async void OnMakePlan(object sender, RoutedEventArgs e)
    {
        var units = StudyUnits.Parse(UnitsBox.Text);
        if (Subject.Length == 0 || units.Count == 0 || ExamDatePicker.Date is not { } date)
        {
            ErrorBar.Message = "Choose a subject and an exam date, and write at least one unit.";
            ErrorBar.IsOpen = true;
            return;
        }
        await App.Host.Plans.MakePlanAsync(Subject, DateOnly.FromDateTime(date.Date), units, _chosenPapers.ToArray());
    }

    private UIElement PlanCard(SavedStudyPlan plan)
    {
        var store = App.Host.Plans;
        var panel = new StackPanel { Spacing = 6 };
        var (done, total) = plan.Progress;
        var daysLeft = StudyDay.DaysBetween(DateOnly.FromDateTime(DateTime.Now), plan.ExamDate);
        panel.Children.Add(new TextBlock { Text = plan.Subject, Style = (Style)Application.Current.Resources["ThambiSectionTitleStyle"] });
        panel.Children.Add(new TextBlock
        {
            Text = daysLeft >= 0 ? $"Exam in {daysLeft} {(daysLeft == 1 ? "day" : "days")}. {done} of {total} tasks done." : $"Exam was on {plan.ExamDate:d MMM}. {done} of {total} tasks done.",
            Style = Hint,
        });

        foreach (var question in plan.Questions.Take(5))
            panel.Children.Add(new TextBlock
            {
                Text = $"Asked {question.AskedCount}x{(question.Marks is { } m ? $", {m} marks" : "")}: {question.Text}",
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var missed = store.MissedCount(plan);
        if (missed > 0)
        {
            var catchUp = new Button { Content = $"Catch up ({missed} missed)", Style = (Style)Application.Current.Resources["ThambiPrimaryButtonStyle"] };
            catchUp.Click += (_, _) => store.CatchUp(plan.Id);
            buttons.Children.Add(catchUp);
        }
        if (plan.Questions.Any(q => q.Unit is null))
        {
            var sort = new Button { Content = "Sort questions by unit with AI (about ₹0.03)", IsEnabled = !store.IsWorking };
            sort.Click += async (_, _) => await store.SortQuestionsWithAiAsync(plan.Id);
            buttons.Children.Add(sort);
        }
        var export = new Button { Content = "Add to calendar" };
        export.Click += async (_, _) => await ExportAsync(plan);
        buttons.Children.Add(export);
        var remove = new Button { Content = "Remove" };
        remove.Click += (_, _) => store.Remove(plan.Id);
        buttons.Children.Add(remove);
        panel.Children.Add(buttons);

        var days = new Expander { Header = "All days", HorizontalAlignment = HorizontalAlignment.Stretch };
        var list = new StackPanel { Spacing = 2 };
        foreach (var day in plan.Days.Where(d => d.Tasks.Count > 0))
        {
            list.Children.Add(new TextBlock { Text = day.Date.ToString("ddd d MMM"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(0, 6, 0, 0) });
            foreach (var task in day.Tasks) list.Children.Add(TaskBox(plan, task, day.Date, plan.DoneTaskIds.Contains(task.IdOn(day.Key)), task.Title));
        }
        days.Content = list;
        panel.Children.Add(days);
        return panel;
    }

    private static CheckBox TaskBox(SavedStudyPlan plan, PlanTask task, DateOnly day, bool isDone, string label)
    {
        var box = new CheckBox { Content = label, IsChecked = isDone };
        box.Checked += (_, _) => App.Host.Plans.SetDone(plan.Id, task, day, true);
        box.Unchecked += (_, _) => App.Host.Plans.SetDone(plan.Id, task, day, false);
        return box;
    }

    private async Task ExportAsync(SavedStudyPlan plan)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = $"{plan.Subject} plan" };
        picker.FileTypeChoices.Add("Calendar", [".ics"]);
        if (_window is not null) WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window));
        if (await picker.PickSaveFileAsync() is { } file) await File.WriteAllTextAsync(file.Path, App.Host.Plans.CalendarFile(plan));
    }

    private static Style Hint => (Style)Application.Current.Resources["ThambiHintStyle"];
}
