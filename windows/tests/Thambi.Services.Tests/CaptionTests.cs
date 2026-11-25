using Thambi.Services.Rendering;

namespace Thambi.Services.Tests;

public class CaptionTests
{
    [Fact]
    public void Wraps_AndStopsAtSixLines()
    {
        Assert.Equal(["aa bb", "cc"], CaptionRenderer.Wrap("aa bb cc", 5, t => t.Length));
        Assert.Equal(["a-very-long-word", "b"], CaptionRenderer.Wrap("a-very-long-word b", 5, t => t.Length));
        var many = CaptionRenderer.Wrap(string.Join(' ', Enumerable.Repeat("word", 40)), 5, t => t.Length);
        Assert.Equal(6, many.Count);
        Assert.EndsWith("…", many[^1]);
    }

    [Fact]
    public void IndicScripts_AreDrawnByWindows()
    {
        Assert.True(CaptionRenderer.NeedsShaping("प्रकाश"));
        Assert.True(CaptionRenderer.NeedsShaping("the word ஒளி"));
        Assert.False(CaptionRenderer.NeedsShaping("E = mc², θ ≤ π"));
    }

    [Theory]
    [InlineData("Plants make their own food.")]
    [InlineData("प्रकाश संश्लेषण means making food with light. ஒளிச்சேர்க்கை is the Tamil word, and this sentence is long enough to need a second line on screen.")]
    public void Draws(string caption)
    {
        using var bitmap = CaptionRenderer.Render(caption, 1440, 2);
        Assert.InRange(bitmap.Width, 100, (int)((CaptionRenderer.MaximumWidth + 45) * 2));
        var white = 0;
        for (var y = 0; y < bitmap.Height; y += 2)
            for (var x = 0; x < bitmap.Width; x += 2)
                if (bitmap.GetPixel(x, y).Red > 200) white++;
        Assert.True(white > 50);
        Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
        if (Environment.GetEnvironmentVariable("THAMBI_RENDER_DIR") is { Length: > 0 } folder)
        {
            using var data = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(folder, $"caption-{caption.Length}.png"), data.ToArray());
        }
    }
}
