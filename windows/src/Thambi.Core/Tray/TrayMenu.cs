namespace Thambi.Core.Tray;

/// <summary>
/// One line of the menu behind Thambi's tray icon. The whole list is asked for each time the menu
/// opens, so a line always shows what is true at that moment.
/// </summary>
/// <param name="Action">What a click does. It runs on the tray icon's own thread, after the menu has closed.</param>
/// <param name="IsEnabled">False: shown in grey and can't be clicked, for a line that only says something.</param>
public sealed record TrayMenuItem(string Text, Action? Action = null, bool IsTicked = false, bool IsEnabled = true)
{
    /// <summary>The thin line between groups. A group may put one before and after itself without looking
    /// at its neighbours: <see cref="TrayMenu.Tidied"/> drops the ones that are too many.</summary>
    public static readonly TrayMenuItem Separator = new("") { IsSeparator = true };

    public bool IsSeparator { get; private init; }
}

/// <summary>How the tray icon looks: its tooltip, and whether the mascot's eyes are closed.</summary>
public sealed record TrayLook(string Tooltip, bool EyesClosed);

public static class TrayMenu
{
    /// <summary>The lines as they are shown: no separator first, last or next to another, and no line
    /// without words.</summary>
    public static IReadOnlyList<TrayMenuItem> Tidied(IEnumerable<TrayMenuItem> lines)
    {
        var shown = new List<TrayMenuItem>();
        foreach (var line in lines)
        {
            if (line.IsSeparator ? shown.Count == 0 || shown[^1].IsSeparator : line.Text.Length == 0) continue;
            shown.Add(line);
        }
        if (shown.Count > 0 && shown[^1].IsSeparator) shown.RemoveAt(shown.Count - 1);
        return shown;
    }

    /// <summary>The text as a Windows menu wants it. There a single &amp; is not shown but underlines the
    /// next letter, and a tab starts a second column.</summary>
    public static string MenuText(string text) => text.Replace("&", "&&", StringComparison.Ordinal).Replace('\t', ' ');
}
