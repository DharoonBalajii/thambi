using SkiaSharp;
using Thambi.Services.Rendering;

namespace Thambi.Services.Tests;

/// <summary>Set THAMBI_RENDER_DIR to a folder to save each formula for a look by eye.</summary>
public class MathRendererTests
{
    private static MathPicture Picture(string latex, string name, MathRenderer.Options? options = null)
    {
        var picture = MathRenderer.Render(latex, options);
        Assert.NotNull(picture);
        if (Environment.GetEnvironmentVariable("THAMBI_RENDER_DIR") is { Length: > 0 } folder)
            File.WriteAllBytes(Path.Combine(folder, "math-" + name + ".png"), picture.Png);
        return picture;
    }

    /// <summary>The rows and columns that hold ink, in pixels.</summary>
    private static (int Left, int Top, int Right, int Bottom) Ink(SKBitmap bitmap)
    {
        int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha < 40) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        }
        return (left, top, right, bottom);
    }

    [Theory]
    [InlineData(@"\frac{-b \pm \sqrt{b^2-4ac}}{2a}", "quadratic")]
    [InlineData(@"\sum_{i=1}^{n} i = \frac{n(n+1)}{2}", "sum")]
    [InlineData(@"\int_0^1 x^2 \, dx", "integral")]
    [InlineData(@"\begin{pmatrix} a & b \\ c & d \end{pmatrix}", "matrix")]
    [InlineData(@"f(x) = \begin{cases} x & x > 0 \\ -x & x \le 0 \end{cases}", "cases")]
    [InlineData(@"\sqrt[3]{\frac{x}{y}}", "root")]
    [InlineData(@"\vec{F} = m\vec{a}, \hat{x}, \bar{y}, \dot{z}, \ddot{z}, \tilde{n}", "accents")]
    [InlineData(@"f'(x) = \lim_{h \to 0} \frac{f(x+h)-f(x)}{h}", "limit")]
    [InlineData(@"\left\{ \left[ \left( \binom{n}{k} \right) \right] \right\}", "brackets")]
    public void NothingIsCutOff(string latex, string name)
    {
        foreach (var scale in new[] { 1.0, 1.5, 2.0 })
        {
            using var bitmap = SKBitmap.Decode(Picture(latex, $"{name}-{scale * 100:0}", new() { Scale = scale }).Png);
            var ink = Ink(bitmap);
            Assert.True(ink.Right > ink.Left && ink.Bottom > ink.Top);
            // Ink on the outermost line of pixels would mean that something reaches over the edge.
            Assert.True(ink.Left > 0 && ink.Top > 0 && ink.Right < bitmap.Width - 1 && ink.Bottom < bitmap.Height - 1, $"{name} at {scale}: {ink} in {bitmap.Width} x {bitmap.Height}");
        }
    }

    [Fact]
    public void TheMeasuresFitThePicture()
    {
        var once = Picture("E = mc^2", "energy");
        var twice = Picture("E = mc^2", "energy-2x", new() { Scale = 2 });
        using var small = SKBitmap.Decode(once.Png);
        using var large = SKBitmap.Decode(twice.Png);
        Assert.Equal(once.Width, small.Width);
        Assert.Equal(once.Height, small.Height);
        Assert.Equal(twice.Width * 2, large.Width);
        Assert.Equal(twice.Height * 2, large.Height);
        // The same size on the page, with more pixels in it.
        Assert.InRange(twice.Width, once.Width - 1, once.Width + 1);
        Assert.InRange(twice.Baseline, once.Baseline - 1, once.Baseline + 1);
        Assert.Equal("E = mc²", once.Readable);
    }

    [Fact]
    public void LettersStandOnTheBaseline()
    {
        // A capital letter has nothing under its line, so its ink ends there.
        foreach (var latex in new[] { @"\mathrm{H}", @"\mathrm{H} = \frac{1}{2}" })
        {
            var picture = Picture(latex, "baseline", new() { Scale = 4 });
            using var bitmap = SKBitmap.Decode(picture.Png);
            var bottom = 0;
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < 4 * 10; x++) // only the H, which is at the left edge
                    if (bitmap.GetPixel(x, y).Alpha > 127) bottom = y;
            Assert.InRange((bottom + 1) / 4.0, picture.Baseline - 0.6, picture.Baseline + 0.6);
        }
    }

    [Fact]
    public void TallerThingsMakeTallerPictures()
    {
        double Height(string latex) => Picture(latex, "height").Height;
        Assert.True(Height(@"\frac{a}{b}") > Height("a") + 8);
        Assert.True(Height(@"\begin{pmatrix} a \\ b \\ c \end{pmatrix}") > Height(@"\begin{pmatrix} a \\ b \end{pmatrix}") + 8);
        Assert.True(Picture("a", "size", new() { Size = 34 }).Height > Height("a") * 1.4);
    }

    [Fact]
    public void AMinusThatBelongsToANumberStandsCloser()
    {
        double Width(string latex) => Picture(latex, "minus", new() { Size = 100 }).Width;
        // "a − b" has space on both sides of the sign (18 each at this size), "−b" has none. A picture has 12 free at each side.
        var space = Width("a-b") - Width("a") - (Width("-b") - 24);
        Assert.InRange(space, 33, 39);
    }

    [Fact]
    public void TheInkFollowsTheThemeOrTheAskedColour()
    {
        static SKColor Strongest(MathPicture picture)
        {
            using var bitmap = SKBitmap.Decode(picture.Png);
            return bitmap.Pixels.MaxBy(pixel => pixel.Alpha);
        }
        var dark = Strongest(Picture("H", "dark"));
        var light = Strongest(Picture("H", "light", new() { IsDark = false }));
        Assert.True(dark.Red > 200 && light.Red < 60);
        var asked = Strongest(Picture("H", "asked", new() { Ink = (255, 255, 0) }));
        Assert.True(asked.Red > 240 && asked.Green > 240 && asked.Blue < 15);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"\displaystyle")]
    [InlineData(@"\text{வேகம்} = v")] // joined letters are Windows' own work
    [InlineData(@"\text{गति}")]
    public void ThereIsNoPictureWhenThereIsNothingItCanDraw(string latex) => Assert.Null(MathRenderer.Render(latex));

    [Fact]
    public void ADamagedFormulaNeverThrowsOrGrowsWithoutEnd()
    {
        foreach (var latex in new[] { @"\frac{", @"\left(", @"x^", "}}}{{{", @"\begin{pmatrix}", @"\sqrt[", string.Concat(Enumerable.Repeat(@"\frac{1}{", 400)) })
            _ = MathRenderer.Render(latex);
        Assert.Null(MathRenderer.Render(new string('W', 20_000)));
        Assert.Null(MathRenderer.Render(string.Join(' ', Enumerable.Repeat("x+y", 4_000)), new() { Scale = 8, Size = 120 }));
    }
}
