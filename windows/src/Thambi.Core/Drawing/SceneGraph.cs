using Thambi.Core.Design;

namespace Thambi.Core.Drawing;

/// <summary>Where something is and how it is turned and sized: three columns and an origin.</summary>
public readonly record struct Placement(Vector3D X, Vector3D Y, Vector3D Z, Vector3D Origin)
{
    public static readonly Placement Identity = new(new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), Vector3D.Zero);

    public Vector3D Turn(Vector3D v) => X * v.X + Y * v.Y + Z * v.Z;
    public Vector3D Apply(Vector3D p) => Turn(p) + Origin;
    public Placement After(Placement inner) => new(Turn(inner.X), Turn(inner.Y), Turn(inner.Z), Apply(inner.Origin));

    /// <summary>For normals: right even when a shape is stretched more one way than another.</summary>
    public Vector3D TurnNormal(Vector3D n) => (Y.Cross(Z) * n.X + Z.Cross(X) * n.Y + X.Cross(Y) * n.Z).Normalized();

    /// <summary>Roll, then yaw, then pitch, in radians (SceneKit's order, so the numbers are the Mac's).</summary>
    public static Placement Rotation(Vector3D angles)
    {
        var (sx, cx) = Math.SinCos(angles.X);
        var (sy, cy) = Math.SinCos(angles.Y);
        var (sz, cz) = Math.SinCos(angles.Z);
        Vector3D Turned(Vector3D v)
        {
            v = new(v.X * cz - v.Y * sz, v.X * sz + v.Y * cz, v.Z);
            v = new(v.X * cy + v.Z * sy, v.Y, -v.X * sy + v.Z * cy);
            return new(v.X, v.Y * cx - v.Z * sx, v.Y * sx + v.Z * cx);
        }
        return new(Turned(new(1, 0, 0)), Turned(new(0, 1, 0)), Turned(new(0, 0, 1)), Vector3D.Zero);
    }

    /// <summary>Turns "straight up" onto a direction.</summary>
    public static Placement Upright(Vector3D direction)
    {
        var up = direction.Normalized();
        var x = (Math.Abs(up.Y) < 0.99 ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0)).Cross(up).Normalized();
        return new(x, up, x.Cross(up), Vector3D.Zero);
    }
}

/// <summary>A shape (or a group) in a 3D drawing. <see cref="Animate"/> sets its pose for a moment in time; nothing else moves it.</summary>
public sealed class SceneNode
{
    public Mesh? Mesh { get; init; }
    public DesignTokens.ThemedColor Color { get; init; }
    /// <summary>Below 1 is a see-through shell: it never hides what is inside it.</summary>
    public double Opacity { get; init; } = 1;
    /// <summary>One plain colour, not shaded (the sun, orbit lines).</summary>
    public bool IsFlat { get; init; }
    public Vector3D Position { get; set; }
    public Vector3D Angles { get; set; }
    public Vector3D Scale { get; set; } = new(1, 1, 1);
    /// <summary>Used instead of <see cref="Angles"/> for sticks.</summary>
    public Placement? Orientation { get; set; }
    /// <summary>0 hides it (a spark between flashes, a part not shown yet).</summary>
    public double Visibility { get; set; } = 1;
    public int Step { get; init; }
    public Action<SceneNode, double>? Animate { get; set; }
    public List<SceneNode> Children { get; } = [];

    public SceneNode Add(SceneNode child)
    {
        Children.Add(child);
        return child;
    }

    public Placement Local
    {
        get
        {
            var turn = Orientation ?? Placement.Rotation(Angles);
            return new(turn.X * Scale.X, turn.Y * Scale.Y, turn.Z * Scale.Z, Position);
        }
    }

    public bool Moves => Animate is not null || Children.Any(c => c.Moves);
}

/// <summary>Text that always faces the viewer. It sits on <paramref name="Node"/>, so a label on a moving part follows it.</summary>
public sealed record SceneLabel(string Text, SceneNode Node, Vector3D Offset, int Step);

/// <summary>Everything in one 3D drawing, framed.</summary>
public sealed class SceneGraph
{
    public SceneNode Root { get; } = new();
    public List<SceneLabel> Labels { get; } = [];
    public Vector3D Center { get; set; }
    public double Radius { get; set; } = 1;
    /// <summary>Turns by itself, slowly, so its depth can be read. Off when something in it moves already.</summary>
    public bool TurnsSlowly { get; set; } = true;
    /// <summary>A second light from a fixed side (the Sun, for the Earth and Moon).</summary>
    public Vector3D? SideLight { get; set; }
    public bool Moves => Root.Moves;

    /// <summary>Sets every pose for a moment. Time 0 is the still picture.</summary>
    public void SetTime(double seconds) => SetTime(Root, seconds);

    private static void SetTime(SceneNode node, double seconds)
    {
        node.Animate?.Invoke(node, seconds);
        foreach (var child in node.Children) SetTime(child, seconds);
    }

    /// <summary>Every drawn node with its place in the world, skipping parts that are not shown yet.</summary>
    public IEnumerable<(SceneNode Node, Placement Placement, double Visibility)> Placed(int? partsShown = null) => Walk(Root, Placement.Identity, 1, partsShown);

    private static IEnumerable<(SceneNode, Placement, double)> Walk(SceneNode node, Placement parent, double visibility, int? partsShown)
    {
        if (partsShown is { } shown && node.Step >= shown) yield break;
        visibility *= node.Visibility;
        if (visibility <= 0.001) yield break;
        var placement = parent.After(node.Local);
        yield return (node, placement, visibility);
        foreach (var child in node.Children)
            foreach (var below in Walk(child, placement, visibility, partsShown)) yield return below;
    }

    public IEnumerable<(string Text, Vector3D Place)> PlacedLabels(int? partsShown = null)
    {
        var places = new Dictionary<SceneNode, Placement>(ReferenceEqualityComparer.Instance);
        foreach (var (node, placement, _) in Placed(partsShown)) places[node] = placement;
        foreach (var label in Labels)
            if ((partsShown is null || label.Step < partsShown) && places.TryGetValue(label.Node, out var placement))
                yield return (label.Text, placement.Apply(label.Offset));
    }

    /// <summary>How big is it, and where is its middle?</summary>
    public void Measure()
    {
        Vector3D low = new(double.MaxValue, double.MaxValue, double.MaxValue), high = low * -1;
        var points = Placed().Where(p => p.Node.Mesh is not null).SelectMany(p => p.Node.Mesh!.Vertices.Select(p.Placement.Apply)).ToArray();
        if (points.Length == 0) return;
        foreach (var p in points)
        {
            low = new(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z));
            high = new(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z));
        }
        var center = (low + high) * 0.5;
        Center = center;
        Radius = Math.Max(0.5, points.Max(p => (p - center).Length));
    }
}
