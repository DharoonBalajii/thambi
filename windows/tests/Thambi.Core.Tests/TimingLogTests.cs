using System.Text.Json;
using Thambi.Core.Usage;

namespace Thambi.Core.Tests;

/// <summary>How long the student waits: the same table as the Mac (Tests/measure/timing.swift).</summary>
public class TimingLogTests
{
    private static readonly JsonElement Table = Fixture.Json("timings.json");

    private static string Words(JsonElement row, string key) => row.GetProperty(key).GetString()!;

    /// <summary>The step's name in the file, as a step.</summary>
    private static TimedStep Step(string name) => Enum.Parse<TimedStep>(name, ignoreCase: true);

    private static TimedQuestion? QuestionFrom(JsonElement json) => json.ValueKind == JsonValueKind.Null ? null
        : Enum.GetValues<TimedStep>().Aggregate(new TimedQuestion(json.GetProperty("at").GetInt64(), Enum.Parse<TimedKind>(Words(json, "kind"), ignoreCase: true)),
            (question, step) => json.TryGetProperty(char.ToLowerInvariant(step.ToString()[0]) + step.ToString()[1..], out var value) ? question.With(step, value.GetInt32()) : question);

    [Fact]
    public void Steps_AreCountedFromTheEndOfTheQuestion()
    {
        var rows = Table.GetProperty("questions").EnumerateArray().ToList();
        Assert.True(rows.Count >= 12);
        foreach (var row in rows)
        {
            var name = Words(row, "name");
            var stopwatch = new QuestionStopwatch();
            var finished = new List<TimedQuestion>();
            foreach (var step in row.GetProperty("events").EnumerateArray().Select(e => e.EnumerateArray().ToArray()))
            {
                switch (step[0].GetString())
                {
                    case "began": stopwatch.Began(Enum.Parse<TimedKind>(step[1].GetString()!, ignoreCase: true), step[2].GetInt64(), step[3].GetDouble()); break;
                    case "forget": stopwatch.Forget(); break;
                    case var reached: if (stopwatch.Reached(Step(reached!), step[1].GetDouble()) is { } done) finished.Add(done); break;
                }
            }
            Assert.True(finished.Count <= 1, name);
            Assert.Equal((name, QuestionFrom(row.GetProperty("finished"))), (name, finished.SingleOrDefault()));
            Assert.Null(stopwatch.Reached(TimedStep.FirstSound, 200)); // it is over
        }
    }

    [Fact]
    public void MediansAndSeconds()
    {
        foreach (var row in Table.GetProperty("medians").EnumerateArray())
        {
            var median = row.GetProperty("median");
            Assert.Equal(median.ValueKind == JsonValueKind.Null ? (int?)null : median.GetInt32(), TimingLog.Median(row.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())));
        }
        foreach (var row in Table.GetProperty("seconds").EnumerateArray()) Assert.Equal(row[1].GetString(), TimingLog.Seconds(row[0].GetInt32()));
    }

    [Fact]
    public void File_IsReadShownAndSavedAsOnTheMac()
    {
        foreach (var row in Table.GetProperty("files").EnumerateArray())
        {
            var name = Words(row, "name");
            var records = TimingLog.Read(Words(row, "text"));
            Assert.NotNull(records);
            Assert.Equal((name, row.GetProperty("questions").GetInt32(), row.GetProperty("starts").GetInt32()), (name, records.Questions.Count, records.Starts.Count));
            var summary = TimingLog.Summary(records);
            Assert.Equal(Words(row, "title"), summary.Title);
            Assert.Equal(Words(row, "detail").Replace("this Mac", "this PC"), summary.Detail);
            Assert.Equal(row.GetProperty("steps").EnumerateArray().Select(v => v.GetString()), summary.Steps.Select(line => line.Value));
            Assert.Equal(row.GetProperty("startValues").EnumerateArray().Select(v => v.GetString()), summary.Starts.Select(line => line.Value));
            foreach (var line in summary.Steps.Concat(summary.Starts)) DoorTables.AssertPlain(line.Title);
            DoorTables.AssertPlain(summary.Detail);

            var copy = TimingLog.Read(TimingLog.Write(records));
            Assert.NotNull(copy);
            Assert.Equal(records.Questions, copy.Questions);
            Assert.Equal(records.Starts, copy.Starts);
        }
        foreach (var text in Table.GetProperty("unreadable").EnumerateArray()) Assert.Null(TimingLog.Read(text.GetString()!));
        Assert.Null(TimingLog.Read("""{"questions":[{"at":1,"kind":"\ud800","firstSound":700}],"starts":[]}"""));
    }

    [Fact]
    public void OnlyTheLast200AreKept_AndOnlyNumbersAndTheKind()
    {
        var records = TimingRecords.Empty;
        for (var at = 1; at <= 250; at++)
            records = records.Adding(new TimedQuestion(at, TimedKind.Spoken, FirstSound: at)).Adding(new TimedStart(at, Icon: 5)).Adding(new TimedStart(at, Window: 9));
        Assert.Equal(200, records.Questions.Count);
        Assert.Equal((51L, 250L), (records.Questions[0].At, records.Questions[199].At));
        Assert.Equal(200, records.Starts.Count);
        Assert.Equal(new TimedStart(250, 5, 9), records.Starts[199]);

        using var file = JsonDocument.Parse(TimingLog.Write(records));
        Assert.Equal(["questions", "starts"], file.RootElement.EnumerateObject().Select(p => p.Name));
        var names = file.RootElement.EnumerateObject().SelectMany(list => list.Value.EnumerateArray()).SelectMany(entry => entry.EnumerateObject()).Select(p => p.Name);
        Assert.Equal(["at", "firstSound", "icon", "kind", "window"], names.Distinct().Order(StringComparer.Ordinal));
    }
}
