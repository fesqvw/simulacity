using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>A place along a road that needn't be a node, such as the one outside a building (decision 0045).</summary>
/// <param name="Segment">The segment.</param>
/// <param name="Offset">How far along the segment's polyline from its start node, in metres.</param>
/// <param name="OnLeft">
/// Which side of the road the place is on, looking from the start node: a vehicle leaving it the way that has it on
/// the left crosses the road (decision 0046). <see langword="null"/> if neither matters.
/// </param>
public readonly record struct RoadPoint(SegmentId Segment, double Offset, bool? OnLeft = null)
{
    /// <summary>Where the point is.</summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public Point3 PositionIn(RoadNetwork roads)
    {
        ArgumentNullException.ThrowIfNull(roads);
        return Polyline.SampleAt(roads.PolylineOf(Segment), Offset).Position;
    }

    /// <summary>
    /// The same place in the roads as they now are: unchanged if the segment exists, else on the piece of it that
    /// it was split into. <see langword="null"/> if that has gone.
    /// </summary>
    internal RoadPoint? FollowedIn(RoadNetwork roads)
    {
        if (roads.ContainsSegment(Segment))
        {
            return this;
        }

        double along = Offset;
        IReadOnlyList<SplitPiece>? pieces = roads.PiecesOf(Segment);
        for (int i = 0; i < pieces?.Count; i++)
        {
            if (along <= pieces[i].Length || i == pieces.Count - 1)
            {
                return roads.ContainsSegment(pieces[i].Id)
                    ? new RoadPoint(pieces[i].Id, Math.Min(along, roads.LengthOf(pieces[i].Id)), OnLeft)
                    : null;
            }

            along -= pieces[i].Length;
        }

        return null;
    }
}
