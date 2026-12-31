using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Core;

/// <summary>
/// The city being simulated: its land, roads and buildings. It doesn't know which simulation
/// technique is running (decision 0008).
/// </summary>
/// <remarks>
/// Change the world through its own methods, which keep the rules that involve land, roads and
/// buildings: water can only be crossed on a bridge or in a tunnel (decision 0012), and a building
/// stands on dry ground with no road running through it (decision 0018). <see cref="Land"/>,
/// <see cref="Roads"/> and <see cref="Buildings"/> can be changed directly, but then nothing checks those rules.
/// </remarks>
public sealed partial class World(LandGrid land)
{
    /// <summary>The land under the city.</summary>
    public LandGrid Land { get; } = land ?? throw new ArgumentNullException(nameof(land));

    /// <summary>The road graph.</summary>
    public RoadNetwork Roads { get; } = new();

    /// <summary>The buildings.</summary>
    public BuildingRegistry Buildings { get; } = new();

    /// <summary>
    /// Tells this world apart from every other, including one with the same content made by another run of
    /// the program. Together with the change counters below it names a state of the static world (decision 0033).
    /// </summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Goes up whenever a land cell or corner elevation changes.</summary>
    public long LandVersion => Land.Version;

    /// <summary>
    /// Goes up whenever a road node or segment is added, removed or changed, speed limits, lanes and turn arrows
    /// included. Not for signals.
    /// </summary>
    public long RoadsVersion => Roads.Version;

    /// <summary>Goes up whenever a building is added or removed.</summary>
    public long BuildingsVersion => Buildings.Version;

    /// <summary>
    /// A change counter (decision 0026): it goes up whenever the land, terrain, roads (speed limits
    /// included) or buildings change, whether through this class or directly. Compare it with an earlier
    /// value to tell whether anything worked out from the world is stale. A change that is refused and
    /// undone may raise it too.
    /// </summary>
    public long Version => Land.Version + Roads.Version + Buildings.Version;

    /// <summary>How far beyond the edges of the land a road can reach, in metres (decision 0075).</summary>
    public const double OffMapMargin = 1000;

    /// <summary>The highest and, below 0, the lowest a road can be, in metres (decision 0075).</summary>
    public const double MaxRoadHeight = 10_000;

    /// <summary>Adds a road node, on the map or within <see cref="OffMapMargin"/> of it.</summary>
    /// <exception cref="ArgumentException">The position is farther off, or isn't finite. Nothing is changed.</exception>
    public RoadNode AddNode(Point3 position)
    {
        CheckReach(position);
        return Roads.AddNode(position);
    }

    // Renderers build what they draw along the whole of a road, so one reaching far away would exhaust their memory.
    private void CheckReach(Point3 point)
    {
        double east = (Land.Width * Land.CellSize) + OffMapMargin, north = (Land.Height * Land.CellSize) + OffMapMargin;

        // Said this way round so that NaN is refused too.
        if (!(point.X >= -OffMapMargin && point.X <= east && point.Y >= -OffMapMargin && point.Y <= north
            && Math.Abs(point.Z) <= MaxRoadHeight))
        {
            throw new ArgumentException(FormattableString.Invariant(
                $"({point.X:0.##}, {point.Y:0.##}, {point.Z:0.##}) is too far off the map: roads can reach {OffMapMargin:0} m beyond its edges, x from {-OffMapMargin:0} to {east:0.##} and y from {-OffMapMargin:0} to {north:0.##}, at heights up to {MaxRoadHeight:0} m either way."));
        }
    }

    /// <summary>
    /// Adds a road and joins it to the roads it crosses at the same height (decision 0011). Where it
    /// runs above or below the terrain it's a bridge or a tunnel (decision 0012).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The road can't be added, for example because it would cross water at ground level. Nothing is changed.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of lanes is less than 0, or both are 0. Nothing is changed.</exception>
    public RoadAddition AddRoad(
        NodeId start, NodeId end, SegmentShape? shape = null, int lanesForward = 1, int lanesBackward = 1,
        RoadKind kind = RoadKind.Road, Pavements pavements = Pavements.Both, bool tram = false)
    {
        if (kind is RoadKind.Footpath or RoadKind.Tramway or RoadKind.Rail)
        {
            (lanesForward, lanesBackward) = (1, 1);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(lanesForward);
        ArgumentOutOfRangeException.ThrowIfNegative(lanesBackward);
        if (lanesForward == 0 && lanesBackward == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lanesBackward), "A road is open one way at least.");
        }
        if (Roads.ContainsNode(start) && Roads.ContainsNode(end) && start != end)
        {
            IReadOnlyList<Point3> polyline = (shape ?? PolylineShape.Straight)
                .ToPolyline(Roads.GetNode(start).Position, Roads.GetNode(end).Position);
            foreach (Point3 point in polyline)
            {
                CheckReach(point);
            }

            CheckRoad(polyline, "The road", lanesForward, lanesBackward);
            if (kind == RoadKind.Rail)
            {
                CheckCurves(polyline);
            }
        }

        // Joining roads can change their heights next to a junction, so those pieces are checked too.
        return Roads.AddRoad(
            start,
            end,
            shape,
            (piece, forward, backward) => CheckRoad(piece, "Where the roads join, a road", forward, backward),
            lanesForward,
            lanesBackward,
            kind,
            pavements,
            tram);
    }

    /// <summary>
    /// Sets the number of lanes each way on a road segment (decision 0037). A wider road can't reach into a
    /// building. Turn arrows set for a direction whose number of lanes changes go back to automatic.
    /// </summary>
    /// <returns>The segment, as it is now.</returns>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of lanes is below 0, or both are 0.</exception>
    /// <exception cref="InvalidOperationException">The road would then reach into a building. Nothing is changed.</exception>
    public RoadSegment SetLanes(SegmentId id, int forward, int backward)
    {
        RoadSegment segment = Roads.GetSegment(id);
        ArgumentOutOfRangeException.ThrowIfNegative(forward);
        ArgumentOutOfRangeException.ThrowIfNegative(backward);
        if (forward == 0 && backward == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(forward), "A road needs a lane one way at least.");
        }

        if (forward > segment.LanesForward || backward > segment.LanesBackward)
        {
            IReadOnlyList<Point3> polyline = Roads.PolylineOf(id);
            foreach (Building building in BuildingRules.BuildingsAlong(Land, Buildings, polyline, forward, backward))
            {
                if (BuildingRules.RunsThroughCellAtGround(Land, polyline, building.X, building.Y, forward, backward))
                {
                    throw new InvalidOperationException(
                        $"Road {id} would then reach into building {building.Id} on cell ({building.X}, {building.Y}). " +
                        "Remove the building first.");
                }
            }
        }

        return Roads.SetLanes(id, forward, backward);
    }

    /// <summary>Lays tram track in a road, or takes it up.</summary>
    /// <inheritdoc cref="RoadNetwork.SetTram"/>
    public RoadSegment SetTram(SegmentId id, bool track) => Roads.SetTram(id, track);

    // A train can't take a sharp bend (decision 0051).
    private static void CheckCurves(IReadOnlyList<Point3> polyline)
    {
        double? before = null;
        for (int i = 1; i < polyline.Count; i++)
        {
            double dx = polyline[i].X - polyline[i - 1].X, dy = polyline[i].Y - polyline[i - 1].Y;
            if (dx == 0 && dy == 0)
            {
                continue; // A point given twice has no direction of its own.
            }

            double after = Math.Atan2(dy, dx);
            if (before is { } from
                && Math.Abs(Math.IEEERemainder(after - from, 2 * Math.PI)) > Simulacity.Core.Transit.RailRouting.SharpestTurn)
            {
                throw new ArgumentException(
                    $"A railway can't bend by more than 45 degrees at once, as this one would near {Describe(polyline[i - 1])}.");
            }

            before = after;
        }
    }

    private void CheckRoad(IReadOnlyList<Point3> polyline, string subject, int lanesForward, int lanesBackward)
    {
        if (RoadProfile.TryFindGroundLevelWater(Land, polyline, out Point3 where))
        {
            throw new ArgumentException(
                $"{subject} would cross water at ground level near {Describe(where)}. " +
                $"Raise it more than {RoadProfile.GradeTolerance} m above the water for a bridge, " +
                $"or lower it more than {RoadProfile.GradeTolerance} m below the bed for a tunnel.");
        }

        foreach (Building building in BuildingRules.BuildingsAlong(Land, Buildings, polyline, lanesForward, lanesBackward))
        {
            if (BuildingRules.RunsThroughCellAtGround(Land, polyline, building.X, building.Y, lanesForward, lanesBackward))
            {
                throw new ArgumentException(
                    $"{subject} would run through building {building.Id} on cell ({building.X}, {building.Y}). " +
                    "Route it around the building, or remove the building first.");
            }
        }
    }

    /// <summary>
    /// Adds a building on one cell (decision 0018). It needs dry ground, a cell with no other
    /// building, and no road running through the cell at ground level. A road along the cell's edge,
    /// a bridge above it or a tunnel below it is fine.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The cell is outside the grid, or the type isn't a building type.</exception>
    /// <exception cref="ArgumentException">
    /// The cell is water, has a building, or has a road through it or a wide road reaching into it. Nothing is changed.
    /// </exception>
    public Building AddBuilding(BuildingType type, int x, int y)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "That isn't a building type.");
        }

        if (!Land.Contains(x, y))
        {
            throw new ArgumentOutOfRangeException(null, $"The grid's cells go from (0, 0) to ({Land.Width - 1}, {Land.Height - 1}).");
        }

        if (Buildings.TryGetAt(x, y, out Building? existing))
        {
            throw new ArgumentException($"Cell ({x}, {y}) already has building {existing.Id}.");
        }

        if (Land[x, y] == LandType.Water)
        {
            throw new ArgumentException($"Cell ({x}, {y}) is water. Buildings need dry ground.");
        }

        if (BuildingRules.TryFindRoadThroughCell(Land, Roads, x, y, out SegmentId road))
        {
            throw new ArgumentException($"Road {road} runs through cell ({x}, {y}). Buildings can stand beside a road, not on it.");
        }

        return Buildings.Add(type, x, y);
    }

    /// <summary>Whether <see cref="AddBuilding"/> would take a building on a cell.</summary>
    public bool CanBuildAt(int x, int y) =>
        Land.Contains(x, y) && !Buildings.TryGetAt(x, y, out _) && Land[x, y] != LandType.Water
        && !BuildingRules.TryFindRoadThroughCell(Land, Roads, x, y, out _);

    /// <summary>Removes a building.</summary>
    /// <returns><see langword="false"/> if there was no such building.</returns>
    public bool RemoveBuilding(BuildingId id) => Buildings.Remove(id);

    /// <summary>
    /// Finds the road node a building opens onto: the nearest node on the ground that has a road,
    /// measured in plan from the middle of the building's cell (decision 0018). Nothing about it is
    /// stored, so it follows roads as they're added and removed.
    /// </summary>
    /// <param name="id">The building.</param>
    /// <param name="maxDistance">How far away the node can be, in metres.</param>
    /// <returns>The node, or <see langword="null"/> if none is that close.</returns>
    /// <exception cref="KeyNotFoundException">There is no such building.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The distance isn't a finite number of at least 0.</exception>
    public NodeId? AccessNodeOf(BuildingId id, double maxDistance)
    {
        if (!double.IsFinite(maxDistance) || maxDistance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDistance), maxDistance, "The distance must be a finite number of metres, 0 or more.");
        }

        return BuildingRules.NearestAccessNode(Land, Roads, Buildings.Get(id), maxDistance);
    }

    /// <summary>
    /// Finds the place on a road outside a building, where trips to and from it end and start (decision 0045): the
    /// nearest point of any road on the ground, measured in plan from the middle of the building's cell, that is
    /// clear of the junctions and ends of its road. Like <see cref="AccessNodeOf"/> it is worked out when asked.
    /// </summary>
    /// <returns>The point, or <see langword="null"/> if there is none that close.</returns>
    /// <exception cref="KeyNotFoundException">There is no such building.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The distance isn't a finite number of at least 0.</exception>
    public RoadPoint? AccessPointOf(BuildingId id, double maxDistance)
    {
        if (!double.IsFinite(maxDistance) || maxDistance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDistance), maxDistance, "The distance must be a finite number of metres, 0 or more.");
        }

        return BuildingRules.NearestAccessPoint(Land, Roads, Buildings.Get(id), maxDistance);
    }

    /// <summary>
    /// As <see cref="AccessPointOf(BuildingId, double)"/>, for a way of travelling: <see cref="TravelModes.Car"/>
    /// gives the same, and <see cref="TravelModes.Foot"/> the nearest place to walk to, on a footpath or beside a road
    /// with a pavement (decision 0049).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The distance or the way of travelling isn't one of those.</exception>
    public RoadPoint? AccessPointOf(BuildingId id, double maxDistance, TravelModes modes)
    {
        if (!double.IsFinite(maxDistance) || maxDistance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDistance), maxDistance, "The distance must be a finite number of metres, 0 or more.");
        }

        if (modes is not (TravelModes.Car or TravelModes.Foot))
        {
            throw new ArgumentOutOfRangeException(nameof(modes), modes, "It must be on foot or by car.");
        }

        return BuildingRules.NearestAccessPoint(Land, Roads, Buildings.Get(id), maxDistance, modes);
    }

    /// <summary>A segment split into stretches on the ground, on bridges and in tunnels (decision 0012).</summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public IReadOnlyList<RoadStretch> StretchesOf(SegmentId id) => RoadProfile.Stretches(Land, Roads.PolylineOf(id));

    /// <summary>
    /// Sets every cell in the rectangle between two corner cells, inclusive, to a land type.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A cell is outside the grid.</exception>
    /// <exception cref="InvalidOperationException">
    /// A road would then run at ground level over water. Nothing is changed.
    /// </exception>
    public void SetLand(int x1, int y1, int x2, int y2, LandType type)
    {
        if (!Land.Contains(x1, y1) || !Land.Contains(x2, y2))
        {
            throw new ArgumentOutOfRangeException(null, $"The grid's cells go from (0, 0) to ({Land.Width - 1}, {Land.Height - 1}).");
        }

        (int west, int east) = (Math.Min(x1, x2), Math.Max(x1, x2));
        (int south, int north) = (Math.Min(y1, y2), Math.Max(y1, y2));
        var previous = new LandType[east - west + 1, north - south + 1];
        for (int y = south; y <= north; y++)
        {
            for (int x = west; x <= east; x++)
            {
                previous[x - west, y - south] = Land[x, y];
                Land[x, y] = type;
            }
        }

        void Revert()
        {
            for (int y = south; y <= north; y++)
            {
                for (int x = west; x <= east; x++)
                {
                    Land[x, y] = previous[x - west, y - south];
                }
            }
        }

        RevertIfRoadInWater(Revert, west, south, east, north);
        foreach (Building building in Buildings.All.OrderBy(building => building.Id.Value))
        {
            if (building.X >= west && building.X <= east && building.Y >= south && building.Y <= north
                && Land[building.X, building.Y] == LandType.Water)
            {
                Revert();
                throw new InvalidOperationException(
                    $"Building {building.Id} on cell ({building.X}, {building.Y}) would then stand in water. " +
                    "Remove the building first.");
            }
        }
    }

    /// <summary>Sets the ground elevation at a cell corner, in metres.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The corner is outside the grid.</exception>
    /// <exception cref="ArgumentException">The elevation isn't a finite number.</exception>
    /// <exception cref="InvalidOperationException">
    /// A road would then run at ground level over water. Nothing is changed.
    /// </exception>
    public void SetCornerElevation(int i, int j, double elevation) => SetCornerElevations([(i, j, elevation)]);

    /// <summary>
    /// Sets the ground elevation at several cell corners at once, in metres, as one change: either
    /// all of them are set or none are.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A corner is outside the grid. Nothing is changed.</exception>
    /// <exception cref="ArgumentException">An elevation isn't a finite number. Nothing is changed.</exception>
    /// <exception cref="InvalidOperationException">
    /// A road would then run at ground level over water. Nothing is changed.
    /// </exception>
    public void SetCornerElevations(IEnumerable<(int I, int J, double Elevation)> corners)
    {
        ArgumentNullException.ThrowIfNull(corners);

        var previous = new List<(int I, int J, double Elevation)>();
        void Revert()
        {
            for (int k = previous.Count - 1; k >= 0; k--)
            {
                Land.SetCornerElevation(previous[k].I, previous[k].J, previous[k].Elevation);
            }
        }

        try
        {
            foreach ((int i, int j, double elevation) in corners)
            {
                double old = Land.GetCornerElevation(i, j);
                Land.SetCornerElevation(i, j, elevation);
                previous.Add((i, j, old));
            }
        }
        catch (ArgumentException)
        {
            Revert();
            throw;
        }

        if (previous.Count == 0)
        {
            return;
        }

        // A cell only depends on its own four corners.
        var cells = new HashSet<(int X, int Y)>();
        foreach ((int i, int j, _) in previous)
        {
            foreach ((int x, int y) in (ReadOnlySpan<(int, int)>)[(i - 1, j - 1), (i, j - 1), (i - 1, j), (i, j)])
            {
                cells.Add((x, y));
            }
        }

        RevertIfRoadInWater(
            Revert, cells.Min(cell => cell.X), cells.Min(cell => cell.Y), cells.Max(cell => cell.X), cells.Max(cell => cell.Y));

        // Where the ground moves, a bridge can also come down to ground level inside a building's cell. A wide road
        // can then reach into a building some cells away from the ground that moved.
        double reach = Roads.WideSegments.Select(Roads.GetSegment)
            .Select(road => BuildingRules.ReachOf(Math.Max(road.LanesForward, road.LanesBackward)))
            .DefaultIfEmpty(0)
            .Max();
        if (reach > 0)
        {
            double around = Math.Ceiling(reach / Land.CellSize);
            int minX = cells.Min(cell => cell.X), maxX = cells.Max(cell => cell.X);
            int minY = cells.Min(cell => cell.Y), maxY = cells.Max(cell => cell.Y);
            cells.UnionWith(Buildings.All
                .Where(building => building.X >= minX - around && building.X <= maxX + around
                    && building.Y >= minY - around && building.Y <= maxY + around)
                .Select(building => (building.X, building.Y)));
        }

        foreach ((int x, int y) in cells.OrderBy(cell => cell.Y).ThenBy(cell => cell.X))
        {
            if (Buildings.TryGetAt(x, y, out Building? building)
                && BuildingRules.TryFindRoadThroughCell(Land, Roads, x, y, out SegmentId road))
            {
                Revert();
                throw new InvalidOperationException(
                    $"Road {road} would then run at ground level through building {building.Id} on cell ({x}, {y}). " +
                    "Remove the building, or keep the road on a bridge or in a tunnel.");
            }
        }
    }

    // Only roads by the cells that changed are checked, as elsewhere nothing is different.
    private void RevertIfRoadInWater(Action revert, int west, int south, int east, int north)
    {
        double size = Land.CellSize;
        const double margin = RoadNetwork.SnapDistance;
        foreach (SegmentId id in Roads.SegmentsIn(
            (west * size) - margin, (south * size) - margin, ((east + 1) * size) + margin, ((north + 1) * size) + margin))
        {
            if (RoadProfile.TryFindGroundLevelWater(Land, Roads.PolylineOf(id), out Point3 where))
            {
                revert();
                throw new InvalidOperationException(
                    $"Road {id} would then run at ground level through water near {Describe(where)}. " +
                    "Water can only be crossed on a bridge or in a tunnel.");
            }
        }
    }

    private static string Describe(Point3 point) =>
        FormattableString.Invariant($"({point.X:0.##}, {point.Y:0.##})");
}
