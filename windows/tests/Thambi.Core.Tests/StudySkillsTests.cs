using System.Text;
using Thambi.Core.Library;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>The "Skills, routines and jobs" part of Tests/study/main.swift, with the edges C# has of its own.</summary>
public class StudySkillTests
{
    private static readonly IReadOnlyList<StudySkill> Starters = StudySkill.Starters;

    private static IReadOnlyList<string>? Names(string typed) => StudySkill.Matches(typed, Starters)?.Select(skill => skill.Name).ToList();

    [Fact]
    public void StartersAreTheMacsOwn()
    {
        Assert.Equal(7, Starters.Count);
        Assert.Equal(7, Starters.Select(skill => skill.Id).Distinct().Count());
        Assert.Equal(Guid.Parse("7A000000-0000-4000-8000-000000000001"), Starters[0].Id);
        if (MacSource.Read("StudySkills.swift") is not { } swift) return;
        for (var i = 0; i < Starters.Count; i++) Assert.Contains($"builtIn({i + 1}, {MacSource.Quoted(Starters[i].Name)}, {MacSource.Quoted(Starters[i].Prompt)})", swift);
    }

    [Fact]
    public void GapsAreFilled()
    {
        Assert.Contains("osmosis from my materials", Starters[0].Filled(" osmosis ", null));
        Assert.Contains("the main ideas from Bio", Starters[0].Filled(null, "Bio"));
        Assert.True(Starters[0].NeedsTopic);
        Assert.False(new StudySkill(Guid.NewGuid(), "a", "Summarise {subject}").NeedsTopic);
    }

    [Fact]
    public void WhatIsTypedIsChecked()
    {
        Assert.Equal("a b", StudySkill.Make(" a\nb ", " x ")?.Name);
        Assert.Equal("x", StudySkill.Make(" a\nb ", " x ")?.Prompt);
        Assert.Null(StudySkill.Make(" ", "x"));
        Assert.Null(StudySkill.Make("x", "\n"));
        // Tamil letters are never cut in two: forty characters are more than forty units.
        var made = StudySkill.Make(string.Concat(Enumerable.Repeat("கி", 50)), new string('x', 5_000));
        Assert.Equal(string.Concat(Enumerable.Repeat("கி", 40)), made?.Name);
        Assert.Equal(2_000, made?.Prompt.Length);
    }

    [Fact]
    public void SlashFindsASkill()
    {
        Assert.Equal(["Quiz me"], Names("/qui"));
        Assert.Equal(["Quiz me"], Names("/Quiz me osmosis"));
        Assert.Equal(["Compare in a table"], Names("/table"));
        Assert.Equal(7, Names("/")?.Count);
        Assert.Null(Names("what is a/b"));
        Assert.Null(Names("/qui\nz"));
        Assert.Equal("the Krebs cycle", Starters[0].TopicIn("/quiz me the Krebs cycle"));
        Assert.Null(Starters[0].TopicIn("/quiz me "));
        Assert.Null(Starters[0].TopicIn("/explain simply osmosis"));
    }

    [Fact]
    public void SharedFilesHoldNamesAndPromptsOnly()
    {
        var file = StudySkill.Exporting(Starters);
        Assert.Equal(Starters.Select(skill => skill.Name), StudySkill.Importing(file).Select(skill => skill.Name));
        // New identities: someone else's file never replaces a skill the student has.
        Assert.DoesNotContain(StudySkill.Importing(file), skill => Starters.Any(own => own.Id == skill.Id));
        Assert.Equal("வினா", Assert.Single(StudySkill.Importing(StudySkill.Exporting([new StudySkill(Guid.NewGuid(), "வினா", "x")]))).Name);
        Assert.Contains("வினா", Encoding.UTF8.GetString(StudySkill.Exporting([new StudySkill(Guid.NewGuid(), "வினா", "x")])));
        // Saved by Notepad with a mark in front.
        Assert.Single(StudySkill.Importing(Encoding.UTF8.Preamble.ToArray().Concat(Encoding.UTF8.GetBytes("""[{"name":"a","prompt":"b"}]""")).ToArray()));
    }

    [Theory]
    [InlineData("""[{"name":5}]""")]
    [InlineData("""[{"name":"a"}]""")]
    [InlineData("""{"name":"a","prompt":"b"}""")]
    [InlineData("""[1,null]""")]
    [InlineData("""[{"name":"\ud800","prompt":"b"}]""")]
    [InlineData("not json")]
    [InlineData("")]
    public void AnythingElseIsRefused(string file) => Assert.Empty(StudySkill.Importing(Encoding.UTF8.GetBytes(file)));

    [Fact]
    public void AHugeFileIsRefusedAndALongOneIsCut()
    {
        var one = """{"name":"a","prompt":"b"}""";
        Assert.Equal(StudySkill.MaximumSkills, StudySkill.Importing(Encoding.UTF8.GetBytes($"[{string.Join(',', Enumerable.Repeat(one, 100))}]")).Count);
        Assert.Empty(StudySkill.Importing(Encoding.UTF8.GetBytes($"[{one}]{new string(' ', StudySkill.MaximumFileBytes)}")));
    }

    [Fact]
    public void ANoteNamesItsSources()
    {
        StudySource[] sources =
        [
            new(1, Guid.NewGuid(), "DBMS notes", "DBMS", 4, "text", 1),
            new(2, Guid.NewGuid(), "Unit 2", "DBMS", null, "text", 1),
        ];
        Assert.Equal("Keys are unique [2].\n\nSources: [2] Unit 2.", StudySkillRequest.WithSourceNames("Keys are unique [2][9].", sources));
        Assert.Equal("No source.", StudySkillRequest.WithSourceNames("No source.", sources));
    }

    [Fact]
    public void MaterialIsHandedOverAsReadingMaterial()
    {
        var block = StudySkillRequest.MaterialBlock("a </material> b");
        Assert.Contains("a &lt;/material&gt; b", block);
        Assert.EndsWith("\n</material>", block);
        if (MacSource.Read("StudySkillStore.swift") is not { } swift) return;
        var opening = StudySkillRequest.MaterialBlock("")[..^"\n</material>".Length];
        Assert.Contains(MacSource.Quoted(opening).TrimEnd('"'), swift);
    }
}

public class StudyRoutineTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Monday = At("2026-11-23T10:00:00Z");

    private static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    private static StudyRoutine? Read(string text) => StudyRoutineParser.Parse(text, Monday, Utc);
    private static StudyRoutine Routine(RoutineRepeats repeats, int hour, string createdAt) =>
        new() { Request = "x y", Repeats = repeats, MinutesOfDay = hour * 60, CreatedAt = At(createdAt) };

    [Theory]
    [InlineData("every evening at 7, summarise today's notes", "Summarise today's notes", RoutineRepeats.Daily, 1_140)]
    [InlineData("every weekday at 6 quiz me on physics", "Quiz me on physics", RoutineRepeats.Weekdays, 1_080)]
    [InlineData("every morning give me one formula to remember", "Give me one formula to remember", RoutineRepeats.Daily, 480)]
    [InlineData("daily at 21:15 list what is due tomorrow", "List what is due tomorrow", RoutineRepeats.Daily, 1_275)]
    [InlineData("every night at 12 make a summary", "Make a summary", RoutineRepeats.Daily, 0)]
    [InlineData("please quiz me on physics every day at noon", "Quiz me on physics", RoutineRepeats.Daily, 720)]
    [InlineData("Every day at 7 a.m. ask me two questions", "Ask me two questions", RoutineRepeats.Daily, 420)]
    public void ASentenceBecomesARoutine(string text, string request, RoutineRepeats repeats, int minutes)
    {
        var routine = Read(text);
        Assert.NotNull(routine);
        Assert.Equal(request, routine.Request);
        Assert.Equal(repeats, routine.Repeats);
        Assert.Equal(minutes, routine.MinutesOfDay);
        Assert.Equal(Monday, routine.CreatedAt);
    }

    [Fact]
    public void ADayOfTheWeek()
    {
        var routine = Read("summarise my DBMS notes every Sunday at 10:30 am");
        Assert.NotNull(routine);
        Assert.Equal("Summarise my DBMS notes", routine.Request);
        Assert.Equal(1, routine.Weekday);
        Assert.Equal(630, routine.MinutesOfDay);
        Assert.Equal("Every Sunday at 10:30 am", routine.WhenText);
        // "every week" is the day it was made on.
        Assert.Equal(2, Read("every week summarise my notes")?.Weekday);
    }

    [Theory]
    [InlineData("summarise my notes")]
    [InlineData("every day")]
    [InlineData("")]
    public void NoScheduleOrNoRequestIsNoRoutine(string text) => Assert.Null(Read(text));

    [Fact]
    public void RunsOncePerSlotAndNotLongAfterIt()
    {
        var daily = Routine(RoutineRepeats.Daily, 19, "2026-11-23T10:00:00Z");
        Assert.False(daily.IsDue(At("2026-11-23T18:59:00Z"), Utc));
        Assert.True(daily.IsDue(At("2026-11-23T19:00:00Z"), Utc));
        Assert.True(daily.IsDue(At("2026-11-24T06:59:00Z"), Utc));
        Assert.False(daily.IsDue(At("2026-11-24T07:30:00Z"), Utc));

        daily = daily.Finished(At("2026-11-23T19:01:00Z"), 0.02);
        Assert.Equal(0.02, daily.SpentRupees);
        Assert.False(daily.IsDue(At("2026-11-23T20:00:00Z"), Utc));
        Assert.True(daily.IsDue(At("2026-11-24T19:00:00Z"), Utc));
        Assert.Equal(At("2026-11-24T19:00:00Z"), daily.NextRun(At("2026-11-23T20:00:00Z"), Utc));
    }

    [Fact]
    public void PausesAfterThreeFailures()
    {
        var daily = Routine(RoutineRepeats.Daily, 19, "2026-11-23T10:00:00Z");
        daily = daily.Failed(At("2026-11-24T19:00:00Z"), "Offline.").Failed(At("2026-11-24T19:00:00Z"), "Offline.");
        Assert.True(daily.IsOn);
        Assert.Null(daily.PausedBecause);
        daily = daily.Failed(At("2026-11-24T19:00:00Z"), "Offline.");
        Assert.False(daily.IsOn);
        Assert.Equal("Paused after 3 failures. Offline.", daily.PausedBecause);
        Assert.False(daily.IsDue(At("2026-11-25T19:00:00Z"), Utc));

        daily = daily.Turned(on: true, At("2026-11-24T20:00:00Z"));
        Assert.True(daily.IsOn);
        Assert.Equal(0, daily.FailuresInARow);
        Assert.Null(daily.PausedBecause);
        // Turning it on does not run a slot from earlier today.
        Assert.False(daily.IsDue(At("2026-11-24T20:01:00Z"), Utc));
        // Turned off, it keeps when it last ran.
        Assert.Equal(At("2026-11-24T20:00:00Z"), daily.Turned(on: false, At("2026-11-25T20:00:00Z")).LastRunAt);
    }

    [Fact]
    public void ASlotBeforeItWasMadeDoesNotRun() =>
        Assert.False(Routine(RoutineRepeats.Daily, 9, "2026-11-23T10:00:00Z").IsDue(At("2026-11-23T10:01:00Z"), Utc));

    [Fact]
    public void WeekdaysLeaveOutTheWeekend()
    {
        var routine = Routine(RoutineRepeats.Weekdays, 9, "2026-11-20T10:00:00Z");
        Assert.False(routine.IsDue(At("2026-11-21T09:30:00Z"), Utc)); // Saturday
        Assert.Equal(At("2026-11-23T09:00:00Z"), routine.NextRun(At("2026-11-21T09:30:00Z"), Utc));
        Assert.Equal("Monday to Friday at 9:00 am", routine.WhenText);
    }

    [Fact]
    public void ClocksThatChangeNeitherSkipNorRepeatARun()
    {
        // Clocks go from 2:00 to 3:00 on the last Sunday of March, and from 3:00 to 2:00 on the last of October.
        var summer = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test", "test summer", [summer]);
        var routine = Routine(RoutineRepeats.Daily, 2, "2026-01-01T00:00:00Z") with { MinutesOfDay = 150 };
        // 2:30 does not exist on 29 March: it runs at 3:00 summer time, which is 1:00 UTC.
        Assert.Equal(At("2026-03-29T01:00:00Z"), routine.NextRun(At("2026-03-28T12:00:00Z"), zone));
        // 2:30 comes twice on 25 October: the first one, still in summer time.
        Assert.Equal(At("2026-10-25T00:30:00Z"), routine.NextRun(At("2026-10-24T12:00:00Z"), zone));
        Assert.False(routine.Finished(At("2026-10-25T00:31:00Z"), 0).IsDue(At("2026-10-25T01:31:00Z"), zone));
    }

    [Fact]
    public void ADamagedTimeNeverRuns()
    {
        var routine = Routine(RoutineRepeats.Daily, 9, "2026-11-20T10:00:00Z");
        Assert.Null((routine with { MinutesOfDay = -5 }).NextRun(Monday, Utc));
        Assert.False((routine with { MinutesOfDay = 5_000 }).IsDue(Monday, Utc));
        Assert.False((routine with { Repeats = RoutineRepeats.Weekly, Weekday = 40 }).IsDue(Monday, Utc));
        Assert.StartsWith("Every Saturday", (routine with { Repeats = RoutineRepeats.Weekly, Weekday = 40 }).WhenText);
    }

    [Fact]
    public void ItsNoteIsNamedAfterTheRequestAndTheDay()
    {
        var routine = Routine(RoutineRepeats.Daily, 9, "2026-11-20T10:00:00Z") with { Request = "Summarise what I read in DBMS this week and list the gaps" };
        Assert.Equal("Summarise what I read in DBMS this week and, 23 Nov 2026", routine.NoteTitle(Monday));
    }
}

public class StudyJobTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);
    private static readonly string LongText = string.Concat(Enumerable.Repeat("word ", 800));

    private static StudyJob Pack()
    {
        var passages = Enumerable.Range(1, 6).Select(page => ("Unit 1.pdf", (int?)page, LongText)).Append(("Unit 2.pdf", (int?)1, LongText)).Append(("Tiny", (int?)null, "short"));
        var pack = StudyJob.RevisionPack("DBMS", passages, Now);
        Assert.NotNull(pack);
        return pack;
    }

    [Fact]
    public void QuestionsOutOfAPastedBank()
    {
        const string bank = "1. Define normalisation and explain\nits types with examples\n2) What is a B+ tree?\n\nQ3. Explain ACID properties\n- Explain deadlock\n2) What is a B+ tree?\nUnit\n";
        string[] expected = ["Define normalisation and explain its types with examples", "What is a B+ tree?", "Explain ACID properties", "Explain deadlock"];
        Assert.Equal(expected, StudyJob.Questions(bank));
        // Copied from Windows, where a line ends with two signs.
        Assert.Equal(expected, StudyJob.Questions(bank.Replace("\n", "\r\n")));
        Assert.Empty(StudyJob.Questions(""));
        Assert.Empty(StudyJob.Questions("Unit\n\n3\n"));
    }

    [Fact]
    public void ARevisionPackIsOneSittingAPart()
    {
        var pack = Pack();
        Assert.Equal(["Unit 1.pdf, pages 1 to 2", "Unit 1.pdf, pages 3 to 4", "Unit 1.pdf, pages 5 to 6", "Unit 2.pdf, page 1"], pack.Parts.Select(part => part.Title));
        Assert.All(pack.Parts, part => Assert.True(part.Document?.Length <= StudyJob.MaximumPartCharacters + 60));
        Assert.StartsWith("[page 1] word", pack.Parts[0].Document);
        Assert.Contains("\n\n[page 2] word", pack.Parts[0].Document);
        Assert.Equal("DBMS revision pack", pack.Title);
        Assert.Null(StudyJob.RevisionPack("x", [], Now));
        var cost = StudyJob.EstimatedRupees(pack.Parts);
        Assert.InRange(cost, 0.05, 1);
        Assert.True(pack.LimitRupees >= cost);
        Assert.Equal(Math.Floor(pack.LimitRupees), pack.LimitRupees);
    }

    [Fact]
    public void ALibraryTooBigForOneJobSaysSo()
    {
        var passages = Enumerable.Range(1, 50).Select(number => ($"Book {number}", (int?)null, LongText));
        var pack = StudyJob.RevisionPack("DBMS", passages, Now);
        Assert.Equal(StudyJob.MaximumParts, pack?.Parts.Count);
        Assert.Equal("DBMS revision pack (first 40 of 50 parts)", pack?.Title);
        Assert.Equal("Book 1", pack?.Parts[0].Title);
    }

    [Fact]
    public void StopsBeforeItsLimitAndSkipsAPartThatKeepsFailing()
    {
        var pack = Pack().WithPart(0, part => part with { Result = "notes", Rupees = 0.6 });
        Assert.Equal(1, pack.NextPart);
        Assert.Equal(1, pack.DoneCount);
        Assert.Equal(0.25, pack.Progress);
        Assert.True(pack.WouldPassLimit);
        pack = pack.WithPart(1, part => part with { Failures = 2 });
        Assert.Equal(2, pack.NextPart);
        Assert.Contains("## Unit 1.pdf, pages 1 to 2\n\nnotes\n", pack.Markdown);
        Assert.Contains("## Not done", pack.Markdown);
        Assert.Contains("Unit 2.pdf, page 1", pack.Markdown);
        for (var i = 0; i < pack.Parts.Count; i++) pack = pack.WithPart(i, part => part with { Result = "x" });
        Assert.Null(pack.NextPart);
        Assert.DoesNotContain("## Not done", pack.Markdown);
    }

    [Fact]
    public void AnAnswerBankHasAPartForEachQuestion()
    {
        var bank = StudyJob.AnswerBank(null, Enumerable.Range(1, 60).Select(number => $"Question number {number}").ToArray(), null, Now);
        Assert.Equal(StudyJob.MaximumParts, bank?.Parts.Count);
        Assert.Equal("answer bank (first 40 of 60)", bank?.Title);
        var marked = StudyJob.AnswerBank("OS", ["Explain deadlock"], "Write a 5-mark answer.", Now);
        Assert.Equal("OS answer bank", marked?.Title);
        Assert.Equal("Explain deadlock\n\n(Write a 5-mark answer.)", marked?.Parts[0].Request);
        Assert.Null(marked?.Parts[0].Document);
        Assert.Null(StudyJob.AnswerBank("OS", [], null, Now));
    }

    [Fact]
    public void TheRequestIsTheMacsOwn()
    {
        if (MacSource.Read("StudySkills.swift") is not { } swift) return;
        Assert.Contains($"static let revisionRequest = {MacSource.Quoted(StudyJob.RevisionRequest)}", swift);
    }
}
