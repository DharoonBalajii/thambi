namespace Thambi.Core.Tests;

public class GeometryTests
{
    /// <summary>A laptop, a screen to its right that starts higher, and one above both to the left of the corner.</summary>
    private static readonly RectD[] Screens = [new(0, 0, 1920, 1080), new(1920, -200, 2560, 1440), new(-1280, -1024, 1280, 1024)];

    [Theory]
    [InlineData(10, 10, 0)]
    [InlineData(1919, 1079, 0)]
    [InlineData(1920, 0, 1)]        // the first pixel of the next one
    [InlineData(-1, -1, 2)]
    [InlineData(500, 1300, 0)]      // below the laptop
    [InlineData(1700, -190, 0)]     // above it: nearer to the laptop than to the screen beside it
    [InlineData(1900, -190, 1)]
    [InlineData(9000, 300, 1)]
    public void APointIsOnAScreenOrNearestToOne(double x, double y, int screen) =>
        Assert.Equal(screen, RectD.IndexAt(Screens, new PointD(x, y)));

    [Fact]
    public void WithoutScreensThereIsNone()
    {
        Assert.Equal(-1, RectD.IndexAt([], new PointD(0, 0)));
        Assert.Equal(5, new RectD(0, 0, 10, 10).DistanceTo(new PointD(13, 14)));
        Assert.Equal(0, new RectD(0, 0, 10, 10).DistanceTo(new PointD(3, 4)));
    }
}
