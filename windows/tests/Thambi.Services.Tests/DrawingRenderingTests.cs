using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Drawing;
using Thambi.Services.Rendering;

namespace Thambi.Services.Tests;

/// <summary>Set THAMBI_RENDER_DIR to a folder to save each picture for a look by eye.</summary>
public class DrawingRenderingTests
{
    private static SKBitmap Picture(string source, string name, DrawingRenderer.Options? options = null)
    {
        var drawing = DrawingParser.Parse(source);
        Assert.NotNull(drawing);
        var bitmap = DrawingRenderer.Render(drawing, new SizeD(640, 480), options);
        if (Environment.GetEnvironmentVariable("THAMBI_RENDER_DIR") is { Length: > 0 } folder)
        {
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(folder, "draw-" + name + ".png"), data.ToArray());
        }
        return bitmap;
    }

    /// <summary>How much of the picture is not background.</summary>
    private static double Ink(SKBitmap bitmap)
    {
        var background = bitmap.GetPixel(0, 0);
        var pixels = bitmap.Pixels;
        return pixels.Count(p => Math.Abs(p.Red - background.Red) + Math.Abs(p.Green - background.Green) + Math.Abs(p.Blue - background.Blue) > 12) / (double)pixels.Length;
    }

    [Fact]
    public void FlowSequenceAndPlot()
    {
        const string flow = "type: flow\nround a \"Start\"\ndiamond b \"Is x greater than zero?\"\nbox c \"Print x\" amber\nstep\nround d \"Stop\"\narrow a -> b\narrow b -> c \"yes\"\narrow b -> d \"no\"\narrow c -> b \"again\"";
        using var all = Picture(flow, "flow");
        using var first = Picture(flow, "flow-part1", new() { PartsShown = 1 });
        Assert.True(Ink(all) > Ink(first) && Ink(first) > 0.02);
        using var sequence = Picture("type: sequence\nactor c \"Client\"\nactor s \"Server\"\nmsg c -> s \"SYN\"\nmsg s -> c \"SYN, ACK\"\nmsg c -> s \"ACK\"\nnote \"connected\"", "sequence", new() { IsDark = false });
        Assert.True(Ink(sequence) > 0.01);
        using var plot = Picture("type: plot\nplot x^2 - 4 from -4 to 4 \"parabola\"\nplot 2x - 1 from -4 to 4 \"line\"\nmark roots crossings peaks", "plot");
        Assert.True(Ink(plot) > 0.02);
    }

    public static TheoryData<string> Models => new(DrawingRules.ModelCatalogue.Select(m => m.Id));

    [Theory]
    [MemberData(nameof(Models))]
    public void EveryModelIsDrawnInBothThemes(string id)
    {
        using var dark = Picture("type: model\nmodel: " + id, id);
        Assert.InRange(Ink(dark), 0.01, 0.9);
        using var light = Picture("type: model\nmodel: " + id, id + "-light", new() { IsDark = false });
        Assert.InRange(Ink(light), 0.01, 0.9);
    }

    [Theory]
    [InlineData("type: scene3d\nmolecule: CH4", "methane")]
    [InlineData("type: scene3d\nmolecule: benzene", "benzene")]
    [InlineData("lattice: nacl", "salt")]
    [InlineData("type: scene3d\nsurface z = sin(x)*cos(y) from -3 to 3", "surface")]
    [InlineData("type: scene3d\naxes\narrow from 0,0,0 to 2,1,0 amber \"u\"\narrow from 0,0,0 to 0,1,2 blue \"v\"\nbox b at 1,0,1 size 0.5,0.5,0.5 green \"box\"\ncone k from -1,0,0 to -1,1,0 r 0.4 \"cone\"", "vectors")]
    public void ScenesAreDrawn(string source, string name)
    {
        using var picture = Picture(source, name);
        Assert.True(Ink(picture) > 0.01);
    }

    [Fact]
    public void PartsAppearAndThingsMove()
    {
        const string source = "type: scene3d\nsphere a at -1,0,0 r 0.6 red\nstep\nsphere b at 1,0,0 r 0.6 blue";
        using var one = Picture(source, "part1", new() { PartsShown = 1 });
        using var two = Picture(source, "part2", new() { PartsShown = 2 });
        Assert.True(Ink(two) > Ink(one) * 1.5);

        var drawing = DrawingParser.Parse("type: model\nmodel: engine")!;
        var graph = SceneBuilder.Build(drawing.Content)!;
        Assert.True(graph.Moves && !graph.TurnsSlowly);
        using var before = DrawingRenderer.Render(drawing, new SizeD(320, 240), null, graph);
        graph.SetTime(0.7);
        using var after = DrawingRenderer.Render(drawing, new SizeD(320, 240), null, graph);
        Assert.NotEqual(before.Bytes, after.Bytes);
        graph.SetTime(4);
        using var again = DrawingRenderer.Render(drawing, new SizeD(320, 240), null, graph);
        // One full four-stroke cycle later, back where it began (a pixel on an edge may round the other way).
        Assert.True(before.Bytes.Zip(again.Bytes).Count(p => Math.Abs(p.First - p.Second) > 40) < 60);
    }

    [Fact]
    public void TurningTheViewNeverBreaksThePicture()
    {
        var drawing = DrawingParser.Parse("type: model\nmodel: heart")!;
        var camera = SceneCamera.Start;
        for (var i = 0; i < 6; i++)
        {
            camera = camera.Dragged(140, i % 2 == 0 ? 300 : -700).Zoomed(1.5);
            using var picture = DrawingRenderer.Render(drawing, new SizeD(200, 150), new() { Camera = camera });
            Assert.True(Ink(picture) > 0.02);
        }
    }
}
