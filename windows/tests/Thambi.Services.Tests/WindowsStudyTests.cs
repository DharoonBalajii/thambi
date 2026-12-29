using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Pointing;
using Thambi.Core.Practice;
using Thambi.Core.Tags;
using Thambi.Services.Rendering;

namespace Thambi.Services.Tests;

public class WindowsStudyTests
{
    [Fact]
    public void DragPreviewMatchesFullRenderAndLeavesCommittedPixelsAlone()
    {
        var board = new StudyBoard();
        Assert.True(board.CreateDiagram(BoardDiagram.Compare, "Left\nRight"));
        var draft = new BoardStroke(MarkKind.Curve, SKColors.Blue, [new(40, 70), new(235, 146)]);
        using var background = board.Render();
        var original = background.Bytes;
        using var preview = StudyBoard.Preview(background, draft);
        using var expected = board.Render(draft);
        Assert.True(expected.GetPixelSpan().SequenceEqual(preview.GetPixelSpan()));
        Assert.True(background.GetPixelSpan().SequenceEqual(original));
        Assert.False(background.GetPixelSpan().SequenceEqual(preview.GetPixelSpan()));
    }

    private static readonly ScreenCapture Monitor = new([], "Display", true, new RectD(-1280, 0, 1280, 720), 2, 640, 360);

    [Theory]
    [InlineData(MarkKind.Circle)]
    [InlineData(MarkKind.Box)]
    [InlineData(MarkKind.Underline)]
    [InlineData(MarkKind.Bracket)]
    [InlineData(MarkKind.Highlight)]
    [InlineData(MarkKind.Curve)]
    [InlineData(MarkKind.Compare)]
    [InlineData(MarkKind.Arrow)]
    [InlineData(MarkKind.Dashed)]
    public void MarkIsParsedMappedAndDrawnAtMultipleScales(MarkKind kind)
    {
        var numbers = kind == MarkKind.Circle ? "300,150,60" : "400,180,120,80";
        var result = TimedTags.Extract($"Here [MARK:{kind}:{numbers}:test:screen1]");
        var tag = Assert.IsType<TimedEvent.Mark>(Assert.Single(result.Events)).Tag;
        var mark = Assert.IsType<ScreenMark>(ScreenMapping.Resolve(tag, [Monitor]));
        Assert.Equal(kind, mark.Kind);
        if (kind is MarkKind.Arrow or MarkKind.Curve or MarkKind.Dashed or MarkKind.Compare)
        {
            Assert.Equal(new PointD(400, 180), mark.Start);
            Assert.Equal(new PointD(120, 80), mark.End);
        }
        foreach (var scale in new[] { 1, 1.25, 1.5, 2 })
        {
            var region = OverlayFrame.MarkBounds(mark);
            var frame = new OverlayFrame { Region = region, Scale = scale, Marks = [mark] };
            using var full = OverlayRenderer.Render(frame);
            using var partial = OverlayRenderer.Render(frame with { Marks = [mark with { Progress = 0.35 }] });
            using var reduced = OverlayRenderer.Render(frame with { ReduceMotion = true, Marks = [mark with { Progress = 0 }] });
            Assert.Contains(partial.Pixels, pixel => pixel.Alpha > 0);
            Assert.True(full.Pixels.Count(pixel => pixel.Alpha > 0) > partial.Pixels.Count(pixel => pixel.Alpha > 0));
            Assert.True(full.GetPixelSpan().SequenceEqual(reduced.GetPixelSpan()));
        }
    }

    [Fact]
    public void BoardKeepsHistoryUntilEditingAndCanRecoverAClear()
    {
        var board = new StudyBoard();
        using var empty = board.Render();
        board.Add(new BoardStroke(MarkKind.Compare, SKColors.Blue, [new(30, 80), new(400, 230)]));
        using var first = board.Render();
        Assert.False(first.GetPixelSpan().SequenceEqual(empty.GetPixelSpan()));
        board.Add(null);
        using var cleared = board.Render();
        Assert.True(cleared.GetPixelSpan().SequenceEqual(empty.GetPixelSpan()));
        board.Seek(1);
        using var restored = board.Render();
        Assert.True(restored.GetPixelSpan().SequenceEqual(first.GetPixelSpan()));
        board.Add(new BoardStroke(null, SKColors.Black, [new(100, 100)], "Two groups"));
        board.Seek(50);
        Assert.Equal(2, board.Count);
        Assert.Equal(2, board.Position);
        using var exported = board.Render(scale: 2);
        Assert.Equal(1920, exported.Width);
        Assert.Equal(1080, exported.Height);
    }

    [Theory]
    [InlineData(BoardDiagram.MindMap, "Energy\r\nLight\r\nHeat")]
    [InlineData(BoardDiagram.Compare, "Ice\nWater")]
    [InlineData(BoardDiagram.Bars, "12\n65\n42")]
    public void DiagramSupportsStepByStepReplay(BoardDiagram diagram, string input)
    {
        var board = new StudyBoard();
        Assert.True(board.CreateDiagram(diagram, input));
        var count = board.Position;
        Assert.True(count > 3);
        Assert.False(board.CreateDiagram(BoardDiagram.Bars, "NaN\n15"));
        Assert.Equal(count, board.Position);
        using var full = board.Render();
        board.Seek(1);
        using var first = board.Render();
        Assert.False(first.GetPixelSpan().SequenceEqual(full.GetPixelSpan()));
        board.Seek(count);
        using var replay = board.Render();
        Assert.True(replay.GetPixelSpan().SequenceEqual(full.GetPixelSpan()));
    }

    [Fact]
    public void SnapOnlyAcceptsNearSmallControlsOnTheSameMonitor()
    {
        var size = new SizeD(640, 360);
        var target = new PointD(100, 100);
        var valid = new RectD(90, 80, 50, 30);
        Assert.Equal(valid, PointerScene.NearbyControl(target, valid, size));
        Assert.Null(PointerScene.NearbyControl(target, new RectD(0, 0, 640, 360), size));
        Assert.Null(PointerScene.NearbyControl(target, new RectD(5, 5, 30, 30), size));
        Assert.Null(PointerScene.NearbyControl(target, new RectD(98, 90, 170, 20), size));
    }

    [Fact]
    public void MalformedAndZeroLengthConnectorsAreIgnored()
    {
        Assert.Null(ScreenMapping.Resolve(new MarkTag(MarkKind.Arrow, [2, 2, 2, 2], "", null), [Monitor]));
        Assert.Null(ScreenMapping.Resolve(new MarkTag(MarkKind.Compare, [1], "", null), [Monitor]));
        Assert.Null(ScreenMapping.Resolve(new MarkTag(MarkKind.Curve, [1, 2, double.NaN, 6], "", null), [Monitor]));
    }

    [Fact]
    public void CoachingIsOptInAndDoesNotGradeSynonyms()
    {
        Assert.Empty(Coaching.Instructions(default, default));
        var prompt = Coaching.Instructions(ExplanationLevel.Guided, AnswerLanguage.TamilEnglish);
        Assert.Contains("one step", prompt);
        Assert.Contains("Tamil", prompt);
        Assert.Contains("unchanged", prompt);
        Assert.Contains("oxygen", Coaching.Compare("water", "Water and oxygen"));
        Assert.DoesNotContain("Water", Coaching.Compare("water", "Water and oxygen"));
    }
}
