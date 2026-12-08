using System.Text.RegularExpressions;

namespace Thambi.Core.Drawing;

/// <summary>
/// When to draw (only the user's own words can open a drawing), cutting [DRAW] ... [/DRAW] out of the
/// spoken answer, the instructions sent to the model, and the catalogue of ready-made 3D models.
/// DrawingParser reads the description; the rest of this folder lays it out.
/// </summary>
public static class DrawingRules
{
    public const int MaximumSourceCharacters = 6000;

    private const string DrawRequest =
        @"\b(draw|draws|drawing|sketch|plot|visuali[sz]e|illustrate|in 3 ?d|in three d|3 ?d (model|view|picture|structure|shape|diagram)|(make|create|give me|show me|build|generate)( me)? (a|an|the)? ?(quick |simple |small )?(diagram|flow ?chart|chart|picture|figure|graph|sketch|3 ?d model|model)|(show|see)( me)? (a |an |the )?(human |animal |plant |car |four[- ]stroke |electric |dc )?(heart|engine|eye|transformer|volcano|water molecule|methane|benzene|ammonia|unit cell|dna|double helix|atom|solar system|neuron|nerve cell|plant cell|motor|pendulum|transverse wave|gears?|bar magnet|magnetic field lines|parts of a flower|flower|lungs|respiratory system|layers of (the )?earth|earth'?s layers|phases of the moon|moon phases|earth and (the )?moon))\b";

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
        // Order matters: "nerve cell" and "plant cell" before "cell", the Earth's layers and the
        // Moon before the solar system, a motor before a bare magnet. A bare "wave" is left to graphs.
        (string Id, string Pattern)[] patterns =
        [
            ("neuron", @"\b(neurons?|nerve cells?)\b"),
            ("plant-cell", @"\bplant cells?\b"),
            ("earth-layers", @"\b(layers of (the )?earth|earth'?s (layers|core|interior|structure|crust|mantle)|inside (the )?earth|structure of (the )?earth)\b"),
            ("earth-moon", @"\b(phases of the moon|moon'?s? phases|lunar phases|earth and (the )?moon|moon'?s orbit)\b"),
            ("eye", @"\b(human eye|eyeball|structure of (the )?eye)\b"),
            ("transformer", @"\b(step[- ](up|down) )?transformers?\b(?! (model|architecture|network|encoder|decoder))"),
            ("volcano", @"\bvolcano(es)?\b"),
            ("dc-motor", @"\b(electric motor|dc motor|motor)\b"),
            ("pendulum", @"\b(simple )?pendul(um|ums|a)\b"),
            ("transverse-wave", @"\b(transverse waves?|crests? and troughs?|parts of a wave|waves? on a string)\b"),
            ("gears", @"\b(gears?|gear trains?|gear ratios?|cogs?)\b"),
            ("bar-magnet", @"\b(bar magnets?|magnetic field lines|field lines|magnets?)\b"),
            ("flower", @"\b(parts of a flower|flowers?|stamens?|pistils?|pollination)\b"),
            ("lungs", @"\b(lungs?|respiratory system|alveol(i|us)|trachea|bronchi)\b"),
            ("heart", @"\bheart\b"),
            ("engine", @"\b(engine|piston)\b"),
            ("dna", @"\b(dna|double helix)\b"),
            ("atom", @"\batom\b"),
            ("solar-system", @"\b(solar system|planets)\b"),
            ("cell", @"\bcell\b"),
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
        new("plant-cell", "Plant cell", ["cell wall", "cell membrane", "vacuole", "nucleus", "chloroplasts", "mitochondria"]),
        new("neuron", "Neuron (nerve cell)", ["dendrites", "cell body", "nucleus", "axon", "myelin sheath", "nodes of ranvier", "axon terminals", "nerve impulse"]),
        new("earth-layers", "Layers of the Earth (crust thickened)", ["crust", "mantle", "outer core", "inner core"]),
        new("dc-motor", "Electric motor (DC)", ["north pole", "south pole", "magnetic field", "coil", "commutator", "brushes", "axle"]),
        new("eye", "Human eye (cut open, schematic)", ["cornea", "iris", "pupil", "lens", "vitreous humour", "retina", "sclera", "optic nerve", "light rays"]),
        new("transformer", "Step-down transformer", ["iron core", "primary coil", "secondary coil", "magnetic flux", "alternating supply", "load"]),
        new("volcano", "Volcano (cut open)", ["crater", "main vent", "side vent", "ash and lava layers", "lava flow", "magma chamber", "ash cloud"]),
        new("earth-moon", "Earth and Moon (not to scale)", ["sun", "sunlight", "earth", "earth's axis", "moon", "moon's orbit"]),
        new("pendulum", "Simple pendulum", ["support stand", "pivot", "string", "bob", "equilibrium position", "amplitude"]),
        new("transverse-wave", "Transverse wave", ["crest", "trough", "wavelength", "amplitude", "rest position", "direction of travel", "particle"]),
        new("gears", "Gears (16 and 8 teeth)", ["driver gear", "driven gear", "teeth", "axles"]),
        new("bar-magnet", "Bar magnet and its field", ["north pole", "south pole", "magnetic field lines", "field direction", "compass"]),
        new("flower", "Parts of a flower (schematic)", ["petals", "sepals", "stamen", "anther", "filament", "pistil", "stigma", "style", "ovary", "ovules", "receptacle", "stem"]),
        new("lungs", "Human lungs (front view, schematic)", ["trachea", "bronchi", "bronchioles", "alveoli", "right lung", "left lung", "diaphragm"]),
    ];

    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["solar"] = "solar-system", ["solarsystem"] = "solar-system", ["animal-cell"] = "cell", ["human-heart"] = "heart", ["piston"] = "engine",
        ["four-stroke-engine"] = "engine", ["double-helix"] = "dna", ["carbon-atom"] = "atom", ["human-eye"] = "eye", ["eyeball"] = "eye",
        ["step-down-transformer"] = "transformer", ["step-up-transformer"] = "transformer", ["stratovolcano"] = "volcano", ["plant"] = "plant-cell",
        ["nerve-cell"] = "neuron", ["earth"] = "earth-layers", ["earth's-layers"] = "earth-layers", ["layers-of-the-earth"] = "earth-layers",
        ["earth-structure"] = "earth-layers", ["motor"] = "dc-motor", ["electric-motor"] = "dc-motor", ["moon"] = "earth-moon",
        ["earth-and-moon"] = "earth-moon", ["moon-phases"] = "earth-moon", ["earth-moon-system"] = "earth-moon",
        ["simple-pendulum"] = "pendulum", ["wave"] = "transverse-wave", ["waves"] = "transverse-wave", ["gear"] = "gears", ["gear-train"] = "gears", ["cogs"] = "gears",
        ["magnet"] = "bar-magnet", ["magnetic-field"] = "bar-magnet", ["parts-of-a-flower"] = "flower", ["lung"] = "lungs", ["human-lungs"] = "lungs", ["respiratory-system"] = "lungs",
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
        // "node of ranvier" for "nodes of ranvier": the same words, singular or plural.
        static string Singular(string text) => string.Join(' ', text.Split(' ').Select(w => w.Length > 3 && w.EndsWith('s') ? w[..^1] : w));
        if (entry.Parts.FirstOrDefault(p => Singular(p) == Singular(wanted)) is { } same) return same;
        var stem = Regex.Replace(wanted, "(ia|ion|a|s|es)$", "");
        return entry.Parts.FirstOrDefault(p => p.StartsWith(stem, StringComparison.Ordinal) && stem.Length >= 4)
            ?? entry.Parts.FirstOrDefault(p => p.Contains(wanted, StringComparison.Ordinal) && wanted.Length >= 4);
    }

    /// <summary>Sent only with a question that asks for a drawing. The list of models is written from the catalogue, so the two cannot disagree.</summary>
    public static readonly string PromptSection =
        PromptOpening + string.Join('\n', ModelCatalogue.Select(e => $"{e.Id}: {string.Join(", ", e.Parts)}")) + ")\n\n" + PromptRest;

    private const string PromptOpening = """
        drawing:
        the user asked for a drawing. say briefly what it shows, then put ONE drawing at the very end of your answer between [DRAW] and [/DRAW]. the app draws it on their screen. never read the lines aloud, never say you can't draw, don't comment on what is on their screen unless the drawing is about it, and don't use [NOTES] or [OPERATE] for this. keep it small and correct: at most 12 boxes, or 40 shapes. one item per line, only these forms. ids are short lowercase words.

        FIRST check: if the user asks for one of the subjects below, always use the ready-made model, never shapes of your own:
        type: model
        model: heart
        show: left ventricle, aorta
        ("show" lists the parts you talk about, in the order you mention them; leave it out to name every part. model ids and their parts:

        """;

    private const string PromptRest = """
        building it up as you talk: when a drawing has three or more items, put a line with only the word step between its parts (2 to 6 parts, in the order you explain them), and say one short sentence for each part in that same order. the app shows each part as you say its sentence; you add nothing else to your speech. for a model, put each part's own "show:" line after a step line.

        flow chart, tree, graph, state machine, hierarchy:
        type: flow
        title: TCP handshake
        direction: down
        box a "Client sends SYN"
        round s "Start"
        diamond d "x > 0?"
        arrow a -> d "label"
        line a -- s
        (direction is down or right. the label on an arrow is optional. add the word amber at the end of a box line to highlight the part the user asked about.)

        messages between parties over time:
        type: sequence
        title: ...
        actor c "Client"
        actor s "Server"
        msg c -> s "SYN"
        note "connection is open"

        graph of a function:
        type: plot
        title: ...
        plot sin(x) from -6.28 to 6.28 "sin x"
        plot x^2 from -3 to 3 "x squared"
        mark crossings
        point 0,0 "origin"
        (one plot line per function, up to 3: "plot a and b" means two lines. never work out where curves cross, where they are zero, or where their peaks are: write "mark crossings", "mark roots" or "mark peaks" and the app calculates and labels those points exactly. use "point" only for a point the user gave you. formulas use x, + - * / ^, sin cos tan exp ln log sqrt abs, pi and e.)

        3D picture (molecules, vectors, solids, lattices, simple machines). units run about -3 to 3, y is up:
        type: scene3d
        title: Methane
        sphere c at 0,0,0 r 0.5 grey "carbon"
        box b at 1,0,0 size 1,1,1 blue
        cylinder p from 0,0,0 to 0,2,0 r 0.2 teal
        bond c h1
        arrow from 0,0,0 to 1,2,0 amber "v"
        label at 0,1.5,0 "text"
        axes
        surface sin(x)*cos(y) from -3 to 3
        cone k from 0,0,0 to 0,1,0 r 0.4 red
        ring o at 0,0,0 r 1.5 grey
        molecule: CH4
        lattice: fcc
        (for these, write only the one line, the app knows every position and angle. molecules: H2 O2 N2 HCl CO2 C2H2 H2O H2S SO2 O3 BF3 SO3 NH3 CH4 CCl4 SiH4 PCl5 SF6 C2H4 C2H6 C6H6. lattices: sc bcc fcc hcp diamond nacl cscl. draw any other molecule yourself.)
        (bond joins two named shapes with a stick. a ring lies flat, like an orbit. surface is height as a function of x and y, used on its own. add axes only for vectors, coordinates and surfaces, never for molecules or objects. colors: blue amber red green grey white teal. use amber for the part the user asked about.)
        motion, only when seeing it move helps (a spinning top, an orbit, a vibrating spring), at most 8, each naming a shape declared above:
        spin c
        spin c x seconds 4
        orbit m around e seconds 8
        pulse c
        move c to 1,0,0
        (spin turns a shape about its own middle, on axis y unless x or z is given. orbit carries it round a point or another shape. pulse makes it swell and shrink. move sends it there and back. seconds is one full cycle.)
        """;
}
