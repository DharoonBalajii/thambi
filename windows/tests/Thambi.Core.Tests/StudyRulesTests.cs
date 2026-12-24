using System.Text.Json;
using Thambi.Core.Audio;
using Thambi.Core.Planner;
using Thambi.Core.Privacy;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

// Ports of the checks in Tests/study/main.swift and Tests/core/main.swift: the same inputs, and the
// values the Mac gives.

public class StudyLanguageTests
{
    [Fact]
    public void IndianScripts_AreSeen()
    {
        Assert.True(StudyLanguageRules.IsMostlyIndianScript("டெட்லாக் என்றால் என்ன?"));
        Assert.True(StudyLanguageRules.IsMostlyIndianScript("डेडलॉक क्या है"));
        Assert.False(StudyLanguageRules.IsMostlyIndianScript("deadlock na enna?"));
        Assert.False(StudyLanguageRules.IsMostlyIndianScript("What is paging (பக்கம்)?"));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("அஆ", false)]
    [InlineData("அஆஇ", true)]
    [InlineData("அஆஇ ab", true)]
    [InlineData("அஆஇ abc", false)]
    public void IndianScripts_NeedThreeLettersAndMoreThanTheLatinOnes(string text, bool expected) =>
        Assert.Equal(expected, StudyLanguageRules.IsMostlyIndianScript(text));

    [Fact]
    public void HalfAnEmoji_IsNoLetter() => Assert.True(StudyLanguageRules.IsMostlyIndianScript("அஆஇ \uD83D"));

    [Fact]
    public void Instructions_FollowTheChoice()
    {
        Assert.Contains("english", StudyLanguage.English.Instruction(answeringStudent: true));
        Assert.Equal("", StudyLanguage.SameAsQuestion.Instruction(answeringStudent: false));
        Assert.Contains("the student wrote in", StudyLanguage.SameAsQuestion.Instruction(answeringStudent: true));
        Assert.Contains("tamil script", StudyLanguage.Tamil.Instruction(answeringStudent: false));
        Assert.Equal(StudyLanguage.Tanglish.Instruction(answeringStudent: true), StudyLanguage.Tanglish.Instruction(answeringStudent: false));
    }

    [Fact]
    public void Names_AreTheMacs()
    {
        string[] raw = ["sameAsQuestion", "english", "tamil", "hindi", "telugu", "kannada", "malayalam", "bengali", "marathi", "tanglish", "hinglish"];
        Assert.Equal(raw, StudyLanguageRules.All.Select(language => JsonNamingPolicy.CamelCase.ConvertName(language.ToString())));
        Assert.Equal(StudyLanguageRules.All.Count, StudyLanguageRules.All.Select(language => language.Title()).Distinct().Count());
    }

    [Fact]
    public void Prompts_AreTheSameAsInSwift()
    {
        if (MacSource.Read("StudyLanguage.swift") is not { } swift) return;
        Assert.Equal(MacSource.LongText("StudyLanguage.swift", "searchTranslationPrompt"), StudyLanguageRules.SearchTranslationPrompt);
        foreach (var language in StudyLanguageRules.All)
        {
            Assert.Contains(MacSource.Quoted(language.Title()), swift);
            var instruction = language.Instruction(answeringStudent: true);
            if (language is StudyLanguage.SameAsQuestion or StudyLanguage.English)
            {
                Assert.Contains(MacSource.Quoted(instruction), swift);
                continue;
            }
            // "write in <name>. keep technical terms ...": the name and the sentence stand apart in Swift.
            const string start = "\n- write in ";
            Assert.StartsWith(start, instruction);
            var end = instruction.IndexOf(". keep technical terms", StringComparison.Ordinal);
            Assert.Contains(MacSource.Quoted(instruction[start.Length..end]), swift);
            Assert.Contains(MacSource.Quoted(start + "NAME" + instruction[end..]).Replace("NAME", "\\(promptName)"), swift);
        }
    }
}

public class StudyAnswerFormatTests
{
    [Theory]
    [InlineData("Explain deadlock for 5 marks", 5)]
    [InlineData("write a 10-mark answer on paging", 10)]
    [InlineData("2 marks: define entropy", 2)]
    [InlineData("16m answer on transformers", 16)]
    [InlineData("a 16m tall tower", null)] // sixteen metres
    [InlineData("13 marks question on BJT", 10)]
    [InlineData("explain paging in 5 minutes", null)]
    [InlineData("what is a primary key", null)]
    [InlineData("100 marks exam tips", null)]
    [InlineData("FOR 13 MARKS", 10)]
    [InlineData("10 - marks", 10)]
    [InlineData("5marks", 5)]
    [InlineData("3 marks and 16 marks", 2)]
    [InlineData("0 marks", null)]
    [InlineData("25 marks", 16)]
    [InlineData("26 marks", null)]
    [InlineData("Q5 marks", null)]
    [InlineData("_5 marks", null)]
    [InlineData("5 marks விடை", 5)]
    [InlineData("விடை5 marks", null)] // the vowel sign before the 5 belongs to a word
    [InlineData("5 marksவிடை", null)]
    [InlineData("answer 5m\u0301", null)]
    [InlineData("௫ marks", null)]
    [InlineData("", null)]
    public void Marks_AreReadFromTheQuestion(string question, int? marks) =>
        Assert.Equal(marks, (int?)StudyAnswerFormatRules.Detected(question));

    [Fact]
    public void Shapes_HaveInstructionsAndRoom()
    {
        Assert.Null(StudyAnswerFormat.Normal.Instruction());
        Assert.Contains("10-mark", StudyAnswerFormat.TenMarks.Instruction());
        Assert.Equal([1_200, 300, 700, 1_500, 2_300], StudyAnswerFormatRules.All.Select(format => format.MaximumOutputTokens()));
        Assert.Equal(["Normal answer", "2 marks", "5 marks", "10 marks", "16 marks"], StudyAnswerFormatRules.All.Select(format => format.Title()));
        Assert.Equal("Normal", StudyAnswerFormat.Normal.ShortTitle());
    }

    [Fact]
    public void Prompts_AreTheSameAsInSwift()
    {
        if (MacSource.Read("StudyAnswerFormat.swift") is not { } swift) return;
        foreach (var format in StudyAnswerFormatRules.All)
            if (format.Instruction() is { } instruction) Assert.Contains(MacSource.Quoted(instruction), swift);
    }
}

public class StudyReminderPlanTests
{
    // 25 November 2026, eight in the evening, in the time zone of the student's PC.
    private static readonly TimeZoneInfo India = TimeZoneInfo.CreateCustomTimeZone("test-india", TimeSpan.FromMinutes(330), null, null);
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 20, 0, 0, TimeSpan.FromMinutes(330));
    private static readonly Dictionary<string, int> NoTasks = [];

    [Fact]
    public void Reminders_SayWhatIsDue()
    {
        var reminders = StudyReminderPlan.Upcoming([Now, Now.AddDays(2)], new Dictionary<string, int> { ["2026-11-27"] = 2 }, 19, 0, Now, zone: India);
        Assert.Equal(6, reminders.Count); // today's seven o'clock has passed
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 19, 0, 0, TimeSpan.FromMinutes(330)), reminders[0].At);
        Assert.Equal("1 card to review.", reminders[0].Body);
        Assert.Equal("1 card to review and 2 tasks on today's plan.", reminders[1].Body);
        Assert.Equal("2 cards to review.", reminders[2].Body);
    }

    [Fact]
    public void Reminders_StayQuietWhenNothingIsDue()
    {
        Assert.Empty(StudyReminderPlan.Upcoming([], NoTasks, 19, 0, Now, zone: India));
        Assert.Empty(StudyReminderPlan.Upcoming([Now.AddDays(30)], NoTasks, 19, 0, Now, zone: India));
        Assert.Equal("1 task on today's plan.", Assert.Single(StudyReminderPlan.Upcoming([], new Dictionary<string, int> { ["2026-11-26"] = 1 }, 19, 0, Now, zone: India)).Body);
    }

    [Fact]
    public void Reminders_AreNeverInThePast()
    {
        // At the very minute it is too late for today, a minute before it is not.
        Assert.Equal(26, StudyReminderPlan.Upcoming([Now.AddDays(-1)], NoTasks, 20, 0, Now, zone: India)[0].At.Day);
        Assert.Equal(25, StudyReminderPlan.Upcoming([Now.AddDays(-1)], NoTasks, 20, 1, Now, zone: India)[0].At.Day);
    }

    [Fact]
    public void Reminders_SurviveTheNightTheClocksChange()
    {
        // From 02:00 to 03:00 on 29 March there is no such time, and on 25 October every minute of it comes twice.
        var summer = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25));
        var zone = TimeZoneInfo.CreateCustomTimeZone("test-summer", TimeSpan.FromHours(1), null, null, null, [summer]);

        var spring = new DateTimeOffset(2026, 3, 28, 12, 0, 0, TimeSpan.FromHours(1));
        var skipped = StudyReminderPlan.Upcoming([spring], NoTasks, 2, 30, spring, days: 2, zone: zone);
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 3, 0, 0, TimeSpan.FromHours(2)), Assert.Single(skipped).At);

        var autumn = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.FromHours(2));
        var twice = StudyReminderPlan.Upcoming([autumn], NoTasks, 2, 30, autumn, days: 2, zone: zone);
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(2)), Assert.Single(twice).At);
    }

    [Fact]
    public void OpenTasks_AreCountedOverEveryPlan()
    {
        var day = new PlanDay(new DateOnly(2026, 11, 26), [new PlanTask(PlanTaskKind.Learn, "Unit 1"), new PlanTask(PlanTaskKind.Papers)]);
        var ticked = new HashSet<string> { day.Tasks[0].IdOn(day.Key) };
        var tasks = StudyReminderPlan.OpenTasks([([day], ticked), ([day], new HashSet<string>())]);
        Assert.Equal(3, tasks["2026-11-26"]);
        Assert.Empty(StudyReminderPlan.OpenTasks([]));
    }
}

public class StudyPaletteTests
{
    [Fact]
    public void Titles_AreRankedLikeOnTheMac()
    {
        Assert.Equal(100, StudyPalette.Score("plan", "Plan"));
        Assert.True(StudyPalette.Score("pla", "Plan") > StudyPalette.Score("pla", "Explain a topic"));
        Assert.True(StudyPalette.Score("sys", "Operating systems") > StudyPalette.Score("tems", "Operating systems"));
        Assert.True(StudyPalette.Score("tems", "Operating systems") > 0);
        Assert.True(StudyPalette.Score("os", "Operating Systems") > 0);
        Assert.Equal(0, StudyPalette.Score("zq", "Operating Systems"));
        Assert.True(StudyPalette.Score("unit process", "Processes unit 2") > 0);
        Assert.Equal(0, StudyPalette.Score("", "x"));
        Assert.True(StudyPalette.Score("செயல்", "செயல்முறை குறிப்புகள்") > 80);
    }

    [Theory]
    [InlineData("resume", "Résumé tips", 85.4545)]
    [InlineData("RÉSUMÉ", "resume", 100)]
    [InlineData("re\u0301sume\u0301", "Résumé", 100)]
    [InlineData("strasse", "Straße", 100)]
    [InlineData("abc", "ＡＢＣ", 100)]
    [InlineData("fi", "ﬁle", 85)]
    [InlineData("கா", "காலம்", 83.3333)]
    [InlineData("ல", "காலம்", 43.3333)]
    [InlineData("க", "கா", 0)] // with its vowel sign it is another letter
    [InlineData("ह", "हिन्दी", 0)]
    [InlineData("opsy", "Operating systems", 17)]
    [InlineData("os", "Pros and cons", 41.5385)]
    [InlineData("process", "Unit 2: Processes", 64.1176)]
    [InlineData("cess uni", "Unit 2: Processes", 35)]
    [InlineData("b s", "banana split", 57.5)]
    [InlineData("  plan ", "Plan", 100)]
    [InlineData("plan", "", 0)]
    [InlineData("😀", "😀 party", 81.4286)]
    public void Scores_AreTheMacs(string query, string title, double expected) => Assert.Equal(expected, StudyPalette.Score(query, title), 3);

    [Theory]
    [InlineData("deadlock", "Some long words come before this. A deadlock is a set of processes.", 110, "…come before this. A deadlock is a set of processes.")]
    [InlineData("zzz", "Short text", 110, "Short text")]
    [InlineData("DEADLOCK", "A  \n deadlock", 110, "A deadlock")]
    [InlineData("resume", "My résumé is here", 110, "My résumé is here")]
    [InlineData("is a", "this is a test of short words only", 10, "this is a ")]
    [InlineData("quantum", "abcdefghijklmnopqrstuvwxyzabcdefquantum", 20, "…ijklmnopqrstuvwxyzab")]
    [InlineData("காலம்", "இது ஒரு நீண்ட வாக்கியம் ஆகும் அதன் பிறகு காலம் வருகிறது", 20, "…நீண்ட வாக்கியம் ஆகும் அதன் பிற")]
    [InlineData("set process", "A deadlock is a set of processes each waiting", 12, "A deadlock i")]
    [InlineData("", "", 110, "")]
    public void Snippets_ShowThePlaceOfTheWord(string query, string passage, int length, string expected) =>
        Assert.Equal(expected, StudyPalette.Snippet(query, passage, length));

    [Fact]
    public void DamagedText_IsNoReasonToStop()
    {
        // Half of an emoji, and a code that is never a letter: Normalize throws on both.
        Assert.Equal(0, StudyPalette.Score("plan", "\uD83D\uFFFE"));
        Assert.Equal(0, StudyPalette.Score("\uDE00", "Plan"));
        Assert.StartsWith("a paging", StudyPalette.Snippet("paging \uD83D", "a paging \uDE00 b"));
    }
}

public class MicrophoneChoiceTests
{
    private static readonly InputDevice Headset = new("headset", "Bluetooth headset", IsBuiltIn: false, IsBluetooth: true);
    private static readonly InputDevice BuiltIn = new("built-in", "Laptop microphone", IsBuiltIn: true, IsBluetooth: false);
    private static readonly InputDevice Usb = new("usb", "USB microphone", IsBuiltIn: false, IsBluetooth: false);

    private static InputDevice? Preferred(MicrophoneChoice choice, InputDevice? system, InputDevice? builtIn, bool failed = false) =>
        MicrophoneRules.PreferredDevice(choice, system, builtIn, failed);

    [Fact]
    public void Automatic_LeavesABluetoothHeadsetInItsGoodSound()
    {
        Assert.Equal(BuiltIn, Preferred(MicrophoneChoice.Automatic, Headset, BuiltIn));
        Assert.Null(Preferred(MicrophoneChoice.Automatic, Usb, BuiltIn));
        Assert.Null(Preferred(MicrophoneChoice.Automatic, BuiltIn, BuiltIn));
        Assert.Null(Preferred(MicrophoneChoice.Automatic, Headset, null)); // a desktop PC has no other
        Assert.Null(Preferred(MicrophoneChoice.Automatic, null, BuiltIn));
    }

    [Fact]
    public void SystemInput_IsLeftAloneUntilItFails()
    {
        Assert.Null(Preferred(MicrophoneChoice.SystemDefault, Headset, BuiltIn));
        Assert.Equal(BuiltIn, Preferred(MicrophoneChoice.SystemDefault, Headset, BuiltIn, failed: true));
        Assert.Equal(BuiltIn, Preferred(MicrophoneChoice.Automatic, Usb, BuiltIn, failed: true));
        Assert.Null(Preferred(MicrophoneChoice.Automatic, BuiltIn, BuiltIn, failed: true)); // the same one would fail again
        Assert.Null(Preferred(MicrophoneChoice.Automatic, Usb, null, failed: true));
    }

    [Fact]
    public void Log_NeverNamesTheHeadset()
    {
        foreach (var chosen in new[] { null, BuiltIn, Headset })
            Assert.DoesNotContain(Headset.Name, MicrophoneRules.LogLabel(chosen, Headset));
        Assert.Equal("system input", MicrophoneRules.LogLabel(null, Usb));
        Assert.Equal("no microphone found", MicrophoneRules.LogLabel(null, null));
        Assert.Equal(["Automatic", "System input"], MicrophoneRules.All.Select(choice => choice.MenuTitle()));
    }
}

public class ThambiPrivacyTests
{
    [Fact]
    public void Version_IsTheMacs()
    {
        if (MacSource.Read("ThambiPrivacy.swift") is not { } swift) return;
        Assert.Contains($"static let currentVersion = {ThambiPrivacy.CurrentVersion}\n", swift);
    }

    [Fact]
    public void NewVersion_AsksAgain()
    {
        Assert.False(ThambiPrivacy.HasAccepted(0));
        Assert.False(ThambiPrivacy.HasAccepted(ThambiPrivacy.CurrentVersion - 1));
        Assert.True(ThambiPrivacy.HasAccepted(ThambiPrivacy.CurrentVersion));
    }

    [Fact]
    public void Documents_AreTheOnesThatShip()
    {
        Assert.Equal("PRIVACY.md", LegalDocument.Privacy.FileName());
        Assert.Equal("TERMS.md", LegalDocument.Terms.FileName());
        if (MacSource.Read("ThambiPrivacy.swift") is null) return;
        Assert.NotNull(MacSource.Read(Path.Combine("Legal", LegalDocument.Privacy.FileName())));
        Assert.NotNull(MacSource.Read(Path.Combine("Legal", LegalDocument.Terms.FileName())));
    }
}

public class StudySampleTests
{
    [Fact]
    public void Text_IsTheMacs()
    {
        if (MacSource.Read("StudySample.swift") is not { } swift) return;
        Assert.Equal(MacSource.LongText("StudySample.swift", "text"), StudySample.Text);
        Assert.Contains(MacSource.Quoted(StudySample.Subject), swift);
        Assert.Contains(MacSource.Quoted(StudySample.FileName), swift);
    }

    [Fact]
    public void Guide_ShowsUntilEverythingWasTried()
    {
        Assert.True(StudyGuide.ShouldShow(isHidden: false, hasMaterials: false, didAsk: false, didQuiz: false));
        Assert.True(StudyGuide.ShouldShow(isHidden: false, hasMaterials: true, didAsk: true, didQuiz: false));
        Assert.False(StudyGuide.ShouldShow(isHidden: false, hasMaterials: true, didAsk: true, didQuiz: true));
        Assert.False(StudyGuide.ShouldShow(isHidden: true, hasMaterials: false, didAsk: false, didQuiz: false));
    }
}
