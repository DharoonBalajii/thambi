namespace Thambi.Core.Design;

/// <summary>Where a floating window opens: where the student left it, as far as the screens of today allow. In pixels.</summary>
public static class FloatingPlace
{
    /// <summary>The remembered place, or null when it is none.</summary>
    /// <param name="saved">Left, top, width, height.</param>
    public static RectD? Remembered(IReadOnlyList<int> saved) =>
        saved is [var left, var top, > 0 and var width, > 0 and var height] ? new RectD(left, top, width, height) : null;

    /// <summary>The same size when it fits, and moved so that all of it is on the screen: that one may have been unplugged or made smaller.</summary>
    public static RectD Within(RectD wanted, RectD area, SizeD smallest)
    {
        var width = Math.Min(Math.Max(wanted.Width, smallest.Width), area.Width);
        var height = Math.Min(Math.Max(wanted.Height, smallest.Height), area.Height);
        return new RectD(
            Math.Clamp(wanted.X, area.Left, area.Right - width),
            Math.Clamp(wanted.Y, area.Top, area.Bottom - height),
            width, height);
    }
}
