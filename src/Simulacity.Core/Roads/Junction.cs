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
public readonly record struct Movement(JunctionArm? In, JunctionArm? Out);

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

    // Sorted counter-clockwise by the direction each arm leaves the node in.
    private readonly List<(JunctionArm Arm, double Bearing, double Speed)> _arms;
    private readonly int[] _phase;

    // The lanes into and out of each arm, and the arrows set on the lanes into it, if any (decision 0037).
    private readonly Dictionary<JunctionArm, (int In, int Out, IReadOnlyList<TurnArrows>? Set)> _lanes;

    // Arms that are a short link to another signalled junction: they are never red (decision 0034).
    private readonly List<JunctionArm> _links;

    private Junction(
        List<(JunctionArm Arm, double Bearing, double Speed)> arms,
        List<JunctionArm> links,
        Dictionary<JunctionArm, (int In, int Out, IReadOnlyList<TurnArrows>? Set)> lanes)
    {
        _lanes = lanes;
        _arms = arms;
        _links = links;
        _phase = Phases(arms, out int count);
        PhaseCount = count;
    }

    /// <summary>The arms, counter-clockwise by the direction each leaves the node in.</summary>
    public IEnumerable<JunctionArm> Arms => _arms.Select(arm => arm.Arm);

    /// <summary>How many signal phases the arms fall into: arms about opposite each other share one.</summary>
    public int PhaseCount { get; }

    /// <summary>The junction at a node, or <see langword="null"/> if fewer than <see cref="MinArms"/> road ends meet there.</summary>
    public static Junction? At(RoadNetwork roads, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(roads);

        if (!roads.ContainsNode(node) || roads.SegmentsAt(node).Count < MinArms)
        {
            return null;
        }

        var arms = new List<(JunctionArm Arm, double Bearing, double Speed)>();
        var links = new List<JunctionArm>();
        var lanes = new Dictionary<JunctionArm, (int In, int Out, IReadOnlyList<TurnArrows>? Set)>();
        bool signalled = roads.SignalAt(node) is not null;
        foreach (SegmentId id in roads.SegmentsAt(node).Distinct())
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
                    && roads.SegmentsAt(other).Count >= MinArms && roads.LengthOf(id) < TrafficSignal.LinkLength)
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

        return new Junction(arms, links, lanes);
    }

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
    /// The lane of the outgoing arm that a movement from a lane of the incoming arm leads into. A right turn keeps
    /// its place counted from the right, and anything else its place counted from the left, as far as there are
    /// lanes. A movement that starts at the node keeps the lane given, and one that ends there gets 0.
    /// </summary>
    public int OutLane(Movement movement, int inLane)
    {
        if (movement.Out is not { } exit || LanesOutOf(exit) is var count && count == 0)
        {
            return 0;
        }

        int lane = inLane;
        if (movement.In is { } arm && IndexOf(arm) >= 0 && IndexOf(exit) >= 0 && TurnOf(arm, exit) == TurnArrows.Right)
        {
            lane = count - (LanesInto(arm) - inLane);
        }

        return Math.Clamp(lane, 0, count - 1);
    }

    /// <summary>
    /// Whether two vehicles making these movements could collide. Movements from the same arm don't: those
    /// vehicles follow one another. Otherwise they do if their paths cross or end on the same arm. A U-turn,
    /// and a movement that starts or ends at the node, crosses everything from another arm. Only vehicles
    /// setting off from the node don't get in each other's way.
    /// </summary>
    public bool Conflicts(Movement a, Movement b)
    {
        if (a.In == b.In)
        {
            return false;
        }

        if (a.In is not { } aIn || a.Out is not { } aOut || b.In is not { } bIn || b.Out is not { } bOut
            || aIn == aOut || bIn == bOut || aOut == bOut)
        {
            return true;
        }

        // Keeping to the right, round the node counter-clockwise each arm has first the point where
        // vehicles leave by it and then the point where they arrive. Two paths cross if their ends alternate.
        int i = IndexOf(aIn), o = IndexOf(aOut), j = IndexOf(bIn), p = IndexOf(bOut);
        if (i < 0 || o < 0 || j < 0 || p < 0)
        {
            return true; // A road that is no longer there: be careful.
        }

        int start = (2 * i) + 1, end = 2 * o;
        int low = Math.Min(start, end), high = Math.Max(start, end);
        bool Between(int point) => point > low && point < high;
        return Between((2 * j) + 1) != Between(2 * p);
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
            other.Arm != arm && other.Speed >= speed && Math.Abs(Deviation(bearing, other.Bearing)) <= StraightTolerance);

        int turn = 0;
        if (movement.Out is { } outArm && IndexOf(outArm) is var o && o >= 0)
        {
            turn = outArm == arm || Deviation(bearing, _arms[o].Bearing) > StraightTolerance ? 1 : 0;
        }

        return (0, -speed, carriesOn ? 0 : 1, turn);
    }

    /// <summary>
    /// Whether an arm has a green light at a time, under the given signals. The phases take turns, each green
    /// for <see cref="TrafficSignal.GreenSeconds"/>, then amber, then every arm red for
    /// <see cref="TrafficSignal.AllRedSeconds"/>. Time 0 is the start of the first phase. An arm that is a road
    /// shorter than <see cref="TrafficSignal.LinkLength"/> to another signalled junction is always green, so that
    /// nothing has to wait between the two (decision 0034).
    /// </summary>
    public bool IsGreen(JunctionArm arm, TrafficSignal signal, double seconds)
    {
        ArgumentNullException.ThrowIfNull(signal);

        if (_links.Contains(arm))
        {
            return true;
        }

        double into = IntoPhaseOf(arm, signal, seconds);
        return into >= 0 && into < signal.GreenSeconds;
    }

    /// <summary>Whether an arm has an amber light at a time (see <see cref="IsGreen"/>).</summary>
    public bool IsAmber(JunctionArm arm, TrafficSignal signal, double seconds)
    {
        ArgumentNullException.ThrowIfNull(signal);

        if (_links.Contains(arm))
        {
            return false;
        }

        double into = IntoPhaseOf(arm, signal, seconds);
        return into >= signal.GreenSeconds && into < signal.GreenSeconds + TrafficSignal.AmberSeconds;
    }

    /// <summary>
    /// Whether one lane of an arm has a green light at a time. So far every lane shows the arm's light.
    /// </summary>
    public bool IsGreen(JunctionArm arm, int lane, TrafficSignal signal, double seconds) => IsGreen(arm, signal, seconds);

    /// <summary>Whether one lane of an arm has an amber light at a time. So far every lane shows the arm's light.</summary>
    public bool IsAmber(JunctionArm arm, int lane, TrafficSignal signal, double seconds) => IsAmber(arm, signal, seconds);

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
            if (other != arm)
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
