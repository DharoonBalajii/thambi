namespace Thambi.Core.Drawing;

// What a drawing is (ThambiDrawing.swift). The AI writes a few lines; these are what they become.

public sealed record DrawingDescription(string Title, DrawingContent Content, int StepCount = 1)
{
    /// <summary>The text it was read from, so it can be shared with a friend and drawn again there.</summary>
    public string? Source { get; init; }
}

public abstract record DrawingContent;

public sealed record FlowContent(IReadOnlyList<FlowNode> Nodes, IReadOnlyList<FlowEdge> Edges, bool IsHorizontal) : DrawingContent;

public sealed record SequenceContent(IReadOnlyList<SequenceActor> Actors, IReadOnlyList<SequenceEvent> Events) : DrawingContent;

public sealed record PlotContent(IReadOnlyList<PlotCurve> Curves, IReadOnlyList<PlotPoint> Points, IReadOnlyList<PlotMark> Marks) : DrawingContent;

public sealed record SceneContent(IReadOnlyList<SceneItem> Items, bool ShowsAxes, SceneSurface? Surface, IReadOnlyList<SceneMotion> Motions) : DrawingContent;

public sealed record ModelContent(string Id, IReadOnlyList<ShownPart> ShownParts) : DrawingContent;

public sealed record ShownPart(string Name, int Step);

public enum NodeShape { Box, Round, Diamond }

public sealed record FlowNode(string Id, string Label, NodeShape Shape, bool IsHighlighted, int Step = 0);

public sealed record FlowEdge(string From, string To, string Label, bool HasArrow, int Step = 0);

public sealed record SequenceActor(string Id, string Label);

/// <summary>A message between two actors, or (From is null) a note.</summary>
public sealed record SequenceEvent(string? From, string? To, string Label, int Step = 0)
{
    public bool IsNote => From is null;
}

public sealed record PlotCurve(Formula Formula, string Label, double MinX, double MaxX, int Step = 0);

public sealed record PlotPoint(double X, double Y, string Label, int Step = 0);

/// <summary>Things the app works out and marks itself: the model is not trusted to do the arithmetic.</summary>
public enum PlotMark { Roots, Crossings, Peaks }

public readonly record struct Vector3D(double X, double Y, double Z)
{
    public static readonly Vector3D Zero = new(0, 0, 0);
    public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3D operator *(Vector3D a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public double Dot(Vector3D b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vector3D Cross(Vector3D b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(Dot(this));
    public Vector3D Normalized() => Length < 1e-12 ? new(0, 1, 0) : this * (1 / Length);
}

public enum SceneColor { Blue, Amber, Red, Green, Grey, White, Teal }

public abstract record SceneItem(string Label, int Step);

public sealed record SphereItem(Vector3D Center, double Radius, SceneColor Color, string Label, int Step = 0) : SceneItem(Label, Step);

public sealed record BoxItem(Vector3D Center, Vector3D Size, SceneColor Color, string Label, int Step = 0) : SceneItem(Label, Step);

public sealed record StickItem(Vector3D From, Vector3D To, double Radius, SceneColor Color, string Label, int Step = 0) : SceneItem(Label, Step);

public sealed record ArrowItem(Vector3D From, Vector3D To, SceneColor Color, string Label, int Step = 0) : SceneItem(Label, Step);

public sealed record TextItem(Vector3D At, string Label, int Step = 0) : SceneItem(Label, Step);

/// <summary>A cone standing on <paramref name="From"/> (its base) with its tip at <paramref name="To"/>.</summary>
public sealed record ConeItem(Vector3D From, Vector3D To, double Radius, SceneColor Color, string Label, int Step = 0) : SceneItem(Label, Step);

/// <summary>A thin flat ring, like an orbit.</summary>
public sealed record RingItem(Vector3D Center, double Radius, SceneColor Color, string Label, int Step = 0) : SceneItem(Label, Step);

public enum MotionKind { Spin, Orbit, Pulse, Move }

public enum MotionAxis { X, Y, Z }

/// <summary>Something that moves by itself, as plain numbers. Not played at all when Windows animations are off.</summary>
public sealed record SceneMotion(int ItemIndex, MotionKind Kind, Vector3D Center, Vector3D Point, MotionAxis Axis, double Seconds);

public sealed record SceneSurface(Formula Formula, double Minimum, double Maximum);
