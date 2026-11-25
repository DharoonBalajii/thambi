using System.Text.RegularExpressions;

namespace Thambi.Core.Drawing;

/// <summary>A molecule or a crystal's unit cell, from exact bond lengths and angles (ThambiMolecules.swift).</summary>
public sealed record MolecularStructure(string Id, string Title, IReadOnlyList<Atom> Atoms, IReadOnlyList<Bond> Bonds, bool IsLattice = false, bool ShowsCell = false);

public readonly record struct Atom(string Symbol, double X, double Y, double Z)
{
    public Vector3D Place => new(X, Y, Z);
}

public readonly record struct Bond(int First, int Second, int Order = 1);

public static class Molecules
{
    private static readonly (double Polar, double Around)[] Tetrahedron = [(0, 0), (109.4712, 90), (109.4712, 210), (109.4712, 330)];
    private static readonly (double, double, double)[] Corners = (from x in new[] { -1.0, 1 } from y in new[] { -1.0, 1 } from z in new[] { -1.0, 1 } select (x, y, z)).ToArray();
    private static readonly (double, double, double)[] Faces = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];

    public static readonly IReadOnlyList<MolecularStructure> All = MakeMolecules();
    public static readonly IReadOnlyList<MolecularStructure> Lattices = MakeLattices();

    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["water"] = "h2o", ["methane"] = "ch4", ["ammonia"] = "nh3", ["carbon dioxide"] = "co2", ["ethane"] = "c2h6", ["ethene"] = "c2h4", ["ethylene"] = "c2h4",
        ["ethyne"] = "c2h2", ["acetylene"] = "c2h2", ["benzene"] = "c6h6", ["ozone"] = "o3", ["oxygen"] = "o2", ["nitrogen"] = "n2", ["hydrogen"] = "h2",
        ["boron trifluoride"] = "bf3", ["sulphur dioxide"] = "so2", ["sulfur dioxide"] = "so2", ["sulphur hexafluoride"] = "sf6", ["sulfur hexafluoride"] = "sf6",
        ["hydrogen chloride"] = "hcl", ["carbon tetrachloride"] = "ccl4", ["silane"] = "sih4", ["phosphorus pentachloride"] = "pcl5",
        ["hydrogen sulphide"] = "h2s", ["hydrogen sulfide"] = "h2s",
        ["simple cubic"] = "sc", ["primitive"] = "sc", ["body-centred cubic"] = "bcc", ["body-centered cubic"] = "bcc", ["body centred cubic"] = "bcc", ["body centered cubic"] = "bcc",
        ["face-centred cubic"] = "fcc", ["face-centered cubic"] = "fcc", ["face centred cubic"] = "fcc", ["face centered cubic"] = "fcc", ["ccp"] = "fcc",
        ["hexagonal"] = "hcp", ["hexagonal close packed"] = "hcp", ["hexagonal close packing"] = "hcp", ["salt"] = "nacl", ["rock salt"] = "nacl", ["rock-salt"] = "nacl",
        ["sodium chloride"] = "nacl", ["caesium chloride"] = "cscl", ["cesium chloride"] = "cscl",
    };

    public static MolecularStructure? MoleculeNamed(string name) => Named(name, All, removeSpaces: true);

    public static MolecularStructure? LatticeNamed(string name) => Named(name, Lattices, removeSpaces: false);

    private static MolecularStructure? Named(string name, IReadOnlyList<MolecularStructure> from, bool removeSpaces)
    {
        var text = name.ToLowerInvariant().Trim(' ', '"', '\'', '.');
        for (var digit = 0; digit < 10; digit++) text = text.Replace((char)('₀' + digit), (char)('0' + digit));
        text = Regex.Replace(text, @"\s+(molecule|crystal|lattice|structure|unit cell)$", "");
        var id = Aliases.GetValueOrDefault(text, removeSpaces ? text.Replace(" ", "") : text);
        return from.FirstOrDefault(s => s.Id == id);
    }

    // ---------------------------------------------------------------- geometry (lengths in ångström)

    private static double Radians(double degrees) => degrees * Math.PI / 180;

    private static (Atom[] Atoms, Bond[] Bonds) Around(string center, string outer, double length, (double Polar, double Around)[] directions, int order = 1) =>
        ([new Atom(center, 0, 0, 0), .. directions.Select(d => new Atom(outer,
            length * Math.Sin(Radians(d.Polar)) * Math.Cos(Radians(d.Around)), length * Math.Cos(Radians(d.Polar)), length * Math.Sin(Radians(d.Polar)) * Math.Sin(Radians(d.Around))))],
         directions.Select((_, i) => new Bond(0, i + 1, order)).ToArray());

    private static (Atom[], Bond[]) Bent(string center, string outer, double length, double angle, int order = 1) =>
        Around(center, outer, length, [(180 - angle / 2, 0), (180 - angle / 2, 180)], order);

    /// <summary>Three legs at <paramref name="angle"/> to each other (ammonia).</summary>
    private static (Atom[], Bond[]) Pyramid(string center, string outer, double length, double angle)
    {
        var tilt = Math.Asin(Math.Min(1, Math.Sqrt(2.0 * (1 - Math.Cos(Radians(angle))) / 3))) * 180 / Math.PI;
        return Around(center, outer, length, [(180 - tilt, 90), (180 - tilt, 210), (180 - tilt, 330)]);
    }

    private static (Atom[], Bond[]) Line(string[] symbols, double[] places, int[] orders) =>
        (symbols.Select((s, i) => new Atom(s, places[i], 0, 0)).ToArray(), orders.Select((o, i) => new Bond(i, i + 1, o)).ToArray());

    private static Atom[] Ring(string symbol, int count, double radius, double y = 0) =>
        Enumerable.Range(0, count).Select(i => new Atom(symbol, radius * Math.Cos(i * 2 * Math.PI / count), y, radius * Math.Sin(i * 2 * Math.PI / count))).ToArray();

    private static MolecularStructure[] MakeMolecules()
    {
        static MolecularStructure Make(string id, string title, (Atom[] Atoms, Bond[] Bonds) shape) => new(id, title, shape.Atoms, shape.Bonds);

        // Ethene: flat, H–C–H 117°. Ethane: staggered. Benzene: every carbon bond the same length.
        double hy = 1.09 * Math.Sin(Radians(58.5)), hx = 0.67 + 1.09 * Math.Cos(Radians(58.5));
        (Atom[], Bond[]) ethene = (
            [new("C", -0.67, 0, 0), new("C", 0.67, 0, 0), new("H", -hx, 0, hy), new("H", -hx, 0, -hy), new("H", hx, 0, hy), new("H", hx, 0, -hy)],
            [new(0, 1, 2), new(0, 2), new(0, 3), new(1, 4), new(1, 5)]);
        var ethaneAtoms = new List<Atom> { new("C", -0.77, 0, 0), new("C", 0.77, 0, 0) };
        var ethaneBonds = new List<Bond> { new(0, 1) };
        double outward = 1.09 * Math.Cos(Radians(70.5)), across = 1.09 * Math.Sin(Radians(70.5));
        foreach (var (carbon, side, start) in new[] { (0, -1.0, 0.0), (1, 1.0, 60.0) })
            for (var i = 0; i < 3; i++)
            {
                var angle = Radians(start + i * 120);
                ethaneAtoms.Add(new Atom("H", side * (0.77 + outward), across * Math.Cos(angle), across * Math.Sin(angle)));
                ethaneBonds.Add(new Bond(carbon, ethaneAtoms.Count - 1));
            }
        (Atom[], Bond[]) benzene = ([.. Ring("C", 6, 1.39), .. Ring("H", 6, 2.48)],
            Enumerable.Range(0, 6).SelectMany(i => new[] { new Bond(i, (i + 1) % 6), new Bond(i, i + 6) }).ToArray());
        (double, double)[] flat = [(90, 90), (90, 210), (90, 330)];

        return
        [
            Make("h2", "Hydrogen, H₂", Line(["H", "H"], [-0.37, 0.37], [1])),
            Make("o2", "Oxygen, O₂", Line(["O", "O"], [-0.6, 0.6], [2])),
            Make("n2", "Nitrogen, N₂", Line(["N", "N"], [-0.55, 0.55], [3])),
            Make("hcl", "Hydrogen chloride, HCl", Line(["H", "Cl"], [-0.64, 0.64], [1])),
            Make("co2", "Carbon dioxide, CO₂ (linear, 180°)", Line(["O", "C", "O"], [-1.16, 0, 1.16], [2, 2])),
            Make("c2h2", "Ethyne, C₂H₂ (linear, 180°)", Line(["H", "C", "C", "H"], [-1.66, -0.6, 0.6, 1.66], [1, 3, 1])),
            Make("h2o", "Water, H₂O (bent, 104.5°)", Bent("O", "H", 0.96, 104.5)),
            Make("h2s", "Hydrogen sulphide, H₂S (bent, 92°)", Bent("S", "H", 1.34, 92.1)),
            Make("so2", "Sulphur dioxide, SO₂ (bent, 119°)", Bent("S", "O", 1.43, 119, 2)),
            Make("o3", "Ozone, O₃ (bent, 117°)", Bent("O", "O", 1.28, 116.8)),
            Make("bf3", "Boron trifluoride, BF₃ (flat, 120°)", Around("B", "F", 1.31, flat)),
            Make("so3", "Sulphur trioxide, SO₃ (flat, 120°)", Around("S", "O", 1.42, flat, 2)),
            Make("nh3", "Ammonia, NH₃ (pyramid, 107°)", Pyramid("N", "H", 1.01, 106.7)),
            Make("ch4", "Methane, CH₄ (tetrahedron, 109.5°)", Around("C", "H", 1.09, Tetrahedron)),
            Make("ccl4", "Carbon tetrachloride, CCl₄ (tetrahedron, 109.5°)", Around("C", "Cl", 1.77, Tetrahedron)),
            Make("sih4", "Silane, SiH₄ (tetrahedron, 109.5°)", Around("Si", "H", 1.48, Tetrahedron)),
            Make("pcl5", "Phosphorus pentachloride, PCl₅ (trigonal bipyramid)", Around("P", "Cl", 2.06, [(0, 0), (180, 0), .. flat])),
            Make("sf6", "Sulphur hexafluoride, SF₆ (octahedron, 90°)", Around("S", "F", 1.56, [(0, 0), (180, 0), (90, 0), (90, 90), (90, 180), (90, 270)])),
            Make("c2h4", "Ethene, C₂H₄ (flat)", ethene),
            Make("c2h6", "Ethane, C₂H₆ (staggered)", (ethaneAtoms.ToArray(), ethaneBonds.ToArray())),
            Make("c6h6", "Benzene, C₆H₆ (flat ring, shared electrons)", benzene),
        ];
    }

    private static Atom[] AtomsAt(string symbol, IEnumerable<(double, double, double)> places) => places.Select(p => new Atom(symbol, p.Item1, p.Item2, p.Item3)).ToArray();

    /// <summary>Sticks between every pair at the shortest distance, of these two kinds when given.</summary>
    private static Bond[] Nearest(Atom[] atoms, string? first = null, string? second = null)
    {
        var pairs = new List<(int, int, double Distance)>();
        for (var i = 0; i < atoms.Length; i++)
            for (var j = i + 1; j < atoms.Length; j++)
                if (first is null || (atoms[i].Symbol == first && atoms[j].Symbol == second) || (atoms[i].Symbol == second && atoms[j].Symbol == first))
                    pairs.Add((i, j, (atoms[i].Place - atoms[j].Place).Length));
        if (pairs.Count == 0) return [];
        var shortest = pairs.Min(p => p.Distance);
        return pairs.Where(p => p.Distance < shortest * 1.02).Select(p => new Bond(p.Item1, p.Item2)).ToArray();
    }

    private static MolecularStructure[] MakeLattices()
    {
        var fcc = AtomsAt("Cu", Corners.Concat(Faces));
        var diamond = AtomsAt("C", Corners.Concat(Faces).Concat([(-0.5, -0.5, -0.5), (0.5, 0.5, -0.5), (0.5, -0.5, 0.5), (-0.5, 0.5, 0.5)]));
        double[] steps = [-1, 0, 1];
        var salt = (from x in steps from y in steps from z in steps select new Atom((int)(x + y + z + 30) % 2 == 1 ? "Na" : "Cl", x, y, z)).ToArray();
        Atom[] caesium = [.. AtomsAt("Cl", Corners), new("Cs", 0, 0, 0)];
        const double height = 0.8165;
        var hexagon = Ring("Mg", 6, 1);
        Atom[] hcp =
        [
            .. hexagon.Select(a => a with { Y = -height }), new("Mg", 0, -height, 0), .. hexagon.Select(a => a with { Y = height }), new("Mg", 0, height, 0),
            .. Enumerable.Range(0, 3).Select(i => new Atom("Mg", 0.57735 * Math.Cos(Radians(30 + i * 120)), 0, 0.57735 * Math.Sin(Radians(30 + i * 120)))),
        ];
        Atom[] iron = [.. AtomsAt("Fe", Corners), new("Fe", 0, 0, 0)];
        return
        [
            new("sc", "Simple cubic unit cell", AtomsAt("Po", Corners), [], true, true),
            new("bcc", "Body-centred cubic unit cell", iron, Nearest(iron), true, true),
            new("fcc", "Face-centred cubic unit cell", fcc, [], true, true),
            new("hcp", "Hexagonal close packing", hcp, Nearest(hcp), true),
            new("diamond", "Diamond unit cell", diamond, Nearest(diamond), true, true),
            new("nacl", "Sodium chloride (rock salt)", salt, Nearest(salt, "Na", "Cl"), true),
            new("cscl", "Caesium chloride", caesium, Nearest(caesium, "Cs", "Cl"), true, true),
        ];
    }

    // ---------------------------------------------------------------- as shapes

    private static SceneColor ColorOf(string symbol) => symbol switch
    {
        "H" => SceneColor.White,
        "O" or "Br" or "Cs" => SceneColor.Red,
        "N" or "Na" => SceneColor.Blue,
        "Cl" or "F" => SceneColor.Green,
        "S" or "P" or "Cu" => SceneColor.Amber,
        "B" or "Si" or "Mg" or "Po" => SceneColor.Teal,
        _ => SceneColor.Grey,
    };

    public static IReadOnlyList<SceneItem> Items(MolecularStructure structure, int step = 0) => structure.IsLattice ? LatticeItems(structure, step) : MoleculeItems(structure, step);

    private static List<SceneItem> MoleculeItems(MolecularStructure molecule, int step)
    {
        var reach = molecule.Atoms.Max(a => a.Place.Length);
        var scale = Math.Clamp(2.2 / Math.Max(reach, 0.1), 0.9, 1.9);
        var items = new List<SceneItem>();
        foreach (var bond in molecule.Bonds)
        {
            Vector3D from = molecule.Atoms[bond.First].Place * scale, to = molecule.Atoms[bond.Second].Place * scale;
            foreach (var shift in Shifts(from, to, bond.Order))
                items.Add(new StickItem(from + shift, to + shift, bond.Order == 1 ? 0.07 : 0.05, SceneColor.Grey, "", step));
        }
        var named = new HashSet<string>();
        foreach (var atom in molecule.Atoms)
        {
            var radius = atom.Symbol switch { "H" => 0.22, "C" or "N" or "O" or "F" or "B" => 0.32, _ => 0.4 };
            items.Add(new SphereItem(atom.Place * scale, radius, ColorOf(atom.Symbol), named.Add(atom.Symbol) ? atom.Symbol : "", step));
        }
        if (molecule.Id == "c6h6") items.Add(new RingItem(Vector3D.Zero, 0.85 * scale, SceneColor.Amber, "", step));
        return items;
    }

    /// <summary>Side steps for the sticks of a double or triple bond.</summary>
    private static IEnumerable<Vector3D> Shifts(Vector3D from, Vector3D to, int order)
    {
        if (order <= 1) return [Vector3D.Zero];
        var d = to - from;
        var up = Math.Abs(d.Y) > Math.Abs(d.X) + Math.Abs(d.Z) ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
        var across = d.Cross(up).Normalized();
        return (order == 2 ? new[] { -0.09, 0.09 } : [-0.13, 0, 0.13]).Select(k => across * k);
    }

    private static List<SceneItem> LatticeItems(MolecularStructure lattice, int step)
    {
        const double scale = 1.5;
        var items = new List<SceneItem>();
        if (lattice.ShowsCell)
            for (var i = 0; i < Corners.Length; i++)
                for (var j = i + 1; j < Corners.Length; j++)
                {
                    Vector3D a = new(Corners[i].Item1, Corners[i].Item2, Corners[i].Item3), b = new(Corners[j].Item1, Corners[j].Item2, Corners[j].Item3);
                    if ((a.X != b.X ? 1 : 0) + (a.Y != b.Y ? 1 : 0) + (a.Z != b.Z ? 1 : 0) == 1) items.Add(new StickItem(a * scale, b * scale, 0.02, SceneColor.Grey, "", step));
                }
        foreach (var bond in lattice.Bonds) items.Add(new StickItem(lattice.Atoms[bond.First].Place * scale, lattice.Atoms[bond.Second].Place * scale, 0.035, SceneColor.White, "", step));
        // One kind of atom stands for any metal, so it is not named. Otherwise the last of each kind is.
        var hasOneKind = lattice.Atoms.Select(a => a.Symbol).Distinct().Count() == 1;
        for (var i = 0; i < lattice.Atoms.Count; i++)
        {
            var atom = lattice.Atoms[i];
            var isLast = !lattice.Atoms.Skip(i + 1).Any(a => a.Symbol == atom.Symbol);
            var radius = atom.Symbol switch { "Cl" => 0.36, "Na" => 0.24, "Cs" => 0.4, _ => 0.28 };
            items.Add(new SphereItem(atom.Place * scale, radius, ColorOf(atom.Symbol), !hasOneKind && isLast ? atom.Symbol : "", step));
        }
        return items;
    }
}
