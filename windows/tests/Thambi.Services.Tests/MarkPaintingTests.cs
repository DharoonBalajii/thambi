using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;
using Thambi.Services.Rendering;

namespace Thambi.Services.Tests;

/// <summary>What Thambi's marks look like once painted. The shapes and the timing are tested in Core.</summary>
public class MarkPaintingTests
{
    private const double Scale = 2;

    /// <summary>Set THAMBI_RENDER_DIR to a folder to save the pictures as PNGs for a look by eye.</summary>
    private static void MaybeSave(SKBitmap bitmap, string name)
    {
        if (Environment.GetEnvironmentVariable("THAMBI_RENDER_DIR") is not { Length: > 0 } folder) return;
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), data.ToArray());
    }

    private static ShownMark Shown(MarkKind kind, bool isOnLight = true, MarkOptions? options = null, bool reduceMotion = false)
    {
        var mark = MarkSample.All(isOnLight).Concat(MarkSample.Spotlight(isOnLight)).First(sample => sample.Kind == kind);
        return MarkSample.Shown([mark], options ?? MarkOptions.Usual, reduceMotion, 0)[0];
    }

    public static TheoryData<MarkKind> Kinds => new(Enum.GetValues<MarkKind>());

    private static bool IsNear(SKColor one, SKColor other, int by) =>
        Math.Abs(one.Red - other.Red) <= by && Math.Abs(one.Green - other.Green) <= by && Math.Abs(one.Blue - other.Blue) <= by;

    private static int Count(SKBitmap bitmap, Func<SKColor, bool> isWanted)
    {
        var count = 0;
        for (var x = 0; x < bitmap.Width; x++)
            for (var y = 0; y < bitmap.Height; y++)
                if (isWanted(bitmap.GetPixel(x, y))) count++;
        return count;
    }

    /// <summary>The pixel at a place on the monitor.</summary>
    private static SKColor At(SKBitmap bitmap, ShownMark shown, double x, double y)
    {
        var region = MarkPainter.Region(shown, Scale);
        return bitmap.GetPixel((int)((x - region.X) * Scale), (int)((y - region.Y) * Scale));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryKind_HasItsColourAndADarkEdge(MarkKind kind)
    {
        foreach (var isOnLight in new[] { true, false })
        {
            var shown = Shown(kind, isOnLight);
            using var bitmap = MarkPainter.Render(shown, MarkFrame.Still, MarkOptions.Usual, Scale);
            var color = SKColor.Parse(MarkPalette.Ink(kind, MarkOptions.Usual, isOnLight).Color);
            Assert.True(Count(bitmap, pixel => pixel.Alpha > 60 && IsNear(pixel, color, 12)) > 60, $"{kind} is not in its colour");
            Assert.True(Count(bitmap, pixel => pixel.Alpha > 100 && pixel.Red < 90 && pixel.Blue < 60) > 60, $"{kind} has no dark edge");
            MaybeSave(bitmap, $"mark-{kind}-{(isOnLight ? "light" : "dark")}");
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void NoMoment_IsLargerThanTheRegion(MarkKind kind)
    {
        var options = new MarkOptions { Line = MarkLine.Thick, Style = MarkStyle.HandDrawn };
        var shown = Shown(kind, options: options);
        var strongest = new MarkFrame { LineScale = MarkMotion.PulseLineScale, Brightness = MarkMotion.PulseBrightness };
        foreach (var frame in new[] { strongest, strongest with { Drawn = 0.3, ShowsPenTip = true }, strongest with { Drawn = 0.99, ShowsPenTip = true } })
        {
            using var bitmap = MarkPainter.Render(shown, frame, options, Scale, increaseContrast: true);
            for (var x = 0; x < bitmap.Width; x++) Assert.True(bitmap.GetPixel(x, 0).Alpha == 0 && bitmap.GetPixel(x, bitmap.Height - 1).Alpha == 0, $"{kind} is cut off");
            for (var y = 0; y < bitmap.Height; y++) Assert.True(bitmap.GetPixel(0, y).Alpha == 0 && bitmap.GetPixel(bitmap.Width - 1, y).Alpha == 0, $"{kind} is cut off");
        }
    }

    [Fact]
    public void ALine_LiesOverItsWiderEdge()
    {
        var shown = Shown(MarkKind.Box);
        using var bitmap = MarkPainter.Render(shown, MarkFrame.Still, MarkOptions.Usual, Scale);
        // The left side of the box: 4 wide, on an edge 7 wide.
        double x = shown.Shape.Bounds.Left, y = shown.Shape.Bounds.Center.Y;
        Assert.True(IsNear(At(bitmap, shown, x, y), SKColor.Parse(DesignTokens.HighlightYellowDeep), 2));
        Assert.Equal(255, At(bitmap, shown, x, y).Alpha);
        var edge = At(bitmap, shown, x - 2.75, y);
        Assert.InRange((int)edge.Alpha, 160, 172); // 0.65
        Assert.True(IsNear(edge, SKColor.Parse(DesignTokens.HighlightEdge), 4));
        Assert.Equal(0, At(bitmap, shown, x - 6, y).Alpha);
        Assert.Equal(0, At(bitmap, shown, x + 20, y).Alpha); // the page shows inside the box
    }

    [Fact]
    public void AFaintMark_IsFaintAsOnePicture()
    {
        var shown = Shown(MarkKind.Box);
        using var bitmap = MarkPainter.Render(shown, new MarkFrame { Opacity = 0.5 }, MarkOptions.Usual, Scale);
        var line = At(bitmap, shown, shown.Shape.Bounds.Left, shown.Shape.Bounds.Center.Y);
        Assert.InRange((int)line.Alpha, 125, 130);
        // The dark edge under the line does not come through it.
        Assert.True(IsNear(line, SKColor.Parse(DesignTokens.HighlightYellowDeep), 5), line.ToString());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ALine_GrowsUntilItIsFinished(MarkKind kind)
    {
        var shown = Shown(kind);
        int Painted(double time)
        {
            using var bitmap = MarkPainter.Render(shown, shown.Timeline.Frame(time), MarkOptions.Usual, Scale);
            return Count(bitmap, pixel => pixel.Alpha > 40);
        }
        var drawnAt = shown.Timeline.DrawnAt;
        Assert.Equal(0, Painted(-0.1));
        var half = Painted(drawnAt / 2);
        Assert.True(half > 0 && half < Painted(drawnAt), $"{kind} is not drawn bit by bit");
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void WithoutMotion_AMarkIsThereAtOnce(MarkKind kind)
    {
        var shown = Shown(kind, reduceMotion: true);
        using var first = MarkPainter.Render(shown, shown.Timeline.Frame(0), MarkOptions.Usual, Scale);
        using var later = MarkPainter.Render(shown, shown.Timeline.Frame(60), MarkOptions.Usual, Scale);
        Assert.True(Count(first, pixel => pixel.Alpha > 40) > 60);
        Assert.Equal(later.Bytes, first.Bytes);
    }

    [Fact]
    public void Regions_AreWholePixelsOfTheirMonitor()
    {
        foreach (var scale in new[] { 1, 1.25, 1.5, 2.25 })
        {
            var region = MarkPainter.Region(Shown(MarkKind.Box), scale);
            Assert.Equal(Math.Round(region.X * scale), region.X * scale, 6);
            Assert.Equal(Math.Round(region.Bottom * scale), region.Bottom * scale, 6);
            using var bitmap = MarkPainter.Render(Shown(MarkKind.Box), MarkFrame.Still, MarkOptions.Usual, scale);
            Assert.Equal((int)Math.Round(region.Width * scale), bitmap.Width);
        }
        // A mark around everything does not reach onto the next monitor.
        var whole = new ScreenMark(0, MarkKind.Box, new RectD(0, 0, MarkSample.Size.Width, MarkSample.Size.Height), "all") { ScreenSize = MarkSample.Size };
        var place = MarkPainter.Region(MarkSample.Shown([whole], MarkOptions.Usual, true, 0)[0], 1.5);
        Assert.Equal(new RectD(0, 0, 440, 226), place);
    }

    [Fact]
    public void ALabel_StandsOnItsPlate()
    {
        var shown = Shown(MarkKind.Box);
        var label = MarkPainter.LabelRect(shown);
        Assert.Equal(MarkPainter.LabelHeight, label.Height);
        Assert.True(MarkPainter.Reach(shown).Contains(label.Center));
        using var bitmap = MarkPainter.Render(shown, MarkFrame.Still, MarkOptions.Usual, Scale);
        Assert.True(IsNear(At(bitmap, shown, label.Left + 3, label.Center.Y), SKColor.Parse(DesignTokens.HighlightYellowDeep), 2));
        using var without = MarkPainter.Render(shown, new MarkFrame { LabelOpacity = 0 }, MarkOptions.Usual, Scale);
        Assert.Equal(0, At(without, shown, label.Left + 3, label.Center.Y).Alpha);
        Assert.True(MarkPainter.LabelRect(Shown(MarkKind.Circle)).IsEmpty);
    }

    [Fact]
    public void ASpotlight_DarkensEverythingElse()
    {
        var shown = Shown(MarkKind.Spotlight);
        using var dim = MarkPainter.RenderDim(shown, Scale);
        Assert.Equal((880, 452), (dim.Width, dim.Height));
        var clear = shown.Shape.Bounds.Center;
        Assert.Equal(0, dim.GetPixel((int)(clear.X * Scale), (int)(clear.Y * Scale)).Alpha);
        Assert.Equal(255, dim.GetPixel(2, 2).Alpha);
        Assert.Equal(255, dim.GetPixel(878, 450).Alpha);
        // It comes with the line, and goes with the mark.
        Assert.Equal(0, MarkPainter.DimOpacity(shown, new MarkFrame { Drawn = 0 }, MarkOptions.Usual));
        Assert.Equal(MarkPalette.SpotlightDim, MarkPainter.DimOpacity(shown, MarkFrame.Still, MarkOptions.Usual), 6);
        Assert.Equal(MarkPalette.SpotlightDim / 2, MarkPainter.DimOpacity(shown, new MarkFrame { Opacity = 0.5 }, MarkOptions.Usual), 6);
        Assert.Equal(0, MarkPainter.DimOpacity(Shown(MarkKind.Box), MarkFrame.Still, MarkOptions.Usual));
    }

    private static byte[] WhiteJpeg(int width, int height)
    {
        using var blank = new SKBitmap(width, height);
        blank.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(blank);
        return image.Encode(SKEncodedImageFormat.Jpeg, 95).ToArray();
    }

    [Fact]
    public void ASavedPicture_HasTheMarksFinishedAndInPlace()
    {
        // One of them has not even started on the screen.
        var marks = MarkSample.Shown([.. MarkSample.Spotlight(true), .. MarkSample.Usual()], MarkOptions.Usual, reduceMotion: false, startsAt: 0, gap: 0.4);
        var box = marks.Single(mark => mark.Mark.Kind == MarkKind.Box);
        var spotlight = marks.Single(mark => mark.Mark.Kind == MarkKind.Spotlight);
        // The picture is half as large again as the monitor in logical units.
        var png = MarkPainter.Picture(new MarkedScreen(WhiteJpeg(660, 339), MarkSample.Size, marks), MarkOptions.Usual);
        Assert.NotNull(png);
        using var picture = SKBitmap.Decode(png);
        Assert.Equal((660, 339), (picture.Width, picture.Height));
        SKColor On(double x, double y) => picture.GetPixel((int)(x * 1.5), (int)(y * 1.5));
        Assert.True(IsNear(On(box.Shape.Bounds.Left, box.Shape.Bounds.Center.Y), SKColor.Parse(DesignTokens.HighlightYellowDeep), 6));
        Assert.True(On(spotlight.Shape.Bounds.Center.X, 60).Red > 240); // inside the spotlight, above the band
        Assert.InRange((int)On(430, 10).Red, 130, 150);                 // the rest is dimmed
        MaybeSave(picture, "saved-picture");
    }

    [Fact]
    public void ASavedPicture_NeedsAPicture()
    {
        var marks = MarkSample.Shown(MarkSample.Usual(), MarkOptions.Usual, true, 0);
        Assert.Null(MarkPainter.Picture(new MarkedScreen([1, 2, 3], MarkSample.Size, marks), MarkOptions.Usual));
        Assert.Null(MarkPainter.Picture(new MarkedScreen(WhiteJpeg(10, 10), new SizeD(0, 0), marks), MarkOptions.Usual));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public void TheChip_IsAsLargeAsItsWords(double scale)
    {
        var size = MarkChipRenderer.Size(MarkPersistence.ClearTitle);
        Assert.Equal(MarkChipRenderer.Height, size.Height);
        Assert.True(MarkChipRenderer.Size(MarkPersistence.LastPageTitle).Width > size.Width * 2);
        using var chip = MarkChipRenderer.Render(MarkPersistence.ClearTitle, scale);
        Assert.Equal((int)Math.Ceiling(size.Width * scale), chip.Width);
        // Solid where it is clicked, words in white, round corners.
        Assert.Equal(255, chip.GetPixel((int)(4 * scale), chip.Height / 2).Alpha);
        Assert.True(Count(chip, pixel => pixel.Red > 200) > 20);
        Assert.Equal(0, chip.GetPixel(0, 0).Alpha);
        using var underMouse = MarkChipRenderer.Render(MarkPersistence.ClearTitle, scale, isUnderMouse: true);
        Assert.NotEqual(chip.Bytes, underMouse.Bytes);
        MaybeSave(chip, $"chip-{scale}");
    }

    [Fact]
    public void ThePreview_StandsStillInTheEnd_AndShowsEachChoice()
    {
        byte[] Picture(MarkOptions options, double time)
        {
            var marks = MarkSample.Shown(MarkSample.Usual(), options, reduceMotion: false, startsAt: 0, gap: 0.4);
            using var bitmap = MarkSample.Render(marks, time, options, 1);
            return bitmap.Bytes;
        }
        var usual = Picture(MarkOptions.Usual, 20);
        Assert.Equal(usual, Picture(MarkOptions.Usual, 30));
        Assert.NotEqual(usual, Picture(MarkOptions.Usual, 1));
        Assert.NotEqual(usual, Picture(new MarkOptions { Color = MarkColor.Pink }, 20));
        Assert.NotEqual(usual, Picture(new MarkOptions { Style = MarkStyle.HandDrawn }, 20));
        Assert.NotEqual(usual, Picture(new MarkOptions { Line = MarkLine.Thin }, 20));
    }

    [Fact]
    public void Gallery()
    {
        // For a look by eye: every kind in every colour, on a light and a dark slide.
        foreach (var color in Enum.GetValues<MarkColor>())
        {
            foreach (var isDark in new[] { false, true })
            {
                var options = new MarkOptions { Color = color };
                var marks = MarkSample.Shown(MarkSample.All(!isDark), options, reduceMotion: false, startsAt: 0);
                Assert.Equal(9, marks.Count);
                using var bitmap = MarkSample.Render(marks, 10, options, Scale, isDark);
                var expected = SKColor.Parse(MarkPalette.Pair(color).Value(!isDark));
                Assert.True(Count(bitmap, pixel => IsNear(pixel, expected, 3)) > 1000);
                MaybeSave(bitmap, $"gallery-{color}-{(isDark ? "dark" : "light")}");
            }
        }
    }
}
