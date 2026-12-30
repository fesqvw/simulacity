using System.Diagnostics.CodeAnalysis;
using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>
/// The road graph: nodes (intersections and dead ends) joined by segments (decision 0009).
/// </summary>
/// <remarks>
/// <see cref="AddRoad"/> keeps the graph connected where roads cross at the same height
/// (decision 0011), including where a road crosses itself (decision 0016). It finds the roads
/// nearby through a spatial index, so its cost doesn't grow with the size of the map.
/// <see cref="AddSegment"/> adds a segment exactly as given and doesn't look for crossings.
/// </remarks>
public sealed partial class RoadNetwork
{
    /// <summary>
    /// How far apart two roads' heights can be where they cross in plan and still meet, in metres.
    /// Further apart than this, one passes over the other (decision 0011).
    /// </summary>
    public const double MeetingHeightTolerance = 1.0;

    /// <summary>
    /// How close two points must be in plan to count as the same place, in metres. A road that ends
    /// this close to another road meets it (decision 0011).
    /// </summary>
    public const double SnapDistance = 0.01;

    // How far apart two cuts of the same node along a road can be and still count as one place. A bit
    // more than the snap distance, as several roads can meet the road at the same node.
    private const double SameNodeCutGap = 4 * SnapDistance;

    private readonly Dictionary<NodeId, RoadNode> _nodes = [];
    private readonly Dictionary<SegmentId, RoadSegment> _segments = [];
    private readonly Dictionary<NodeId, List<SegmentId>> _segmentsAtNode = [];
    private readonly Dictionary<SegmentId, SegmentGeometry> _geometry = [];
    private readonly Dictionary<SegmentId, SplitPiece[]> _splits = [];
    private readonly Dictionary<NodeId, TrafficSignal> _signals = [];
    private readonly Dictionary<NodeId, Crossing> _crossings = [];

    // What each signalled junction's left-turn stages were last called for, by node and phase (decision 0042).
    private readonly Dictionary<(NodeId Node, int Phase), (long Cycle, IReadOnlySet<JunctionArm> Arms)> _leftCalls = [];
    private readonly Dictionary<JunctionArm, TurnArrows[]> _arrows = [];

    // The segments with more than one lane in a direction, which reach further than the spatial index knows.
    private readonly HashSet<SegmentId> _wide = [];
    private int _footpaths;
    private int _tramways;
    private int _rails;
    private readonly NodeGrid _nodeGrid = new();
    private readonly SegmentGrid? _segmentGrid;
    private int _nextNodeId = 1;
    private int _nextSegmentId = 1;

    /// <summary>Creates an empty road graph.</summary>
    public RoadNetwork()
        : this(useSpatialIndex: true)
    {
    }

    /// <summary>
    /// Creates an empty road graph. Without the spatial index every segment is checked, which the
    /// tests use as a reference for the indexed result.
    /// </summary>
    internal RoadNetwork(bool useSpatialIndex, double cellSize = SegmentGrid.DefaultCellSize)
    {
        _segmentGrid = useSpatialIndex ? new SegmentGrid(cellSize) : null;
    }

    /// <summary>All nodes in the graph.</summary>
    public IReadOnlyCollection<RoadNode> Nodes => _nodes.Values;

    /// <summary>All segments in the graph.</summary>
    public IReadOnlyCollection<RoadSegment> Segments => _segments.Values;

    /// <summary>Goes up every time a node or segment is added, removed or changed (see <see cref="World.Version"/>).</summary>
    internal long Version { get; private set; }

    // How far each junction's surface reaches along its arms, which takes some working out (decision 0040).
    private readonly Dictionary<NodeId, Dictionary<JunctionArm, double>> _setbacks = [];
    private long _setbacksVersion;

    /// <summary>A node's setbacks, worked out by <paramref name="find"/> once for each state of the roads.</summary>
    internal Dictionary<JunctionArm, double> SetbacksAt(NodeId node, Func<Dictionary<JunctionArm, double>> find)
    {
        if (_setbacksVersion != Version)
        {
            _setbacks.Clear();
            _setbacksVersion = Version;
        }

        if (!_setbacks.TryGetValue(node, out Dictionary<JunctionArm, double>? setbacks))
        {
            _setbacks[node] = setbacks = find();
        }

        return setbacks;
    }

    /// <summary>Goes up every time a segment's speed limit changes, or a direction of it opens or closes, so that
    /// vehicles choose their routes again (decisions 0028 and 0067).</summary>
    internal long SpeedLimitVersion { get; private set; }

    /// <summary>
    /// What a segment that was split is made of now: the pieces in order from its start to its end,
    /// following pieces that were split again (decision 0028). A piece that was removed afterwards is
    /// still listed. <see langword="null"/> if the segment was never split.
    /// </summary>
    internal IReadOnlyList<SplitPiece>? PiecesOf(SegmentId id)
    {
        if (!_splits.TryGetValue(id, out SplitPiece[]? direct))
        {
            return null;
        }

        var pieces = new List<SplitPiece>();
        var stack = new Stack<SplitPiece>(direct.Reverse());
        while (stack.TryPop(out SplitPiece piece))
        {
            if (_splits.TryGetValue(piece.Id, out SplitPiece[]? parts))
            {
                for (int i = parts.Length - 1; i >= 0; i--)
                {
                    stack.Push(parts[i]);
                }
            }
            else
            {
                pieces.Add(piece);
            }
        }

        return pieces;
    }

    /// <summary>Adds a node at a world position.</summary>
    public RoadNode AddNode(Point3 position)
    {
        if (!position.IsFinite)
        {
            throw new ArgumentException("The position must have finite coordinates.", nameof(position));
        }

        var node = new RoadNode(new NodeId(_nextNodeId++), position);
        _nodes.Add(node.Id, node);
        _segmentsAtNode.Add(node.Id, []);
        _nodeGrid.Add(node);
        Version++;
        return node;
    }

    /// <summary>The segments with more than one lane in a direction.</summary>
    internal IReadOnlyCollection<SegmentId> WideSegments => _wide;

    /// <summary>Adds a segment between two existing, different nodes.</summary>
    /// <param name="start">The node the segment starts at.</param>
    /// <param name="end">The node the segment ends at.</param>
    /// <param name="shape">The segment's shape. A straight line if omitted.</param>
    /// <param name="lanesForward">The lanes from start to end, 0 or more (not both 0; decision 0067).</param>
    /// <param name="lanesBackward">The lanes from end to start, 0 or more.</param>
    /// <param name="kind">A road or a footpath.</param>
    /// <param name="pavements">Which sides of a road have a pavement; ignored for a footpath.</param>
    public RoadSegment AddSegment(
        NodeId start, NodeId end, SegmentShape? shape = null, int lanesForward = 1, int lanesBackward = 1,
        RoadKind kind = RoadKind.Road, Pavements pavements = Pavements.Both)
    {
        RequireEnds(start, end);
        RequireLanes(lanesForward, lanesBackward);
        RequireKind(kind, pavements, ref lanesForward, ref lanesBackward);
        return AddSegmentUnchecked(start, end, shape ?? PolylineShape.Straight, null, lanesForward, lanesBackward, kind, pavements);
    }

    // A footpath has no lanes to speak of.
    private static void RequireKind(RoadKind kind, Pavements pavements, ref int lanesForward, ref int lanesBackward)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if ((pavements & ~Pavements.Both) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pavements));
        }

        if (kind is RoadKind.Footpath or RoadKind.Tramway or RoadKind.Rail)
        {
            (lanesForward, lanesBackward) = (1, 1);
        }
    }

    /// <summary>
    /// Adds a road between two existing, different nodes, joining it to every road it crosses or
    /// touches at the same height (decision 0011), itself included (decision 0016). Where it meets a
    /// road away from that road's nodes, a node is added there, and both roads are split at it. Split
    /// segments are replaced by new ones with new IDs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where the road crosses or touches itself, a node is added there and the road is split at it, so
    /// the loop between the two visits becomes segments of its own. A loop has no segment that starts
    /// and ends at the same node: it gets one more node halfway round.
    /// </para>
    /// <para>
    /// A new node where the road meets an existing one takes the existing road's height, so roads that
    /// are already there don't move (decision 0025). Where a piece of either road has to change height
    /// to reach a node, the road is refused if that piece would then meet a road away from its nodes.
    /// </para>
    /// </remarks>
    /// <param name="start">The node the road starts at.</param>
    /// <param name="end">The node the road ends at.</param>
    /// <param name="shape">The road's shape. A straight line if omitted.</param>
    /// <exception cref="ArgumentException">
    /// A node doesn't exist, both ends are the same node, the road would run along an existing road
    /// (or along itself) at the same height, it would join two different nodes that are at the
    /// same place, or joining it would bend a road into another one. Nothing is changed.
    /// </exception>
    /// <param name="lanesForward">The new road's lanes from start to end, 0 or more (not both 0; decision 0067). Split roads keep theirs.</param>
    /// <param name="lanesBackward">The new road's lanes from end to start, 0 or more.</param>
    /// <param name="kind">A road or a footpath (decision 0049).</param>
    /// <param name="pavements">Which sides of a new road have a pavement; ignored for a footpath.</param>
    public RoadAddition AddRoad(
        NodeId start, NodeId end, SegmentShape? shape = null, int lanesForward = 1, int lanesBackward = 1,
        RoadKind kind = RoadKind.Road, Pavements pavements = Pavements.Both) =>
        AddRoad(start, end, shape, checkBentPiece: null, lanesForward, lanesBackward, kind, pavements);

    /// <summary>
    /// As <see cref="AddRoad(NodeId, NodeId, SegmentShape?, int, int)"/>, with a check of every piece, of the new
    /// road or of a split one, whose height changes to reach a node. It's called before anything
    /// changes, and refuses the road by throwing.
    /// </summary>
    internal RoadAddition AddRoad(
        NodeId start, NodeId end, SegmentShape? shape, Action<IReadOnlyList<Point3>, int, int>? checkBentPiece,
        int lanesForward, int lanesBackward, RoadKind kind = RoadKind.Road, Pavements pavements = Pavements.Both,
        bool tram = false)
    {
        RequireEnds(start, end);
        RequireLanes(lanesForward, lanesBackward);
        RequireKind(kind, pavements, ref lanesForward, ref lanesBackward);
        shape ??= PolylineShape.Straight;
        IReadOnlyList<Point3> road = shape.ToPolyline(_nodes[start].Position, _nodes[end].Position);
        double[] roadDistances = PlanDistances(road);
        double roadLength = roadDistances[^1];

        // Everything is planned first, so that a refusal happens before anything changes.
        List<Meeting> meetings = FindMeetings(road, roadDistances);
        meetings.AddRange(FindSelfMeetings(road, roadDistances));

        // A road and a railway that meet don't join: they cross on the level, which is checked below (decision 0065).
        meetings.RemoveAll(meeting => meeting.Other is { } there && (_segments[there].Kind == RoadKind.Rail) != (kind == RoadKind.Rail));
        var existingNodes = new NodeId?[meetings.Count];

        // The nodes the road uses so far, so that one place gets one node however often the road visits it.
        List<RoadNode> used = [_nodes[start], _nodes[end]];
        for (int m = 0; m < meetings.Count; m++)
        {
            Meeting meeting = meetings[m];
            NodeId? roadEnd = EndNear(meeting.RoadDistance, roadLength, start, end);
            NodeId? otherEnd = meeting.Other is { } id
                ? EndNear(meeting.OtherDistance, meeting.OtherLength, _segments[id].Start, _segments[id].End)
                : EndNear(meeting.OtherDistance, roadLength, start, end);
            if (roadEnd is { } a && otherEnd is { } b && a != b)
            {
                throw SamePlace(a, b, meeting.OnRoad);
            }

            existingNodes[m] = roadEnd ?? otherEnd;
            if (existingNodes[m] is { } node)
            {
                RoadNode found = _nodes[node];
                if (used.Find(other => other.Id != node && AreSamePlace(other.Position, found.Position)) is { } clash)
                {
                    throw SamePlace(clash.Id, node, meeting.OnRoad);
                }

                used.Add(found);
            }
        }

        var newNodes = new List<RoadNode>();
        var roadCuts = new List<Cut>();
        var cutsBySegment = new Dictionary<SegmentId, List<Cut>>();
        for (int m = 0; m < meetings.Count; m++)
        {
            Meeting meeting = meetings[m];
            NodeId node = existingNodes[m] ?? CutNodeNear(roadCuts, meeting) ?? NodeAt(meeting, used, newNodes);
            roadCuts.Add(new Cut(meeting.RoadDistance, node));
            if (meeting.Other is not { } other)
            {
                roadCuts.Add(new Cut(meeting.OtherDistance, node));
                continue;
            }

            if (!cutsBySegment.TryGetValue(other, out List<Cut>? cuts))
            {
                cutsBySegment.Add(other, cuts = []);
            }

            cuts.Add(new Cut(meeting.OtherDistance, node));
        }

        var splits = new List<(SegmentId Removed, List<Piece> Pieces)>();
        foreach ((SegmentId id, List<Cut> cuts) in cutsBySegment.OrderBy(pair => pair.Key.Value))
        {
            RoadSegment other = _segments[id];
            SegmentGeometry geometry = _geometry[id];
            List<Cut> inner = InnerCuts(cuts, geometry.PlanDistances[^1]);
            if (inner.Count == 0)
            {
                continue;
            }

            splits.Add((id, PlanPieces(other.Start, other.End, geometry.Polyline, geometry.PlanDistances, inner, newNodes, other.SpeedLimit,
                other.LanesForward, other.LanesBackward, other.Kind, other.Pavements, other.HasTram)));
        }

        List<Piece> roadPieces = PlanPieces(
            start, end, road, roadDistances, InnerCuts(roadCuts, roadLength), newNodes, speedLimit: null,
            lanesForward, lanesBackward, kind, pavements, tram && kind == RoadKind.Road);
        roadPieces.RemoveAll(piece => IsThereAlready(piece, splits));
        CheckBentPieces([.. splits.SelectMany(split => split.Pieces), .. roadPieces], cutsBySegment, splits, checkBentPiece);
        CheckLevelCrossings(roadPieces, splits);

        // Nothing can be refused from here on.
        foreach (RoadNode node in newNodes)
        {
            AddNode(node.Position);
        }

        var replaced = new List<RoadSplit>();
        foreach ((SegmentId id, List<Piece> pieces) in splits)
        {
            List<RoadSegment> added = ReplaceWithPieces(id, pieces);
            replaced.Add(new RoadSplit(id, added));
        }

        return new RoadAddition(AddPieces(roadPieces), replaced, newNodes);
    }

    /// <summary>
    /// Whether a straight piece of the new road would lie exactly on a straight segment that will be
    /// there anyway, between the same two nodes. That happens where the road crosses a segment at a
    /// shallow angle just short of its end, and also passes within the snap distance of that end.
    /// </summary>
    private bool IsThereAlready(Piece piece, List<(SegmentId Removed, List<Piece> Pieces)> splits)
    {
        if (piece.Polyline.Count != 2)
        {
            return false;
        }

        if (splits.Any(split => split.Pieces.Any(other => other.Polyline.Count == 2 && Joins(other.Start, other.End))))
        {
            return true;
        }

        return _segmentsAtNode.TryGetValue(piece.Start, out List<SegmentId>? ids)
            && ids.Any(id => _geometry[id].Polyline.Count == 2
                && Joins(_segments[id].Start, _segments[id].End)
                && !splits.Any(split => split.Removed == id));

        bool Joins(NodeId a, NodeId b) => (a == piece.Start && b == piece.End) || (a == piece.End && b == piece.Start);
    }

    private List<RoadSegment> AddPieces(List<Piece> pieces) =>
        [.. pieces.Select(piece => AddSegmentUnchecked(
            piece.Start,
            piece.End,
            piece.Polyline.Count == 2 ? PolylineShape.Straight : new PolylineShape(piece.Polyline.Skip(1).SkipLast(1)),
            piece.SpeedLimit,
            piece.LanesForward,
            piece.LanesBackward,
            piece.Kind,
            piece.Pavements,
            piece.HasTram))];

    /// <summary>
    /// Checks the pieces that change height to reach a node: the caller's check, and that they don't
    /// then meet another road anywhere but at a node they share with it.
    /// </summary>
    private void CheckBentPieces(
        List<Piece> pieces,
        Dictionary<SegmentId, List<Cut>> cutsBySegment,
        List<(SegmentId Removed, List<Piece> Pieces)> splits,
        Action<IReadOnlyList<Point3>, int, int>? check)
    {
        HashSet<SegmentId>? removed = null;
        foreach (Piece piece in pieces)
        {
            if (!piece.Bent)
            {
                continue;
            }

            check?.Invoke(piece.Polyline, piece.LanesForward, piece.LanesBackward);
            removed ??= [.. splits.Select(split => split.Removed)];
            IEnumerable<SegmentId> candidates = _segmentGrid?.Candidates(piece.Polyline) ?? (IEnumerable<SegmentId>)_segments.Keys;
            foreach (SegmentId id in candidates.OrderBy(id => id.Value))
            {
                if (!removed.Contains(id))
                {
                    RoadSegment segment = _segments[id];
                    CheckNoLooseMeeting(piece, new Piece(segment.Start, segment.End, _geometry[id].Polyline, null, 1, 1, false, segment.Kind, segment.Pavements, segment.HasTram));
                }
            }

            foreach (Piece other in pieces)
            {
                if (!ReferenceEquals(piece, other))
                {
                    CheckNoLooseMeeting(piece, other);
                }
            }
        }
    }

    private static void CheckNoLooseMeeting(Piece piece, Piece other)
    {
        if ((piece.Kind == RoadKind.Rail) != (other.Kind == RoadKind.Rail))
        {
            return; // They may cross on the level.
        }

        IReadOnlyList<Point3> a = piece.Polyline, b = other.Polyline;
        for (int i = 1; i < a.Count; i++)
        {
            for (int j = 1; j < b.Count; j++)
            {
                PlanContact contact = PlanContact.Between(a[i - 1], a[i], b[j - 1], b[j], SnapDistance);
                if (contact.Kind == PlanContactKind.None)
                {
                    continue;
                }

                Point3 onPiece = Lerp(a[i - 1], a[i], contact.T);
                if (Math.Abs(onPiece.Z - Lerp(b[j - 1], b[j], contact.U).Z) > MeetingHeightTolerance
                    || (contact.Kind == PlanContactKind.Point && IsAtSharedNode(onPiece)))
                {
                    continue;
                }

                throw new ArgumentException(
                    $"Joining the roads would change a road's height, and it would then meet another road near {onPiece} " +
                    "without a junction. Give the roads the same height where they meet.");
            }
        }

        bool IsAtSharedNode(Point3 where) =>
            ((piece.Start == other.Start || piece.Start == other.End) && PlanDistance(where, a[0]) <= SameNodeCutGap)
            || ((piece.End == other.Start || piece.End == other.End) && PlanDistance(where, a[^1]) <= SameNodeCutGap);
    }

    /// <summary>Adds a segment of a map being loaded whole, exactly as given (decision 0053).</summary>
    internal RoadSegment AddLoaded(NodeId start, NodeId end, Maps.SegmentData data)
    {
        RequireEnds(start, end);
        (int forward, int backward) = (data.LanesForward, data.LanesBackward);
        RequireKind(data.Kind, data.Pavements, ref forward, ref backward);
        return AddSegmentUnchecked(
            start, end, data.Inner.Count == 0 ? PolylineShape.Straight : new PolylineShape(data.Inner), data.SpeedLimit,
            forward, backward, data.Kind, data.Pavements, data.HasTram);
    }

    private RoadSegment AddSegmentUnchecked(
        NodeId start, NodeId end, SegmentShape shape, double? speedLimit, int lanesForward, int lanesBackward,
        RoadKind kind, Pavements pavements,
        bool hasTram = false)
    {
        var segment = new RoadSegment(
            new SegmentId(_nextSegmentId++), start, end, shape, speedLimit, lanesForward, lanesBackward,
            kind, kind is RoadKind.Footpath or RoadKind.Rail ? Pavements.None : pavements)
        { HasTram = hasTram && kind == RoadKind.Road };
        if (kind == RoadKind.Footpath)
        {
            _footpaths++;
        }
        else if (kind == RoadKind.Tramway)
        {
            _tramways++;
        }
        else if (kind == RoadKind.Rail)
        {
            _rails++;
        }

        if (lanesForward > 1 || lanesBackward > 1)
        {
            _wide.Add(segment.Id);
        }

        if (segment.IsOneWay)
        {
            _oneWays++;
        }

        _segments.Add(segment.Id, segment);
        _segmentsAtNode[start].Add(segment.Id);
        _segmentsAtNode[end].Add(segment.Id);

        // Nodes never move and segments never change, so the polyline and its distances are kept.
        Point3[] points = [.. shape.ToPolyline(_nodes[start].Position, _nodes[end].Position)];
        IReadOnlyList<Point3> polyline = Array.AsReadOnly(points);
        _geometry.Add(segment.Id, new SegmentGeometry(polyline, PlanDistances(polyline)));
        _segmentGrid?.Add(segment.Id, polyline);
        Version++;
        return segment;
    }

    /// <summary>Removes a segment. Its nodes stay in the graph.</summary>
    /// <returns><see langword="true"/> if the segment existed.</returns>
    public bool RemoveSegment(SegmentId id)
    {
        if (!_segments.Remove(id, out RoadSegment? segment))
        {
            return false;
        }

        _segmentsAtNode[segment.Start].Remove(id);
        _segmentsAtNode[segment.End].Remove(id);
        _geometry.Remove(id);
        _segmentGrid?.Remove(id);
        _wide.Remove(id);
        if (segment.IsOneWay)
        {
            _oneWays--;
        }

        if (segment.Kind == RoadKind.Footpath)
        {
            _footpaths--;
        }
        else if (segment.Kind == RoadKind.Tramway)
        {
            _tramways--;
        }
        else if (segment.Kind == RoadKind.Rail)
        {
            _rails--;
        }

        _arrows.Remove(new JunctionArm(id, true));
        _arrows.Remove(new JunctionArm(id, false));
        Version++;
        return true;
    }

    /// <summary>
    /// Removes a node that no segment uses. A node with segments has to keep them, so it can't be removed.
    /// </summary>
    /// <returns><see langword="true"/> if the node existed and was removed.</returns>
    /// <exception cref="InvalidOperationException">Segments still start or end at the node.</exception>
    public bool RemoveNode(NodeId id)
    {
        if (!_segmentsAtNode.TryGetValue(id, out List<SegmentId>? segments))
        {
            return false;
        }

        if (segments.Count > 0)
        {
            throw new InvalidOperationException($"Node {id} still has {segments.Count} segment(s), so it can't be removed.");
        }

        _segmentsAtNode.Remove(id);
        _nodeGrid.Remove(_nodes[id]);
        _nodes.Remove(id);
        _signals.Remove(id);
        _crossings.Remove(id);
        ForgetLeftCalls(id);
        Version++;
        return true;
    }

    /// <summary>
    /// The node at a position: within <see cref="SnapDistance"/> of it in plan and within
    /// <see cref="MeetingHeightTolerance"/> in height. If several are, the one with the lowest ID.
    /// </summary>
    /// <returns><see langword="true"/> and the node if there is one.</returns>
    public bool TryFindNode(Point3 position, [NotNullWhen(true)] out RoadNode? node)
    {
        node = null;
        foreach (RoadNode candidate in _nodeGrid.Near(position.X, position.Y, SnapDistance))
        {
            double dx = candidate.Position.X - position.X;
            double dy = candidate.Position.Y - position.Y;
            if ((dx * dx) + (dy * dy) <= SnapDistance * SnapDistance
                && Math.Abs(candidate.Position.Z - position.Z) <= MeetingHeightTolerance
                && (node is null || candidate.Id.Value < node.Id.Value))
            {
                node = candidate;
            }
        }

        return node is not null;
    }

    /// <summary>
    /// The segments that might have a point in a box in plan, in ID order: every one that has, and possibly more.
    /// </summary>
    internal IEnumerable<SegmentId> SegmentsIn(double minX, double minY, double maxX, double maxY) =>
        (_segmentGrid?.Candidates(minX, minY, maxX, maxY) ?? (IEnumerable<SegmentId>)_segments.Keys).OrderBy(id => id.Value);

    /// <summary>Visits nodes outwards from a position (see <see cref="NodeGrid.VisitOutwards"/>).</summary>
    internal void VisitNodesOutwards(double x, double y, double reach, Func<RoadNode, double> visit) =>
        _nodeGrid.VisitOutwards(x, y, reach, visit);

    /// <summary>Whether the graph has a node with the given ID.</summary>
    public bool ContainsNode(NodeId id) => _nodes.ContainsKey(id);

    /// <summary>Whether the graph has a segment with the given ID.</summary>
    public bool ContainsSegment(SegmentId id) => _segments.ContainsKey(id);

    /// <summary>The node with the given ID.</summary>
    /// <exception cref="KeyNotFoundException">There is no such node.</exception>
    public RoadNode GetNode(NodeId id) =>
        _nodes.TryGetValue(id, out RoadNode? node) ? node : throw new KeyNotFoundException($"There is no node {id}.");

    /// <summary>The segment with the given ID.</summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public RoadSegment GetSegment(SegmentId id) =>
        _segments.TryGetValue(id, out RoadSegment? segment) ? segment : throw new KeyNotFoundException($"There is no segment {id}.");

    /// <summary>The segments that start or end at a node.</summary>
    /// <exception cref="KeyNotFoundException">There is no such node.</exception>
    public IReadOnlyList<SegmentId> SegmentsAt(NodeId id) =>
        _segmentsAtNode.TryGetValue(id, out List<SegmentId>? segments) ? segments : throw new KeyNotFoundException($"There is no node {id}.");

    /// <summary>The segments at a node that any of some kinds of traveller may use, in the order of <see cref="SegmentsAt(NodeId)"/>.</summary>
    /// <exception cref="KeyNotFoundException">There is no such node.</exception>
    public IReadOnlyList<SegmentId> SegmentsAt(NodeId id, TravelModes modes)
    {
        IReadOnlyList<SegmentId> all = SegmentsAt(id);

        // Every kind but railway lets people on foot use it. Footpaths keep every vehicle off, and tramways all but
        // trams; only roads with track let trams on, and only trains go on railway.
        if (_rails == 0 && ((modes & TravelModes.Foot) != 0
            || (_footpaths == 0 && _tramways == 0 && (modes & (TravelModes.Car | TravelModes.Bus)) != 0)))
        {
            return modes == TravelModes.None ? [] : all;
        }

        List<SegmentId>? some = null;
        for (int i = 0; i < all.Count; i++)
        {
            bool allowed = (_segments[all[i]].Access & modes) != 0;
            if (!allowed && some is null)
            {
                some = [.. all.Take(i)];
            }
            else if (allowed)
            {
                some?.Add(all[i]);
            }
        }

        return some ?? all;
    }

    /// <summary>The segments at a node that vehicles of any kind may use: roads and tramways.</summary>
    internal IReadOnlyList<SegmentId> RoadsAt(NodeId id) => SegmentsAt(id, TravelModes.Car | TravelModes.Tram);

    /// <summary>Whether a vehicle of a kind could be at a node: it isn't one with only ways closed to it.</summary>
    internal bool IsForVehicles(NodeId id, TravelModes mode = TravelModes.Car) =>
        _segmentsAtNode[id].Count == 0 || SegmentsAt(id, mode).Count > 0;

    /// <summary>A segment's shape as a polyline from its start node to its end node.</summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public IReadOnlyList<Point3> PolylineOf(SegmentId id) =>
        _geometry.TryGetValue(id, out SegmentGeometry? geometry)
            ? geometry.Polyline
            : throw new KeyNotFoundException($"There is no segment {id}.");

    /// <summary>A segment's length along its shape, in metres.</summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public double LengthOf(SegmentId id) => Polyline.Length(PolylineOf(id));

    /// <summary>
    /// A segment's speed limit for vehicles in metres per second, or <see langword="null"/> if none is set
    /// (decision 0022).
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public double? SpeedLimitOf(SegmentId id) => GetSegment(id).SpeedLimit;

    /// <summary>
    /// How fast a vehicle that would otherwise go at <paramref name="freeFlowSpeed"/> can go along a segment,
    /// in metres per second: that speed, or the segment's limit if that is lower (decision 0022).
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The speed isn't a finite number above zero.</exception>
    public double SpeedOn(SegmentId id, double freeFlowSpeed)
    {
        SpeedLimits.RequireSpeed(freeFlowSpeed, nameof(freeFlowSpeed));
        return SpeedLimitOf(id) is { } limit ? Math.Min(freeFlowSpeed, limit) : freeFlowSpeed;
    }

    /// <summary>The traffic signals on a node, or <see langword="null"/> if there are none.</summary>
    public TrafficSignal? SignalAt(NodeId id) => _signals.GetValueOrDefault(id);

    /// <summary>
    /// Puts traffic signals on a node, or with <see langword="null"/> takes them away. They only work while
    /// the node is a junction (<see cref="Junction.MinArms"/> road ends or more).
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such node.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The green time, left-turn time or offset is out of range.</exception>
    public void SetSignal(NodeId id, TrafficSignal? signal)
    {
        GetNode(id);
        if (signal is null)
        {
            _signals.Remove(id);
            ForgetLeftCalls(id);
            return;
        }

        if (!(signal.GreenSeconds >= TrafficSignal.MinGreenSeconds && signal.GreenSeconds <= TrafficSignal.MaxGreenSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(signal), $"The green time must be from {TrafficSignal.MinGreenSeconds} to {TrafficSignal.MaxGreenSeconds} seconds.");
        }

        if (signal.LeftSeconds != 0
            && !(signal.LeftSeconds >= TrafficSignal.MinLeftSeconds && signal.LeftSeconds <= TrafficSignal.MaxLeftSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(signal),
                $"The left-turn time must be 0, or from {TrafficSignal.MinLeftSeconds} to {TrafficSignal.MaxLeftSeconds} seconds.");
        }

        if (!(double.IsFinite(signal.OffsetSeconds) && signal.OffsetSeconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(signal), "The offset must be a finite number of seconds, 0 or more.");
        }

        if (SignalAt(id) != signal)
        {
            ForgetLeftCalls(id);
        }

        _signals[id] = signal;
    }

    /// <summary>The marked crossing on a node, or <see langword="null"/> if there is none.</summary>
    public Crossing? CrossingAt(NodeId id) => _crossings.GetValueOrDefault(id);

    /// <summary>
    /// Marks a crossing on a node, or with <see langword="null"/> takes the marking away (decision 0049). It only
    /// works where two or more roads meet.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such node.</exception>
    public void SetCrossing(NodeId id, Crossing? crossing)
    {
        GetNode(id);
        if (crossing == CrossingAt(id))
        {
            return;
        }

        if (crossing is null)
        {
            _crossings.Remove(id);
        }
        else
        {
            _crossings[id] = crossing;
        }

        Version++;
    }

    /// <summary>The nodes with marked crossings, in no particular order.</summary>
    internal IEnumerable<(NodeId Node, Crossing Crossing)> MarkedCrossings => _crossings.Select(pair => (pair.Key, pair.Value));

    /// <summary>
    /// The road (not footpath) nearest a point in plan, no farther than <paramref name="reach"/> metres, and how far
    /// along it in plan the nearest place is.
    /// </summary>
    public bool TryFindRoadNear(Point3 near, double reach, [NotNullWhen(true)] out RoadSegment? road, out double along, TravelModes modes = TravelModes.Car)
    {
        road = null;
        along = 0;
        double nearest = reach * reach;
        foreach (RoadSegment segment in _segments.Values.Where(s => (s.Access & modes) != 0).OrderBy(s => s.Id.Value))
        {
            (double there, double squared) = Polyline.Nearest(PolylineOf(segment.Id), near, reverse: false);
            if (squared <= nearest && (road is null || squared < nearest))
            {
                (road, along, nearest) = (segment, there, squared);
            }
        }

        return road is not null;
    }

    /// <summary>
    /// Splits a segment in two at the place on it nearest a point, with a new node there. Nothing about the road
    /// moves or changes otherwise.
    /// </summary>
    /// <returns>The new node, or the end node already at that place.</returns>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public RoadNode SplitAt(SegmentId id, Point3 near)
    {
        RoadSegment segment = GetSegment(id);
        SegmentGeometry geometry = _geometry[id];
        IReadOnlyList<Point3> line = geometry.Polyline;
        double[] distances = geometry.PlanDistances;
        double best = 0, nearest = double.PositiveInfinity;
        for (int i = 1; i < line.Count; i++)
        {
            double dx = line[i].X - line[i - 1].X, dy = line[i].Y - line[i - 1].Y;
            double square = (dx * dx) + (dy * dy);
            double t = square > 0 ? Math.Clamp((((near.X - line[i - 1].X) * dx) + ((near.Y - line[i - 1].Y) * dy)) / square, 0, 1) : 0;
            double x = line[i - 1].X + (dx * t) - near.X, y = line[i - 1].Y + (dy * t) - near.Y;
            if ((x * x) + (y * y) < nearest)
            {
                nearest = (x * x) + (y * y);
                best = distances[i - 1] + (Math.Sqrt(square) * t);
            }
        }

        if (best <= SnapDistance)
        {
            return _nodes[segment.Start];
        }

        if (best >= distances[^1] - SnapDistance)
        {
            return _nodes[segment.End];
        }

        var newNodes = new List<RoadNode>();
        RoadNode node = PlanNode(PointAt(line, distances, best), newNodes);
        List<Piece> pieces = PlanPieces(segment.Start, segment.End, line, distances, [new Cut(best, node.Id)], newNodes,
            segment.SpeedLimit, segment.LanesForward, segment.LanesBackward, segment.Kind, segment.Pavements, segment.HasTram);
        node = AddNode(node.Position);
        ReplaceWithPieces(id, pieces);
        return node;
    }

    private List<RoadSegment> ReplaceWithPieces(SegmentId id, List<Piece> pieces)
    {
        // The arrows belong to the ends of the road, so they go to the first and last pieces.
        _arrows.TryGetValue(new JunctionArm(id, true), out TurnArrows[]? atStart);
        _arrows.TryGetValue(new JunctionArm(id, false), out TurnArrows[]? atEnd);
        RemoveSegment(id);
        List<RoadSegment> added = AddPieces(pieces);
        if (atStart is not null)
        {
            _arrows[new JunctionArm(added[0].Id, true)] = atStart;
        }

        if (atEnd is not null)
        {
            _arrows[new JunctionArm(added[^1].Id, false)] = atEnd;
        }

        _splits.Add(id, [.. added.Select(segment => new SplitPiece(segment.Id, segment.Start, segment.End, LengthOf(segment.Id)))]);
        return added;
    }

    /// <summary>The nodes with traffic signals, in no particular order.</summary>
    internal IEnumerable<(NodeId Node, TrafficSignal Signal)> Signals => _signals.Select(pair => (pair.Key, pair.Value));

    internal IReadOnlySet<JunctionArm>? LeftCall(NodeId node, LeftStage stage) =>
        _leftCalls.TryGetValue((node, stage.Phase), out var call) && call.Cycle == stage.Cycle ? call.Arms : null;

    internal void SetLeftCall(NodeId node, LeftStage stage, HashSet<JunctionArm> arms) =>
        _leftCalls[(node, stage.Phase)] = (stage.Cycle, arms);

    private void ForgetLeftCalls(NodeId node)
    {
        foreach ((NodeId Node, int Phase) key in _leftCalls.Keys.Where(key => key.Node == node).ToList())
        {
            _leftCalls.Remove(key);
        }
    }

    /// <summary>
    /// Sets the number of lanes each way on a segment (decision 0037), without checking buildings: use
    /// <see cref="World.SetLanes"/> for that. Turn arrows set for a direction whose number of lanes changes go back
    /// to automatic.
    /// </summary>
    /// <param name="id">The segment.</param>
    /// <param name="forward">The lanes from the start node to the end node, 0 or more.</param>
    /// <param name="backward">The lanes from the end node to the start node, 0 or more. No lanes one way makes the
    /// road one-way (decision 0067); it needs a lane one way at least.</param>
    /// <returns>The segment, as it is now.</returns>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of lanes is below 0, or both are 0.</exception>
    public RoadSegment SetLanes(SegmentId id, int forward, int backward)
    {
        RoadSegment segment = GetSegment(id);
        RequireRoad(segment);
        if (segment.Kind == RoadKind.Tramway)
        {
            throw new InvalidOperationException($"{segment.Id} is a tramway, which has one track each way.");
        }

        RequireLanes(forward, backward);
        if (segment.LanesForward == forward && segment.LanesBackward == backward)
        {
            return segment;
        }

        if (segment.LanesForward != forward)
        {
            _arrows.Remove(new JunctionArm(id, false));
        }

        if (segment.LanesBackward != backward)
        {
            _arrows.Remove(new JunctionArm(id, true));
        }

        if (forward > 1 || backward > 1)
        {
            _wide.Add(id);
        }
        else
        {
            _wide.Remove(id);
        }

        var changed = segment with { LanesForward = forward, LanesBackward = backward };
        _oneWays += (changed.IsOneWay ? 1 : 0) - (segment.IsOneWay ? 1 : 0);

        // Where a direction opens or closes, routes are chosen again, as for a new speed limit (decision 0028).
        if ((segment.LanesForward == 0) != (forward == 0) || (segment.LanesBackward == 0) != (backward == 0))
        {
            SpeedLimitVersion++;
        }

        Version++;
        return _segments[id] = changed;
    }

    /// <summary>
    /// The number of lanes arriving at a segment's end: the forward lanes at its end node, or the backward lanes at
    /// its start node.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public int LanesInto(JunctionArm arm)
    {
        RoadSegment segment = GetSegment(arm.Segment);
        return arm.AtStart ? segment.LanesBackward : segment.LanesForward;
    }

    /// <summary>
    /// Sets the turn arrows of the lanes arriving at a segment's end (decision 0037), lane 0 first, or with
    /// <see langword="null"/> makes them automatic again. The arrows needn't match the roads there.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    /// <exception cref="ArgumentException">
    /// The number of entries isn't the number of lanes into that end, or one has no arrow or an unknown one.
    /// </exception>
    public void SetTurnArrows(JunctionArm arm, IReadOnlyList<TurnArrows>? arrows)
    {
        RequireRoad(GetSegment(arm.Segment));
        int lanes = LanesInto(arm);
        if (arrows is null)
        {
            if (_arrows.Remove(arm))
            {
                Version++;
            }

            return;
        }

        if (arrows.Count != lanes)
        {
            throw new ArgumentException($"{arm.Segment} has {lanes} lane(s) into that end, so give arrows for each of them.", nameof(arrows));
        }

        if (arrows.Any(lane => lane == TurnArrows.None || (lane & ~TurnArrows.All) != 0))
        {
            throw new ArgumentException("Every lane needs at least one of left, through and right.", nameof(arrows));
        }

        if (!_arrows.TryGetValue(arm, out TurnArrows[]? previous) || !previous.SequenceEqual(arrows))
        {
            _arrows[arm] = [.. arrows];
            Version++;
        }
    }

    /// <summary>The turn arrows set on a segment's end, or <see langword="null"/> if they are automatic.</summary>
    public IReadOnlyList<TurnArrows>? TurnArrowsSetAt(JunctionArm arm) =>
        _arrows.TryGetValue(arm, out TurnArrows[]? arrows) ? Array.AsReadOnly(arrows) : null;

    /// <summary>
    /// The turn arrows of each lane arriving at a segment's end, lane 0 first: those set, or else the automatic
    /// ones for the roads there now (decision 0037). At a node that isn't a junction every lane has them all.
    /// </summary>
    /// <remarks>For many arms of one junction, ask a <see cref="Junction"/> once instead.</remarks>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    public IReadOnlyList<TurnArrows> TurnArrowsAt(JunctionArm arm)
    {
        RoadSegment segment = GetSegment(arm.Segment);
        if (Junction.At(this, arm.AtStart ? segment.Start : segment.End) is { } junction)
        {
            return junction.ArrowsAt(arm);
        }

        return TurnArrowsSetAt(arm) ?? [.. Enumerable.Repeat(TurnArrows.All, LanesInto(arm))];
    }

    /// <summary>Sets which sides of a road have a pavement (decision 0049).</summary>
    /// <returns>The segment, as it is now.</returns>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">That isn't a choice of sides.</exception>
    /// <exception cref="InvalidOperationException">The segment is a footpath.</exception>
    public RoadSegment SetPavements(SegmentId id, Pavements pavements)
    {
        RoadSegment segment = GetSegment(id);
        RequireRoad(segment);
        if ((pavements & ~Pavements.Both) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pavements));
        }

        if (segment.Pavements == pavements)
        {
            return segment;
        }

        Version++;
        return _segments[id] = segment with { Pavements = pavements };
    }

    /// <summary>
    /// Lays tram track in a road, or takes it up. Lines that no longer have a way are suspended.
    /// </summary>
    /// <returns>The segment, as it is now.</returns>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    /// <exception cref="InvalidOperationException">The segment is a footpath or a tramway.</exception>
    public RoadSegment SetTram(SegmentId id, bool track)
    {
        RoadSegment segment = GetSegment(id);
        if (segment.Kind == RoadKind.Rail)
        {
            throw new InvalidOperationException($"{segment.Id} is a railway, which can't have tram track.");
        }

        if (segment.Kind != RoadKind.Road)
        {
            throw new InvalidOperationException(segment.Kind == RoadKind.Tramway
                ? $"{segment.Id} is a tramway, which is all track; remove it instead."
                : $"{segment.Id} is a footpath, which can't have tram track.");
        }

        if (segment.HasTram == track)
        {
            return segment;
        }

        double length = LengthOf(id);
        if (track && TrackZonesOn(id).SelectMany(zone => zone.Crossings).Any(crossing =>
            Math.Min(crossing.RoadAlong, length - crossing.RoadAlong) < LevelCrossing.TramClearance - SnapDistance))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"{segment.Id} crosses a railway on the level, and trams need {LevelCrossing.TramClearance:0} m of track each side of it, clear of ends and junctions."));
        }

        Version++;
        return _segments[id] = segment with { HasTram = track };
    }

    private static void RequireRoad(RoadSegment segment)
    {
        if (segment.Kind == RoadKind.Footpath)
        {
            throw new InvalidOperationException($"{segment.Id} is a footpath, which has no lanes, limit or pavements to set.");
        }

        if (segment.Kind == RoadKind.Rail)
        {
            throw new InvalidOperationException($"{segment.Id} is a railway, which has one track each way and no limit or pavements to set.");
        }
    }

    // No lanes one way makes a one-way road (decision 0067).
    private static void RequireLanes(int forward, int backward)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(forward);
        ArgumentOutOfRangeException.ThrowIfNegative(backward);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(forward, RoadSegment.MaxLanes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(backward, RoadSegment.MaxLanes);
        if (forward == 0 && backward == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(forward), "A road needs a lane one way at least.");
        }
    }

    /// <summary>
    /// Sets or clears a segment's speed limit for vehicles (decision 0022). People on foot aren't limited.
    /// Splitting the segment later passes the limit on to every piece.
    /// </summary>
    /// <param name="id">The segment.</param>
    /// <param name="metresPerSecond">The limit in metres per second, finite and above zero, or <see langword="null"/> to clear it.</param>
    /// <returns>The segment, as it is now.</returns>
    /// <exception cref="KeyNotFoundException">There is no such segment.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit isn't a finite number above zero.</exception>
    public RoadSegment SetSpeedLimit(SegmentId id, double? metresPerSecond)
    {
        RoadSegment segment = GetSegment(id);
        RequireRoad(segment);
        if (metresPerSecond is { } limit)
        {
            SpeedLimits.RequireSpeed(limit, nameof(metresPerSecond));
        }

        // Segments are immutable records, so the stored one is replaced. Everything else keys on the ID.
        if (segment.SpeedLimit != metresPerSecond)
        {
            Version++;
            SpeedLimitVersion++;
        }

        return _segments[id] = segment with { SpeedLimit = metresPerSecond };
    }

    /// <summary>Every place where existing segments meet the new road at the same height.</summary>
    private List<Meeting> FindMeetings(IReadOnlyList<Point3> road, double[] roadDistances)
    {
        // The index only narrows down which segments to test. Each candidate is still tested in full,
        // in ID order, so the result is the same as testing every segment.
        IEnumerable<SegmentId> candidates = _segmentGrid?.Candidates(road) ?? (IEnumerable<SegmentId>)_segments.Keys;
        var meetings = new List<Meeting>();
        foreach (SegmentId id in candidates.OrderBy(id => id.Value))
        {
            SegmentGeometry geometry = _geometry[id];
            IReadOnlyList<Point3> other = geometry.Polyline;
            double[] otherDistances = geometry.PlanDistances;
            for (int i = 1; i < road.Count; i++)
            {
                for (int j = 1; j < other.Count; j++)
                {
                    PlanContact contact = PlanContact.Between(road[i - 1], road[i], other[j - 1], other[j], SnapDistance);
                    if (contact.Kind == PlanContactKind.None)
                    {
                        continue;
                    }

                    Point3 onRoad = Lerp(road[i - 1], road[i], contact.T);
                    Point3 onOther = Lerp(other[j - 1], other[j], contact.U);
                    if (Math.Abs(onRoad.Z - onOther.Z) > MeetingHeightTolerance)
                    {
                        continue;
                    }

                    if (contact.Kind == PlanContactKind.Overlap)
                    {
                        throw new ArgumentException(
                            $"The road would run along {id} at the same height near {onRoad}. Roads can cross or meet, but not overlap.");
                    }

                    meetings.Add(new Meeting(
                        id,
                        Lerp(roadDistances[i - 1], roadDistances[i], contact.T),
                        Lerp(otherDistances[j - 1], otherDistances[j], contact.U),
                        otherDistances[^1],
                        onRoad,
                        onOther));
                }
            }
        }

        return meetings;
    }

    /// <summary>
    /// Every place where two pieces of the new road meet each other at the same height, other than
    /// where neighbouring pieces share a bend. Each is reported once, with the first visit as
    /// <see cref="Meeting.RoadDistance"/> and the second as <see cref="Meeting.OtherDistance"/>.
    /// </summary>
    private static List<Meeting> FindSelfMeetings(IReadOnlyList<Point3> road, double[] distances)
    {
        const double reach = 4 * SnapDistance;
        var meetings = new List<Meeting>();
        for (int i = 1; i < road.Count; i++)
        {
            for (int k = i + 1; k < road.Count; k++)
            {
                // A quick test first, as most pieces are far apart.
                if (Math.Min(road[i - 1].X, road[i].X) > Math.Max(road[k - 1].X, road[k].X) + reach
                    || Math.Max(road[i - 1].X, road[i].X) < Math.Min(road[k - 1].X, road[k].X) - reach
                    || Math.Min(road[i - 1].Y, road[i].Y) > Math.Max(road[k - 1].Y, road[k].Y) + reach
                    || Math.Max(road[i - 1].Y, road[i].Y) < Math.Min(road[k - 1].Y, road[k].Y) - reach)
                {
                    continue;
                }

                PlanContact contact = PlanContact.Between(road[i - 1], road[i], road[k - 1], road[k], SnapDistance);
                if (contact.Kind == PlanContactKind.None)
                {
                    continue;
                }

                Point3 onFirst = Lerp(road[i - 1], road[i], contact.T);
                Point3 onSecond = Lerp(road[k - 1], road[k], contact.U);
                if (Math.Abs(onFirst.Z - onSecond.Z) > MeetingHeightTolerance)
                {
                    continue;
                }

                if (contact.Kind == PlanContactKind.Overlap)
                {
                    throw new ArgumentException(
                        $"The road would run along itself at the same height near {onFirst}. Roads can cross or meet, but not overlap.");
                }

                if (k == i + 1)
                {
                    // Neighbouring pieces meet at their shared bend, which isn't a crossing.
                    continue;
                }

                meetings.Add(new Meeting(
                    null,
                    Lerp(distances[i - 1], distances[i], contact.T),
                    Lerp(distances[k - 1], distances[k], contact.U),
                    distances[^1],
                    onFirst,
                    onSecond));
            }
        }

        return meetings;
    }

    /// <summary>The node of a cut already made at either place of a meeting along the road, if there is one.</summary>
    private static NodeId? CutNodeNear(List<Cut> cuts, Meeting meeting)
    {
        if (meeting.Other is not null)
        {
            return null;
        }

        foreach (Cut cut in cuts)
        {
            if (Math.Abs(cut.Distance - meeting.RoadDistance) <= SameNodeCutGap
                || Math.Abs(cut.Distance - meeting.OtherDistance) <= SameNodeCutGap)
            {
                return cut.Node;
            }
        }

        return null;
    }

    /// <summary>
    /// The node for a meeting away from any road's end: one the road already uses in that place, one
    /// with no roads that stands there, or else a new one, planned but not yet added. A new node takes the height of the road already there
    /// (decision 0025), or halfway between the two visits of a road that meets itself.
    /// </summary>
    private NodeId NodeAt(Meeting meeting, List<RoadNode> used, List<RoadNode> newNodes)
    {
        foreach (RoadNode node in used)
        {
            if (AreSamePlace(node.Position, meeting.OnRoad))
            {
                if (meeting.Other is not null && Math.Abs(node.Position.Z - meeting.OnOther.Z) > MeetingHeightTolerance)
                {
                    throw new ArgumentException(
                        $"The road would join roads more than {MeetingHeightTolerance} m apart in height near {meeting.OnRoad}.");
                }

                return node.Id;
            }
        }

        double height = meeting.Other is null ? (meeting.OnRoad.Z + meeting.OnOther.Z) / 2 : meeting.OnOther.Z;

        // A node with no roads that already stands there becomes the junction, so there aren't two in one place.
        if (TryFindNode(meeting.OnRoad with { Z = height }, out RoadNode? lone) && _segmentsAtNode[lone.Id].Count == 0)
        {
            used.Add(lone);
            return lone.Id;
        }

        RoadNode planned = PlanNode(meeting.OnRoad with { Z = height }, newNodes);
        used.Add(planned);
        return planned.Id;
    }

    /// <summary>A node that will be added, with the ID <see cref="AddNode"/> will give it.</summary>
    private RoadNode PlanNode(Point3 position, List<RoadNode> newNodes)
    {
        var node = new RoadNode(new NodeId(_nextNodeId + newNodes.Count), position);
        newNodes.Add(node);
        return node;
    }

    /// <summary>
    /// The pieces of a polyline between its end nodes and the cuts, in order. Every piece gets the
    /// speed limit and lanes given, which are those of the segment being split or of the new road
    /// (decisions 0022 and 0037).
    /// </summary>
    private List<Piece> PlanPieces(
        NodeId start, NodeId end, IReadOnlyList<Point3> polyline, double[] distances, List<Cut> cuts, List<RoadNode> newNodes,
        double? speedLimit, int lanesForward, int lanesBackward, RoadKind kind, Pavements pavements, bool hasTram = false)
    {
        List<Cut> stops = [new Cut(0, start), .. cuts, new Cut(distances[^1], end)];
        var pieces = new List<Piece>();
        for (int k = 1; k < stops.Count; k++)
        {
            Cut from = stops[k - 1], to = stops[k];
            if (from.Node != to.Node)
            {
                pieces.Add(PlanPiece(from, to));
                continue;
            }

            if (to.Distance - from.Distance <= SnapDistance)
            {
                continue;
            }

            // A loop back to the same node. Segments join two different nodes, so cut it halfway round.
            double middle = (from.Distance + to.Distance) / 2;
            var half = new Cut(middle, PlanNode(PointAt(polyline, distances, middle), newNodes).Id);
            pieces.Add(PlanPiece(from, half));
            pieces.Add(PlanPiece(half, to));
        }

        return pieces;

        Piece PlanPiece(Cut from, Cut to)
        {
            var points = new List<Point3> { PositionOf(from.Node) };
            for (int v = 1; v < polyline.Count - 1; v++)
            {
                if (distances[v] > from.Distance + SnapDistance && distances[v] < to.Distance - SnapDistance)
                {
                    points.Add(polyline[v]);
                }
            }

            points.Add(PositionOf(to.Node));
            return new Piece(
                from.Node, to.Node, points, speedLimit, lanesForward, lanesBackward, IsBentAt(from) || IsBentAt(to), kind, pavements, hasTram);
        }

        // The polyline's own ends are at its end nodes already. Only a cut can move it.
        bool IsBentAt(Cut cut) =>
            cut.Distance > 0 && cut.Distance < distances[^1]
            && Math.Abs(PositionOf(cut.Node).Z - PointAt(polyline, distances, cut.Distance).Z) > 1e-9;

        Point3 PositionOf(NodeId id) =>
            id.Value >= _nextNodeId ? newNodes[id.Value - _nextNodeId].Position : _nodes[id].Position;
    }

    /// <summary>The cuts away from both ends, in order along the polyline, one per place.</summary>
    private static List<Cut> InnerCuts(List<Cut> cuts, double length)
    {
        var inner = new List<Cut>();
        foreach (Cut cut in cuts.Where(cut => cut.Distance > SnapDistance && cut.Distance < length - SnapDistance).OrderBy(cut => cut.Distance))
        {
            if (inner.Count > 0)
            {
                double gap = cut.Distance - inner[^1].Distance;
                if (gap <= SnapDistance || (inner[^1].Node == cut.Node && gap <= SameNodeCutGap))
                {
                    continue;
                }
            }

            inner.Add(cut);
        }

        return inner;
    }

    private static NodeId? EndNear(double distance, double length, NodeId start, NodeId end) =>
        distance <= SnapDistance ? start : distance >= length - SnapDistance ? end : null;

    private static bool AreSamePlace(Point3 a, Point3 b) =>
        PlanDistance(a, b) <= SnapDistance && Math.Abs(a.Z - b.Z) <= MeetingHeightTolerance;

    private static double PlanDistance(Point3 a, Point3 b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static ArgumentException SamePlace(NodeId a, NodeId b, Point3 where) =>
        new($"Nodes {a} and {b} are at the same place, near {where}, and the road would join both. Use one node for both.");

    /// <summary>The point at a distance in plan along a polyline, with z interpolated.</summary>
    private static Point3 PointAt(IReadOnlyList<Point3> polyline, double[] distances, double distance)
    {
        int v = 1;
        while (v < polyline.Count - 1 && distances[v] < distance)
        {
            v++;
        }

        double span = distances[v] - distances[v - 1];
        double t = span <= 0 ? 0 : Math.Clamp((distance - distances[v - 1]) / span, 0, 1);
        return Lerp(polyline[v - 1], polyline[v], t);
    }

    /// <summary>The distance in plan from the first point to each point of a polyline.</summary>
    private static double[] PlanDistances(IReadOnlyList<Point3> polyline)
    {
        var distances = new double[polyline.Count];
        for (int i = 1; i < polyline.Count; i++)
        {
            double dx = polyline[i].X - polyline[i - 1].X;
            double dy = polyline[i].Y - polyline[i - 1].Y;
            distances[i] = distances[i - 1] + Math.Sqrt((dx * dx) + (dy * dy));
        }

        return distances;
    }

    private static Point3 Lerp(Point3 a, Point3 b, double t) =>
        new(Lerp(a.X, b.X, t), Lerp(a.Y, b.Y, t), Lerp(a.Z, b.Z, t));

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    private void RequireEnds(NodeId start, NodeId end)
    {
        RequireNode(start, nameof(start));
        RequireNode(end, nameof(end));
        if (start == end)
        {
            throw new ArgumentException($"A segment must join two different nodes, but both ends are {start}.", nameof(end));
        }
    }

    private void RequireNode(NodeId id, string parameterName)
    {
        if (!_nodes.ContainsKey(id))
        {
            throw new ArgumentException($"There is no node {id}.", parameterName);
        }
    }

    /// <summary>A segment's polyline and the distance in plan to each of its points. Kept, as segments never change.</summary>
    private sealed record SegmentGeometry(IReadOnlyList<Point3> Polyline, double[] PlanDistances);

    /// <summary>
    /// Where the new road meets an existing segment, or itself if <paramref name="Other"/> is null,
    /// measured in plan along both. For itself the "other" is the road's later visit.
    /// </summary>
    private readonly record struct Meeting(
        SegmentId? Other, double RoadDistance, double OtherDistance, double OtherLength, Point3 OnRoad, Point3 OnOther);

    /// <summary>
    /// A segment to add. It's <paramref name="Bent"/> if an end is at another height than the road it
    /// was cut from had there.
    /// </summary>
    private sealed record Piece(
        NodeId Start, NodeId End, IReadOnlyList<Point3> Polyline, double? SpeedLimit, int LanesForward, int LanesBackward, bool Bent,
        RoadKind Kind, Pavements Pavements, bool HasTram);

    /// <summary>A place to split a polyline, and the node to split it at.</summary>
    private readonly record struct Cut(double Distance, NodeId Node);
}
