namespace Thambi.Core.Design;

/// <summary>
/// The Mac app's colours (DesignSystem.swift, DS.Colors), so the overlay and the study window
/// look like the same product. Amber means the person (their one primary action, their current
/// choice); cool blue means Thambi (the mascot and its live status). Green and red are for status
/// only. The XAML copy of these lives in Thambi.App/Themes/Tokens.xaml.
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

    /// <summary>Amber: the person.</summary>
    public static readonly ThemedColor Accent = new("#C2410C", "#FB923C");

    /// <summary>Cool blue: Thambi.</summary>
    public static readonly ThemedColor Cool = new("#4F46E5", "#A5B4FC");

    public static readonly ThemedColor Success = new("#15803D", "#4ADE80");
    public static readonly ThemedColor Destructive = new("#DC2626", "#F87171");

    /// <summary>The overlay is drawn over any app, light or dark, so it uses one fixed colour.</summary>
    public const string OverlayCursorBlue = "#6366F1";
    public const string OverlayLabelBackground = "#16172B";
    public const string OverlayLabelText = "#EEEFFB";

    /// <summary>"#RRGGBB" to (r, g, b).</summary>
    public static (byte R, byte G, byte B) Rgb(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length != 6) throw new ArgumentException($"Expected #RRGGBB, got {hex}", nameof(hex));
        return (Convert.ToByte(value[..2], 16), Convert.ToByte(value[2..4], 16), Convert.ToByte(value[4..], 16));
    }
}
