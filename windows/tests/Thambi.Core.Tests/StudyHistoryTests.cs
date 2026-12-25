using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Core.Usage;

namespace Thambi.Core.Tests;

// Ports of the checks in Tests/study/main.swift and Tests/core/main.swift: the same inputs, and the
// values the Mac gives.

public class StudyInsightsTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    private static StudyAttempt Attempt(string topic, AnswerVerdict verdict, double daysAgo = 0, string? question = null, bool sure = false) => new()
    {
        At = Now.AddDays(-daysAgo), Subject = "OS", Topic = topic, Question = question ?? Guid.NewGuid().ToString(),
        Expected = "e", StudentAnswer = "s", Verdict = verdict, WasSure = sure,
    };

    private static readonly StudyAttempt[] Mixed =
    [
        Attempt("Paging", AnswerVerdict.Wrong), Attempt("Paging", AnswerVerdict.Wrong), Attempt("Paging", AnswerVerdict.Partly),
        Attempt("Threads", AnswerVerdict.Correct), Attempt("Threads", AnswerVerdict.Wrong), Attempt("Threads", AnswerVerdict.Correct),
        Attempt("Files", AnswerVerdict.Wrong),
    ];

    [Fact]
    public void WeakTopics_ComeWeakestFirst()
    {
        var weakest = StudyInsights.WeakTopics(Mixed, Now);
        Assert.Equal(["Paging", "Threads"], weakest.Select(t => t.Topic)); // one answer is not enough
        Assert.Equal(17, weakest[0].PercentRight);
        Assert.Equal(67, weakest[1].PercentRight);
        Assert.Empty(StudyInsights.WeakTopics(Mixed, Now, subject: "DBMS"));
        Assert.Empty(StudyInsights.WeakTopics([], Now));
    }

    [Fact]
    public void OldMisses_Fade()
    {
        StudyAttempt[] attempts =
        [
            Attempt("Old", AnswerVerdict.Wrong, daysAgo: 90), Attempt("Old", AnswerVerdict.Wrong, daysAgo: 90),
            Attempt("Old", AnswerVerdict.Correct), Attempt("Old", AnswerVerdict.Correct),
        ];
        Assert.True(StudyInsights.WeakTopics(attempts, Now)[0].Weakness < 0.35);
    }

    [Fact]
    public void SureButWrong_CountsMore()
    {
        StudyAttempt[] attempts =
        [
            Attempt("A", AnswerVerdict.Wrong, sure: true), Attempt("A", AnswerVerdict.Correct),
            Attempt("B", AnswerVerdict.Wrong), Attempt("B", AnswerVerdict.Correct),
        ];
        Assert.Equal("A", StudyInsights.WeakTopics(attempts, Now)[0].Topic);
    }

    [Fact]
    public void ForgottenCards_Count()
    {
        Assert.Equal("Cards", StudyInsights.WeakTopics([], Now, [new TopicLapses("OS", "Cards", 3)])[0].Topic);
        Assert.Empty(StudyInsights.WeakTopics([], Now, [new TopicLapses("OS", "Cards", 1)]));
        Assert.Empty(StudyInsights.WeakTopics([], Now, [new TopicLapses("OS", "Cards", 3)], subject: "DBMS"));
    }

    [Fact]
    public void AnswersFromTheFuture_CountAsToday()
    {
        // The PC's clock was a year ahead when these were answered, and has been put right.
        var topic = StudyInsights.WeakTopics([Attempt("A", AnswerVerdict.Wrong, daysAgo: -365), Attempt("A", AnswerVerdict.Correct)], Now)[0];
        Assert.Equal(0.5, topic.Weakness, 9);
    }

    [Fact]
    public void Mistakes_AreThoseNotPutRight()
    {
        StudyAttempt[] book =
        [
            Attempt("T", AnswerVerdict.Wrong, daysAgo: 2, question: "Q1"), Attempt("T", AnswerVerdict.Correct, daysAgo: 1, question: "q1"),
            Attempt("T", AnswerVerdict.Wrong, daysAgo: 1, question: "Q2"), Attempt("T", AnswerVerdict.Wrong, daysAgo: 0, question: "Q2"),
        ];
        Assert.Equal("Q2", Assert.Single(StudyInsights.Mistakes(book)).Question);
        Assert.Equal(Now, StudyInsights.Mistakes(book)[0].At);
        Assert.Empty(StudyInsights.Mistakes(book, "DBMS"));
        Assert.Empty(StudyInsights.Mistakes([Attempt("T", AnswerVerdict.Wrong) with { IsResolved = true }]));
        Assert.True(StudyInsights.IsSameQuestion(book[0], book[1]));
        Assert.False(StudyInsights.IsSameQuestion(book[0], book[2]));
        Assert.False(StudyInsights.IsSameQuestion(book[0], book[1] with { Subject = "DBMS" }));
    }

    [Fact]
    public void Topic_IsTheUnitOrTheMaterial()
    {
        Assert.Equal("Unit 2 Paging", StudyInsights.TopicOf("what is paging", ["Unit 1 Files", "Unit 2 Paging"], "Book"));
        Assert.Equal("Book", StudyInsights.TopicOf("what is x", ["Unit 1 Files"], "Book"));
        Assert.Equal("Book", StudyInsights.TopicOf("what is paging", [], "Book"));
    }

    [Fact]
    public void Suggestions_StartWithTheMostUseful()
    {
        var weak = StudyInsights.WeakTopics(Mixed, Now);
        var never = new Dictionary<string, DateTimeOffset>();
        var osToday = new Dictionary<string, DateTimeOffset> { ["OS"] = Now };
        Assert.Equal([new StudySuggestion.AddMaterials()], StudyInsights.Suggestions(0, [], [], never));
        Assert.Equal([new StudySuggestion.Review(3), new StudySuggestion.WeakTopic("OS", "Paging"), new StudySuggestion.Quiz("DBMS")],
            StudyInsights.Suggestions(3, weak, ["OS", "DBMS"], osToday));
        Assert.Equal([new StudySuggestion.Quiz("DBMS")], StudyInsights.Suggestions(0, [], ["OS", "DBMS"], osToday));
        Assert.Equal([new StudySuggestion.Review(2)], StudyInsights.Suggestions(2, [], [], never));
    }

    [Fact]
    public void Accuracy_LooksAtTheLastDays()
    {
        Assert.Equal((2, 7), StudyInsights.Accuracy(Mixed, 7, Now));
        Assert.Equal((0, 0), StudyInsights.Accuracy([Attempt("T", AnswerVerdict.Correct, daysAgo: 8)], 7, Now));
    }
}

public class ConversationRulesTests
{
    private static readonly TimeZoneInfo India = TimeZoneInfo.CreateCustomTimeZone("test-india", TimeSpan.FromMinutes(330), null, null);
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 20, 0, 0, TimeSpan.FromMinutes(330));

    private static SavedConversation Conversation(string question, int daysAgo = 0, string? subject = null) => new()
    {
        Subject = subject,
        UpdatedAt = Now.AddDays(-daysAgo),
        Messages =
        [
            new ConversationMessage { IsStudent = true, Text = question },
            new ConversationMessage
            {
                IsStudent = false, Text = "An answer about semaphores", CitedNumbers = [1],
                Sources = [new StudySource(1, Guid.NewGuid(), "Book", "OS", 2, new string('x', 5_000), 1), new StudySource(2, Guid.NewGuid(), "B", "OS", 1, "y", 1)],
            },
        ],
    };

    [Fact]
    public void OnlyCitedPassages_AreKept()
    {
        var kept = ConversationRules.Prepared(Conversation("What is a semaphore?"));
        var source = Assert.Single(kept.Messages[1].Sources);
        Assert.Equal(1, source.Number);
        Assert.Equal(1_200, source.Text.Length);
        Assert.Equal("What is a semaphore?", kept.Title);
    }

    [Fact]
    public void LongConversations_KeepTheirLatestMessages()
    {
        var messages = Enumerable.Range(0, 70).Select(i => new ConversationMessage { IsStudent = i % 2 == 0, Text = $"message {i}" }).ToArray();
        var kept = ConversationRules.Prepared(new SavedConversation { Messages = messages });
        Assert.Equal(60, kept.Messages.Count);
        Assert.Equal("message 10", kept.Messages[0].Text);
        Assert.Equal("message 69", kept.Messages[^1].Text);
    }

    [Fact]
    public void Title_IsTheFirstQuestionOnOneLine()
    {
        Assert.Equal("Conversation", new SavedConversation { Messages = [] }.Title);
        // 80 characters as a reader counts them: a Tamil letter with its vowel sign is one.
        var title = new SavedConversation
        {
            Messages =
            [
                new ConversationMessage { IsStudent = false, Text = "hello" },
                new ConversationMessage { IsStudent = true, Text = "What\n\n is  this?\t" + string.Concat(Enumerable.Repeat("மி", 100)) },
            ],
        }.Title;
        Assert.Equal("What is this? " + string.Concat(Enumerable.Repeat("மி", 66)), title);
    }

    [Fact]
    public void Conversations_AreGroupedByDay()
    {
        SavedConversation[] all = [Conversation("old", 20), Conversation("paging", 1), Conversation("threads", subject: "OS"), Conversation("locks", 3)];
        Assert.Equal(["Today", "Yesterday", "This week", "Earlier"], ConversationRules.Grouped(ConversationRules.Search("", all), Now, India).Select(g => g.Title));
        Assert.Equal(["Yesterday"], ConversationRules.Grouped([all[1]], Now, India).Select(g => g.Title));
        Assert.Empty(ConversationRules.Grouped([], Now, India));
        // Ten past midnight: twenty minutes ago was yesterday. A clock that was set back: still today.
        var midnight = new DateTimeOffset(2026, 11, 26, 0, 10, 0, TimeSpan.FromMinutes(330));
        Assert.Equal("Yesterday", Assert.Single(ConversationRules.Grouped([Conversation("late") with { UpdatedAt = midnight.AddMinutes(-20) }], midnight, India)).Title);
        Assert.Equal("Today", Assert.Single(ConversationRules.Grouped([Conversation("ahead", -3)], Now, India)).Title);
    }

    [Fact]
    public void Search_NeedsEveryWord()
    {
        SavedConversation[] all = [Conversation("old", 20), Conversation("paging", 1), Conversation("threads", subject: "OS"), Conversation("locks", 3)];
        Assert.Equal(["paging"], ConversationRules.Search("SEMAPHORES paging", all).Select(c => c.Title));
        Assert.Equal("threads", Assert.Single(ConversationRules.Search("os threads", all)).Title);
        Assert.Equal(["threads", "paging", "locks", "old"], ConversationRules.Search("  ", all).Select(c => c.Title));
        Assert.Empty(ConversationRules.Search("semaphores \uD83D", all));
    }

    [Fact]
    public void Oldest_GoPastTheLimit()
    {
        var overflow = ConversationRules.Overflow(Enumerable.Range(0, 305).Select(i => Conversation($"q{i}", i)).ToArray());
        Assert.Equal(["q300", "q301", "q302", "q303", "q304"], overflow.Select(c => c.Title));
    }
}

public class ReadableTextTests
{
    [Fact]
    public void Characters_AreCountedAsRead()
    {
        Assert.Equal(3, ReadableText.Count("காலம்"));
        Assert.Equal(1, ReadableText.Count("e\u0301"));
        Assert.Equal(1, ReadableText.Count("👩‍💻"));
        Assert.Equal(0, ReadableText.Count(""));
        Assert.Equal("கா", ReadableText.Prefix("காலம்", 1));
        Assert.Equal("👩‍💻", ReadableText.Prefix("👩‍💻👩‍💻", 1));
        Assert.Equal("", ReadableText.Prefix("abc", 0));
        Assert.Equal("ab", ReadableText.Prefix("ab", 5));
    }

    [Fact]
    public void Words_AreFoundAsWholeCharacters()
    {
        Assert.Equal(-1, ReadableText.PositionOf("கா", "க")); // with its vowel sign it is another letter
        Assert.Equal(0, ReadableText.PositionOf("காலம்", "கா"));
        Assert.Equal(-1, ReadableText.PositionOf("abc", ""));
        Assert.Equal(2, ReadableText.PositionOf("காகம்", "க")); // the first one has a vowel sign
        Assert.True(ReadableText.HasPrefix("deadlock", "dead"));
        Assert.False(ReadableText.HasPrefix("e\u0301t", "e"));
        Assert.Equal(ReadableText.Comparable("RE\u0301SUME\u0301"), ReadableText.Comparable("résumé"));
        Assert.Equal("a\uFFFDb\uFFFD", ReadableText.Comparable("a\uD83Db\uFFFF"));
    }
}

public class StudyCostTests
{
    [Fact]
    public void Prices_AreTheMacs()
    {
        Assert.Equal((2_000 * 0.10 + 1_000 * 0.01 + 300 * 0.50) / 1_000_000 * 94, StudyCost.Rupees(2_000, 1_000, 0, 300), 9);
        var haiku = StudyCost.Rupees(1_000, 0, 0, 500);
        Assert.Equal(0.0329, haiku, 4);
        Assert.Equal(20, StudyCost.Rupees(1_000, 0, 0, 500, "anthropic/claude-sonnet-5.5") / haiku, 2);
        Assert.Equal(0.06, StudyCost.Dollars(120_000, 0, 0, 0), 4);
        Assert.Equal(0.000355, StudyCost.Dollars(2_000, 1_000, 0, 200, "deepseek/deepseek-v4-flash-0731"), 9);
        Assert.True(StudyCost.Dollars(0, 0, 1_000, 0, isHourCache: true) > StudyCost.Dollars(0, 0, 1_000, 0));
        Assert.Equal("under ₹0.01", StudyCost.Label(0.004));
        Assert.Equal("₹0.03", StudyCost.Label(0.034));
    }
}

public class ThambiUsageTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    private static readonly UsageEvent[] Events =
    [
        new() { At = Now.AddSeconds(-60), Kind = UsageKind.Spoken, Input = 1000, Cached = 3000, Output = 200, Rupees = 0.5, Seconds = 2 },
        new() { At = Now.AddSeconds(-120), Kind = UsageKind.Typed, Input = 500, CacheWrite = 1000, Output = 300, Rupees = 0.8, Seconds = 4 },
        new() { At = Now.AddDays(-2), Kind = UsageKind.Practice, Input = 100, Output = 900, Rupees = 0.2, Seconds = 6 },
        new() { At = Now.AddSeconds(-30), Kind = UsageKind.Spoken, Seconds = 1, Error = "Rate limited" },
        new() { At = Now.AddDays(-100), Kind = UsageKind.Typed, Rupees = 9, Seconds = 1 },
    ];

    [Fact]
    public void Lines_AreReadBack()
    {
        var lines = string.Join('\n', Events.Select(ThambiUsage.Line)) + "\nnot json\n{\"broken\": true}\n";
        Assert.Equal(Events, ThambiUsage.EventsFromLines(lines));
        Assert.DoesNotContain("question", lines);
        Assert.True(ThambiUsage.Line(Events[0]).Length < 200);
    }

    [Fact]
    public void Lines_AreTheMacs()
    {
        // Written by the Mac's JSONEncoder, with a time that has a fraction.
        const string line = """{"at":1799999940.25,"cacheWrite":0,"cached":3000,"input":1000,"kind":"spoken","output":200,"rupees":0.5,"seconds":2.5}""";
        var usage = Assert.Single(ThambiUsage.EventsFromLines(line));
        Assert.Equal(Now.AddSeconds(-59.75), usage.At);
        Assert.Null(usage.Error);
        Assert.Equal(line, ThambiUsage.Line(usage));
        Assert.Contains("\"error\":\"Offline\"", ThambiUsage.Line(usage with { Error = ThambiUsage.Offline }));
        Assert.Equal(usage, Assert.Single(ThambiUsage.EventsFromLines(line + "\r\n")));
    }

    [Theory]
    [InlineData("""{"at":1e300,"kind":"spoken"}""")]
    [InlineData("""{"at":-1e300,"kind":"spoken"}""")]
    [InlineData("""{"at":1800000000,"kind":"sung"}""")]
    [InlineData("""{"at":1800000000}""")]
    [InlineData("""{"kind":"spoken"}""")]
    [InlineData("""{"at":1800000000,"kind":"spoken","input":-5}""")]
    [InlineData("""{"at":1800000000,"kind":"spoken","input":99999999999}""")]
    [InlineData("""{"at":1800000000,"kind":"spoken","rupees":-1}""")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\u0000")]
    public void DamagedLines_AreSkipped(string line) => Assert.Empty(ThambiUsage.EventsFromLines(line));

    [Fact]
    public void LongLines_AreSkippedAndLongLabelsReplaced()
    {
        static string WithError(int length) => $$"""{"at":1800000000,"kind":"spoken","error":"{{new string('x', length)}}"}""";
        Assert.Empty(ThambiUsage.EventsFromLines(WithError(5_000)));
        Assert.Equal(ThambiUsage.OtherError, Assert.Single(ThambiUsage.EventsFromLines(WithError(500))).Error);
    }

    [Fact]
    public void OldEvents_AreDropped()
    {
        var kept = ThambiUsage.Pruned(Events, Now);
        Assert.Equal(4, kept.Count);
        Assert.Equal(UsageKind.Practice, kept[0].Kind);
        var many = Enumerable.Range(0, 6_000).Select(i => new UsageEvent { At = Now.AddSeconds(-i), Kind = UsageKind.Spoken }).ToArray();
        Assert.Equal(ThambiUsage.MaximumEvents, ThambiUsage.Pruned(many, Now).Count);
        Assert.Empty(ThambiUsage.Pruned([new UsageEvent { At = Now.AddDays(400), Kind = UsageKind.Typed }], Now));
    }

    [Fact]
    public void Days_IncludeTheEmptyOnes()
    {
        var days = ThambiUsage.Days(ThambiUsage.Pruned(Events, Now), 7, Now, TimeZoneInfo.Utc);
        Assert.Equal(7, days.Count);
        Assert.Equal(new DateOnly(2027, 1, 15), days[^1].Date);
        Assert.Equal((2, 1, 6000L), (days[^1].Answers, days[^1].Failures, days[^1].Tokens));
        Assert.Equal(1.3, days[^1].Rupees, 4);
        Assert.Equal(1, days[4].Answers);
        Assert.All(days.Take(3), day => Assert.Equal(0, day.Answers));
    }

    [Fact]
    public void Totals_AddUp()
    {
        var kept = ThambiUsage.Pruned(Events, Now);
        var totals = ThambiUsage.Totals(kept, Now.AddDays(-30));
        Assert.Equal(3, totals.Answers);
        Assert.Equal(1, totals.Failures);
        Assert.Equal(1.5, totals.Rupees, 4);
        Assert.Equal(3000.0 / 5600.0, totals.CacheShare, 4);
        Assert.Equal(4, totals.AverageSeconds, 9);
        Assert.Equal(0.25, totals.FailureShare, 4);
        foreach (var kind in Enum.GetValues<UsageKind>()) Assert.Equal(1, totals.ByKind[kind].Answers);

        var empty = ThambiUsage.Totals([], Now);
        Assert.Equal((0, 0, 0.0, 0.0, 0.0), (empty.Answers, empty.Failures, empty.CacheShare, empty.AverageRupees, empty.FailureShare));
        Assert.Empty(empty.ByKind);
    }

    [Fact]
    public void Errors_AreGroupedMostFirst()
    {
        var offline = new UsageEvent { At = Now, Kind = UsageKind.Typed, Error = ThambiUsage.Offline };
        Assert.Equal(["Offline", "Rate limited"], ThambiUsage.ErrorCounts([.. ThambiUsage.Pruned(Events, Now), offline, offline], DateTimeOffset.MinValue).Select(e => e.Label));
        Assert.Equal("Key refused", ThambiUsage.ErrorLabel(401));
        Assert.Equal("Out of credit", ThambiUsage.ErrorLabel(402));
        Assert.Equal("Request refused (422)", ThambiUsage.ErrorLabel(422));
        Assert.Equal("Service error", ThambiUsage.ErrorLabel(503));
    }

    [Fact]
    public void TheTotals_AndTheBars_CoverTheSameDays()
    {
        Assert.Equal(new DateTimeOffset(2027, 1, 9, 0, 0, 0, TimeSpan.Zero), ThambiUsage.StartOf(7, Now, TimeZoneInfo.Utc));
        var india = TimeZoneInfo.CreateCustomTimeZone("test-india", TimeSpan.FromMinutes(330), null, null);
        Assert.Equal(new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.FromMinutes(330)), ThambiUsage.StartOf(1, Now, india));
        var today = ThambiUsage.Today(Events, Now, TimeZoneInfo.Utc);
        Assert.Equal((2, 1), (today.Answers, today.Failures));
    }

    [Fact]
    public void Advice_IsGivenWhereSomethingCanBeDone()
    {
        Assert.Contains("Settings", ThambiUsage.Advice(ThambiUsage.KeyRefused));
        Assert.Equal(ThambiUsage.Advice(ThambiUsage.Offline), ThambiUsage.Advice(ThambiUsage.CannotReach));
        Assert.Null(ThambiUsage.Advice(ThambiUsage.ServiceError));
        Assert.Null(ThambiUsage.Advice(null));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(980, "980")]
    [InlineData(1_000, "1k")]
    [InlineData(1_250, "1.2k")]
    [InlineData(1_500, "1.5k")]
    [InlineData(34_000, "34k")]
    [InlineData(999_999, "999k")]
    [InlineData(1_250_000, "1.2M")]
    [InlineData(2_000_000, "2M")]
    public void Counts_AreShort(long value, string expected) => Assert.Equal(expected, ThambiUsage.CompactCount(value));
}
