namespace Thambi.Core.Drawing;

/// <summary>Where every box of a flow chart goes (ThambiDrawing.layout).</summary>
public sealed record FlowLayout(
    IReadOnlyDictionary<string, RectD> Frames,
    IReadOnlyDictionary<string, IReadOnlyList<string>> LabelLines,
    IReadOnlySet<(string From, string To)> BackwardEdges,
    double Width,
    double Height)
{
    public const double CharacterWidth = 7.0;
    public const double LineHeight = 17.0;
    private const double BoxGap = 30.0;
    private const double LayerGap = 54.0;

    /// <summary>Breaks a label into at most three short lines.</summary>
    public static IReadOnlyList<string> Wrapped(string label, int lineLength = 24)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in label.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Length == 0) current = word;
            else if (current.Length + 1 + word.Length <= lineLength) current += " " + word;
            else { lines.Add(current); current = word; }
        }
        if (current.Length > 0) lines.Add(current);
        if (lines.Count > 3)
        {
            lines = lines.Take(3).ToList();
            lines[2] = (lines[2].Length > lineLength - 1 ? lines[2][..(lineLength - 1)] : lines[2]) + "…";
        }
        return lines.Count == 0 ? [""] : lines;
    }

    /// <summary>Every box sits one layer after the latest box that points to it. Arrows that close a loop are ignored for ranking, so cycles cannot hang it.</summary>
    public static FlowLayout Of(FlowContent flow)
    {
        var ids = flow.Nodes.Select(n => n.Id).ToArray();
        var outgoing = flow.Edges.ToLookup(e => e.From, e => e.To);
        var incoming = flow.Edges.ToLookup(e => e.To, e => e.From);

        // Depth-first search marks the arrows that point back up a path (loops). 1 = on the path, 2 = finished.
        var state = new Dictionary<string, int>();
        var loops = new HashSet<(string, string)>();
        void Visit(string id)
        {
            state[id] = 1;
            foreach (var next in outgoing[id])
            {
                if (!state.TryGetValue(next, out var known)) Visit(next);
                else if (known == 1) loops.Add((id, next));
            }
            state[id] = 2;
        }
        foreach (var id in ids) if (!state.ContainsKey(id)) Visit(id);

        var rank = ids.ToDictionary(id => id, _ => 0);
        for (var pass = 0; pass < ids.Length; pass++)
        {
            var changed = false;
            foreach (var edge in flow.Edges)
            {
                if (loops.Contains((edge.From, edge.To)) || !rank.TryGetValue(edge.From, out var fromRank) || !rank.TryGetValue(edge.To, out var toRank) || toRank >= fromRank + 1) continue;
                rank[edge.To] = fromRank + 1;
                changed = true;
            }
            if (!changed) break;
        }

        // One pass to reduce crossings: order each layer by the average position of its parents.
        var layers = Enumerable.Range(0, rank.Values.DefaultIfEmpty(0).Max() + 1).Select(r => ids.Where(id => rank[id] == r).ToList()).ToArray();
        for (var i = 1; i < layers.Length; i++)
        {
            var previous = layers[i - 1];
            var original = layers[i].ToArray();
            layers[i] = original.Select((id, position) =>
            {
                var parents = incoming[id].Select(p => previous.IndexOf(p)).Where(p => p >= 0).ToArray();
                return (id, score: parents.Length == 0 ? position : parents.Average(), position);
            }).OrderBy(x => x.score).ThenBy(x => x.position).Select(x => x.id).ToList();
        }

        var sizes = new Dictionary<string, SizeD>();
        var labelLines = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var node in flow.Nodes)
        {
            var lines = Wrapped(node.Label);
            labelLines[node.Id] = lines;
            var width = Math.Clamp(lines.Max(l => l.Length) * CharacterWidth + 30, 86, 190);
            var height = 22 + lines.Count * LineHeight;
            sizes[node.Id] = node.Shape == NodeShape.Diamond ? new SizeD(width + 36, height + 20) : new SizeD(width, height);
        }
        double Across(string id) => flow.IsHorizontal ? sizes[id].Height : sizes[id].Width;
        double Along(string id) => flow.IsHorizontal ? sizes[id].Width : sizes[id].Height;

        var backward = flow.Edges.Where(e => rank[e.To] <= rank[e.From]).Select(e => (e.From, e.To)).ToHashSet();
        // Room at the sides for arrows that loop back.
        var margin = backward.Count == 0 ? 18.0 : 64.0;
        var layerAcross = layers.Select(l => l.Sum(Across) + BoxGap * Math.Max(0, l.Count - 1)).ToArray();
        var layerAlong = layers.Select(l => l.Select(Along).DefaultIfEmpty(0).Max()).ToArray();
        var totalAcross = layerAcross.DefaultIfEmpty(0).Max();

        // A tree reads best with each parent centred over its children: place the leaves in order and work upward.
        var treeCenters = new Dictionary<string, double>();
        if (backward.Count == 0 && flow.Edges.Count > 0 && ids.All(id => incoming[id].Count() <= 1))
        {
            var cursor = 0.0;
            void Place(string id, int depth)
            {
                var children = depth < 40 ? outgoing[id].Where(c => !treeCenters.ContainsKey(c)).Distinct().ToArray() : [];
                if (children.Length == 0)
                {
                    treeCenters[id] = cursor + Across(id) / 2;
                    cursor += Across(id) + BoxGap;
                    return;
                }
                var start = cursor;
                foreach (var child in children) Place(child, depth + 1);
                var center = (treeCenters[children[0]] + treeCenters[children[^1]]) / 2;
                // A parent wider than its children must not overlap the subtree before it.
                if (center - Across(id) / 2 < start)
                {
                    var shift = start - (center - Across(id) / 2);
                    void Move(string node)
                    {
                        treeCenters[node] += shift;
                        foreach (var child in outgoing[node].Distinct()) if (child != node && treeCenters.ContainsKey(child)) Move(child);
                    }
                    foreach (var child in children) Move(child);
                    center += shift;
                    cursor += shift;
                }
                treeCenters[id] = center;
                cursor = Math.Max(cursor, center + Across(id) / 2 + BoxGap);
            }
            foreach (var id in ids) if (!incoming[id].Any()) Place(id, 0);
            totalAcross = Math.Max(0, cursor - BoxGap);
        }

        var frames = new Dictionary<string, RectD>();
        var along = margin;
        for (var i = 0; i < layers.Length; i++)
        {
            var across = margin + (totalAcross - layerAcross[i]) / 2;
            foreach (var id in layers[i])
            {
                var size = sizes[id];
                if (treeCenters.TryGetValue(id, out var center)) across = margin + center - Across(id) / 2;
                frames[id] = flow.IsHorizontal
                    ? new RectD(along + (layerAlong[i] - size.Width) / 2, across, size.Width, size.Height)
                    : new RectD(across, along + (layerAlong[i] - size.Height) / 2, size.Width, size.Height);
                across += Across(id) + BoxGap;
            }
            along += layerAlong[i] + LayerGap;
        }
        var totalAlong = along - LayerGap + margin;
        return new FlowLayout(frames, labelLines, backward,
            flow.IsHorizontal ? totalAlong : totalAcross + margin * 2,
            flow.IsHorizontal ? totalAcross + margin * 2 : totalAlong);
    }
}
