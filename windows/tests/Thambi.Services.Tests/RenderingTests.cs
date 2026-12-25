using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Pointing;
using Thambi.Services.Rendering;

namespace Thambi.Services.Tests;

public class RenderingTests
{
    private static readonly SKColor Cool = new(0x63, 0x66, 0xF1);

    /// <summary>Set THAMBI_RENDER_DIR to a folder to save each frame as a PNG for a look by eye.</summary>
    private static void MaybeSave(SKBitmap bitmap, string name)
    {
        if (Environment.GetEnvironmentVariable("THAMBI_RENDER_DIR") is not { Length: > 0 } folder) return;
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), data.ToArray());
    }

    private static bool IsTransparent(SKBitmap bitmap, int x, int y) => bitmap.GetPixel(x, y).Alpha == 0;

    [Fact]
    public void Frame_IsPremultipliedBgraAtTheMonitorScale()
    {
        var frame = new OverlayFrame { Region = new RectD(100, 100, 80, 60), Scale = 1.5, Buddy = new PointD(140, 130) };
        using var bitmap = OverlayRenderer.Render(frame);
        Assert.Equal(SKColorType.Bgra8888, bitmap.ColorType);
        Assert.Equal(SKAlphaType.Premul, bitmap.AlphaType);
        Assert.Equal(120, bitmap.Width);
        Assert.Equal(90, bitmap.Height);
        Assert.False(IsTransparent(bitmap, 60, 45)); // the face is drawn where the buddy is
        Assert.True(IsTransparent(bitmap, 1, 1));    // and the corners stay see-through (click-through)
        MaybeSave(bitmap, "buddy");
    }

    [Fact]
    public void Pointer_DrawsTheArrowAndLabelInsideItsBounds()
    {
        var scene = PointerScene.For(new PointD(600, 400), "Save button", new SizeD(1280, 800), null);
        var region = OverlayFrame.RegionFor(scene.Buddy, scene);
        Assert.True(region.Contains(scene.Target));
        var frame = new OverlayFrame { Region = region, Buddy = scene.Buddy, Pointer = scene, Status = BuddyStatus.Speaking };
        using var bitmap = OverlayRenderer.Render(frame);
        var head = new PointD(scene.ArrowHead.X - region.X, scene.ArrowHead.Y - region.Y);
        var opaque = 0;
        for (var dx = -3; dx <= 3; dx++)
            for (var dy = -3; dy <= 3; dy++)
                if (!IsTransparent(bitmap, (int)head.X + dx, (int)head.Y + dy)) opaque++;
        Assert.True(opaque > 5, "the arrow head should be drawn");
        MaybeSave(bitmap, "pointer");
    }

    [Fact]
    public void Pointer_DrawsItself_BobsTwice_AndIsThenStill()
    {
        var scene = PointerScene.For(new PointD(600, 400), "Save button", new SizeD(1280, 800), null);
        var region = OverlayFrame.RegionFor(scene.Buddy, scene);
        byte[] At(double time, bool reduceMotion = false)
        {
            using var bitmap = OverlayRenderer.Render(new OverlayFrame { Region = region, Buddy = scene.Buddy, Pointer = scene, PointerTime = time, ReduceMotion = reduceMotion });
            return bitmap.Bytes;
        }
        var still = At(100);
        var bobsFrom = OverlayFrame.PointerIsDrawnAfter;
        Assert.NotEqual(still, At(0.1));                                          // the line is on its way
        Assert.NotEqual(still, At(bobsFrom + MarkMotion.PointerBobDuration / 2)); // the far end of a bob
        Assert.False(OverlayFrame.PointerIsStill(bobsFrom + 0.9, reduceMotion: false));
        var end = bobsFrom + MarkMotion.PointerBobs * MarkMotion.PointerBobDuration + 0.01;
        Assert.True(OverlayFrame.PointerIsStill(end, reduceMotion: false));
        Assert.Equal(still, At(end));
        // Without animations it is there at once.
        Assert.True(OverlayFrame.PointerIsStill(0, reduceMotion: true));
        Assert.Equal(still, At(0, reduceMotion: true));
    }

    [Theory]
    [InlineData(BuddyStatus.Listening)]
    [InlineData(BuddyStatus.Thinking)]
    public void StatusFrames_RenderWithAndWithoutMotion(BuddyStatus status)
    {
        foreach (var reduce in new[] { false, true })
        {
            var frame = new OverlayFrame { Region = new RectD(0, 0, 80, 60), Buddy = new PointD(40, 30), Status = status, ListeningLevel = 0.8, AnimationTime = 1.3, ReduceMotion = reduce };
            using var bitmap = OverlayRenderer.Render(frame);
            Assert.False(IsTransparent(bitmap, 40, 30));
        }
    }

    [Fact]
    public void Icon_IsAPngWithEyeHoles()
    {
        var png = MascotArt.IconPng(64, Cool);
        using var icon = SKBitmap.Decode(png);
        Assert.Equal(64, icon.Width);
        var head = new SKRect(64 * 0.08f, 64 * 0.08f, 64 * 0.92f, 64 * 0.92f);
        var eye = MascotArt.EyeRect(head, MascotArt.LeftEyeCenterX);
        Assert.True(IsTransparent(icon, (int)eye.MidX, (int)eye.MidY));       // eye cut out
        Assert.False(IsTransparent(icon, (int)head.MidX, (int)(head.Top + 6))); // forehead filled
        Assert.False(IsTransparent(icon, (int)head.Left + 1, (int)head.Top + 1)); // sharp top-left corner
        Assert.True(IsTransparent(icon, (int)head.Right - 1, (int)head.Bottom - 1)); // rounded bottom-right
    }

    [Fact]
    public void Icon_WithClosedEyes_HasTwoFlatLines()
    {
        using var icon = SKBitmap.Decode(MascotArt.IconPng(64, Cool, eyesClosed: true));
        var head = new SKRect(64 * 0.08f, 64 * 0.08f, 64 * 0.92f, 64 * 0.92f);
        foreach (var centerX in new[] { MascotArt.LeftEyeCenterX, MascotArt.RightEyeCenterX })
        {
            var open = MascotArt.EyeRect(head, centerX);
            Assert.True(IsTransparent(icon, (int)open.MidX, (int)open.MidY));       // the line is cut out
            Assert.False(IsTransparent(icon, (int)open.MidX, (int)open.Top + 1));   // where an open eye would be, it isn't
            Assert.False(IsTransparent(icon, (int)open.MidX, (int)open.Bottom - 1));
        }
        // The tray draws it at 32 pixels: there the lines must still be there.
        using var small = SKBitmap.Decode(MascotArt.IconPng(32, Cool, eyesClosed: true));
        Assert.True(IsTransparent(small, 12, 16));
        MaybeSave(icon, "icon-eyes-closed");
    }

    [Theory]
    [InlineData(BuddyStatus.Idle)]
    [InlineData(BuddyStatus.Listening)]
    [InlineData(BuddyStatus.Thinking)]
    [InlineData(BuddyStatus.Speaking)]
    public void ClosedEyes_StayClosedWhateverTheBuddyDoes(BuddyStatus status)
    {
        const int scale = 4;
        var frame = new OverlayFrame { Region = new RectD(0, 0, 80, 60), Scale = scale, Buddy = new PointD(40, 30), Status = status, ListeningLevel = 0.8, AnimationTime = 1.3 };
        using var open = OverlayRenderer.Render(frame);
        using var closed = OverlayRenderer.Render(frame with { EyesClosed = true });
        const double size = PointerScene.BuddySize;
        // A little above the middle of the left eye: white in an open eye, the face's blue above a closed one.
        var x = (int)((40 - size / 2 + size * MascotArt.LeftEyeCenterX) * scale);
        var above = (int)((30 - size * 0.09) * scale);
        Assert.True(open.GetPixel(x, above).Red > 200);
        Assert.True(closed.GetPixel(x, above).Red < 150);
        Assert.True(closed.GetPixel(x, 30 * scale).Red > 200);   // the closed line itself
        MaybeSave(closed, "eyes-closed-" + status);
    }

    [Fact]
    public void BusynessMap_FromAJpegFindsTheText()
    {
        // Left half: black and white stripes (like text). Right half: plain white.
        using var bitmap = new SKBitmap(400, 200);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var ink = new SKPaint { Color = SKColors.Black };
            for (var x = 0; x < 200; x += 6) canvas.DrawRect(x, 0, 3, 200, ink);
        }
        using var image = SKImage.FromBitmap(bitmap);
        var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray();
        var capture = new ScreenCapture(jpeg, "s", true, new RectD(0, 0, 800, 400), 2, 400, 200);

        var map = new SkiaBusynessMapBuilder().Build(capture)!;
        Assert.Equal(new SizeD(400, 200), map.ScreenSize); // logical units
        Assert.True(map.MeanBusyness(new RectD(10, 10, 80, 80)) > 0.5);
        Assert.True(map.MeanBusyness(new RectD(300, 10, 80, 80)) < 0.1);
        Assert.Null(new SkiaBusynessMapBuilder().Build(capture with { ImageData = [1, 2, 3] }));
    }
}

public class ScreenshotEncoderTests
{
    [Fact]
    public void Bgra_BecomesAScaledJpegWithColoursKept()
    {
        const int width = 200, height = 100, stride = width * 4 + 16; // padded rows, as DIBs and textures have
        var pixels = new byte[stride * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var offset = y * stride + x * 4;
                pixels[offset] = 0x20;     // B
                pixels[offset + 1] = 0x40; // G
                pixels[offset + 2] = 0xC0; // R
                pixels[offset + 3] = 0;    // alpha is junk on some captures: must be ignored
            }
        var jpeg = ScreenshotEncoder.Encode(pixels, width, height, stride, 100, 50);
        Assert.Equal("image/jpeg", Thambi.Core.Ai.AnthropicRequest.DetectImageMediaType(jpeg));
        using var decoded = SKBitmap.Decode(jpeg);
        Assert.Equal(100, decoded.Width);
        Assert.Equal(50, decoded.Height);
        var colour = decoded.GetPixel(50, 25);
        Assert.InRange(colour.Red, 0xB0, 0xD0);
        Assert.InRange(colour.Green, 0x30, 0x50);
        Assert.Equal(255, colour.Alpha);
    }

    [Fact]
    public void ShortBuffers_AreRejected() =>
        Assert.Throws<ArgumentException>(() => ScreenshotEncoder.Encode(new byte[10], 10, 10, 40, 5, 5));
}

public class SketchStamperTests
{
    [Fact]
    public void Stamp_DrawsTheOrangePenWhereTheStrokeIs()
    {
        var monitor = new Thambi.Core.RectD(0, 0, 200, 100);
        using var blank = new SkiaSharp.SKBitmap(100, 50);
        blank.Erase(SkiaSharp.SKColors.White);
        using var image = SkiaSharp.SKImage.FromBitmap(blank);
        var jpeg = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90).ToArray();
        var sketch = new Thambi.Core.Sketch.StudentSketch([new(20, 50), new(100, 50), new(180, 50)], monitor);

        var stamped = new Thambi.Services.Rendering.SketchStamper().Stamp([sketch], jpeg, monitor)!;
        using var result = SkiaSharp.SKBitmap.Decode(stamped);
        var middle = result.GetPixel(50, 25);
        Assert.True(middle.Red > 200 && middle.Green is > 70 and < 150 && middle.Blue < 90, middle.ToString());
        Assert.True(result.GetPixel(50, 5).Red > 240);
        Assert.Null(new Thambi.Services.Rendering.SketchStamper().Stamp([sketch], [1, 2, 3], monitor));
    }

    [Fact]
    public void Stamp_NumbersTheStrokesWhenThereAreTwo()
    {
        var monitor = new Thambi.Core.RectD(0, 0, 400, 200);
        using var blank = new SkiaSharp.SKBitmap(400, 200);
        blank.Erase(SkiaSharp.SKColors.White);
        using var image = SkiaSharp.SKImage.FromBitmap(blank);
        var jpeg = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 95).ToArray();
        var line = new Thambi.Core.Sketch.StudentSketch([new(100, 100), new(200, 100), new(300, 100)], monitor);

        using var plain = SkiaSharp.SKBitmap.Decode(new Thambi.Services.Rendering.SketchStamper().Stamp([line], jpeg, monitor)!);
        using var numbered = SkiaSharp.SKBitmap.Decode(new Thambi.Services.Rendering.SketchStamper().Stamp([line with { Number = 2 }], jpeg, monitor)!);
        // Inside the badge at the line's left end, above the line itself.
        Assert.True(plain.GetPixel(100, 92).Blue > 230);
        Assert.True(numbered.GetPixel(100, 92).Blue < 120, numbered.GetPixel(100, 92).ToString());
    }
}
