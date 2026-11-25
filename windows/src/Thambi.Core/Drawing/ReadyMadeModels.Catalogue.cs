using Thambi.Core.Design;

namespace Thambi.Core.Drawing;

/// <summary>The fourteen models themselves.</summary>
public static partial class ReadyMadeModels
{
    private static Action<string, double, double, double> Anchor(Built built) => (name, x, y, z) => built.Anchors[name] = new PartAnchor(built.Root, P(x, y, z));

    /// <summary>Four chambers and the great vessels, seen from the front. Red carries oxygen-rich blood, blue oxygen-poor, as in a textbook figure.</summary>
    private static Built Heart()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        root.Add(Ellipsoid(at: P(0.48, -0.55, 0), radii: P(0.78, 1.05, 0.75), color: red));
        anchor("left ventricle", 1.15, -0.9, 0.5);
        root.Add(Ellipsoid(at: P(-0.42, -0.45, 0.22), radii: P(0.72, 0.92, 0.62), color: deepBlue));
        anchor("right ventricle", -1.1, -0.85, 0.6);
        root.Add(Ellipsoid(at: P(0.55, 0.72, -0.22), radii: P(0.5, 0.42, 0.45), color: red));
        anchor("left atrium", 1.25, 0.55, 0);
        root.Add(Ellipsoid(at: P(-0.68, 0.7, 0), radii: P(0.5, 0.48, 0.45), color: deepBlue));
        anchor("right atrium", -1.4, 0.55, 0.3);

        root.Add(Tube([P(0.25, 0.4, 0.1), P(0.2, 1.45, 0.05), P(0.5, 1.9, -0.15), P(0.95, 1.75, -0.38), P(1.08, 1.1, -0.48), P(1.08, 0.3, -0.5)], 0.2, red));
        anchor("aorta", 0.6, 2.25, -0.15);
        root.Add(Tube([P(-0.25, 0.35, 0.42), P(-0.08, 1.12, 0.36), P(0.55, 1.36, 0.14)], 0.16, deepBlue));
        root.Add(Tube([P(-0.08, 1.12, 0.36), P(-0.78, 1.42, 0.12)], 0.16, deepBlue));
        anchor("pulmonary artery", -0.2, 1.5, 0.75);
        root.Add(Tube([P(-0.72, 2.05, -0.05), P(-0.7, 1.05, 0)], 0.16, deepBlue));
        root.Add(Tube([P(-0.72, -1.7, -0.12), P(-0.7, 0.32, -0.02)], 0.16, deepBlue));
        anchor("vena cava", -1.2, 2.1, 0);
        root.Add(Tube([P(1.45, 0.98, -0.5), P(0.9, 0.82, -0.32)], 0.09, red));
        root.Add(Tube([P(1.45, 0.62, -0.5), P(0.9, 0.64, -0.32)], 0.09, red));
        anchor("pulmonary veins", 1.75, 0.95, -0.4);
        return built;
    }

    private static Built Cell()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        var random = new SteadyRandom(7);
        root.Add(Ellipsoid(at: P(0, 0, 0), radii: P(2.05, 1.85, 2.0), color: teal, opacity: 0.16));
        anchor("cell membrane", -1.7, 1.55, 0.4);
        var nucleus = P(-0.35, 0.1, 0);
        root.Add(Ellipsoid(nucleus, P(0.72, 0.7, 0.7), blue, 0.6));
        anchor("nucleus", -1.2, 0.85, 0.5);
        root.Add(Ball(P(-0.28, 0.18, 0.1), 0.22, deepBlue));
        anchor("nucleolus", -0.28, 0.18, 0.5);

        // Endoplasmic reticulum: folded sheets wrapped round the nucleus.
        for (var i = 0; i < 3; i++)
        {
            var fold = Ring(0.92 + 0.12 * i, 0.045, teal, nucleus, P(0.25 * i - 0.2, 0, 0.18 * i), flat: false);
            fold.Scale = P(1, 2.4, 1);
            root.Add(fold);
        }
        anchor("endoplasmic reticulum", -1.45, -0.55, 0.6);

        // Mitochondria: short rounded rods.
        foreach (var (place, tilt) in new[] { (P(1.15, 0.75, 0.3), 0.6), (P(0.6, -1.05, 0.7), -0.9), (P(-1.1, -1.0, -0.4), 0.3), (P(0.2, 1.2, -0.8), 1.2), (P(1.2, -0.2, -0.9), -0.4) })
            root.Add(Capsule(place, 0.14, 0.6, P(tilt, tilt * 0.7, 1.1 - tilt), amber));
        anchor("mitochondria", 1.5, 1.0, 0.35);

        // Golgi apparatus: a stack of curved, flattened sacs.
        for (var i = 0; i < 5; i++) root.Add(Ellipsoid(P(1.0, -0.62 - 0.11 * i, 0.15), P(0.5 - 0.05 * i, 0.04, 0.26), green));
        anchor("golgi apparatus", 1.55, -1.25, 0.3);

        for (var i = 0; i < 34; i++)
        {
            var place = random.PointInBall(1.6);
            // Keep them out of the nucleus.
            if ((place - nucleus).Dot(place - nucleus) > 0.85) root.Add(Ball(place, 0.04, white));
        }
        anchor("ribosomes", -0.7, -1.5, 1.0);
        foreach (var place in new[] { P(0.1, -1.3, -0.2), P(-0.9, 1.1, 0.5), P(0.9, 0.2, 1.1), P(-0.2, -0.6, -1.3) }) root.Add(Ball(place, 0.13, red));
        anchor("lysosomes", 0.1, -1.6, -0.2);
        root.Add(Stick(P(0.45, 1.0, 0.4), P(0.78, 1.0, 0.4), 0.06, grey));
        root.Add(Stick(P(0.62, 0.8, 0.52), P(0.62, 1.12, 0.52), 0.06, grey));
        anchor("centrioles", 0.75, 1.62, 0.5);
        return built;
    }

    /// <summary>One cylinder of a four-stroke engine, running: intake, compression, power, exhaust. The still frame is part-way down the intake stroke.</summary>
    private static Built Engine()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        const double crankY = -1.6, crankRadius = 0.5, rodLength = 1.6, secondsPerTurn = 2.0, stroke = secondsPerTurn / 2;
        static double PinHeight(double angle) => crankY + crankRadius * Math.Cos(angle) + Math.Sqrt(rodLength * rodLength - crankRadius * crankRadius * Math.Sin(angle) * Math.Sin(angle));
        static double CrankAngle(double t) => Math.PI / 3 + t * 2 * Math.PI / secondsPerTurn;

        // Cylinder wall, see-through so the piston shows.
        root.Add(Solid(Mesh.Tube(0.63, 0.72, 1.9), grey, P(0, 0.45, 0), opacity: 0.28));
        root.Add(Solid(Mesh.Cylinder(0.72, 0.1), grey, P(0, 1.45, 0)));
        anchor("cylinder", -1.15, 0.6, 0);

        var piston = root.Add(new SceneNode { Animate = (n, t) => n.Position = P(0, PinHeight(CrankAngle(t)), 0), Position = P(0, PinHeight(Math.PI / 3), 0) });
        piston.Add(Solid(Mesh.Cylinder(0.6, 0.5, 40), white, P(0, 0.12, 0)));
        built.Anchors["piston"] = new PartAnchor(piston, P(1.15, 0.2, 0));

        var crank = root.Add(new SceneNode { Position = P(0, crankY, 0), Angles = P(0, 0, Math.PI / 3), Animate = (n, t) => n.Angles = P(0, 0, CrankAngle(t)) });
        crank.Add(Solid(Mesh.Cylinder(0.62, 0.14, 40), amber, P(0, 0, -0.2), P(Math.PI / 2, 0, 0)));
        crank.Add(Stick(P(0, 0, -0.9), P(0, 0, -0.2), 0.12, amber));
        crank.Add(Ball(P(0, crankRadius, 0), 0.11, amber));
        anchor("crankshaft", 1.1, crankY - 0.3, 0);

        // The rod hangs from the piston's pin and always aims at the crank pin.
        static void Aim(SceneNode rod, double t)
        {
            var angle = CrankAngle(t);
            var top = P(0, PinHeight(angle), 0);
            var pin = P(-crankRadius * Math.Sin(angle), crankY + crankRadius * Math.Cos(angle), 0);
            rod.Orientation = Placement.Upright(top - pin);
            rod.Position = (top + pin) * 0.5;
        }
        var rod = root.Add(Solid(Mesh.Cylinder(0.07, rodLength), teal));
        rod.Animate = Aim;
        Aim(rod, 0);
        anchor("connecting rod", -1.0, -0.75, 0);

        // Valves and spark plug in the head. The time starts a sixth of a turn into the intake stroke.
        void Valve(double x, DesignTokens.ThemedColor color, double opensAt, double still)
        {
            var valve = root.Add(new SceneNode { Position = P(x, still, 0) });
            valve.Add(Stick(P(0, 0, 0), P(0, 0.5, 0), 0.04, color));
            valve.Add(Solid(Mesh.Cylinder(0.17, 0.05), color));
            valve.Animate = (n, t) =>
            {
                var moment = (t + secondsPerTurn / 6) % (stroke * 4) - opensAt * stroke;
                var open = moment is > 0 and < stroke ? Math.Min(1, Math.Min(moment, stroke - moment) / 0.12) : 0;
                n.Position = P(x, 1.36 - 0.13 * open, 0);
            };
        }
        Valve(-0.32, blue, 0, 1.24);
        Valve(0.32, red, 3, 1.36);
        anchor("intake valve", -0.75, 2.1, 0);
        anchor("exhaust valve", 0.75, 2.1, 0);
        root.Add(Stick(P(0, 1.42, 0), P(0, 1.85, 0), 0.06, white));
        var spark = root.Add(Ball(P(0, 1.3, 0), 0.1, amber, flat: true));
        spark.Visibility = 0;
        spark.Animate = (n, t) => n.Visibility = Math.Max(0, Loop(t + secondsPerTurn / 6, (0, 0), (stroke * 2 - 0.05, 0), (stroke * 2 - 0.01, 1), (stroke * 2 + 0.21, 0), (stroke * 4, 0)));
        anchor("spark plug", 0, 2.45, 0);
        return built;
    }

    private static Built Dna()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        const int pairs = 22;
        const double rise = 0.24, radius = 0.85, twist = Math.PI * 2 / 10.5;
        var random = new SteadyRandom(11);
        Vector3D? lastFirst = null, lastSecond = null;
        double adenineThymine = -1, guanineCytosine = 1;
        var (hasFirstAnchor, hasSecondAnchor) = (false, false);
        for (var i = 0; i < pairs; i++)
        {
            double angle = i * twist, y = (i - (pairs - 1) / 2.0) * rise;
            var first = P(radius * Math.Cos(angle), y, radius * Math.Sin(angle));
            // The second strand sits a little less than half a turn round, which makes the two grooves.
            var second = P(radius * Math.Cos(angle + 2.4), y, radius * Math.Sin(angle + 2.4));
            root.Add(Ball(first, 0.1, blue));
            root.Add(Ball(second, 0.1, teal));
            if (lastFirst is { } a) root.Add(Stick(a, first, 0.06, blue));
            if (lastSecond is { } b) root.Add(Stick(b, second, 0.06, teal));
            (lastFirst, lastSecond) = (first, second);

            // Each rung is two bases meeting in the middle: A with T, G with C.
            var middle = (first + second) * 0.5;
            var isAdenineThymine = random.Next() < 0.5;
            var isFlipped = random.Next() < 0.5;
            var (one, two) = isAdenineThymine ? (amber, red) : (green, white);
            root.Add(Stick(first, middle, 0.045, isFlipped ? two : one));
            root.Add(Stick(middle, second, 0.045, isFlipped ? one : two));
            if (isAdenineThymine && !hasFirstAnchor && i > 3) (adenineThymine, hasFirstAnchor) = (y, true);
            if (!isAdenineThymine && !hasSecondAnchor && i > 12) (guanineCytosine, hasSecondAnchor) = (y, true);
        }
        anchor("sugar-phosphate backbone", 1.35, (pairs - 1) / 2.0 * rise * 0.6, 0);
        anchor("base pairs", -1.45, 0, 0);
        anchor("adenine-thymine pair", 1.5, adenineThymine, 0.2);
        anchor("guanine-cytosine pair", -1.5, guanineCytosine, 0.2);
        return built;
    }

    /// <summary>Carbon in the Bohr picture: six protons and six neutrons, two electrons then four.</summary>
    private static Built CarbonAtom()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        var random = new SteadyRandom(3);
        for (var i = 0; i < 12; i++) root.Add(Ball(random.PointInBall(0.26), 0.13, i % 2 == 0 ? red : grey));
        anchor("nucleus", 0, 0.5, 0);
        anchor("protons", -0.62, -0.1, 0.2);
        anchor("neutrons", 0.66, -0.12, 0.2);
        foreach (var (radius, electrons, seconds, tilt, start) in new[] { (1.1, 2, 5.0, 0.18, 0.0), (1.95, 4, 9.0, -0.12, 0.6) })
        {
            var shell = root.Add(new SceneNode { Angles = P(tilt, 0, tilt * 0.6) });
            shell.Add(Ring(radius, 0.012, grey));
            var spinner = shell.Add(new SceneNode());
            Turning(spinner, seconds);
            for (var i = 0; i < electrons; i++)
            {
                var angle = Math.PI * 2 * i / electrons + start;
                var electron = spinner.Add(Ball(P(radius * Math.Cos(angle), 0, radius * Math.Sin(angle)), 0.085, blue));
                // A label sits in its node's own space, and an electron's is scaled to its size.
                if (!built.Anchors.ContainsKey("electrons")) built.Anchors["electrons"] = new PartAnchor(electron, P(0, 0.2 / 0.085, 0));
            }
        }
        anchor("electron shells", 0, 0.42, -2.0);
        return built;
    }

    /// <summary>The sun and eight planets in order. Sizes and distances are squeezed to fit: at true scale the planets would be invisible specks.</summary>
    private static Built SolarSystem()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        root.Add(Ball(P(0, 0, 0), 0.5, amber, flat: true));
        anchor("sun", 0, 0.62, 0);
        var index = 0;
        foreach (var (name, radius, distance, color, seconds) in new[]
        {
            ("mercury", 0.055, 0.9, grey, 6.0), ("venus", 0.1, 1.22, white, 10), ("earth", 0.105, 1.58, blue, 14), ("mars", 0.075, 1.95, red, 20),
            ("jupiter", 0.27, 2.6, amber, 34), ("saturn", 0.22, 3.3, white, 46), ("uranus", 0.16, 3.9, teal, 60), ("neptune", 0.155, 4.4, deepBlue, 76),
        })
        {
            root.Add(Ring(distance, 0.006, line));
            var start = index++ * 0.83;
            var orbit = root.Add(new SceneNode { Angles = P(0, start, 0) });
            Turning(orbit, seconds, start);
            var body = orbit.Add(new SceneNode { Position = P(distance, 0, 0) });
            body.Add(Ball(P(0, 0, 0), radius, color));
            if (name == "saturn")
            {
                var rings = body.Add(Ring(radius * 1.75, 0.03, grey, angles: P(0.4, 0, 0)));
                rings.Scale = P(1, 0.15, 1);
            }
            built.Anchors[name] = new PartAnchor(body, P(0, radius + 0.1, 0));
        }
        return built;
    }

    /// <summary>A box-shaped cell inside a stiff wall, with a large central vacuole and chloroplasts.</summary>
    private static Built PlantCell()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        root.Add(RoundedBox(P(0, 0, 0), P(3.7, 2.7, 2.3), 0.32, green, 0.2));
        anchor("cell wall", -1.95, 1.5, 0.9);
        root.Add(RoundedBox(P(0, 0, 0), P(3.45, 2.45, 2.05), 0.3, teal, 0.12));
        anchor("cell membrane", -1.5, -1.4, 0.95);
        root.Add(Ellipsoid(P(0.25, -0.05, 0), P(1.0, 0.72, 0.62), blue, 0.38));
        anchor("vacuole", 0.35, -0.05, 0.75);
        root.Add(Ellipsoid(P(-1.12, 0.52, 0.2), P(0.4, 0.38, 0.38), deepBlue, 0.75));
        root.Add(Ball(P(-1.08, 0.56, 0.32), 0.13, blue));
        anchor("nucleus", -1.15, 1.0, 0.45);
        foreach (var (place, tilt) in new[] { (P(1.3, 0.85, 0.4), 0.4), (P(1.32, -0.82, -0.3), -0.5), (P(-0.4, -0.95, 0.5), 0.2), (P(-1.3, -0.62, -0.4), -0.3), (P(0.5, 0.92, -0.5), 0.6), (P(-0.35, 0.95, 0.62), -0.2) })
        {
            var chloroplast = root.Add(Ellipsoid(place, P(0.28, 0.11, 0.17), green));
            chloroplast.Angles = P(tilt, tilt * 1.3, tilt * 0.5);
        }
        anchor("chloroplasts", 1.5, 1.1, 0.45);
        foreach (var (place, tilt) in new[] { (P(-1.3, -0.1, 0.62), 0.9), (P(1.3, 0.05, 0.68), -0.7), (P(0.95, -0.98, 0.5), 1.4) })
            root.Add(Capsule(place, 0.1, 0.46, P(tilt, 0.3, 1.1 - tilt), amber));
        anchor("mitochondria", 1.45, -0.25, 0.85);
        return built;
    }

    /// <summary>A nerve cell. Moving, a signal jumps from gap to gap down the axon, as it does in a myelinated nerve.</summary>
    private static Built Neuron()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        root.Add(Ellipsoid(P(-2.2, 0, 0), P(0.55, 0.5, 0.5), teal, 0.55));
        anchor("cell body", -2.2, -0.78, 0.4);
        root.Add(Ball(P(-2.2, 0, 0), 0.2, deepBlue));
        anchor("nucleus", -2.2, 0.0, 0.55);

        // Dendrites: branching twigs reaching out from the cell body.
        foreach (var (angle, lean) in new[] { (2.05, 0.3), (2.7, -0.25), (3.3, 0.2), (3.95, -0.3), (4.5, 0.25) })
        {
            double dx = Math.Cos(angle), dy = Math.Sin(angle);
            var middle = P(-2.2 + dx, 0.95 * dy, lean);
            root.Add(Tube([P(-2.2 + 0.45 * dx, 0.42 * dy, 0), middle], 0.05, teal));
            foreach (var fork in new[] { -0.5, 0.5 })
                root.Add(Tube([middle, P(middle.X + 0.45 * Math.Cos(angle + fork), middle.Y + 0.45 * Math.Sin(angle + fork), lean * 1.6)], 0.03, teal));
        }
        anchor("dendrites", -3.25, 1.0, 0.3);
        root.Add(Tube([P(-1.66, 0, 0), P(2.4, 0, 0)], 0.07, teal));
        anchor("axon", 1.65, -0.38, 0.1);

        // Myelin sheath in segments; the bare gaps between them are the nodes of Ranvier.
        foreach (var x in new[] { -1.1, -0.3, 0.5, 1.3 }) root.Add(Capsule(P(x, 0, 0), 0.16, 0.7, P(0, 0, Math.PI / 2), white));
        anchor("myelin sheath", -0.9, 0.55, 0.1);
        anchor("nodes of ranvier", 0.1, -0.42, 0.15);
        Vector3D[] ends = [P(2.95, 0.48, 0.12), P(3.08, 0, -0.1), P(2.92, -0.48, 0.15)];
        foreach (var end in ends)
        {
            root.Add(Tube([P(2.4, 0, 0), end], 0.035, teal));
            root.Add(Ball(end, 0.1, amber));
        }
        anchor("axon terminals", 3.15, 0.75, 0.1);

        // The signal: a small glowing bead. The still frame shows it at a gap.
        var impulse = root.Add(new SceneNode { Position = P(0.1, 0, 0) });
        impulse.Add(Ball(P(0, 0, 0), 0.11, amber, flat: true));
        built.Anchors["nerve impulse"] = new PartAnchor(impulse, P(0, 0.28, 0));
        var stops = new List<(double At, Vector3D Place)> { (0, P(-1.66, 0, 0)), (0.1, P(-1.66, 0, 0)) };
        foreach (var x in new[] { -0.7, 0.1, 0.9, 1.7, 2.4 })
        {
            stops.Add((stops[^1].At + 0.14, P(x, 0, 0)));
            stops.Add((stops[^1].At + 0.22, P(x, 0, 0)));
        }
        var arrives = stops[^1].At;
        stops.Add((arrives + 0.2, ends[1]));
        stops.Add((arrives + 1.2, ends[1]));
        // Time 0 is the still frame: part-way along, waiting at the second gap.
        const double offset = 0.1 + 0.36 + 0.2;
        impulse.Animate = (n, t) =>
        {
            n.Position = Along(t + offset, stops.ToArray());
            n.Visibility = Math.Max(0.002, Loop(t + offset, (0, 0), (0.1, 1), (arrives, 1), (arrives + 0.3, 0), (arrives + 1.2, 0)));
        };
        return built;
    }

    /// <summary>The Earth cut through the middle. The crust is drawn far thicker than it is (at true scale it would be thinner than a line).</summary>
    private static Built EarthLayers()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        foreach (var (outer, inner, color, opacity) in new[] { (2.0, 1.84, green, 0.14), (1.84, 1.1, red, 0.16), (1.1, 0.42, amber, 0.24), (0.42, 0.0, white, 1.0) })
        {
            // The cut face, a flat ring, and the layer as a faint shell so it still reads from the side.
            root.Add(Solid(inner > 0 ? Mesh.Tube(inner, outer, 0.04, 72) : Mesh.Cylinder(outer, 0.04, 48), color, angles: P(Math.PI / 2, 0, 0)));
            root.Add(Ellipsoid(P(0, 0, 0), P(outer, outer, outer), color, opacity));
        }
        anchor("crust", 0.0, 2.22, 0.1);
        anchor("mantle", 1.15, 0.95, 0.1);
        anchor("outer core", 0.55, -0.55, 0.1);
        anchor("inner core", 0.0, 0.0, 0.1);
        return built;
    }

    /// <summary>A simple DC motor: a coil on an axle between two magnets, with a split-ring commutator and brushes. Moving, the coil turns.</summary>
    private static Built Motor()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        root.Add(RoundedBox(P(-1.55, 0, 0), P(0.6, 1.5, 1.3), 0.05, red));
        anchor("north pole", -1.55, 0.98, 0.3);
        root.Add(RoundedBox(P(1.55, 0, 0), P(0.6, 1.5, 1.3), 0.05, blue));
        anchor("south pole", 1.55, 0.98, 0.3);
        // Field lines run from north to south.
        foreach (var (y, z) in new[] { (0.45, 0.35), (-0.45, 0.35), (0.45, -0.35), (-0.45, -0.35) })
        {
            root.Add(Stick(P(-1.2, y, z), P(1.05, y, z), 0.012, teal));
            root.Add(Cone(P(1.05, y, z), P(1.19, y, z), 0.045, teal));
        }
        anchor("magnetic field", 0, -0.78, 0.55);

        // Everything that turns sits on the rotor; the axle runs front to back (z).
        var rotor = root.Add(new SceneNode { Angles = P(0, 0, 0.5) });
        Turning(rotor, 3, 0.5, aboutZ: true);
        rotor.Add(Stick(P(0, 0, -1.7), P(0, 0, 1.15), 0.05, grey));
        rotor.Add(Tube([P(0.2, 0, -1.02), P(0.8, 0, -0.72), P(0.8, 0, 0.72), P(-0.8, 0, 0.72), P(-0.8, 0, -0.72), P(-0.2, 0, -1.02)], 0.05, amber));
        var ring = rotor.Add(Solid(Mesh.Tube(0.1, 0.2, 0.28), amber, P(0, 0, -1.12), P(Math.PI / 2, 0, 0)));
        ring.Scale = P(1, 1, 0.92);
        // The gap that makes it a split ring.
        rotor.Add(RoundedBox(P(0, 0, -1.12), P(0.03, 0.42, 0.3), 0, grey));
        anchor("coil", 0.0, 0.95, 0.75);
        anchor("commutator", 0.0, 0.55, -1.15);
        anchor("axle", 0.0, 0.25, 1.35);
        foreach (var x in new[] { -0.3, 0.3 })
        {
            root.Add(RoundedBox(P(x, 0, -1.12), P(0.2, 0.16, 0.2), 0.02, grey));
            root.Add(Stick(P(x * 1.3, 0, -1.12), P(x * 2.4, -0.9, -1.12), 0.018, grey));
        }
        anchor("brushes", -0.75, -0.55, -1.15);
        return built;
    }

    /// <summary>The eye from the side, cut open: light comes in from the left and meets at the retina.</summary>
    private static Built Eye()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        // The cut face of the coats, drawn as arcs so the front stays open for the cornea.
        void Arc(double radius, double thickness, DesignTokens.ThemedColor color) => root.Add(Tube(Enumerable.Range(0, 47).Select(i =>
        {
            var angle = (-148.0 + 296.0 * i / 46) * Math.PI / 180;
            return P(radius * Math.Cos(angle), radius * Math.Sin(angle), 0);
        }).ToArray(), thickness, color));
        Arc(1.6, 0.07, white);
        Arc(1.46, 0.045, red);
        root.Add(Ellipsoid(P(0, 0, 0), P(1.55, 1.55, 1.55), white, 0.1));
        anchor("sclera", 0.5, 1.86, 0.1);
        anchor("retina", 1.05, -1.0, 0.35);
        // The cornea bulges out at the front.
        root.Add(Ellipsoid(P(-1.18, 0, 0), P(0.62, 0.88, 0.88), teal, 0.22));
        anchor("cornea", -1.9, -1.0, 0.2);
        // The iris: a ring with the pupil as its hole.
        root.Add(Solid(Mesh.Tube(0.27, 0.8, 0.06), blue, P(-1.12, 0, 0), P(0, 0, Math.PI / 2)));
        anchor("iris", -1.5, 1.05, 0.3);
        anchor("pupil", -1.25, -0.02, 0.75);
        root.Add(Ellipsoid(P(-0.82, 0, 0), P(0.24, 0.55, 0.55), teal, 0.6));
        anchor("lens", -0.6, 0.82, 0.2);
        anchor("vitreous humour", 0.35, 0.25, 0.3);
        root.Add(Tube([P(1.5, -0.28, 0), P(1.9, -0.42, 0), P(2.5, -0.58, 0)], 0.17, amber));
        anchor("optic nerve", 2.35, -0.95, 0.2);
        // Light bends at the cornea and lens and crosses to a point on the retina, upside down.
        foreach (var y in new[] { 0.42, 0, -0.42 })
            root.Add(Tube([P(-3.2, y, 0.05), P(-1.62, y * 0.75, 0.05), P(-0.82, y * 0.55, 0.05), P(1.42, 0.05, 0.05)], 0.016, amber));
        anchor("light rays", -2.8, 0.72, 0.1);
        return built;
    }

    /// <summary>A square iron core with many turns on one side and half as many on the other.</summary>
    private static Built Transformer()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        foreach (var (center, size) in new[]
        {
            (P(-1.1, 0, 0), P(0.45, 2.4, 0.5)), (P(1.1, 0, 0), P(0.45, 2.4, 0.5)), (P(0, 1.2, 0), P(2.65, 0.45, 0.5)), (P(0, -1.2, 0), P(2.65, 0.45, 0.5)),
        }) root.Add(RoundedBox(center, size, 0.04, grey));
        anchor("iron core", 0, 1.72, 0.3);
        void Coil(double x, int turns, DesignTokens.ThemedColor color)
        {
            for (var i = 0; i < turns; i++) root.Add(Ring(0.44, 0.055, color, P(x, -0.75 + 1.5 * i / Math.Max(1, turns - 1), 0), flat: false));
        }
        Coil(-1.1, 12, amber);
        Coil(1.1, 6, teal);
        anchor("primary coil", -1.1, 0.0, 0.75);
        anchor("secondary coil", 1.1, 0.0, 0.75);
        root.Add(Ring(0.4, 0.03, amber, P(-2.5, 0, 0), P(Math.PI / 2, 0, 0)));
        root.Add(RoundedBox(P(2.5, 0, 0), P(0.28, 0.9, 0.28), 0.04, teal));
        foreach (var y in new[] { -0.75, 0.75 })
        {
            root.Add(Tube([P(-1.52, y, 0), P(-2.5, y, 0), P(-2.5, Math.Sign(y) * 0.4, 0)], 0.03, amber));
            root.Add(Tube([P(1.52, y, 0), P(2.5, y, 0), P(2.5, Math.Sign(y) * 0.45, 0)], 0.03, teal));
        }
        anchor("alternating supply", -2.5, 1.0, 0.2);
        anchor("load", 2.5, 1.0, 0.2);
        // The flux runs round the core and reverses with the current.
        Vector3D[] path = [P(-1.1, -1.2, 0.3), P(-1.1, 1.2, 0.3), P(1.1, 1.2, 0.3), P(1.1, -1.2, 0.3)];
        for (var i = 0; i < 4; i++) root.Add(Stick(path[i], path[(i + 1) % 4], 0.02, blue));
        anchor("magnetic flux", 0, -1.72, 0.35);
        var bead = root.Add(Ball(path[0], 0.09, blue, flat: true));
        int[] order = [0, 1, 2, 3, 0, 3, 2, 1, 0];
        bead.Animate = (n, t) => n.Position = Along(t, order.Select((corner, i) => (i * 0.8, path[corner])).ToArray());
        return built;
    }

    /// <summary>A stratovolcano with its layers see-through: magma chamber, vents and layers.</summary>
    private static Built Volcano()
    {
        var built = new Built();
        var (root, anchor) = (built.Root, Anchor(built));
        foreach (var (bottom, height, color, opacity) in new[] { (2.2, 2.0, grey, 0.34), (1.75, 1.75, red, 0.3), (1.3, 1.5, grey, 0.3) })
            root.Add(Solid(Mesh.Cone(0.28, bottom, height, 48), color, P(0, height / 2 - 0.6, 0), opacity: opacity));
        anchor("ash and lava layers", -1.75, 0.35, 0.5);
        anchor("crater", 0.62, 1.6, 0.1);
        root.Add(Ellipsoid(P(0, -1.5, 0), P(1.15, 0.5, 0.8), red));
        anchor("magma chamber", 0, -2.25, 0.3);
        root.Add(Tube([P(0, -1.2, 0), P(0.05, -0.3, 0), P(0, 0.6, 0), P(0, 1.42, 0)], 0.13, amber));
        anchor("main vent", -0.55, -0.45, 0.5);
        root.Add(Tube([P(0.04, 0.1, 0), P(0.6, 0.35, 0.1), P(1.12, 0.55, 0.15)], 0.07, amber));
        anchor("side vent", 1.75, 0.72, 0.3);
        root.Add(Tube([P(-0.22, 1.4, 0.15), P(-0.75, 0.8, 0.55), P(-1.2, 0.2, 0.8), P(-1.65, -0.35, 1.05)], 0.1, red));
        anchor("lava flow", -2.1, -0.4, 1.2);
        root.Add(Solid(Mesh.Cylinder(2.7, 0.06, 64), green, P(0, -0.63, 0), opacity: 0.35));
        // The cloud: grey puffs above the crater, rising and sinking when the picture may move.
        var cloud = root.Add(new SceneNode());
        foreach (var (x, y, z, size) in new[] { (0.0, 1.75, 0.0, 0.26), (-0.28, 2.05, 0.1, 0.34), (0.3, 2.15, -0.1, 0.38), (0.0, 2.45, 0.1, 0.46), (-0.4, 2.6, -0.1, 0.34), (0.42, 2.65, 0.1, 0.36) })
            cloud.Add(Ball(P(x, y, z), size, grey));
        cloud.Animate = (n, t) => n.Position = P(0, 0.09 * (1 - Math.Cos(t * Math.PI / 2)), 0);
        anchor("ash cloud", 1.1, 2.5, 0.1);
        return built;
    }

    /// <summary>Sunlight from one side, the Earth turning on its tilted axis, the Moon going round it. The half of the Moon facing the Sun is lit, which is what makes its phases.</summary>
    private static Built EarthAndMoon()
    {
        var built = new Built { SideLight = P(-1, 0, 0) };
        var (root, anchor) = (built.Root, Anchor(built));
        root.Add(Ball(P(-3.2, 0, 0), 0.5, amber, flat: true));
        anchor("sun", -3.2, 0.68, 0);
        foreach (var y in new[] { 0.42, 0, -0.42 })
        {
            root.Add(Stick(P(-2.55, y, 0), P(-1.95, y, 0), 0.015, amber));
            root.Add(Cone(P(-1.95, y, 0), P(-1.81, y, 0), 0.05, amber));
        }
        anchor("sunlight", -2.25, 0.62, 0);

        // The Earth leans 23.4° and turns about that lean.
        var tilt = root.Add(new SceneNode { Angles = P(0, 0, -23.4 * Math.PI / 180) });
        var earth = tilt.Add(new SceneNode());
        Turning(earth, 4);
        earth.Add(Ball(P(0, 0, 0), 0.45, blue));
        earth.Add(Ellipsoid(P(0.22, 0.18, 0.3), P(0.2, 0.16, 0.13), green));
        tilt.Add(Stick(P(0, -0.68, 0), P(0, 0.68, 0), 0.015, white));
        anchor("earth", 0.0, -0.66, 0.3);
        built.Anchors["earth's axis"] = new PartAnchor(tilt, P(0, 0.86, 0));

        root.Add(Ring(1.55, 0.006, line));
        anchor("moon's orbit", 0.2, 0.12, -1.75);
        var orbit = root.Add(new SceneNode { Angles = P(0, 0.9, 0) });
        Turning(orbit, 20, 0.9);
        var moon = orbit.Add(new SceneNode { Position = P(1.55, 0, 0) });
        moon.Add(Ball(P(0, 0, 0), 0.13, white));
        built.Anchors["moon"] = new PartAnchor(moon, P(0, 0.25, 0));
        return built;
    }
}
