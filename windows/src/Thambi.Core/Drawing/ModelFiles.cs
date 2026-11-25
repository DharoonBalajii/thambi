using System.Globalization;
using System.Text;

namespace Thambi.Core.Drawing;

/// <summary>Opens a 3D shape from the student's own file. Read on this computer; nothing is sent. OBJ and STL: shapes only, never anything that runs.</summary>
public static class ModelFiles
{
    public static readonly IReadOnlyList<string> Extensions = [".obj", ".stl"];
    public const long MaximumBytes = 80_000_000;
    private const int MaximumTriangles = 400_000;

    public static MeshContent? Load(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MaximumBytes) return null;
        return info.Extension.ToLowerInvariant() switch
        {
            ".obj" => Obj(File.ReadLines(path)),
            ".stl" => Stl(File.ReadAllBytes(path)),
            _ => null,
        };
    }

    private static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static Vector3D? Point(string[] parts, int start) =>
        parts.Length >= start + 3 && Number(parts[start], out var x) && Number(parts[start + 1], out var y) && Number(parts[start + 2], out var z) ? new Vector3D(x, y, z) : null;

    public static MeshContent? Obj(IEnumerable<string> lines)
    {
        var points = new List<Vector3D>();
        var corners = new List<int>();
        foreach (var line in lines)
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            if (parts[0] == "v")
            {
                if (Point(parts, 1) is not { } point) return null;
                points.Add(point);
            }
            else if (parts[0] == "f")
            {
                // "f 1/2/3 4//5 -1": only the point's number matters; a negative one counts back from the last.
                var face = parts.Skip(1).Select(p => int.TryParse(p.Split('/')[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? (n < 0 ? points.Count + n : n - 1) : -1).ToArray();
                if (face.Any(i => i < 0 || i >= points.Count)) continue;
                for (var i = 2; i < face.Length; i++) corners.AddRange([face[0], face[i - 1], face[i]]);
                if (corners.Count / 3 > MaximumTriangles) return null;
            }
        }
        return Made(corners.Select(i => points[i]).ToArray());
    }

    public static MeshContent? Stl(byte[] bytes)
    {
        // Binary: 80 bytes of header, a count, then 50 bytes a triangle. Anything else is read as text.
        if (bytes.Length >= 84 && BitConverter.ToUInt32(bytes, 80) is var count && count <= MaximumTriangles && bytes.Length == 84 + 50L * count)
        {
            var points = new Vector3D[count * 3];
            for (var i = 0; i < points.Length; i++)
            {
                var at = 84 + i / 3 * 50 + 12 + i % 3 * 12;
                points[i] = new Vector3D(BitConverter.ToSingle(bytes, at), BitConverter.ToSingle(bytes, at + 4), BitConverter.ToSingle(bytes, at + 8));
                if (!double.IsFinite(points[i].Length)) return null;
            }
            return Made(points);
        }
        var text = new List<Vector3D>();
        foreach (var line in Encoding.ASCII.GetString(bytes).Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4 && parts[0] == "vertex" && Point(parts, 1) is { } point) text.Add(point);
        }
        return text.Count % 3 == 0 && text.Count / 3 <= MaximumTriangles ? Made(text.ToArray()) : null;
    }

    /// <summary>Corners at the same place share a normal, so a curved shape looks smooth; a sharp edge (over 45°) stays sharp.</summary>
    private static MeshContent? Made(Vector3D[] points)
    {
        if (points.Length < 3) return null;
        var faces = new Vector3D[points.Length / 3];
        var shared = new Dictionary<Vector3D, List<int>>();
        for (var f = 0; f < faces.Length; f++)
        {
            faces[f] = (points[f * 3 + 1] - points[f * 3]).Cross(points[f * 3 + 2] - points[f * 3]);
            for (var i = 0; i < 3; i++)
            {
                if (!shared.TryGetValue(points[f * 3 + i], out var list)) shared[points[f * 3 + i]] = list = [];
                if (list.Count < 64) list.Add(f);
            }
        }
        var normals = new Vector3D[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var own = faces[i / 3].Normalized();
            var sum = Vector3D.Zero;
            foreach (var f in shared[points[i]])
                if (faces[f].Normalized().Dot(own) > 0.7) sum += faces[f];
            normals[i] = sum.Length < 1e-12 ? own : sum.Normalized();
        }
        return new MeshContent(new Mesh(points, normals, Enumerable.Range(0, points.Length).ToArray()));
    }
}
