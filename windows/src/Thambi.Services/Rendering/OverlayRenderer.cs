using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Pointing;

namespace Thambi.Services.Rendering;

/// <summary>
/// One frame of the buddy and his pointer on one monitor. Marks are drawn by <see cref="MarkPainter"/>,
/// each in a window of its own. Everything is in that monitor's logical units;
/// <see cref="Region"/> is the part of the monitor the frame covers (the overlay window is only
/// as big as what it draws, so a frame is usually a few hundred pixels across, not the screen).
/// </summary>
public sealed record OverlayFrame
{
    public required RectD Region { get; init; }
    public double Scale { get; init; } = 1;
    public PointD? Buddy { get; init; }
    public BuddyStatus Status { get; init; } = BuddyStatus.Idle;
    public double ListeningLevel { get; init; }
    /// <summary>The student has switched off "Thambi can see my screen": whatever the buddy is doing, it
    /// does with its eyes closed.</summary>
    public bool EyesClosed { get; init; }
    /// <summary>The pointer to draw (arrow and label); null while the mascot is flying or resting.</summary>
    public PointerScene? Pointer { get; init; }
    /// <summary>Seconds since the buddy landed. The arrow draws itself, bobs twice toward the target, and is
    /// then perfectly still.</summary>
    public double PointerTime { get; init; } = double.PositiveInfinity;
    /// <summary>Seconds since the status began, for the thinking spinner. Ignored when <see cref="ReduceMotion"/>.</summary>
    public double AnimationTime { get; init; }
    public bool ReduceMotion { get; init; }

    /// <summary>The shaft, then the head.</summary>
    public const double PointerIsDrawnAfter = MarkMotion.Slow + MarkMotion.Quick;

    /// <summary>True when the arrow does not move any more, so nothing has to be redrawn.</summary>
    public static bool PointerIsStill(double time, bool reduceMotion) => reduceMotion || MarkMotion.PointerIsSettled(time - PointerIsDrawnAfter, reduceMotion);

    /// <summary>The smallest region that holds everything this frame draws.</summary>
    public static RectD RegionFor(PointD? buddy, PointerScene? pointer)
    {
        RectD? region = null;
        void Include(RectD rect) => region = region is { } r ? r.Union(rect) : rect;
        if (buddy is { } b) Include(new RectD(b.X - 40, b.Y - 30, 80, 60)); // the face plus the listening bars
        if (pointer is not null) Include(pointer.Bounds);
        return region ?? new RectD(0, 0, 1, 1);
    }
}

/// <summary>
/// Draws overlay frames with SkiaSharp into a premultiplied BGRA bitmap, which the Windows layer
/// hands to UpdateLayeredWindow as is. Portable, so frames are rendered and checked in tests.
/// Thambi's own colour (cool blue) is used for the buddy and his arrow. What he marks is yellow
/// (<see cref="Thambi.Core.Marks.MarkPalette"/>); amber is never used here because amber means the person.
/// </summary>
public static class OverlayRenderer
{
    private static readonly SKColor Cool = Parse(DesignTokens.OverlayCursorBlue);
    private static readonly SKColor LabelBackground = Parse(DesignTokens.OverlayLabelBackground).WithAlpha(235);
    private static readonly SKColor LabelText = Parse(DesignTokens.OverlayLabelText);

    private static SKColor Parse(string hex)
    {
        var (r, g, b) = DesignTokens.Rgb(hex);
        return new SKColor(r, g, b);
    }

    public static SKBitmap Render(OverlayFrame frame)
    {
        var width = Math.Max(1, (int)Math.Ceiling(frame.Region.Width * frame.Scale));
        var height = Math.Max(1, (int)Math.Ceiling(frame.Region.Height * frame.Scale));
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale((float)frame.Scale);
        canvas.Translate((float)-frame.Region.X, (float)-frame.Region.Y);

        if (frame.Pointer is { } pointer) DrawArrow(canvas, pointer, frame.ReduceMotion ? double.PositiveInfinity : frame.PointerTime);
        if (frame.Buddy is { } buddy) DrawBuddy(canvas, buddy, frame);
        if (frame.Pointer is { LabelRect: { } labelRect, Label: { } label }) DrawLabel(canvas, labelRect, label);
        return bitmap;
    }

    /// <param name="time">Seconds since he landed.</param>
    private static void DrawArrow(SKCanvas canvas, PointerScene pointer, double time)
    {
        var tail = new SKPoint((float)pointer.ArrowTail.X, (float)pointer.ArrowTail.Y);
        var head = new SKPoint((float)pointer.ArrowHead.X, (float)pointer.ArrowHead.Y);
        var direction = head - tail;
        var length = direction.Length;
        if (length < 1) return;
        var unit = new SKPoint(direction.X / length, direction.Y / length);
        var bob = (float)MarkMotion.PointerBob(time - OverlayFrame.PointerIsDrawnAfter, reduceMotion: false);
        tail += new SKPoint(unit.X * bob, unit.Y * bob);
        head += new SKPoint(unit.X * bob, unit.Y * bob);
        var normal = new SKPoint(-unit.Y, unit.X);
        const float headLength = 12, headHalfWidth = 7;
        var headBase = head - new SKPoint(unit.X * headLength, unit.Y * headLength);

        // A thin dark outline under the blue line keeps it readable on any background.
        using var outline = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 90), StrokeWidth = 5.5f, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        using var line = new SKPaint { IsAntialias = true, Color = Cool, StrokeWidth = 3.5f, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        var part = (float)MarkMotion.Out(time / MarkMotion.Slow);
        if (part <= 0) return;
        var end = tail + new SKPoint((headBase.X - tail.X) * part, (headBase.Y - tail.Y) * part);
        canvas.DrawLine(tail, end, outline);
        canvas.DrawLine(tail, end, line);

        // The head comes when the shaft is there.
        var opacity = MarkMotion.Out((time - MarkMotion.Slow) / MarkMotion.Quick);
        if (opacity <= 0) return;

        using var arrowHead = new SKPath();
        arrowHead.MoveTo(head);
        arrowHead.LineTo(headBase + new SKPoint(normal.X * headHalfWidth, normal.Y * headHalfWidth));
        arrowHead.LineTo(headBase - new SKPoint(normal.X * headHalfWidth, normal.Y * headHalfWidth));
        arrowHead.Close();
        using var fill = new SKPaint { IsAntialias = true, Color = Cool.WithAlpha((byte)Math.Round(255 * opacity)), Style = SKPaintStyle.Fill };
        using var headOutline = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)Math.Round(90 * opacity)), Style = SKPaintStyle.Stroke, StrokeWidth = 2, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawPath(arrowHead, headOutline);
        canvas.DrawPath(arrowHead, fill);
    }

    private static void DrawBuddy(SKCanvas canvas, PointD buddy, OverlayFrame frame)
    {
        const float size = (float)PointerScene.BuddySize;
        var head = new SKRect((float)buddy.X - size / 2, (float)buddy.Y - size / 2, (float)buddy.X + size / 2, (float)buddy.Y + size / 2);
        using (var shadow = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 70), ImageFilter = SKImageFilter.CreateBlur(3, 3) })
        using (var shadowPath = MascotArt.HeadPath(new SKRect(head.Left, head.Top + 1.5f, head.Right, head.Bottom + 1.5f)))
            canvas.DrawPath(shadowPath, shadow);

        var eyeScale = frame.Status == BuddyStatus.Listening ? 1.15f : 1f;
        var glance = frame.Status == BuddyStatus.Thinking && !frame.ReduceMotion ? (float)(Math.Sin(frame.AnimationTime * 3) * 0.06) : 0f;
        MascotArt.Draw(canvas, head, Cool, SKColors.White, eyeScale, glance, frame.EyesClosed);

        switch (frame.Status)
        {
            case BuddyStatus.Listening:
                DrawListeningBars(canvas, head, frame.ListeningLevel);
                break;
            case BuddyStatus.Thinking:
                DrawThinking(canvas, head, frame.ReduceMotion ? 0 : frame.AnimationTime);
                break;
        }
    }

    /// <summary>Three bars to the right of the face whose height follows the voice's loudness.</summary>
    private static void DrawListeningBars(SKCanvas canvas, SKRect head, double level)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = Cool, Style = SKPaintStyle.Fill };
        var loudness = (float)Math.Clamp(level * 6, 0.15, 1);
        float[] shape = [0.6f, 1f, 0.75f];
        for (var i = 0; i < shape.Length; i++)
        {
            var barHeight = Math.Max(4, head.Height * shape[i] * loudness);
            var x = head.Right + 6 + i * 6;
            var rect = new SKRect(x, head.MidY - barHeight / 2, x + 3.5f, head.MidY + barHeight / 2);
            canvas.DrawRoundRect(rect, 1.75f, 1.75f, paint);
        }
    }

    /// <summary>A small arc turning beside the face. Still (a quarter arc) under reduce-motion.</summary>
    private static void DrawThinking(SKCanvas canvas, SKRect head, double time)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = Cool, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f, StrokeCap = SKStrokeCap.Round };
        var center = new SKPoint(head.Right + 12, head.MidY);
        var oval = new SKRect(center.X - 6, center.Y - 6, center.X + 6, center.Y + 6);
        using var arc = new SKPath();
        arc.AddArc(oval, (float)(time * 360 % 360), 270);
        canvas.DrawPath(arc, paint);
    }

    private static void DrawLabel(SKCanvas canvas, RectD rect, string label)
    {
        var bubble = new SKRect((float)rect.Left, (float)rect.Top, (float)rect.Right, (float)rect.Bottom);
        using var background = new SKPaint { IsAntialias = true, Color = LabelBackground, Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(bubble, 8, 8, background);
        using var font = new SKFont(SKTypeface.Default, 11.5f) { Edging = SKFontEdging.Antialias };
        using var text = new SKPaint { IsAntialias = true, Color = LabelText };
        var shown = Ellipsized(label, font, bubble.Width - 16);
        var width = font.MeasureText(shown);
        var metrics = font.Metrics;
        var baseline = bubble.MidY - (metrics.Ascent + metrics.Descent) / 2;
        canvas.DrawText(shown, bubble.MidX - width / 2, baseline, SKTextAlign.Left, font, text);
    }

    private static string Ellipsized(string text, SKFont font, float maximumWidth)
    {
        if (font.MeasureText(text) <= maximumWidth) return text;
        for (var length = text.Length - 1; length > 1; length--)
        {
            var candidate = text[..length].TrimEnd() + "…";
            if (font.MeasureText(candidate) <= maximumWidth) return candidate;
        }
        return "…";
    }
}

/// <summary>Builds the busy-areas map from a JPEG screenshot (the Mac's ScreenBusynessMap(imageData:)).</summary>
public sealed class SkiaBusynessMapBuilder : IBusynessMapBuilder
{
    /// <summary>The working copy is no wider than 1280 px: the size the model sees anyway.</summary>
    public const int MaximumWorkingWidth = 1280;

    public ScreenBusynessMap? Build(ScreenCapture capture)
    {
        SKBitmap? decodedOrNull;
        // SkiaSharp 3 throws (rather than returning null) when no codec recognises the bytes.
        try { decodedOrNull = SKBitmap.Decode(capture.ImageData); }
        catch (ArgumentException) { return null; }
        using var decoded = decodedOrNull;
        if (decoded is null || decoded.Width < 3 || decoded.Height < 3) return null;
        var width = Math.Min(decoded.Width, MaximumWorkingWidth);
        var height = Math.Max(1, (int)Math.Round((double)decoded.Height * width / decoded.Width));
        using var scaled = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(scaled))
        using (var image = SKImage.FromBitmap(decoded))
        {
            canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        var rgba = scaled.GetPixelSpan();
        var gray = new byte[width * height];
        for (var i = 0; i < gray.Length; i++)
        {
            var offset = i * 4;
            // Rec. 601 luma, integer maths.
            gray[i] = (byte)((rgba[offset] * 77 + rgba[offset + 1] * 150 + rgba[offset + 2] * 29) >> 8);
        }
        return ScreenBusynessMap.FromGrayscale(gray, width, height, capture.LogicalSize);
    }
}
