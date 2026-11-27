using System.Globalization;
using System.Text.RegularExpressions;

namespace Thambi.Core.Drawing;

/// <summary>Reads a drawing description (ThambiDrawing.parse). Unknown lines are skipped; nothing in it is ever run as code.</summary>
public static class DrawingParser
{
    public const int MaximumFlowNodes = 24;
    public const int MaximumFlowEdges = 48;
    public const int MaximumSequenceEvents = 24;
    public const int MaximumSceneItems = 120;
    public const int MaximumSceneMotions = 8;
    public const int MaximumLabelCharacters = 60;

    private sealed record Token(string Text, bool IsQuoted);

    /// <summary>Null when nothing drawable is left.</summary>
    public static DrawingDescription? Parse(string source) => ParseCore(source) is { } drawing ? drawing with { Source = source } : null;

    private static DrawingDescription? ParseCore(string source)
    {
        if (source.Length > DrawingRules.MaximumSourceCharacters) source = source[..DrawingRules.MaximumSourceCharacters];
        string kind = "", title = "";
        var nodes = new List<FlowNode>();
        var edges = new List<FlowEdge>();
        var isHorizontal = false;
        var actors = new List<SequenceActor>();
        var events = new List<SequenceEvent>();
        var curves = new List<PlotCurve>();
        var points = new List<PlotPoint>();
        var marks = new List<PlotMark>();
        var items = new List<SceneItem>();
        var showsAxes = false;
        SceneSurface? surface = null;
        var centers = new Dictionary<string, Vector3D>();
        var itemNames = new Dictionary<string, int>();
        var pendingBonds = new List<(string First, string Second, int Step)>();
        var pendingMotions = new List<(MotionKind Kind, string[] Words)>();
        DrawingRules.ModelEntry? model = null;
        var shown = new List<ShownPart>();
        var step = 0;
        var stepHasContent = false;

        void Add(SceneItem item, string? name = null, Vector3D? center = null)
        {
            if (name?.ToLowerInvariant() is { } key && center is { } place && key is not ("at" or "from" or "to") && !itemNames.ContainsKey(key))
            {
                itemNames[key] = items.Count;
                centers.TryAdd(key, place);
            }
            items.Add(item);
        }

        foreach (var rawLine in source.Split('\n', '\r'))
        {
            // "0, 1, 2" reads as one set of coordinates; a quoted label keeps its own spacing.
            var line = string.Join('"', rawLine.Trim().Split('"').Select((part, i) => i % 2 == 0 ? Regex.Replace(part, @",\s+", ",") : part));
            if (line.Length == 0 || line[0] is '(' or '#') continue;
            var lower = line.ToLowerInvariant();

            if (lower.StartsWith("type:", StringComparison.Ordinal)) { kind = After("type:", line).ToLowerInvariant(); continue; }
            if (lower.StartsWith("title:", StringComparison.Ordinal)) { title = Clipped(After("title:", line)); continue; }
            if (lower.StartsWith("direction:", StringComparison.Ordinal)) { isHorizontal = After("direction:", line).StartsWith("r", StringComparison.OrdinalIgnoreCase); continue; }
            if (Regex.IsMatch(lower, @"^step\s*\d*:?$"))
            {
                if (stepHasContent && step < 11) { step++; stepHasContent = false; }
                continue;
            }
            if (lower.StartsWith("model:", StringComparison.Ordinal))
            {
                if (DrawingRules.ModelEntryFor(After("model:", line)) is { } entry) { model = entry; shown.Clear(); }
                continue;
            }
            if (lower.StartsWith("show:", StringComparison.Ordinal))
            {
                if (model is null) continue;
                foreach (var name in After("show:", line).Split(','))
                {
                    if (DrawingRules.MatchedPart(name, model) is not { } part || shown.Any(s => s.Name == part)) continue;
                    shown.Add(new ShownPart(part, step));
                    stepHasContent = true;
                }
                continue;
            }
            if (lower.StartsWith("molecule:", StringComparison.Ordinal) || lower.StartsWith("lattice:", StringComparison.Ordinal))
            {
                var isMolecule = lower[0] == 'm';
                var name = After(isMolecule ? "molecule:" : "lattice:", line);
                var structure = isMolecule ? Molecules.MoleculeNamed(name) : Molecules.LatticeNamed(name);
                var shapes = structure is null ? [] : Molecules.Items(structure, step);
                if (shapes.Count == 0 || items.Count + shapes.Count > MaximumSceneItems) continue;
                foreach (var shape in shapes) Add(shape);
                if (title.Length == 0) title = structure!.Title;
                stepHasContent = true;
                continue;
            }
            var stepHadContent = stepHasContent;
            stepHasContent = true;

            var tokens = Tokenize(line);
            if (tokens.Count == 0) continue;
            var keyword = tokens[0].Text.ToLowerInvariant();
            var words = tokens.Where(t => !t.IsQuoted).Select(t => t.Text).ToArray();
            var quoted = tokens.FirstOrDefault(t => t.IsQuoted) is { } label ? Clipped(label.Text) : "";
            var name1 = words.Length > 1 ? words[1] : null;
            var isScene = kind is "scene3d" or "";
            var hasRoom = items.Count < MaximumSceneItems;

            switch (keyword)
            {
                case "box" when kind == "scene3d":
                    if (!hasRoom || VectorAfter("at", words) is not { } boxCenter) break;
                    if (name1 is not null) centers[name1.ToLowerInvariant()] = boxCenter;
                    Add(new BoxItem(boxCenter, VectorAfter("size", words) ?? new Vector3D(1, 1, 1), ColorIn(words, SceneColor.Blue), quoted, step), name1, boxCenter);
                    break;
                case "box" or "round" or "diamond":
                    if (name1 is null || nodes.Count >= MaximumFlowNodes || nodes.Any(n => n.Id == name1.ToLowerInvariant())) break;
                    nodes.Add(new FlowNode(name1.ToLowerInvariant(), quoted.Length == 0 ? name1 : quoted,
                        keyword switch { "round" => NodeShape.Round, "diamond" => NodeShape.Diamond, _ => NodeShape.Box },
                        words.Skip(2).Any(w => w.Equals("amber", StringComparison.OrdinalIgnoreCase)), step));
                    break;
                case "arrow" or "line" when kind == "scene3d":
                    if (!hasRoom || PointAfter("from", words, centers) is not { } from || PointAfter("to", words, centers) is not { } to) break;
                    Add(keyword == "arrow"
                        ? new ArrowItem(from, to, ColorIn(words, SceneColor.Amber), quoted, step)
                        : new StickItem(from, to, 0.03, ColorIn(words, SceneColor.Grey), quoted, step));
                    break;
                case "arrow" or "line":
                    if (edges.Count < MaximumFlowEdges && EdgeIn(words, quoted, keyword == "arrow") is { } edge) edges.Add(edge with { Step = step });
                    break;

                case "actor":
                    if (name1 is null || actors.Count >= 8 || actors.Any(a => a.Id == name1.ToLowerInvariant())) break;
                    actors.Add(new SequenceActor(name1.ToLowerInvariant(), quoted.Length == 0 ? name1 : quoted));
                    break;
                case "msg" or "message":
                    if (events.Count < MaximumSequenceEvents && EdgeIn(words, quoted, true) is { } message) events.Add(new SequenceEvent(message.From, message.To, message.Label, step));
                    break;
                case "note":
                    if (quoted.Length > 0 && events.Count < MaximumSequenceEvents) events.Add(new SequenceEvent(null, null, quoted, step));
                    break;

                case "plot":
                {
                    if (curves.Count >= 3) break;
                    var (text, low, high) = FormulaAndRange(words.Skip(1), -5, 5);
                    if (Formula.Parse(Regex.Replace(text, @"^\s*y\s*=", "")) is { } formula) curves.Add(new PlotCurve(formula, quoted, low, high, step));
                    break;
                }
                case "mark":
                    foreach (var word in words.Skip(1).Select(w => w.ToLowerInvariant()))
                    {
                        PlotMark? mark = word.StartsWith("root", StringComparison.Ordinal) || word.StartsWith("zero", StringComparison.Ordinal) ? PlotMark.Roots
                            : word.StartsWith("cross", StringComparison.Ordinal) || word.StartsWith("intersect", StringComparison.Ordinal) ? PlotMark.Crossings
                            : word.StartsWith("peak", StringComparison.Ordinal) || word.StartsWith("turn", StringComparison.Ordinal)
                                || word.StartsWith("max", StringComparison.Ordinal) || word.StartsWith("min", StringComparison.Ordinal) ? PlotMark.Peaks : null;
                        if (mark is { } known && !marks.Contains(known)) marks.Add(known);
                    }
                    break;
                case "point":
                {
                    if (points.Count >= 12 || name1 is null) break;
                    var parts = name1.Split(',').Select(NumberIn).OfType<double>().ToArray();
                    if (parts.Length == 2) points.Add(new PlotPoint(parts[0], parts[1], quoted, step));
                    break;
                }

                case "sphere":
                {
                    if (!hasRoom || VectorAfter("at", words) is not { } center) break;
                    if (name1 is not null) centers[name1.ToLowerInvariant()] = center;
                    Add(new SphereItem(center, Math.Clamp(ScalarAfter("r", words) ?? 0.4, 0.03, 3), ColorIn(words, SceneColor.Blue), quoted, step), name1, center);
                    break;
                }
                case "cylinder":
                {
                    if (!hasRoom || PointAfter("from", words, centers) is not { } a || PointAfter("to", words, centers) is not { } b) break;
                    Add(new StickItem(a, b, Math.Clamp(ScalarAfter("r", words) ?? 0.15, 0.02, 2), ColorIn(words, SceneColor.Teal), quoted, step), name1, (a + b) * 0.5);
                    break;
                }
                case "cone":
                {
                    if (!isScene || !hasRoom || PointAfter("from", words, centers) is not { } a || PointAfter("to", words, centers) is not { } b || a == b) break;
                    Add(new ConeItem(a, b, Math.Clamp(ScalarAfter("r", words) ?? 0.3, 0.02, 2), ColorIn(words, SceneColor.Red), quoted, step), name1, (a + b) * 0.5);
                    break;
                }
                case "ring":
                {
                    if (!isScene || !hasRoom) break;
                    var center = VectorAfter("at", words) ?? Vector3D.Zero;
                    Add(new RingItem(center, Math.Clamp(ScalarAfter("r", words) ?? 1, 0.1, 6), ColorIn(words, SceneColor.Grey), quoted, step), name1, center);
                    break;
                }
                case "spin" or "orbit" or "pulse" or "move":
                    // Worked out at the end (a motion may name a later shape), and never a part of its own.
                    if (name1 is not null && pendingMotions.Count < MaximumSceneMotions * 2) pendingMotions.Add((Enum.Parse<MotionKind>(keyword, ignoreCase: true), words));
                    stepHasContent = stepHadContent;
                    break;
                case "bond":
                    if (words.Length >= 3) pendingBonds.Add((words[1].ToLowerInvariant(), words[2].ToLowerInvariant(), step));
                    break;
                case "label":
                    if (!hasRoom || quoted.Length == 0) break;
                    if (VectorAfter("at", words) is { } position) Add(new TextItem(position, quoted, step));
                    else if (name1 is not null && centers.TryGetValue(name1.ToLowerInvariant(), out var near)) Add(new TextItem(near with { Y = near.Y + 0.6 }, quoted, step));
                    break;
                case "axes":
                    showsAxes = true;
                    break;
                case "surface":
                {
                    var (text, low, high) = FormulaAndRange(words.Skip(1), -3, 3);
                    if (Formula.Parse(Regex.Replace(text, @"^\s*z\s*=", "")) is { } formula) surface = new SceneSurface(formula, low, high);
                    break;
                }
            }
        }

        // Bonds may be written before the shapes they join.
        foreach (var (first, second, bondStep) in pendingBonds)
            if (items.Count < MaximumSceneItems && centers.TryGetValue(first, out var a) && centers.TryGetValue(second, out var b))
                items.Add(new StickItem(a, b, 0.07, SceneColor.Grey, "", bondStep));
        var motions = new List<SceneMotion>();
        foreach (var (motionKind, words) in pendingMotions)
            if (motions.Count < MaximumSceneMotions && Motion(motionKind, words, itemNames, centers) is { } motion && motions.All(m => m.ItemIndex != motion.ItemIndex))
                motions.Add(motion);
        // Arrows that name boxes nobody declared would float in space: drop them.
        var nodeIds = nodes.Select(n => n.Id).ToHashSet();
        edges.RemoveAll(e => !nodeIds.Contains(e.From) || !nodeIds.Contains(e.To) || e.From == e.To);
        var actorIds = actors.Select(a => a.Id).ToHashSet();
        events.RemoveAll(e => !e.IsNote && (!actorIds.Contains(e.From!) || !actorIds.Contains(e.To!)));

        DrawingContent? flow = nodes.Count > 0 ? new FlowContent(nodes, edges, isHorizontal) : null;
        DrawingContent? sequence = actors.Count >= 2 && events.Count > 0 ? new SequenceContent(actors, events) : null;
        DrawingContent? plot = curves.Count > 0 ? new PlotContent(curves, points, marks) : null;
        DrawingContent? scene = items.Count > 0 || surface is not null ? new SceneContent(items, showsAxes, surface, motions) : null;
        var other = scene ?? plot ?? sequence ?? flow;

        DrawingContent? content;
        if (model is not null && (kind == "model" || other is null))
        {
            content = new ModelContent(model.Id, shown);
            if (title.Length == 0) title = model.Title;
        }
        else
        {
            // Trust the stated type when it has content; otherwise use whatever was described.
            content = kind switch { "flow" => flow, "sequence" => sequence, "plot" => plot, "scene3d" => scene, _ => null } ?? other;
        }
        return content is null ? null : new DrawingDescription(title, content, StepCount(content));
    }

    /// <summary>The number of parts actually used by what will be drawn.</summary>
    public static int StepCount(DrawingContent content) => 1 + (content switch
    {
        FlowContent flow => flow.Nodes.Select(n => n.Step).Concat(flow.Edges.Select(e => e.Step)),
        SequenceContent sequence => sequence.Events.Select(e => e.Step),
        PlotContent plot => plot.Curves.Select(c => c.Step).Concat(plot.Points.Select(p => p.Step)),
        SceneContent scene => scene.Items.Select(i => i.Step),
        ModelContent model => model.ShownParts.Select(p => p.Step),
        _ => [],
    }).DefaultIfEmpty(0).Max();

    /// <summary>An arrow can only appear once both of its boxes have.</summary>
    public static int EffectiveStep(FlowEdge edge, FlowContent flow) =>
        Math.Max(edge.Step, flow.Nodes.Where(n => n.Id == edge.From || n.Id == edge.To).Select(n => n.Step).DefaultIfEmpty(0).Max());

    // ---------------------------------------------------------------- helpers

    /// <summary>Splits on spaces, keeping "quoted text" (straight or curly quotes) as one token.</summary>
    private static List<Token> Tokenize(string line)
    {
        var tokens = new List<Token>();
        var current = "";
        var isQuoted = false;
        foreach (var character in line)
        {
            if (character is '"' or '“' or '”')
            {
                if (isQuoted || current.Length > 0) tokens.Add(new Token(current, isQuoted));
                current = "";
                isQuoted = !isQuoted;
            }
            else if (character == ' ' && !isQuoted)
            {
                if (current.Length > 0) tokens.Add(new Token(current, false));
                current = "";
            }
            else
            {
                current += character;
            }
        }
        if (current.Length > 0) tokens.Add(new Token(current, isQuoted));
        return tokens;
    }

    private static string After(string prefix, string line) => line[prefix.Length..].Trim();

    private static string Clipped(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length > MaximumLabelCharacters ? trimmed[..MaximumLabelCharacters] : trimmed;
    }

    private static double? Decimal(string text) =>
        double.TryParse(text.Replace("−", "-"), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    /// <summary>A number, or a constant formula such as "2pi" or "pi/2" (plot limits).</summary>
    private static double? NumberIn(string text) => Decimal(text) ?? Formula.Parse(text)?.Value(0, 0);

    private static (string Formula, double Low, double High) FormulaAndRange(IEnumerable<string> words, double low, double high)
    {
        var text = string.Join(' ', words);
        var match = Regex.Match(text, @"\bfrom\s+(\S+)\s+to\s+(\S+)\s*$");
        if (!match.Success) return (text, low, high);
        if (NumberIn(match.Groups[1].Value) is { } first && NumberIn(match.Groups[2].Value) is { } second && first < second) (low, high) = (first, second);
        return (text[..match.Index], low, high);
    }

    private static Vector3D? Vector(string text)
    {
        var parts = text.Split(',').Select(Decimal).ToArray();
        return parts.Length == 3 && parts.All(p => p is { } v && Math.Abs(v) <= 50) ? new Vector3D(parts[0]!.Value, parts[1]!.Value, parts[2]!.Value) : null;
    }

    private static string? WordAfter(string keyword, string[] words)
    {
        var index = Array.FindIndex(words, w => w.Equals(keyword, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < words.Length ? words[index + 1] : null;
    }

    private static Vector3D? VectorAfter(string keyword, string[] words) => WordAfter(keyword, words) is { } word ? Vector(word) : null;

    /// <summary>A point given as coordinates or as the name of a shape already placed.</summary>
    private static Vector3D? PointAfter(string keyword, string[] words, Dictionary<string, Vector3D> centers) =>
        WordAfter(keyword, words) is not { } word ? null : Vector(word) ?? (centers.TryGetValue(word.ToLowerInvariant(), out var center) ? center : null);

    private static double? ScalarAfter(string keyword, string[] words) => WordAfter(keyword, words) is { } word ? Decimal(word) : null;

    private static SceneColor ColorIn(string[] words, SceneColor otherwise)
    {
        foreach (var word in words.Reverse())
        {
            var name = word.Equals("gray", StringComparison.OrdinalIgnoreCase) ? "grey" : word;
            if (name.All(char.IsLetter) && Enum.TryParse<SceneColor>(name, ignoreCase: true, out var color)) return color;
        }
        return otherwise;
    }

    /// <summary>"a -> b", "a->b", "a -- b".</summary>
    private static FlowEdge? EdgeIn(string[] words, string label, bool hasArrow)
    {
        var joined = string.Join(' ', words.Skip(1));
        var match = Regex.Match(joined, @"\s*(-->|->|→|--|—)\s*");
        if (!match.Success) return null;
        var from = joined[..match.Index].Trim().ToLowerInvariant();
        var to = joined[(match.Index + match.Length)..].Trim().Split(' ')[0].ToLowerInvariant();
        return from.Length == 0 || to.Length == 0 || from.Contains(' ') ? null : new FlowEdge(from, to, label, hasArrow);
    }

    private static SceneMotion? Motion(MotionKind kind, string[] words, Dictionary<string, int> names, Dictionary<string, Vector3D> centers)
    {
        var name = words[1].ToLowerInvariant();
        if (!names.TryGetValue(name, out var index) || !centers.TryGetValue(name, out var center)) return null;
        var axis = words.Skip(2).Select(w => w.ToLowerInvariant()).FirstOrDefault(w => w is "x" or "y" or "z") switch { "x" => MotionAxis.X, "z" => MotionAxis.Z, _ => MotionAxis.Y };
        var usual = kind switch { MotionKind.Spin => 6, MotionKind.Orbit => 8, MotionKind.Pulse => 1.6, _ => 3.0 };
        var seconds = Math.Clamp(ScalarAfter("seconds", words) ?? usual, 1, 60);
        var point = center;
        if (kind is MotionKind.Orbit or MotionKind.Move)
        {
            if (PointAfter(kind == MotionKind.Orbit ? "around" : "to", words, centers) is not { } target || target == center) return null;
            point = target;
        }
        return new SceneMotion(index, kind, center, point, axis, seconds);
    }
}
