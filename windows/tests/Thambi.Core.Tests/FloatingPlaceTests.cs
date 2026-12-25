using Thambi.Core.Design;

namespace Thambi.Core.Tests;

public class FloatingPlaceTests
{
    private static readonly RectD Screen = new(0, 0, 1920, 1040);
    private static readonly SizeD Smallest = new(240, 160);

    [Fact]
    public void WhatWasRemembered_IsAPlaceOrNothing()
    {
        Assert.Equal(new RectD(-1900, 20, 380, 440), FloatingPlace.Remembered([-1900, 20, 380, 440])); // a screen to the left
        Assert.Null(FloatingPlace.Remembered([]));
        Assert.Null(FloatingPlace.Remembered([1, 2, 3]));
        Assert.Null(FloatingPlace.Remembered([1, 2, 0, 440]));
    }

    [Theory]
    [InlineData(100, 80, 380, 440, 100, 80, 380, 440)]        // stays where it was
    [InlineData(-1900, 20, 380, 440, 0, 20, 380, 440)]        // that screen is gone
    [InlineData(1800, 900, 380, 440, 1540, 600, 380, 440)]    // partly outside
    [InlineData(0, 0, 4000, 4000, 0, 0, 1920, 1040)]          // larger than the screen
    [InlineData(10, 10, 20, 20, 10, 10, 240, 160)]            // too small to use
    public void ItIsAlwaysWhollyOnTheScreen(double x, double y, double width, double height, double left, double top, double shownWidth, double shownHeight) =>
        Assert.Equal(new RectD(left, top, shownWidth, shownHeight), FloatingPlace.Within(new RectD(x, y, width, height), Screen, Smallest));
}
