using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A road end at a node.</summary>
/// <param name="Segment">The segment.</param>
/// <param name="AtStart">Whether the node is the segment's start.</param>
/// <param name="Outward">The segment's polyline, starting at the node.</param>
/// <param name="Setback">How far from the node the road stops and the junction's surface takes over.</param>
/// <param name="Level">The level of the road where it meets the node.</param>
public sealed record RoadArm(int Segment, bool AtStart, PolylinePath Outward, double Setback, RoadLevelKind Level)
{
    /// <summary>The lanes coming into the node, which are left of <see cref="Outward"/>.</summary>
    public int LanesIn { get; init; } = 1;

    /// <summary>The lanes leaving the node, which are right of <see cref="Outward"/>.</summary>
    public int LanesOut { get; init; } = 1;

    /// <summary>Whether there is a pavement on the left of <see cref="Outward"/>.</summary>
    public bool PavementLeft { get; init; }

    /// <summary>Whether there is one on its right.</summary>
    public bool PavementRight { get; init; }

    /// <summary>Where the simulation stops vehicles coming in, or 0 if it leaves that to the renderer.</summary>
    public double StopDistance { get; init; }

    /// <summary>
    /// How far from the node the stop line is painted and the lane arrows end: where the simulation says, else
    /// where the road's own surface ends, and no nearer than vehicles stop at a narrow junction.
    /// </summary>
    public double StopLineAt => StopDistance > 0 ? StopDistance : Math.Max(Setback, RoadDimensions.StopDistance);

    /// <summary>The width of the asphalt left of <see cref="Outward"/>.</summary>
    public double LeftWidth => RoadDimensions.HalfWidthFor(LanesIn);

    /// <summary>The width of the asphalt right of <see cref="Outward"/>.</summary>
    public double RightWidth => RoadDimensions.HalfWidthFor(LanesOut);

    /// <summary>The direction the road leaves the node, as a heading.</summary>
    public double Heading => Outward.At(Math.Max(Setback, 0.5)).Heading;
}

/// <summary>The surface at a node, where its roads meet, bend or end.</summary>
/// <param name="Node">The node's ID.</param>
/// <param name="Position">The node's position.</param>
/// <param name="Arms">The road ends, counter-clockwise from east.</param>
/// <param name="Level">Bridge if any arm is one, tunnel if all are, else ground.</param>
/// <param name="Boundary">The outline, counter-clockwise, star-shaped about the node.</param>
/// <param name="Edges">The parts of the outline that aren't road mouths, which get kerbs, counter-clockwise.</param>
public sealed record RoadJunction(
    int Node, Position Position, IReadOnlyList<RoadArm> Arms, RoadLevelKind Level,
    IReadOnlyList<Position> Boundary, IReadOnlyList<IReadOnlyList<Position>> Edges);

/// <summary>A place where a road goes into a tunnel.</summary>
/// <param name="Position">The mouth, at the road's height.</param>
/// <param name="Heading">The direction into the tunnel.</param>
public readonly record struct TunnelPortal(Position Position, double Heading)
{
    private readonly int _lanesLeft;
    private readonly int _lanesRight;

    /// <summary>The lanes left of the way in.</summary>
    public int LanesLeft
    {
        get => Math.Max(_lanesLeft, 1);
        init => _lanesLeft = value;
    }

    /// <summary>The lanes right of the way in.</summary>
    public int LanesRight
    {
        get => Math.Max(_lanesRight, 1);
        init => _lanesRight = value;
    }
}

/// <summary>How the roads of a snapshot are divided into stretches between junctions, and the junctions.</summary>
public sealed class RoadLayout
{
    private const double CornerRounding = 0.5;
    private const double MaxSetback = 40;
    private const int CornerPieces = 6;

    // How long a change of width takes on each side of its node, and next to a sharper road, for each metre.
    private const double TaperRate = 2.5;
    private const double MeetRate = 3;

    private readonly Dictionary<(int Segment, bool AtStart), double> _setbacks = [];
    private readonly Dictionary<(int Segment, bool AtStart), double> _stopLines = [];

    public RoadLayout(RoadsSnapshot roads)
    {
        ArgumentNullException.ThrowIfNull(roads);

        Segments = roads.Segments;
        var ends = new Dictionary<int, List<RoadArm>>();
        foreach (RoadSegmentSnapshot segment in roads.Segments)
        {
            if (segment.Points.Count < 2)
            {
                continue;
            }

            var path = new PolylinePath(segment.Points);
            if (path.Length <= 0)
            {
                continue;
            }

            Paths[segment.Id] = path;
            if (segment.Kind is RoadKindSnapshot.Footpath or RoadKindSnapshot.Rail)
            {
                continue; // It is no part of a junction.
            }

            bool pavementLeft = segment.Pavements.HasFlag(PavementsSnapshot.Left);
            bool pavementRight = segment.Pavements.HasFlag(PavementsSnapshot.Right);
            RoadLevelKind first = segment.Stretches.Count > 0 ? segment.Stretches[0].Level : RoadLevelKind.Ground;
            RoadLevelKind last = segment.Stretches.Count > 0 ? segment.Stretches[^1].Level : RoadLevelKind.Ground;
            int forward = Math.Max(segment.LanesForward, 1), backward = Math.Max(segment.LanesBackward, 1);
            Add(segment.Start, new RoadArm(segment.Id, true, path, 0, first)
            {
                LanesIn = backward,
                LanesOut = forward,
                PavementLeft = pavementLeft,
                PavementRight = pavementRight,
                StopDistance = segment.StopAtStart,
            });
            Add(segment.End, new RoadArm(segment.Id, false, new PolylinePath([.. segment.Points.Reverse()]), 0, last)
            {
                LanesIn = forward,
                LanesOut = backward,
                PavementLeft = pavementRight,
                PavementRight = pavementLeft,
                StopDistance = segment.StopAtEnd,
            });
        }

        Junctions = [.. roads.Nodes.Where(node => ends.ContainsKey(node.Id)).Select(node => Build(node, ends[node.Id]))];
        CutBackFootpaths(ends);
        Portals = FindPortals();

        void Add(int node, RoadArm arm)
        {
            if (!ends.TryGetValue(node, out List<RoadArm>? list))
            {
                ends[node] = list = [];
            }

            list.Add(arm);
        }
    }

    public IReadOnlyList<RoadSegmentSnapshot> Segments { get; }

    /// <summary>The path of each segment that has any length, by ID.</summary>
    public Dictionary<int, PolylinePath> Paths { get; } = [];

    public IReadOnlyList<RoadJunction> Junctions { get; }

    public IReadOnlyList<TunnelPortal> Portals { get; }

    public double Setback(int segment, bool atStart) => _setbacks.GetValueOrDefault((segment, atStart));

    /// <summary>How far from a segment's end its stop line is (see <see cref="RoadArm.StopLineAt"/>).</summary>
    public double StopLineAt(int segment, bool atStart) =>
        _stopLines.GetValueOrDefault((segment, atStart), RoadDimensions.StopDistance);

    /// <summary>
    /// The parts of a segment between its junctions, one for each level, as distances from its start.
    /// </summary>
    public IEnumerable<(RoadLevelKind Level, double From, double To)> Spans(RoadSegmentSnapshot segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (!Paths.TryGetValue(segment.Id, out PolylinePath? path))
        {
            yield break;
        }

        double low = Setback(segment.Id, true), high = path.Length - Setback(segment.Id, false);
        double along = 0;
        foreach (RoadStretchSnapshot stretch in segment.Stretches)
        {
            double length = stretch.Points.Count < 2 ? 0 : new PolylinePath(stretch.Points).Length;
            double from = Math.Max(along, low), to = Math.Min(along + length, high);
            along += length;
            if (to - from > 0.01)
            {
                yield return (stretch.Level, from, to);
            }
        }
    }

    private RoadJunction Build(RoadNodeSnapshot node, List<RoadArm> arms)
    {
        arms.Sort((a, b) => Angle(a).CompareTo(Angle(b)));
        var setbacks = new double[arms.Count];
        // Very wide roads need more room than the usual limit.
        double widest = arms.Max(arm => Math.Max(arm.LeftWidth, arm.RightWidth));
        double maxSetback = Math.Max(MaxSetback, (2 * widest) + 4);
        for (int i = 0; i < arms.Count && arms.Count > 1; i++)
        {
            int j = (i + 1) % arms.Count;
            double turn = Turn(Angle(arms[i]), Angle(arms[j]));
            if (turn < Math.PI * 0.97)
            {
                // Where the facing edges of the two roads meet; rounding fades out as they get near a straight line.
                double mine = arms[i].LeftWidth, theirs = arms[j].RightWidth;
                double angle = Math.Max(turn, 0.1);
                double limit = ((mine + theirs) / 2 / Math.Tan(angle / 2)) + (MeetRate * Math.Abs(mine - theirs));
                double rounding = CornerRounding * Math.Clamp((Math.PI - turn) / (Math.PI / 2), 0, 1);
                setbacks[i] = Math.Max(setbacks[i], Math.Min(Meet(mine, theirs, angle), limit) + rounding);
                setbacks[j] = Math.Max(setbacks[j], Math.Min(Meet(theirs, mine, angle), limit) + rounding);
            }
        }

        // Where one road carries on as a wider or narrower one, its edges slant from one width to the other.
        double change = arms.Count == 2
            ? Math.Max(Math.Abs(arms[0].LeftWidth - arms[1].RightWidth), Math.Abs(arms[1].LeftWidth - arms[0].RightWidth))
            : 0;
        for (int i = 0; i < arms.Count; i++)
        {
            setbacks[i] = Math.Max(setbacks[i], TaperRate * change);
            double setback = Math.Min(Math.Min(setbacks[i], maxSetback), arms[i].Outward.Length * 0.49);
            arms[i] = arms[i] with { Setback = setback };
            _setbacks[(arms[i].Segment, arms[i].AtStart)] = setback;
            _stopLines[(arms[i].Segment, arms[i].AtStart)] = arms[i].StopLineAt;
        }

        RoadLevelKind level = arms.Any(a => a.Level == RoadLevelKind.Bridge) ? RoadLevelKind.Bridge
            : arms.All(a => a.Level == RoadLevelKind.Tunnel) ? RoadLevelKind.Tunnel
            : RoadLevelKind.Ground;

        // The asphalt's two corners where each road meets the junction: right then left, seen going out.
        var mouths = arms.Select(arm =>
        {
            IReadOnlyList<Position> road = arm.Outward.Slice(arm.Setback, arm.Outward.Length);
            return (
                Right: Ribbons.Offset(road, -arm.RightWidth)[0],
                Left: Ribbons.Offset(road, arm.LeftWidth)[0]);
        }).ToList();

        var boundary = new List<Position>();
        var edges = new List<IReadOnlyList<Position>>();
        for (int i = 0; i < arms.Count; i++)
        {
            int j = (i + 1) % arms.Count;
            List<Position> edge = arms.Count == 1
                ? Cap(node.Position, arms[0])
                : change > 0 && Math.Abs(Turn(arms[i].Heading, arms[j].Heading) - Math.PI) < 0.35
                    ? [mouths[i].Left, mouths[j].Right]
                    : Turn(arms[i].Heading, arms[j].Heading) > Math.PI + 0.05
                        ? Outside(node.Position, mouths[i].Left, arms[i], mouths[j].Right, arms[j])
                        : Corner(mouths[i].Left, arms[i].Heading, mouths[j].Right, arms[j].Heading, maxSetback + 10);
            if (arms.Count == 1)
            {
                edge[0] = mouths[0].Left;
                edge[^1] = mouths[0].Right;
            }

            // The mouth, then the edge; the edge's end is the next mouth's right corner.
            boundary.Add(mouths[i].Right);
            boundary.AddRange(edge.SkipLast(1));

            edges.Add(edge);
        }

        return new RoadJunction(node.Id, node.Position, arms, level, boundary, edges);
    }

    // A footpath stops at the edge of the roads it runs into, and leaves their surface alone.
    private void CutBackFootpaths(Dictionary<int, List<RoadArm>> ends)
    {
        foreach (RoadSegmentSnapshot segment in Segments.Where(s => s.Kind == RoadKindSnapshot.Footpath))
        {
            if (!Paths.TryGetValue(segment.Id, out PolylinePath? path))
            {
                continue;
            }

            Cut(segment.Start, true);
            Cut(segment.End, false);

            void Cut(int node, bool atStart)
            {
                if (ends.TryGetValue(node, out List<RoadArm>? roads))
                {
                    double widest = roads.Max(arm => Math.Max(arm.LeftWidth, arm.RightWidth)) + RoadDimensions.KerbWidth;
                    _setbacks[(segment.Id, atStart)] = Math.Min(widest, path.Length * 0.49);
                }
            }
        }
    }

    // How far along a road its edge, this wide, crosses the edge of a road this far round from it.
    private static double Meet(double mine, double theirs, double angle) =>
        (theirs + (mine * Math.Cos(angle))) / Math.Sin(angle);

    // A rounded corner from one road's edge to the next's, curving towards where the two edges would meet.
    private static List<Position> Corner(Position from, double fromHeading, Position to, double toHeading, double limit)
    {
        // Both edges are followed back towards the node, against their road's heading.
        double ax = -Math.Cos(fromHeading), ay = -Math.Sin(fromHeading);
        double bx = -Math.Cos(toHeading), by = -Math.Sin(toHeading);
        double cross = (ax * by) - (ay * bx);
        double dx = to.X - from.X, dy = to.Y - from.Y;
        if (Math.Abs(cross) > 0.05)
        {
            double t = ((dx * by) - (dy * bx)) / cross, u = ((dx * ay) - (dy * ax)) / cross;
            if (t > 0 && u > 0 && t < limit && u < limit)
            {
                var control = new Position(from.X + (ax * t), from.Y + (ay * t), (from.Z + to.Z) / 2);
                return [.. Enumerable.Range(0, CornerPieces + 1).Select(k =>
                {
                    double s = (double)k / CornerPieces;
                    return PolylinePath.Lerp(PolylinePath.Lerp(from, control, s), PolylinePath.Lerp(control, to, s), s);
                })];
            }
        }

        return [from, to];
    }

    // The outer side where two roads are more than half a turn apart: back along one edge to the node, round it,
    // and out along the other.
    private static List<Position> Outside(Position centre, Position from, RoadArm first, Position to, RoadArm next)
    {
        double fromHeading = first.Heading, toHeading = next.Heading;
        double start = fromHeading + (Math.PI / 2);
        double span = Turn(fromHeading, toHeading) - Math.PI;
        int pieces = Math.Max(1, (int)Math.Ceiling(span / (Math.PI / 12)));
        return
        [
            from,
            .. Enumerable.Range(0, pieces + 1).Select(k => Around(
                centre, start + (span * k / pieces), Between(first.LeftWidth, next.RightWidth, (double)k / pieces))),
            to,
        ];
    }

    private static double Between(double from, double to, double share) => from + ((to - from) * share);

    private static Position Around(Position centre, double angle, double radius) =>
        new(centre.X + (radius * Math.Cos(angle)), centre.Y + (radius * Math.Sin(angle)), centre.Z);

    // The round end of a road that stops, from its left edge behind the node to its right edge.
    private static List<Position> Cap(Position centre, RoadArm arm) =>
        [.. Enumerable.Range(0, (CornerPieces * 2) + 1).Select(k =>
            Around(
                centre, arm.Heading + (Math.PI / 2) + (Math.PI * k / (CornerPieces * 2)),
                Between(arm.LeftWidth, arm.RightWidth, (double)k / (CornerPieces * 2))))];

    private List<TunnelPortal> FindPortals()
    {
        var portals = new List<TunnelPortal>();
        // A footpath gets no cutting.
        foreach (RoadSegmentSnapshot segment in Segments.Where(s => s.Kind != RoadKindSnapshot.Footpath))
        {
            for (int i = 1; i < segment.Stretches.Count; i++)
            {
                RoadStretchSnapshot before = segment.Stretches[i - 1], after = segment.Stretches[i];
                if ((before.Level == RoadLevelKind.Tunnel) != (after.Level == RoadLevelKind.Tunnel)
                    && after.Points.Count > 1 && before.Points.Count > 1)
                {
                    bool entering = after.Level == RoadLevelKind.Tunnel;
                    Position at = after.Points[0];
                    Position inside = entering ? after.Points[1] : before.Points[^2];
                    int forward = segment.LanesForward, backward = segment.LanesBackward;
                    portals.Add(new TunnelPortal(at, Math.Atan2(inside.Y - at.Y, inside.X - at.X))
                    {
                        LanesLeft = entering ? backward : forward,
                        LanesRight = entering ? forward : backward,
                    });
                }
            }
        }

        // A road can also go underground exactly at a node.
        foreach (RoadJunction junction in Junctions)
        {
            if (junction.Level != RoadLevelKind.Tunnel && junction.Arms.Any(a => a.Level == RoadLevelKind.Tunnel))
            {
                foreach (RoadArm arm in junction.Arms.Where(a => a.Level == RoadLevelKind.Tunnel))
                {
                    PathSample mouth = arm.Outward.At(arm.Setback);
                    portals.Add(new TunnelPortal(mouth.Position, mouth.Heading)
                    {
                        LanesLeft = arm.LanesIn,
                        LanesRight = arm.LanesOut,
                    });
                }
            }
        }

        return portals;
    }

    // The direction a road leaves its node, taken a few metres out so a short first piece doesn't decide it.
    private static double Angle(RoadArm arm)
    {
        Position from = arm.Outward.Points[0];
        Position to = arm.Outward.At(Math.Min(RoadDimensions.HalfWidth * 2, arm.Outward.Length)).Position;
        return Math.Atan2(to.Y - from.Y, to.X - from.X);
    }

    private static double Turn(double from, double to)
    {
        double turn = to - from;
        return turn <= 0 ? turn + (2 * Math.PI) : turn;
    }
}
