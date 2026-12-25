using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;

namespace Thambi.Services.Rendering;

/// <summary>A small made-up slide with marks on it (MarkSample.swift): the live preview in Settings, and
/// the pictures of every kind for a look by eye. Drawn in code; nobody's page.</summary>
public static class MarkSample
{
    public static readonly SizeD Size = new(440, 226);

    private static readonly RectD Heading = new(40, 24, 170, 14);
    private static readonly RectD[] Lines = [new(40, 58, 300, 8), new(40, 78, 330, 8), new(40, 98, 240, 8)];
    private static readonly RectD[] Boxes = [new(40, 150, 84, 46), new(178, 150, 84, 46), new(316, 150, 84, 46)];

    /// <summary>The five an answer uses most, for the preview.</summary>
    public static IReadOnlyList<ScreenMark> Usual(bool isOnLight = true) =>
    [
        Mark(MarkKind.Highlight, Around(Lines[1], 2, 4), isOnLight),
        Mark(MarkKind.Box, Boxes[0], isOnLight, "ready"),
        Mark(MarkKind.Arrow, default, isOnLight) with { Arrow = new MarkArrow(new PointD(Boxes[0].Right + 10, Boxes[0].Center.Y), new PointD(Boxes[1].Left - 10, Boxes[1].Center.Y)) },
        Mark(MarkKind.Circle, Around(Boxes[1], 2, 0), isOnLight),
        Mark(MarkKind.Number, Spot(Boxes[2].Left, Boxes[2].Top), isOnLight),
    ];

    /// <summary>One of each, except the spotlight, which dims everything else.</summary>
    public static IReadOnlyList<ScreenMark> All(bool isOnLight) =>
    [
        .. Usual(isOnLight),
        Mark(MarkKind.Underline, new RectD(Heading.Left, Heading.Bottom, Heading.Width, 0), isOnLight, "topic"),
        Mark(MarkKind.Bracket, new RectD(Lines[0].Left - 4, Lines[0].Top - 4, 340, 56), isOnLight),
        Mark(MarkKind.Tick, Spot(Boxes[2].Center.X + 20, Boxes[2].Center.Y), isOnLight),
        Mark(MarkKind.Cross, Spot(Boxes[2].Center.X - 20, Boxes[2].Center.Y), isOnLight),
    ];

    public static IReadOnlyList<ScreenMark> Spotlight(bool isOnLight) =>
        [Mark(MarkKind.Spotlight, Around(Lines[0].Union(Lines[2]), 4, 4), isOnLight, "read this")];

    /// <summary>The marks as they are shown when each begins <paramref name="gap"/> seconds after the one
    /// before. Every mark has a board of its own, so none goes faint for the next.</summary>
    public static IReadOnlyList<ShownMark> Shown(IEnumerable<ScreenMark> marks, MarkOptions options, bool reduceMotion, double startsAt, double gap = 0) =>
        marks.SelectMany((mark, index) =>
        {
            var board = new MarkBoard();
            board.QuestionAsked(null, MarkKeep.UntilCleared, startsAt);
            board.Show(mark, options, reduceMotion, startsAt, startsAt + (reduceMotion ? 0 : index * gap));
            return board.Marks.ToArray();
        }).ToList();

    /// <summary>The slide with its marks at one moment.</summary>
    public static SKBitmap Render(IReadOnlyList<ShownMark> marks, double time, MarkOptions options, double scale, bool isDark = false, bool increaseContrast = false)
    {
        var bitmap = MarkPainter.Empty(Size.Width * scale, Size.Height * scale);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)scale);
        PaintSlide(canvas, isDark);
        MarkPainter.Paint(canvas, marks.Select(mark => (mark, mark.Timeline.Frame(time))).ToList(), options, Size, increaseContrast);
        return bitmap;
    }

    /// <summary>A heading, three lines of text and three boxes.</summary>
    private static void PaintSlide(SKCanvas canvas, bool isDark)
    {
        var ink = isDark ? "#D1D1D1" : "#383838";
        canvas.Clear(SKColor.Parse(isDark ? "#1F1F1F" : "#F7F7F7"));
        void Bar(RectD place, float corner, double opacity)
        {
            using var paint = MarkPainter.Filled(ink, opacity);
            canvas.DrawRoundRect(MarkPainter.Rect(place), corner, corner, paint);
        }
        Bar(Heading, 3, 0.85);
        foreach (var line in Lines) Bar(line, 2, 0.4);
        foreach (var box in Boxes)
        {
            using var outline = MarkPainter.Filled(ink, 0.5);
            outline.Style = SKPaintStyle.Stroke;
            outline.StrokeWidth = 1.5f;
            canvas.DrawRoundRect(MarkPainter.Rect(box), 5, 5, outline);
            Bar(new RectD(box.Center.X - 20, box.Center.Y - 4, 40, 8), 2, 0.6);
        }
    }

    private static ScreenMark Mark(MarkKind kind, RectD place, bool isOnLight, string label = "") =>
        new(0, kind, place, label) { Monitor = new RectD(0, 0, Size.Width, Size.Height), ScreenSize = Size, IsOnLight = isOnLight };

    private static RectD Around(RectD place, double across, double down) =>
        new(place.X - across, place.Y - down, place.Width + 2 * across, place.Height + 2 * down);

    private static RectD Spot(double x, double y) => new(x, y, 0, 0);
}
