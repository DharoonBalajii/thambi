using Thambi.Core.Library;
using UglyToad.PdfPig;

namespace Thambi.Services.Library;

/// <summary>
/// Where a passage stands on a page of a PDF, as parts of the page: 0 is its left or upper edge, 1
/// its right or lower one, so the marks fit a picture of the page at any size.
/// </summary>
public static class PassageOnPage
{
    /// <summary>
    /// Empty when the passage is not found, or when the page was not measured as it is shown: no mark
    /// is better than a wrong one. Reads the file, so not on the UI thread.
    /// </summary>
    /// <param name="page">From 1.</param>
    /// <param name="shownWidth">The page's width as Windows draws it. With the height only the shape is compared.</param>
    public static IReadOnlyList<PageBox> Boxes(string path, int page, string passage, double shownWidth, double shownHeight)
    {
        if (string.IsNullOrWhiteSpace(passage) || shownWidth <= 0 || shownHeight <= 0) return [];
        try
        {
            using var document = PdfDocument.Open(path);
            if (page < 1 || page > document.NumberOfPages) return [];
            var read = document.GetPage(page);
            if (read.Width <= 0 || read.Height <= 0) return [];
            var (shape, shownShape) = (read.Width / read.Height, shownWidth / shownHeight);
            // A page cut or turned differently would have its marks in the wrong place.
            if (Math.Abs(shape - shownShape) > shownShape * 0.02) return [];

            var words = read.GetWords().Select(word =>
            {
                // A word that stands on its side has its corners in another order.
                var box = word.BoundingBox;
                double[] across = [box.TopLeft.X, box.TopRight.X, box.BottomLeft.X, box.BottomRight.X];
                double[] up = [box.TopLeft.Y, box.TopRight.Y, box.BottomLeft.Y, box.BottomRight.Y];
                // A PDF counts from the lower edge.
                return new PageWord(word.Text, across.Min(), read.Height - up.Max(), across.Max(), read.Height - up.Min());
            }).ToArray();
            var boxes = PassageFinder.Boxes(passage, words)
                .Select(box => new PageBox(box.Left / read.Width, box.Top / read.Height, box.Right / read.Width, box.Bottom / read.Height)).ToArray();
            return boxes.All(IsOnThePage) ? boxes : [];
        }
        catch (Exception) { return []; } // moved, damaged or locked with a password: the page itself says so
    }

    private static bool IsOnThePage(PageBox box) =>
        box is { Left: > -0.01, Top: > -0.01, Right: < 1.01, Bottom: < 1.01 } && box.Right > box.Left && box.Bottom > box.Top;
}
