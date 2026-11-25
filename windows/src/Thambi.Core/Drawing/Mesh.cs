namespace Thambi.Core.Drawing;

/// <summary>Triangles with one normal per corner. Every shape the app draws is made here, in code: there are no model files to license or download.</summary>
public sealed class Mesh(Vector3D[] vertices, Vector3D[] normals, int[] triangles)
{
    public Vector3D[] Vertices { get; } = vertices;
    public Vector3D[] Normals { get; } = normals;
    public int[] Triangles { get; } = triangles;

    private static readonly Mesh UnitSphere = Lathe([Arc(0, 0, 1, -90, 90, 20)], 36);
    private static readonly Mesh SmallSphere = Lathe([Arc(0, 0, 1, -90, 90, 10)], 18);

    /// <summary>Radius 1. Small balls get fewer triangles; nobody can see the difference.</summary>
    public static Mesh Sphere(bool isSmall = false) => isSmall ? SmallSphere : UnitSphere;

    /// <summary>Standing on y, centred on the origin, closed at both ends.</summary>
    public static Mesh Cylinder(double radius, double height, int segments = 24) => Cone(radius, radius, height, segments);

    public static Mesh Cone(double topRadius, double bottomRadius, double height, int segments = 32)
    {
        var half = height / 2;
        var slope = new Vector3D(height, bottomRadius - topRadius, 0).Normalized();
        var profiles = new List<ProfilePoint[]>
        {
            new ProfilePoint[] { new(bottomRadius, -half, slope.X, slope.Y), new(topRadius, half, slope.X, slope.Y) },
            new ProfilePoint[] { new(0, -half, 0, -1), new(bottomRadius, -half, 0, -1) },
        };
        if (topRadius > 0) profiles.Add([new(topRadius, half, 0, 1), new(0, half, 0, 1)]);
        return Lathe(profiles, segments);
    }

    /// <summary>A pipe with a hole, standing on y.</summary>
    public static Mesh Tube(double inner, double outer, double height, int segments = 48)
    {
        var half = height / 2;
        return Lathe(
        [
            [new(outer, -half, 1, 0), new(outer, half, 1, 0)],
            [new(outer, half, 0, 1), new(inner, half, 0, 1)],
            [new(inner, half, -1, 0), new(inner, -half, -1, 0)],
            [new(inner, -half, 0, -1), new(outer, -half, 0, -1)],
        ], segments);
    }

    /// <summary>A ring lying flat.</summary>
    public static Mesh Torus(double radius, double thickness, int segments = 72, int around = 8) => Lathe([Arc(radius, 0, thickness, -180, 180, around)], segments);

    /// <summary>A rod with rounded ends, standing on y; <paramref name="length"/> includes the ends.</summary>
    public static Mesh Capsule(double radius, double length)
    {
        var half = Math.Max(0, length / 2 - radius);
        return Lathe([[.. Arc(0, -half, radius, -90, 0, 6), .. Arc(0, half, radius, 0, 90, 6)]], 20);
    }

    /// <summary>A box; a chamfer rounds its edges.</summary>
    public static Mesh Box(Vector3D size, double chamfer = 0)
    {
        var half = size * 0.5;
        chamfer = Math.Min(chamfer, Math.Min(half.X, Math.Min(half.Y, half.Z)));
        var vertices = new List<Vector3D>();
        var normals = new List<Vector3D>();
        var triangles = new List<int>();
        for (var axis = 0; axis < 3; axis++)
            foreach (var side in new[] { -1.0, 1.0 })
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                double[] a = Steps(Part(half, u), chamfer), b = Steps(Part(half, v), chamfer);
                var start = vertices.Count;
                foreach (var y in b)
                    foreach (var x in a)
                    {
                        var corner = Place(axis, side * Part(half, axis), u, x, v, y);
                        var normal = Place(axis, side, u, 0, v, 0);
                        if (chamfer > 0)
                        {
                            // The nearest point of a box smaller by the chamfer, and out from there.
                            var inner = new Vector3D(Inside(corner.X, half.X - chamfer), Inside(corner.Y, half.Y - chamfer), Inside(corner.Z, half.Z - chamfer));
                            normal = (corner - inner).Normalized();
                            corner = inner + normal * chamfer;
                        }
                        vertices.Add(corner);
                        normals.Add(normal);
                    }
                for (var row = 0; row + 1 < b.Length; row++)
                    for (var column = 0; column + 1 < a.Length; column++)
                    {
                        var i = start + row * a.Length + column;
                        triangles.AddRange([i, i + a.Length, i + 1, i + 1, i + a.Length, i + a.Length + 1]);
                    }
            }
        return new Mesh(vertices.ToArray(), normals.ToArray(), triangles.ToArray());
    }

    private static double Part(Vector3D v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
    private static double Inside(double value, double limit) => Math.Clamp(value, -limit, limit);
    private static double[] Steps(double half, double chamfer) => chamfer <= 0
        ? [-half, half]
        : [.. Enumerable.Range(0, 5).Select(i => -half + chamfer * i / 4), .. Enumerable.Range(0, 5).Select(i => half - chamfer + chamfer * i / 4)];

    private static Vector3D Place(int axis, double w, int u, double x, int v, double y)
    {
        Span<double> parts = [0, 0, 0];
        parts[axis] = w;
        parts[u] = x;
        parts[v] = y;
        return new Vector3D(parts[0], parts[1], parts[2]);
    }

    // ---------------------------------------------------------------- turned shapes

    private readonly record struct ProfilePoint(double Radius, double Y, double NormalRadius, double NormalY);

    private static ProfilePoint[] Arc(double centerRadius, double centerY, double radius, double fromDegrees, double toDegrees, int steps) =>
        Enumerable.Range(0, steps + 1).Select(i =>
        {
            var angle = (fromDegrees + (toDegrees - fromDegrees) * i / steps) * Math.PI / 180;
            return new ProfilePoint(centerRadius + radius * Math.Cos(angle), centerY + radius * Math.Sin(angle), Math.Cos(angle), Math.Sin(angle));
        }).ToArray();

    /// <summary>Profiles turned about the y axis. Each profile is smooth along itself and sharp against the next.</summary>
    private static Mesh Lathe(IReadOnlyList<ProfilePoint[]> profiles, int segments)
    {
        var vertices = new List<Vector3D>();
        var normals = new List<Vector3D>();
        var triangles = new List<int>();
        foreach (var profile in profiles)
        {
            var start = vertices.Count;
            for (var s = 0; s <= segments; s++)
            {
                var (sin, cos) = Math.SinCos(s * 2 * Math.PI / segments);
                foreach (var p in profile)
                {
                    vertices.Add(new Vector3D(p.Radius * cos, p.Y, p.Radius * sin));
                    normals.Add(new Vector3D(p.NormalRadius * cos, p.NormalY, p.NormalRadius * sin));
                }
            }
            for (var s = 0; s < segments; s++)
                for (var i = 0; i + 1 < profile.Length; i++)
                {
                    int a = start + s * profile.Length + i, b = a + profile.Length;
                    triangles.AddRange([a, a + 1, b, b, a + 1, b + 1]);
                }
        }
        return new Mesh(vertices.ToArray(), normals.ToArray(), triangles.ToArray());
    }

    /// <summary>The hills of z = f(x, y), five units wide and never taller than half that, or null where nothing can be drawn.</summary>
    public static Mesh? Surface(SceneSurface surface)
    {
        const int steps = 44;
        const double width = 5.0;
        var span = surface.Maximum - surface.Minimum;
        var heights = new double?[(steps + 1) * (steps + 1)];
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        for (var row = 0; row <= steps; row++)
            for (var column = 0; column <= steps; column++)
            {
                if (surface.Formula.Value(surface.Minimum + span * column / steps, surface.Minimum + span * row / steps) is not { } value || Math.Abs(value) >= 1e6) continue;
                heights[row * (steps + 1) + column] = value;
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }
        if (!double.IsFinite(low)) return null;
        var scale = high - low < 1e-9 ? 1 : Math.Min(width / Math.Max(span, 1e-9), width * 0.5 / (high - low));
        var middle = (high + low) / 2;
        var vertices = heights.Select((h, i) => new Vector3D(-width / 2 + width * (i % (steps + 1)) / steps, ((h ?? middle) - middle) * scale, -width / 2 + width * (i / (steps + 1)) / steps)).ToArray();
        var normals = new Vector3D[vertices.Length];
        for (var row = 0; row <= steps; row++)
            for (var column = 0; column <= steps; column++)
            {
                Vector3D left = vertices[row * (steps + 1) + Math.Max(0, column - 1)], right = vertices[row * (steps + 1) + Math.Min(steps, column + 1)];
                Vector3D near = vertices[Math.Max(0, row - 1) * (steps + 1) + column], far = vertices[Math.Min(steps, row + 1) * (steps + 1) + column];
                normals[row * (steps + 1) + column] = (far - near).Cross(right - left).Normalized();
            }
        var triangles = new List<int>();
        for (var row = 0; row < steps; row++)
            for (var column = 0; column < steps; column++)
            {
                int a = row * (steps + 1) + column, b = a + 1, c = a + steps + 1, d = c + 1;
                if (heights[a] is null || heights[b] is null || heights[c] is null || heights[d] is null) continue;
                triangles.AddRange([a, c, b, b, c, d]);
            }
        return new Mesh(vertices, normals, triangles.ToArray());
    }
}
