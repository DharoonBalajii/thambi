namespace Thambi.Core.Marks;

/// <summary>The colour Thambi marks the screen in. The values are in <see cref="MarkPalette"/>.</summary>
public enum MarkColor { Yellow, Blue, Pink, Green }

/// <summary>Exact shapes, or slightly uneven ones like a teacher's pen.</summary>
public enum MarkStyle { Clean, HandDrawn }

public enum MarkLine { Thin, Normal, Thick }

/// <summary>How long marks stay on the screen.</summary>
public enum MarkKeep
{
    /// <summary>Seven seconds after the voice stops, so nothing is left over the student's work unasked.</summary>
    SevenSeconds,
    UntilNextQuestion,
    UntilCleared,
}

/// <summary>
/// Port of MarkOptions.swift. What the student can choose about the marks Thambi draws on the screen
/// (Settings, "Highlighting"): colour, style, line, blinking, how long they stay, and whether Thambi
/// should prefer marks to the pointer. The settings file keeps them as words, the same ones as on
/// the Mac (<see cref="MarkChoices.Word{T}"/>).
/// </summary>
public sealed record MarkOptions
{
    /// <summary>What everyone has until they choose something else.</summary>
    public static readonly MarkOptions Usual = new();

    public MarkColor Color { get; init; } = MarkColor.Yellow;
    public MarkStyle Style { get; init; } = MarkStyle.Clean;
    public MarkLine Line { get; init; } = MarkLine.Normal;
    /// <summary>Two soft pulses when a mark has been drawn. Never shown with animations switched off.</summary>
    public bool Blinks { get; init; } = true;
    public MarkKeep Keep { get; init; } = MarkKeep.SevenSeconds;
    /// <summary>Ask the AI to mark a region where it would otherwise point at it.</summary>
    public bool PrefersMarks { get; init; }
}

public static class MarkChoices
{
    public static string Title(this MarkColor color) => color switch
    {
        MarkColor.Blue => "Blue",
        MarkColor.Pink => "Pink",
        MarkColor.Green => "Green",
        _ => "Yellow",
    };

    public static string Title(this MarkStyle style) => style == MarkStyle.HandDrawn ? "Hand-drawn" : "Clean";

    public static string Title(this MarkLine line) => line switch
    {
        MarkLine.Thin => "Thin",
        MarkLine.Thick => "Thick",
        _ => "Normal",
    };

    public static string Title(this MarkKeep keep) => keep switch
    {
        MarkKeep.UntilNextQuestion => "Until my next question",
        MarkKeep.UntilCleared => "Until I clear them",
        _ => "For 7 seconds",
    };

    /// <summary>Every line of a mark is this many times its normal width.</summary>
    public static double Factor(this MarkLine line) => line switch
    {
        MarkLine.Thin => 0.8,
        MarkLine.Thick => 1.35,
        _ => 1,
    };

    /// <summary>The word a choice is saved as: "untilCleared".</summary>
    public static string Word<T>(T choice) where T : struct, Enum
    {
        var name = choice.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>A choice that was never made, or that this version does not know, is the usual one.</summary>
    public static T Read<T>(string? word, T usual) where T : struct, Enum
    {
        foreach (var choice in Enum.GetValues<T>())
            if (Word(choice) == word) return choice;
        return usual;
    }
}
