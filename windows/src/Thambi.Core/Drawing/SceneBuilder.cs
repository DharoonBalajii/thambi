using Thambi.Core.Design;

namespace Thambi.Core.Drawing;

/// <summary>A 3D description, a ready-made model or an opened file as a scene (DrawingSceneBuilder on the Mac).</summary>
public static class SceneBuilder
{
    public static SceneGraph? Build(DrawingContent content)
    {
        var graph = content switch
        {
            SceneContent scene => Scene(scene),
            ModelContent model => Model(model),
            MeshContent mesh => File(mesh),
            _ => null,
        };
        return graph;
    }

    public static DesignTokens.ThemedColor Themed(SceneColor color) => color switch
    {
        SceneColor.Blue => DesignTokens.Cool,
        SceneColor.Amber => DesignTokens.Accent,
        SceneColor.Red => DesignTokens.Destructive,
        SceneColor.Green => DesignTokens.Success,
        SceneColor.White => DesignTokens.DrawingWhite,
        SceneColor.Teal => DesignTokens.DrawingTeal,
        _ => DesignTokens.DrawingGrey,
    };

    // ---------------------------------------------------------------- shapes

    public static SceneNode Ball(Vector3D center, double radius, DesignTokens.ThemedColor color, bool isFlat = false, int step = 0) =>
        new() { Mesh = Mesh.Sphere(radius < 0.25), Color = color, IsFlat = isFlat, Position = center, Scale = new(radius, radius, radius), Step = step };

    public static SceneNode Stick(Vector3D from, Vector3D to, double radius, DesignTokens.ThemedColor color, int step = 0) =>
        Between(Mesh.Cylinder(radius, (to - from).Length, 18), from, to, color, step);

    public static SceneNode Between(Mesh mesh, Vector3D from, Vector3D to, DesignTokens.ThemedColor color, int step = 0) =>
        new() { Mesh = mesh, Color = color, Position = (from + to) * 0.5, Orientation = Placement.Upright(to - from), Step = step };

    public static SceneNode Arrow(Vector3D from, Vector3D to, DesignTokens.ThemedColor color, double radius = 0.035, int step = 0)
    {
        var length = (to - from).Length;
        var head = Math.Min(0.28, length * 0.35);
        var neck = length > 0 ? from + (to - from) * ((length - head) / length) : from;
        var group = new SceneNode { Step = step };
        group.Add(Stick(from, neck, radius, color));
        group.Add(Between(Mesh.Cone(0, radius * 3, head, 20), neck, to, color));
        return group;
    }

    private static SceneNode Node(SceneItem item)
    {
        switch (item)
        {
            case SphereItem s: return Ball(s.Center, s.Radius, Themed(s.Color));
            case BoxItem b: return new() { Mesh = Mesh.Box(new(Math.Abs(b.Size.X), Math.Abs(b.Size.Y), Math.Abs(b.Size.Z)), 0.03), Color = Themed(b.Color), Position = b.Center };
            case StickItem s: return Stick(s.From, s.To, s.Radius, Themed(s.Color));
            case ArrowItem a: return Arrow(a.From, a.To, Themed(a.Color));
            case ConeItem c: return Between(Mesh.Cone(0, c.Radius, (c.To - c.From).Length), c.From, c.To, Themed(c.Color));
            case RingItem r: return new() { Mesh = Mesh.Torus(r.Radius, Math.Max(0.012, r.Radius * 0.012)), Color = Themed(r.Color), IsFlat = true, Position = r.Center };
            default: return new SceneNode();
        }
    }

    /// <summary>Where an item's own label belongs: just above it, or at an arrow's tip.</summary>
    private static Vector3D LabelPlace(SceneItem item) => item switch
    {
        SphereItem s => s.Center with { Y = s.Center.Y + s.Radius + 0.12 },
        BoxItem b => b.Center with { Y = b.Center.Y + Math.Abs(b.Size.Y) / 2 + 0.12 },
        StickItem s => (s.From + s.To) * 0.5 + new Vector3D(0, s.Radius + 0.12, 0),
        ArrowItem a => a.To + new Vector3D(0, 0.14, 0),
        ConeItem c => c.To + new Vector3D(0, 0.14, 0),
        RingItem r => r.Center + new Vector3D(r.Radius, 0.14, 0),
        TextItem t => t.At,
        _ => Vector3D.Zero,
    };

    // ---------------------------------------------------------------- scenes

    private static SceneGraph Scene(SceneContent scene)
    {
        var graph = new SceneGraph();
        var holders = new List<SceneNode>();
        foreach (var item in scene.Items)
        {
            var holder = graph.Root.Add(new SceneNode { Step = item.Step });
            holder.Add(Node(item));
            holders.Add(holder);
            if (item.Label.Length > 0) graph.Labels.Add(new SceneLabel(item.Label, holder, LabelPlace(item), item.Step));
        }
        if (scene.Surface is { } surface && Mesh.Surface(surface) is { } hills)
            graph.Root.Add(new SceneNode { Mesh = hills, Color = DesignTokens.Cool });
        graph.Measure();
        foreach (var motion in scene.Motions)
        {
            if (motion.ItemIndex >= holders.Count) continue;
            holders[motion.ItemIndex].Animate = (node, t) => Play(motion, node, t);
            // An orbit sweeps a whole circle; keep all of it in view, not just where it starts.
            if (motion.Kind == MotionKind.Orbit)
                graph.Radius = Math.Max(graph.Radius, (motion.Point - graph.Center).Length + (motion.Center - motion.Point).Length + 0.4);
        }
        // Something moving on its own is easier to follow when the picture keeps still.
        graph.TurnsSlowly = scene.Motions.Count == 0;
        if (scene.ShowsAxes || scene.Surface is not null) AddAxes(graph);
        return graph;
    }

    private static void AddAxes(SceneGraph graph)
    {
        var reach = graph.Radius * 1.05;
        foreach (var (name, direction) in new[] { ("x", new Vector3D(1, 0, 0)), ("y", new Vector3D(0, 1, 0)), ("z", new Vector3D(0, 0, 1)) })
        {
            graph.Root.Add(Arrow(Vector3D.Zero, direction * reach, DesignTokens.TextTertiary, 0.015));
            graph.Labels.Add(new SceneLabel(name, graph.Root, direction * (reach * 1.06), 0));
        }
        var radius = graph.Radius;
        graph.Measure();
        graph.Radius = Math.Max(radius, graph.Radius);
    }

    private static void Play(SceneMotion motion, SceneNode node, double t)
    {
        var share = t / motion.Seconds;
        // Up for half the time and back for the other half, easing at both ends.
        var swing = (1 - Math.Cos(share * 2 * Math.PI)) / 2;
        switch (motion.Kind)
        {
            case MotionKind.Spin or MotionKind.Orbit:
                var angle = share * 2 * Math.PI;
                var pivot = motion.Kind == MotionKind.Spin ? motion.Center : motion.Point;
                node.Angles = motion.Axis switch { MotionAxis.X => new(angle, 0, 0), MotionAxis.Z => new(0, 0, angle), _ => new(0, angle, 0) };
                node.Position = pivot - Placement.Rotation(node.Angles).Turn(pivot);
                break;
            case MotionKind.Pulse:
                var size = 1 + 0.15 * swing;
                node.Scale = new(size, size, size);
                node.Position = motion.Center * (1 - size);
                break;
            case MotionKind.Move:
                node.Position = (motion.Point - motion.Center) * swing;
                break;
        }
    }

    // ---------------------------------------------------------------- models and files

    private static SceneGraph? Model(ModelContent request)
    {
        if (DrawingRules.ModelEntryFor(request.Id) is not { } entry || ReadyMadeModels.Build(request.Id) is not { } model) return null;
        var graph = new SceneGraph { SideLight = model.SideLight };
        graph.Root.Add(model.Root);
        graph.Measure();
        graph.TurnsSlowly = !graph.Moves;
        // Name the parts that were asked for; with none asked for, name them all.
        var parts = request.ShownParts.Count > 0 ? request.ShownParts : entry.Parts.Select(p => new ShownPart(p, 0)).ToList();
        foreach (var part in parts)
            if (model.Anchors.TryGetValue(part.Name, out var anchor))
                graph.Labels.Add(new SceneLabel(char.ToUpperInvariant(part.Name[0]) + part.Name[1..], anchor.Node, anchor.Offset, part.Step));
        return graph;
    }

    private static SceneGraph File(MeshContent content)
    {
        var graph = new SceneGraph();
        var node = graph.Root.Add(new SceneNode { Mesh = content.Mesh, Color = DesignTokens.DrawingTeal });
        // The size of the ready-made ones, with its middle in the middle.
        var (low, high) = (new Vector3D(double.MaxValue, double.MaxValue, double.MaxValue), new Vector3D(double.MinValue, double.MinValue, double.MinValue));
        foreach (var v in content.Mesh.Vertices)
        {
            low = new(Math.Min(low.X, v.X), Math.Min(low.Y, v.Y), Math.Min(low.Z, v.Z));
            high = new(Math.Max(high.X, v.X), Math.Max(high.Y, v.Y), Math.Max(high.Z, v.Z));
        }
        var scale = 2.2 / Math.Max((high - low).Length / 2, 1e-9);
        node.Scale = new(scale, scale, scale);
        node.Position = (low + high) * (-0.5 * scale);
        graph.Measure();
        return graph;
    }
}

/// <summary>A shape opened from the student's own file.</summary>
public sealed record MeshContent(Mesh Mesh) : DrawingContent;
