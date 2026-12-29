using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;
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

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void MixedMarks_KeepLabelsOnScreenAndSeparate(double scale)
    {
        var screen = new SizeD(640, 360);
        var marks = OverlayFrame.LayoutMarks([
            new ScreenMark(0, MarkKind.Box, new RectD(8, 8, 180, 50), "Search"),
            new ScreenMark(0, MarkKind.Circle, new RectD(154, 32, 100, 100), "Filter"),
            new ScreenMark(0, MarkKind.Underline, new RectD(400, 340, 230, 0), "Check this line"),
            new ScreenMark(0, MarkKind.Box, new RectD(560, 8, 74, 40), "Settings " + new string('W', 120)),
            new ScreenMark(0, MarkKind.Circle, new RectD(10, 275, 72, 72), "")
        ], screen);
        var labels = marks.Where(m => m.LabelRect.HasValue).Select(m => m.LabelRect!.Value).ToList();
        Assert.Equal(4, labels.Count);
        foreach (var label in labels)
        {
            Assert.Equal(label, label.Intersect(new RectD(0, 0, screen.Width, screen.Height)));
            Assert.All(labels.Where(other => other != label), other => Assert.True(label.Intersect(other).IsEmpty));
            Assert.All(marks, mark => Assert.True(label.Intersect(mark.LocalRect.Inflate(3)).IsEmpty));
        }
        var scene = PointerScene.For(new PointD(410, 258), "Submit", screen, null);
        var frame = new OverlayFrame
        {
            Region = new RectD(0, 0, screen.Width, screen.Height), Scale = scale, Marks = marks,
            Buddy = scene.Buddy, Pointer = scene
        };
        using var bitmap = OverlayRenderer.Render(frame);
        Assert.Equal((int)(640 * scale), bitmap.Width);
        Assert.True(IsTransparent(bitmap, (int)(410 * scale), (int)(258 * scale)));
        MaybeSave(bitmap, $"mixed-{(int)(scale * 100)}");
    }

    [Fact]
    public void Arrows_KeepTheTargetClearInEveryDirection()
    {
        var target = new PointD(180, 180);
        for (var i = 0; i < 24; i++)
        {
            var angle = i * Math.PI / 12;
            var buddy = target + new PointD(Math.Cos(angle), Math.Sin(angle)) * 120;
            var (tail, head) = TargetArrowLayout.ArrowEndpoints(target, buddy);
            var scene = new PointerScene(target, buddy, tail, head, null, null);
            using var bitmap = OverlayRenderer.Render(new OverlayFrame
            {
                Region = new RectD(0, 0, 360, 360), Buddy = buddy, Pointer = scene
            });
            Assert.True(IsTransparent(bitmap, 180, 180));
            var midpoint = Easing.Lerp(tail, head, 0.5);
            Assert.False(IsTransparent(bitmap, (int)midpoint.X, (int)midpoint.Y));
        }
    }

    [Fact]
    public void Flight_StaysOnScreenAndRetargetsFromItsCurrentPosition()
    {
        var from = new PointD(-900, 600);
        var to = new PointD(600, 100);
        Assert.Equal(from, Easing.FlightPosition(from, to, -1));
        Assert.Equal(to, Easing.FlightPosition(from, to, 1.1));
        var previous = from;
        for (var i = 1; i <= 120; i++)
        {
            var current = Easing.FlightPosition(from, to, i / 120d);
            Assert.InRange(current.X, previous.X, to.X);
            Assert.InRange(current.Y, to.Y, previous.Y);
            Assert.Equal(current, Easing.FlightPosition(current, from, 0));
            previous = current;
        }
        Assert.True(Easing.FlightSeconds(from, to, 1) > Easing.FlightSeconds(from, to, 2));
        Assert.Equal(0.52, Easing.FlightSeconds(from, new PointD(8000, 0), 1));
    }

    [Theory]
    [InlineData(600, 400)]
    [InlineData(110, 110)]
    [InlineData(1279, 799)]
    [InlineData(0, 0)]
    public void Pointer_LabelClearsFaceAndTarget(double x, double y)
    {
        var scene = PointerScene.For(new PointD(x, y), "Save button", new SizeD(1280, 800), null);
        var label = scene.LabelRect!.Value;
        Assert.False(label.Inflate(PointerScene.BuddySize / 2 + 4).Contains(scene.Buddy));
        Assert.False(label.Contains(scene.Target));
    }

    [Fact]
    public void Pointer_RevealsInStagesAndSkipsMotionWhenRequested()
    {
        var scene = PointerScene.For(new PointD(600, 400), "Save button", new SizeD(1280, 800), null);
        var frame = new OverlayFrame { Region = OverlayFrame.RegionFor(scene.Buddy, scene, []), Buddy = scene.Buddy, Pointer = scene };
        using var final = OverlayRenderer.Render(frame);
        using var reduced = OverlayRenderer.Render(frame with { PointerProgress = 0, ReduceMotion = true });
        Assert.Equal(final.Bytes, reduced.Bytes);
        var previous = 0;
        for (var i = 0; i <= 4; i++)
        {
            using var step = OverlayRenderer.Render(frame with { PointerProgress = i / 4d });
            var opacity = step.Pixels.Sum(pixel => (int)pixel.Alpha);
            Assert.True(opacity > previous);
            previous = opacity;
            MaybeSave(step, $"arrival-{i}");
        }
    }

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
        var region = OverlayFrame.RegionFor(scene.Buddy, scene, []);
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

    [Theory]
    [InlineData(MarkKind.Box)]
    [InlineData(MarkKind.Underline)]
    [InlineData(MarkKind.Circle)]
    public void Marks_AreDrawn(MarkKind kind)
    {
        var mark = new ScreenMark(0, kind, new RectD(200, 200, 160, kind == MarkKind.Underline ? 0 : 60), "this part");
        var region = OverlayFrame.RegionFor(null, null, [mark]);
        using var bitmap = OverlayRenderer.Render(new OverlayFrame { Region = region, Marks = [mark] });
        var drawn = 0;
        for (var x = 0; x < bitmap.Width; x += 2)
            for (var y = 0; y < bitmap.Height; y += 2)
                if (!IsTransparent(bitmap, x, y)) drawn++;
        Assert.True(drawn > 30, $"{kind} mark drew {drawn} sampled pixels");
        MaybeSave(bitmap, "mark-" + kind);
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
    public void Stamp_DrawsAmberWhereTheStrokeIs()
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
        Assert.True(middle.Red > 200 && middle.Green is > 120 and < 200 && middle.Blue < 90, middle.ToString());
        Assert.True(result.GetPixel(50, 5).Red > 240);
        Assert.Null(new Thambi.Services.Rendering.SketchStamper().Stamp([sketch], [1, 2, 3], monitor));
    }
}
