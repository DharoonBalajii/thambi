using System.Globalization;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>A clock that is moved by hand. Its timers run out when it passes them.</summary>
internal sealed class StepClock(DateTimeOffset now) : TimeProvider
{
    /// <summary>A new list for each new timer: timers may be made on another thread than the test's.</summary>
    private volatile StepTimer[] _timers = [];

    public DateTimeOffset Now { get; private set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public int RunningTimers => _timers.Count(t => t.IsRunning);
    public TimeSpan? NextIn => _timers.Where(t => t.IsRunning).Select(t => (TimeSpan?)(t.At - Now)).Min();

    /// <summary>The PC sleeps: the clock goes on, the timers don't.</summary>
    public void Sleep(TimeSpan time)
    {
        Now += time;
        foreach (var timer in _timers) timer.At += time;
    }

    public void Pass(TimeSpan time)
    {
        var end = Now + time;
        while (_timers.Where(t => t.IsRunning && t.At <= end).MinBy(t => t.At) is { } next)
        {
            Now = next.At > Now ? next.At : Now;
            next.Run();
        }
        Now = end;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new StepTimer(callback, state) { At = Now + dueTime };
        _timers = [.. _timers, timer];
        return timer;
    }

    private sealed class StepTimer(TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset At { get; set; }
        public bool IsRunning { get; private set; } = true;

        public void Run()
        {
            IsRunning = false;
            callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => IsRunning;
        public void Dispose() => IsRunning = false;
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>One timer to the next daily reminder, and no other.</summary>
public class StudyReminderTimerTests
{
    private static readonly DateTimeOffset Morning = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyDictionary<string, int> NoTasks = new Dictionary<string, int>();

    private readonly StepClock _clock = new(Morning);
    private readonly List<string> _shown = [];
    private List<DateTimeOffset> _due = [Morning];
    private bool _isOn = true;
    private int _hour = 19;

    private StudyReminderTimer Open()
    {
        var timer = new StudyReminderTimer(now => _isOn ? StudyReminderPlan.Upcoming(_due, NoTasks, _hour, 0, now, zone: TimeZoneInfo.Utc) : [], _clock);
        timer.Due += note => _shown.Add(string.Create(CultureInfo.InvariantCulture, $"{note.At:dd HH:mm} {note.Body}"));
        timer.LookAgain();
        return timer;
    }

    [Fact]
    public void EachDay_ItShowsOnce()
    {
        using var timer = Open();
        Assert.Equal(1, _clock.RunningTimers);
        Assert.Equal(Morning.AddHours(10), timer.Next);
        _clock.Pass(TimeSpan.FromHours(9.9));
        Assert.Empty(_shown);
        _clock.Pass(TimeSpan.FromHours(1));
        Assert.Equal(["23 19:00 1 card to review."], _shown);
        timer.LookAgain();
        Assert.Single(_shown);
        Assert.Equal(1, _clock.RunningTimers);
        _clock.Pass(TimeSpan.FromDays(1));
        Assert.Equal(["23 19:00 1 card to review.", "24 19:00 1 card to review."], _shown);
    }

    [Fact]
    public void WhatIsDue_IsCountedWhenItShows()
    {
        using var timer = Open();
        _due.Add(Morning.AddHours(1));
        _clock.Pass(TimeSpan.FromHours(11));
        Assert.Equal(["23 19:00 2 cards to review."], _shown);
        // Everything was reviewed before the next one, so it stays quiet.
        _due = [];
        _clock.Pass(TimeSpan.FromDays(3));
        Assert.Single(_shown);
        Assert.Null(timer.Next);
    }

    [Fact]
    public void AfterSleep_ItShowsTheSameDayOnly()
    {
        using var timer = Open();
        _clock.Sleep(TimeSpan.FromHours(13));
        Assert.Empty(_shown);
        timer.LookAgain(); // ten in the evening, the PC woke up
        Assert.Equal(["23 19:00 1 card to review."], _shown);
        Assert.Equal(Morning.AddHours(34), timer.Next);

        _clock.Sleep(TimeSpan.FromHours(34)); // eight in the morning, two days on
        timer.LookAgain();
        Assert.Single(_shown);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 19, 0, 0, TimeSpan.Zero), timer.Next);
    }

    [Fact]
    public void ANewTime_OrOff_CountsAtOnce()
    {
        using var timer = Open();
        _hour = 11;
        timer.LookAgain();
        Assert.Equal(Morning.AddHours(2), timer.Next);
        Assert.Equal(1, _clock.RunningTimers);
        _isOn = false;
        timer.LookAgain();
        Assert.Null(timer.Next);
        _clock.Pass(TimeSpan.FromDays(2));
        Assert.Empty(_shown);
    }

    [Fact]
    public void WithNothingDue_ItLooksAgainBeforeThePlanEnds()
    {
        _due = [Morning.AddDays(9)];
        using var timer = Open();
        Assert.Null(timer.Next);
        Assert.True(_clock.NextIn < TimeSpan.FromDays(StudyReminderPlan.DaysAhead));
        _clock.Pass(TimeSpan.FromDays(10));
        Assert.Equal(["02 19:00 1 card to review."], _shown);
    }

    [Fact]
    public void Closed_ItIsSilent()
    {
        var timer = Open();
        timer.Dispose();
        timer.LookAgain();
        Assert.Equal(0, _clock.RunningTimers);
        Assert.Empty(_shown);
    }
}

public class FocusTimerTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 23, 19, 0, 0, TimeSpan.Zero);

    private readonly StepClock _clock = new(Start);

    private StudyProgressStore Progress(TempFolder folder) => new(folder.File("Practice"), () => DateOnly.FromDateTime(_clock.Now.DateTime));

    [Fact]
    public void TheEnd_CountsTheMinutesAndIsSaidOnce()
    {
        using var folder = new TempFolder();
        var progress = Progress(folder);
        using var focus = new FocusTimer(progress, _clock);
        var ends = new List<int>();
        focus.Finished += ends.Add;
        focus.Start(25, null);
        Assert.Equal(25 * 60, focus.RemainingSeconds);
        _clock.Pass(TimeSpan.FromMinutes(25));
        Assert.Equal([25], ends);
        Assert.False(focus.IsRunning);
        Assert.Equal(25, focus.LastFinishedMinutes);
        Assert.Equal(25, progress.MinutesToday);
        focus.LookAgain();
        Assert.Single(ends);
    }

    [Fact]
    public void Stopping_CountsWholeMinutesAndSaysNothing()
    {
        using var folder = new TempFolder();
        var progress = Progress(folder);
        using var focus = new FocusTimer(progress, _clock);
        var ends = 0;
        focus.Finished += _ => ends++;
        focus.Start(25, "OS");
        _clock.Pass(TimeSpan.FromSeconds(200));
        focus.Stop();
        Assert.Equal(3, progress.MinutesToday);
        Assert.Null(focus.LastFinishedMinutes);
        focus.Stop();
        _clock.Pass(TimeSpan.FromHours(1));
        Assert.Equal(3, progress.MinutesToday);
        Assert.Equal(0, ends);
    }

    [Fact]
    public void SleptThrough_ItEndsOnWaking()
    {
        using var folder = new TempFolder();
        var progress = Progress(folder);
        using var focus = new FocusTimer(progress, _clock);
        focus.Start(25, null);
        _clock.Sleep(TimeSpan.FromMinutes(10));
        focus.LookAgain();
        Assert.True(focus.IsRunning);
        _clock.Sleep(TimeSpan.FromMinutes(20));
        focus.LookAgain();
        Assert.False(focus.IsRunning);
        Assert.Equal(25, progress.MinutesToday);
    }

    [Fact]
    public void TheWeek_HasEveryDay()
    {
        using var folder = new TempFolder();
        var progress = Progress(folder);
        progress.RecordFocus(15);
        _clock.Pass(TimeSpan.FromDays(2));
        progress.RecordFocus(45);
        progress.RecordReview();
        var days = progress.Days(7);
        Assert.Equal(7, days.Count);
        Assert.Equal([0, 0, 0, 0, 15, 0, 45], days.Select(d => d.Minutes));
        Assert.Equal(1, days[^1].Reviews);
        Assert.Equal(new DateOnly(2026, 11, 25), days[^1].Date);
        Assert.Equal(new DateOnly(2026, 11, 19), days[0].Date);
        Assert.Single(progress.Days(0));
    }
}

public class SoundSettingsTests
{
    [Fact]
    public void TheMicrophoneAndTalkingOver_AreKeptAndOffAtFirst()
    {
        using var folder = new TempFolder();
        var file = folder.File("settings.json");
        var store = new SettingsStore(file);
        Assert.Equal("", store.Current.MicrophoneId);
        Assert.False(store.Current.InterruptByTalking);
        store.Update(s => s with { MicrophoneId = "{0.0.1.00000000}.{desk}", InterruptByTalking = true });
        var reopened = new SettingsStore(file).Current;
        Assert.Equal("{0.0.1.00000000}.{desk}", reopened.MicrophoneId);
        Assert.True(reopened.InterruptByTalking);
        store.Update(s => s with { MicrophoneId = new string('x', 301) });
        Assert.Equal("", store.Current.MicrophoneId);
    }
}

public class TodayOverviewTests
{
    private static readonly DateTimeOffset Now = new(StudyFiles.Today.ToDateTime(new TimeOnly(10, 0)));

    private static TodayOverview Read(StudyFiles files, InsightsStore insights) => TodayOverview.Read(files.Library, files.Practice, files.Plans, insights,
        new StudyProgressStore(files.Folder("Practice"), () => StudyFiles.Today), files.Settings.Current, Now);

    private static async Task AddFileAsync(StudyFiles files, string subject)
    {
        var file = files.Folder(subject + ".md");
        File.WriteAllText(file, "# Paging\n\nPaging splits memory into frames of one size.");
        await files.Library.AddFilesAsync([file], subject, null, CancellationToken.None);
    }

    [Fact]
    public void WithNothingYet_OnlyTheGuidedStartIsShown()
    {
        using var files = new StudyFiles();
        files.Library.SaveNote("My own note", "Paging splits memory into frames.");
        var today = Read(files, files.OpenInsights());
        Assert.Empty(today.Subjects); // a note is nothing to be quizzed on
        Assert.False(today.HasAnythingToDo);
        Assert.True(today.ShowsGuide);
        Assert.Null(today.LastStudied);
        Assert.Equal(7, today.Week.Count);
        Assert.IsType<StudySuggestion.AddMaterials>(Assert.Single(today.Suggestions));

        files.Settings.Update(s => s with { GuideHidden = true });
        Assert.False(Read(files, files.OpenInsights()).ShowsGuide);
    }

    [Fact]
    public async Task WhatIsWaiting_ComesFromEveryStore()
    {
        using var files = new StudyFiles();
        await AddFileAsync(files, "OS");
        files.Practice.Add(new StudyCard { Front = "Frame?", Back = "A block", Subject = "DBMS", Due = Now.AddHours(-1), LastReview = Now.AddDays(-3) });
        files.Practice.Add(new StudyCard { Front = "Page?", Back = "A block", Subject = "DBMS", Due = Now.AddHours(1) });
        await files.Plans.MakePlanAsync("OS", StudyFiles.Today.AddDays(10), ["Unit 1 Files", "Unit 2 Paging"], []);
        await files.Plans.MakePlanAsync("Maths", StudyFiles.Today.AddDays(1), ["Unit 1 Sets"], []);
        var insights = files.OpenInsights(() => Now.AddDays(-1));
        insights.Record("OS", "What is paging?", "Frames", "Frames", AnswerVerdict.Correct);

        var today = Read(files, insights);
        Assert.Equal(["OS"], today.Subjects);
        Assert.Equal(1, today.DueCards);
        Assert.Equal(new StudySuggestion.Review(1), today.Suggestions[0]);
        Assert.Equal(new[] { ("Maths", 1), ("OS", 10) }, today.Exams);
        Assert.NotEmpty(today.Tasks);
        Assert.Equal(("OS", 1), today.LastStudied); // the quiz answer is newer than the card
        Assert.Equal((1, 1), today.QuizAnswers);
        Assert.False(today.HasSample);
    }
}
