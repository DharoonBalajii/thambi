namespace Thambi.Core.Design;

/// <summary>Light or dark, for the study window (ThambiSettings.Appearance on the Mac). Auto is what Windows uses.</summary>
public enum ThambiAppearance { Auto, Light, Dark }

public static class ThambiAppearanceRules
{
    /// <summary>In the order Settings shows them.</summary>
    public static readonly IReadOnlyList<ThambiAppearance> All = Enum.GetValues<ThambiAppearance>();

    public static string Title(this ThambiAppearance appearance) => appearance switch
    {
        ThambiAppearance.Light => "Light",
        ThambiAppearance.Dark => "Dark",
        _ => "Auto",
    };
}
