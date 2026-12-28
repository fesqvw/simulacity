using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Walking;

/// <summary>What a stretch of the walk graph is (decision 0049).</summary>
public enum WalkEdgeKind
{
    /// <summary>The pavement along one side of a road.</summary>
    Pavement,

    /// <summary>The way round the end of a road, from one side to the other.</summary>
    Corner,

    /// <summary>Across a road.</summary>
    Crossing,

    /// <summary>A footpath.</summary>
    Footpath,
}

/// <summary>Which side of a segment a walk edge is on, seen from the segment's start node.</summary>
public enum WalkSide
{
    /// <summary>The left side.</summary>
    Left,

    /// <summary>The right side.</summary>
    Right,

    /// <summary>The middle: a footpath, a crossing or a way round.</summary>
    Centre,
}

/// <summary>A place where walk edges join.</summary>
/// <param name="Id">Its number in this walk graph.</param>
/// <param name="Position">Where it is.</param>
/// <param name="Road">The road node it is at.</param>
public sealed record WalkNode(int Id, Point3 Position, NodeId Road);

/// <summary>A way that people walk, either way along it.</summary>
/// <param name="Id">Its number in this walk graph.</param>
/// <param name="From">The walk node at the start of <paramref name="Path"/>.</param>
/// <param name="To">The walk node at its end.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Path">Its line.</param>
/// <param name="Length">The length of the line, in metres.</param>
/// <param name="Segment">The road segment it belongs to; for a crossing, the one it crosses.</param>
/// <param name="Side">Which side of that segment a pavement is on.</param>
/// <param name="Crossing">The road node a crossing is at, else null.</param>
public sealed record WalkEdge(
    int Id, int From, int To, WalkEdgeKind Kind, IReadOnlyList<Point3> Path, double Length, SegmentId Segment, WalkSide Side,
    NodeId? Crossing = null);

/// <summary>A place on a walk edge, as a distance along its line.</summary>
public readonly record struct WalkPosition(WalkEdge Edge, double Distance)
{
    /// <summary>Where it is.</summary>
    public Point3 Position => Polyline.SampleAt(Edge.Path, Distance).Position;
}

/// <summary>Part of a route on foot: along one edge from one distance on its line to another, which may be less.</summary>
public readonly record struct WalkStep(WalkEdge Edge, double From, double To)
{
    /// <summary>How far it is, in metres.</summary>
    public double Length => Math.Abs(To - From);

    /// <summary>Where the walker is and faces a distance into the step.</summary>
    public PolylineSample SampleAt(double distance) => To >= From
        ? Polyline.SampleAt(Edge.Path, From + distance)
        : Polyline.SampleAt(Edge.Path, Edge.Length - From + distance, reverse: true);
}

/// <summary>A way on foot. It keeps the lines it was found with, so it stays as it was if the roads change.</summary>
public sealed class WalkRoute
{
    internal WalkRoute(IReadOnlyList<WalkStep> steps, NodeId? destination)
    {
        Steps = steps;
        Destination = destination;
        TotalLength = steps.Sum(step => step.Length);
    }

    /// <summary>The steps, in order. Empty if there is nowhere to go.</summary>
    public IReadOnlyList<WalkStep> Steps { get; }

    /// <summary>The road node it leads to, or null if it ends beside a road part way along.</summary>
    public NodeId? Destination { get; }

    /// <summary>How long it is, in metres.</summary>
    public double TotalLength { get; }
}
