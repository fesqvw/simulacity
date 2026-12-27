using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>An intersection or a dead end in the road graph (decision 0009).</summary>
/// <param name="Id">The node's stable ID.</param>
/// <param name="Position">Where the node is, in world coordinates.</param>
public sealed record RoadNode(NodeId Id, Point3 Position);

/// <summary>A road between two nodes of the road graph (decision 0009).</summary>
/// <param name="Id">The segment's stable ID.</param>
/// <param name="Start">The node the segment starts at.</param>
/// <param name="End">The node the segment ends at.</param>
/// <param name="Shape">The segment's shape between its two nodes.</param>
/// <param name="SpeedLimit">
/// The speed limit for vehicles in metres per second, or <see langword="null"/> if none is set, in which
/// case a vehicle goes at its own speed (decision 0022). It is set with <see cref="RoadNetwork.SetSpeedLimit"/>
/// and passed on to the pieces when the segment is split.
/// </param>
/// <param name="LanesForward">
/// The number of lanes from <paramref name="Start"/> to <paramref name="End"/>, 1 or more (decision 0037). The
/// segment's polyline is the divider between the two directions, and traffic keeps to the right of it. Lane 0 is
/// the leftmost of a direction, next to the divider. Set with <see cref="World.SetLanes"/> and passed on to the
/// pieces when the segment is split.
/// </param>
/// <param name="LanesBackward">The number of lanes from <paramref name="End"/> to <paramref name="Start"/>, 1 or more.</param>
public sealed record RoadSegment(
    SegmentId Id, NodeId Start, NodeId End, SegmentShape Shape, double? SpeedLimit = null, int LanesForward = 1, int LanesBackward = 1)
{
    /// <summary>The width of a lane, in metres.</summary>
    public const double LaneWidth = 3.25;

    /// <summary>The strip of asphalt outside the outermost lane of a direction, in metres (decision 0040).</summary>
    public const double ShoulderWidth = 0.5;
}

/// <summary>A piece that a split segment was replaced with, as it was when it was made (decision 0028).</summary>
internal readonly record struct SplitPiece(SegmentId Id, NodeId Start, NodeId End, double Length);
