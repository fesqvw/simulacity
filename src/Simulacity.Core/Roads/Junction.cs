using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>
/// One end of a segment at a node: an arm of a junction.
/// </summary>
/// <param name="Segment">The segment.</param>
/// <param name="AtStart">Whether the node is the segment's start node rather than its end node.</param>
public readonly record struct JunctionArm(SegmentId Segment, bool AtStart);

/// <summary>
/// A way through a junction: in by one arm and out by another. <see langword="null"/> is the node itself,
/// for a vehicle that sets off there or ends its trip there.
/// </summary>
/// <param name="In">The arm come in by.</param>
/// <param name="Out">The arm left by.</param>
/// <param name="InLane">The lane of the arm come in by, 0 being the leftmost.</param>
/// <param name="OutLane">The lane of the arm left by, 0 being the leftmost.</param>
public readonly record struct Movement(JunctionArm? In, JunctionArm? Out, int InLane = 0, int OutLane = 0);

/// <summary>A left-turn stage of a junction's signals, in one turn of their cycle (decision 0042).</summary>
/// <param name="Phase">The phase it belongs to.</param>
/// <param name="Cycle">How many whole cycles had passed, offset left out, when it came round.</param>
public readonly record struct LeftStage(int Phase, long Cycle);

/// <summary>
/// The layout of a node where three or more road ends meet (decision 0031): which movements through it
/// cross, who gives way to whom, and which arms share a signal phase. It is worked out from the roads as
/// they are now, and doesn't follow later changes to them.
/// </summary>
/// <remarks>Traffic keeps to the right.</remarks>
public sealed class Junction
{
    /// <summary>The fewest arms that make a node a junction. Roads just continue through a node with two.</summary>
    public const int MinArms = 3;

    /// <summary>A road without a speed limit counts as this fast when deciding who gives way, in metres per second.</summary>
    public const double UnlimitedPrioritySpeed = 50 / 3.6;

    /// <summary>How far along an arm its direction is measured, in metres.</summary>
    private const double BearingDistance = 5;

    private static readonly double StraightTolerance = Math.PI / 4;

    // How the edges of the roads are measured for stop lines (decision 0040). The renderers draw the junction's
    // surface the same way: a test keeps the two alike.
    private const double EdgeBearingDistance = 2 * (RoadSegment.LaneWidth + RoadSegment.ShoulderWidth);
    private const double CornerRounding = 0.5;
    private const double MeetRate = 3;
    private const double MaxSetback = 40;
    private const double MaxSetbackShare = 0.49;

    // What a road to another junction keeps to queue on, in metres: stop lines move back only as far as leaves it.
    // Roads shorter than this also get no extra following distance round right turns (decision 0048).
    internal const double QueueRoom = 45;

    private static readonly Dictionary<JunctionArm, double> NoSetbacks = [];

    // How far from the node the other roads stop reaching onto each arm; empty where no road has a second lane.
    private readonly Dictionary<JunctionArm, double> _setbacks;

    // Sorted counter-clockwise by the direction each arm leaves the node in.
    private readonly List<(JunctionArm Arm, double Bearing, double Speed)> _arms;
    private readonly int[] _phase;

    // The lanes into and out of each arm, and the arrows set on the lanes into it, if any (decision 0037).
    private readonly Dictionary<JunctionArm, (int In, int Out, IReadOnlyList<TurnArrows>? Set)> _lanes;

    // Arms that are a short link to another signalled junction: they are never red (decision 0034).
    private readonly List<JunctionArm> _links;

    // Worked out when first asked for: only signals with a left-turn stage need them.
    private readonly Dictionary<JunctionArm, IReadOnlyList<TurnArrows>> _arrows = [];
    private bool[]? _leftPhases;

    // Where what the left-turn stages were called for is kept (decision 0042).
    private readonly RoadNetwork _roads;
    private readonly NodeId _node;

    private Junction(
        RoadNetwork roads,
        NodeId node,
        List<(JunctionArm Arm, double Bearing, double Speed)> arms,
        List<JunctionArm> links,
        Dictionary<JunctionArm, (int In, int Out, IReadOnlyList<TurnArrows>? Set)> lanes,
        Dictionary<JunctionArm, double> setbacks)
    {
        _roads = roads;
        _node = node;
        _setbacks = setbacks;
        _lanes = lanes;
        _arms = arms;
        _links = links;
        _phase = Phases(arms, out int count);
        PhaseCount = DropExitPhases(count);
    }

    /// <summary>The arms, counter-clockwise by the direction each leaves the node in.</summary>
    public IEnumerable<JunctionArm> Arms => _arms.Select(arm => arm.Arm);

    /// <summary>How many signal phases the arms fall into: arms about opposite each other share one.</summary>
    public int PhaseCount { get; }

    /// <summary>The junction at a node, or <see langword="null"/> if fewer than <see cref="MinArms"/> road ends meet there.</summary>
    public static Junction? At(RoadNetwork roads, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(roads);

        if (!roads.ContainsNode(node) || roads.RoadsAt(node).Count < MinArms)
        {
            return null;
        }

        var arms = new List<(JunctionArm Arm, double Bearing, double Speed)>();
        var links = new List<JunctionArm>();
        var lanes = new Dictionary<JunctionArm, (int In, int Out, IReadOnlyList<TurnArrows>? Set)>();
        bool signalled = roads.SignalAt(node) is not null;
        foreach (SegmentId id in roads.RoadsAt(node).Distinct())
        {
            RoadSegment segment = roads.GetSegment(id);
            foreach (bool atStart in (ReadOnlySpan<bool>)[true, false])
            {
                if ((atStart ? segment.Start : segment.End) != node)
                {
                    continue;
                }

                IReadOnlyList<Point3> points = roads.PolylineOf(id);
                double along = Math.Min(BearingDistance, roads.LengthOf(id));
                Point3 from = roads.GetNode(node).Position;
                Point3 to = Polyline.SampleAt(points, along, reverse: !atStart).Position;
                double bearing = Math.Atan2(to.Y - from.Y, to.X - from.X);
                arms.Add((new JunctionArm(id, atStart), bearing, segment.SpeedLimit ?? UnlimitedPrioritySpeed));
                lanes.Add(
                    new JunctionArm(id, atStart),
                    (atStart ? segment.LanesBackward : segment.LanesForward,
                        atStart ? segment.LanesForward : segment.LanesBackward,
                        roads.TurnArrowsSetAt(new JunctionArm(id, atStart))));

                NodeId other = atStart ? segment.End : segment.Start;
                if (signalled && other != node && roads.SignalAt(other) is not null
                    && roads.RoadsAt(other).Count >= MinArms && roads.LengthOf(id) < TrafficSignal.LinkLength)
                {
                    links.Add(new JunctionArm(id, atStart));
                }
            }
        }

        arms.Sort(static (a, b) =>
        {
            int byBearing = a.Bearing.CompareTo(b.Bearing);
            if (byBearing != 0)
            {
                return byBearing;
            }

            int bySegment = a.Arm.Segment.Value.CompareTo(b.Arm.Segment.Value);
            return bySegment != 0 ? bySegment : a.Arm.AtStart.CompareTo(b.Arm.AtStart);
        });

        bool wide = lanes.Values.Any(arm => arm.In > 1 || arm.Out > 1);
        return new Junction(
            roads, node, arms, links, lanes, roads.SetbacksAt(node, () => ClearCrossings(
                roads, node, wide ? Setbacks(roads, node, arms, lanes) : NoSetbacks)));
    }

    // Moves stop lines back behind the crossings (decision 0049), where every road of the junction is long enough
    // to take it and still keep its room to queue on. Where one isn't, none move: in a tight cluster of junctions a
    // longer box jams it, and moving some lines and not others does too.
    private static Dictionary<JunctionArm, double> ClearCrossings(
        RoadNetwork roads, NodeId node, Dictionary<JunctionArm, double> setbacks)
    {
        if (!Crossings.HasFootway(roads, node))
        {
            return setbacks;
        }

        var result = new Dictionary<JunctionArm, double>(setbacks);
        foreach ((JunctionArm arm, double at) in Crossings.AtJunction(roads, node))
        {
            double needed = at + Crossings.StopBefore;
            if (needed > MostSetback(roads, arm))
            {
                return setbacks;
            }

            result[arm] = Math.Max(result.GetValueOrDefault(arm), needed);
        }

        return result;
    }

    // Never past the middle of a road, which the junction at its other end may need. And on a road to another
    // junction, only as far as still leaves it room to queue on: with less, grids of short blocks jam.
    private static double MostSetback(RoadNetwork roads, JunctionArm arm)
    {
        RoadSegment segment = roads.GetSegment(arm.Segment);
        double length = roads.LengthOf(arm.Segment);
        double most = length * MaxSetbackShare;
        return roads.RoadsAt(arm.AtStart ? segment.End : segment.Start).Count >= MinArms
            ? Math.Min(most, Math.Max(0, length - QueueRoom))
            : most;
    }

    /// <summary>
    /// How far from the node, along an arm, the junction begins: where vehicles coming in stop, and how far those
    /// going out have to go to be clear of it (decision 0040). That is <paramref name="radius"/>, or, where any
    /// road here has more than one lane in a direction, as far as the edges of the other roads reach, if farther.
    /// </summary>
    /// <param name="arm">The arm.</param>
    /// <param name="radius">The least distance, in metres.</param>
    public double StopDistance(JunctionArm arm, double radius) => Math.Max(radius, _setbacks.GetValueOrDefault(arm));

    /// <summary>The direction an arm leaves the node in, in radians counter-clockwise from east.</summary>
    internal double BearingOf(JunctionArm arm) => _arms[IndexOf(arm)].Bearing;

    /// <summary>The number of lanes by which traffic arrives along an arm. 0 for an arm that isn't here.</summary>
    public int LanesInto(JunctionArm arm) => _lanes.GetValueOrDefault(arm).In;

    /// <summary>The number of lanes by which traffic leaves along an arm. 0 for an arm that isn't here.</summary>
    public int LanesOutOf(JunctionArm arm) => _lanes.GetValueOrDefault(arm).Out;

    /// <summary>
    /// Which way it turns to come in by one arm and leave by another: one flag of <see cref="TurnArrows"/>. Within
    /// 45 degrees of straight on is through, and going back by the same arm is left.
    /// </summary>
    /// <exception cref="ArgumentException">An arm isn't one of this junction's.</exception>
    public TurnArrows TurnOf(JunctionArm arm, JunctionArm exit)
    {
        int i = IndexOf(arm), o = IndexOf(exit);
        if (i < 0 || o < 0)
        {
            throw new ArgumentException("Both arms must be arms of the junction.");
        }

        if (i == o)
        {
            return TurnArrows.Left;
        }

        double turn = Deviation(_arms[i].Bearing, _arms[o].Bearing);
        return Math.Abs(turn) <= StraightTolerance ? TurnArrows.Through : turn > 0 ? TurnArrows.Left : TurnArrows.Right;
    }

    /// <summary>
    /// The arrows of each lane arriving along an arm, lane 0 (the leftmost) first: those set on it, or else the
    /// automatic ones (decision 0037). Empty for an arm that isn't here.
    /// </summary>
    public IReadOnlyList<TurnArrows> ArrowsAt(JunctionArm arm)
    {
        if (!_lanes.TryGetValue(arm, out (int In, int Out, IReadOnlyList<TurnArrows>? Set) lanes))
        {
            return [];
        }

        return lanes.Set ?? AutomaticArrows(arm, lanes.In);
    }

    /// <summary>
    /// The lanes of the incoming arm a movement may be made from, in order: those with the arrow for its turn. If
    /// none has it, the leftmost lane for a left turn, the rightmost for a right turn and any lane for through. A
    /// movement that ends at the node can be made from any lane; one that starts there has no incoming lanes.
    /// </summary>
    public IReadOnlyList<int> InLanes(Movement movement)
    {
        if (movement.In is not { } arm || LanesInto(arm) is var count && count == 0)
        {
            return [];
        }

        if (movement.Out is not { } exit || IndexOf(exit) < 0)
        {
            return [.. Enumerable.Range(0, count)];
        }

        TurnArrows turn = TurnOf(arm, exit);
        IReadOnlyList<TurnArrows> arrows = ArrowsAt(arm);
        int[] lanes = [.. Enumerable.Range(0, count).Where(lane => (arrows[lane] & turn) != 0)];
        if (lanes.Length > 0)
        {
            return lanes;
        }

        return turn switch
        {
            TurnArrows.Left => [0],
            TurnArrows.Right => [count - 1],
            _ => [.. Enumerable.Range(0, count)],
        };
    }

    /// <summary>
    /// How many lanes of an incoming arm, from the leftmost, are a left-turn pocket: with a left arrow and no through
    /// arrow, beside a lane that goes through. 0 if no lane goes through, and for an arm that isn't here.
    /// </summary>
    public int PocketLanes(JunctionArm arm)
    {
        if (LanesInto(arm) < 2)
        {
            return 0;
        }

        IReadOnlyList<TurnArrows> arrows = CachedArrows(arm);
        int pocket = 0;
        while (pocket < arrows.Count && (arrows[pocket] & (TurnArrows.Left | TurnArrows.Through)) == TurnArrows.Left)
        {
            pocket++;
        }

        return pocket < arrows.Count && (arrows[pocket] & TurnArrows.Through) != 0 ? pocket : 0;
    }

    /// <summary>
    /// The lane of the outgoing arm that a movement from a lane of the incoming arm leads into. A right turn keeps
    /// its place counted from the right, and anything else its place counted from the left, as far as there are
    /// lanes. But going through to a road with fewer lanes, a left-turn pocket (<see cref="PocketLanes"/>) isn't
    /// counted, as far as that is needed to keep the through lanes apart (decision 0041). A movement that starts at
    /// the node keeps the lane given, and one that ends there gets 0.
    /// </summary>
    public int OutLane(Movement movement, int inLane)
    {
        if (movement.Out is not { } exit || LanesOutOf(exit) is var count && count == 0)
        {
            return 0;
        }

        int lane = inLane;
        if (movement.In is { } arm && IndexOf(arm) >= 0 && IndexOf(exit) >= 0)
        {
            TurnArrows turn = TurnOf(arm, exit);
            if (turn == TurnArrows.Right)
            {
                lane = count - (LanesInto(arm) - inLane);
            }
            else if (turn == TurnArrows.Through && LanesInto(arm) > count)
            {
                lane = inLane - Math.Min(PocketLanes(arm), LanesInto(arm) - count);
            }
        }

        return Math.Clamp(lane, 0, count - 1);
    }

    /// <summary>
    /// Whether two vehicles making these movements could collide. Movements from the same lane of the same arm
    /// don't: those vehicles follow one another. Otherwise they do if their paths cross or end in the same lane.
    /// A U-turn, and a movement that starts or ends at the node, conflicts with everything from another arm. Only
    /// vehicles setting off from the node don't get in each other's way (decisions 0031 and 0038).
    /// </summary>
    public bool Conflicts(Movement a, Movement b)
    {
        if (a.In == b.In && (a.In is null || a.InLane == b.InLane))
        {
            return false;
        }

        if (a.In is not { } aIn || a.Out is not { } aOut || b.In is not { } bIn || b.Out is not { } bOut)
        {
            return a.In != b.In;
        }

        if (aIn != bIn && (aIn == aOut || bIn == bOut))
        {
            return true;
        }

        int i = IndexOf(aIn), o = IndexOf(aOut), j = IndexOf(bIn), p = IndexOf(bOut);
        if (i < 0 || o < 0 || j < 0 || p < 0
            || LanesInto(aIn) == 0 || LanesOutOf(aOut) == 0 || LanesInto(bIn) == 0 || LanesOutOf(bOut) == 0)
        {
            return true; // A road that is no longer there, or has been made one-way since: be careful.
        }

        // Keeping to the right, round the node counter-clockwise each arm has first the points where vehicles
        // leave by it, from the kerb to the centre line, and then those where they arrive, from the centre line
        // to the kerb. Two paths cross if their ends alternate.
        int start = InPoint(i, a.InLane), end = OutPoint(o, a.OutLane);
        int otherStart = InPoint(j, b.InLane), otherEnd = OutPoint(p, b.OutLane);
        if (end == otherEnd || start == otherStart)
        {
            return true;
        }

        int low = Math.Min(start, end), high = Math.Max(start, end);
        bool Between(int point) => point > low && point < high;
        return Between(otherStart) != Between(otherEnd);
    }

    // Where the facing edges of each two neighbouring roads meet, as a distance along each.
    private static Dictionary<JunctionArm, double> Setbacks(
        RoadNetwork roads,
        NodeId node,
        List<(JunctionArm Arm, double Bearing, double Speed)> arms,
        Dictionary<JunctionArm, (int In, int Out, IReadOnlyList<TurnArrows>? Set)> lanes)
    {
        static double Width(int count) => (count * RoadSegment.LaneWidth) + RoadSegment.ShoulderWidth;

        Point3 from = roads.GetNode(node).Position;
        var round = arms.Select(arm =>
        {
            double along = Math.Min(EdgeBearingDistance, roads.LengthOf(arm.Arm.Segment));
            Point3 to = Polyline.SampleAt(roads.PolylineOf(arm.Arm.Segment), along, reverse: !arm.Arm.AtStart).Position;

            // Going out, the lanes coming in are on the left.
            return (arm.Arm, Bearing: Math.Atan2(to.Y - from.Y, to.X - from.X),
                Left: Width(lanes[arm.Arm].In), Right: Width(lanes[arm.Arm].Out));
        }).OrderBy(arm => arm.Bearing).ToList();

        var result = round.ToDictionary(arm => arm.Arm, _ => 0.0);
        double widest = round.Max(arm => Math.Max(arm.Left, arm.Right));
        double limitOfAll = Math.Max(MaxSetback, (2 * widest) + 4);
        for (int i = 0; i < round.Count; i++)
        {
            var mine = round[i];
            var theirs = round[(i + 1) % round.Count];
            double turn = theirs.Bearing - mine.Bearing;
            turn = turn <= 0 ? turn + (2 * Math.PI) : turn;
            if (turn >= Math.PI * 0.97)
            {
                continue; // As good as in line, or farther round.
            }

            // How far along a road its edge crosses the edge of the other, kept in hand where they are nearly alike.
            double angle = Math.Max(turn, 0.1);
            double a = mine.Left, b = theirs.Right;
            double limit = ((a + b) / 2 / Math.Tan(angle / 2)) + (MeetRate * Math.Abs(a - b));
            double rounding = CornerRounding * Math.Clamp((Math.PI - turn) / (Math.PI / 2), 0, 1);
            double Meet(double own, double other) => (other + (own * Math.Cos(angle))) / Math.Sin(angle);
            result[mine.Arm] = Math.Max(result[mine.Arm], Math.Min(Meet(a, b), limit) + rounding);
            result[theirs.Arm] = Math.Max(result[theirs.Arm], Math.Min(Meet(b, a), limit) + rounding);
        }

        foreach ((JunctionArm arm, _, _, _) in round)
        {
            result[arm] = Math.Min(result[arm], Math.Min(limitOfAll, MostSetback(roads, arm)));
        }

        return result;
    }

    // The number of the first point round the node that belongs to an arm.
    private int FirstPoint(int arm)
    {
        int point = 0;
        for (int i = 0; i < arm; i++)
        {
            point += LanesInto(_arms[i].Arm) + LanesOutOf(_arms[i].Arm);
        }

        return point;
    }

    private int OutPoint(int arm, int lane)
    {
        int count = LanesOutOf(_arms[arm].Arm);
        return FirstPoint(arm) + count - 1 - Math.Clamp(lane, 0, count - 1);
    }

    private int InPoint(int arm, int lane)
    {
        JunctionArm id = _arms[arm].Arm;
        return FirstPoint(arm) + LanesOutOf(id) + Math.Clamp(lane, 0, LanesInto(id) - 1);
    }

    /// <summary>
    /// How strong a claim a movement has over others without signals: compare two, and the lower one goes
    /// first. The faster road wins (by speed limit); then the road that carries straight on over one that
    /// ends or turns off here; then going straight or right over turning left. Setting off comes last.
    /// </summary>
    public (int SettingOff, double Speed, int SideRoad, int Turn) PriorityOf(Movement movement)
    {
        if (movement.In is not { } arm || IndexOf(arm) is var i && i < 0)
        {
            return (1, 0, 0, 0);
        }

        (_, double bearing, double speed) = _arms[i];
        bool carriesOn = _arms.Any(other =>
            other.Arm != arm && other.Speed >= speed && LanesOutOf(other.Arm) > 0
            && Math.Abs(Deviation(bearing, other.Bearing)) <= StraightTolerance);

        int turn = 0;
        if (movement.Out is { } outArm && IndexOf(outArm) is var o && o >= 0)
        {
            turn = outArm == arm || Deviation(bearing, _arms[o].Bearing) > StraightTolerance ? 1 : 0;
        }

        return (0, -speed, carriesOn ? 0 : 1, turn);
    }

    /// <summary>
    /// Whether an arm has a green light for going straight on at a time, under the given signals. The phases take
    /// turns, each green for <see cref="TrafficSignal.GreenSeconds"/>, then amber, then every arm red for
    /// <see cref="TrafficSignal.AllRedSeconds"/>. With <see cref="TrafficSignal.LeftSeconds"/>, a phase of two
    /// opposite arms that have a lane only for turning left has a left-turn stage of that length, with its own
    /// amber and all red, before it (decision 0038). The first stage begins at
    /// <see cref="TrafficSignal.OffsetSeconds"/>. An arm that is a road shorter than
    /// <see cref="TrafficSignal.LinkLength"/> to another signalled junction is always green, so that nothing has
    /// to wait between the two (decision 0034). Once a left-turn stage has been called for
    /// (<see cref="CallLeftStage"/>), only the arms it was called for turn left in it, and the time is otherwise
    /// used for going straight on (decision 0042).
    /// </summary>
    public bool IsGreen(JunctionArm arm, TrafficSignal signal, double seconds)
    {
        ArgumentNullException.ThrowIfNull(signal);

        return _links.Contains(arm) || IsGreenInStage(arm, left: false, signal, seconds);
    }

    /// <summary>Whether an arm has an amber light for going straight on at a time (see <see cref="IsGreen(JunctionArm, TrafficSignal, double)"/>).</summary>
    public bool IsAmber(JunctionArm arm, TrafficSignal signal, double seconds)
    {
        ArgumentNullException.ThrowIfNull(signal);

        return !_links.Contains(arm) && IsAmberInStage(arm, left: false, signal, seconds);
    }

    /// <summary>
    /// Whether one lane of an arm has a green light at a time. Where the arm's phase has a left-turn stage, a lane
    /// only for turning left is green in that stage and no other. Every other lane shows the light for going
    /// straight on.
    /// </summary>
    public bool IsGreen(JunctionArm arm, int lane, TrafficSignal signal, double seconds)
    {
        ArgumentNullException.ThrowIfNull(signal);

        return _links.Contains(arm) || IsGreenInStage(arm, UsesLeftStage(arm, lane, signal), signal, seconds);
    }

    /// <summary>Whether one lane of an arm has an amber light at a time (see <see cref="IsGreen(JunctionArm, int, TrafficSignal, double)"/>).</summary>
    public bool IsAmber(JunctionArm arm, int lane, TrafficSignal signal, double seconds)
    {
        ArgumentNullException.ThrowIfNull(signal);

        return !_links.Contains(arm) && IsAmberInStage(arm, UsesLeftStage(arm, lane, signal), signal, seconds);
    }

    /// <summary>How many phases have a left-turn stage under the given signals.</summary>
    public int LeftStageCount(TrafficSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);

        return signal.LeftSeconds > 0 ? LeftPhases().Count(left => left) : 0;
    }

    /// <summary>
    /// The left-turn stages that begin within a time, both ends included: the ones to call for now
    /// (decision 0042).
    /// </summary>
    public IEnumerable<LeftStage> LeftStagesStarting(TrafficSignal signal, double from, double to)
    {
        ArgumentNullException.ThrowIfNull(signal);

        if (signal.LeftSeconds <= 0)
        {
            yield break;
        }

        double cycle = CycleSeconds(signal);
        for (int phase = 0; phase < PhaseCount; phase++)
        {
            if (!LeftPhases()[phase])
            {
                continue;
            }

            double first = signal.OffsetSeconds + StageStart(phase, left: true, signal);
            double turn = Math.Ceiling((from - first) / cycle);
            if (first + (turn * cycle) <= to)
            {
                // Counted a moment into the stage, clear of rounding at the very start of a cycle.
                yield return new LeftStage(phase, CycleAt(signal, first + (turn * cycle) + (TrafficSignal.MinLeftSeconds / 2)));
            }
        }
    }

    /// <summary>
    /// Whether a vehicle making a movement needs the given left-turn stage: it is in a lane only for turning left,
    /// whichever way it goes from there, or it is going a way that only such lanes lead. Only arms of the stage's
    /// phase can.
    /// </summary>
    public bool NeedsLeftStage(Movement movement, TrafficSignal signal, LeftStage stage)
    {
        ArgumentNullException.ThrowIfNull(signal);

        return movement.In is { } arm && IndexOf(arm) is var i && i >= 0 && _phase[i] == stage.Phase && !_links.Contains(arm)
            && (UsesLeftStage(arm, movement.InLane, signal)
                || (movement.Out is not null && InLanes(movement).All(lane => UsesLeftStage(arm, lane, signal))));
    }

    /// <summary>
    /// Calls for a left-turn stage (decision 0042). The left-only lanes of the given arms are green in it and
    /// those of the other arm are not. With one arm, its other lanes turn green with them, ahead of the arm
    /// opposite. With none, the stage is left out and both arms go straight on from its start. Either way the
    /// cycle is as long as ever, and straight on ends when it always does.
    /// </summary>
    public void CallLeftStage(LeftStage stage, IEnumerable<JunctionArm> arms)
    {
        ArgumentNullException.ThrowIfNull(arms);

        _roads.SetLeftCall(_node, stage, [.. arms]);
    }

    /// <summary>How long the signals take to go through all their stages, in seconds.</summary>
    public double CycleSeconds(TrafficSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);

        return (StageSeconds(signal.GreenSeconds) * PhaseCount) + (StageSeconds(signal.LeftSeconds) * LeftStageCount(signal));
    }

    /// <summary>
    /// When in the cycle an arm's light for going straight on turns green, in seconds from the start of the
    /// cycle, leaving the offset out.
    /// </summary>
    /// <exception cref="ArgumentException">The arm isn't one of this junction's.</exception>
    public double GreenStartsAt(JunctionArm arm, TrafficSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);

        int i = IndexOf(arm);
        return i >= 0
            ? StageStart(Math.Max(_phase[i], 0), left: false, signal) // A one-way arm out may have no phase.
            : throw new ArgumentException("The arm must be an arm of the junction.", nameof(arm));
    }

    // A green, and the amber and all red after it.
    private static double StageSeconds(double green) => green + TrafficSignal.AmberSeconds + TrafficSignal.AllRedSeconds;

    // A phase's left-turn stage comes just before its stage for going straight on.
    private double StageStart(int phase, bool left, TrafficSignal signal)
    {
        int leftBefore = 0;
        if (signal.LeftSeconds > 0)
        {
            bool[] leftPhases = LeftPhases();
            for (int p = 0; p < (left ? phase : phase + 1); p++)
            {
                leftBefore += leftPhases[p] ? 1 : 0;
            }
        }

        return (phase * StageSeconds(signal.GreenSeconds)) + (leftBefore * StageSeconds(signal.LeftSeconds));
    }

    private long CycleAt(TrafficSignal signal, double seconds) =>
        (long)Math.Floor((seconds - signal.OffsetSeconds) / CycleSeconds(signal));

    /// <summary>
    /// When in this turn of the cycle the light for a lane of an arm is green: from a time into the cycle up to,
    /// but leaving out, another, and then amber. Also where the cycle has got to. No time at all for an arm that
    /// isn't here, or a left turn that wasn't called for.
    /// </summary>
    private (double Now, double From, double To) GreenWindow(JunctionArm arm, bool left, TrafficSignal signal, double seconds)
    {
        int i = IndexOf(arm);
        if (i < 0 || _phase[i] < 0)
        {
            return (-1, 0, 0);
        }

        double cycle = CycleSeconds(signal);
        double position = (seconds - signal.OffsetSeconds) % cycle;
        if (position < 0)
        {
            position += cycle;
        }

        int phase = _phase[i];
        IReadOnlySet<JunctionArm>? called = signal.LeftSeconds > 0 && LeftPhases()[phase]
            ? _roads.LeftCall(_node, new LeftStage(phase, CycleAt(signal, seconds)))
            : null;
        double from = StageStart(phase, left, signal);
        if (left)
        {
            return called is null || called.Contains(arm) ? (position, from, from + signal.LeftSeconds) : (-1, 0, 0);
        }

        double to = from + signal.GreenSeconds;

        // Straight on starts early where no left turn has to be waited for: none was called, or only its own.
        if (called is not null && (called.Count == 0 || (called.Count == 1 && called.Contains(arm))))
        {
            from = StageStart(phase, left: true, signal);
        }

        return (position, from, to);
    }

    private bool IsGreenInStage(JunctionArm arm, bool left, TrafficSignal signal, double seconds)
    {
        (double now, double from, double to) = GreenWindow(arm, left, signal, seconds);
        return now >= from && now < to;
    }

    private bool IsAmberInStage(JunctionArm arm, bool left, TrafficSignal signal, double seconds)
    {
        (double now, _, double to) = GreenWindow(arm, left, signal, seconds);
        return to > 0 && now >= to && now < to + TrafficSignal.AmberSeconds;
    }

    private bool UsesLeftStage(JunctionArm arm, int lane, TrafficSignal signal) =>
        signal.LeftSeconds > 0 && IndexOf(arm) is var i && i >= 0 && _phase[i] >= 0 && LeftPhases()[_phase[i]]
            && CachedArrows(arm) is var arrows && lane >= 0 && lane < arrows.Count && arrows[lane] == TurnArrows.Left;

    private IReadOnlyList<TurnArrows> CachedArrows(JunctionArm arm)
    {
        if (!_arrows.TryGetValue(arm, out IReadOnlyList<TurnArrows>? arrows))
        {
            _arrows[arm] = arrows = ArrowsAt(arm);
        }

        return arrows;
    }

    // Which phases are a pair of opposite arms with a lane only for turning left.
    private bool[] LeftPhases()
    {
        if (_leftPhases is null)
        {
            _leftPhases = new bool[PhaseCount];
            for (int phase = 0; phase < PhaseCount; phase++)
            {
                JunctionArm[] pair = [.. _arms.Where((_, i) => _phase[i] == phase).Select(arm => arm.Arm)];
                // With one arm of the pair bringing no traffic in, there is nobody to turn across.
                _leftPhases[phase] = pair.Length == 2 && pair.All(arm => LanesInto(arm) > 0)
                    && pair.Any(arm => CachedArrows(arm).Contains(TurnArrows.Left));
            }
        }

        return _leftPhases;
    }

    private TurnArrows[] AutomaticArrows(JunctionArm arm, int count)
    {
        var arrows = new TurnArrows[count];
        Array.Fill(arrows, TurnArrows.All);
        if (count < 2)
        {
            return arrows;
        }

        // The U-turn back along the arm doesn't count: it is there at every junction.
        TurnArrows exits = TurnArrows.None;
        foreach ((JunctionArm other, _, _) in _arms)
        {
            // Nor a tramway, which only trams take, and they pay no heed to arrows. Nor a road that is one-way
            // towards here.
            if (other != arm && LanesOutOf(other) > 0 && (_roads.GetSegment(other.Segment).Access & TravelModes.Car) != 0)
            {
                exits |= TurnOf(arm, other);
            }
        }

        if ((exits & TurnArrows.Through) != 0)
        {
            Array.Fill(arrows, TurnArrows.Through);
            if ((exits & TurnArrows.Left) != 0)
            {
                arrows[0] = TurnArrows.Left;
            }

            arrows[^1] |= exits & TurnArrows.Right;
        }
        else if ((exits & TurnArrows.Left) == 0)
        {
            Array.Fill(arrows, TurnArrows.Right);
        }
        else
        {
            // Split between the two, the left turns getting the odd lane.
            int left = (exits & TurnArrows.Right) == 0 ? count : count - (count / 2);
            Array.Fill(arrows, TurnArrows.Left, 0, left);
            Array.Fill(arrows, TurnArrows.Right, left, count - left);
        }

        return arrows;
    }

    /// <summary>
    /// Whether people may start to cross an arm under its signals, at a time: during the stage for going straight on
    /// of a phase other than the arm's own (decision 0049). <see langword="null"/> where the signals give people no
    /// light, with only one phase or on a short link that is never red, so that it is crossed as a zebra is.
    /// </summary>
    /// <param name="arm">The arm crossed.</param>
    /// <param name="signal">The junction's signals.</param>
    /// <param name="seconds">The time.</param>
    /// <param name="into">How long the walk light has shown.</param>
    /// <param name="left">How long it has left to show.</param>
    public bool? IsWalk(JunctionArm arm, TrafficSignal signal, double seconds, out double into, out double left)
    {
        ArgumentNullException.ThrowIfNull(signal);

        into = left = 0;
        int i = IndexOf(arm);
        if (i < 0 || PhaseCount < 2 || _links.Contains(arm))
        {
            return null;
        }

        double cycle = CycleSeconds(signal);
        double now = (seconds - signal.OffsetSeconds) % cycle;
        now = now < 0 ? now + cycle : now;
        for (int phase = 0; phase < PhaseCount; phase++)
        {
            double from = StageStart(phase, left: false, signal);
            if (phase != _phase[i] && now >= from && now < from + signal.GreenSeconds)
            {
                into = now - from;
                left = from + signal.GreenSeconds - now;
                return true;
            }
        }

        return false;
    }

    /// <summary>How long ago the arm's phase last began, or -1 for an arm that isn't here or isn't in it now.</summary>
    private double IntoPhaseOf(JunctionArm arm, TrafficSignal signal, double seconds)
    {
        int i = IndexOf(arm);
        if (i < 0)
        {
            return -1;
        }

        double phase = signal.GreenSeconds + TrafficSignal.AmberSeconds + TrafficSignal.AllRedSeconds;
        double into = seconds % (phase * PhaseCount);
        return (int)(into / phase) == _phase[i] ? into - (_phase[i] * phase) : -1;
    }

    private int IndexOf(JunctionArm arm)
    {
        for (int i = 0; i < _arms.Count; i++)
        {
            if (_arms[i].Arm == arm)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The turn made by coming in along the arm with bearing <paramref name="from"/> and leaving along the one
    /// with bearing <paramref name="to"/>: 0 is straight on, positive is to the left, in (-π, π].
    /// </summary>
    private static double Deviation(double from, double to)
    {
        double turn = Math.IEEERemainder(to - from - Math.PI, 2 * Math.PI);
        return turn <= -Math.PI ? Math.PI : turn;
    }

    // A phase whose arms bring no traffic in, being one-way out, would be green for nobody: it is left out, its
    // arms getting no light at all (decision 0067).
    private int DropExitPhases(int count)
    {
        var number = new int[count];
        Array.Fill(number, -1);
        int kept = 0;
        for (int phase = 0; phase < count; phase++)
        {
            for (int i = 0; i < _arms.Count && number[phase] < 0; i++)
            {
                if (_phase[i] == phase && LanesInto(_arms[i].Arm) > 0)
                {
                    number[phase] = kept++;
                }
            }
        }

        if (kept == 0 || kept == count)
        {
            return count; // Where nothing comes in at all, the phases are left as they are.
        }

        for (int i = 0; i < _arms.Count; i++)
        {
            _phase[i] = number[_phase[i]];
        }

        return kept;
    }

    /// <summary>Pairs off the arms most nearly opposite each other; each pair, and each arm left over, is a phase.</summary>
    private static int[] Phases(List<(JunctionArm Arm, double Bearing, double Speed)> arms, out int count)
    {
        var pairs = new List<(double Bend, int A, int B)>();
        for (int a = 0; a < arms.Count; a++)
        {
            for (int b = a + 1; b < arms.Count; b++)
            {
                double bend = Math.Abs(Deviation(arms[a].Bearing, arms[b].Bearing));
                if (bend <= StraightTolerance)
                {
                    pairs.Add((bend, a, b));
                }
            }
        }

        pairs.Sort();
        var partner = new int[arms.Count];
        Array.Fill(partner, -1);
        foreach ((_, int a, int b) in pairs)
        {
            if (partner[a] < 0 && partner[b] < 0)
            {
                (partner[a], partner[b]) = (b, a);
            }
        }

        var phase = new int[arms.Count];
        count = 0;
        for (int a = 0; a < arms.Count; a++)
        {
            phase[a] = partner[a] >= 0 && partner[a] < a ? phase[partner[a]] : count++;
        }

        return phase;
    }
}
