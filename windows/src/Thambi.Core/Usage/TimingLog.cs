using System.Text.Json;
using System.Text.Json.Nodes;

namespace Thambi.Core.Usage;

public enum TimedKind
{
    /// <summary>Push-to-talk: the clock starts when the keys are let go.</summary>
    Spoken,
    /// <summary>Typed about the screen, also answered aloud: the clock starts when it is sent.</summary>
    Typed,
}

/// <summary>The steps on the way to the first spoken word, in the usual order.</summary>
public enum TimedStep
{
    /// <summary>The words are final.</summary>
    Transcript,
    /// <summary>The pictures of the screen that go with the question are ready. Left out when none are taken.</summary>
    Pictures,
    /// <summary>The question is handed over to be sent. Putting the request together counts to the next step.</summary>
    Sent,
    /// <summary>The first words of the answer are here.</summary>
    FirstText,
    /// <summary>The voice starts.</summary>
    FirstSound,
}

/// <summary>One question in milliseconds. <paramref name="At"/> is whole seconds since 1970.</summary>
public sealed record TimedQuestion(long At, TimedKind Kind, int? Transcript = null, int? Pictures = null, int? Sent = null, int? FirstText = null, int? FirstSound = null)
{
    public int? this[TimedStep step] => step switch
    {
        TimedStep.Transcript => Transcript,
        TimedStep.Pictures => Pictures,
        TimedStep.Sent => Sent,
        TimedStep.FirstText => FirstText,
        _ => FirstSound,
    };

    public TimedQuestion With(TimedStep step, int? milliseconds) => step switch
    {
        TimedStep.Transcript => this with { Transcript = milliseconds },
        TimedStep.Pictures => this with { Pictures = milliseconds },
        TimedStep.Sent => this with { Sent = milliseconds },
        TimedStep.FirstText => this with { FirstText = milliseconds },
        _ => this with { FirstSound = milliseconds },
    };
}

/// <summary>One start of Thambi: milliseconds until its icon was there, and its window.</summary>
public sealed record TimedStart(long At, int? Icon = null, int? Window = null);

/// <summary>What is kept, oldest first.</summary>
public sealed record TimingRecords(IReadOnlyList<TimedQuestion> Questions, IReadOnlyList<TimedStart> Starts)
{
    public static readonly TimingRecords Empty = new([], []);

    public TimingRecords Adding(TimedQuestion question) => this with { Questions = Questions.Append(question).TakeLast(TimingLog.Kept).ToArray() };

    /// <summary>The icon and the window of one start come one after the other, and are one record.</summary>
    public TimingRecords Adding(TimedStart start) => Starts.LastOrDefault() is { } last && last.At == start.At
        ? this with { Starts = Starts.SkipLast(1).Append(new TimedStart(last.At, start.Icon ?? last.Icon, start.Window ?? last.Window)).ToArray() }
        : this with { Starts = Starts.Append(start).TakeLast(TimingLog.Kept).ToArray() };
}

public sealed record TimingLine(string Title, string Value);

/// <summary>What the Usage page shows.</summary>
/// <param name="Title">"Typical wait: 2.4 s to the first word"</param>
/// <param name="Detail">What was counted, and from when.</param>
/// <param name="Steps">Each step on the way, in the usual order.</param>
public sealed record TimingSummary(string Title, string Detail, IReadOnlyList<TimingLine> Steps, IReadOnlyList<TimingLine> Starts);

/// <summary>Told by the ask flow when a question gets a step further. It only ever costs a look at the clock.</summary>
public interface IQuestionTimes
{
    /// <summary>The student is done asking: the keys were let go, or a typed question was sent.</summary>
    void Began(TimedKind kind);
    void Reached(TimedStep step);
    /// <summary>Stopped, or failed: there is no answer to wait for.</summary>
    void Forget();
}

/// <summary>
/// How long the student waits, as a rule (TimingLog.swift on the Mac): for each question answered
/// aloud, the milliseconds from letting go of the keys to each step on the way to the first spoken
/// word; for each start, the milliseconds to the icon and to the window. Numbers and the kind of
/// question only, never a word of it. TimingStore keeps them, on this PC only.
///
/// Every time counts from the same moment, so the steps may come in any order: the pictures can be
/// ready before the words are, and the voice can start while the rest of the answer is arriving.
///
/// Pure, so both apps are held to the same table of tests (Tests/fixtures/timings.json).
/// </summary>
public static class TimingLog
{
    /// <summary>How many questions, and how many starts, are kept.</summary>
    public const int Kept = 200;
    /// <summary>Longer than this nobody waited: the PC slept, or the clock was changed.</summary>
    public const int LongestMilliseconds = 120_000;

    public const string EmptyTitle = "Typical wait: not measured yet";
    public const string EmptyDetail = "Ask a question out loud. How long Thambi takes to answer is counted here, on this PC only.";

    /// <summary>Whole milliseconds between two moments in seconds, or null when that can't have been a wait.</summary>
    public static int? Milliseconds(double start, double end)
    {
        var milliseconds = Math.Round((end - start) * 1000, MidpointRounding.AwayFromZero);
        return milliseconds is >= 0 and <= LongestMilliseconds ? (int)milliseconds : null;
    }

    /// <summary>The middle value: one very slow answer does not change it, as it would an average.</summary>
    public static int? Median(IEnumerable<int> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return null;
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>Spoken questions when there are any, otherwise the typed ones: their clocks start at different moments.</summary>
    public static TimingSummary Summary(TimingRecords records)
    {
        var kind = records.Questions.Any(q => q.Kind == TimedKind.Spoken) ? TimedKind.Spoken : TimedKind.Typed;
        var questions = records.Questions.Where(q => q.Kind == kind).ToArray();
        var starts = Lines([("Icon by the clock after starting", records.Starts.Select(s => s.Icon)), ("Window after starting", records.Starts.Select(s => s.Window))]);
        if (Median(questions.Select(q => q.FirstSound).OfType<int>()) is not { } wait) return new TimingSummary(EmptyTitle, EmptyDetail, [], starts);
        var plural = questions.Length == 1 ? "" : "s";
        var detail = kind == TimedKind.Spoken
            ? $"From letting go of the keys. The middle of your last {questions.Length} spoken question{plural}."
            : $"From sending the question. The middle of your last {questions.Length} typed question{plural} about the screen.";
        return new TimingSummary($"Typical wait: {Seconds(wait)} to the first word", detail,
            Lines(Enum.GetValues<TimedStep>().Select(step => (Title(step), questions.Select(q => q[step])))), starts);
    }

    private static TimingLine[] Lines(IEnumerable<(string Title, IEnumerable<int?> Values)> rows) =>
        rows.Select(row => (row.Title, Middle: Median(row.Values.OfType<int>())))
            .Where(row => row.Middle is not null)
            .Select(row => new TimingLine(row.Title, Seconds(row.Middle ?? 0))).ToArray();

    public static string Title(TimedStep step) => step switch
    {
        TimedStep.Transcript => "Your words are understood",
        TimedStep.Pictures => "The screen pictures are ready",
        TimedStep.Sent => "The question is sent",
        TimedStep.FirstText => "The answer starts to arrive",
        _ => "Thambi starts to speak",
    };

    /// <summary>"2.4 s", worked out in whole numbers so both apps round the same way.</summary>
    public static string Seconds(int milliseconds)
    {
        var tenths = (milliseconds + 50) / 100;
        return $"{tenths / 10}.{tenths % 10} s";
    }

    // ---------------------------------------------------------------- the file
    //
    // {"questions":[{"at":1782630000,"kind":"spoken","transcript":812,"pictures":1010,"sent":1100,
    //   "firstText":1900,"firstSound":2400}],"starts":[{"at":1782629000,"icon":600,"window":1200}]}

    /// <summary>The names in the file, the same as on the Mac. They never change.</summary>
    private static string Name(TimedKind kind) => kind == TimedKind.Spoken ? "spoken" : "typed";

    private static string Name(TimedStep step) => step switch
    {
        TimedStep.Transcript => "transcript",
        TimedStep.Pictures => "pictures",
        TimedStep.Sent => "sent",
        TimedStep.FirstText => "firstText",
        _ => "firstSound",
    };

    public static string Write(TimingRecords records)
    {
        var questions = new JsonArray();
        foreach (var question in records.Questions)
        {
            var entry = new JsonObject { ["at"] = question.At, ["kind"] = Name(question.Kind) };
            foreach (var step in Enum.GetValues<TimedStep>())
                if (question[step] is { } milliseconds) entry[Name(step)] = milliseconds;
            questions.Add((JsonNode)entry);
        }
        var starts = new JsonArray();
        foreach (var start in records.Starts)
        {
            var entry = new JsonObject { ["at"] = start.At };
            if (start.Icon is { } icon) entry["icon"] = icon;
            if (start.Window is { } window) entry["window"] = window;
            starts.Add((JsonNode)entry);
        }
        return new JsonObject { ["questions"] = questions, ["starts"] = starts }.ToJsonString();
    }

    /// <summary>What can't be right is left out and the rest is kept. Null when it is no such file at all.</summary>
    public static TimingRecords? Read(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            return new TimingRecords(Entries(document.RootElement, "questions", QuestionFrom), Entries(document.RootElement, "starts", StartFrom));
        }
        // The second one: text in it that is not valid Unicode.
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
    }

    private static T[] Entries<T>(JsonElement root, string name, Func<JsonElement, T?> read) where T : class =>
        root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object).Select(read).OfType<T>().TakeLast(Kept).ToArray()
            : [];

    private static TimedQuestion? QuestionFrom(JsonElement entry)
    {
        if (At(entry) is not { } at || !entry.TryGetProperty("kind", out var name) || name.ValueKind != JsonValueKind.String) return null;
        TimedKind? kind = name.GetString() switch { "spoken" => TimedKind.Spoken, "typed" => TimedKind.Typed, _ => null };
        if (kind is null) return null;
        var question = Enum.GetValues<TimedStep>().Aggregate(new TimedQuestion(at, kind.Value), (read, step) => read.With(step, Time(entry, Name(step))));
        return question.FirstSound is null ? null : question;
    }

    private static TimedStart? StartFrom(JsonElement entry)
    {
        if (At(entry) is not { } at) return null;
        var start = new TimedStart(at, Time(entry, "icon"), Time(entry, "window"));
        return start.Icon is null && start.Window is null ? null : start;
    }

    private static long? At(JsonElement entry) =>
        entry.TryGetProperty("at", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var at) ? at : null;

    private static int? Time(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var time) && time is >= 0 and <= LongestMilliseconds ? time : null;
}

/// <summary>Times the question that is on its way. Only the newest one counts. Not safe to use from two threads at once.</summary>
public sealed class QuestionStopwatch
{
    private TimedQuestion? _question;
    private double _beganAt;

    /// <param name="at">Whole seconds since 1970.</param>
    /// <param name="clock">In seconds, on a clock that only ever goes forward.</param>
    public void Began(TimedKind kind, long at, double clock)
    {
        _question = new TimedQuestion(at, kind);
        _beganAt = clock;
    }

    /// <summary>A step is reached. Returns the finished question when the voice starts.</summary>
    public TimedQuestion? Reached(TimedStep step, double clock)
    {
        if (_question is not { } question) return null;
        if (TimingLog.Milliseconds(_beganAt, clock) is not { } milliseconds)
        {
            _question = null;
            return null;
        }
        switch (step)
        {
            // Taken again when the first pictures were too old: the ones that are sent count.
            case TimedStep.Pictures:
                _question = question with { Pictures = milliseconds };
                return null;
            // Asked a second time (with other pictures, or none): the student waits for that answer.
            case TimedStep.Sent:
                _question = question with { Sent = milliseconds, FirstText = null };
                return null;
            case TimedStep.FirstSound:
                // A sound without an answer is Thambi saying something else.
                if (question.FirstText is null) return null;
                _question = null;
                return question with { FirstSound = milliseconds };
            default:
                if (question[step] is null) _question = question.With(step, milliseconds);
                return null;
        }
    }

    public void Forget() => _question = null;
}
