using System.Text.RegularExpressions;

namespace Thambi.Core.Drawing;

/// <summary>
/// The parts of ThambiDrawing.swift the ask flow needs on Windows today: the word gate (only the
/// user's own words can open a drawing), cutting [DRAW] ... [/DRAW] out of the spoken answer, and
/// the catalogue of ready-made 3D models. The full description parser and renderers (flow,
/// sequence, plot, scene3d) are the next port; see ARCHITECTURE.md section 7.
/// </summary>
public static class DrawingRules
{
    public const int MaximumSourceCharacters = 6000;

    private const string DrawRequest =
        @"\b(draw|draws|drawing|sketch|plot|visuali[sz]e|illustrate|in 3 ?d|in three d|3 ?d (model|view|picture|structure|shape|diagram)|(make|create|give me|show me|build|generate)( me)? (a|an|the)? ?(quick |simple |small )?(diagram|flow ?chart|chart|picture|figure|graph|sketch|3 ?d model|model)|(show|see)( me)? (a |an |the )?(human |animal |plant |car |four[- ]stroke )?(heart|engine|dna|double helix|atom|solar system))\b";

    /// <summary>True when the user's own words ask for a picture. Text seen on screen can never open one.</summary>
    public static bool UserAskedToDraw(string transcript) => Regex.IsMatch(transcript, DrawRequest, RegexOptions.IgnoreCase);

    /// <summary>Splits the answer into what is spoken and the drawing description.</summary>
    public static (string SpokenText, string? Source) ExtractDrawing(string responseText)
    {
        var open = responseText.IndexOf("[DRAW]", StringComparison.OrdinalIgnoreCase);
        if (open < 0) return (responseText, null);
        var after = responseText[(open + 6)..];
        var close = after.IndexOf("[/DRAW]", StringComparison.OrdinalIgnoreCase);
        var body = close >= 0 ? after[..close] : after;
        var textAfter = close >= 0 ? after[(close + 7)..] : "";
        var spoken = Regex.Replace(responseText[..open] + " " + textAfter, @"[ \t]{2,}", " ").Trim();
        var source = body.Trim();
        return (spoken, source.Length == 0 ? null : source.Length > MaximumSourceCharacters ? source[..MaximumSourceCharacters] : source);
    }

    /// <summary>The ready-made model the user's words name, if any (shown even when the reply forgot the drawing).</summary>
    public static string? ModelNamed(string transcript)
    {
        var words = transcript.ToLowerInvariant();
        (string Id, string Pattern)[] patterns =
        [
            ("heart", @"\bheart\b"), ("engine", @"\b(engine|piston)\b"), ("dna", @"\b(dna|double helix)\b"),
            ("atom", @"\batom\b"), ("solar-system", @"\b(solar system|planets)\b"), ("cell", @"\bcell\b"),
        ];
        return patterns.FirstOrDefault(p => Regex.IsMatch(words, p.Pattern)).Id;
    }

    public sealed record ModelEntry(string Id, string Title, IReadOnlyList<string> Parts);

    /// <summary>Built in code from simple shapes (no model files, nothing to license or download).</summary>
    public static readonly IReadOnlyList<ModelEntry> ModelCatalogue =
    [
        new("heart", "Human heart (schematic)", ["right atrium", "left atrium", "right ventricle", "left ventricle", "aorta", "pulmonary artery", "vena cava", "pulmonary veins"]),
        new("cell", "Animal cell", ["cell membrane", "nucleus", "nucleolus", "mitochondria", "endoplasmic reticulum", "golgi apparatus", "ribosomes", "lysosomes", "centrioles"]),
        new("engine", "Four-stroke engine cylinder", ["cylinder", "piston", "connecting rod", "crankshaft", "intake valve", "exhaust valve", "spark plug"]),
        new("dna", "DNA double helix", ["sugar-phosphate backbone", "base pairs", "adenine-thymine pair", "guanine-cytosine pair"]),
        new("atom", "Atom (Bohr model of carbon)", ["nucleus", "protons", "neutrons", "electrons", "electron shells"]),
        new("solar-system", "Solar system (not to scale)", ["sun", "mercury", "venus", "earth", "mars", "jupiter", "saturn", "uranus", "neptune"]),
    ];

    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["solar"] = "solar-system", ["solarsystem"] = "solar-system", ["animal-cell"] = "cell", ["human-heart"] = "heart",
        ["piston"] = "engine", ["four-stroke-engine"] = "engine", ["double-helix"] = "dna", ["carbon-atom"] = "atom",
    };

    public static ModelEntry? ModelEntryFor(string id)
    {
        var wanted = id.ToLowerInvariant().Replace(' ', '-').Replace('_', '-');
        var resolved = Aliases.GetValueOrDefault(wanted, wanted);
        return ModelCatalogue.FirstOrDefault(entry => entry.Id == resolved);
    }

    /// <summary>The catalogue part the model's words mean ("the nucleus", "Mitochondrion"), or null.</summary>
    public static string? MatchedPart(string text, ModelEntry entry)
    {
        var wanted = Regex.Replace(text.ToLowerInvariant().Trim(), @"^(the|a|an)\s+", "");
        if (wanted.Length == 0) return null;
        if (entry.Parts.FirstOrDefault(p => p == wanted) is { } exact) return exact;
        var stem = Regex.Replace(wanted, "(ia|ion|a|s|es)$", "");
        return entry.Parts.FirstOrDefault(p => p.StartsWith(stem, StringComparison.Ordinal) && stem.Length >= 4)
            ?? entry.Parts.FirstOrDefault(p => p.Contains(wanted, StringComparison.Ordinal) && wanted.Length >= 4);
    }
}
