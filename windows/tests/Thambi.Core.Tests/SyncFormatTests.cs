using System.Text.Json;
using Thambi.Core.Planner;
using Thambi.Core.Practice;
using Thambi.Core.Sync;

namespace Thambi.Core.Tests;

/// <summary>
/// The files in Tests/fixtures/sync at the top of the repository. The Mac, the phone and the server are
/// tested with the same ones.
/// </summary>
internal static class SyncFixture
{
    public static JsonElement Read(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "Tests", "fixtures", "sync", name + ".json");
            if (!File.Exists(path)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.Clone();
        }
        throw new FileNotFoundException($"Tests/fixtures/sync/{name}.json");
    }

    public static List<JsonElement> Rows(this JsonElement value, string name) => value.TryGetProperty(name, out var list) ? list.EnumerateArray().ToList() : [];

    /// <summary>Null when the field is missing or null.</summary>
    public static string? Text(this JsonElement value, string name) => value.TryGetProperty(name, out var text) ? text.GetString() : null;

    public static int? Int(this JsonElement value, string name) => value.TryGetProperty(name, out var number) && number.ValueKind == JsonValueKind.Number ? number.GetInt32() : null;

    public static bool Flag(this JsonElement value, string name) => value.TryGetProperty(name, out var flag) && flag.GetBoolean();

    public static long Time(this JsonElement value, string name) => SyncTime.Milliseconds(value.Text(name) ?? "") ?? throw new FormatException($"{name} is not a time");
}

/// <summary>What goes between the computer and the phone, as in Tests/sync/main.swift.</summary>
public class SyncFormatTests
{
    private const string CardId = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
    private static readonly Guid PlanId = Guid.Parse("7B1E2C34-5D6F-4A80-9B1C-2D3E4F506172");

    private static string Repeated(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private static void Same(string? expected, string? found, string what) => Assert.True(expected == found, $"{what}\nexpected {expected}\nfound    {found}");

    private static JsonElement Item(string name) => SyncFixture.Read("items").Rows("items").Single(row => row.Text("name") == name);

    private static string Body(string name) => Item(name).Text("body")!;

    /// <summary>Reads a body of any kind and writes it again. Null when it does not fit.</summary>
    private static string? Rewritten(string kind, string id, string body) => SyncKinds.FromName(kind) switch
    {
        SyncKind.Card => SyncCard.Decode(id, body)?.Encode(),
        SyncKind.Plan => SyncPlan.Decode(id, body)?.Encode(),
        SyncKind.Tick => SyncTick.Decode(id, body)?.Encode(),
        SyncKind.Day => SyncDay.Decode(id, body)?.Encode(),
        SyncKind.ScanPage => SyncScanPage.Decode(id, body)?.Encode(),
        SyncKind.Exam => SyncExam.Decode(id, body)?.Encode(),
        _ => null,
    };

    [Fact]
    public void Times_AreWrittenWithThreeDecimalsAndReadFromAnyDevice()
    {
        var stamps = SyncFixture.Read("stamps");
        foreach (var row in stamps.Rows("write"))
        {
            var time = row.GetProperty("unix_ms").GetInt64();
            Same(row.Text("text"), SyncTime.Text(time), "written");
            Assert.Equal(time, SyncTime.Milliseconds(row.Text("text")!));
        }
        foreach (var row in stamps.Rows("read"))
        {
            var time = row.GetProperty("unix_ms");
            long? expected = time.ValueKind == JsonValueKind.Null ? null : time.GetInt64();
            Assert.Equal(expected, SyncTime.Milliseconds(row.Text("text")!));
        }
        Assert.Equal(-1, SyncTime.Milliseconds("1969-12-31T23:59:59.999Z"));
        Assert.Equal("1969-12-31T23:59:59.999Z", SyncTime.Text(-1));
        Assert.Equal("9999-12-31T23:59:59.999Z", SyncTime.Text(long.MaxValue));
        Assert.Equal(SyncTime.Milliseconds("2028-02-29T00:00:00.500Z"), SyncTime.Milliseconds("2028-02-29T00:00:00.5Z"));
        Assert.Equal(1_798_106_671_123, SyncTime.Milliseconds(SyncTime.Date(1_798_106_671_123)));
    }

    [Theory]
    [InlineData("2026-02-30T10:00:00Z")]
    [InlineData("2026-12-24T24:00:00Z")]
    [InlineData("2026-12-24T10:60:00Z")]
    [InlineData("2026-12-24T10:00:00")]
    [InlineData("2026-12-24T10:00:00.Z")]
    [InlineData("2026-12-24 10:00:00Z")]
    [InlineData("2026-12-24T10:00:00+0530")]
    [InlineData("2026-12-24T10:00:00Zz")]
    [InlineData("2026-12-24T10:00:00Z\n")]
    [InlineData("0000-01-01T00:00:00Z")]
    [InlineData("２０２６-12-24T10:00:00Z")]
    public void WhatIsNotATime_IsNotReadAsOne(string text) => Assert.Null(SyncTime.Milliseconds(text));

    [Fact]
    public void Days_ExistAndFollowEachOther()
    {
        Assert.True(SyncDate.IsReal("2028-02-29"));
        foreach (var day in new[] { "2027-02-29", "1999-12-31", "2101-01-01", "2026-1-1", "", "2026-12-24 " }) Assert.False(SyncDate.IsReal(day), day);
        Assert.Equal(1, SyncDate.Number("2027-01-01") - SyncDate.Number("2026-12-31"));
        Assert.Equal(2, SyncDate.Number("2028-03-01") - SyncDate.Number("2028-02-28"));
    }

    [Fact]
    public void Ids_AreTheSameOnEveryDevice()
    {
        foreach (var row in SyncFixture.Read("ticks").Rows("ticks"))
        {
            var task = new PlanTask(PlanTask.KindFromRaw(row.Text("kind")!)!.Value, row.Text("unit")).IdOn(row.Text("day")!);
            var tick = new SyncTick(row.Text("plan")!, task, true);
            Same(row.Text("task"), task, "task");
            Same(row.Text("id"), tick.Id, task);
            Assert.Equal(tick, SyncTick.Decode(tick.Id, tick.Encode()));
        }
        Assert.True(SyncId.IsValid("plan-_9"));
        foreach (var id in new[] { "", "a b", "é", Repeated("a", 65) }) Assert.False(SyncId.IsValid(id), id);
        Assert.True(SyncId.IsUuid(CardId));
        Assert.False(SyncId.IsUuid(CardId.ToUpperInvariant()));
        Assert.False(SyncId.IsUuid(" " + CardId));
        Assert.True(SyncId.IsUuid(SyncId.New()));
        Assert.True(SyncId.IsDevice(SyncId.NewDevice()));
        Assert.False(SyncId.IsDevice("K3V9X2AB"));
        Assert.Equal("ab-03", SyncId.Page("ab", 3));
        Assert.Equal("ab-12", SyncId.Page("ab", 12));
        Assert.Equal("d-20261224-k3v9x2ab", SyncId.Day("2026-12-24", "k3v9x2ab"));
        Assert.Equal((SyncKind.ScanPage, "ab-01"), SyncItem.Parts("scan_page/ab-01"));
        foreach (var key in new[] { "card", "sheet/a", "card/a/b", "card/" }) Assert.Null(SyncItem.Parts(key));
    }

    [Fact]
    public void Text_IsWrittenTheWayJavaScriptWritesIt()
    {
        Assert.Equal("\"a\\\"b\\\\c\\n\\t\\r\\b\\f\\u0001/é😀\"", SyncText.Quoted("a\"b\\c\n\t\r\b\f\u0001/é😀"));
        Assert.Equal("\"\\ud83d\"", SyncText.Quoted("\ud83d"));
        foreach (var (value, text) in new[]
                 {
                     (3.7145, "3.7145"), (0.0, "0"), (14.808100506, "14.808101"), (40_000.0, "40000"), (0.0000004, "0"), (-0.0000004, "0"), (-1.5, "-1.5"), (0.1 + 0.2, "0.3"),
                     (double.NaN, "0"), (double.PositiveInfinity, "0"),
                 }) Same(text, SyncText.Number(value), "number");
        Assert.Equal("ab", SyncText.Cut("ab😀c", 3));
        Assert.Equal("ab😀", SyncText.Cut("ab😀c", 4));
        Assert.Equal("ab", SyncText.Cut("ab", 2));
    }

    [Fact]
    public void Bodies_AreReadStrictlyAndAlwaysWrittenTheSame()
    {
        foreach (var row in SyncFixture.Read("items").Rows("items"))
        {
            string name = row.Text("name")!, kind = row.Text("kind")!, id = row.Text("id")!, body = row.Text("body")!;
            var again = Rewritten(kind, id, body);
            Assert.True(row.Flag("ok") == (again is not null), $"accepted or not: {name}");
            if (again is not null) Same(again, Rewritten(kind, id, again), name);
            if (!row.TryGetProperty("topics", out _)) continue;
            var topics = row.Rows("topics").Select(topic => new SyncTopic(topic.Text("text")!, topic.Flag("done"))).ToList();
            Assert.Equal(topics, SyncExam.Decode(id, body)!.Topics);
            Assert.Equal(topics, SyncExam.Decode(id, again!)!.Topics);
        }
        foreach (var name in new[]
                 {
                     "a reviewed card", "a new card in Tamil, no source, no last review", "a plan", "a plan with no questions", "a tick", "a tick taken back", "a study day", "a scanned page",
                     "a scanned page with no subject",
                 }) Same(Body(name), Rewritten(Item(name).Text("kind")!, Item(name).Text("id")!, Body(name)), name);
    }

    [Fact]
    public void OtherVersionsAndRubbish_AreLeftAlone()
    {
        var card = Body("a reviewed card");
        Assert.Null(SyncCard.Decode(CardId.ToUpperInvariant(), card));
        Assert.Null(SyncCard.Decode(CardId, card.Replace("\"v\":1", "\"v\":2", StringComparison.Ordinal)));
        // Half an emoji in the text.
        Assert.Null(SyncCard.Decode(CardId, card.Replace("\"front\":\"", "\"front\":\"\\ud83d", StringComparison.Ordinal)));
        foreach (var body in new[] { "", "null", "5", "{", "{\"v\":true}", "\ud83d", Repeated("[", 5000) }) Assert.Null(SyncCard.Decode(CardId, body));
        // .NET would read over the line break.
        var page = Item("a scanned page");
        Assert.Null(SyncScanPage.Decode(page.Text("id")!, page.Text("body")!.Replace("\"data\":\"/9j/", "\"data\":\"/9j/\\n", StringComparison.Ordinal)));
    }

    [Fact]
    public void Exams_KeepWhatThePhonePutIn()
    {
        var exam = SyncExam.Decode("e", Body("an exam with its syllabus"))!;
        Assert.Equal(["end", "reminders", "start", "venue"], exam.Others.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("[\"d7\",\"d1\"]", exam.Others["reminders"]);
        Assert.True(exam.HasMore);
        Assert.False(new SyncExam("e", "DBMS", "2027-01-10").HasMore);
        Assert.Null(SyncExam.Decode("e", "{\"subject\":\"DBMS\",\"date\":\"2027-01-10\",\"x\":" + Repeated("[", 600) + Repeated("]", 600) + "}"));
        var topics = Enumerable.Range(1, 70).Select(number => new SyncTopic(number == 1 ? " " : $" {number} " + Repeated("x", 130), number == 2)).ToList();
        var kept = SyncExam.Decode("e", new SyncExam("e", "DBMS", "2027-01-10") { Topics = topics }.Encode())!.Topics;
        Assert.Equal(60, kept.Count);
        Assert.True(kept[0].Done);
        Assert.All(kept, topic => Assert.Equal(120, topic.Text.Length));
    }

    [Fact]
    public void Cards_LoseNothingOnTheWay()
    {
        var created = SyncTime.Date(1_798_106_671_123);
        var own = new StudyCard
        {
            Front = "What is 3NF?", Back = "2NF and more.", Subject = Repeated("s", 100), MaterialId = Guid.NewGuid(), SourceLabel = "Unit 2", Page = 4, CreatedAt = created, Due = created,
        };
        var sent = SyncCard.From(own);
        Assert.Equal(80, sent.Subject.Length);
        var back = SyncCard.Decode(sent.Id, sent.Encode())!;
        Assert.Equal(sent, back);
        Assert.Equal(own, back.ToStudyCard(own));

        var reviewed = back with { State = CardState.Review, Stability = 3.7145, Reviews = 1, LastReview = back.Created + 1000 };
        Assert.Equal(sent.Hash[..20], reviewed.Hash[..20]);
        Assert.NotEqual(sent.Hash, reviewed.Hash);
        var here = reviewed.ToStudyCard(own)!;
        Assert.Equal(own.MaterialId, here.MaterialId);
        Assert.Equal(1, here.ReviewCount);
        Assert.Equal(created.AddSeconds(1), here.LastReview);

        var moved = (reviewed with { Source = "Another book" }).ToStudyCard(own)!;
        Assert.Null(moved.MaterialId);
        Assert.Null(moved.Page);
        Assert.Equal("Another book", moved.SourceLabel);
        Assert.Equal(created, reviewed.ToStudyCard(null)!.CreatedAt);

        Assert.True(sent.Fits);
        Assert.False(SyncCard.From(own with { Front = "  " }).Fits);
        Assert.False(SyncCard.From(own with { Front = Repeated("க", 2001) }).Fits);
    }

    [Fact]
    public void Schedule_IsTheSameOnEveryDevice()
    {
        StudyRating[] ratings = [StudyRating.Again, StudyRating.Hard, StudyRating.Good, StudyRating.Easy];
        foreach (var sequence in SyncFixture.Read("card-schedule").Rows("sequences"))
        {
            var card = new StudyCard { Front = "f", Back = "b", Subject = "s" };
            foreach (var review in sequence.Rows("reviews"))
            {
                var at = SyncTime.Date(review.Time("at"));
                Assert.Equal(review.Rows("days_before").Select(days => days.GetInt32()), ratings.Select(rating => Fsrs.ScheduledDays(card, rating, at)));
                Assert.Equal(review.Rows("labels_before").Select(label => label.GetString()), ratings.Select(rating => Fsrs.Label(card, rating, at)));
                card = Fsrs.Review(card, (StudyRating)review.Int("rating")!.Value, at);
                Assert.InRange(card.Stability - review.GetProperty("stability").GetDouble(), -1e-6, 1e-6);
                Assert.InRange(card.Difficulty - review.GetProperty("difficulty").GetDouble(), -1e-6, 1e-6);
                Assert.Equal(review.Time("due"), SyncTime.Milliseconds(card.Due));
                Same(review.Text("state"), card.State.ToString().ToLowerInvariant(), "state");
                Assert.Equal(review.Int("reviews"), card.ReviewCount);
                Assert.Equal(review.Int("lapses"), card.LapseCount);
            }
        }
    }

    private static SyncLocalPlan? LocalPlan(string[] units, PlanTask task, string[] done, IEnumerable<RepeatedQuestion> questions, int days) => SyncLocalPlan.From(PlanId, "DBMS", "2027-01-10", units,
        Enumerable.Range(0, days).Select(day => new SyncPlanDay($"2026-{day / 28 % 12 + 1:00}-{day % 28 + 1:00}", [task])).ToList(), questions, done, SyncTime.Date(1000));

    [Fact]
    public void Plans_AreCutToWhatFits()
    {
        var task = new PlanTask(PlanTaskKind.Learn, Repeated("u", 90));
        var shortened = LocalPlan([Repeated("u", 90), " "], task, [task.IdOn("2026-01-01")], [], 1)!;
        Assert.Equal([Repeated("u", 80)], shortened.Plan.Units);
        var ticked = Assert.Single(shortened.Done);
        Assert.Equal("2026-01-01|learn|" + Repeated("u", 80), ticked);
        Assert.Equal(task.IdOn("2026-01-01"), shortened.TaskIds[ticked]);

        var tamil = new RepeatedQuestion { Text = Repeated("க", 900), AskedCount = 3, Years = ["2022"] };
        var large = LocalPlan(["U"], new PlanTask(PlanTaskKind.Papers), [], Enumerable.Repeat(tamil, 80), 336)!.Plan;
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(large.Encode()), 1, SyncLimits.PlanBytes);
        Assert.InRange(large.Questions.Count, 1, 59);
        Assert.Equal(336, large.Days.Count);
        Same(large.Encode(), SyncPlan.Decode(large.Id, large.Encode())?.Encode(), "a large plan reads back");

        Assert.Null(SyncPlan.From(PlanId, " ", "2027-01-10", [], [], []));
        Assert.Null(SyncPlan.From(PlanId, "DBMS", "someday", [], [], []));
        Assert.Equal("2026-12-24|learn|A|B", SyncTick.TaskAsSent("2026-12-24|learn|A|B"));
        Assert.Equal("2026-12-24|papers|", SyncTick.TaskAsSent("2026-12-24|papers|"));
        foreach (var text in new[] { "2026-12-24|sleep|A", "2026-12-24|learn", "24|learn|A" }) Assert.Null(SyncTick.TaskAsSent(text));
    }

    [Fact]
    public void StudyDays_OfAllDevicesAreAddedUp()
    {
        foreach (var row in SyncFixture.Read("days").Rows("cases"))
        {
            var days = row.Rows("rows").Select(day => new SyncDay(day.Text("day")!, day.Text("device")!, day.Int("reviews")!.Value, day.Int("minutes")!.Value)).ToList();
            var expected = new SyncDayTotals(row.Int("reviewsToday")!.Value, row.Int("minutesToday")!.Value, row.Int("streak")!.Value, row.Int("longest")!.Value);
            Assert.Equal(expected, SyncDay.Totals(days, row.Text("today")!));
        }
        var reviews = new Dictionary<string, int> { ["2026-12-24"] = 3, ["2026-12-23"] = 0, ["rubbish"] = 4 };
        var minutes = new Dictionary<string, int> { ["2026-12-24"] = 2000, ["2026-12-22"] = 5 };
        Assert.Equal([new SyncDay("2026-12-22", "k3v9x2ab", 0, 5), new SyncDay("2026-12-24", "k3v9x2ab", 3, 1440)], SyncDay.Own("k3v9x2ab", reviews, minutes));
    }

    [Fact]
    public void Notes_GetTheirTitleAsAHeadingAndLoseItAgain()
    {
        foreach (var row in SyncFixture.Read("notes").Rows("cases"))
        {
            string title = row.Text("title")!, file = row.Text("file")!, document = row.Text("document")!;
            Same(document, SyncNotes.Document(title, file), "note out");
            Same(file, SyncNotes.File(title, document), "note back");
        }
        Assert.Equal("# A\n\n# B\n", SyncNotes.File("A", "# A\n\n# B\n"));
        foreach (var text in new[] { "\n #tag\nx", "####### x", "# \nx", "", "#" }) Assert.Null(SyncNotes.Heading(text));
        Assert.Equal("Cells", SyncNotes.Heading("  ### Cells  \nx"));
        Assert.Equal("Cells", SyncNotes.Heading("\u00A0# Cells"));
        Assert.Equal("\u0301x", SyncNotes.Heading("# \u0301x"));
        Assert.Equal("\n# Cells (copy)\ntext", SyncNotes.Copied("\n# Cells \ntext"));
        Assert.Equal("", SyncNotes.Copied(""));
        Assert.Equal(SyncNotes.Hash("# A\n\ntext")[20..], SyncNotes.Hash("# B\ntext\n")[20..]);
        Assert.NotEqual(SyncNotes.Hash("# A\n\ntext"), SyncNotes.Hash("# B\n\ntext"));
        Assert.Equal(SyncNotes.NoText, SyncNotes.Hash("# A\n\n")[20..]);
        Assert.Equal("Cells 3", SyncNotes.FreeTitle("Cells", new HashSet<string> { "cells", "cells 2" }));
        Assert.Equal("Cells", SyncNotes.FreeTitle("Cells", new HashSet<string>()));
    }

    [Theory]
    [InlineData("# Cells: part 1/2\n", "Cells- part 1-2")]
    [InlineData("- first point\nmore", "first point")]
    [InlineData("", "Note")]
    [InlineData("# ..hidden.", "hidden")]
    [InlineData("# con", "Note con")]
    [InlineData("# COM1.txt", "Note COM1.txt")]
    [InlineData("# **Bold** `code`", "Bold code")]
    [InlineData("# a\u202Eb", "ab")]
    [InlineData("# xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxyyyyyyyyyy", "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void NoteTitles_AreFileNamesEveryComputerAccepts(string document, string title) => Assert.Equal(title, SyncNotes.Title(document));

    [Fact]
    public void TheLaterChangeWins()
    {
        static SyncItem Copy(JsonElement value) => new(SyncKind.Document, "a", value.Time("updated_at"), value.Text("body"));
        foreach (var row in SyncFixture.Read("merge").Rows("cases"))
            Assert.True(Copy(row.GetProperty("incoming")).WinsOver(Copy(row.GetProperty("server"))) == (row.Text("status") == "ok"), row.Text("name"));
    }

    [Fact]
    public void PushesAndAnswers_AreWrittenAndRead()
    {
        Assert.Equal(
            """{"epoch":2,"items":[{"kind":"document","id":"n","updated_at":"1970-01-01T00:00:00.000Z","body":"# \"A\"\n"},{"kind":"card","id":"c","updated_at":"1970-01-01T00:00:00.001Z","deleted":true}]}""",
            SyncItem.Push([new SyncItem(SyncKind.Document, "n", 0, "# \"A\"\n"), new SyncItem(SyncKind.Card, "c", 1)], 2));

        // A fetch, without what this version does not know.
        var pull = SyncPullReply.Decode("""{"rev":7,"more":true,"epoch":2,"used_bytes":10,"limit_bytes":20,"items":[{"kind":"document","id":"n","rev":6,"updated_at":"1970-01-01T00:00:00Z","deleted":false,"body":"x"},{"kind":"hologram","id":"h","rev":7,"updated_at":"1970-01-01T00:00:00Z","body":"x"},{"kind":"card","id":"c","rev":7,"updated_at":"1970-01-01T00:00:00Z","deleted":true,"body":null},{"kind":"card","id":"d"},5]}""")!;
        Assert.Equal((7, true, 2, (int?)10, (int?)20), (pull.Rev, pull.More, pull.Epoch, pull.UsedBytes, pull.LimitBytes));
        Assert.Equal([new SyncItem(SyncKind.Document, "n", 0, "x", 6), new SyncItem(SyncKind.Card, "c", 0, null, 7)], pull.Items);
        Assert.Equal(0, SyncPullReply.Decode("""{"rev":3,"more":false,"items":[]}""")!.Epoch);
        Assert.Null(SyncPullReply.Decode("<html>"));
        Assert.Null(SyncPullReply.Decode("""{"rev":-1,"items":[]}"""));

        var answer = SyncPushReply.Decode("""{"rev":9,"epoch":2,"results":[{"kind":"card","id":"c","status":"ok","rev":9},{"kind":"document","id":"n","status":"stale","current":{"kind":"document","id":"n","rev":8,"updated_at":"1970-01-01T00:00:00Z","deleted":false,"body":"y"}},{"kind":"card","id":"e","status":"exploded"}]}""")!;
        Assert.Equal(2, answer.Results.Count);
        Assert.Equal(9, answer.Results[0].Rev);
        Assert.Equal("y", answer.Results[1].Current?.Body);
    }
}
