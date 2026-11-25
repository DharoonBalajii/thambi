using Thambi.Core.Planner;
using Thambi.Core.Practice;

namespace Thambi.Core.Tests;

/// <summary>Ports of the practice and planner checks in Tests/study/main.swift; the numbers must match the Mac's.</summary>
public class FsrsTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly StudyCard Fresh = new() { Front = "f", Back = "b", Subject = "s", Due = Start, CreatedAt = Start };

    [Fact]
    public void NewCards_AreScheduledLikeTheMac()
    {
        Assert.Equal(4, Fsrs.ScheduledDays(Fresh, StudyRating.Good, Start));
        Assert.Equal(14, Fsrs.ScheduledDays(Fresh, StudyRating.Easy, Start));
        Assert.Equal(1, Fsrs.ScheduledDays(Fresh, StudyRating.Hard, Start));
        Assert.Equal("10 min", Fsrs.Label(Fresh, StudyRating.Again, Start));
        Assert.Equal("4 days", Fsrs.Label(Fresh, StudyRating.Good, Start));
        Assert.Equal(7, Fsrs.IntervalDays(7), 9);
        Assert.Equal(0.9, Fsrs.Retrievability(7, 7), 9);
    }

    [Fact]
    public void ReviewsGrowAndLapsesShrinkTheInterval()
    {
        var first = Fsrs.Review(Fresh, StudyRating.Good, Start);
        Assert.Equal(CardState.Review, first.State);
        Assert.Equal(Start.AddDays(4), first.Due);
        var later = Start.AddDays(4);
        var second = Fsrs.Review(first, StudyRating.Good, later);
        Assert.True(second.Stability > first.Stability);
        var lapse = Fsrs.Review(second, StudyRating.Again, later.AddDays(20));
        Assert.Equal(CardState.Relearning, lapse.State);
        Assert.Equal(1, lapse.LapseCount);
        Assert.True(lapse.Stability < second.Stability);
        Assert.Equal(later.AddDays(20).AddMinutes(10), lapse.Due);
        foreach (var card in new[] { Fresh, first, second })
        {
            int h = Fsrs.ScheduledDays(card, StudyRating.Hard, later), g = Fsrs.ScheduledDays(card, StudyRating.Good, later), e = Fsrs.ScheduledDays(card, StudyRating.Easy, later);
            Assert.True(h <= g && g < e);
        }
        var veteran = second with { Stability = 9_000, LastReview = Start };
        Assert.True(Fsrs.ScheduledDays(veteran, StudyRating.Good, later) <= Fsrs.MaximumIntervalDays);
    }
}

public class PracticeRulesTests
{
    [Fact]
    public void Quiz_IsRead()
    {
        var quiz = PracticeRules.ParseQuiz("Q: What is a key?\nA: A column that\nidentifies rows.\nS: 2\n\n**Q:** No answer\n\nQ: Why index?\nA: Faster search.\nS: 9", 4);
        Assert.Equal(2, quiz.Count);
        Assert.Equal("A column that identifies rows.", quiz[0].Answer);
        Assert.Equal(2, quiz[0].SourceNumber);
        Assert.Null(quiz[1].SourceNumber);
    }

    [Fact]
    public void CardsAndVerdicts_AreRead()
    {
        var cards = PracticeRules.ParseCards("FRONT: Ohm's law\nBACK: V = IR\nS: 1\n\nFRONT: KCL\nBACK: currents into a node sum to zero\nS: [3]", 3);
        Assert.Equal(3, cards[1].SourceNumber);
        Assert.Equal((AnswerVerdict.Partly, "You named atomicity but missed durability."), PracticeRules.ParseVerdict("VERDICT: Partly\nFEEDBACK: You named atomicity but missed durability."));
        Assert.Null(PracticeRules.ParseVerdict("I think this is fine"));
        Assert.Equal(AnswerVerdict.Wrong, PracticeRules.ParseVerdict("VERDICT: incorrect\nFEEDBACK: x")!.Value.Verdict);
    }

    [Fact]
    public void Passages_AreSpreadAndFiltered()
    {
        var items = Enumerable.Range(0, 100).ToArray();
        var sample = PracticeRules.SpreadSample(items, 5, 7);
        Assert.Equal(sample, PracticeRules.SpreadSample(items, 5, 7));
        Assert.Equal(5, sample.Distinct().Count());
        for (var i = 0; i < 5; i++) Assert.InRange(sample[i], i * 20, i * 20 + 19);
        Assert.Equal([1, 2], PracticeRules.SpreadSample([1, 2], 5, 1));
        Assert.True(PracticeRules.IsQuizWorthy(string.Concat(Enumerable.Repeat("Normalisation removes redundancy from tables in a database. ", 5))));
        Assert.False(PracticeRules.IsQuizWorthy("1.1 Intro ........ 3\n1.2 Keys ....... 7\n1.3 Joins ...... 9"));
    }

    [Fact]
    public void Anki_FieldsAreSafe()
    {
        var text = PracticeRules.AnkiText([new StudyCard { Front = "a\tb", Back = "c\nd", Subject = "My Sub" }]);
        Assert.Contains("a b\tc<br>d\tthambi::My_Sub", text);
    }
}

public class PlannerTests
{
    private static readonly DateOnly Day0 = new(2026, 11, 17);
    private static string K(int offset) => StudyDay.Key(Day0.AddDays(offset));

    [Fact]
    public void Streaks()
    {
        Assert.Equal((3, 3), StudyStreak.Compute(new HashSet<string> { K(0), K(-1), K(-2), K(-5) }, Day0));
        Assert.Equal(2, StudyStreak.Compute(new HashSet<string> { K(-1), K(-2) }, Day0).Current);
        Assert.Equal((0, 4), StudyStreak.Compute(new HashSet<string> { K(-3), K(-4), K(-5), K(-6) }, Day0));
        Assert.Equal("1:00:00", StudyTimerRules.ClockLabel(3600));
        Assert.Equal("1 h 20 min", StudyTimerRules.DurationLabel(80));
    }

    [Fact]
    public void Papers_AreSplitAndGrouped()
    {
        var first = StudyPapers.Questions("Nov 2022\nAnswer ALL questions\n1. Define deadlock and its necessary conditions (2)\n2. Explain paging with a neat diagram. (16)", "OS paper");
        Assert.Equal(2, first.Count);
        Assert.Equal((16, "2022"), (first[1].Marks, first[1].Year));
        var second = StudyPapers.Questions("1) What are the necessary conditions for deadlock? [5 marks]", "OS 2023");
        var repeated = StudyPapers.RepeatedQuestions([.. first, .. second]);
        var deadlock = repeated.Single(q => q.Text.Contains("deadlock"));
        Assert.Equal(2, deadlock.AskedCount);
        Assert.Equal(["2022", "2023"], deadlock.Years);
        var units = StudyUnits.Parse("Unit 1: Processes\nUnit 2: Deadlock\nsome text");
        Assert.Equal(2, units.Count);
        Assert.Equal("Unit 2: Deadlock", StudyUnits.MatchByWords(repeated, units).Single(q => q.Text.Contains("deadlock")).Unit);
        var mapped = StudyPapers.ApplyUnitMapping("1 | unit 2: deadlock | conditions\n99 | x | y\nnonsense", repeated, units);
        Assert.Equal("conditions", mapped[0].Topic);
    }

    [Fact]
    public void Plan_LearnsRevisesAndEndsWithRevision()
    {
        var plan = StudyPlanBuilder.Plan([new("U1", 0), new("U2", 32), new("U3", 10)], Day0, Day0.AddDays(20));
        Assert.Equal(20, plan.Count);
        Assert.Contains(new PlanTask(PlanTaskKind.FullRevision), plan[^1].Tasks);
        foreach (var unit in new[] { "U1", "U2", "U3" }) Assert.Contains(plan, d => d.Tasks.Contains(new PlanTask(PlanTaskKind.Learn, unit)));
        int DaysFor(string unit) => plan.Count(d => d.Tasks.Contains(new PlanTask(PlanTaskKind.Learn, unit)));
        Assert.True(DaysFor("U2") > DaysFor("U1"));
        Assert.Contains(plan, d => d.Tasks.Contains(new PlanTask(PlanTaskKind.Revise, "U1")));
        Assert.Empty(StudyPlanBuilder.Plan([new("U1", 1)], Day0, Day0));
        Assert.Single(StudyPlanBuilder.Plan([new("U1", 1), new("U2", 1)], Day0, Day0.AddDays(1)));
    }

    [Fact]
    public void CatchUp_KeepsWhatWasLearned()
    {
        WeightedUnit[] units = [new("A", 1), new("B", 1), new("C", 1)];
        var exam = Day0.AddDays(11);
        var basePlan = StudyPlanBuilder.Plan(units, Day0, exam);
        var done = basePlan.SelectMany(d => d.Tasks.Where(t => t is { Kind: PlanTaskKind.Learn, Unit: "A" }).Select(t => t.IdOn(d.Key))).ToHashSet();
        Assert.Equal(["A"], StudyPlanProgress.LearnedUnits(basePlan, done));
        var today = Day0.AddDays(3);
        Assert.NotEmpty(StudyPlanProgress.Missed(basePlan, done, today));
        var caught = StudyPlanProgress.CatchUp(units, new HashSet<string> { "A" }, today, exam);
        Assert.Equal(8, caught.Count);
        Assert.Equal(today, caught[0].Date);
        Assert.DoesNotContain(caught, d => d.Tasks.Contains(new PlanTask(PlanTaskKind.Learn, "A")));
        Assert.Contains(caught, d => d.Tasks.Contains(new PlanTask(PlanTaskKind.Revise, "A")));
        var known = StudyPlanProgress.CatchUp([new("A", 1)], new HashSet<string> { "A" }, today, exam);
        Assert.Contains(known, d => d.Tasks.Contains(new PlanTask(PlanTaskKind.FullRevision)));
        Assert.Empty(StudyPlanProgress.CatchUp([new("A", 1)], new HashSet<string>(), exam, exam));
    }

    [Fact]
    public void Calendar_EscapesAndFolds()
    {
        var plan = StudyPlanBuilder.Plan([new("A long unit name about process synchronisation and scheduling", 1)], Day0, Day0.AddDays(6));
        var file = StudyPlanProgress.CalendarFile("OS, DBMS; லினக்ஸ்", plan, Day0.AddDays(6), DateTimeOffset.UnixEpoch);
        Assert.Contains("SUMMARY:OS\\, DBMS\\; லினக்ஸ்", file.Replace("\r\n ", ""));
        Assert.All(file.Split("\r\n"), line => Assert.True(System.Text.Encoding.UTF8.GetByteCount(line) <= 75));
        Assert.Contains("DTSTAMP:19700101T000000Z", file);
        Assert.Equal(file.Split("BEGIN:VEVENT").Length, file.Split("END:VEVENT").Length);
    }
}
