using Thambi.Core.Drawing;

namespace Thambi.Core.Tests;

/// <summary>Mirrors Tests/drawing/main.swift, so the two apps read the same drawing language.</summary>
public class DrawingTests
{
    private static T Content<T>(string source) where T : DrawingContent => Assert.IsType<T>(DrawingParser.Parse(source)?.Content);

    [Theory]
    [InlineData("draw the TCP handshake", true)]
    [InlineData("show me the heart", true)]
    [InlineData("show me a 3D model of an engine", true)]
    [InlineData("show me a neuron", true)]
    [InlineData("show me the layers of the earth", true)]
    [InlineData("show me the phases of the moon", true)]
    [InlineData("show me an electric motor", true)]
    [InlineData("explain this diagram", false)]
    [InlineData("open calculator", false)]
    [InlineData("show me the cell A1", false)]
    public void OnlyTheUsersWordsOpenADrawing(string words, bool opens) => Assert.Equal(opens, DrawingRules.UserAskedToDraw(words));

    [Theory]
    [InlineData("show me the human heart", "heart")]
    [InlineData("how does a piston move", "engine")]
    [InlineData("draw the double helix", "dna")]
    [InlineData("draw a nerve cell", "neuron")]
    [InlineData("draw a plant cell", "plant-cell")]
    [InlineData("draw the motor neuron", "neuron")]
    [InlineData("draw the phases of the moon", "earth-moon")]
    [InlineData("draw a step-down transformer", "transformer")]
    [InlineData("draw the transformer model in ai", null)]
    [InlineData("draw a flowchart", null)]
    [InlineData("explain a simple pendulum", "pendulum")]
    [InlineData("label the crest and trough", "transverse-wave")]
    [InlineData("how do gear ratios work", "gears")]
    [InlineData("draw the field lines of a bar magnet", "bar-magnet")]
    [InlineData("show me the electric motor and its magnets", "dc-motor")]
    [InlineData("parts of a flower", "flower")]
    [InlineData("how do the alveoli work", "lungs")]
    public void ModelsAreNamed(string words, string? id) => Assert.Equal(id, DrawingRules.ModelNamed(words));

    [Fact]
    public void ThePromptListsEveryModelMoleculeAndLattice()
    {
        Assert.StartsWith("drawing:", DrawingRules.PromptSection);
        foreach (var entry in DrawingRules.ModelCatalogue) Assert.Contains($"{entry.Id}: {string.Join(", ", entry.Parts)}", DrawingRules.PromptSection);
        foreach (var molecule in Molecules.All) Assert.Contains(" " + molecule.Id, DrawingRules.PromptSection.ToLowerInvariant());
        foreach (var lattice in Molecules.Lattices) Assert.Contains(lattice.Id, DrawingRules.PromptSection);
    }

    [Fact]
    public void EveryPromisedPartHasAPlaceOnItsModel()
    {
        Assert.Equal(20, DrawingRules.ModelCatalogue.Count);
        foreach (var entry in DrawingRules.ModelCatalogue)
        {
            var model = ReadyMadeModels.Build(entry.Id);
            Assert.NotNull(model);
            Assert.All(entry.Parts, part => Assert.True(model.Anchors.ContainsKey(part), $"{entry.Id}: {part}"));
        }
    }

    [Fact]
    public void ModelsAndTheirParts()
    {
        Assert.Equal(2, Content<ModelContent>("type: model\nmodel: heart\nshow: left ventricle, aorta").ShownParts.Count);
        Assert.Null(DrawingParser.Parse("type: model\nmodel: banana"));
        var neuron = Content<ModelContent>("type: model\nmodel: neuron\nshow: the axon, myelin, Node of Ranvier\nstep\nshow: nerve impulse");
        Assert.Equal(["axon", "myelin sheath", "nodes of ranvier", "nerve impulse"], neuron.ShownParts.Select(p => p.Name));
        Assert.Equal(1, neuron.ShownParts[^1].Step);
        Assert.Equal(["earth's axis", "moon's orbit"], Content<ModelContent>("type: model\nmodel: earth-moon\nshow: earth's axis, moon's orbit").ShownParts.Select(p => p.Name));
        Assert.Equal("earth-layers", DrawingRules.ModelEntryFor("layers of the earth")?.Id);
        Assert.Equal("dc-motor", DrawingRules.ModelEntryFor("electric_motor")?.Id);
    }

    [Fact]
    public void FormulasAreNumbersOnly()
    {
        Assert.Equal(7, Formula.Parse("2x + 3")!.Value(2));
        Assert.Equal(8, Formula.Parse("2^3")!.Value(0));
        Assert.Equal(-4, Formula.Parse("-2^2")!.Value(0));
        Assert.Equal(Math.PI, Formula.Parse("pi")!.Value(0));
        Assert.Null(Formula.Parse("1/x")!.Value(0));
        Assert.Null(Formula.Parse("sqrt(x)")!.Value(-1));
        Assert.Null(Formula.Parse("system(1)"));
        Assert.Null(Formula.Parse("x +"));
        Assert.Null(Formula.Parse(new string('(', 5000)));
    }

    [Fact]
    public void FlowChartsDropArrowsToNowhereAndKeepBackLoops()
    {
        var flow = Content<FlowContent>("type: flow\nround a \"Start\"\ndiamond b \"Is it, or not\"\nbox c \"Work\" amber\narrow a -> b\narrow b -> c \"yes\"\narrow c -> b\narrow c -> nowhere");
        Assert.Equal(3, flow.Nodes.Count);
        Assert.Equal("Is it, or not", flow.Nodes[1].Label);
        Assert.True(flow.Nodes[2].IsHighlighted);
        Assert.Equal(3, flow.Edges.Count);
        var layout = FlowLayout.Of(flow);
        Assert.Contains(("c", "b"), layout.BackwardEdges);
        Assert.True(layout.Frames["a"].Y < layout.Frames["b"].Y && layout.Frames["b"].Y < layout.Frames["c"].Y);
    }

    [Fact]
    public void TreesCentreParentsAndNeverOverlap()
    {
        var source = "type: flow\nbox r \"Root\"\n" + string.Join('\n', Enumerable.Range(0, 5).Select(i => $"box n{i} \"Child {i} with a long name\"\narrow r -> n{i}")) + "\nbox x \"X\"\narrow n4 -> x";
        var layout = FlowLayout.Of(Content<FlowContent>(source));
        var frames = layout.Frames.Values.ToArray();
        for (var i = 0; i < frames.Length; i++)
            for (var j = i + 1; j < frames.Length; j++)
                Assert.False(frames[i].X < frames[j].X + frames[j].Width && frames[j].X < frames[i].X + frames[i].Width && frames[i].Y < frames[j].Y + frames[j].Height && frames[j].Y < frames[i].Y + frames[i].Height);
        Assert.All(frames, f => Assert.True(f.X >= 0 && f.X + f.Width <= layout.Width && f.Y + f.Height <= layout.Height));
    }

    [Fact]
    public void SequencesBuildUpInParts() =>
        Assert.Equal(3, DrawingParser.Parse("type: sequence\nactor c \"C\"\nactor s \"S\"\nstep\nmsg c -> s \"a\"\nstep\nmsg s -> c \"b\"")?.StepCount);

    [Fact]
    public void PlotsWorkOutTheirOwnPoints()
    {
        var plot = Content<PlotContent>("type: plot\nplot y = x^2 - 4 from -5 to 5 \"parabola\"\nmark roots peaks");
        var marked = PlotMath.MarkedPoints(plot);
        Assert.Equal(3, marked.Count);
        Assert.Contains(marked, p => Math.Abs(p.X + 2) < 1e-6 && p.Y == 0);
        Assert.Contains(marked, p => Math.Abs(p.X) < 1e-3 && Math.Abs(p.Y + 4) < 1e-6);
        Assert.Equal("(2, 0)", marked.Single(p => p.X > 1).Label);
        // An asymptote is neither a root nor a line joining the two sides.
        var tangent = Content<PlotContent>("type: plot\nplot 1/x from -2 to 2\nmark roots");
        Assert.Empty(PlotMath.MarkedPoints(tangent));
        Assert.Equal(2, PlotMath.Samples(tangent.Curves[0]).Count);
        Assert.Equal(2 * Math.PI, Content<PlotContent>("type: plot\nplot sin(x) from 0 to 2pi").Curves[0].MaxX, 9);
        Assert.Equal([-4, -2, 0, 2, 4], PlotMath.Ticks(-5, 5, 5));
        Assert.Equal("0.5", PlotMath.TickLabel(0.5));
        Assert.Equal("1.5e+03", PlotMath.TickLabel(1500));
    }

    private const string Moving = """
        type: scene3d
        spin top x seconds 4
        sphere top at 1, 0, 0 r 0.5 amber
        sphere sun at 0,0,0 r 0.6
        sphere p at 2,0,0 r 0.2
        orbit p around sun seconds 500
        pulse sun
        move nobody to 1,1,1
        cone k from 0,0,0 to 0,1,0 r 0.4
        ring o at 0,0,0 r 2
        move k to 0,2,0
        spin top
        """;

    [Fact]
    public void MotionsAreWorkedOutIntoNumbers()
    {
        var scene = Content<SceneContent>(Moving);
        Assert.Contains(new ConeItem(Vector3D.Zero, new(0, 1, 0), 0.4, SceneColor.Red, ""), scene.Items);
        Assert.Contains(new RingItem(Vector3D.Zero, 2, SceneColor.Grey, ""), scene.Items);
        Assert.Equal([MotionKind.Spin, MotionKind.Orbit, MotionKind.Pulse, MotionKind.Move], scene.Motions.Select(m => m.Kind));
        Assert.Equal((0, MotionAxis.X, 4.0), (scene.Motions[0].ItemIndex, scene.Motions[0].Axis, scene.Motions[0].Seconds));
        Assert.Equal((Vector3D.Zero, new Vector3D(2, 0, 0), 60.0), (scene.Motions[1].Point, scene.Motions[1].Center, scene.Motions[1].Seconds));
        Assert.Equal(new Vector3D(0, 2, 0), scene.Motions[3].Point);
        var many = "type: scene3d\n" + string.Join('\n', Enumerable.Range(0, 20).Select(i => $"sphere s{i} at {i % 5},0,0 r 0.1\nspin s{i}"));
        Assert.Equal(DrawingParser.MaximumSceneMotions, Content<SceneContent>(many).Motions.Count);
        Assert.Equal(2, DrawingParser.Parse("type: scene3d\nsphere a at 0,0,0\nstep\nspin a\nstep\nsphere b at 1,0,0")?.StepCount);
        Assert.Empty(Content<SceneContent>("type: scene3d\nsphere a at 0,0,0\norbit a around a").Motions);
        Assert.Equal(6, Content<SceneContent>("type: scene3d\nsphere a at 0,0,0\nspin a seconds nan").Motions[0].Seconds);
    }

    [Fact]
    public void AnOrbitGoesRoundAndComesBack()
    {
        var graph = SceneBuilder.Build(Content<SceneContent>("type: scene3d\nsphere sun at 0,0,0\nsphere p at 2,0,0 r 0.2\norbit p around sun seconds 8"))!;
        var planet = graph.Root.Children[1];
        Vector3D At(double t)
        {
            graph.SetTime(t);
            return planet.Local.Apply(new Vector3D(2, 0, 0));
        }
        Assert.True((At(0) - new Vector3D(2, 0, 0)).Length < 1e-9);
        Assert.True((At(4) - new Vector3D(-2, 0, 0)).Length < 1e-9);
        Assert.True((At(8) - new Vector3D(2, 0, 0)).Length < 1e-9);
        Assert.False(graph.TurnsSlowly);
        Assert.True(graph.Radius > 2);
    }

    private static double Angle(Atom a, Atom center, Atom b)
    {
        Vector3D u = a.Place - center.Place, v = b.Place - center.Place;
        return Math.Acos(u.Dot(v) / (u.Length * v.Length)) * 180 / Math.PI;
    }

    [Theory]
    [InlineData("H2O", 104.5)]
    [InlineData("NH3", 106.7)]
    [InlineData("CH4", 109.47)]
    [InlineData("CO2", 180.0)]
    [InlineData("BF3", 120.0)]
    [InlineData("SO2", 119.0)]
    public void MoleculesHaveTheRightAngles(string name, double angle)
    {
        var molecule = Molecules.MoleculeNamed(name)!;
        var center = name == "CO2" ? 1 : 0;
        var outer = molecule.Atoms.Where((_, i) => i != center).ToArray();
        Assert.Equal(angle, Angle(outer[0], molecule.Atoms[center], outer[1]), 0.1);
    }

    [Theory]
    [InlineData("sc", 8, 0)]
    [InlineData("bcc", 9, 8)]
    [InlineData("fcc", 14, 0)]
    [InlineData("diamond", 18, 16)]
    [InlineData("nacl", 27, 54)]
    [InlineData("cscl", 9, 8)]
    [InlineData("hcp", 17, -1)]
    public void LatticesHaveTheRightAtoms(string id, int atoms, int bonds)
    {
        var lattice = Molecules.LatticeNamed(id)!;
        Assert.Equal(atoms, lattice.Atoms.Count);
        if (bonds >= 0) Assert.Equal(bonds, lattice.Bonds.Count);
        Assert.True(Molecules.Items(lattice).Count <= DrawingParser.MaximumSceneItems);
    }

    [Fact]
    public void MoleculeLines()
    {
        Assert.Equal("h2o", Molecules.MoleculeNamed("H₂O")?.Id);
        Assert.Equal("h2o", Molecules.MoleculeNamed("water molecule")?.Id);
        Assert.Null(Molecules.MoleculeNamed("unobtainium"));
        Assert.Equal("fcc", Molecules.LatticeNamed("face-centred cubic")?.Id);
        Assert.Equal(9, Content<SceneContent>("type: scene3d\nmolecule: CH4").Items.Count);
        Assert.Equal(12 + 8 + 9, Content<SceneContent>("lattice: bcc").Items.Count);
        Assert.Null(DrawingParser.Parse("type: scene3d\nmolecule: zzz"));
        var salt = Molecules.LatticeNamed("nacl")!;
        Assert.All(salt.Bonds, b => Assert.NotEqual(salt.Atoms[b.First].Symbol, salt.Atoms[b.Second].Symbol));
    }

    [Fact]
    public void OpenedFilesAreShapesOnly()
    {
        var cube = ModelFiles.Obj(["v 0 0 0", "v 1 0 0", "v 1 1 0", "v 0 1 0", "f 1/1 2/2 3/3 4/4", "f 1 2 99"]);
        Assert.Equal(2, cube!.Mesh.Triangles.Length / 3);
        Assert.Equal(1, cube.Mesh.Normals[0].Length, 9);
        Assert.Null(ModelFiles.Obj(["hello"]));
        var stl = new byte[84 + 50];
        stl[80] = 1;
        BitConverter.GetBytes(1f).CopyTo(stl, 84 + 24);
        BitConverter.GetBytes(1f).CopyTo(stl, 84 + 40);
        Assert.Equal(1, ModelFiles.Stl(stl)!.Mesh.Triangles.Length / 3);
        Assert.Null(ModelFiles.Load("/no/such/file.obj"));
        Assert.True(SceneBuilder.Build(cube)!.Radius is > 2.1 and < 2.3);
    }

    [Fact]
    public void WildTextNeverThrows()
    {
        var random = new Random(5);
        string[] words = ["type:", "scene3d", "flow", "box", "sphere", "at", "1,2,3", "nan,0,0", "from", "to", "\"", "->", "step", "model:", "heart", "plot", "x^", "((", "spin", "a", "r", "-1", "surface", "lattice:", "nacl", "\n", "\n", "\n"];
        for (var i = 0; i < 2000; i++)
        {
            var drawing = DrawingParser.Parse(string.Join(' ', Enumerable.Range(0, random.Next(1, 40)).Select(_ => words[random.Next(words.Length)])));
            if (drawing?.Content is FlowContent flow) FlowLayout.Of(flow);
        }
    }
}

public class MoreModelsTests
{
    [Theory]
    [InlineData("pendulum")]
    [InlineData("transverse-wave")]
    [InlineData("gears")]
    [InlineData("lungs")]
    public void MovingModelsMove(string id) => Assert.True(ReadyMadeModels.Build(id)!.Root.Moves);

    [Theory]
    [InlineData("bar-magnet")]
    [InlineData("flower")]
    public void StillModelsTurnSlowlyInstead(string id) => Assert.False(ReadyMadeModels.Build(id)!.Root.Moves);

    [Fact]
    public void TheWaveTravelsRight_AndBeadsOnlyGoUpAndDown()
    {
        // A quarter period later, the height at x is the height a quarter wavelength to the left before.
        Assert.Equal(ReadyMadeModels.WaveHeight(0.4 - 0.6, 0), ReadyMadeModels.WaveHeight(0.4, 0.6), 9);
        Assert.Equal(0.5, Enumerable.Range(0, 240).Max(i => ReadyMadeModels.WaveHeight(1.0, i * 0.01)), 3);
    }

    [Theory]
    [InlineData("magnet", "bar-magnet")]
    [InlineData("respiratory system", "lungs")]
    [InlineData("cogs", "gears")]
    public void AliasesFindTheModel(string id, string expected) => Assert.Equal(expected, DrawingRules.ModelEntryFor(id)?.Id);
}
