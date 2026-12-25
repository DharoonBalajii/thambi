using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Thambi.Core.Cloud;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Core.Usage;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Storage;

namespace Thambi.App.Pages;

/// <summary>
/// Usage (AdminPage.swift on the Mac): what the answers on this PC cost, day by day and by kind, how
/// much came from the cache, why some failed, how long the student waits, and what Thambi keeps on the
/// disk. Counts only, read from usage.jsonl and timings.json on this PC. The one thing asked of the
/// server is how many questions are left today.
/// </summary>
public sealed partial class UsagePage : Page, IMadeAgain
{
    /// <summary>The tallest bar. The picture is a little higher, for the mark of a failed answer.</summary>
    private const double TallestBar = 108;

    /// <summary>Null until the file has been read, so that the page does not say "nothing yet" for a moment.</summary>
    private IReadOnlyList<UsageEvent>? _events;
    private int _look;
    /// <summary>1 while a reload is on its way: a quiz can record several answers at once.</summary>
    private int _isReloadComing;

    public UsagePage()
    {
        InitializeComponent();
        foreach (var days in UsageWords.Periods) PeriodButtons.Items.Add($"{days} days");
        PeriodButtons.SelectedIndex = UsualPlace;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public bool IsAsNew => PeriodButtons.SelectedIndex == UsualPlace;

    private static int UsualPlace => UsageWords.Periods.ToList().IndexOf(UsageWords.UsualPeriod);

    private static ThambiHost Host => App.Host;
    private static Style Hint => (Style)Application.Current.Resources["ThambiHintStyle"];
    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Host.Usage.Changed -= OnChanged; // Loaded can come twice in a row
        Host.Usage.Changed += OnChanged;
        Host.Timings.Changed -= OnChanged;
        Host.Timings.Changed += OnChanged;
        _ = ReloadAsync();
        _ = MeasureAsync();
        _ = ShowLimitsAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Host.Usage.Changed -= OnChanged;
        Host.Timings.Changed -= OnChanged;
    }

    /// <summary>Raised on a background thread.</summary>
    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _isReloadComing, 1) == 1) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            Volatile.Write(ref _isReloadComing, 0);
            _ = ReloadAsync();
        });
    }

    private async Task ReloadAsync()
    {
        var look = ++_look;
        var events = await Host.Usage.LoadAsync();
        var timings = await Host.Timings.LoadAsync();
        if (look != _look || !IsLoaded) return;
        _events = events;
        Show();
        ShowWaits(TimingLog.Summary(timings));
    }

    /// <summary>Today's limits, as in Settings. Left out when signed out, offline or in private mode.</summary>
    private async Task ShowLimitsAsync()
    {
        try
        {
            var limits = Host.IsCloudReady ? await Host.DailyLimitsAsync() : null;
            LimitsText.Text = limits is null ? "" : ThambiCloud.DailyLimitsText(limits);
        }
        catch (Exception) { LimitsText.Text = ""; }
        LimitsText.Visibility = Shown(LimitsText.Text.Length > 0);
    }

    // ---------------------------------------------------------------- the numbers

    private void OnPeriodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) Show();
    }

    private void Show()
    {
        if (_events is not { } events) return;
        var now = DateTimeOffset.Now;
        var count = UsageWords.Periods[Math.Max(0, PeriodButtons.SelectedIndex)];
        var since = ThambiUsage.StartOf(count, now);
        var totals = ThambiUsage.Totals(events, since);
        TodayText.Text = UsageWords.Today(ThambiUsage.Today(events, now));
        CostText.Text = UsageWords.Cost(totals.Rupees, totals.Answers);
        SpentText.Text = UsageWords.Spent(totals.Answers, count);
        EmptyText.Visibility = Shown(events.Count == 0);
        ChartPart.Visibility = FactsPart.Visibility = Shown(events.Count > 0);
        ShowDays(ThambiUsage.Days(events, count, now));
        ShowFacts(totals);
        ShowKinds(totals);
        ShowFailures(ThambiUsage.ErrorCounts(events, since), count, now);
    }

    /// <summary>A bar for each day, and the same as lines of text in "Day by day".</summary>
    private void ShowDays(IReadOnlyList<UsageDay> days)
    {
        var most = days.Max(day => day.Rupees);
        MostText.Text = $"Most in one day: {UsageWords.Cost(most, most > 0 ? 1 : 0)}";
        FirstDayText.Text = days[0].Date.ToString("d MMM", CultureInfo.CurrentCulture);
        Bars.Children.Clear();
        Bars.ColumnDefinitions.Clear();
        DayRows.Children.Clear();
        for (var index = 0; index < days.Count; index++)
        {
            var day = days[index];
            Bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (day.Answers == 0 && day.Failures == 0) continue;
            var date = day.Date.ToString("ddd d MMM", CultureInfo.CurrentCulture);
            var words = UsageWords.Day(day);
            var height = day.Rupees > 0 ? Math.Max(2, TallestBar * day.Rupees / most) : 0;
            if (height > 0) AddBar(new Rectangle { Style = (Style)Resources["CostBarStyle"], Height = height }, index, $"{date}: {words}");
            if (day.Failures > 0) AddBar(new Rectangle { Style = (Style)Resources["FailedMarkStyle"], Margin = new Thickness(1, 0, 1, height + 2) }, index, $"{date}: {words}");
            // The newest day first.
            DayRows.Children.Insert(0, ValueRow(date, words));
        }
        if (DayRows.Children.Count == 0) DayRows.Children.Add(new TextBlock { Text = "Nothing in this period.", Style = Hint });
    }

    private void AddBar(Rectangle bar, int column, string words)
    {
        ToolTipService.SetToolTip(bar, words);
        Grid.SetColumn(bar, column);
        Bars.Children.Add(bar);
    }

    private void ShowFacts(UsageTotals totals)
    {
        FactRows.Children.Clear();
        FactRows.Children.Add(ValueRow("Answers", totals.Answers.ToString(CultureInfo.InvariantCulture),
            totals.Answers == 0 ? "None in this period" : $"{UsageWords.Seconds(totals.AverageSeconds)} on average"));
        FactRows.Children.Add(ValueRow("Per answer", totals.Answers == 0 ? "–" : UsageWords.Cost(totals.AverageRupees, totals.Answers), "Worked out from how much was read and written"));
        FactRows.Children.Add(ValueRow("From the cache", UsageWords.Percent(totals.CacheShare), "Text sent before, which costs less the second time"));
        FactRows.Children.Add(ValueRow("Tokens", ThambiUsage.CompactCount(totals.InputTokens + totals.CachedTokens + totals.OutputTokens),
            $"Small pieces of words, which the price is counted in. {ThambiUsage.CompactCount(totals.OutputTokens)} were written in answers"));
        FactRows.Children.Add(ValueRow("Failed", totals.Failures.ToString(CultureInfo.InvariantCulture),
            totals.Failures == 0 ? "No failed answers" : $"{UsageWords.Percent(totals.FailureShare)} of questions"));
    }

    private void ShowKinds(UsageTotals totals)
    {
        KindRows.Children.Clear();
        var kinds = Enum.GetValues<UsageKind>().Select(kind => (Kind: kind, Entry: totals.ByKind.GetValueOrDefault(kind))).ToArray();
        var largest = Math.Max(1, kinds.Max(kind => kind.Entry.Answers));
        foreach (var (kind, entry) in kinds)
        {
            var part = new StackPanel { Spacing = 4 };
            part.Children.Add(ValueRow(kind.Title(), $"{UsageWords.Answers(entry.Answers)}, {UsageWords.Cost(entry.Rupees, entry.Answers)}"));
            // The two columns share the width as the answers do.
            var line = new Grid { Height = 4 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(entry.Answers, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(largest - entry.Answers, GridUnitType.Star) });
            if (entry.Answers > 0) line.Children.Add(new Rectangle { Style = (Style)Resources["KindBarStyle"] });
            part.Children.Add(line);
            KindRows.Children.Add(part);
        }
    }

    private void ShowFailures(IReadOnlyList<UsageErrorCount> failures, int days, DateTimeOffset now)
    {
        FailureRows.Children.Clear();
        if (failures.Count == 0) FailureRows.Children.Add(new TextBlock { Text = $"No failures in the last {days} days.", TextWrapping = TextWrapping.Wrap });
        foreach (var failure in failures)
        {
            var ago = DateOnly.FromDateTime(now.LocalDateTime).DayNumber - DateOnly.FromDateTime(failure.Last.LocalDateTime).DayNumber;
            FailureRows.Children.Add(ValueRow(failure.Label, $"{failure.Count}×, last {TodayWords.Ago(ago)}"));
        }
        AdviceText.Text = failures.Count == 0 ? "" : ThambiUsage.Advice(failures[0].Label) ?? "";
        AdviceText.Visibility = Shown(AdviceText.Text.Length > 0);
    }

    /// <summary>Over the last questions, whatever period is chosen above.</summary>
    private void ShowWaits(TimingSummary summary)
    {
        WaitText.Text = summary.Title;
        WaitDetailText.Text = summary.Detail;
        WaitRows.Children.Clear();
        foreach (var line in summary.Steps.Concat(summary.Starts)) WaitRows.Children.Add(ValueRow(line.Title, line.Value));
    }

    // ---------------------------------------------------------------- what is kept

    private async Task MeasureAsync()
    {
        var materials = Host.Library.Materials;
        var files = materials.Where(m => m.Kind != MaterialKind.Note).ToArray();
        var subjects = files.Select(m => m.Subject).Distinct().Count();
        LibraryRows.Children.Clear();
        LibraryRows.Children.Add(ValueRow("Materials", $"{files.Length} in {subjects} {(subjects == 1 ? "subject" : "subjects")}"));
        LibraryRows.Children.Add(ValueRow("Notes", $"{materials.Count - files.Length}"));
        LibraryRows.Children.Add(ValueRow("Pages", $"{files.Sum(m => m.PageCount)}, {files.Sum(m => m.PagesReadFromPictures)} read from pictures"));
        LibraryRows.Children.Add(ValueRow("Text kept", $"{ThambiUsage.CompactCount(materials.Sum(m => (long)m.CharacterCount))} characters"));

        if (DiskRows.Children.Count == 0) DiskRows.Children.Add(new TextBlock { Text = "Measuring…", Style = Hint });
        var host = Host;
        var sizes = await Task.Run(() => StorageSizes.Measure(host.Paths, host.SpeechModelsFolder));
        DiskRows.Children.Clear();
        DiskRows.Children.Add(ValueRow("Library", UsageWords.Size(sizes.Library)));
        DiskRows.Children.Add(ValueRow("Notes", UsageWords.Size(sizes.Notes)));
        DiskRows.Children.Add(ValueRow("Hearing and voice", UsageWords.Size(sizes.Speech)));
        DiskRows.Children.Add(ValueRow("Usage counts", UsageWords.Size(sizes.Usage)));
        DiskRows.Children.Add(ValueRow("Everything else", UsageWords.Size(sizes.Other)));
        DiskRows.Children.Add(ValueRow("Total", UsageWords.Size(sizes.Total)));
    }

    /// <summary>What it is on the left, the number on the right, and a line about it below. Narrator
    /// reads all of it as one.</summary>
    private Grid ValueRow(string title, string value, string? detail = null)
    {
        var name = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(name, detail is null ? $"{title}: {value}" : $"{title}: {value}. {detail}");
        var number = new TextBlock { Text = value, Style = (Style)Resources["ValueTextStyle"] };
        AutomationProperties.SetAccessibilityView(number, AccessibilityView.Raw);
        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // As wide as the words, so that both wrap when the text is large.
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(number, 1);
        row.Children.Add(name);
        row.Children.Add(number);
        if (detail is null) return row;
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var more = new TextBlock { Text = detail, Style = Hint };
        AutomationProperties.SetAccessibilityView(more, AccessibilityView.Raw);
        Grid.SetRow(more, 1);
        Grid.SetColumnSpan(more, 2);
        row.Children.Add(more);
        return row;
    }

    private async void OnClear(object sender, RoutedEventArgs e)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Clear the usage counts?",
            Content = "The counts on this page are deleted. This can't be undone.",
            PrimaryButtonText = "Clear usage counts",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
        }
        catch (Exception) { return; /* another dialog was already open */ }
        var isUsageGone = await Host.Usage.ClearAsync();
        if (!await Host.Timings.ClearAsync() || !isUsageGone) App.Main.ShowNotice("The usage counts could not be deleted. Try again in a moment.");
        await MeasureAsync();
    }
}
