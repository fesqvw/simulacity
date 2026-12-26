using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

/// <summary>
/// The agent-based simulation technique (decision 0008): it owns the agents and moves each one along
/// its route at its own speed on every step (decision 0017).
/// </summary>
/// <remarks>
/// Nothing is random and every order is decided by distances and IDs, never by the order agents were
/// added in memory, so the same agents and world always give the same result.
/// <para>
/// <b>Vehicles queue (decision 0021).</b> A vehicle never gets closer than
/// <see cref="AgentOptions.MinimumSpacing"/> to the vehicle ahead of it on its route: it travels as far as
/// its speed allows, or as far as keeps that spacing, whichever is less. Vehicles are indexed by lane (a
/// segment and a direction of travel), rebuilt from the agents' state at the start of every step, so
/// the work is proportional to the number of vehicles. A vehicle looks ahead along its route into the
/// lanes it is about to enter, and moves only after the vehicle it finds there has moved (decision
/// 0024). Otherwise the one nearest the end of its segment moves first (ties by ID), so the result
/// doesn't depend on agent order. Intersections have no priority rules: vehicles in different lanes
/// only wait for each other where they join the same lane, and there the one nearer the node goes first.
/// People ignore all of this and walk through everything.
/// </para>
/// <para>
/// <b>Changes under way (decision 0028).</b> Vehicles plan again when a speed limit changes, agents on a
/// segment that is split carry on along the piece they are on, and a vehicle that traffic holds still
/// for long looks for another way and in the end gives up.
/// </para>
/// </remarks>
public sealed class AgentTechnique : ISimulationTechnique
{
    /// <summary>The least time between two vehicles giving up, so that a freed jam has time to move.</summary>
    private const double GiveUpIntervalSeconds = 10;

    /// <summary>A vehicle that moved less than this in a step, in metres, is standing still.</summary>
    private const double StandstillDistance = 1e-3;

    private readonly List<Agent> _agents = [];
    private int _nextId = 1;
    private double _sinceGiveUp = double.PositiveInfinity;

    /// <summary>Creates a technique with no agents.</summary>
    /// <param name="options">How vehicles keep apart, or the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">The options are out of range.</exception>
    public AgentTechnique(AgentOptions? options = null)
    {
        Options = options ?? new AgentOptions();
        Options.Validate();
    }

    /// <summary>How vehicles keep apart.</summary>
    public AgentOptions Options { get; }

    /// <summary>All agents, in ID order.</summary>
    public IReadOnlyList<Agent> Agents => _agents;

    /// <summary>Puts a new, idle agent at a node.</summary>
    /// <param name="world">The world the agent lives in.</param>
    /// <param name="kind">What the agent is.</param>
    /// <param name="at">The node to put it at.</param>
    /// <param name="speed">Its speed in metres per second, or the default for its kind.</param>
    /// <exception cref="ArgumentException">There is no such node.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The speed is negative or not finite.</exception>
    public Agent AddAgent(World world, AgentKind kind, NodeId at, double? speed = null)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (!world.Roads.ContainsNode(at))
        {
            throw new ArgumentException($"There is no node {at}.", nameof(at));
        }

        var agent = new Agent(new AgentId(_nextId), kind, speed ?? Agent.DefaultSpeedOf(kind), world.Roads.GetNode(at));
        _nextId++;
        _agents.Add(agent);
        return agent;
    }

    /// <summary>
    /// Takes an agent out of the simulation, wherever it is. Its ID is never used again.
    /// </summary>
    /// <returns><see langword="false"/> if the agent isn't in this technique.</returns>
    public bool RemoveAgent(Agent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);

        return _agents.Remove(agent);
    }

    /// <summary>
    /// Sends an agent to a node along the shortest route. An idle or arrived agent starts from the
    /// node it is at. An agent already travelling finishes its current segment first and carries on
    /// from the node at its end. An agent left off the network starts from the node nearest to it.
    /// If it is already at the destination it has arrived.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if the agent is on its way (or there). <see langword="false"/> if there
    /// is no route, in which case the agent keeps doing what it was doing.
    /// </returns>
    public bool Send(World world, Agent agent, NodeId destination)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(agent);

        RoadNetwork roads = world.Roads;
        if (agent.State == AgentState.Travelling && agent.Route is not null && !agent.Route.Steps[agent.StepIndex].IsValidIn(roads))
        {
            StayOnPiece(roads, agent);
        }

        if (agent.State == AgentState.Travelling && agent.Route is { } current && current.Steps[agent.StepIndex].IsValidIn(roads))
        {
            // Finish the current segment, then carry on.
            RouteStep now = current.Steps[agent.StepIndex];
            Route? onward = FindRoute(roads, agent, now.To, destination);
            if (onward is null)
            {
                return false;
            }

            FollowFrom(roads, agent, now, onward);
            agent.RouteCutShort = false;
            agent.WaitingSeconds = 0;
            return true;
        }

        // A parked agent's node may have been removed since it got there.
        NodeId? origin = agent.Node is { } at && roads.ContainsNode(at) ? at : null;
        if (agent.State == AgentState.Travelling)
        {
            // The route can't be followed any more: restart from the nearest end of the broken segment.
            origin = NearestExistingEnd(roads, agent);
        }

        origin ??= Router.FindNearestNode(roads, agent.Position);
        if (origin is not { } from)
        {
            return false;
        }

        Route? route = FindRoute(roads, agent, from, destination);
        if (route is null)
        {
            return false;
        }

        Begin(roads, agent, route);
        return true;
    }

    /// <inheritdoc/>
    public void Step(World world, double deltaSeconds)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds), "The time step must be a finite number of seconds, zero or more.");
        }

        RoadNetwork roads = world.Roads;
        var vehicles = new List<Agent>();
        foreach (Agent agent in _agents)
        {
            agent.CurrentSpeed = 0;
            agent.IsBlocked = false;
            agent.HeldFromAhead = false;
            if (agent.State != AgentState.Travelling)
            {
                if (agent.Node is { } at && !roads.ContainsNode(at))
                {
                    agent.Node = null;
                }

                continue;
            }

            if (!Revalidate(roads, agent) || agent.State != AgentState.Travelling)
            {
                continue;
            }

            if (agent.Kind == AgentKind.Vehicle)
            {
                ReplanForSpeedLimits(roads, agent);
                vehicles.Add(agent);
            }
            else
            {
                (double distance, bool arrives) = Reach(roads, agent, deltaSeconds);
                Walk(roads, agent, arrives ? double.PositiveInfinity : distance, deltaSeconds);
            }
        }

        MoveVehicles(roads, vehicles, deltaSeconds);
        DealWithJams(roads, vehicles, deltaSeconds);
    }

    /// <summary>
    /// A vehicle whose route was planned under other speed limits finishes its current segment and
    /// takes the route that is now quickest from there (decision 0028).
    /// </summary>
    private static void ReplanForSpeedLimits(RoadNetwork roads, Agent agent)
    {
        if (agent.PlannedSpeedLimits == roads.SpeedLimitVersion)
        {
            return;
        }

        agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
        RouteStep now = agent.Route!.Steps[agent.StepIndex];
        if (!agent.RouteCutShort && FindRoute(roads, agent, now.To, agent.Route.End) is { } onward)
        {
            FollowFrom(roads, agent, now, onward);
        }
    }

    /// <summary>
    /// Vehicles that have stood still for long look for a way round the segment ahead, and if that
    /// isn't enough one of them at a time gives up (decision 0028).
    /// </summary>
    private void DealWithJams(RoadNetwork roads, List<Agent> vehicles, double deltaSeconds)
    {
        _sinceGiveUp += deltaSeconds;
        Agent? worst = null;
        foreach (Agent agent in vehicles)
        {
            if (agent.State != AgentState.Travelling || agent.WaitingSeconds <= 0)
            {
                continue;
            }

            double every = Options.RerouteAfterSeconds;
            if (agent.HeldFromAhead
                && Math.Floor(agent.WaitingSeconds / every) > Math.Floor((agent.WaitingSeconds - deltaSeconds) / every))
            {
                GoRound(roads, agent);
            }

            if (agent.WaitingSeconds >= Options.GiveUpAfterSeconds
                && (worst is null || agent.WaitingSeconds > worst.WaitingSeconds
                    || (agent.WaitingSeconds == worst.WaitingSeconds && agent.Id.Value < worst.Id.Value)))
            {
                worst = agent;
            }
        }

        if (worst is null || _sinceGiveUp < GiveUpIntervalSeconds || NearestExistingEnd(roads, worst) is not { } node)
        {
            return;
        }

        _sinceGiveUp = 0;
        Stop(roads, worst, AgentState.Idle, node);
        worst.GaveUp = true;
        worst.CurrentSpeed = 0;
        worst.IsBlocked = false;
    }

    /// <summary>Takes another way from the end of the current segment that leaves out the next one, if there is one.</summary>
    private static void GoRound(RoadNetwork roads, Agent agent)
    {
        Route route = agent.Route!;
        if (agent.RouteCutShort || agent.StepIndex + 1 >= route.Steps.Count)
        {
            return;
        }

        RouteStep now = route.Steps[agent.StepIndex];
        SegmentId next = route.Steps[agent.StepIndex + 1].Segment;
        RouteCost cost = agent.Speed > 0 ? RouteCost.TravelTime(agent.Speed) : RouteCost.Length;
        if (Router.FindRoute(roads, now.To, route.End, cost, next) is { } onward)
        {
            FollowFrom(roads, agent, now, onward);
        }
    }

    /// <summary>Gives the agent the route that finishes its current step and then goes <paramref name="onward"/>.</summary>
    private static void FollowFrom(RoadNetwork roads, Agent agent, RouteStep now, Route? onward)
    {
        agent.Route = new Route(now.From, [now, .. onward?.Steps ?? []]);
        agent.StepIndex = 0;
        agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
    }

    /// <summary>
    /// For an agent whose current segment was split: puts it on the piece where it is, with the rest of
    /// the pieces and then the rest of its old route ahead of it (decision 0028). Does nothing if the
    /// segment wasn't split, or the piece it was on has been removed since.
    /// </summary>
    private static void StayOnPiece(RoadNetwork roads, Agent agent)
    {
        Route route = agent.Route!;
        RouteStep old = route.Steps[agent.StepIndex];
        if (roads.PiecesOf(old.Segment) is not { } pieces)
        {
            return;
        }

        RouteStep[] steps =
        [
            .. (old.Forward ? pieces : pieces.Reverse()).Select(piece => new RouteStep(
                piece.Id,
                old.Forward ? piece.Start : piece.End,
                old.Forward ? piece.End : piece.Start,
                piece.Length,
                old.Forward,
                old.Seconds * (piece.Length / old.Length))),
        ];

        // Splitting keeps the road where it was, give or take the height change at a new junction.
        const double reach = RoadNetwork.MeetingHeightTolerance + RoadNetwork.SnapDistance;
        int on = -1;
        (double Along, double DistanceSquared) best = (0, reach * reach);
        for (int i = 0; i < steps.Length; i++)
        {
            if (!steps[i].IsValidIn(roads))
            {
                continue;
            }

            var nearest = Polyline.Nearest(roads.PolylineOf(steps[i].Segment), agent.Position, reverse: !steps[i].Forward);
            if (nearest.DistanceSquared < best.DistanceSquared)
            {
                (on, best) = (i, nearest);
            }
        }

        if (on < 0)
        {
            return;
        }

        agent.Route = new Route(steps[on].From, [.. steps.Skip(on), .. route.Steps.Skip(agent.StepIndex + 1)]);
        agent.StepIndex = 0;
        agent.DistanceOnStep = best.Along;
        Place(roads, agent);
    }

    /// <summary>
    /// The speed an agent would like to travel at along a step, in metres per second. The one place
    /// that decides it. A vehicle is held to the segment's speed limit if it has one; people on foot
    /// ignore limits (decision 0022).
    /// </summary>
    private static double DesiredSpeed(RoadNetwork roads, Agent agent, RouteStep step) =>
        agent.Kind == AgentKind.Vehicle && agent.Speed > 0 && roads.ContainsSegment(step.Segment)
            ? roads.SpeedOn(step.Segment, agent.Speed)
            : agent.Speed;

    /// <summary>
    /// The shortest route for a person, and the quickest for a vehicle at its own speed, allowing for
    /// the speed limits on the way (decision 0022).
    /// </summary>
    private static Route? FindRoute(RoadNetwork roads, Agent agent, NodeId from, NodeId to) =>
        agent.Kind == AgentKind.Vehicle && agent.Speed > 0
            ? Router.FindRoute(roads, from, to, RouteCost.TravelTime(agent.Speed))
            : Router.FindRoute(roads, from, to);

    /// <summary>A lane: a segment, travelled in one direction.</summary>
    private readonly record struct LaneKey(int Segment, bool Forward)
    {
        public static LaneKey Of(RouteStep step) => new(step.Segment.Value, step.Forward);
    }

    private enum Turn
    {
        Waiting,
        OnStack,
        Moved,
    }

    /// <summary>A travelling vehicle during one step.</summary>
    private sealed class Vehicle(Agent agent, Lane lane, double furthest)
    {
        public Agent Agent { get; } = agent;

        /// <summary>The lane it was in at the start of the step, and its slot there.</summary>
        public Lane Lane { get; } = lane;

        public int Slot { get; } = lane.Members.Count;

        /// <summary>No step takes it further than this, in metres.</summary>
        public double Furthest { get; } = furthest;

        public Turn Turn { get; set; }

        /// <summary>
        /// Set to break a circle of vehicles each waiting for the next: it moves without waiting for
        /// vehicles in other lanes, seeing them where they are.
        /// </summary>
        public bool GoesFirst { get; set; }
    }

    /// <summary>
    /// The vehicles in a lane, front to back. <see cref="Members"/> starts as the vehicles that were in the
    /// lane at the start of the step, in order. A vehicle that leaves its slot is nulled, and one that
    /// enters is added at the back: it must keep its spacing from the one that was last, so it is
    /// behind them all.
    /// </summary>
    private sealed class Lane(LaneKey key)
    {
        public LaneKey Key { get; } = key;

        public List<Vehicle?> Members { get; } = [];

        /// <summary>The first slot that might still hold a vehicle.</summary>
        public int Head { get; set; }

        /// <summary>The vehicle furthest back (using its current position), or <see langword="null"/> if the lane is empty.</summary>
        public Vehicle? Tail => Ahead(Members.Count);

        /// <summary>The nearest vehicle ahead of a slot, or <see langword="null"/> if it is the front one.</summary>
        public Vehicle? Ahead(int slot)
        {
            for (int i = slot - 1; i >= Head; i--)
            {
                if (Members[i] is { } vehicle)
                {
                    return vehicle;
                }
            }

            return null;
        }

        public void Remove(int slot)
        {
            Members[slot] = null;
            while (Head < Members.Count && Members[Head] is null)
            {
                Head++;
            }
        }
    }

    /// <summary>The lanes, and who is about to enter each, while the vehicles move for one step.</summary>
    private sealed class Traffic(RoadNetwork roads, double spacing, double deltaSeconds)
    {
        private readonly Dictionary<LaneKey, Lane> _lanes = [];

        // For each lane, the vehicles that could be within the spacing of entering it during this step,
        // with how far each had to go to its start, nearest first (ties by ID). That order says who
        // goes first where lanes merge.
        private readonly Dictionary<LaneKey, List<(double Distance, Vehicle Vehicle)>> _approaching = [];

        private Lane LaneAt(RouteStep step)
        {
            LaneKey key = LaneKey.Of(step);
            if (!_lanes.TryGetValue(key, out Lane? lane))
            {
                _lanes[key] = lane = new Lane(key);
            }

            return lane;
        }

        public void Run(List<Agent> agents)
        {
            // Nearest the end of its segment first, then lowest ID. Within a lane that is the order along it.
            static double Remaining(Agent agent) => agent.Route!.Steps[agent.StepIndex].Length - agent.DistanceOnStep;
            agents.Sort((a, b) =>
            {
                int byDistance = Remaining(a).CompareTo(Remaining(b));
                return byDistance != 0 ? byDistance : a.Id.Value.CompareTo(b.Id.Value);
            });

            var vehicles = new List<Vehicle>(agents.Count);
            var order = new Dictionary<Vehicle, int>(agents.Count);
            foreach (Agent agent in agents)
            {
                Lane lane = LaneAt(agent.Route!.Steps[agent.StepIndex]);
                var vehicle = new Vehicle(agent, lane, agent.Speed * deltaSeconds);
                lane.Members.Add(vehicle);
                order[vehicle] = vehicles.Count;
                vehicles.Add(vehicle);
                Approach(vehicle);
            }

            foreach (List<(double Distance, Vehicle Vehicle)> list in _approaching.Values)
            {
                list.Sort(static (a, b) =>
                {
                    int byDistance = a.Distance.CompareTo(b.Distance);
                    return byDistance != 0 ? byDistance : a.Vehicle.Agent.Id.Value.CompareTo(b.Vehicle.Agent.Id.Value);
                });
            }

            // Each vehicle moves after the ones it has to see in their new places. A stack rather than
            // recursion, because a queue can be thousands long.
            var stack = new List<Vehicle>();
            foreach (Vehicle first in vehicles)
            {
                if (first.Turn == Turn.Moved)
                {
                    continue;
                }

                Push(stack, first);
                while (stack.Count > 0)
                {
                    Vehicle vehicle = stack[^1];
                    Vehicle? before = WaitsFor(vehicle);
                    if (before is null)
                    {
                        Move(vehicle);
                        vehicle.Turn = Turn.Moved;
                        stack.RemoveAt(stack.Count - 1);
                    }
                    else if (before.Turn == Turn.Waiting)
                    {
                        Push(stack, before);
                    }
                    else
                    {
                        BreakCircle(stack, before, order);
                    }
                }
            }
        }

        private static void Push(List<Vehicle> stack, Vehicle vehicle)
        {
            vehicle.Turn = Turn.OnStack;
            stack.Add(vehicle);
        }

        /// <summary>
        /// The stack from <paramref name="again"/> up is a circle of vehicles each waiting for the next. A
        /// lane's own order can't be circular, so some of them wait for a vehicle in another lane. The
        /// first of those in the usual order stops waiting.
        /// </summary>
        private static void BreakCircle(List<Vehicle> stack, Vehicle again, Dictionary<Vehicle, int> order)
        {
            int chosen = -1;
            for (int i = stack.IndexOf(again); i < stack.Count; i++)
            {
                Vehicle waitedFor = i + 1 < stack.Count ? stack[i + 1] : again;
                if (stack[i].Lane != waitedFor.Lane && (chosen < 0 || order[stack[i]] < order[stack[chosen]]))
                {
                    chosen = i;
                }
            }

            stack[chosen].GoesFirst = true;
            while (stack.Count > chosen + 1)
            {
                stack[^1].Turn = Turn.Waiting;
                stack.RemoveAt(stack.Count - 1);
            }
        }

        private void Approach(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < spacing + vehicle.Furthest; i++)
            {
                LaneKey key = LaneKey.Of(steps[i]);
                if (!_approaching.TryGetValue(key, out List<(double, Vehicle)>? list))
                {
                    _approaching[key] = list = [];
                }

                list.Add((offset, vehicle));
                offset += steps[i].Length;
            }
        }

        /// <summary>A vehicle that has to move before this one can, or <see langword="null"/> if there is none.</summary>
        private Vehicle? WaitsFor(Vehicle vehicle)
        {
            if (vehicle.Lane.Ahead(vehicle.Slot) is { } leader)
            {
                if (leader.Turn != Turn.Moved)
                {
                    return leader;
                }
            }
            else if (!vehicle.GoesFirst && LastAhead(vehicle) is { Vehicle.Turn: not Turn.Moved } next)
            {
                return next.Vehicle;
            }

            if (vehicle.GoesFirst)
            {
                return null;
            }

            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset <= vehicle.Furthest; i++)
            {
                foreach (Vehicle other in GoingBefore(vehicle, LaneKey.Of(steps[i]), offset))
                {
                    if (other.Turn != Turn.Moved)
                    {
                        return other;
                    }
                }

                offset += steps[i].Length;
            }

            return null;
        }

        /// <summary>
        /// The vehicles from other lanes that go into a lane before this one does, because they started
        /// nearer to it.
        /// </summary>
        private IEnumerable<Vehicle> GoingBefore(Vehicle vehicle, LaneKey key, double distance)
        {
            if (!_approaching.TryGetValue(key, out List<(double Distance, Vehicle Vehicle)>? list))
            {
                yield break;
            }

            foreach ((double theirs, Vehicle other) in list)
            {
                if (theirs > distance || (theirs == distance && other.Agent.Id.Value >= vehicle.Agent.Id.Value))
                {
                    yield break;
                }

                if (other.Lane != vehicle.Lane)
                {
                    yield return other;
                }
            }
        }

        /// <summary>
        /// For the front vehicle of its lane, the last vehicle of the first lane further along its route
        /// that has any, and how far away that lane starts.
        /// </summary>
        private (Vehicle Vehicle, double Offset)? LastAhead(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset - spacing < vehicle.Furthest; i++)
            {
                if (_lanes.TryGetValue(LaneKey.Of(steps[i]), out Lane? next) && next.Tail is { } tail && tail != vehicle)
                {
                    return (tail, offset);
                }

                offset += steps[i].Length;
            }

            return null;
        }

        /// <summary>
        /// How far a vehicle may travel before it would be closer than the spacing to the vehicle ahead.
        /// Negative if it is already too close. Infinity if nothing it could reach is in the way.
        /// </summary>
        private double RoomAhead(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            if (vehicle.Lane.Ahead(vehicle.Slot) is { } leader)
            {
                return leader.Agent.DistanceOnStep - spacing - agent.DistanceOnStep;
            }

            return LastAhead(vehicle) is { } last
                ? last.Offset + last.Vehicle.Agent.DistanceOnStep - spacing
                : double.PositiveInfinity;
        }

        /// <summary>
        /// Cuts a move short where lanes merge. A vehicle may only pass one that goes before it if it ends
        /// up the spacing clear in front of it; otherwise it stays the spacing farther from the node.
        /// </summary>
        private double GiveWay(Vehicle vehicle, double travel)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            bool cut = true;
            while (cut)
            {
                cut = false;
                double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
                for (int i = agent.StepIndex + 1; i < steps.Count && offset <= travel && !cut; i++)
                {
                    LaneKey key = LaneKey.Of(steps[i]);
                    foreach (Vehicle other in GoingBefore(vehicle, key, offset))
                    {
                        if (DistanceTo(other.Agent, key) is { } theirs && travel - offset < spacing - theirs)
                        {
                            travel = Math.Max(0, offset - theirs - spacing);
                            cut = true;
                            break;
                        }
                    }

                    offset += steps[i].Length;
                }
            }

            return travel;
        }

        /// <summary>
        /// How far an agent now is from entering a lane, if that is less than the spacing; otherwise
        /// (or if it is already in it, or past it) <see langword="null"/>.
        /// </summary>
        private double? DistanceTo(Agent agent, LaneKey key)
        {
            if (agent.State != AgentState.Travelling)
            {
                return null;
            }

            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < spacing; i++)
            {
                if (LaneKey.Of(steps[i]) == key)
                {
                    return offset;
                }

                offset += steps[i].Length;
            }

            return null;
        }

        private void Move(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            (double wanted, bool arrives) = Reach(roads, agent, deltaSeconds);
            double travel = GiveWay(vehicle, Math.Min(wanted, Math.Max(0, RoomAhead(vehicle))));
            agent.IsBlocked = travel < wanted - BlockedTolerance;
            bool standing = agent.IsBlocked && travel < StandstillDistance;
            agent.WaitingSeconds = standing ? agent.WaitingSeconds + deltaSeconds : 0;
            agent.HeldFromAhead = standing && vehicle.Lane.Ahead(vehicle.Slot) is null;

            int startStep = agent.StepIndex;
            Walk(roads, agent, arrives && !agent.IsBlocked ? double.PositiveInfinity : travel, deltaSeconds);

            if (agent.State != AgentState.Travelling || agent.StepIndex != startStep)
            {
                vehicle.Lane.Remove(vehicle.Slot);
                if (agent.State == AgentState.Travelling)
                {
                    LaneAt(agent.Route!.Steps[agent.StepIndex]).Members.Add(vehicle);
                }
            }
        }
    }

    private void MoveVehicles(RoadNetwork roads, List<Agent> vehicles, double deltaSeconds) =>
        new Traffic(roads, Options.MinimumSpacing, deltaSeconds).Run(vehicles);

    /// <summary>A vehicle is only called blocked if it was held up by more than this many metres.</summary>
    private const double BlockedTolerance = 1e-9;

    /// <summary>
    /// How far a travelling agent would get in <paramref name="deltaSeconds"/> with nothing in the way,
    /// spending the time at each segment's pace, and whether that takes it to the end of its route.
    /// </summary>
    private static (double Distance, bool Arrives) Reach(RoadNetwork roads, Agent agent, double deltaSeconds)
    {
        IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
        double time = deltaSeconds;
        double distance = 0;
        double along = agent.DistanceOnStep;
        for (int i = agent.StepIndex; i < steps.Count; i++)
        {
            double speed = DesiredSpeed(roads, agent, steps[i]);
            double remaining = steps[i].Length - along;
            if (speed * time < remaining)
            {
                return (distance + (speed * time), false);
            }

            distance += remaining;
            time = speed > 0 ? Math.Max(0, time - (remaining / speed)) : 0;
            along = 0;
        }

        return (distance, true);
    }

    /// <summary>
    /// Moves a travelling agent along its route by <paramref name="distance"/> metres. It arrives if it
    /// runs out of route; the distance beyond the end is discarded.
    /// </summary>
    private static void Walk(RoadNetwork roads, Agent agent, double distance, double deltaSeconds)
    {
        Route route = agent.Route!;
        double moved = 0;

        while (agent.State == AgentState.Travelling)
        {
            RouteStep step = route.Steps[agent.StepIndex];
            double remaining = step.Length - agent.DistanceOnStep;
            if (distance < remaining)
            {
                agent.DistanceOnStep += distance;
                moved += distance;
                break;
            }

            distance -= remaining;
            moved += remaining;
            agent.StepIndex++;
            agent.DistanceOnStep = 0;
            if (agent.StepIndex >= route.Steps.Count)
            {
                Stop(roads, agent, agent.RouteCutShort ? AgentState.Idle : AgentState.Arrived, step.To);
            }
        }

        agent.CurrentSpeed = deltaSeconds > 0 ? moved / deltaSeconds : 0;
        if (agent.State == AgentState.Travelling)
        {
            Place(roads, agent);
        }
    }

    /// <summary>
    /// Makes sure the rest of the agent's route still exists, and repairs it if not. The rule
    /// (decision 0017):
    /// <list type="bullet">
    /// <item>If a later segment is gone, the agent finishes its current segment and reroutes to the
    /// same destination from the node at its end; if there's no way, it ends the route there and idles.</item>
    /// <item>If its current segment was split, it carries on along the piece it is on (decision 0028).</item>
    /// <item>If its current segment is otherwise gone, it is moved to the nearer end of that segment (the start
    /// if equally near) and reroutes from there; if there's no way, it idles there.</item>
    /// </list>
    /// </summary>
    /// <returns><see langword="false"/> if the agent can't move this step.</returns>
    private static bool Revalidate(RoadNetwork roads, Agent agent)
    {
        Route route = agent.Route!;
        int broken = route.FirstInvalidStep(roads, agent.StepIndex);
        if (broken == agent.StepIndex)
        {
            StayOnPiece(roads, agent);
            route = agent.Route!;
            broken = route.FirstInvalidStep(roads, agent.StepIndex);
        }

        if (broken < 0)
        {
            return true;
        }

        NodeId destination = route.End;
        if (broken > agent.StepIndex)
        {
            RouteStep now = route.Steps[agent.StepIndex];
            Route? onward = FindRoute(roads, agent, now.To, destination);
            FollowFrom(roads, agent, now, onward);
            agent.RouteCutShort = onward is null;
            return true;
        }

        NodeId? snapped = NearestExistingEnd(roads, agent);
        if (snapped is not { } node)
        {
            agent.Route = null;
            agent.Node = null;
            agent.State = AgentState.Idle;
            return false;
        }

        Route? rerouted = FindRoute(roads, agent, node, destination);
        if (rerouted is null)
        {
            Stop(roads, agent, AgentState.Idle, node);
            return false;
        }

        Begin(roads, agent, rerouted);
        return agent.State == AgentState.Travelling;
    }

    /// <summary>The nearer end of the agent's current segment that still exists; <see langword="null"/> if neither does.</summary>
    private static NodeId? NearestExistingEnd(RoadNetwork roads, Agent agent)
    {
        RouteStep step = agent.Route!.Steps[agent.StepIndex];
        (NodeId near, NodeId far) = agent.DistanceOnStep * 2 <= step.Length ? (step.From, step.To) : (step.To, step.From);
        return roads.ContainsNode(near) ? near : roads.ContainsNode(far) ? far : null;
    }

    private static void Begin(RoadNetwork roads, Agent agent, Route route)
    {
        agent.Route = route;
        agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
        agent.GaveUp = false;
        agent.WaitingSeconds = 0;
        agent.RouteCutShort = false;
        agent.StepIndex = 0;
        agent.DistanceOnStep = 0;
        if (route.Steps.Count == 0)
        {
            Stop(roads, agent, AgentState.Arrived, route.Start);
            return;
        }

        agent.State = AgentState.Travelling;
        agent.Node = null;
        Place(roads, agent);
    }

    private static void Stop(RoadNetwork roads, Agent agent, AgentState state, NodeId at)
    {
        agent.State = state;
        agent.Route = null;
        agent.RouteCutShort = false;
        agent.WaitingSeconds = 0;
        agent.StepIndex = 0;
        agent.DistanceOnStep = 0;
        agent.Node = at;
        agent.Position = roads.GetNode(at).Position;
    }

    /// <summary>Puts the agent's position and heading on its current step.</summary>
    private static void Place(RoadNetwork roads, Agent agent)
    {
        RouteStep step = agent.Route!.Steps[agent.StepIndex];
        double distance = Math.Min(agent.DistanceOnStep, step.Length);
        PolylineSample sample = Polyline.SampleAt(roads.PolylineOf(step.Segment), distance, reverse: !step.Forward);
        agent.Position = sample.Position;
        agent.Heading = sample.Heading;
    }
}
