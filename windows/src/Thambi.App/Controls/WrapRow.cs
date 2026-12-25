using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Thambi.App.Controls;

/// <summary>Buttons beside each other, and on the next line when there is no room left: with large text or in a small window the last one would be cut off.</summary>
public sealed partial class WrapRow : Panel
{
    /// <summary>Between two buttons, and between two lines.</summary>
    public double Spacing { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return Place(availableSize.Width, arranges: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, arranges: true);
        return finalSize;
    }

    /// <summary>The same walk for both, so that a line never holds more than was measured.</summary>
    private Size Place(double width, bool arranges)
    {
        double left = 0, top = 0, height = 0, widest = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            // Hidden: it takes no room, and no space beside it.
            if (size.Width == 0) continue;
            // Half a pixel, because Windows rounds sizes to whole pixels of the screen.
            if (left > 0 && left + size.Width > width + 0.5) (left, top, height) = (0, top + height + Spacing, 0);
            if (arranges) child.Arrange(new Rect(left, top, size.Width, size.Height));
            widest = Math.Max(widest, left + size.Width);
            height = Math.Max(height, size.Height);
            left += size.Width + Spacing;
        }
        return new Size(widest, top + height);
    }
}
