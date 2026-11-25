using Thambi.Core.Design;

namespace Thambi.Core.Drawing;

/// <summary>Where the viewer stands: turned about the picture's middle, and how close.</summary>
public readonly record struct SceneCamera(double Yaw, double Pitch, double Zoom = 1)
{
    public const double FieldOfViewDegrees = 38;
    /// <summary>The Mac's starting view: a little to the right and above.</summary>
    public static readonly SceneCamera Start = new(0.507, 0.389);

    /// <summary>A drag of the mouse. Going over the top would turn the picture upside down, so it stops there.</summary>
    public SceneCamera Dragged(double dx, double dy) => this with { Yaw = Yaw - dx * 0.008, Pitch = Math.Clamp(Pitch + dy * 0.008, -1.45, 1.45) };

    public SceneCamera Zoomed(double factor) => this with { Zoom = Math.Clamp(Zoom * factor, 0.4, 4) };
}

/// <summary>One picture: BGRA, opaque, and where each label goes.</summary>
public sealed record SceneImage(int Width, int Height, byte[] Pixels, IReadOnlyList<(string Text, PointD Place)> Labels);

/// <summary>
/// Draws a scene with no graphics card and no library: triangles, a depth buffer and one soft light.
/// Portable, so every picture is rendered and checked in tests. Drawn at twice the size and averaged
/// down for smooth edges.
/// </summary>
public static class SceneRasterizer
{
    private const int Samples = 2;
    private static readonly double HalfView = Math.Tan(SceneCamera.FieldOfViewDegrees / 2 * Math.PI / 180);

    private struct Corner
    {
        public double X, Y, Depth, NX, NY, NZ;
    }

    private struct Triangle
    {
        public Corner A, B, C;
        public double Red, Green, Blue, Opacity;
        public bool IsFlat;
        public int Top, Bottom;
    }

    public static SceneImage Render(SceneGraph graph, SceneCamera camera, int width, int height, bool isDark, int? partsShown = null)
    {
        int wide = width * Samples, tall = height * Samples;
        var view = View(graph, camera);
        var focal = Math.Min(wide, tall) / 2.0 / HalfView;
        var sideLight = graph.SideLight is { } side ? view.Turn(side).Normalized() : (Vector3D?)null;

        var solid = new List<Triangle>();
        var shells = new List<(double Depth, Triangle[] Triangles)>();
        foreach (var (node, placement, visibility) in graph.Placed(partsShown))
        {
            if (node.Mesh is not { } mesh) continue;
            var place = view.After(placement);
            var corners = Project(mesh, place, focal, wide, tall);
            var opacity = node.Opacity * visibility;
            var (r, g, b) = DesignTokens.Rgb(isDark ? node.Color.Dark : node.Color.Light);
            var triangles = new List<Triangle>(mesh.Triangles.Length / 3);
            for (var i = 0; i < mesh.Triangles.Length; i += 3)
            {
                Corner a = corners[mesh.Triangles[i]], c1 = corners[mesh.Triangles[i + 1]], c2 = corners[mesh.Triangles[i + 2]];
                if (double.IsNaN(a.X) || double.IsNaN(c1.X) || double.IsNaN(c2.X)) continue;
                int top = (int)Math.Floor(Math.Min(a.Y, Math.Min(c1.Y, c2.Y))), bottom = (int)Math.Ceiling(Math.Max(a.Y, Math.Max(c1.Y, c2.Y)));
                if (bottom < 0 || top >= tall) continue;
                triangles.Add(new Triangle { A = a, B = c1, C = c2, Red = r, Green = g, Blue = b, Opacity = opacity, IsFlat = node.IsFlat, Top = top, Bottom = bottom });
            }
            if (opacity >= 0.999) solid.AddRange(triangles);
            else shells.Add((place.Origin.Z, triangles.ToArray()));
        }
        // See-through shapes last, the furthest first; they never hide anything from each other.
        var ordered = solid.Concat(shells.OrderBy(s => s.Depth).SelectMany(s => s.Triangles)).ToArray();
        var solidCount = solid.Count;

        var (backR, backG, backB) = DesignTokens.Rgb(isDark ? DesignTokens.Background.Dark : DesignTokens.Background.Light);
        var color = new float[wide * tall * 3];
        var depth = new double[wide * tall];
        const int band = 32;
        Parallel.For(0, (tall + band - 1) / band, index =>
        {
            int from = index * band, to = Math.Min(tall, from + band);
            for (var i = from * wide; i < to * wide; i++)
            {
                depth[i] = double.NegativeInfinity;
                color[i * 3] = backR;
                color[i * 3 + 1] = backG;
                color[i * 3 + 2] = backB;
            }
            for (var i = 0; i < ordered.Length; i++)
                if (ordered[i].Bottom >= from && ordered[i].Top < to) Fill(in ordered[i], from, to, wide, color, depth, i < solidCount, sideLight);
        });

        var labels = new List<(string, PointD)>();
        foreach (var (text, world) in graph.PlacedLabels(partsShown))
        {
            var p = view.Apply(world);
            if (p.Z < -0.05) labels.Add((text, new PointD((wide / 2.0 + p.X * focal / -p.Z) / Samples, (tall / 2.0 - p.Y * focal / -p.Z) / Samples)));
        }
        return new SceneImage(width, height, Averaged(color, width, height), labels);
    }

    /// <summary>World to camera: the viewer at the origin looking down negative z.</summary>
    private static Placement View(SceneGraph graph, SceneCamera camera)
    {
        var distance = graph.Radius / HalfView * 1.32 / camera.Zoom;
        var turn = Placement.Rotation(new Vector3D(camera.Pitch, 0, 0)).After(Placement.Rotation(new Vector3D(0, -camera.Yaw, 0)));
        return turn with { Origin = turn.Turn(graph.Center * -1) + new Vector3D(0, 0, -distance) };
    }

    private static Corner[] Project(Mesh mesh, Placement place, double focal, int wide, int tall)
    {
        var corners = new Corner[mesh.Vertices.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            var p = place.Apply(mesh.Vertices[i]);
            var n = place.TurnNormal(mesh.Normals[i]);
            corners[i] = p.Z > -0.05
                ? new Corner { X = double.NaN }
                : new Corner { X = wide / 2.0 + p.X * focal / -p.Z, Y = tall / 2.0 - p.Y * focal / -p.Z, Depth = 1 / -p.Z, NX = n.X, NY = n.Y, NZ = n.Z };
        }
        return corners;
    }

    // The light travels with the viewer, from above and to the right, so the near side is always lit.
    private const double LightX = 0.435, LightY = 0.432, LightZ = 0.79;

    private static void Fill(in Triangle t, int from, int to, int wide, float[] color, double[] depth, bool isSolid, Vector3D? sideLight)
    {
        var area = (t.B.X - t.A.X) * (t.C.Y - t.A.Y) - (t.C.X - t.A.X) * (t.B.Y - t.A.Y);
        if (Math.Abs(area) < 1e-9) return;
        var left = Math.Max(0, (int)Math.Floor(Math.Min(t.A.X, Math.Min(t.B.X, t.C.X))));
        var right = Math.Min(wide - 1, (int)Math.Ceiling(Math.Max(t.A.X, Math.Max(t.B.X, t.C.X))));
        for (var y = Math.Max(from, t.Top); y < Math.Min(to, t.Bottom + 1); y++)
        {
            for (var x = left; x <= right; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                var b = ((px - t.A.X) * (t.C.Y - t.A.Y) - (t.C.X - t.A.X) * (py - t.A.Y)) / area;
                var c = ((t.B.X - t.A.X) * (py - t.A.Y) - (px - t.A.X) * (t.B.Y - t.A.Y)) / area;
                var a = 1 - b - c;
                if (a < 0 || b < 0 || c < 0) continue;
                var z = a * t.A.Depth + b * t.B.Depth + c * t.C.Depth;
                var pixel = y * wide + x;
                if (z <= depth[pixel]) continue;
                if (isSolid) depth[pixel] = z;

                double light = 1, shine = 0;
                if (!t.IsFlat)
                {
                    double nx = a * t.A.NX + b * t.B.NX + c * t.C.NX, ny = a * t.A.NY + b * t.B.NY + c * t.C.NY, nz = a * t.A.NZ + b * t.B.NZ + c * t.C.NZ;
                    var length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (length > 1e-9) { nx /= length; ny /= length; nz /= length; }
                    if (nz < 0) { nx = -nx; ny = -ny; nz = -nz; } // both sides of a surface are drawn
                    var facing = Math.Max(0, nx * LightX + ny * LightY + nz * LightZ);
                    if (sideLight is { } s)
                    {
                        // The Sun does most of the lighting; the rest only keeps the dark side readable.
                        light = 0.38 + 0.12 * facing + 0.6 * Math.Max(0, nx * s.X + ny * s.Y + nz * s.Z);
                    }
                    else
                    {
                        light = 0.48 + 0.56 * facing;
                        // Halfway between the light and the viewer.
                        var half = (nx * LightX + ny * LightY + nz * (LightZ + 1)) / 1.892;
                        shine = half > 0 ? 34 * Math.Pow(half, 26) : 0;
                    }
                }
                var o = (float)t.Opacity;
                var i = pixel * 3;
                color[i] = color[i] * (1 - o) + (float)Math.Min(255, t.Red * light + shine) * o;
                color[i + 1] = color[i + 1] * (1 - o) + (float)Math.Min(255, t.Green * light + shine) * o;
                color[i + 2] = color[i + 2] * (1 - o) + (float)Math.Min(255, t.Blue * light + shine) * o;
            }
        }
    }

    private static byte[] Averaged(float[] color, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        var wide = width * Samples;
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                float r = 0, g = 0, b = 0;
                for (var sy = 0; sy < Samples; sy++)
                    for (var sx = 0; sx < Samples; sx++)
                    {
                        var i = ((y * Samples + sy) * wide + x * Samples + sx) * 3;
                        r += color[i];
                        g += color[i + 1];
                        b += color[i + 2];
                    }
                var p = (y * width + x) * 4;
                const float count = Samples * Samples;
                pixels[p] = (byte)(b / count + 0.5f);
                pixels[p + 1] = (byte)(g / count + 0.5f);
                pixels[p + 2] = (byte)(r / count + 0.5f);
                pixels[p + 3] = 255;
            }
        });
        return pixels;
    }
}
