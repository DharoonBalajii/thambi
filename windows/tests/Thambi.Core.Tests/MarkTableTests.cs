using System.Text.Json;
using Thambi.Core.Design;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Sketch;
using Thambi.Core.Tags;
using Xunit;

namespace Thambi.Core.Tests;

/// <summary>Files of the repository outside windows/, when the tests run from a full checkout.</summary>
internal static class MarkRepository
{
    /// <summary>The text of a file named from the top of the repository, with plain line endings, or null
    /// when it is not there (only the windows folder was copied, for example).</summary>
    public static string? Text(params string[] parts)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine([folder.FullName, .. parts]);
            if (File.Exists(path)) return File.ReadAllText(path).ReplaceLineEndings("\n");
        }
        return null;
    }
}

/// <summary>
/// The rules for marks against the shared table (Tests/fixtures/marks/table.json), which the Mac's
/// rules wrote and the Mac's tests check too (Tests/marks). A number that differs here means the two
/// apps would draw, keep or describe marks differently.
/// </summary>
public class MarkTableTests
{
    private const double Slack = 0.0002;
    private static readonly SizeD Screen = new(1440, 900);
    private static readonly RectD FirstMonitor = new(0, 0, 1440, 900);

    private static readonly JsonDocument? Table =
        MarkRepository.Text("Tests", "fixtures", "marks", "table.json") is { } text ? JsonDocument.Parse(text) : null;

    /// <summary>The rows of one part of the table; none when the table is not there.</summary>
    private static IReadOnlyList<JsonElement> Rows(string part)
    {
        if (Table is null) return [];
        var rows = Table.RootElement.GetProperty(part).EnumerateArray().ToList();
        Assert.NotEmpty(rows);
        return rows;
    }

    private static double[] Numbers(JsonElement list) => list.EnumerateArray().Select(value => value.GetDouble()).ToArray();
    private static double? NumberOrNull(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetDouble();
    private static string Words(JsonElement value) => value.GetString() ?? "";
    private static RectD Rect(JsonElement list) { var n = Numbers(list); return new RectD(n[0], n[1], n[2], n[3]); }
    private static MarkKind Kind(JsonElement value) => Enum.Parse<MarkKind>(Words(value), ignoreCase: true);
    private static T Choice<T>(JsonElement value) where T : struct, Enum => Enum.GetValues<T>().Single(choice => MarkChoices.Word(choice) == Words(value));

    private static MarkArrow? Arrow(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        var n = Numbers(value);
        return new MarkArrow(new PointD(n[0], n[1]), new PointD(n[2], n[3]), n[4]);
    }

    private static void Near(double expected, double actual, string what) =>
        Assert.True(Math.Abs(expected - actual) <= Slack, $"{what}: {actual}, the table says {expected}");

    private static void Near(JsonElement expected, double[] actual, string what)
    {
        var numbers = Numbers(expected);
        Assert.True(numbers.Length == actual.Length, $"{what}: {actual.Length} numbers, the table has {numbers.Length}");
        for (var i = 0; i < numbers.Length; i++) Near(numbers[i], actual[i], $"{what} [{i}]");
    }

    private static double[] List(RectD rect) => [rect.X, rect.Y, rect.Width, rect.Height];

    // Movement.

    [Fact]
    public void Timings_AndCurves()
    {
        foreach (var row in Rows("draw_duration")) Near(row[1].GetDouble(), MarkMotion.DrawDuration(row[0].GetDouble()), $"length {row[0]}");
        foreach (var row in Rows("curves"))
        {
            Near(row[1].GetDouble(), MarkMotion.Out(row[0].GetDouble()), $"out at {row[0]}");
            Near(row[2].GetDouble(), MarkMotion.InOut(row[0].GetDouble()), $"in and out at {row[0]}");
        }
        foreach (var row in Rows("pointer"))
        {
            Near(row[1].GetDouble(), MarkMotion.PointerBob(row[0].GetDouble(), reduceMotion: false), $"arrow at {row[0]}");
            Assert.Equal(row[2].GetBoolean(), MarkMotion.PointerIsSettled(row[0].GetDouble(), reduceMotion: false));
        }
    }

    [Fact]
    public void Timelines()
    {
        foreach (var row in Rows("timelines"))
        {
            var name = Words(row.GetProperty("name"));
            var line = new MarkTimeline(row.GetProperty("starts_at").GetDouble(), row.GetProperty("length").GetDouble(), row.GetProperty("blinks").GetBoolean(), row.GetProperty("reduce_motion").GetBoolean());
            foreach (var change in row.GetProperty("changes").EnumerateArray())
            {
                var at = change[1].GetDouble();
                line = Words(change[0]) switch
                {
                    "startingNow" => line.StartingNow(at),
                    "revisited" => line.Revisited(at),
                    "emphasised" => line.Emphasised(change[2].GetDouble(), at),
                    _ => line.Leaving(at),
                };
            }
            foreach (var expected in row.GetProperty("frames").EnumerateArray())
            {
                var time = expected[0].GetDouble();
                var frame = line.Frame(time);
                var place = $"{name}, at {time}";
                Near(expected[1].GetDouble(), frame.Drawn, place + ", drawn");
                Assert.True(expected[2].GetBoolean() == frame.ShowsPenTip, place + ", pen tip");
                Near(expected[3].GetDouble(), frame.LabelOpacity, place + ", label");
                Near(expected[4].GetDouble(), frame.LineScale, place + ", line");
                Near(expected[5].GetDouble(), frame.Brightness, place + ", brightness");
                Near(expected[6].GetDouble(), frame.Opacity, place + ", opacity");
                Near(expected[7].GetDouble(), frame.Scale, place + ", scale");
                Assert.True(expected[8].GetBoolean() == line.IsSettled(time), place + ", settled");
                Assert.True(expected[9].GetBoolean() == line.IsGone(time), place + ", gone");
            }
        }
    }

    // Shapes and colours.

    [Fact]
    public void Shapes()
    {
        foreach (var row in Rows("shapes"))
        {
            var screen = Numbers(row.GetProperty("screen"));
            var size = new SizeD(screen[0], screen[1]);
            var mark = new ScreenMark(0, Kind(row.GetProperty("kind")), Rect(row.GetProperty("rect")), "")
            {
                ScreenSize = size,
                Arrow = Arrow(row.GetProperty("arrow")),
                FitsExactly = row.GetProperty("fits").GetBoolean(),
            };
            var style = Choice<MarkStyle>(row.GetProperty("style"));
            var what = $"{mark.Kind} {style} {mark.LocalRect}";
            var shape = new MarkShape(mark, style);
            Assert.True(row.GetProperty("seed").GetDouble() == MarkShape.Seed(mark), what + ", seed");
            Near(row.GetProperty("points"), shape.Strokes.Select(stroke => (double)stroke.Count).ToArray(), what + ", points");
            Near(row.GetProperty("length").GetDouble(), shape.Length, what + ", length");
            Near(row.GetProperty("bounds"), List(shape.Bounds), what + ", bounds");
            Near(row.GetProperty("start"), [shape.Start.X, shape.Start.Y], what + ", start");
            foreach (var expected in row.GetProperty("tips").EnumerateArray())
            {
                var part = expected[0].GetDouble();
                var tip = shape.PenTip(part);
                Near(expected, [part, tip.X, tip.Y, shape.Drawn(part).Sum(stroke => stroke.Count)], $"{what}, pen at {part}");
            }
            foreach (var expected in row.GetProperty("fills").EnumerateArray())
            {
                var part = expected[0].GetDouble();
                var fill = shape.Fill(part);
                Near(expected, [part, fill.Count, Area(fill)], $"{what}, filled to {part}");
            }
            Assert.True(row.GetProperty("clearing").GetInt32() == shape.Clearing.Count, what + ", clearing");
            Near(row.GetProperty("label"), List(shape.LabelRect(new SizeD(90, 20), size)), what + ", label");
        }
    }

    private static double Area(IReadOnlyList<PointD> outline)
    {
        var sum = 0.0;
        for (var i = 0; i < outline.Count; i++)
        {
            PointD before = outline[(i + outline.Count - 1) % outline.Count], here = outline[i];
            sum += before.X * here.Y - here.X * before.Y;
        }
        return Math.Abs(sum) / 2;
    }

    [Fact]
    public void Inks()
    {
        var pulse = new MarkFrame { Drawn = 0.5, LineScale = 1.6, Brightness = 0.25 };
        foreach (var row in Rows("inks"))
        {
            var kind = Kind(row.GetProperty("kind"));
            var options = new MarkOptions { Color = Choice<MarkColor>(row.GetProperty("color")), Line = Choice<MarkLine>(row.GetProperty("line")) };
            var ink = MarkPalette.Ink(kind, options, row.GetProperty("on_light").GetBoolean(), row.GetProperty("contrast").GetBoolean());
            Same(row.GetProperty("ink"), ink, $"{kind} {options.Color} {options.Line}");
            Same(row.GetProperty("pulse"), ink.At(pulse), $"{kind} {options.Color} {options.Line}, pulse");
        }

        static void Same(JsonElement expected, MarkInk ink, string what)
        {
            var values = expected.EnumerateArray().ToArray();
            Assert.True(Words(values[0]) == ink.Color, $"{what}: {ink.Color}, the table says {values[0]}");
            double[] actual = [ink.LineWidth, ink.EdgeWidth, ink.EdgeOpacity, ink.FillOpacity, ink.DimOpacity, ink.PenTipWidth];
            for (var i = 0; i < actual.Length; i++) Near(values[i + 1].GetDouble(), actual[i], $"{what} [{i}]");
        }
    }

    // Tags and words.

    [Fact]
    public void Tags_AreReadTheSame()
    {
        foreach (var row in Rows("tags"))
        {
            var words = Words(row.GetProperty("text"));
            var (text, events) = TimedTags.Extract(words);
            Assert.Equal(Words(row.GetProperty("spoken")), TimedTags.Stripped(text));
            var expected = row.GetProperty("events").EnumerateArray().ToArray();
            Assert.True(expected.Length == events.Count, $"{words}: {events.Count} events, the table has {expected.Length}");
            for (var i = 0; i < expected.Length; i++)
            {
                if (Words(expected[i][0]) == "step") { Assert.IsType<TimedEvent.RevealStep>(events[i]); continue; }
                var tag = Assert.IsType<TimedEvent.Mark>(events[i]).Tag;
                Assert.Equal(Kind(expected[i][0]), tag.Kind);
                Near(expected[i][1], tag.Numbers.ToArray(), words);
                Assert.Equal(Words(expected[i][2]), tag.Label);
                Assert.Equal(NumberOrNull(expected[i][3]), (double?)tag.ScreenNumber);
            }
        }
    }

    [Fact]
    public void Words_ThatAskForMarks()
    {
        foreach (var row in Rows("gate"))
        {
            var words = Words(row[0]);
            Assert.True(row[1].GetBoolean() == TimedTags.UserAskedToMark(words), "marks: " + words);
            Assert.True(row[2].GetBoolean() == TimedTags.UserAskedToDrawOnScreen(words), "on the screen: " + words);
        }
    }

    // Pictures.

    /// <summary>A made-up grey page: paper with blocks of "text" on it, painted as on the Mac.</summary>
    private static ScreenBusynessMap Map(int picture)
    {
        const int width = 576, height = 360;
        var page = Rows("pictures")[picture];
        var pixels = new byte[width * height];
        Array.Fill(pixels, (byte)page.GetProperty("paper").GetInt32());
        var ink = (byte)page.GetProperty("ink").GetInt32();
        foreach (var block in page.GetProperty("text").EnumerateArray())
        {
            int left = block[0].GetInt32(), top = block[1].GetInt32(), across = block[2].GetInt32(), down = block[3].GetInt32(), words = block[4].GetInt32();
            for (var y = 0; y < down; y++)
            {
                if (y % 12 >= 7) continue;
                int line = y / 12, length = across - (line * 37 + words * 29) % 5 * across / 12;
                for (var x = 0; x < length; x++)
                    if ((x / 5 * 31 + line * 17 + words * 13) % 9 > 1 && (x * 7 + y * 3 + x / 5 * 5) % 11 < 4) pixels[(top + y) * width + left + x] = ink;
            }
        }
        return ScreenBusynessMap.FromGrayscale(pixels, width, height, Screen);
    }

    private static ScreenBrightness Brightness(int picture)
    {
        var brightness = Map(picture).Brightness;
        Assert.NotNull(brightness);
        return brightness;
    }

    /// <summary>A screen of 1440 by 900, sent as 1152 by 720 pixels. The second one is to the right of the first.</summary>
    private static ScreenCapture Capture(int index) => new([], "screen", index == 0, FirstMonitor with { X = index * 1440 }, 1, 1152, 720);

    [Fact]
    public void Brightness_AndBusyness()
    {
        foreach (var row in Rows("brightness"))
        {
            var picture = row.GetProperty("picture").GetInt32();
            var map = Map(picture);
            var grid = Brightness(picture);
            foreach (var mean in row.GetProperty("means").EnumerateArray())
            {
                var area = Rect(mean[0]);
                Assert.True((NumberOrNull(mean[1]) is null) == (grid.Mean(area) is null), $"picture {picture}, {area}: on the screen or not");
                if (grid.Mean(area) is { } light) Near(mean[1].GetDouble(), light, $"picture {picture}, light in {area}");
                Near(mean[2].GetDouble(), map.MeanBusyness(area), $"picture {picture}, busy in {area}");
            }
            var line = Numbers(row.GetProperty("line"));
            var points = Enumerable.Range(0, line.Length / 2).Select(i => new PointD(line[i * 2], line[i * 2 + 1])).ToArray();
            Near(row.GetProperty("along").GetDouble(), grid.MeanAlong([points]) ?? -1, $"picture {picture}, along a line");
            Near(row.GetProperty("print"), grid.Fingerprint(new RectD(100, 100, 300, 100)).Select(cell => (double)cell).ToArray(), $"picture {picture}, fingerprint");
        }
    }

    [Fact]
    public void Tags_LandInTheSamePlaces()
    {
        ScreenCapture[] captures = [Capture(0), Capture(1)];
        foreach (var row in Rows("places"))
        {
            var pictures = Numbers(row.GetProperty("pictures"));
            ScreenBusynessMap[] maps = [Map((int)pictures[0]), Map((int)pictures[1])];
            var words = Words(row.GetProperty("tag"));
            var tag = Assert.IsType<TimedEvent.Mark>(TimedTags.Extract(words).Events[0]).Tag;
            var mark = ScreenMapping.Resolve(tag, captures, maps);
            var expected = row.GetProperty("mark");
            Assert.True((expected.ValueKind == JsonValueKind.Null) == (mark is null), words + ": drawn or not");
            if (mark is null) continue;
            Assert.Equal(expected.GetProperty("screen").GetInt32(), mark.MonitorIndex);
            Assert.Equal(captures[mark.MonitorIndex].MonitorBounds, mark.Monitor);
            Assert.Equal(Kind(expected.GetProperty("kind")), mark.Kind);
            Assert.Equal(Words(expected.GetProperty("label")), mark.Label);
            Near(expected.GetProperty("rect"), List(mark.LocalRect), words);
            var arrow = Arrow(expected.GetProperty("arrow"));
            Assert.True((arrow is null) == (mark.Arrow is null), words + ": an arrow or not");
            if (mark.Arrow is { } way) Near(expected.GetProperty("arrow"), [way.From.X, way.From.Y, way.To.X, way.To.Y, way.Bend], words + ", arrow");
            Assert.True(expected.GetProperty("on_light").GetBoolean() == mark.IsOnLight, words + ": light or dark");
            Assert.True(expected.GetProperty("label_place").GetInt32() == mark.LabelPlace, $"{words}: label at place {mark.LabelPlace}");
            Near(expected.GetProperty("looked_at"), List(MarkPlacing.LookedAt(mark)), words + ", looked at");
            Assert.True(expected.GetProperty("print_sum").GetInt32() == mark.Fingerprint.Sum(cell => cell), words + ": fingerprint");
        }
    }

    [Fact]
    public void OtherPages_LookDifferent()
    {
        foreach (var row in Rows("different"))
        {
            var area = Rect(row.GetProperty("area"));
            int before = row.GetProperty("before").GetInt32(), after = row.GetProperty("after").GetInt32();
            Assert.True(row.GetProperty("different").GetBoolean() == MarkPersistence.LooksDifferent(Brightness(before).Fingerprint(area), Brightness(after).Fingerprint(area)),
                $"page {before} and page {after} in {area}");
        }
    }

    [Fact]
    public void Snapping()
    {
        foreach (var row in Rows("snapping"))
        {
            var name = Words(row.GetProperty("name"));
            var mark = new ScreenMark(0, Kind(row.GetProperty("kind")), Rect(row.GetProperty("rect")), "") { Monitor = FirstMonitor, ScreenSize = Screen };
            var moved = MarkSnapping.Snapped(mark, row.GetProperty("candidates").EnumerateArray().Select(Rect).ToArray());
            Near(row.GetProperty("moved"), List(moved.LocalRect), name);
            Assert.True(row.GetProperty("fits").GetBoolean() == moved.FitsExactly, name);
            Assert.Equal(mark.LocalRect, moved.SaidRect);
        }
    }

    // The student's pen.

    [Fact]
    public void Strokes()
    {
        foreach (var row in Rows("strokes"))
        {
            var name = Words(row.GetProperty("name"));
            var numbers = Numbers(row.GetProperty("points"));
            var points = Enumerable.Range(0, numbers.Length / 2).Select(i => new PointD(numbers[i * 2], numbers[i * 2 + 1])).ToArray();
            var form = SketchShapes.Form(points) switch { SketchForm.Circle => "circle", SketchForm.Box => "box", _ => "asDrawn" };
            Assert.True(Words(row.GetProperty("form")) == form, $"{name}: {form}");
            Same(row.GetProperty("finished"), ScreenSketchRules.Finished(points), name);
            Same(row.GetProperty("straight"), ScreenSketchRules.Finished(points, isStraight: true), name + ", with Shift");
        }

        // How many points, the first, the last, the box around them, and the length.
        static void Same(JsonElement expected, IReadOnlyList<PointD>? stroke, string what)
        {
            Assert.True((expected.ValueKind == JsonValueKind.Null) == (stroke is null), what + ": kept or not");
            if (stroke is null) return;
            Assert.True(expected[0].GetInt32() == stroke.Count, $"{what}: {stroke.Count} points");
            Near(expected[1], [stroke[0].X, stroke[0].Y], what + ", first");
            Near(expected[2], [stroke[^1].X, stroke[^1].Y], what + ", last");
            Near(expected[3], List(ScreenSketchRules.BoundingRect(stroke)), what + ", bounds");
            Near(expected[4].GetDouble(), ScreenSketchRules.Length(stroke), what + ", length");
        }
    }

    // How long marks stay.

    private static readonly MarkPage[] Pages =
    [
        new(7, new RectD(100, 80, 1000, 700), [FirstMonitor]),
        new(7, new RectD(101, 81, 1000, 700), [FirstMonitor]),
        new(7, new RectD(180, 80, 1000, 700), [FirstMonitor]),
        new(9, new RectD(100, 80, 1000, 700), [FirstMonitor]),
        new(7, new RectD(100, 80, 1000, 700), [FirstMonitor, new RectD(1440, 0, 1920, 1080)]),
    ];

    [Fact]
    public void Board_TellsTheSameStories()
    {
        foreach (var story in Rows("board"))
        {
            var board = new MarkBoard();
            var number = 0;
            foreach (var row in story.GetProperty("steps").EnumerateArray())
            {
                var step = row.GetProperty("step").EnumerateArray().ToArray();
                var where = $"{Words(story.GetProperty("name"))}, step {++number}, {Words(step[0])}";
                string? outcome = null, note = null;
                switch (Words(step[0]))
                {
                    case "asked":
                        board.QuestionAsked(NumberOrNull(step[1]) is { } page ? Pages[(int)page] : null, Choice<MarkKeep>(step[2]), step[3].GetDouble());
                        break;
                    case "show":
                        var tag = Assert.IsType<TimedEvent.Mark>(TimedTags.Extract(Words(step[1])).Events[0]).Tag;
                        var mark = ScreenMapping.Resolve(tag, [Capture(0)], [Map(0)]);
                        Assert.NotNull(mark);
                        outcome = board.Show(mark, MarkOptions.Usual, reduceMotion: false, step[2].GetDouble(), NumberOrNull(step[3])).ToString().ToLowerInvariant();
                        break;
                    case "ended": board.AnswerEnded(step[1].GetDouble()); break;
                    case "stopped": board.AnswerStopped(Choice<MarkKeep>(step[1]), step[2].GetDouble()); break;
                    case "stay over": board.StayIsOver(Choice<MarkKeep>(step[1]), step[2].GetDouble()); break;
                    case "clear": board.Clear(step[1].GetDouble()); break;
                    case "page is": board.PageIs(Pages[step[1].GetInt32()], Choice<MarkKeep>(step[2]), step[3].GetDouble()); break;
                    case "page turned": board.PageTurned(Choice<MarkKeep>(step[1]), step[2].GetDouble()); break;
                    case "picture": board.PictureTaken([Capture(0)], [Map(step[1].GetInt32())], Pages[0], Choice<MarkKeep>(step[2]), step[3].GetDouble()); break;
                    case "forget": board.RemoveGone(step[1].GetDouble()); break;
                    case "note": note = board.Note([Capture(0), Capture(1)], Choice<MarkKeep>(step[1])); break;
                    default: Assert.Fail(where + ": this step is not known here"); break;
                }
                Assert.True(row.GetProperty("outcome").GetString() == outcome, $"{where}: {outcome}");
                Assert.Equal(row.GetProperty("note").GetString(), note);
                var expected = row.GetProperty("marks").EnumerateArray().ToArray();
                Assert.True(expected.Length == board.Marks.Count, $"{where}: {board.Marks.Count} marks");
                for (var i = 0; i < expected.Length; i++)
                {
                    var shown = board.Marks[i];
                    var place = $"{where}, mark {i + 1}";
                    Assert.True(Kind(expected[i][0]) == shown.Mark.Kind, place + ", kind");
                    Assert.True(NumberOrNull(expected[i][1]) == shown.Number, place + ", number");
                    Near(expected[i][2].GetDouble(), shown.Timeline.Emphasis, place + ", how clearly");
                    Assert.True(expected[i][3].GetBoolean() == shown.IsLeaving, place + ", leaving");
                    Assert.True(expected[i][4].GetBoolean() == shown.IsFromLastPage, place + ", from the last page");
                    if (NumberOrNull(expected[i][5]) is { } start) Near(start, shown.Timeline.StartsAt, place + ", start");
                    else Assert.True(double.IsPositiveInfinity(shown.Timeline.StartsAt), place + ", never starts");
                }
                Assert.True(row.GetProperty("next").GetInt32() == board.NextNumber, $"{where}: next is {board.NextNumber}");
                Assert.True(row.GetProperty("answering").GetBoolean() == board.IsAnswering, where + ", answering");
                Assert.True(row.GetProperty("newest").GetString() == board.Newest?.Mark.Label, where + ", newest");
                Assert.Equal(row.GetProperty("chips").EnumerateArray().Select(chip => chip.GetString()), Enum.GetValues<MarkKeep>().Select(board.ChipTitle));
                Assert.True(row.GetProperty("settled").GetBoolean() == board.IsSettled(1000), where + ", settled");
            }
        }
    }
}
