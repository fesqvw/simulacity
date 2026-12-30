using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>An intersection or a dead end in the road graph (decision 0009).</summary>
/// <param name="Id">The node's stable ID.</param>
/// <param name="Position">Where the node is, in world coordinates.</param>
public sealed record RoadNode(NodeId Id, Point3 Position);

/// <summary>What a segment is for (decision 0049).</summary>
public enum RoadKind
{
    /// <summary>A road for vehicles, with pavements for people.</summary>
    Road,

    /// <summary>A path for people only.</summary>
    Footpath,

    /// <summary>Track of its own for trams, one track each way, with no other vehicles.</summary>
    Tramway,

    /// <summary>Railway for trains, one track each way (decision 0051). A road it meets crosses it on the level (decision 0065).</summary>
    Rail,
}

/// <summary>Which sides of a road have a pavement, seen from its start node (decision 0049).</summary>
[Flags]
public enum Pavements
{
    /// <summary>Neither side.</summary>
    None = 0,

    /// <summary>The left side.</summary>
    Left = 1,

    /// <summary>The right side.</summary>
    Right = 2,

    /// <summary>Both sides.</summary>
    Both = Left | Right,
}

/// <summary>Who may use a segment.</summary>
[Flags]
public enum TravelModes
{
    /// <summary>Nobody.</summary>
    None = 0,

    /// <summary>People on foot.</summary>
    Foot = 1,

    /// <summary>Cars.</summary>
    Car = 2,

    /// <summary>Buses.</summary>
    Bus = 4,

    /// <summary>A tram, which goes only where there is track.</summary>
    Tram = 8,

    /// <summary>A train, which goes only on railway.</summary>
    Train = 16,
}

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
/// The number of lanes from <paramref name="Start"/> to <paramref name="End"/>, 0 or more (decision 0037). The
/// segment's polyline is the divider between the two directions, and traffic keeps to the right of it. Lane 0 is
/// the leftmost of a direction, next to the divider. Set with <see cref="World.SetLanes"/> and passed on to the
/// pieces when the segment is split. A road with no lanes one way is one-way (decision 0067).
/// </param>
/// <param name="LanesBackward">The number of lanes from <paramref name="End"/> to <paramref name="Start"/>. Both are
/// 0 or more, and not both 0.</param>
/// <param name="Kind">
/// A road or a footpath (decision 0049). Vehicles never use a footpath. Its lanes are 1 and mean nothing, and it
/// has no speed limit and no pavements. Splitting keeps the kind.
/// </param>
/// <param name="Pavements">Which sides of a road have a pavement. Splitting keeps them.</param>
public sealed record RoadSegment(
    SegmentId Id, NodeId Start, NodeId End, SegmentShape Shape, double? SpeedLimit = null, int LanesForward = 1, int LanesBackward = 1,
    RoadKind Kind = RoadKind.Road, Pavements Pavements = Pavements.Both)
{
    /// <summary>The width of a pavement or a footpath, in metres.</summary>
    public const double PavementWidth = 2;

    /// <summary>Who may use the segment, which its <see cref="Kind"/> decides.</summary>
    public TravelModes Access => Kind switch
    {
        RoadKind.Footpath => TravelModes.Foot,
        RoadKind.Tramway => TravelModes.Foot | TravelModes.Tram,
        RoadKind.Rail => TravelModes.Train,
        _ => TravelModes.Foot | TravelModes.Car | TravelModes.Bus | (HasTram ? TravelModes.Tram : TravelModes.None),
    };

    /// <summary>Whether vehicles may go along it one way only (decision 0067).</summary>
    public bool IsOneWay => LanesForward == 0 || LanesBackward == 0;

    /// <summary>The lanes going from the start node to the end node, or the other way.</summary>
    public int LanesToward(bool forward) => forward ? LanesForward : LanesBackward;

    /// <summary>Whether vehicles may go from the start node to the end node, or the other way.</summary>
    public bool CanDrive(bool forward) => LanesToward(forward) > 0;

    /// <summary>Whether there is tram track in a road. Never set on a tramway, which is all track.</summary>
    public bool HasTram { get; init; }

    /// <summary>Whether trams can go along it: it is a tramway, or a road with track in it.</summary>
    public bool CarriesTrams => Kind == RoadKind.Tramway || HasTram;

    /// <summary>The most lanes one way, which is what a saved map can hold.</summary>
    public const int MaxLanes = 100;

    /// <summary>The width of a lane, in metres.</summary>
    public const double LaneWidth = 3.25;

    /// <summary>The strip of asphalt outside the outermost lane of a direction, in metres (decision 0040).</summary>
    public const double ShoulderWidth = 0.5;
}

/// <summary>A piece that a split segment was replaced with, as it was when it was made (decision 0028).</summary>
internal readonly record struct SplitPiece(SegmentId Id, NodeId Start, NodeId End, double Length);
