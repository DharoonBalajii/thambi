using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;

namespace Thambi.Services.Rendering;

public enum BoardDiagram { MindMap, Compare, Bars }

public sealed record BoardStroke(MarkKind? Kind, SKColor Color, IReadOnlyList<PointD> Points, string Caption = "");

/// <summary>Session-only vector history. A clear is also reversible.</summary>
public sealed class StudyBoard
{
    public const int Width = 960, Height = 540;
    private readonly List<BoardStroke?> _history = [];
    public int Position { get; private set; }
    public int Count => _history.Count;

    public void Seek(int position) => Position = Math.Clamp(position, 0, Count);

    public void Add(BoardStroke? stroke)
    {
        if (stroke is { Points.Count: 0 }) return;
        _history.RemoveRange(Position, Count - Position);
        _history.Add(stroke);
        Position++;
    }

    public bool CreateDiagram(BoardDiagram diagram, string input)
    {
        var lines = input.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Any(line => line.Length > 16)) return false;
        var ink = new SKColor(25, 34, 57);
        var blue = new SKColor(76, 79, 220);
        var teal = new SKColor(7, 127, 112);
        var bars = new double[lines.Length];
        switch (diagram)
        {
            case BoardDiagram.MindMap when lines.Length is >= 3 and <= 7:
            case BoardDiagram.Compare when lines.Length == 2:
                break;
            case BoardDiagram.Bars when lines.Length is >= 2 and <= 6:
                for (var i = 0; i < lines.Length; i++)
                    if (!double.TryParse(lines[i], out bars[i]) || !double.IsFinite(bars[i]) || bars[i] <= 0) return false;
                break;
            default: return false;
        }
        if (Position > 0) Add(null);
        void Label(double x, double y, string text) => Add(new BoardStroke(null, ink, [new(x, y)], text));
        void Shape(MarkKind kind, PointD a, PointD b, SKColor color) => Add(new BoardStroke(kind, color, [a, b]));
        if (diagram == BoardDiagram.Compare)
        {
            Shape(MarkKind.Box, new(55, 95), new(415, 460), blue);
            Label(100, 145, "Before");
            Label(100, 255, lines[0]);
            Shape(MarkKind.Compare, new(435, 270), new(525, 270), teal);
            Shape(MarkKind.Box, new(545, 95), new(905, 460), teal);
            Label(590, 145, "After");
            Label(590, 255, lines[1]);
        }
        else if (diagram == BoardDiagram.MindMap)
        {
            Shape(MarkKind.Box, new(32, 225), new(364, 315), blue);
            Label(45, 278, lines[0]);
            for (var i = 1; i < lines.Length; i++)
            {
                var y = 50 + (i - 1) * 440d / (lines.Length - 2);
                Shape(MarkKind.Curve, new(372, 270), new(545, y), i % 2 == 0 ? blue : teal);
                Shape(MarkKind.Box, new(565, y - 29), new(920, y + 29), i % 2 == 0 ? blue : teal);
                Label(586, y + 8, lines[i]);
            }
        }
        else
        {
            var max = bars.Max();
            for (var i = 0; i < bars.Length; i++)
            {
                var x = 70 + i * 820d / bars.Length;
                var top = 462 - 380 * (bars[i] / max);
                Shape(MarkKind.Highlight, new(x, top), new(x + 600d / bars.Length, 462), i % 2 == 0 ? blue : teal);
                Label(x, top - 10, lines[i]);
            }
            Shape(MarkKind.Underline, new(45, 460), new(920, 460), ink);
        }
        return true;
    }

    public SKBitmap Render(BoardStroke? draft = null, double scale = 1)
    {
        var bitmap = new SKBitmap(new SKImageInfo((int)(Width * scale), (int)(Height * scale), SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(250, 251, 255));
        canvas.Scale((float)scale);
        using var dot = new SKPaint { Color = new SKColor(208, 214, 230), IsAntialias = true };
        for (var x = 12; x < Width; x += 24)
            for (var y = 12; y < Height; y += 24) canvas.DrawCircle(x, y, 1, dot);
        var first = Position;
        while (first > 0 && _history[first - 1] is not null) first--;
        for (var i = first; i < Position; i++) Draw(canvas, _history[i]!);
        if (draft is not null && draft.Points.Count > 0) Draw(canvas, draft);
        return bitmap;
    }

    public static SKBitmap Preview(SKBitmap background, BoardStroke draft)
    {
        var frame = background.Copy();
        using var canvas = new SKCanvas(frame);
        if (draft.Points.Count > 0) Draw(canvas, draft);
        return frame;
    }

    private static void Draw(SKCanvas canvas, BoardStroke stroke)
    {
        var a = stroke.Points[0];
        var b = stroke.Points[^1];
        using var paint = new SKPaint { Color = stroke.Color, IsAntialias = true, StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round, StrokeWidth = 3, Style = SKPaintStyle.Stroke };
        if (stroke.Caption.Length > 0)
        {
            using var font = new SKFont(SKTypeface.Default, 25);
            paint.Style = SKPaintStyle.Fill;
            var text = stroke.Caption;
            var width = font.MeasureText(text);
            var available = Math.Max(120, Width - (float)a.X - 12);
            if (width > available) font.Size *= available / width;
            canvas.DrawText(text, (float)Math.Clamp(a.X, 8, Math.Max(8, Width - font.MeasureText(text) - 8)),
                (float)Math.Clamp(a.Y, 25, Height - 8), SKTextAlign.Left, font, paint);
        }
        else if (stroke.Kind is { } kind)
        {
            var rect = RectD.FromEdges(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            OverlayRenderer.DrawMark(canvas, new ScreenMark(0, kind, rect, "") { Start = a, End = b }, 1, stroke.Color);
        }
        else
        {
            using var path = new SKPath();
            path.MoveTo((float)a.X, (float)a.Y);
            foreach (var point in stroke.Points) path.LineTo((float)point.X, (float)point.Y);
            canvas.DrawPath(path, paint);
            if (stroke.Points.Count == 1) canvas.DrawPoint((float)a.X, (float)a.Y, paint);
        }
    }
}
