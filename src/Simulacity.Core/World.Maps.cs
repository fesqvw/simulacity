using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Core;

// Loading and taking out a whole map at once (decision 0053).
public sealed partial class World
{
    // As for commands (decision 0027): it keeps lengths and interpolation finite.
    private const double MaxCoordinate = 1e7;

    // Contacts this close to a node two segments share are their meeting there.
    private const double AtNode = 4 * RoadNetwork.SnapDistance;

    /// <summary>Where the map's data came from, or <see langword="null"/> for a map made here.</summary>
    public MapInfo? Info { get; set; }

    /// <summary>Everything wrong with a map, without loading it.</summary>
    /// <exception cref="ArgumentException">The data doesn't hang together, such as a segment with no such node.</exception>
    public static IReadOnlyList<MapIssue> Check(MapData data) => Build(data).FindIssues();

    /// <summary>
    /// Makes a world from a whole map. Unlike <see cref="AddRoad"/> it joins nothing: segments meet where they name
    /// the same node, and nowhere else. A map that breaks a rule about water, buildings or rail is refused whole.
    /// </summary>
    /// <param name="data">The map.</param>
    /// <param name="warnings">Oddities that don't stop it loading, such as roads that cross without a junction.</param>
    /// <exception cref="ArgumentException">The data doesn't hang together.</exception>
    /// <exception cref="MapRuleException">The map breaks a rule.</exception>
    public static World Load(MapData data, out IReadOnlyList<MapIssue> warnings)
    {
        World world = Build(data);
        IReadOnlyList<MapIssue> issues = world.FindIssues();
        if (issues.Any(issue => issue.IsError))
        {
            throw new MapRuleException(issues);
        }

        warnings = issues;
        return world;
    }

    /// <summary>
    /// The map as data: the land, roads, buildings, signals, crossings, stops and lines, but nothing that is
    /// happening on it. Nodes, segments, buildings and stops are in ID order.
    /// </summary>
    public MapData Export()
    {
        var cells = new LandType[Land.Width * Land.Height];
        for (int y = 0; y < Land.Height; y++)
        {
            for (int x = 0; x < Land.Width; x++)
            {
                cells[(y * Land.Width) + x] = Land[x, y];
            }
        }

        var heights = new double[(Land.Width + 1) * (Land.Height + 1)];
        for (int j = 0; j <= Land.Height; j++)
        {
            for (int i = 0; i <= Land.Width; i++)
            {
                heights[(j * (Land.Width + 1)) + i] = Land.GetCornerElevation(i, j);
            }
        }

        RoadNode[] nodes = [.. Roads.Nodes.OrderBy(node => node.Id.Value)];
        RoadSegment[] segments = [.. Roads.Segments.OrderBy(segment => segment.Id.Value)];
        Dictionary<NodeId, int> nodeAt = nodes.Select((node, i) => (node.Id, i)).ToDictionary(p => p.Id, p => p.i);
        Dictionary<SegmentId, int> segmentAt = segments.Select((s, i) => (s.Id, i)).ToDictionary(p => p.Id, p => p.i);
        Stop[] stops = [.. Transit.Stops];
        Dictionary<StopId, int> stopAt = stops.Select((stop, i) => (stop.Id, i)).ToDictionary(p => p.Id, p => p.i);

        return new MapData(
            new LandData(Land.Width, Land.Height, Land.CellSize, cells, heights),
            [.. nodes.Select(node => new NodeData(node.Position))],
            [
                .. segments.Select(segment => new SegmentData(
                    nodeAt[segment.Start], nodeAt[segment.End], [.. Roads.PolylineOf(segment.Id).Skip(1).SkipLast(1)])
                {
                    Kind = segment.Kind,
                    Pavements = segment.Pavements,
                    SpeedLimit = segment.SpeedLimit,
                    LanesForward = segment.LanesForward,
                    LanesBackward = segment.LanesBackward,
                    HasTram = segment.HasTram,
                }),
            ])
        {
            Buildings = [.. Buildings.All.OrderBy(b => b.Id.Value).Select(b => new BuildingData(b.Type, b.X, b.Y) { Capacity = b.Capacity })],
            Signals = [.. Roads.Signals.OrderBy(s => s.Node.Value).Select(s => new SignalData(nodeAt[s.Node], s.Signal))],
            Crossings =
            [
                .. Roads.MarkedCrossings.OrderBy(c => c.Node.Value).Select(c => new CrossingData(nodeAt[c.Node], c.Crossing.Kind)),
            ],
            TurnArrows =
            [
                .. segments.SelectMany(segment => new[] { true, false }.Select(atStart => (segment.Id, atStart)))
                    .Select(end => (end.Id, end.atStart, Lanes: Roads.TurnArrowsSetAt(new JunctionArm(end.Id, end.atStart))))
                    .Where(end => end.Lanes is not null)
                    .Select(end => new ArrowData(segmentAt[end.Id], end.atStart, [.. end.Lanes!])),
            ],
            Stops =
            [
                .. stops.Select(stop => new StopData(
                    stop.Name, segmentAt[stop.At.Segment], stop.At.Offset, stop.At.OnLeft, stop.Forward, stop.Mode)),
            ],

            // A line that has lost a stop can't run, and isn't kept.
            Lines =
            [
                .. Transit.Lines.Where(line => line.Patterns.All(pattern => pattern.All(stopAt.ContainsKey)))
                    .Select(line => new LineData(
                        line.Name, line.Mode,
                        [.. line.Patterns.Select(p => (IReadOnlyList<int>)[.. p.Select(id => stopAt[id])])],
                        line.IntervalSeconds, line.Capacity)),
            ],
            Info = Info,
        };
    }

    private static World Build(MapData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        LandData land = data.Land;
        var world = new World(new LandGrid(land.Width, land.Height, land.CellSize)) { Info = data.Info };
        Require(land.Cells.Count == land.Width * land.Height, "There must be one land type for each cell.");
        Require(land.CornerElevations.Count == (land.Width + 1) * (land.Height + 1), "There must be one height for each corner.");
        for (int y = 0; y < land.Height; y++)
        {
            for (int x = 0; x < land.Width; x++)
            {
                LandType type = land.Cells[(y * land.Width) + x];
                Require(Enum.IsDefined(type), "There is a land type that doesn't exist.");
                if (type != LandType.Ground)
                {
                    world.Land[x, y] = type;
                }
            }
        }

        for (int j = 0; j <= land.Height; j++)
        {
            for (int i = 0; i <= land.Width; i++)
            {
                double height = land.CornerElevations[(j * (land.Width + 1)) + i];
                Require(Math.Abs(height) <= MaxCoordinate, "A height is out of range.");
                if (height != 0)
                {
                    world.Land.SetCornerElevation(i, j, height);
                }
            }
        }

        NodeId[] nodes = [.. data.Nodes.Select(node =>
        {
            RequirePoint(node.Position);
            return world.Roads.AddNode(node.Position).Id;
        })];
        NodeId NodeAt(int index) => index >= 0 && index < nodes.Length
            ? nodes[index] : throw new ArgumentException($"There is no node {index} in the map.");

        SegmentId[] segments = [.. data.Segments.Select(segment =>
        {
            foreach (Point3 point in segment.Inner)
            {
                RequirePoint(point);
            }

            Require(segment.SpeedLimit is null or (> 0 and <= 1000), "A speed limit is out of range.");
            Require(
                segment.LanesForward is >= 0 and <= RoadSegment.MaxLanes && segment.LanesBackward is >= 0 and <= RoadSegment.MaxLanes
                    && segment.LanesForward + segment.LanesBackward > 0,
                $"Lanes are 0 to {RoadSegment.MaxLanes} each way, and there is one at least.");
            return world.Roads.AddLoaded(NodeAt(segment.Start), NodeAt(segment.End), segment).Id;
        })];
        SegmentId SegmentAt(int index) => index >= 0 && index < segments.Length
            ? segments[index] : throw new ArgumentException($"There is no segment {index} in the map.");

        foreach (SignalData signal in data.Signals)
        {
            world.Roads.SetSignal(NodeAt(signal.Node), signal.Signal);
        }

        foreach (CrossingData crossing in data.Crossings)
        {
            Require(Enum.IsDefined(crossing.Kind), "There is a kind of crossing that doesn't exist.");
            world.Roads.SetCrossing(NodeAt(crossing.Node), new Crossing(crossing.Kind));
        }

        foreach (ArrowData arrows in data.TurnArrows)
        {
            world.Roads.SetTurnArrows(new JunctionArm(SegmentAt(arrows.Segment), arrows.AtStart), arrows.Lanes);
        }

        foreach (BuildingData building in data.Buildings)
        {
            Require(world.Land.Contains(building.X, building.Y), "A building is off the grid.");
            world.Buildings.Add(building.Type, building.X, building.Y, building.Capacity);
        }

        List<StopId> stops = [];
        foreach (StopData stop in data.Stops)
        {
            SegmentId segment = SegmentAt(stop.Segment);
            CheckName(stop.Name);
            Require(Enum.IsDefined(stop.Mode), "There is a kind of stop that doesn't exist.");
            Require(stop.Offset >= 0 && stop.Offset <= world.Roads.LengthOf(segment), "A stop is off the end of its road.");
            stops.Add(world.Transit.Add(stop.Name, new RoadPoint(segment, stop.Offset, stop.OnLeft), stop.Forward, stop.Mode).Id);
        }

        foreach (LineData line in data.Lines)
        {
            CheckName(line.Name);
            Require(Enum.IsDefined(line.Mode), "There is a kind of line that doesn't exist.");
            Require(line.IntervalSeconds >= 10 && double.IsFinite(line.IntervalSeconds) && line.Capacity >= 1, "A line's interval or capacity is out of range.");
            Require(line.Patterns.Count is 1 or 2 && line.Patterns.All(p => p.Count >= 2 && p.All(i => i >= 0 && i < stops.Count)), "A line's stops are wrong.");
            Require(line.Patterns.All(p => p.All(i => world.Transit.Find(stops[i])!.Mode == line.Mode)), "A line has a stop of another kind.");
            Require(world.Transit.LineNamed(line.Name) is null, "Two lines have the same name.");
            world.Transit.Add(
                line.Name, line.Mode, [.. line.Patterns.Select(p => (IReadOnlyList<StopId>)[.. p.Select(i => stops[i])])],
                line.IntervalSeconds, line.Capacity);
        }

        return world;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }

    private static void RequirePoint(Point3 point) => Require(
        Math.Abs(point.X) <= MaxCoordinate && Math.Abs(point.Y) <= MaxCoordinate && Math.Abs(point.Z) <= MaxCoordinate,
        "A position is out of range.");

    // Segments and buildings are in the order they were added, so an ID less one is the index in the data.
    private List<MapIssue> FindIssues()
    {
        var issues = new List<MapIssue>();
        foreach (RoadSegment segment in Roads.Segments.OrderBy(s => s.Id.Value))
        {
            IReadOnlyList<Point3> line = Roads.PolylineOf(segment.Id);
            void Add(MapIssueKind kind, Point3 where, string message) =>
                issues.Add(new MapIssue(kind, where, message) { Segment = segment.Id.Value - 1 });

            if (RoadProfile.TryFindGroundLevelWater(Land, line, out Point3 water))
            {
                Add(MapIssueKind.RoadInWater, water, $"Road {segment.Id} runs at ground level through water near {Describe(water)}.");
            }

            foreach (Building building in BuildingRules.BuildingsAlong(Land, Buildings, line, segment.LanesForward, segment.LanesBackward))
            {
                if (BuildingRules.RunsThroughCellAtGround(Land, line, building.X, building.Y, segment.LanesForward, segment.LanesBackward))
                {
                    Point3 where = new((building.X + 0.5) * Land.CellSize, (building.Y + 0.5) * Land.CellSize, 0);
                    issues.Add(new MapIssue(
                        MapIssueKind.RoadThroughBuilding, where,
                        $"Road {segment.Id} runs through building {building.Id} on cell ({building.X}, {building.Y}).")
                    { Segment = segment.Id.Value - 1, Building = building.Id.Value - 1 });
                }
            }

            if (segment.Kind == RoadKind.Rail)
            {
                try
                {
                    CheckCurves(line);
                }
                catch (ArgumentException exception)
                {
                    Add(MapIssueKind.SharpRail, line[0], exception.Message);
                }

                foreach (NodeId node in (NodeId[])[segment.Start, segment.End])
                {
                    if (Roads.SegmentsAt(node).Any(id => Roads.GetSegment(id).Kind != RoadKind.Rail))
                    {
                        Point3 where = Roads.GetNode(node).Position;
                        Add(MapIssueKind.RailMeetsRoad, where, $"Railway {segment.Id} meets a road or path at {Describe(where)}.");
                    }
                }
            }

            FindMeetings(segment, line, issues);
        }

        foreach (Building building in Buildings.All.OrderBy(b => b.Id.Value))
        {
            if (Land[building.X, building.Y] == LandType.Water)
            {
                Point3 where = new((building.X + 0.5) * Land.CellSize, (building.Y + 0.5) * Land.CellSize, 0);
                issues.Add(new MapIssue(MapIssueKind.BuildingInWater, where, $"Building {building.Id} stands in water.")
                { Building = building.Id.Value - 1 });
            }
        }

        foreach (RoadNode node in Roads.Nodes.OrderBy(n => n.Id.Value))
        {
            if (Roads.TryFindNode(node.Position, out RoadNode? other) && other.Id != node.Id)
            {
                issues.Add(new MapIssue(MapIssueKind.NodesTogether, node.Position, $"Nodes {other.Id} and {node.Id} are in the same place."));
            }
        }

        return issues;
    }

    // Where a segment meets itself or one with a higher ID away from their nodes, one issue for each pair and kind.
    private void FindMeetings(RoadSegment segment, IReadOnlyList<Point3> line, List<MapIssue> issues)
    {
        double minX = line.Min(p => p.X), maxX = line.Max(p => p.X), minY = line.Min(p => p.Y), maxY = line.Max(p => p.Y);
        const double snap = RoadNetwork.SnapDistance;
        foreach (SegmentId id in Roads.SegmentsIn(minX - snap, minY - snap, maxX + snap, maxY + snap))
        {
            if (id.Value < segment.Id.Value)
            {
                continue;
            }

            RoadSegment other = Roads.GetSegment(id);
            IReadOnlyList<Point3> theirs = id == segment.Id ? line : Roads.PolylineOf(id);
            if (FindMeeting(segment, line, other, theirs) is (var kind, var where))
            {
                string what = kind == MapIssueKind.Overlap ? "lie along each other" : "meet without a junction";
                string pair = id == segment.Id ? $"Road {id} and itself" : $"Roads {segment.Id} and {id}";
                issues.Add(new MapIssue(kind, where, $"{pair} {what} near {Describe(where)}.")
                {
                    Segment = segment.Id.Value - 1,
                    OtherSegment = id.Value - 1,
                });
            }
        }
    }

    private (MapIssueKind Kind, Point3 Where)? FindMeeting(
        RoadSegment segment, IReadOnlyList<Point3> a, RoadSegment other, IReadOnlyList<Point3> b)
    {
        bool itself = segment.Id == other.Id;
        for (int i = 1; i < a.Count; i++)
        {
            for (int j = itself ? i + 2 : 1; j < b.Count; j++)
            {
                PlanContact contact = PlanContact.Between(a[i - 1], a[i], b[j - 1], b[j], RoadNetwork.SnapDistance);
                if (contact.Kind == PlanContactKind.None)
                {
                    continue;
                }

                Point3 first = Between(a[i - 1], a[i], contact.T), second = Between(b[j - 1], b[j], contact.U);
                if (Math.Abs(first.Z - second.Z) > RoadNetwork.MeetingHeightTolerance)
                {
                    continue;
                }

                if (contact.Kind == PlanContactKind.Overlap)
                {
                    return (MapIssueKind.Overlap, first);
                }

                // A level crossing is no junction and needs none. One that couldn't be built is still reported.
                if (!itself && (SharedNodeAt(segment, other, first) || Roads.CrossOnTheLevel(segment.Id, other.Id)))
                {
                    continue;
                }

                return (MapIssueKind.CrossingWithoutJunction, first);
            }
        }

        return null;

        static Point3 Between(Point3 from, Point3 to, double t) =>
            new(from.X + ((to.X - from.X) * t), from.Y + ((to.Y - from.Y) * t), from.Z + ((to.Z - from.Z) * t));
    }

    private bool SharedNodeAt(RoadSegment first, RoadSegment second, Point3 where)
    {
        foreach (NodeId node in (NodeId[])[first.Start, first.End])
        {
            Point3 at = Roads.GetNode(node).Position;
            if ((node == second.Start || node == second.End)
                && Math.Abs(at.X - where.X) <= AtNode && Math.Abs(at.Y - where.Y) <= AtNode)
            {
                return true;
            }
        }

        return false;
    }
}
