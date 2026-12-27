using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>Traffic signals on a junction (decision 0031).</summary>
/// <param name="GreenSeconds">How long each phase is green, in seconds.</param>
public sealed record TrafficSignal(double GreenSeconds)
{
    /// <summary>The green time used when none is given.</summary>
    public const double DefaultGreenSeconds = 20;

    /// <summary>The shortest green time allowed.</summary>
    public const double MinGreenSeconds = 5;

    /// <summary>
    /// The longest green time allowed. It keeps a red shorter than the time a vehicle waits before it
    /// gives up (decision 0028), at a junction with up to three phases.
    /// </summary>
    public const double MaxGreenSeconds = 45;

    /// <summary>
    /// How long a phase shows amber after its green, in seconds (decision 0032). A vehicle that can still
    /// stop at the line does; one that can't goes on.
    /// </summary>
    public const double AmberSeconds = 3;

    /// <summary>How long every arm is red between two phases, in seconds.</summary>
    public const double AllRedSeconds = 2;

    /// <summary>
    /// A road shorter than this between two signalled junctions is too short to queue on at a red light, so it
    /// never shows one (decision 0034), in metres.
    /// </summary>
    public const double LinkLength = 30;
}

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

    // Arms that are a short link to another signalled junction: they are never red (decision 0034).
    private readonly List<JunctionArm> _links;

    private Junction(List<(JunctionArm Arm, double Bearing, double Speed)> arms, List<JunctionArm> links)
    {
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

        return new Junction(arms, links);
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
