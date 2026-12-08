using Thambi.Core.Design;

namespace Thambi.Core.Drawing;

/// <summary>
/// The ready-made 3D models, from the same numbers as ThambiModels.swift: built here from spheres,
/// tubes and rings, so nothing is borrowed, licensed or downloaded. They are teaching schematics,
/// simplified on purpose. The catalogue of part names is DrawingRules.ModelCatalogue; a test checks
/// every promised part has a place here.
/// </summary>
public static partial class ReadyMadeModels
{
    public sealed record PartAnchor(SceneNode Node, Vector3D Offset);

    public sealed class Built
    {
        public SceneNode Root { get; } = new();
        public Dictionary<string, PartAnchor> Anchors { get; } = [];
        public Vector3D? SideLight { get; init; }
    }

    public static Built? Build(string id) => id switch
    {
        "heart" => Heart(),
        "cell" => Cell(),
        "engine" => Engine(),
        "dna" => Dna(),
        "atom" => CarbonAtom(),
        "solar-system" => SolarSystem(),
        "plant-cell" => PlantCell(),
        "neuron" => Neuron(),
        "earth-layers" => EarthLayers(),
        "dc-motor" => Motor(),
        "eye" => Eye(),
        "transformer" => Transformer(),
        "volcano" => Volcano(),
        "earth-moon" => EarthAndMoon(),
        "pendulum" => Pendulum(),
        "transverse-wave" => TransverseWave(),
        "gears" => Gears(),
        "bar-magnet" => BarMagnet(),
        "flower" => Flower(),
        "lungs" => Lungs(),
        _ => null,
    };

    // ---------------------------------------------------------------- building blocks

    private static readonly DesignTokens.ThemedColor red = DesignTokens.Destructive, blue = DesignTokens.Cool, deepBlue = DesignTokens.CoolDeep, amber = DesignTokens.Accent,
        green = DesignTokens.Success, grey = DesignTokens.DrawingGrey, white = DesignTokens.DrawingWhite, teal = DesignTokens.DrawingTeal, line = DesignTokens.BorderStrong;

    private static Vector3D P(double x, double y, double z) => new(x, y, z);

    private static SceneNode Solid(Mesh mesh, DesignTokens.ThemedColor color, Vector3D at = default, Vector3D angles = default, double opacity = 1, bool flat = false) =>
        new() { Mesh = mesh, Color = color, Position = at, Angles = angles, Opacity = opacity, IsFlat = flat };

    /// <summary>A ball stretched to the given half-sizes.</summary>
    private static SceneNode Ellipsoid(Vector3D at, Vector3D radii, DesignTokens.ThemedColor color, double opacity = 1) =>
        new() { Mesh = Mesh.Sphere(), Color = color, Opacity = opacity, Position = at, Scale = radii };

    private static SceneNode Ball(Vector3D at, double radius, DesignTokens.ThemedColor color, bool flat = false) => SceneBuilder.Ball(at, radius, color, flat);

    private static SceneNode Stick(Vector3D from, Vector3D to, double radius, DesignTokens.ThemedColor color) => SceneBuilder.Stick(from, to, radius, color);

    private static SceneNode Cone(Vector3D from, Vector3D to, double radius, DesignTokens.ThemedColor color) => SceneBuilder.Between(Mesh.Cone(0, radius, (to - from).Length, 16), from, to, color);

    /// <summary>A bendy pipe through the given points.</summary>
    private static SceneNode Tube(Vector3D[] through, double radius, DesignTokens.ThemedColor color)
    {
        var group = new SceneNode();
        for (var i = 0; i < through.Length; i++)
        {
            group.Add(Ball(through[i], radius, color));
            if (i > 0) group.Add(Stick(through[i - 1], through[i], radius, color));
        }
        return group;
    }

    private static SceneNode RoundedBox(Vector3D at, Vector3D size, double chamfer, DesignTokens.ThemedColor color, double opacity = 1) => Solid(Mesh.Box(size, chamfer), color, at, opacity: opacity);

    private static SceneNode Capsule(Vector3D at, double radius, double length, Vector3D angles, DesignTokens.ThemedColor color) => Solid(Mesh.Capsule(radius, length), color, at, angles);

    private static SceneNode Ring(double radius, double thickness, DesignTokens.ThemedColor color, Vector3D at = default, Vector3D angles = default, bool flat = true) =>
        Solid(Mesh.Torus(radius, thickness), color, at, angles, flat: flat);

    private static void Turning(SceneNode node, double seconds, double start = 0, bool aboutZ = false) =>
        node.Animate = (n, t) => n.Angles = aboutZ ? P(0, 0, start + t * 2 * Math.PI / seconds) : P(0, start + t * 2 * Math.PI / seconds, 0);

    /// <summary>A value at a moment of a loop, straight lines between the given times.</summary>
    private static double Loop(double t, params (double At, double Value)[] keys)
    {
        t %= keys[^1].At;
        for (var i = 1; i < keys.Length; i++)
            if (t <= keys[i].At)
            {
                var span = keys[i].At - keys[i - 1].At;
                return span <= 0 ? keys[i].Value : keys[i - 1].Value + (keys[i].Value - keys[i - 1].Value) * (t - keys[i - 1].At) / span;
            }
        return keys[^1].Value;
    }

    /// <summary>Along a path of stops, each reached at its time.</summary>
    private static Vector3D Along(double t, params (double At, Vector3D Place)[] stops) => P(
        Loop(t, stops.Select(s => (s.At, s.Place.X)).ToArray()), Loop(t, stops.Select(s => (s.At, s.Place.Y)).ToArray()), Loop(t, stops.Select(s => (s.At, s.Place.Z)).ToArray()));

    /// <summary>The same "random" numbers every time, so a model looks the same on every computer and in tests.</summary>
    private sealed class SteadyRandom(ulong state)
    {
        public double Next()
        {
            state = unchecked(state * 6364136223846793005 + 1442695040888963407);
            return (state >> 33) % 1_000_000 / 1_000_000.0;
        }

        public Vector3D PointInBall(double radius)
        {
            while (true)
            {
                double x = Next() * 2 - 1, y = Next() * 2 - 1, z = Next() * 2 - 1;
                if (x * x + y * y + z * z <= 1) return P(x * radius, y * radius, z * radius);
            }
        }
    }
}
