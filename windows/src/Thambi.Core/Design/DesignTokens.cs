namespace Thambi.Core.Design;

/// <summary>
/// The Mac app's colours (DesignSystem.swift, DS.Colors), so the overlay and the study window
/// look like the same product. Amber means the person (their one primary action, their current
/// choice); cool blue means Thambi (the mascot, its pointer arrow and its live status). Green and red
/// are for status only. Over the screen, yellow is what Thambi marks and orange is the person's own
/// pen. The XAML copy of these lives in Thambi.App/Themes/Tokens.xaml.
/// </summary>
public static class DesignTokens
{
    public readonly record struct ThemedColor(string Light, string Dark);

    public static readonly ThemedColor Background = new("#FBFBFE", "#0E0F1D");
    public static readonly ThemedColor Surface1 = new("#F4F5FB", "#16172B");
    public static readonly ThemedColor Surface2 = new("#ECEEF7", "#1E2039");
    public static readonly ThemedColor BorderSubtle = new("#E3E5F0", "#2A2C48");
    public static readonly ThemedColor TextPrimary = new("#14152B", "#EEEFFB");
    public static readonly ThemedColor TextSecondary = new("#474A63", "#BBBDD8");
    public static readonly ThemedColor TextTertiary = new("#5D6079", "#9396B6");
    public static readonly ThemedColor BorderStrong = new("#C6C9DC", "#474A73");

    /// <summary>Amber: the person.</summary>
    public static readonly ThemedColor Accent = new("#C2410C", "#FB923C");
    public static readonly ThemedColor AccentText = new("#AF3A0B", "#FB923C");
    public static readonly ThemedColor AccentSubtle = new("#FFEDD9", "#3A1F0C");

    /// <summary>Cool blue: Thambi.</summary>
    public static readonly ThemedColor Cool = new("#4F46E5", "#A5B4FC");
    public static readonly ThemedColor CoolDeep = new("#4338CA", "#6366F1");

    /// <summary>Only inside drawings, where shapes need more than the app's own colours.</summary>
    public static readonly ThemedColor DrawingTeal = new("#4FC4B8", "#4FC4B8");
    public static readonly ThemedColor DrawingGrey = new("#9DA2A8", "#9DA2A8");
    public static readonly ThemedColor DrawingWhite = new("#D5DAE0", "#D5DAE0");

    public static readonly ThemedColor Success = new("#136B33", "#4ADE80");
    public static readonly ThemedColor Destructive = new("#DC2626", "#F87171");

    /// <summary>The overlay is drawn over any app, light or dark, so it uses one fixed colour.</summary>
    public const string OverlayCursorBlue = "#6366F1";
    public const string OverlayLabelBackground = "#16172B";
    public const string OverlayLabelText = "#EEEFFB";

    // Yellow: what Thambi marks on the screen, or the colour the student chose for that. A mark lands
    // on any page, so each colour is brighter for dark places and deeper for light ones, whatever the
    // app's own appearance is. Which one to use is in Marks/MarkPalette.cs. The same values as on the Mac.
    public const string HighlightYellow = "#FFD60A";
    public const string HighlightYellowDeep = "#F5B800";
    public const string HighlightBlue = "#7CCBFF";
    public const string HighlightBlueDeep = "#2A9BF2";
    public const string HighlightPink = "#FFA3D1";
    public const string HighlightPinkDeep = "#F0559E";
    public const string HighlightGreen = "#6EE7A0";
    public const string HighlightGreenDeep = "#1FA958";
    /// <summary>Right and wrong on the student's own work.</summary>
    public const string HighlightTick = "#5BDD8E";
    public const string HighlightTickDeep = "#1FA35A";
    public const string HighlightCross = "#FF9A91";
    public const string HighlightCrossDeep = "#F0483E";
    /// <summary>Under every line of a mark, at 0.65, and the words on one.</summary>
    public const string HighlightEdge = "#1A1400";

    /// <summary>The person's own pen over the screen, with its edge.</summary>
    public const string PenOrange = "#F26B1D";
    public const string PenEdge = "#FFFFFF";

    /// <summary>"#RRGGBB" to (r, g, b).</summary>
    public static (byte R, byte G, byte B) Rgb(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length != 6) throw new ArgumentException($"Expected #RRGGBB, got {hex}", nameof(hex));
        return (Convert.ToByte(value[..2], 16), Convert.ToByte(value[2..4], 16), Convert.ToByte(value[4..], 16));
    }
}
