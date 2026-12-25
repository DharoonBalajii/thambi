using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>What the Skills page says about routines and longer jobs.</summary>
public class SkillWordsTests
{
    private static readonly TimeZoneInfo India = TimeZoneInfo.CreateCustomTimeZone("India", TimeSpan.FromMinutes(330), "India", "India");
    /// <summary>A Friday, half past six in the evening.</summary>
    private static readonly DateTimeOffset Friday = new(2026, 12, 25, 18, 30, 0, TimeSpan.FromMinutes(330));

    private static StudyRoutine Routine(RoutineRepeats repeats = RoutineRepeats.Daily, int hour = 19) => new()
    {
        Request = "Summarise today's notes",
        Repeats = repeats,
        Weekday = 6, // Friday
        MinutesOfDay = hour * 60,
        CreatedAt = Friday,
    };

    [Fact]
    public void ARoutineSaysWhenItRunsNext()
    {
        Assert.Equal("Every day at 7:00 pm, next today", SkillWords.Detail(Routine(), Friday, India));
        Assert.Equal("Every day at 6:00 pm, next tomorrow", SkillWords.Detail(Routine(hour: 18), Friday, India));
        Assert.Equal("Monday to Friday at 6:00 pm, next on Monday", SkillWords.Detail(Routine(RoutineRepeats.Weekdays, 18), Friday, India));
        Assert.Equal("Every Friday at 6:00 pm, next on Friday", SkillWords.Detail(Routine(RoutineRepeats.Weekly, 18), Friday, India));
    }

    [Fact]
    public void ARoutineSaysWhatItCostAndWhyItIsPaused()
    {
        var used = Routine() with { Subject = "Physics", SpentRupees = 0.12, FailuresInARow = 1 };
        Assert.Equal("Every day at 7:00 pm, Physics, next today, ₹0.12 so far, last run failed", SkillWords.Detail(used, Friday, India));
        Assert.Equal("Every day at 7:00 pm, Physics, ₹0.12 so far, last run failed", SkillWords.Detail(used with { IsOn = false }, Friday, India));
        Assert.Equal("Paused after 3 failures. No internet.", SkillWords.Detail(used with { IsOn = false, PausedBecause = "Paused after 3 failures. No internet." }, Friday, India));
    }

    private static StudyJob Bank(int questions) =>
        StudyJob.AnswerBank("OS", Enumerable.Range(1, questions).Select(number => $"What is term number {number}?").ToArray(), null, Friday)!;

    [Fact]
    public void AJobSaysWhatItDoesBeforeItStarts()
    {
        var job = Bank(8);
        Assert.Equal("Thambi asks the AI these 8 questions, one after the other. The answers go into one note.", SkillWords.WhatItDoes(job));
        Assert.StartsWith("That uses 8 questions and costs about ₹", SkillWords.WhatItCosts(job));
        Assert.EndsWith($". It stops before passing ₹{(int)job.LimitRupees}.", SkillWords.WhatItCosts(job));
        Assert.Contains("passages", SkillWords.WhatIsSent(job));
        Assert.Equal(7, SkillWords.PartTitles(job).Split('\n').Length);
        Assert.EndsWith("\nand 2 more", SkillWords.PartTitles(job));
        Assert.Equal("What is term number 1?", SkillWords.PartTitles(Bank(1)));
        Assert.StartsWith("That uses 1 question and costs", SkillWords.WhatItCosts(Bank(1)));
        Assert.DoesNotContain("more", SkillWords.PartTitles(Bank(6)));
    }

    [Fact]
    public void ARevisionPackSaysThatTheTextIsSent()
    {
        var text = new string('a', 5_000);
        var one = StudyJob.RevisionPack("OS", [("Unit 1", 1, text)], Friday)!;
        var two = StudyJob.RevisionPack("OS", [("Unit 1", 1, text), ("Unit 2", 1, text)], Friday)!;
        Assert.Equal("Thambi reads the material and asks the AI for revision notes on it. They become a note.", SkillWords.WhatItDoes(one));
        Assert.StartsWith("Thambi reads the material in 2 parts and asks", SkillWords.WhatItDoes(two));
        Assert.Contains("The text of these materials goes to the AI service", SkillWords.WhatIsSent(two));
    }

    [Fact]
    public void AJobThatStandsStillSaysWhatIsLeft()
    {
        var job = Bank(3);
        Assert.StartsWith("0 of 3 parts, nothing spent. 3 questions left, about ", SkillWords.Detail(job));

        var begun = job.WithPart(0, part => part with { Result = "Done", Rupees = 0.2 }).WithPart(1, part => part with { Result = "Done", Rupees = 0.2 });
        Assert.Equal("2 of 3 parts, ₹0.40 spent.", SkillWords.Detail(begun with { State = StudyJobState.Running }));
        Assert.StartsWith("2 of 3 parts, ₹0.40 spent. Stopped. It can carry on from here. 1 question left, about ",
            SkillWords.Detail(begun with { State = StudyJobState.Stopped, Message = "Stopped. It can carry on from here." }));

        var finished = begun.WithPart(2, part => part with { Result = "Done", Rupees = 0.2 }) with { State = StudyJobState.Finished };
        Assert.Equal("3 of 3 parts, ₹0.60 spent.", SkillWords.Detail(finished));
        Assert.Equal("3 of 3 parts, ₹0.60 spent. The note couldn't be saved. Is the disk full?",
            SkillWords.Detail(finished with { State = StudyJobState.Stopped, Message = "The note couldn't be saved. Is the disk full?" }));
    }
}
