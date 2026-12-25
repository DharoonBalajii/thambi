using System.Text;
using Thambi.Core.Library;
using Thambi.Core.Marks;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Util;

namespace Thambi.Services.Library;

/// <summary>
/// The text of a PDF page as a student sees it: without letters that are hidden on it
/// (<see cref="HiddenText"/> has the rule). PdfPig knows the size, the place and the colour of each
/// letter, but draws nothing. So a colour is only judged where it is certain that there is white paper
/// behind it: white letters on a page without pictures, away from every shape that isn't white.
/// </summary>
internal static class PdfPageText
{
    private const string White = "#FFFFFF";

    /// <summary>The page's text, and whether something was left out of it.</summary>
    public static (string Text, bool LeftOut) Read(Page page)
    {
        var hidden = Hidden(page);
        if (hidden.Count == 0) return (Joined(page.GetWords()), false);
        var seen = page.Letters.Where((_, place) => !hidden.Contains(place)).ToList();
        return (Joined(DefaultWordExtractor.Instance.GetWords(seen)), true);
    }

    /// <summary>In lines, as on the page: a word broken over a line end is joined again later, and what stands
    /// at the edge of every page is told by its line (<see cref="StudyLibrary.WithoutRepeatedEdges"/>).</summary>
    private static string Joined(IEnumerable<Word> words)
    {
        var text = new StringBuilder();
        Letter? before = null;
        foreach (var word in words)
        {
            var first = word.Letters[0];
            if (before is not null) text.Append(IsOnNextLine(before, first) ? '\n' : ' ');
            text.Append(word.Text);
            before = first;
        }
        return text.ToString();
    }

    /// <summary>A small number above a line still belongs to it. Turned text is left in one piece.</summary>
    private static bool IsOnNextLine(Letter before, Letter next) => next.TextOrientation == TextOrientation.Horizontal
        && Math.Abs(before.StartBaseLine.Y - next.StartBaseLine.Y) > Math.Max(before.PointSize, next.PointSize) / 2;

    /// <summary>The places of the letters to leave out.</summary>
    private static HashSet<int> Hidden(Page page)
    {
        try
        {
            var visible = new HiddenText.Area(0, 0, page.Width, page.Height);
            var parts = Parts(page.Letters);
            var paper = new Lazy<Paper>(() => new Paper(page));
            var runs = parts.Select(part => Run(page.Letters, part, paper)).ToArray();
            var leftOut = HiddenText.LeftOut(runs, visible);
            if (leftOut.Count == 0 || IsScan(page, visible)) return [];
            return leftOut.SelectMany(index => Enumerable.Range(parts[index].Start, parts[index].Count)).ToHashSet();
        }
        // A page PdfPig can't make sense of is read as it is.
        catch (Exception error) when (error is not OutOfMemoryException) { return []; }
    }

    /// <summary>Letters that were written in one go and look the same.</summary>
    private static List<(int Start, int Count)> Parts(IReadOnlyList<Letter> letters)
    {
        var parts = new List<(int Start, int Count)>();
        var start = 0;
        for (var place = 1; place <= letters.Count; place++)
        {
            if (place < letters.Count && letters[place].TextSequence == letters[start].TextSequence
                && letters[place].PointSize.Equals(letters[start].PointSize) && Equals(letters[place].Color, letters[start].Color)) continue;
            // Spaces alone are nothing to leave out.
            if (Count(letters, start, place - start) > 0) parts.Add((start, place - start));
            start = place;
        }
        return parts;
    }

    private static int Count(IReadOnlyList<Letter> letters, int start, int count) =>
        Enumerable.Range(start, count).Sum(place => letters[place].Value.Count(character => !char.IsWhiteSpace(character)));

    private static HiddenText.Run Run(IReadOnlyList<Letter> letters, (int Start, int Count) part, Lazy<Paper> paper)
    {
        var boxes = Enumerable.Range(part.Start, part.Count).Select(place => letters[place].BoundingBox).ToArray();
        var area = AreaOf(boxes);
        // A font can bring letters that are drawn larger than the size it is used with.
        var size = Math.Max(letters[part.Start].PointSize, boxes.Max(box => Math.Max(box.Width, box.Height)));
        var color = Hex(letters[part.Start].Color);
        var isOnPaper = color is not null && HiddenText.LooksTheSame(color, White) && paper.Value.IsBehind(area);
        return new HiddenText.Run(Count(letters, part.Start, part.Count), size, area, color, isOnPaper ? White : null);
    }

    private static HiddenText.Area AreaOf(IReadOnlyList<PdfRectangle> boxes)
    {
        // By the corners: the sides of a turned box mean something else.
        var corners = boxes.SelectMany(box => new[] { box.TopLeft, box.TopRight, box.BottomLeft, box.BottomRight }).ToArray();
        return new HiddenText.Area(corners.Min(corner => corner.X), corners.Min(corner => corner.Y), corners.Max(corner => corner.X), corners.Max(corner => corner.Y));
    }

    /// <summary>Null for a pattern, which has no single colour.</summary>
    private static string? Hex(IColor? color)
    {
        if (color is null) return null;
        try
        {
            var (red, green, blue) = color.ToRGBValues();
            return MarkPalette.Hex(red * 255, green * 255, blue * 255);
        }
        catch (InvalidOperationException) { return null; }
    }

    private static bool IsScan(Page page, HiddenText.Area visible)
    {
        double whole = (visible.Right - visible.Left) * (visible.Top - visible.Bottom), covered = 0;
        foreach (var picture in page.GetImages())
        {
            var area = AreaOf([picture.BoundingBox]);
            var width = Math.Min(area.Right, visible.Right) - Math.Max(area.Left, visible.Left);
            var height = Math.Min(area.Top, visible.Top) - Math.Max(area.Bottom, visible.Bottom);
            if (width > 0 && height > 0) covered += width * height;
        }
        var unseen = page.Letters.Count(letter => letter.RenderingMode is TextRenderingMode.Neither or TextRenderingMode.NeitherClip);
        return whole > 0 && HiddenText.IsScan(covered / whole, unseen, page.Letters.Count);
    }

    /// <summary>Where nothing but white was painted on the page.</summary>
    private sealed class Paper
    {
        /// <summary>A line can be drawn so thick that words stand on it. Its place only tells where its middle runs.</summary>
        private const double AroundLines = 12;

        private readonly bool _isKnown;
        private readonly List<HiddenText.Area> _painted = [];

        public Paper(Page page)
        {
            // A picture, a group of steps or a smooth change of colour: what they paint can't be told here.
            if (page.GetImages().Any() || page.Operations.Any(step => step.Operator is "Do" or "sh")) return;
            foreach (var path in page.Paths)
            {
                var isFilled = path.IsFilled && !IsWhite(path.FillColor);
                var isDrawn = path.IsStroked && !IsWhite(path.StrokeColor);
                if (!isFilled && !isDrawn) continue;
                if (path.GetBoundingRectangle() is not { } box) return;
                var area = AreaOf([box]);
                var around = isDrawn ? AroundLines + path.LineWidth : 0;
                _painted.Add(new HiddenText.Area(area.Left - around, area.Bottom - around, area.Right + around, area.Top + around));
            }
            _isKnown = true;
        }

        public bool IsBehind(HiddenText.Area words) => _isKnown
            && !_painted.Exists(area => area.Right > words.Left && area.Left < words.Right && area.Top > words.Bottom && area.Bottom < words.Top);

        private static bool IsWhite(IColor? color) => Hex(color) is { } hex && HiddenText.LooksTheSame(hex, White);
    }
}
