using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Transit;

/// <summary>A stretch of one track: a segment in one direction, from one distance along it to another.</summary>
internal readonly record struct TrackSpan(SegmentId Segment, bool Forward, double From, double To)
{
    public bool Overlaps(TrackSpan other) =>
        Segment == other.Segment && Forward == other.Forward && From < other.To - 1e-9 && other.From < To - 1e-9;
}

/// <summary>A segment on a train's way, and how far along the way it starts.</summary>
internal readonly record struct TrackStep(SegmentId Segment, bool Forward, NodeId End, double Start, double Length);

/// <summary>
/// A way through a junction of the railway, as the points it comes in and goes out at, numbered round the node: each
/// arm in order of bearing has first where trains leave by it and then where they arrive (they keep right).
/// </summary>
internal readonly record struct Crossover(int In, int Out)
{
    /// <summary>Whether two trains making these could touch: they share a track, or their ways cross.</summary>
    public bool Conflicts(Crossover other)
    {
        if (In == other.In || Out == other.Out)
        {
            return true;
        }

        int low = Math.Min(In, Out), high = Math.Max(In, Out);
        return (other.In > low && other.In < high) != (other.Out > low && other.Out < high);
    }
}

/// <summary>A train on its way. Distances are along <see cref="Path"/>, to the front of the train.</summary>
internal sealed class Train
{
    public required Agent Agent { get; init; }

    public required IReadOnlyList<TrackStep> Path { get; init; }

    public double Front { get; set; }

    public double Speed { get; set; }

    /// <summary>Where the front is to come to a stand next.</summary>
    public double Target { get; set; }

    /// <summary>How far along its way it has been granted the line.</summary>
    public double ClaimEnd { get; set; }

    /// <summary>The junctions it holds.</summary>
    public HashSet<NodeId> Held { get; } = [];

    /// <summary>The step since which it has waited to be given junctions, if it does.</summary>
    public long? AskedSince { get; set; }

    /// <summary>The junctions it waits for, which way through each, and the line it needs with them.</summary>
    public List<(NodeId Node, Crossover Way)> Wants { get; } = [];

    public TrackSpan[] WantsLine { get; set; } = [];

    /// <summary>How long it has stood short of where it is going, in seconds.</summary>
    public double Standing { get; set; }

    public double Length => Agent.Length;

    public double Back => Front - Length;

    public bool IsAtTarget => Speed == 0 && Target - Front < 1e-6;

    public double End => Path[^1].Start + Path[^1].Length;

    /// <summary>The parts of the tracks between two distances along its way.</summary>
    public IEnumerable<TrackSpan> Spans(double from, double to)
    {
        foreach (TrackStep step in Path)
        {
            double a = Math.Max(from, step.Start), b = Math.Min(to, step.Start + step.Length);
            if (b > a)
            {
                yield return new TrackSpan(step.Segment, step.Forward, a - step.Start, b - step.Start);
            }
        }
    }

    /// <summary>The place and direction a distance along its way, on the middle line of the track's segment.</summary>
    public PolylineSample SampleAt(RoadNetwork roads, double distance)
    {
        TrackStep step = Path[0];
        for (int i = 1; i < Path.Count && Path[i].Start < distance; i++)
        {
            step = Path[i];
        }

        double along = Math.Clamp(distance - step.Start, 0, step.Length);
        return Polyline.SampleAt(roads.PolylineOf(step.Segment), along, !step.Forward);
    }
}

/// <summary>
/// Moves the trains (decision 0051). A train keeps braking distance and <see cref="Gap"/> behind the tail of the one
/// ahead on its track. A junction is taken by trains whose ways through it don't share or cross a track, and only
/// together with all the line beyond it up to where the whole train can stand clear, so that a train never stands
/// holding one junction while it waits for another. One that has waited long has the next turn, before any that asked
/// later and would get in its way, so that a busy line can't keep a junction to itself (decision 0066). That turn
/// lapses now and then, so that trains that can't move before others do don't wait on each other for ever.
/// </summary>
internal sealed class RailMover(World world, AgentTechnique technique)
{
    public const double Acceleration = 1;
    public const double Braking = 1;

    /// <summary>The room kept to the tail of the train ahead, in metres.</summary>
    public const double Gap = 20;

    /// <summary>How near a junction a train stands clear of it, in metres.</summary>
    public const double Foul = 10;

    /// <summary>The fewest segments that make a node a junction of the railway.</summary>
    private const int JunctionArms = 3;

    // A train that waits is let go before later ones only once it has waited this long, since giving way to every
    // waiting train at once held up trains that could have gone, and roughly halved what a busy junction took. The
    // turn then holds until it has waited TurnSteps, and lapses for a while. All in steps.
    private const int TurnAfterSteps = 30;
    private const int TurnSteps = 90;
    private const int LapseSteps = 30;

    // How far short of a level crossing's road a train stands, and how long before it gets there it asks for it.
    private const double CrossingStand = 2;
    private const double CrossingNoticeSeconds = 20;
    private const double CrossingNotice = 50;

    private readonly List<Train> _trains = [];
    private readonly Dictionary<NodeId, List<(Train Train, Crossover Way)>> _holders = [];
    private long _steps;

    public IReadOnlyList<Train> Trains => _trains;

    /// <summary>The trains that hold a junction, and which way through it each goes.</summary>
    public IReadOnlyList<(Train Train, Crossover Way)> HoldersOf(NodeId node) =>
        _holders.TryGetValue(node, out List<(Train Train, Crossover Way)>? held) ? held : [];

    /// <summary>
    /// Puts a train on its way, standing with its front at a distance along it, unless another train is there or
    /// could not stop short of it.
    /// </summary>
    public Train? TryAdd(Agent agent, IReadOnlyList<TrackStep> path, double front)
    {
        var train = new Train { Agent = agent, Path = path, Front = front, Target = front, ClaimEnd = front };
        TrackSpan[] wanted = [.. train.Spans(train.Back - Gap, front + Gap)];
        foreach (Train other in _trains)
        {
            double reach = Math.Max(other.Front + StoppingDistance(other.Speed) + other.Speed + Gap, other.ClaimEnd);
            if (other.Spans(other.Back, reach).Any(span => wanted.Any(span.Overlaps)))
            {
                return null;
            }
        }

        _trains.Add(train);
        _trains.Sort((a, b) => a.Agent.Id.Value.CompareTo(b.Agent.Id.Value));
        Place(train);
        return train;
    }

    public void Remove(Train train)
    {
        _trains.Remove(train);
        foreach (NodeId node in train.Held)
        {
            LetGo(node, train);
        }

        train.Held.Clear();
    }

    /// <summary>Whether every segment of a train's way is still there.</summary>
    public bool IsValid(Train train) => train.Path.All(step => world.Roads.ContainsSegment(step.Segment));

    /// <summary>Moves every train on, those with the lowest IDs first, who so have the first claim on a junction.</summary>
    public void Step(double deltaSeconds)
    {
        _steps++;
        foreach (Train train in _trains)
        {
            Move(train, deltaSeconds);
        }

        technique.OpenCrossings();
    }

    private void Move(Train train, double deltaSeconds)
    {
        Agent agent = train.Agent;
        HoldWhereItIs(train);
        if (train.Target - train.Front < 1e-6)
        {
            AskForCrossings(train, 0, deltaSeconds);
            train.Speed = 0;
            train.Standing = 0;
            Report(train, 0, deltaSeconds, blocked: false);
            return;
        }

        // Ask for the junctions coming up, while there is still room to stop short of them.
        double reach = train.Front + StoppingDistance(train.Speed + Acceleration) + train.Speed + 50;
        double limit = train.Target - train.Front;
        foreach ((NodeId node, double at, Crossover way) in Junctions(train))
        {
            if (at - Foul > Math.Min(reach, train.Target) + 1e-6)
            {
                break;
            }

            if (!Holds(train, node, way) && at + Foul > train.Front && !TryReserve(train, at))
            {
                limit = Math.Min(limit, at - Foul - train.Front);
                break;
            }
        }

        double room = RoomBehindNext(train, train.Front + StoppingDistance(train.Speed + Acceleration) + train.Speed + Gap + 50) - Gap;
        bool blocked = room < limit || limit < train.Target - train.Front;
        limit = Math.Max(0, Math.Min(limit, room));
        double open = AskForCrossings(train, limit, deltaSeconds);
        blocked |= open < limit;
        limit = open;

        // The fastest it can go this step and still stop in what is left.
        double step = Braking * deltaSeconds;
        double safe = Math.Sqrt((step * step) + (2 * Braking * limit)) - step;
        double speed = Math.Min(Math.Min(train.Speed + (Acceleration * deltaSeconds), agent.TopSpeed), safe);
        double move = speed * deltaSeconds;
        if (limit <= 0.3 && train.Speed <= (2 * step) + 0.3)
        {
            (speed, move) = (0, limit);
        }

        train.Speed = speed;
        train.Front += move;
        train.Standing = move <= 1e-6 ? train.Standing + deltaSeconds : 0;
        Release(train);
        Report(train, deltaSeconds > 0 ? move / deltaSeconds : 0, deltaSeconds, blocked && move <= 1e-6);
    }

    // Asks for the level crossings a train is coming to, and returns how far it may go: not on to the tracks of one
    // that isn't ready, nor of one that it couldn't get off again.
    private double AskForCrossings(Train train, double limit, double deltaSeconds)
    {
        if (!world.Roads.HasLevelCrossings)
        {
            return limit;
        }

        double speed = train.Speed + (Acceleration * deltaSeconds);
        double reach = train.Front + StoppingDistance(speed) + (speed * CrossingNoticeSeconds) + CrossingNotice;
        foreach ((LevelCrossing crossing, double at) in CrossingsOn(train))
        {
            double near = at - crossing.RailReach, far = at + crossing.RailReach;
            if (near < train.Front)
            {
                technique.AskForCrossing(world.Roads, crossing, train.Agent.Id, isOver: true); // It is on it.
                continue;
            }

            double stand = Math.Max(0, near - CrossingStand - train.Front);
            if (near - CrossingStand > reach || near - CrossingStand > train.Target)
            {
                break;
            }

            // Only with room to get clear: any junction that would hold it on the tracks is taken first.
            double clear = Math.Min(far + train.Length, train.End);
            foreach ((NodeId node, double junction, Crossover way) in Junctions(train))
            {
                if (junction - Foul < clear && junction + Foul > train.Front && !Holds(train, node, way) && !TryReserve(train, junction))
                {
                    return Math.Min(limit, stand);
                }
            }

            if (train.Front + limit < Math.Min(clear, train.Target) - 1e-6)
            {
                return Math.Min(limit, stand);
            }

            // Too close to stop, it has had the crossing already, unless a road has just been built in its way.
            if (!technique.AskForCrossing(world.Roads, crossing, train.Agent.Id, isOver: false)
                && StoppingDistance(Math.Max(0, train.Speed - Braking)) <= stand + 1)
            {
                return Math.Min(limit, stand);
            }
        }

        return limit;
    }

    // The level crossings on a train's way that its back has yet to clear, nearest first, with how far along each is.
    private IEnumerable<(LevelCrossing Crossing, double At)> CrossingsOn(Train train)
    {
        foreach (TrackStep step in train.Path)
        {
            if (step.Start + step.Length <= train.Back)
            {
                continue;
            }

            IEnumerable<LevelCrossing> here = world.Roads.LevelCrossings.Where(crossing => crossing.Rail == step.Segment);
            foreach (LevelCrossing crossing in step.Forward ? here : here.Reverse())
            {
                double at = step.Start + (step.Forward ? crossing.RailAlong : step.Length - crossing.RailAlong);
                if (at + crossing.RailReach > train.Back)
                {
                    yield return (crossing, at);
                }
            }
        }
    }

    private void Report(Train train, double speed, double deltaSeconds, bool blocked)
    {
        train.Agent.CurrentSpeed = speed;
        train.Agent.Velocity = train.Speed;
        train.Agent.IsBlocked = blocked;
        train.Agent.WaitingSeconds = blocked ? train.Agent.WaitingSeconds + deltaSeconds : 0;
        Place(train);
    }

    private void Place(Train train)
    {
        PolylineSample there = train.SampleAt(world.Roads, train.Front);
        train.Agent.Position = there.Position;
        train.Agent.Heading = there.Heading;
    }

    private static double StoppingDistance(double speed) => speed * speed / (2 * Braking);

    private bool Holds(Train train, NodeId node, Crossover way) =>
        _holders.TryGetValue(node, out List<(Train Train, Crossover Way)>? held) && held.Contains((train, way));

    private void Hold(Train train, NodeId node, Crossover way)
    {
        if (!Holds(train, node, way))
        {
            if (!_holders.TryGetValue(node, out List<(Train Train, Crossover Way)>? held))
            {
                _holders[node] = held = [];
            }

            held.Add((train, way));
        }

        train.Held.Add(node);
    }

    private void LetGo(NodeId node, Train train)
    {
        if (_holders.TryGetValue(node, out List<(Train Train, Crossover Way)>? held))
        {
            held.RemoveAll(hold => hold.Train == train);
            if (held.Count == 0)
            {
                _holders.Remove(node);
            }
        }
    }

    private bool IsJunction(NodeId node) => world.Roads.SegmentsAt(node).Count >= JunctionArms;

    // The junctions on a train's way whose far side its back has yet to clear, with how far along each is and which
    // way through it the train goes.
    private IEnumerable<(NodeId Node, double At, Crossover Way)> Junctions(Train train)
    {
        for (int i = 0; i + 1 < train.Path.Count; i++)
        {
            TrackStep step = train.Path[i];
            double at = step.Start + step.Length;
            if (at + Foul > train.Back && IsJunction(step.End))
            {
                yield return (step.End, at, WayThrough(step, train.Path[i + 1]));
            }
        }
    }

    private Crossover WayThrough(TrackStep into, TrackStep outOf)
    {
        List<(double Bearing, SegmentId Segment)> arms =
        [
            .. world.Roads.SegmentsAt(into.End).Distinct().Select(id =>
            {
                IReadOnlyList<Point3> points = world.Roads.PolylineOf(id);
                (Point3 from, Point3 to) = world.Roads.GetSegment(id).Start == into.End
                    ? (points[0], points[1]) : (points[^1], points[^2]);
                return (Math.Atan2(to.Y - from.Y, to.X - from.X), id);
            }).Order(Comparer<(double Bearing, SegmentId Segment)>.Create((a, b) =>
                a.Bearing != b.Bearing ? a.Bearing.CompareTo(b.Bearing) : a.Segment.Value.CompareTo(b.Segment.Value))),
        ];
        return new Crossover(
            (2 * arms.FindIndex(arm => arm.Segment == into.Segment)) + 1, 2 * arms.FindIndex(arm => arm.Segment == outOf.Segment));
    }

    // Takes a junction, with any that follow too closely for the train to stand between them, and the line up to
    // where the whole train is clear of the last.
    private bool TryReserve(Train train, double first)
    {
        var chain = new List<(NodeId Node, Crossover Way)>();
        double last = first;
        foreach ((NodeId node, double at, Crossover way) in Junctions(train))
        {
            if (at < first - 1e-6)
            {
                continue;
            }

            if (at - last >= train.Length + (2 * Foul))
            {
                break;
            }

            chain.Add((node, way));
            last = at;
        }

        double end = Math.Min(last + Foul + train.Length, train.End);
        TrackSpan[] wanted = [.. train.Spans(train.Front, Math.Min(end + Gap, train.End))];
        (long, int) turn = (train.AskedSince ?? _steps, train.Agent.Id.Value);
        bool free = !_trains.Any(other => other != train
                && other.Spans(other.Back, Math.Max(other.Front, other.ClaimEnd)).Any(span => wanted.Any(span.Overlaps)))
            && !chain.Any(part => HoldersOf(part.Node).Any(hold => hold.Train != train && hold.Way.Conflicts(part.Way)))
            && !_trains.Any(other => other != train && ComesFirst(other, turn, train, chain, wanted));
        if (!free)
        {
            train.AskedSince ??= _steps;
            train.Wants.Clear();
            train.Wants.AddRange(chain);
            train.WantsLine = wanted;
            return false;
        }

        train.AskedSince = null;
        foreach ((NodeId node, Crossover way) in chain)
        {
            Hold(train, node, way);
        }

        train.ClaimEnd = Math.Max(train.ClaimEnd, end);
        return true;
    }

    // Whether another train that has waited longer is to be let go first: it wants a way that this one would get in,
    // and this one isn't what it is waiting to see move. Trains that wait on each other in a longer circle are freed
    // when the turn lapses.
    private bool ComesFirst(
        Train other, (long, int) turn, Train train, List<(NodeId Node, Crossover Way)> chain, TrackSpan[] wanted)
    {
        if (other.AskedSince is not { } since || (since, other.Agent.Id.Value).CompareTo(turn) >= 0
            || _steps - since < TurnAfterSteps || (_steps - since) % (TurnSteps + LapseSteps) >= TurnSteps)
        {
            return false;
        }

        bool gets = other.Wants.Any(theirs => chain.Any(mine => mine.Node == theirs.Node && mine.Way.Conflicts(theirs.Way)))
            || other.WantsLine.Any(span => wanted.Any(span.Overlaps));
        return gets && !train.Spans(train.Back, Math.Max(train.Front, train.ClaimEnd))
            .Any(span => other.WantsLine.Any(span.Overlaps));
    }

    // A junction under a train is its own, even one built there since it arrived.
    private void HoldWhereItIs(Train train)
    {
        foreach ((NodeId node, double at, Crossover way) in Junctions(train))
        {
            if (at - Foul >= train.Front)
            {
                break;
            }

            Hold(train, node, way);
        }
    }

    private void Release(Train train)
    {
        if (train.Held.Count == 0)
        {
            return;
        }

        // A way that goes round meets a node twice, and keeps it while it is still coming.
        var wanted = new HashSet<NodeId>();
        double ahead = Math.Max(train.Front, train.ClaimEnd);
        foreach ((NodeId node, double at, _) in Junctions(train))
        {
            if (at - Foul <= ahead)
            {
                wanted.Add(node);
            }
        }

        foreach (NodeId node in train.Held.Where(node => !wanted.Contains(node)).ToList())
        {
            train.Held.Remove(node);
            LetGo(node, train);
        }
    }

    // How far ahead of a train's front the nearest other train on its way is, up to a distance along the way.
    private double RoomBehindNext(Train train, double upTo)
    {
        double room = double.PositiveInfinity;
        foreach (Train other in _trains)
        {
            if (other == train)
            {
                continue;
            }

            TrackSpan[] body = [.. other.Spans(other.Back, other.Front)];
            foreach (TrackStep step in train.Path)
            {
                if (step.Start + step.Length <= train.Front || step.Start > upTo)
                {
                    continue;
                }

                foreach (TrackSpan span in body)
                {
                    if (span.Segment == step.Segment && span.Forward == step.Forward && step.Start + span.To > train.Front)
                    {
                        room = Math.Min(room, Math.Max(0, step.Start + span.From - train.Front));
                    }
                }
            }
        }

        return room;
    }
}
