using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;

namespace Thambi.Services.Rendering;

/// <summary>
/// One frame of the overlay on one monitor. Everything is in that monitor's logical units;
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
    /// <summary>The pointer to draw (arrow and label); null while the mascot is flying or resting.</summary>
    public PointerScene? Pointer { get; init; }
    public double PointerProgress { get; init; } = 1;
    public IReadOnlyList<ScreenMark> Marks { get; init; } = [];
    /// <summary>Seconds since the status began, for the thinking spinner. Ignored when <see cref="ReduceMotion"/>.</summary>
    public double AnimationTime { get; init; }
    public bool ReduceMotion { get; init; }

    /// <summary>The smallest region that holds everything this frame draws.</summary>
    public static RectD RegionFor(PointD? buddy, PointerScene? pointer, IEnumerable<ScreenMark> marks)
    {
        RectD? region = null;
        void Include(RectD rect) => region = region is { } r ? r.Union(rect) : rect;
        if (buddy is { } b) Include(new RectD(b.X - 40, b.Y - 30, 80, 60)); // the face plus the listening bars
        if (pointer is not null) Include(pointer.Bounds);
        foreach (var mark in marks) Include(MarkBounds(mark));
        return region ?? new RectD(0, 0, 1, 1);
    }

    public static RectD MarkBounds(ScreenMark mark)
    {
        var area = string.IsNullOrEmpty(mark.Label) ? mark.LocalRect : mark.LocalRect.Union(LabelBounds(mark));
        return area.Inflate(mark.Kind == MarkKind.Curve ? 52 : 12);
    }

    internal static RectD LabelBounds(ScreenMark mark)
    {
        if (mark.LabelRect is { } placed) return placed;
        var size = TargetArrowLayout.EstimatedBubbleSize(mark.Label);
        return new RectD(mark.LocalRect.X, mark.LocalRect.Y - size.Height - 8, size.Width, size.Height);
    }

    // Layout runs only when marks change. Prefer an unobstructed spot above the shape,
    // then below or beside it, keeping labels inside this monitor even at high DPI.
    public static IReadOnlyList<ScreenMark> LayoutMarks(IReadOnlyList<ScreenMark> marks, SizeD screen)
    {
        var occupied = marks.Select(m => m.LocalRect.Inflate(5)).ToList();
        var result = new List<ScreenMark>(marks.Count);
        foreach (var mark in marks)
        {
            if (string.IsNullOrEmpty(mark.Label)) { result.Add(mark); continue; }
            var r = mark.LocalRect;
            var size = TargetArrowLayout.EstimatedBubbleSize(mark.Label);
            var width = Math.Min(size.Width, Math.Max(1, screen.Width - 8));
            var height = size.Height;
            RectD Fit(double x, double y) => new(
                Math.Clamp(x, 4, Math.Max(4, screen.Width - width - 4)),
                Math.Clamp(y, 4, Math.Max(4, screen.Height - height - 4)), width, height);
            RectD[] candidates = [
                Fit(r.X, r.Y - height - 8), Fit(r.X, r.Bottom + 10),
                Fit(r.Right + 8, r.Center.Y - height / 2), Fit(r.Left - width - 8, r.Center.Y - height / 2)
            ];
            var best = candidates.MinBy(candidate => occupied.Sum(rect =>
            {
                var overlap = candidate.Intersect(rect);
                return overlap.Width * overlap.Height;
            }));
            result.Add(mark with { LabelRect = best });
            occupied.Add(best.Inflate(4));
        }
        return result;
    }
}

/// <summary>
/// Draws overlay frames with SkiaSharp into a premultiplied BGRA bitmap, which the Windows layer
/// hands to UpdateLayeredWindow as is. Portable, so frames are rendered and checked in tests.
/// Thambi's colour (cool blue) is used for everything it draws; amber is never used here because
/// amber means the person.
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

        foreach (var mark in frame.Marks) DrawMark(canvas, mark, frame.ReduceMotion ? 1 : mark.Progress);
        foreach (var mark in frame.Marks)
            if (!string.IsNullOrEmpty(mark.Label)) DrawLabel(canvas, OverlayFrame.LabelBounds(mark), mark.Label, frame.ReduceMotion ? 1 : Math.Clamp(3 * mark.Progress - 2, 0, 1));
        var progress = frame.ReduceMotion ? 1 : Math.Clamp(frame.PointerProgress, 0, 1);
        if (frame.Pointer is { } pointer)
        {
            var extension = 1 - Math.Pow(1 - Math.Min(1, progress / 0.8), 3);
            if (pointer.FocusRing is { } focus)
            {
                using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f,
                    Color = Cool.WithAlpha((byte)(230 * extension)) };
                canvas.DrawRoundRect(SKRect.Inflate(new SKRect((float)focus.Left, (float)focus.Top, (float)focus.Right, (float)focus.Bottom), 3, 3), 6, 6, ring);
            }
            DrawArrow(canvas, pointer, extension);
        }
        if (frame.Buddy is { } buddy) DrawBuddy(canvas, buddy, frame);
        if (frame.Pointer is { LabelRect: { } labelRect, Label: { } label } && progress > 0.25)
        {
            var opacity = 1 - Math.Pow((1 - progress) / 0.75, 3);
            canvas.Save();
            canvas.Translate(0, (float)(4 * (1 - opacity)));
            DrawLabel(canvas, labelRect, label, opacity);
            canvas.Restore();
        }
        return bitmap;
    }

    private static void DrawArrow(SKCanvas canvas, PointerScene pointer, double extension)
    {
        var tail = new SKPoint((float)pointer.ArrowTail.X, (float)pointer.ArrowTail.Y);
        var tip = Easing.Lerp(pointer.ArrowTail, pointer.ArrowHead, extension);
        var head = new SKPoint((float)tip.X, (float)tip.Y);
        var direction = head - tail;
        var length = direction.Length;
        if (length < 1) return;
        var unit = new SKPoint(direction.X / length, direction.Y / length);
        var normal = new SKPoint(-unit.Y, unit.X);
        var headLength = Math.Min(12, length);
        var headHalfWidth = headLength * 7 / 12;
        var headBase = head - new SKPoint(unit.X * headLength, unit.Y * headLength);

        // A thin dark outline under the blue line keeps it readable on any background.
        using var outline = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 90), StrokeWidth = 5.5f, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        using var line = new SKPaint { IsAntialias = true, Color = Cool, StrokeWidth = 3.5f, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        canvas.DrawLine(tail, headBase, outline);
        canvas.DrawLine(tail, headBase, line);

        using var arrowHead = new SKPath();
        arrowHead.MoveTo(head);
        arrowHead.LineTo(headBase + new SKPoint(normal.X * headHalfWidth, normal.Y * headHalfWidth));
        arrowHead.LineTo(headBase - new SKPoint(normal.X * headHalfWidth, normal.Y * headHalfWidth));
        arrowHead.Close();
        using var fill = new SKPaint { IsAntialias = true, Color = Cool, Style = SKPaintStyle.Fill };
        using var headOutline = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 90), Style = SKPaintStyle.Stroke, StrokeWidth = 2, StrokeJoin = SKStrokeJoin.Round };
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
        MascotArt.Draw(canvas, head, Cool, SKColors.White, eyeScale, glance);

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

    private static void DrawLabel(SKCanvas canvas, RectD rect, string label, double opacity = 1)
    {
        var bubble = new SKRect((float)rect.Left, (float)rect.Top, (float)rect.Right, (float)rect.Bottom);
        using var background = new SKPaint { IsAntialias = true, Color = LabelBackground.WithAlpha((byte)(LabelBackground.Alpha * opacity)), Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(bubble, 8, 8, background);
        using var font = new SKFont(SKTypeface.Default, 11.5f) { Edging = SKFontEdging.Antialias };
        using var text = new SKPaint { IsAntialias = true, Color = LabelText.WithAlpha((byte)(255 * opacity)) };
        var shown = Ellipsized(label, font, bubble.Width - 16);
        var width = font.MeasureText(shown);
        var metrics = font.Metrics;
        var baseline = bubble.MidY - (metrics.Ascent + metrics.Descent) / 2;
        canvas.DrawText(shown, bubble.MidX - width / 2, baseline, SKTextAlign.Left, font, text);
    }

    internal static void DrawMark(SKCanvas canvas, ScreenMark mark, double progress, SKColor? color = null)
    {
        if (progress <= 0) return;
        var ink = color ?? Cool;
        var rect = new SKRect((float)mark.LocalRect.Left, (float)mark.LocalRect.Top, (float)mark.LocalRect.Right, (float)mark.LocalRect.Bottom);
        using var outline = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 80), Style = SKPaintStyle.Stroke, StrokeWidth = 5, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var stroke = new SKPaint { IsAntialias = true, Color = ink, Style = SKPaintStyle.Stroke, StrokeWidth = 3, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var tint = new SKPaint { IsAntialias = true, Color = ink.WithAlpha((byte)(28 * progress)) };
        using var path = new SKPath();
        var connector = false;
        switch (mark.Kind)
        {
            case MarkKind.Highlight:
                tint.Color = ink.WithAlpha(65);
                rect.Right = rect.Left + rect.Width * (float)progress;
                canvas.DrawRoundRect(rect, 3, 3, tint);
                return;
            case MarkKind.Box:
                path.AddRoundRect(SKRect.Inflate(rect, 3, 3), 6, 6);
                canvas.DrawPath(path, tint);
                break;
            case MarkKind.Circle:
                path.AddOval(rect);
                canvas.DrawPath(path, tint);
                break;
            case MarkKind.Underline:
                path.MoveTo(rect.Left, rect.Bottom + 3);
                path.LineTo(rect.Right, rect.Bottom + 3);
                break;
            case MarkKind.Bracket:
                path.MoveTo(rect.Left + 7, rect.Top);
                path.LineTo(rect.Left - 3, rect.Top);
                path.LineTo(rect.Left - 3, rect.Bottom);
                path.LineTo(rect.Left + 7, rect.Bottom);
                break;
            default:
                connector = true;
                var start = mark.Start ?? new PointD(rect.Left, rect.Top);
                var end = mark.End ?? new PointD(rect.Right, rect.Bottom);
                path.MoveTo((float)start.X, (float)start.Y);
                if (mark.Kind == MarkKind.Curve)
                {
                    var mid = Easing.Lerp(start, end, 0.5);
                    var bend = Math.Min(0.32, 80 / Math.Max(1, start.DistanceTo(end)));
                    path.QuadTo((float)(mid.X + (end.Y - start.Y) * bend), (float)(mid.Y - (end.X - start.X) * bend), (float)end.X, (float)end.Y);
                }
                else path.LineTo((float)end.X, (float)end.Y);
                break;
        }
        using var measure = new SKPathMeasure(path);
        using var partial = new SKPath();
        var distance = measure.Length * (float)progress;
        if (distance <= 0) return;
        if (progress < 1) measure.GetSegment(0, distance, partial, true);
        var visible = progress < 1 ? partial : path;
        using var dash = mark.Kind == MarkKind.Dashed ? SKPathEffect.CreateDash([2, 8], 0) : null;
        outline.PathEffect = stroke.PathEffect = dash;
        canvas.DrawPath(visible, outline);
        canvas.DrawPath(visible, stroke);
        if (!connector) return;
        outline.PathEffect = stroke.PathEffect = null;
        void Head(float position, float direction)
        {
            if (!measure.GetPositionAndTangent(position, out var tip, out var axis)) return;
            var size = Math.Min(11, distance * 0.35f) * direction;
            var dx = axis.X * size;
            var dy = axis.Y * size;
            using var cap = new SKPath();
            cap.MoveTo(tip.X - dx + dy * 0.55f, tip.Y - dy - dx * 0.55f);
            cap.LineTo(tip);
            cap.LineTo(tip.X - dx - dy * 0.55f, tip.Y - dy + dx * 0.55f);
            canvas.DrawPath(cap, outline);
            canvas.DrawPath(cap, stroke);
        }
        Head(distance, 1);
        if (mark.Kind == MarkKind.Compare) Head(0, -1);
    }

    private static string Ellipsized(string text, SKFont font, float maximumWidth)
    {
        if (font.MeasureText(text) <= maximumWidth) return text;
        var starts = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        var low = 0;
        var high = starts.Length;
        while (low + 1 < high)
        {
            var mid = (low + high) / 2;
            if (font.MeasureText(text[..starts[mid]] + "…") <= maximumWidth) low = mid;
            else high = mid;
        }
        return low == 0 ? "…" : text[..starts[low]].TrimEnd() + "…";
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
