using Thambi.Core.Ai;
using Thambi.Core.Pointing;
using Thambi.Core.Sketch;
using Xunit;

namespace Thambi.Core.Tests;

public class SketchTests
{
    private static readonly RectD Monitor = new(1920, 0, 2560, 1440);

    private static List<PointD> Circle(double cx, double cy, double r, int steps = 60) =>
        Enumerable.Range(0, steps + 1).Select(i => new PointD(cx + r * Math.Cos(2 * Math.PI * i / steps), cy + r * Math.Sin(2 * Math.PI * i / steps))).ToList();

    [Fact]
    public void ClicksAreNotMarks()
    {
        Assert.False(ScreenSketchRules.IsMark([new(0, 0), new(2, 2), new(3, 3)]));
        Assert.True(ScreenSketchRules.IsMark([new(0, 0), new(10, 0), new(20, 0)]));
    }

    [Fact]
    public void LoopsAndLines()
    {
        Assert.True(ScreenSketchRules.IsLoop(Circle(100, 100, 50)));
        Assert.False(ScreenSketchRules.IsLoop([new(0, 0), new(100, 0), new(200, 0), new(300, 2)]));
    }

    [Fact]
    public void Simplified_KeepsTheShapeAndTheEnds()
    {
        var straight = Enumerable.Range(0, 500).Select(i => new PointD(i, 0)).ToList();
        var simple = ScreenSketchRules.Simplified(straight);
        Assert.Equal([new PointD(0, 0), new PointD(499, 0)], simple);
        var wobbly = Enumerable.Range(0, 2000).Select(i => new PointD(i, i % 2 == 0 ? 0 : 10)).ToList();
        Assert.True(ScreenSketchRules.Simplified(wobbly).Count <= ScreenSketchRules.MostPoints);
    }

    [Fact]
    public void PixelPoints_FollowTheMonitorAndClamp()
    {
        Assert.Equal(new PointD(576, 324), ScreenSketchRules.PixelPoint(new PointD(1920 + 1280, 720), Monitor, 1152, 648));
        Assert.Equal(new PointD(0, 648), ScreenSketchRules.PixelPoint(new PointD(0, 5000), Monitor, 1152, 648));
    }

    [Fact]
    public void PromptNote_NamesTheScreenAndPlace_AndSkipsOldMarks()
    {
        var now = DateTimeOffset.Parse("2026-12-07T10:00:00Z");
        var captures = new[]
        {
            new ScreenCapture([], "screen 1", true, new RectD(0, 0, 1920, 1080), 1, 1152, 648),
            new ScreenCapture([], "screen 2", false, Monitor, 1.5, 1152, 648),
        };
        var loop = new StudentSketch(Circle(1920 + 1280, 720, 200), Monitor, now.AddSeconds(-3));
        var old = new StudentSketch([new(10, 10), new(200, 10), new(400, 10)], new RectD(0, 0, 1920, 1080), now.AddMinutes(-5));
        var note = ScreenSketchRules.PromptNote([loop, old], captures, now)!;
        Assert.Contains("one mark", note);
        Assert.Contains("- screen 2: a loop around the area from (486,234) to (666,414) in screenshot pixels", note);
        Assert.Contains("shown as the orange line in the screenshot", note);
        Assert.DoesNotContain("screen 1:", note);
        Assert.Null(ScreenSketchRules.PromptNote([old], captures, now));
    }

    [Fact]
    public void TwoMarks_AreNumberedInTheOrderTheyWereDrawn()
    {
        var now = DateTimeOffset.Parse("2026-12-07T10:00:00Z");
        var first = new RectD(0, 0, 1920, 1080);
        var captures = new[] { new ScreenCapture([], "screen 1", true, first, 1, 1152, 648), new ScreenCapture([], "screen 2", false, Monitor, 1.5, 1152, 648) };
        var old = new StudentSketch([new(10, 10), new(200, 10), new(400, 10)], first, now.AddMinutes(-5));
        var loop = new StudentSketch(Circle(1920 + 1280, 720, 200), Monitor, now.AddSeconds(-9));
        var line = new StudentSketch([new(0, 540), new(100, 540), new(960, 540)], first, now.AddSeconds(-3));
        var numbered = ScreenSketchRules.Numbered([old, loop, line], now);
        Assert.Equal(new int?[] { 1, 2 }, numbered.Select(sketch => sketch.Number));
        Assert.Null(ScreenSketchRules.Numbered([old, loop], now).Single().Number);
        var note = ScreenSketchRules.PromptNote(numbered, captures, now)!;
        Assert.Contains("the user drew 2 marks", note);
        Assert.Contains("- mark 2, screen 1: a line over the area from (0,324) to (576,324)", note);
        Assert.Contains("- mark 1, screen 2: a loop around the area", note);
        Assert.Contains("the numbered orange lines are theirs", note);
        var badge = ScreenSketchRules.BadgeCircle(new RectD(0, 0, 50, 50), 1152, 648);
        Assert.Equal(new RectD(3, 3, 24, 24), badge);
    }
}

public class SketchPipelineTests
{
    private sealed class Board(params StudentSketch[] sketches) : IStudentSketches
    {
        public int ClearedSoon;
        public IReadOnlyList<StudentSketch> Snapshot() => sketches;
        public void ClearSoon() => ClearedSoon++;
        public int Dropped;
        public void Drop() => Dropped++;
    }

    private sealed class Stamper : ISketchStamper
    {
        public byte[]? Stamp(IReadOnlyList<StudentSketch> sketches, byte[] jpeg, RectD monitorBounds) => [0xAB, (byte)sketches.Count];
    }

    [Fact]
    public async Task Marks_GoIntoThePictureAndTheQuestion_ThenFade()
    {
        var f = new Fakes();
        var monitor = f.Capturer.Captures[0].MonitorBounds;
        var board = new Board(new StudentSketch([new(100, 100), new(500, 100), new(900, 104)], monitor));
        var pipeline = new Thambi.Core.Ask.AskPipeline(f.Capturer, new NoMapsForSketch(), f.Model, f.Speech, f.Overlay, f.Library, f.Memory, f.Dictionary, f.Settings, f.Notes,
            sketches: board, stamper: new Stamper());

        await pipeline.AskAsync("what is this");

        var request = f.Model.Requests.Single();
        Assert.Equal([0xAB, 1], request.Images[0].Data);
        Assert.StartsWith("what is this\n\n(while asking, the user drew one mark", request.UserPrompt);
        Assert.Contains("a line over the area", request.UserPrompt);
        Assert.Equal(1, board.ClearedSoon);
        Assert.Equal("what is this", pipeline.History[0].UserText);
        // The next press of the keys starts a new drawing, so only Stop takes the marks away at once.
        pipeline.Interrupt();
        Assert.Equal(0, board.Dropped);
        pipeline.Stop();
        Assert.Equal(1, board.Dropped);
    }

    private sealed class NoMapsForSketch : IBusynessMapBuilder
    {
        public ScreenBusynessMap? Build(ScreenCapture capture) => null;
    }
}
