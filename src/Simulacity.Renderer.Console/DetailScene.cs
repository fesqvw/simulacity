using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.Console;

/// <summary>
/// What a close-up view works out from the parts of a snapshot that rarely change: where junctions and stop lines lie. It is kept from one snapshot to the next while their revisions say nothing changed (decision 0033).
/// </summary>
public sealed class DetailScene
{
    private readonly SimulationSnapshot _from;
    private LaneNetwork? _lanes;

    private DetailScene(SimulationSnapshot snapshot)
    {
        _from = snapshot;
        Layout = new RoadLayout(snapshot.Roads);
        Segments = snapshot.Roads.Segments.ToDictionary(segment => segment.Id);
        foreach (RoadSegmentSnapshot segment in snapshot.Roads.Segments)
        {
            if (Layout.Paths.TryGetValue(segment.Id, out PolylinePath? path))
            {
                Bounds[segment.Id] = BoundsOf(path.Points);
            }
        }

        JunctionBounds = [.. Layout.Junctions.Select(junction => BoundsOf(junction.Boundary.Count > 0 ? junction.Boundary : [junction.Position]))];
    }

    internal RoadLayout Layout { get; }

    // For the way vehicles lie round turns (decision 0070). The close-up is seen from above, so heights don't matter.
    internal LaneNetwork Lanes => _lanes ??= new LaneNetwork(_from.Roads, new TerrainSurface(_from.Land));

    internal Dictionary<int, RoadSegmentSnapshot> Segments { get; }

    internal Dictionary<int, PlanRect> Bounds { get; } = [];

    internal PlanRect[] JunctionBounds { get; }

    /// <summary>The scene of a snapshot: the one before, if nothing it was made from has changed.</summary>
    public static DetailScene For(SimulationSnapshot snapshot, DetailScene? previous)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return previous is not null && previous.Fits(snapshot) ? previous : new DetailScene(snapshot);
    }

    internal static PlanRect BoundsOf(IReadOnlyList<Position> points)
    {
        double west = double.MaxValue, south = double.MaxValue, east = double.MinValue, north = double.MinValue;
        foreach (Position point in points)
        {
            (west, east) = (Math.Min(west, point.X), Math.Max(east, point.X));
            (south, north) = (Math.Min(south, point.Y), Math.Max(north, point.Y));
        }

        return new PlanRect(west, south, east, north);
    }

    private bool Fits(SimulationSnapshot snapshot) =>
        ReferenceEquals(snapshot, _from)
        || (snapshot.Revisions is { } now && _from.Revisions is { } then
            && now.World == then.World && now.Land == then.Land && now.Roads == then.Roads);
}
