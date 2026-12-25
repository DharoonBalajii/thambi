using Thambi.Core.Sketch;

namespace Thambi.Core.Tests;

/// <summary>Which part of the screen is drawn again while the student draws.</summary>
public class SketchPaintTests
{
    /// <summary>To the right of another monitor.</summary>
    private static readonly RectD Monitor = new(1920, 0, 2560, 1440);
    private static readonly PointD[] Line = [new(2030, 210), new(2310, 190)];

    [Fact]
    public void AStrokeCoversItsLineAndTheEdgeOutsideIt()
    {
        Assert.Equal(new RectD(100, 180, 300, 40), SketchPaint.StrokeArea(Line, Monitor, lineWidth: 8));
        Assert.Null(SketchPaint.StrokeArea([], Monitor, 8));
        Assert.Null(SketchPaint.StrokeArea([new(2030, 210)], Monitor, 8)); // a point draws nothing
    }

    [Fact]
    public void ANumberCountsToo()
    {
        var plain = new StudentSketch(Line, Monitor);
        Assert.Null(SketchPaint.Badge(plain));
        Assert.Equal(SketchPaint.StrokeArea(Line, Monitor, 8), SketchPaint.SketchArea(plain, 8));

        var numbered = plain with { Number = 2 };
        var badge = SketchPaint.Badge(numbered)!.Value;
        // The top left corner of the box around the line.
        Assert.Equal(110, badge.Center.X, 6);
        Assert.Equal(190, badge.Center.Y, 6);
        var area = SketchPaint.SketchArea(numbered, 8)!.Value;
        Assert.True(area.Left <= badge.Left - 4 && area.Top <= badge.Top - 4);
        Assert.Equal(400, area.Right);
    }

    [Fact]
    public void WhatWasThereAndWhatIsThereNowAreBothDrawn()
    {
        RectD before = new(0, 0, 10, 10), now = new(20, 5, 10, 10);
        Assert.Equal(new RectD(0, 0, 30, 15), SketchPaint.Together(before, now));
        Assert.Equal(before, SketchPaint.Together(before, null));
        Assert.Equal(now, SketchPaint.Together(null, now));
        Assert.Null(SketchPaint.Together(null, null));
    }

    [Fact]
    public void OnlyWholePixelsInsideThePicture()
    {
        Assert.Equal((1, 2, 5, 6), SketchPaint.WholePixels(RectD.FromEdges(1.9, 2.1, 4.1, 5.5), 100, 100));
        Assert.Equal((0, 0, 100, 50), SketchPaint.WholePixels(RectD.FromEdges(-20, -3, 400, 50), 100, 100));
        Assert.Null(SketchPaint.WholePixels(new RectD(200, 10, 50, 50), 100, 100));
        Assert.Null(SketchPaint.WholePixels(null, 100, 100));
    }
}
