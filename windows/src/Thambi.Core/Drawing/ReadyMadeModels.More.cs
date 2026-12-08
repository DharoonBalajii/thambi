using Thambi.Core.Design;

namespace Thambi.Core.Drawing;

/// <summary>
/// Six more ready-made models, from the same numbers as ThambiModelsMore.swift: a simple
/// pendulum, a transverse wave, a pair of gears, a bar magnet and its field, the parts of a
/// flower, and the lungs. Built in code from simple shapes; teaching schematics, simplified on purpose.
/// </summary>
public static partial class ReadyMadeModels
{
    private static readonly DesignTokens.ThemedColor petalPink = new("#ED739E", "#ED739E"), lungPink = new("#E6808C", "#E6808C");

    /// <summary>A cone <paramref name="size"/> wide pointing along <paramref name="direction"/>, centred on <paramref name="at"/>.</summary>
    private static SceneNode ArrowHead(Vector3D at, Vector3D direction, DesignTokens.ThemedColor color, double size = 0.06)
    {
        var along = direction.Normalized() * (size * 1.2);
        return Cone(at - along, at + along, size, color);
    }

    /// <summary>0 to 1 and back over <paramref name="seconds"/> each way, easing in and out.</summary>
    private static double Breath(double t, double seconds)
    {
        var phase = t % (seconds * 2) / seconds;
        var x = phase <= 1 ? phase : 2 - phase;
        return x * x * (3 - 2 * x);
    }

    // ---------------------------------------------------------------- pendulum

    /// <summary>A bob on a string from a stand. It swings; the faint lines mark how far it goes.</summary>
    private static Built Pendulum()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        const double pivotY = 1.5, length = 2.2, swing = 0.42;

        root.Add(RoundedBox(P(-1.3, -1.25, 0), P(1.3, 0.12, 0.9), 0.03, grey));
        root.Add(Stick(P(-1.3, -1.2, 0), P(-1.3, pivotY + 0.1, 0), 0.045, grey));
        root.Add(Stick(P(-1.3, pivotY + 0.1, 0), P(0.15, pivotY + 0.1, 0), 0.04, grey));
        anchor("support stand", -1.75, 0.2, 0);
        root.Add(Ball(P(0, pivotY, 0), 0.07, white));
        anchor("pivot", 0, pivotY + 0.32, 0);

        // The straight-down line it swings about, and the two furthest points.
        root.Add(Stick(P(0, pivotY, 0), P(0, pivotY - length - 0.3, 0), 0.008, line));
        anchor("equilibrium position", -0.05, pivotY - length - 0.5, 0);
        var arc = Enumerable.Range(0, 17).Select(step =>
        {
            var angle = -swing + step / 16.0 * swing * 2;
            return P(Math.Sin(angle) * (length + 0.32), pivotY - Math.Cos(angle) * (length + 0.32), 0);
        }).ToArray();
        root.Add(Tube(arc, 0.01, teal));
        foreach (var side in new[] { -1.0, 1.0 })
            root.Add(Stick(P(0, pivotY, 0), P(Math.Sin(swing * side) * length, pivotY - Math.Cos(swing * side) * length, 0), 0.006, line));
        anchor("amplitude", Math.Sin(swing) * (length + 0.32) + 0.55, pivotY - Math.Cos(swing) * (length + 0.32) + 0.05, 0);

        // The string and bob hang from the pivot and swing about it: about 3 seconds for one full
        // swing, T = 2π√(L/g) for a 2.2 m string.
        var arm = root.Add(new SceneNode
        {
            Position = P(0, pivotY, 0),
            Angles = P(0, 0, -swing),
            Animate = (n, t) => n.Angles = P(0, 0, -swing * Math.Cos(Math.PI * t / 1.5)),
        });
        arm.Add(Stick(P(0, 0, 0), P(0, -length, 0), 0.012, white));
        arm.Add(Ball(P(0, -length, 0), 0.22, amber));
        built.Anchors["string"] = new PartAnchor(arm, P(0.16, -length * 0.45, 0));
        built.Anchors["bob"] = new PartAnchor(arm, P(0.34, -length, 0));
        return built;
    }

    // ---------------------------------------------------------------- transverse wave

    private const double WaveLength = 2.4, WaveAmplitude = 0.5, WavePeriod = 2.4;

    /// <summary>Height of the wave at <paramref name="x"/> after <paramref name="time"/> seconds; it travels to the right.</summary>
    public static double WaveHeight(double x, double time) => WaveAmplitude * Math.Sin(2 * Math.PI * (x / WaveLength - time / WavePeriod));

    /// <summary>A row of beads on a string. The wave runs to the right while each bead only goes up
    /// and down, which is what makes it transverse.</summary>
    private static Built TransverseWave()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        root.Add(Stick(P(-3.1, 0, 0), P(3.1, 0, 0), 0.008, line));
        anchor("rest position", -3.0, -0.28, 0);

        const int count = 41;
        for (var index = 0; index < count; index++)
        {
            var x = -3.0 + 6.0 * index / (count - 1);
            // One bead in amber, to follow with the eye.
            var isMarked = index == 34;
            var bead = root.Add(new SceneNode { Position = P(x, WaveHeight(x, 0), 0), Animate = (n, t) => n.Position = P(x, WaveHeight(x, t), 0) });
            bead.Add(Ball(P(0, 0, 0), isMarked ? 0.1 : 0.065, isMarked ? amber : blue));
            if (isMarked) built.Anchors["particle"] = new PartAnchor(bead, P(0.15, 0.32, 0.1));
        }

        // Crest at x = λ/4 - λ and trough at 3λ/4 - λ, both carried along with the wave: one
        // wavelength per period, then back, which can't be seen because the shape repeats.
        const double crestX = WaveLength / 4 - WaveLength, troughX = WaveLength * 3 / 4 - WaveLength;
        static Action<SceneNode, double> Riding(double from) => (n, t) => n.Position = P(from + WaveLength * (t % WavePeriod) / WavePeriod, 0, 0);

        var crest = root.Add(new SceneNode { Position = P(crestX, 0, 0), Animate = Riding(crestX) });
        crest.Add(Stick(P(0, WaveAmplitude + 0.28, 0), P(WaveLength, WaveAmplitude + 0.28, 0), 0.01, teal));
        foreach (var end in new[] { 0.0, WaveLength }) crest.Add(Stick(P(end, WaveAmplitude + 0.18, 0), P(end, WaveAmplitude + 0.38, 0), 0.01, teal));
        built.Anchors["crest"] = new PartAnchor(crest, P(0, WaveAmplitude + 0.15, 0.1));
        built.Anchors["wavelength"] = new PartAnchor(crest, P(WaveLength / 2, WaveAmplitude + 0.48, 0));
        built.Anchors["amplitude"] = new PartAnchor(crest, P(0.62, WaveAmplitude / 2, 0));

        var trough = root.Add(new SceneNode { Position = P(troughX, 0, 0), Animate = Riding(troughX) });
        trough.Add(Stick(P(0.22, 0, 0), P(0.22, -WaveAmplitude, 0), 0.01, teal));
        built.Anchors["trough"] = new PartAnchor(trough, P(0, -WaveAmplitude - 0.2, 0.1));

        root.Add(Stick(P(-1.0, -1.15, 0), P(0.9, -1.15, 0), 0.015, white));
        root.Add(ArrowHead(P(0.98, -1.15, 0), P(1, 0, 0), white));
        anchor("direction of travel", -0.05, -1.4, 0);
        return built;
    }

    // ---------------------------------------------------------------- gears

    private static SceneNode Gear(double radius, int teeth, DesignTokens.ThemedColor color, double phase, Vector3D at, double turnsPerSecond)
    {
        var node = new SceneNode { Position = at, Animate = (n, t) => n.Angles = P(0, 0, t * turnsPerSecond * 2 * Math.PI) };
        node.Add(Solid(Mesh.Cylinder(radius, 0.2, 48), color, angles: P(Math.PI / 2, 0, 0)));
        for (var index = 0; index < teeth; index++)
        {
            var angle = phase + (double)index / teeth * 2 * Math.PI;
            var tooth = RoundedBox(P(Math.Cos(angle) * (radius + 0.08), Math.Sin(angle) * (radius + 0.08), 0), P(0.2, 0.15, 0.2), 0.02, color);
            tooth.Angles = P(0, 0, angle);
            node.Add(tooth);
        }
        // A spoke, so the turning can be seen.
        node.Add(RoundedBox(P(radius * 0.45, 0, 0.11), P(radius * 0.8, 0.08, 0.03), 0.01, white));
        return node;
    }

    /// <summary>A big driver gear turning a small one. The small one has half the teeth, so it turns
    /// twice as fast and the other way.</summary>
    private static Built Gears()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        const double bigRadius = 1.0, smallRadius = 0.5, turn = 6.0;
        const int bigTeeth = 16, smallTeeth = 8;
        var bigCenter = P(-0.75, 0, 0);
        var smallCenter = P(-0.75 + bigRadius + smallRadius + 0.16, 0, 0);

        root.Add(Gear(bigRadius, bigTeeth, amber, 0, bigCenter, 1 / turn));
        // The small gear's gap faces the big gear's tooth where they meet.
        root.Add(Gear(smallRadius, smallTeeth, blue, Math.PI + Math.PI / smallTeeth, smallCenter, -(double)bigTeeth / smallTeeth / turn));
        anchor("driver gear", -0.75, -bigRadius - 0.35, 0.1);
        anchor("driven gear", smallCenter.X, -smallRadius - 0.35, 0.1);
        anchor("teeth", -0.75 + Math.Cos(0.9) * (bigRadius + 0.2), Math.Sin(0.9) * (bigRadius + 0.2) + 0.1, 0.1);

        foreach (var center in new[] { bigCenter, smallCenter }) root.Add(Stick(P(center.X, 0, -0.5), P(center.X, 0, 0.35), 0.07, grey));
        anchor("axles", smallCenter.X + 0.15, 0.12, 0.45);
        return built;
    }

    // ---------------------------------------------------------------- bar magnet

    /// <summary>A bar magnet with its field lines in two planes. The lines leave the north pole and
    /// curve round to the south pole; arrows show which way.</summary>
    private static Built BarMagnet()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        const double halfLength = 0.9;
        root.Add(RoundedBox(P(halfLength / 2, 0, 0), P(halfLength, 0.4, 0.4), 0.03, red));
        root.Add(RoundedBox(P(-halfLength / 2, 0, 0), P(halfLength, 0.4, 0.4), 0.03, blue));
        anchor("north pole", halfLength + 0.35, -0.38, 0.3);
        anchor("south pole", -halfLength - 0.35, -0.38, 0.3);

        // Field lines of a dipole: r = C sin²θ, θ measured from the magnet's length. The same lines
        // turned a quarter round the magnet, so the field reads as 3D.
        SceneNode Lines()
        {
            var lines = new SceneNode();
            foreach (var size in new[] { 1.5, 2.3, 3.3 })
            {
                var startAngle = Math.Asin(Math.Min(1, Math.Sqrt(halfLength / size)));
                foreach (var side in new[] { 1.0, -1.0 })
                {
                    var points = new List<Vector3D> { P(halfLength, 0.08 * side, 0) };
                    for (var step = 0; step <= 28; step++)
                    {
                        var theta = startAngle + step / 28.0 * (Math.PI - 2 * startAngle);
                        var r = size * Math.Sin(theta) * Math.Sin(theta);
                        points.Add(P(r * Math.Cos(theta), side * r * Math.Sin(theta), 0));
                    }
                    points.Add(P(-halfLength, 0.08 * side, 0));
                    lines.Add(Tube([.. points], 0.012, teal));
                    // At the top of each loop the field runs from north to south, that is to the left.
                    lines.Add(ArrowHead(P(0, side * size, 0), P(-1, 0, 0), teal));
                }
            }
            return lines;
        }
        root.Add(Lines());
        var turned = root.Add(new SceneNode { Angles = P(Math.PI / 2, 0, 0) });
        turned.Add(Lines());
        anchor("magnetic field lines", 0, 2.3 + 0.25, 0);

        // Straight out of the north end and straight into the south end.
        root.Add(Stick(P(halfLength, 0, 0), P(2.3, 0, 0), 0.012, teal));
        root.Add(ArrowHead(P(2.38, 0, 0), P(1, 0, 0), teal));
        root.Add(Stick(P(-2.4, 0, 0), P(-halfLength, 0, 0), 0.012, teal));
        root.Add(ArrowHead(P(-halfLength - 0.12, 0, 0), P(1, 0, 0), teal));
        anchor("field direction", 1.9, 0.22, 0);

        // A compass above the magnet points along the field, its north end to the left.
        var compass = root.Add(new SceneNode { Position = P(0, 1.0, 0.6) });
        compass.Add(Solid(Mesh.Cylinder(0.2, 0.04, 32), white, angles: P(Math.PI / 2, 0, 0)));
        compass.Add(Capsule(P(-0.08, 0, 0.04), 0.025, 0.18, P(0, 0, Math.PI / 2), red));
        compass.Add(Capsule(P(0.08, 0, 0.04), 0.025, 0.18, P(0, 0, Math.PI / 2), blue));
        anchor("compass", 0, 1.32, 0.6);
        return built;
    }

    // ---------------------------------------------------------------- flower

    /// <summary>A flower with the petals see-through, so the stamens and pistil inside can be named.</summary>
    private static Built Flower()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));

        root.Add(Tube([P(0, -2.2, 0), P(0.05, -1.4, 0), P(0, -0.55, 0)], 0.07, green));
        root.Add(Ellipsoid(P(0.45, -1.45, 0), P(0.42, 0.08, 0.17), green));
        anchor("stem", 0.18, -1.9, 0);
        root.Add(Ellipsoid(P(0, -0.5, 0), P(0.26, 0.14, 0.26), green));
        anchor("receptacle", -0.7, -0.68, 0);

        for (var index = 0; index < 5; index++)
        {
            var angle = index / 5.0 * 2 * Math.PI + 0.3;
            var sepal = Ellipsoid(P(Math.Cos(angle) * 0.38, -0.5, Math.Sin(angle) * 0.38), P(0.3, 0.05, 0.12), green);
            sepal.Angles = P(0, -angle, -0.35);
            root.Add(sepal);
        }
        anchor("sepals", 0.85, -0.62, 0);

        for (var index = 0; index < 6; index++)
        {
            var angle = index / 6.0 * 2 * Math.PI;
            var petal = Ellipsoid(P(Math.Cos(angle) * 0.72, 0, Math.Sin(angle) * 0.72), P(0.62, 0.06, 0.3), petalPink, 0.45);
            petal.Angles = P(0, -angle, 0.55);
            root.Add(petal);
        }
        anchor("petals", -1.45, 0.45, 0);

        // The pistil: ovary with ovules, style, stigma.
        root.Add(Ellipsoid(P(0, -0.18, 0), P(0.2, 0.26, 0.2), green, 0.5));
        foreach (var (x, y) in new[] { (-0.07, -0.25), (0.07, -0.22), (0.0, -0.1), (-0.05, -0.05) }) root.Add(Ball(P(x, y, 0), 0.045, white));
        anchor("ovary", 0.62, -0.3, 0.25);
        anchor("ovules", -0.62, -0.1, 0.3);
        root.Add(Stick(P(0, 0.06, 0), P(0, 0.85, 0), 0.035, green));
        anchor("style", -0.42, 0.5, 0.15);
        root.Add(Ellipsoid(P(0, 0.9, 0), P(0.11, 0.06, 0.11), amber));
        anchor("stigma", 0, 1.1, 0);
        anchor("pistil", -0.55, 1.05, 0);

        // Stamens: a filament with an anther on top, in a ring round the pistil.
        for (var index = 0; index < 6; index++)
        {
            var angle = index / 6.0 * 2 * Math.PI + 0.5;
            var top = P(Math.Cos(angle) * 0.42, 0.62, Math.Sin(angle) * 0.42);
            root.Add(Stick(P(Math.Cos(angle) * 0.18, -0.25, Math.Sin(angle) * 0.18), top, 0.015, white));
            root.Add(Ellipsoid(top, P(0.06, 0.1, 0.06), amber));
        }
        anchor("stamen", 0.95, 0.62, 0.2);
        anchor("anther", 0.6, 1.0, -0.3);
        anchor("filament", 0.85, 0.22, 0.4);
        return built;
    }

    // ---------------------------------------------------------------- lungs

    /// <summary>The airways and lungs from the front, as if facing the person: their right lung is on
    /// the left of the picture. They breathe: in for 2 seconds, out for 2, the diaphragm drops and
    /// the lungs fill.</summary>
    private static Built Lungs()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));

        SceneNode Lung(Vector3D at, Vector3D radii)
        {
            var group = root.Add(new SceneNode { Position = at, Animate = (n, t) => n.Position = at + P(0, -0.06 * Breath(t, 2), 0) });
            group.Add(new SceneNode
            {
                Mesh = Mesh.Sphere(), Color = lungPink, Opacity = 0.35, Scale = radii,
                Animate = (n, t) =>
                {
                    var k = Breath(t, 2);
                    n.Scale = P(radii.X * (1 + 0.08 * k), radii.Y * (1 + 0.1 * k), radii.Z * (1 + 0.08 * k));
                },
            });
            return group;
        }
        var rightLung = Lung(P(-0.85, -0.2, 0), P(0.7, 1.25, 0.55));
        var leftLung = Lung(P(0.85, -0.25, 0), P(0.62, 1.18, 0.55));
        built.Anchors["right lung"] = new PartAnchor(rightLung, P(-0.25, 1.15, 0));
        built.Anchors["left lung"] = new PartAnchor(leftLung, P(0.25, 1.1, 0));

        // Trachea with its rings, splitting into the two bronchi.
        root.Add(Stick(P(0, 2.0, 0), P(0, 0.75, 0), 0.11, white));
        for (var step = 0; step < 6; step++) root.Add(Ring(0.12, 0.018, grey, P(0, 1.85 - step * 0.2, 0), flat: false));
        anchor("trachea", 0.32, 1.65, 0);
        foreach (var side in new[] { -1.0, 1.0 })
        {
            root.Add(Tube([P(0, 0.75, 0), P(side * 0.35, 0.5, 0), P(side * 0.7, 0.2, 0)], 0.075, white));
            // Bronchioles: two more branchings in each lung.
            foreach (var (dx, dy) in new[] { (0.25, 0.25), (0.3, -0.35), (-0.05, -0.55) })
            {
                var mid = P(side * (0.7 + dx * 0.6), 0.2 + dy * 0.8, 0);
                root.Add(Tube([P(side * 0.7, 0.2, 0), mid], 0.035, white));
                foreach (var fork in new[] { -0.18, 0.18 })
                    root.Add(Stick(mid, P(mid.X + side * 0.22 + fork * 0.5, mid.Y - 0.25 + fork, 0), 0.018, white));
            }
        }
        anchor("bronchi", 0.5, 0.68, 0.2);
        anchor("bronchioles", 1.3, -0.45, 0.25);

        // A bunch of air sacs at the end of one bronchiole, drawn large.
        var sacs = root.Add(new SceneNode { Position = P(-1.22, -0.56, 0.08) });
        foreach (var (x, y, z) in new[] { (0.0, 0.0, 0.0), (0.12, 0.05, 0.05), (-0.1, 0.08, -0.04), (0.04, -0.1, 0.06), (-0.06, -0.08, 0.08), (0.1, -0.06, -0.08) })
            sacs.Add(Ball(P(x, y, z), 0.075, red));
        anchor("alveoli", -1.3, -0.85, 0.2);

        // The diaphragm: a shallow dome under both lungs; it drops as the lungs fill.
        var diaphragm = root.Add(new SceneNode { Animate = (n, t) => n.Position = P(0, -0.18 * Breath(t, 2), 0) });
        diaphragm.Add(Ellipsoid(P(0, -1.6, 0), P(1.7, 0.2, 0.6), amber, 0.7));
        built.Anchors["diaphragm"] = new PartAnchor(diaphragm, P(0, -2.05, 0.3));
        return built;
    }
}
