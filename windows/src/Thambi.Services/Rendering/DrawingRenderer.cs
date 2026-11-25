using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Drawing;

namespace Thambi.Services.Rendering;

/// <summary>
/// A drawing as a picture: flow charts, message sequences, plots and 3D scenes, in the app's own
/// colours. Portable, so every kind is rendered and looked at in tests; the window only shows the
/// result and asks for another when it is dragged or a part is added.
/// </summary>
public static class DrawingRenderer
{
    public sealed record Options
    {
        public bool IsDark { get; init; } = true;
        public double Scale { get; init; } = 1;
        /// <summary>Null shows everything; a number shows that many parts.</summary>
        public int? PartsShown { get; init; }
        public SceneCamera Camera { get; init; } = SceneCamera.Start;
    }

    private const double ActorWidth = 112, ColumnSpacing = 170, HeaderHeight = 44, RowHeight = 40, SequenceMargin = 14;

    public static SizeD NaturalSize(DrawingContent content)
    {
        switch (content)
        {
            case FlowContent flow:
                var layout = FlowLayout.Of(flow);
                return new SizeD(Math.Max(layout.Width, 120), Math.Max(layout.Height, 80));
            case SequenceContent sequence:
                return new SizeD(SequenceMargin * 2 + ActorWidth + ColumnSpacing * Math.Max(0, sequence.Actors.Count - 1), HeaderHeight + RowHeight * sequence.Events.Count + 22);
            case PlotContent:
                return new SizeD(480, 320);
            default:
                return new SizeD(480, 360);
        }
    }

    /// <summary>The drawing fitted into a picture of this size (in logical units), never enlarged far past its natural size.</summary>
    public static SKBitmap Render(DrawingDescription drawing, SizeD size, Options? options = null, SceneGraph? graph = null)
    {
        options ??= new Options();
        int width = Math.Max(1, (int)Math.Round(size.Width * options.Scale)), height = Math.Max(1, (int)Math.Round(size.Height * options.Scale));
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var pen = new Pen(bitmap, options.IsDark);
        pen.Canvas.Clear(pen.Color(DesignTokens.Background));
        if (drawing.Content is SceneContent or ModelContent or MeshContent)
        {
            DrawScene(pen, bitmap, drawing.Content, options, graph);
            return bitmap;
        }
        var natural = NaturalSize(drawing.Content);
        var fit = Math.Min(1.4, Math.Min(size.Width / natural.Width, size.Height / natural.Height));
        pen.Canvas.Translate((float)((size.Width - natural.Width * fit) / 2 * options.Scale), (float)((size.Height - natural.Height * fit) / 2 * options.Scale));
        pen.Canvas.Scale((float)(fit * options.Scale));
        var parts = options.PartsShown ?? int.MaxValue;
        switch (drawing.Content)
        {
            case FlowContent flow: DrawFlow(pen, flow, parts); break;
            case SequenceContent sequence: DrawSequence(pen, sequence, parts); break;
            case PlotContent plot: DrawPlot(pen, plot, parts, drawing.StepCount - 1, natural); break;
        }
        return bitmap;
    }

    public static byte[] Png(DrawingDescription drawing, SizeD size, Options? options = null)
    {
        using var bitmap = Render(drawing, size, options);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // ---------------------------------------------------------------- shared pieces

    private sealed class Pen : IDisposable
    {
        private static readonly SKTypeface Regular = Face(SKFontStyleWeight.Normal), Strong = Face(SKFontStyleWeight.SemiBold);
        private static readonly SKTypeface Measured = SKTypeface.FromFamilyName("Cascadia Mono") is { FamilyName: "Cascadia Mono" } mono ? mono : SKTypeface.FromFamilyName("Consolas") ?? SKTypeface.Default;
        private readonly bool _isDark;

        public Pen(SKBitmap bitmap, bool isDark)
        {
            Canvas = new SKCanvas(bitmap);
            _isDark = isDark;
        }

        public SKCanvas Canvas { get; }

        private static SKTypeface Face(SKFontStyleWeight weight) =>
            SKTypeface.FromFamilyName("Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;

        public SKColor Color(DesignTokens.ThemedColor color)
        {
            var (r, g, b) = DesignTokens.Rgb(_isDark ? color.Dark : color.Light);
            return new SKColor(r, g, b);
        }

        public void Fill(SKPath path, DesignTokens.ThemedColor color)
        {
            using var paint = new SKPaint { IsAntialias = true, Color = Color(color) };
            Canvas.DrawPath(path, paint);
        }

        public void Stroke(SKPath path, DesignTokens.ThemedColor color, double width, bool dashed = false)
        {
            using var dash = dashed ? SKPathEffect.CreateDash([4, 4], 0) : null;
            using var paint = new SKPaint { IsAntialias = true, Color = Color(color), Style = SKPaintStyle.Stroke, StrokeWidth = (float)width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, PathEffect = dash };
            Canvas.DrawPath(path, paint);
        }

        public void Line(PointD from, PointD to, DesignTokens.ThemedColor color, double width, bool dashed = false)
        {
            using var path = new SKPath();
            path.MoveTo(At(from));
            path.LineTo(At(to));
            Stroke(path, color, width, dashed);
        }

        public void RoundRect(RectD rect, double radius, DesignTokens.ThemedColor fill, DesignTokens.ThemedColor? stroke = null)
        {
            using var path = new SKPath();
            path.AddRoundRect(new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height)), (float)radius, (float)radius);
            Fill(path, fill);
            if (stroke is { } line) Stroke(path, line, 1.5);
        }

        public SKFont Font(double size, bool strong = false, bool measured = false) => new(measured ? Measured : strong ? Strong : Regular, (float)size) { Subpixel = true, Edging = SKFontEdging.Antialias };

        public SizeD Measure(string text, double size, bool strong = false)
        {
            using var font = Font(size, strong);
            return new SizeD(font.MeasureText(text), size * 1.3);
        }

        /// <summary>Text centred on a point (or starting or ending at it).</summary>
        public void Text(string text, PointD at, double size, DesignTokens.ThemedColor color, SKTextAlign align = SKTextAlign.Center, bool strong = false, bool measured = false, bool halo = false)
        {
            using var font = Font(size, strong, measured);
            var y = (float)(at.Y - (font.Metrics.Ascent + font.Metrics.Descent) / 2);
            if (halo)
            {
                using var outline = new SKPaint { IsAntialias = true, Color = Color(DesignTokens.Background).WithAlpha(210), Style = SKPaintStyle.Stroke, StrokeWidth = (float)(size * 0.28), StrokeJoin = SKStrokeJoin.Round };
                Canvas.DrawText(text, (float)at.X, y, align, font, outline);
            }
            using var paint = new SKPaint { IsAntialias = true, Color = Color(color) };
            Canvas.DrawText(text, (float)at.X, y, align, font, paint);
        }

        public void ArrowHead(PointD tip, PointD origin, DesignTokens.ThemedColor color, double length = 9)
        {
            var angle = Math.Atan2(tip.Y - origin.Y, tip.X - origin.X);
            using var path = new SKPath();
            path.MoveTo(At(tip));
            path.LineTo(At(new PointD(tip.X - length * Math.Cos(angle - 0.42), tip.Y - length * Math.Sin(angle - 0.42))));
            path.LineTo(At(new PointD(tip.X - length * Math.Cos(angle + 0.42), tip.Y - length * Math.Sin(angle + 0.42))));
            path.Close();
            Fill(path, color);
        }

        /// <summary>A small label on a solid chip, so it stays readable where it crosses a line. The whole label stays inside the picture.</summary>
        public void Chip(string text, PointD at, double canvasWidth)
        {
            if (text.Length == 0) return;
            var size = Measure(text, 11);
            var half = size.Width / 2 + 7;
            var x = Math.Min(Math.Max(at.X, half), Math.Max(half, canvasWidth - half));
            RoundRect(new RectD(x - size.Width / 2 - 5, at.Y - size.Height / 2 - 2, size.Width + 10, size.Height + 4), 4, DesignTokens.Background);
            Text(text, new PointD(x, at.Y), 11, DesignTokens.TextSecondary);
        }

        public static SKPoint At(PointD p) => new((float)p.X, (float)p.Y);

        public void Dispose() => Canvas.Dispose();
    }

    // ---------------------------------------------------------------- flow chart

    private static PointD Middle(RectD r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>Where the line from a box's centre toward a point leaves the box.</summary>
    private static PointD BorderPoint(RectD rect, PointD target)
    {
        var center = Middle(rect);
        double dx = target.X - center.X, dy = target.Y - center.Y;
        if (dx == 0 && dy == 0) return center;
        var scale = Math.Min(dx == 0 ? double.PositiveInfinity : rect.Width / 2 / Math.Abs(dx), dy == 0 ? double.PositiveInfinity : rect.Height / 2 / Math.Abs(dy));
        return new PointD(center.X + dx * scale, center.Y + dy * scale);
    }

    private static void DrawFlow(Pen pen, FlowContent flow, int parts)
    {
        var layout = FlowLayout.Of(flow);
        var pairs = flow.Edges.Select(e => (e.From, e.To)).ToHashSet();
        foreach (var edge in flow.Edges)
        {
            if (DrawingParser.EffectiveStep(edge, flow) >= parts || !layout.Frames.TryGetValue(edge.From, out var from) || !layout.Frames.TryGetValue(edge.To, out var to)) continue;
            PointD start, end;
            if (layout.BackwardEdges.Contains((edge.From, edge.To)))
            {
                // Loop back around the nearer outside edge of the chart.
                PointD first, second;
                if (flow.IsHorizontal)
                {
                    var far = Middle(from).Y + Middle(to).Y > layout.Height;
                    start = new PointD(Middle(from).X, far ? from.Y + from.Height : from.Y);
                    end = new PointD(Middle(to).X, far ? to.Y + to.Height : to.Y);
                    var edgeY = far ? layout.Height - 10 : 10;
                    (first, second) = (new PointD(start.X, edgeY), new PointD(end.X, edgeY));
                }
                else
                {
                    var far = Middle(from).X + Middle(to).X > layout.Width;
                    start = new PointD(far ? from.X + from.Width : from.X, Middle(from).Y);
                    end = new PointD(far ? to.X + to.Width : to.X, Middle(to).Y);
                    var edgeX = far ? layout.Width - 10 : 10;
                    (first, second) = (new PointD(edgeX, start.Y), new PointD(edgeX, end.Y));
                }
                using var curve = new SKPath();
                curve.MoveTo(Pen.At(start));
                curve.CubicTo(Pen.At(first), Pen.At(second), Pen.At(end));
                pen.Stroke(curve, DesignTokens.TextTertiary, 1.5);
                if (edge.HasArrow) pen.ArrowHead(end, second, DesignTokens.TextTertiary);
                pen.Chip(edge.Label, new PointD((first.X + second.X) / 2 * 0.75 + (start.X + end.X) / 2 * 0.25, (first.Y + second.Y) / 2 * 0.75 + (start.Y + end.Y) / 2 * 0.25), layout.Width);
                continue;
            }
            start = BorderPoint(from, Middle(to));
            end = BorderPoint(to, Middle(from));
            if (pairs.Contains((edge.To, edge.From)))
            {
                // Two arrows between the same pair, one each way, are drawn side by side.
                var angle = Math.Atan2(end.Y - start.Y, end.X - start.X) + Math.PI / 2;
                double ox = 9 * Math.Cos(angle), oy = 9 * Math.Sin(angle);
                (start, end) = (new PointD(start.X + ox, start.Y + oy), new PointD(end.X + ox, end.Y + oy));
            }
            pen.Line(start, end, DesignTokens.TextTertiary, 1.5);
            if (edge.HasArrow) pen.ArrowHead(end, start, DesignTokens.TextTertiary);
            pen.Chip(edge.Label, new PointD((start.X + end.X) / 2, (start.Y + end.Y) / 2), layout.Width);
        }
        foreach (var node in flow.Nodes)
        {
            if (node.Step >= parts || !layout.Frames.TryGetValue(node.Id, out var rect)) continue;
            var fill = node.IsHighlighted ? DesignTokens.AccentSubtle : DesignTokens.Surface2;
            var stroke = node.IsHighlighted ? DesignTokens.Accent : DesignTokens.BorderStrong;
            if (node.Shape == NodeShape.Diamond)
            {
                var m = Middle(rect);
                using var path = new SKPath();
                path.MoveTo(Pen.At(new PointD(m.X, rect.Y)));
                path.LineTo(Pen.At(new PointD(rect.X + rect.Width, m.Y)));
                path.LineTo(Pen.At(new PointD(m.X, rect.Y + rect.Height)));
                path.LineTo(Pen.At(new PointD(rect.X, m.Y)));
                path.Close();
                pen.Fill(path, fill);
                pen.Stroke(path, stroke, 1.5);
            }
            else
            {
                pen.RoundRect(rect, node.Shape == NodeShape.Round ? rect.Height / 2 : 8, fill, stroke);
            }
            var lines = layout.LabelLines[node.Id];
            var y = Middle(rect).Y - FlowLayout.LineHeight * (lines.Count - 1) / 2;
            foreach (var text in lines)
            {
                pen.Text(text, new PointD(Middle(rect).X, y), 12, DesignTokens.TextPrimary, strong: node.IsHighlighted);
                y += FlowLayout.LineHeight;
            }
        }
    }

    // ---------------------------------------------------------------- sequence

    private static void DrawSequence(Pen pen, SequenceContent sequence, int parts)
    {
        var size = NaturalSize(sequence);
        var columns = new Dictionary<string, double>();
        for (var i = 0; i < sequence.Actors.Count; i++)
        {
            var actor = sequence.Actors[i];
            var x = SequenceMargin + ActorWidth / 2 + i * ColumnSpacing;
            columns[actor.Id] = x;
            pen.Line(new PointD(x, HeaderHeight), new PointD(x, size.Height - 6), DesignTokens.BorderStrong, 1, dashed: true);
            var rect = new RectD(x - ActorWidth / 2, 2, ActorWidth, HeaderHeight - 8);
            pen.RoundRect(rect, 8, DesignTokens.Surface2, DesignTokens.BorderStrong);
            pen.Text(actor.Label.Length > 16 ? actor.Label[..16] : actor.Label, Middle(rect), 12, DesignTokens.TextPrimary, strong: true);
        }
        for (var i = 0; i < sequence.Events.Count; i++)
        {
            var step = sequence.Events[i];
            if (step.Step >= parts) continue;
            var y = HeaderHeight + RowHeight * (i + 0.75);
            if (step.IsNote)
            {
                var text = pen.Measure(step.Label, 11);
                pen.RoundRect(new RectD(size.Width / 2 - text.Width / 2 - 8, y - text.Height / 2 - 4, text.Width + 16, text.Height + 8), 6, DesignTokens.AccentSubtle);
                pen.Text(step.Label, new PointD(size.Width / 2, y), 11, DesignTokens.AccentText);
                continue;
            }
            if (!columns.TryGetValue(step.From!, out var fromX) || !columns.TryGetValue(step.To!, out var toX)) continue;
            PointD start = new(fromX, y), end = new(toX, y);
            pen.Line(start, end, DesignTokens.Cool, 1.5);
            if (fromX != toX) pen.ArrowHead(end, start, DesignTokens.Cool);
            pen.Text(step.Label, new PointD((fromX + toX) / 2, y - 9), 11, DesignTokens.TextPrimary);
        }
    }

    // ---------------------------------------------------------------- plot

    private static readonly DesignTokens.ThemedColor[] CurveColors = [DesignTokens.Cool, DesignTokens.Accent, DesignTokens.Success];

    private static void DrawPlot(Pen pen, PlotContent plot, int parts, int lastStep, SizeD size)
    {
        var runs = plot.Curves.Select(c => PlotMath.Samples(c)).ToArray();
        // Points the app worked out itself belong to the last part: they are about the finished picture.
        var points = plot.Points.Concat(PlotMath.MarkedPoints(plot).Select(p => p with { Step = lastStep })).ToArray();
        var minX = plot.Curves.Select(c => c.MinX).Concat(points.Select(p => p.X)).Min();
        var maxX = plot.Curves.Select(c => c.MaxX).Concat(points.Select(p => p.X)).Max();
        var (low, high) = PlotMath.VerticalRange(runs.SelectMany(r => r), points);
        var area = new RectD(46, 10, size.Width - 60, size.Height - 40);
        double bottom = area.Y + area.Height, right = area.X + area.Width;
        PointD At(double x, double y) => new(area.X + (x - minX) / (maxX - minX) * area.Width, bottom - (y - low) / (high - low) * area.Height);

        // Grid and the numbers along the edges.
        foreach (var tick in PlotMath.Ticks(minX, maxX))
        {
            var x = At(tick, low).X;
            pen.Line(new PointD(x, area.Y), new PointD(x, bottom), tick == 0 ? DesignTokens.BorderStrong : DesignTokens.BorderSubtle, tick == 0 ? 1.5 : 1);
            pen.Text(PlotMath.TickLabel(tick), new PointD(x, bottom + 11), 10, DesignTokens.TextTertiary, measured: true);
        }
        foreach (var tick in PlotMath.Ticks(low, high, 5))
        {
            var y = At(minX, tick).Y;
            pen.Line(new PointD(area.X, y), new PointD(right, y), tick == 0 ? DesignTokens.BorderStrong : DesignTokens.BorderSubtle, tick == 0 ? 1.5 : 1);
            pen.Text(PlotMath.TickLabel(tick), new PointD(area.X - 6, y), 10, DesignTokens.TextTertiary, SKTextAlign.Right, measured: true);
        }

        pen.Canvas.Save();
        pen.Canvas.ClipRect(new SKRect((float)area.X, (float)area.Y, (float)right, (float)bottom));
        for (var i = 0; i < runs.Length; i++)
        {
            if (plot.Curves[i].Step >= parts) continue;
            using var path = new SKPath();
            foreach (var run in runs[i])
            {
                path.MoveTo(Pen.At(At(run[0].X, run[0].Y)));
                foreach (var sample in run.Skip(1)) path.LineTo(Pen.At(At(sample.X, sample.Y)));
            }
            pen.Stroke(path, CurveColors[i % CurveColors.Length], 2);
        }
        pen.Canvas.Restore();

        foreach (var point in points)
        {
            var center = At(point.X, point.Y);
            if (point.Step >= parts || center.X < area.X - 2 || center.X > right + 2 || center.Y < area.Y - 2 || center.Y > bottom + 2) continue;
            using var dot = new SKPath();
            dot.AddCircle((float)center.X, (float)center.Y, 4);
            pen.Fill(dot, DesignTokens.Accent);
            if (point.Label.Length == 0) continue;
            // Near the right edge the label goes to the left of its dot, so it stays inside.
            var goesLeft = center.X > right - 90;
            var text = pen.Measure(point.Label, 11);
            PointD place = new(center.X + (goesLeft ? -8 : 8), center.Y - 9);
            pen.RoundRect(new RectD((goesLeft ? place.X - text.Width : place.X) - 3, place.Y - text.Height / 2 - 1, text.Width + 6, text.Height + 2), 3, DesignTokens.Background);
            pen.Text(point.Label, place, 11, DesignTokens.TextPrimary, goesLeft ? SKTextAlign.Right : SKTextAlign.Left);
        }

        // Which line is which. Every line keeps its place in the list, shown or not, so the list never jumps.
        var legendY = area.Y + 12;
        for (var i = 0; i < plot.Curves.Count; i++)
        {
            var curve = plot.Curves[i];
            if (curve.Label.Length == 0) continue;
            if (curve.Step < parts)
            {
                pen.Line(new PointD(area.X + 10, legendY), new PointD(area.X + 28, legendY), CurveColors[i % CurveColors.Length], 2);
                var text = pen.Measure(curve.Label, 11);
                pen.RoundRect(new RectD(area.X + 32, legendY - text.Height / 2 - 1, text.Width + 6, text.Height + 2), 3, DesignTokens.Background);
                pen.Text(curve.Label, new PointD(area.X + 35, legendY), 11, DesignTokens.TextPrimary, SKTextAlign.Left);
            }
            legendY += 17;
        }
    }

    // ---------------------------------------------------------------- 3D

    private static void DrawScene(Pen pen, SKBitmap bitmap, DrawingContent content, Options options, SceneGraph? graph)
    {
        graph ??= SceneBuilder.Build(content);
        if (graph is null) return;
        var picture = SceneRasterizer.Render(graph, options.Camera, bitmap.Width, bitmap.Height, options.IsDark, options.PartsShown);
        System.Runtime.InteropServices.Marshal.Copy(picture.Pixels, 0, bitmap.GetPixels(), picture.Pixels.Length);
        bitmap.NotifyPixelsChanged();
        // Labels face the viewer, sit above everything, and stay inside the picture.
        var size = 12.5 * options.Scale;
        foreach (var (text, place) in picture.Labels)
        {
            var shown = text.Length > 40 ? text[..40] : text;
            var half = pen.Measure(shown, size).Width / 2 + 3;
            var x = half * 2 >= bitmap.Width ? bitmap.Width / 2.0 : Math.Clamp(place.X, half, bitmap.Width - half);
            pen.Text(shown, new PointD(x, Math.Clamp(place.Y - size / 2, size, bitmap.Height - size)), size, DesignTokens.TextPrimary, strong: true, halo: true);
        }
    }
}
