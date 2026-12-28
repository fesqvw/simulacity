using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Walking;

namespace Simulacity.Core.Agents;

/// <summary>What a push-button crossing is showing (decision 0049).</summary>
public enum PushStage
{
    /// <summary>Green for vehicles.</summary>
    Vehicles,

    /// <summary>Amber for vehicles.</summary>
    Amber,

    /// <summary>Red for vehicles, and people may cross.</summary>
    Walk,

    /// <summary>Red for everyone.</summary>
    Clear,
}

/// <summary>A place where people cross a road, as it is shown (decision 0049).</summary>
/// <param name="Arm">The road crossed, from the node it is crossed at.</param>
/// <param name="HasLight">Whether people have a walk light there; else it is crossed as a zebra is.</param>
/// <param name="Walk">Whether the walk light shows.</param>
/// <param name="Distance">How far along the road from the node the middle of the crossing is, in metres.</param>
public readonly record struct CrossingLook(JunctionArm Arm, bool HasLight, bool Walk, double Distance);

// Who goes first where people cross a road (decision 0049). The state is here rather than in the world, and is kept
// by crossing (node and road), as the walk graph's edges change whenever it is rebuilt.
//
// It can't gridlock: a person on a crossing has nothing in its way, so is over in a set time. People wait only for
// vehicles that are moving or too close to stop, and never for standing ones. Vehicles held by people get a turn
// after a while, and people held by moving vehicles after a longer one.
public sealed partial class AgentTechnique
{
    /// <summary>How long vehicles wait for a crossing before no more people step on to it, in seconds.</summary>
    private const double VehiclePatienceSeconds = 10;

    /// <summary>How long vehicles then have the crossing to themselves, in seconds, once it is clear.</summary>
    private const double VehicleTurnSeconds = 8;

    /// <summary>How long a person waits before vehicles that can still stop must do so, in seconds.</summary>
    private const double PersonPatienceSeconds = 15;

    // A push-button crossing: the least green vehicles get, then amber, walk (as long as it takes to cross, and a
    // little more) and every light red.
    private const double PushGreenSeconds = 20;
    private const double PushSpareSeconds = 2;
    private const double PushClearSeconds = 1;

    /// <summary>A vehicle no faster than this, in metres a second, is standing: braking can leave a trace of speed.</summary>
    private const double StandingSpeed = 0.01;

    /// <summary>A walk light may always be set off on in its first seconds, however long the road.</summary>
    private const double WalkStartSeconds = 3;

    /// <summary>A crossing: the road crossed at a node, or 0 where one crossing stands for both roads of a node.</summary>
    private readonly record struct CrossingKey(NodeId Node, int Segment);

    /// <summary>Where the crossings at a node are: how far from it along each arm, or one at the node itself.</summary>
    private sealed record NodeCrossings(IReadOnlyDictionary<JunctionArm, double>? Arms)
    {
        public CrossingKey Key(NodeId node, SegmentId segment) => new(node, Arms is null ? 0 : segment.Value);
    }

    private readonly record struct PushState(PushStage Stage, double Since);

    private readonly Dictionary<CrossingKey, (double Waited, double TurnUntil)> _vehicleWaits = [];
    private readonly Dictionary<NodeId, PushState> _push = [];
    private readonly Dictionary<NodeId, NodeCrossings?> _places = [];
    private (RoadNetwork Roads, long Version) _placesOf;

    // The crossings no vehicle that can still stop may drive over, this step, and those of them with people on.
    private readonly HashSet<CrossingKey> _closed = [];
    private readonly HashSet<CrossingKey> _occupied = [];

    /// <summary>What the push-button crossing at a node is showing.</summary>
    public PushStage PushStageAt(NodeId node) => _push.TryGetValue(node, out PushState state) ? state.Stage : PushStage.Vehicles;

    /// <summary>
    /// The places people cross the roads at a node, with what their lights show at a time, for showing them. None
    /// where nobody can get there on foot.
    /// </summary>
    public IReadOnlyList<CrossingLook> CrossingsAt(RoadNetwork roads, NodeId node, double seconds)
    {
        ArgumentNullException.ThrowIfNull(roads);
        if (!roads.ContainsNode(node) || !Crossings.HasFootway(roads, node))
        {
            return [];
        }

        var found = new List<CrossingLook>();
        IReadOnlyDictionary<JunctionArm, double> arms = Crossings.AtJunction(roads, node);
        if (arms.Count > 0)
        {
            TrafficSignal? signal = roads.SignalAt(node);
            Junction? junction = signal is null ? null : Junction.At(roads, node);
            foreach ((JunctionArm arm, double distance) in arms.OrderBy(arm => arm.Key.Segment.Value).ThenBy(arm => arm.Key.AtStart))
            {
                bool? walk = junction?.IsWalk(arm, signal!, seconds, out _, out _);
                found.Add(new CrossingLook(arm, walk is not null, walk == true, distance));
            }
        }
        else if (Crossings.BetweenJunctions(roads, node))
        {
            SegmentId id = roads.RoadsAt(node).MinBy(segment => segment.Value);
            bool button = IsPushButton(roads, node);
            found.Add(new CrossingLook(
                new JunctionArm(id, roads.GetSegment(id).Start == node), button, button && PushStageAt(node) == PushStage.Walk, 0));
        }

        return found;
    }

    private Func<NodeId, NodeCrossings?> CrossingPlacesFor(RoadNetwork roads)
    {
        if (_placesOf != (roads, roads.Version))
        {
            _places.Clear();
            _placesOf = (roads, roads.Version);
        }

        return node =>
        {
            if (!_places.TryGetValue(node, out NodeCrossings? places))
            {
                IReadOnlyDictionary<JunctionArm, double> arms = Crossings.AtJunction(roads, node);
                _places[node] = places = arms.Count > 0 ? new NodeCrossings(arms)
                    : Crossings.BetweenJunctions(roads, node) ? new NodeCrossings((IReadOnlyDictionary<JunctionArm, double>?)null)
                    : null;
            }

            return places;
        };
    }

    private void StepWalkers(RoadNetwork roads, List<Agent> walkers, List<Agent> vehicles, double deltaSeconds)
    {
        _closed.Clear();
        _occupied.Clear();
        StepPushButtons(roads, walkers);
        var unstoppable = new Unstoppable(this, roads, vehicles, deltaSeconds);
        foreach (Agent agent in walkers)
        {
            StepWalker(roads, agent, unstoppable, deltaSeconds);
        }

        Func<NodeId, NodeCrossings?> places = CrossingPlacesFor(roads);
        foreach ((NodeId node, PushState state) in _push)
        {
            if (state.Stage != PushStage.Vehicles)
            {
                _closed.Add(new CrossingKey(node, 0));
            }
        }

        foreach (Agent agent in walkers)
        {
            if (agent is not { State: AgentState.Travelling, Walk: { } walk, Speed: > 0 }
                || walk.Steps[agent.WalkStep].Edge is not { Kind: WalkEdgeKind.Crossing, Crossing: { } node } edge
                || places(node) is not { } there)
            {
                continue;
            }

            CrossingKey key = there.Key(node, edge.Segment);
            if (agent.IsOnCrossing)
            {
                _closed.Add(key);
                _occupied.Add(key);
            }
            else if (agent.KerbSeconds >= PersonPatienceSeconds && !IsVehiclesTurn(key)
                && WalkLightAt(roads, key, edge) is not false)
            {
                _closed.Add(key);
            }
        }
    }

    private void StepPushButtons(RoadNetwork roads, List<Agent> walkers)
    {
        foreach (NodeId node in _push.Keys.Where(node => !IsPushButton(roads, node)).ToList())
        {
            _push.Remove(node);
        }

        HashSet<NodeId>? wanted = null;
        foreach (Agent agent in walkers)
        {
            // Those that waited at the kerb in the last step have pressed the button.
            if (agent is { KerbSeconds: > 0, Walk: { } walk }
                && walk.Steps[agent.WalkStep].Edge.Crossing is { } node)
            {
                (wanted ??= []).Add(node);
            }
        }

        foreach ((NodeId node, Crossing crossing) in roads.MarkedCrossings)
        {
            if (crossing.Kind != CrossingKind.Signalled || !IsPushButton(roads, node))
            {
                continue;
            }

            if (!_push.TryGetValue(node, out PushState state))
            {
                state = new PushState(PushStage.Vehicles, _seconds - PushGreenSeconds);
            }

            double since = _seconds - state.Since;
            PushStage next = state.Stage switch
            {
                PushStage.Vehicles when since >= PushGreenSeconds && wanted?.Contains(node) == true => PushStage.Amber,
                PushStage.Amber when since >= TrafficSignal.AmberSeconds => PushStage.Walk,
                PushStage.Walk when since >= PushWalkSeconds(roads, node) => PushStage.Clear,
                PushStage.Clear when since >= PushClearSeconds => PushStage.Vehicles,
                _ => state.Stage,
            };
            _push[node] = next == state.Stage ? state : new PushState(next, _seconds);
        }
    }

    private static bool IsPushButton(RoadNetwork roads, NodeId node) =>
        roads.CrossingAt(node) is { Kind: CrossingKind.Signalled } && Crossings.BetweenJunctions(roads, node);

    // How long the walk light of a push-button crossing shows.
    private static double PushWalkSeconds(RoadNetwork roads, NodeId node)
    {
        double width = 0;
        foreach (SegmentId id in roads.RoadsAt(node))
        {
            RoadSegment segment = roads.GetSegment(id);
            width = Math.Max(width, Crossings.PavementOffset(segment.LanesForward) + Crossings.PavementOffset(segment.LanesBackward));
        }

        return (width / Agent.DefaultPersonSpeed) + PushSpareSeconds;
    }

    // Whether a crossing's walk light shows, or null if it has none, so is crossed as a zebra is.
    private bool? WalkLightAt(RoadNetwork roads, CrossingKey key, WalkEdge edge) =>
        WalkLightAt(roads, key, edge, out _, out _);

    private bool? WalkLightAt(RoadNetwork roads, CrossingKey key, WalkEdge edge, out double into, out double left)
    {
        into = left = 0;
        if (_push.TryGetValue(key.Node, out PushState state))
        {
            if (state.Stage != PushStage.Walk)
            {
                return false;
            }

            into = _seconds - state.Since;
            left = PushWalkSeconds(roads, key.Node) - into;
            return true;
        }

        if (roads.SignalAt(key.Node) is not { } signal || Junction.At(roads, key.Node) is not { } junction)
        {
            return null;
        }

        bool atStart = roads.GetSegment(edge.Segment).Start == key.Node;
        return junction.IsWalk(new JunctionArm(edge.Segment, atStart), signal, _seconds, out into, out left);
    }

    private bool IsVehiclesTurn(CrossingKey key) =>
        _vehicleWaits.TryGetValue(key, out var wait) && (wait.Waited >= VehiclePatienceSeconds || _seconds < wait.TurnUntil);

    // Whether a person at the kerb may step on to a crossing now.
    private bool MayCross(RoadNetwork roads, Agent agent, WalkStep step, Unstoppable vehicles)
    {
        WalkEdge edge = step.Edge;
        if (edge.Crossing is not { } node || CrossingPlacesFor(roads)(node) is not { } places)
        {
            return true; // No road arm here to be crossed.
        }

        CrossingKey key = places.Key(node, edge.Segment);
        bool? light = WalkLightAt(roads, key, edge, out double into, out double left);
        if (light is { } shows)
        {
            if (!shows || (left < step.Length / agent.Speed && into >= WalkStartSeconds))
            {
                return false;
            }
        }
        else if (IsVehiclesTurn(key))
        {
            return false;
        }

        return !vehicles.Contains(key);
    }

    // Vehicles wait their turn only for people who are on a crossing: not for those still waiting at the kerb.
    private void CountCrossingWaits(HashSet<CrossingKey> held, double deltaSeconds)
    {
        held.IntersectWith(_occupied);
        foreach (CrossingKey key in held)
        {
            (double waited, double turn) = _vehicleWaits.GetValueOrDefault(key);
            waited += deltaSeconds;
            _vehicleWaits[key] = (waited, waited >= VehiclePatienceSeconds ? _seconds + VehicleTurnSeconds : turn);
        }

        foreach (CrossingKey key in _vehicleWaits.Keys.Where(key => !held.Contains(key)).ToList())
        {
            (_, double turn) = _vehicleWaits[key];
            if (turn > _seconds)
            {
                _vehicleWaits[key] = (0, turn);
            }
            else
            {
                _vehicleWaits.Remove(key);
            }
        }
    }

    /// <summary>A crossing on a vehicle's way.</summary>
    /// <param name="Key">Which it is.</param>
    /// <param name="Ahead">How far its middle is ahead of the vehicle's front, in metres; negative once passed.</param>
    private readonly record struct Passage(CrossingKey Key, double Ahead);

    // The crossings on a vehicle's way, from those its length may still be over to those within a distance ahead.
    private static void PassagesOf(
        Agent agent, Func<NodeId, NodeCrossings?> places, double length, double reach, List<Passage> found)
    {
        found.Clear();
        IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
        double behind = -(length + Crossings.HalfWidth);
        int first = Math.Max(0, agent.StepIndex - 1);
        double start = -agent.DistanceOnStep; // How far ahead the step starts.
        if (first < agent.StepIndex)
        {
            start -= steps[first].Length;
        }

        if (first == 0 && places(steps[0].From) is { } origin)
        {
            Add(origin, steps[0].From, OutBy(steps[0]), start, +1);
        }

        double end = start;
        for (int i = first; i < steps.Count; i++)
        {
            if (agent.EndsShort(i))
            {
                // It leaves the road short of the node, but maybe over the crossing on the way in.
                if (places(steps[i].To) is { } before && before.Arms is not null)
                {
                    double line = end + steps[i].Length - before.Arms.GetValueOrDefault(InBy(steps[i]));
                    if (line < end + agent.EndOf(i))
                    {
                        Add(before, steps[i].To, InBy(steps[i]), end + steps[i].Length, -1);
                    }
                }

                break;
            }

            end += steps[i].Length;
            if (places(steps[i].To) is { } there)
            {
                Add(there, steps[i].To, InBy(steps[i]), end, -1);
                if (there.Arms is not null && i + 1 < steps.Count)
                {
                    Add(there, steps[i].To, OutBy(steps[i + 1]), end, +1);
                }
            }

            if (end >= reach + MaxCrossingDistance)
            {
                break;
            }
        }

        void Add(NodeCrossings there, NodeId node, JunctionArm arm, double at, int side)
        {
            double offset = there.Arms is null ? 0 : there.Arms.GetValueOrDefault(arm);
            double ahead = at + (side * offset);
            if (ahead > behind && ahead - Crossings.StopBefore <= reach)
            {
                found.Add(new Passage(there.Key(node, arm.Segment), ahead));
            }
        }
    }

    // Farther than any crossing is from its node.
    private const double MaxCrossingDistance = 60;

    /// <summary>
    /// The crossings that a moving vehicle is on, or too close to stop short of, or is taking a junction to leave by.
    /// Nobody steps on to one of those. Found once a step, and only if someone is at a kerb.
    /// </summary>
    private sealed class Unstoppable(AgentTechnique technique, RoadNetwork roads, List<Agent> vehicles, double deltaSeconds)
    {
        private HashSet<CrossingKey>? _keys;

        public bool Contains(CrossingKey key) => (_keys ??= Find()).Contains(key);

        private HashSet<CrossingKey> Find()
        {
            var keys = new HashSet<CrossingKey>();
            Func<NodeId, NodeCrossings?> places = technique.CrossingPlacesFor(roads);
            var passages = new List<Passage>();
            double length = technique.Options.VehicleLength;
            double braking = technique.Options.Deceleration;
            foreach (Agent agent in vehicles)
            {
                // Standing vehicles never stop a person.
                if (agent.State != AgentState.Travelling || agent.Velocity <= StandingSpeed || agent.IsPullingOut)
                {
                    continue;
                }

                double needed = Driving.BrakingDistance(agent.Velocity, braking, deltaSeconds);
                PassagesOf(agent, places, length, needed, passages);
                foreach (Passage passage in passages)
                {
                    if (needed > passage.Ahead - Crossings.StopBefore + Epsilon)
                    {
                        keys.Add(passage.Key);
                    }
                }

                foreach (JunctionHold hold in agent.Holds)
                {
                    if (hold.Movement.Out is { } arm && hold.ToNode > -Epsilon && places(hold.Node) is { } there)
                    {
                        keys.Add(there.Key(hold.Node, arm.Segment));
                    }
                }
            }

            return keys;
        }
    }

    private sealed partial class Traffic
    {
        private readonly HashSet<CrossingKey> _held = [];
        private readonly List<Passage> _passages = [];

        /// <summary>The crossings closed to vehicles this step.</summary>
        public required HashSet<CrossingKey> Crossings { get; init; }

        /// <summary>Where the crossings at a node are.</summary>
        public required Func<NodeId, NodeCrossings?> CrossingsOf { get; init; }

        /// <summary>The crossings that people on them held a vehicle at, this step.</summary>
        public HashSet<CrossingKey> HeldAtCrossings => _held;

        // Whether a movement through a node goes over a closed crossing.
        private bool IsClosed(NodeId node, Movement movement)
        {
            if (Crossings.Count == 0 || CrossingsOf(node) is not { } places)
            {
                return false;
            }

            return (movement.In is { } from && Crossings.Contains(places.Key(node, from.Segment)))
                || (movement.Out is { } to && Crossings.Contains(places.Key(node, to.Segment)));
        }

        private void HoldAt(NodeId node, Movement movement)
        {
            NodeCrossings places = CrossingsOf(node)!;
            foreach (JunctionArm? arm in (ReadOnlySpan<JunctionArm?>)[movement.In, movement.Out])
            {
                if (arm is { } crossed && Crossings.Contains(places.Key(node, crossed.Segment)))
                {
                    _held.Add(places.Key(node, crossed.Segment));
                }
            }
        }

        /// <summary>Cuts a move short of the first closed crossing ahead that the vehicle can still stop at.</summary>
        private double StopAtCrossings(Vehicle vehicle, double travel)
        {
            Agent agent = vehicle.Agent;
            double braking = BrakingDistance(agent.Velocity);
            PassagesOf(agent, CrossingsOf, options.VehicleLength, StoppingDistance(travel / deltaSeconds) + 1, _passages);
            double limited = travel;
            CrossingKey? by = null;
            foreach (Passage passage in _passages)
            {
                double stop = passage.Ahead - Roads.Crossings.StopBefore;
                if (stop >= -Epsilon && braking <= stop + Epsilon && Crossings.Contains(passage.Key)
                    && MaxSpeed(Math.Max(0, stop)) * deltaSeconds < limited)
                {
                    limited = MaxSpeed(Math.Max(0, stop)) * deltaSeconds;
                    by = passage.Key;
                }
            }

            if (by is { } key)
            {
                _held.Add(key);
                vehicle.HeldByRed = true; // Waiting for people is no more a jam than waiting at a light.
            }

            return limited;
        }
    }
}
