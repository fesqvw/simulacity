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
/// that one's length and <see cref="AgentOptions.MinimumGap"/> to the vehicle ahead of it on its route. Vehicles are indexed by lane (of a
/// segment, in a direction of travel), rebuilt from the agents' state at the start of every step, so
/// the work is proportional to the number of vehicles. A vehicle looks ahead along its route into the
/// lanes it is about to enter, and moves only after the vehicle it finds there has moved (decision
/// 0024). Otherwise the one nearest the end of its segment moves first (ties by ID), so the result
/// doesn't depend on agent order.
/// </para>
/// <para>
/// <b>Vehicles speed up and brake (decision 0032).</b> A vehicle gains and loses speed only so fast, follows
/// the one ahead at a distance that grows with its speed, and slows in time for stop lines, lower limits and
/// vehicles in its way. The exceptions: roads or signals changed under it, a vehicle put in front of it or,
/// rarely, a merge where there is no junction can stop it at once.
/// </para>
/// <para>
/// <b>Turns and arrivals (decision 0036).</b> A vehicle slows for a turn at a node or a sharp bend in a road,
/// and brakes to a stand at the end of its route.
/// </para>
/// <para>
/// <b>Junctions (decision 0031).</b> A vehicle takes a junction (a node with three or more road ends) for
/// its movement through it before it comes within <see cref="AgentOptions.JunctionRadius"/> of the node (farther
/// out where the roads are wide, decision 0040), and only if nothing crossing its path holds it, its signal (if any) is green, and it can get clear on the
/// other side. Where several want it in the same step the one with priority goes first. Elsewhere, where
/// lanes merge, the vehicle nearer the node goes first.
/// People take no part in any of this: they walk on pavements and footpaths (decision 0049).
/// </para>
/// <para>
/// <b>Lanes (decision 0039).</b> A vehicle gets into a lane for its next turn, changes lanes where that is safe to
/// get on faster, and never stops to wait for a change.
/// </para>
/// <para>
/// <b>Changes under way (decision 0028).</b> Vehicles plan again when a speed limit changes, agents on a
/// segment that is split carry on along the piece they are on, and a vehicle that traffic holds still
/// for long looks for another way and in the end gives up.
/// </para>
/// </remarks>
public sealed partial class AgentTechnique : ISimulationTechnique
{
    /// <summary>The least time between two vehicles giving up, so that a freed jam has time to move.</summary>
    private const double GiveUpIntervalSeconds = 10;

    /// <summary>
    /// How many times longer a vehicle that has yet to set off waits before it gives up (decision 0043): it is in
    /// nobody's way, so this only ends a wait that nothing else would.
    /// </summary>
    private const double SettingOffPatience = 10;

    /// <summary>
    /// How many times longer than a vehicle on the road looks for a way round, one that can't pull out waits before
    /// it tries the other way along the road (decision 0062).
    /// </summary>
    private const double PullOutPatience = 4;

    /// <summary>A vehicle that moved less than this in a step, in metres, is standing still.</summary>
    private const double StandstillDistance = 1e-3;

    private readonly List<Agent> _agents = [];
    private int _nextId = 1;
    private double _sinceGiveUp = double.PositiveInfinity;
    private double _seconds; // Time simulated so far, which the signals run by.
    private Rings? _rings; // Found as they are needed, and kept until the roads change.
    private Corners? _corners; // The same.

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

        if (kind == AgentKind.Train)
        {
            throw new ArgumentException("Trains are run by lines.", nameof(kind));
        }

        var agent = new Agent(new AgentId(_nextId), kind, speed, world.Roads.GetNode(at)) { Length = LengthOf(kind) };
        _nextId++;
        agent.Queues = Queues;
        _agents.Add(agent);
        if (kind == AgentKind.Person)
        {
            StandOnWalk(world.Roads, agent);
        }

        return agent;
    }

    /// <summary>
    /// A new train. It isn't one of this technique's agents, as the running of the lines moves it, but has an ID
    /// among theirs.
    /// </summary>
    internal Agent NewTrain(AgentKind kind) => new(new AgentId(_nextId++), kind);

    /// <summary>How long an agent of a kind is, in metres.</summary>
    public double LengthOf(AgentKind kind) => kind switch
    {
        AgentKind.Vehicle => Options.VehicleLength,
        AgentKind.Bus => Options.BusLength,
        AgentKind.Tram => Options.TramLength,
        _ => 0,
    };

    // How hard an agent brakes and speeds up, which for a tram is gentler.
    private double BrakingOf(Agent agent) => agent.Kind == AgentKind.Tram ? Options.TramDeceleration : Options.Deceleration;

    // The most room that any vehicle now about needs behind it.
    private double LongestSpacing() =>
        _agents.Aggregate(Options.MinimumSpacing, (most, agent) => Math.Max(most, agent.Length + Options.MinimumGap));

    /// <summary>
    /// Takes an agent out of the simulation, wherever it is. Its ID is never used again.
    /// </summary>
    /// <returns><see langword="false"/> if the agent isn't in this technique.</returns>
    public bool RemoveAgent(Agent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);

        agent.IsRemoved = true;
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
        if (agent.Kind == AgentKind.Person)
        {
            return SendWalking(roads, agent, destination, point: null);
        }

        if (agent.State == AgentState.Travelling && agent.Route is not null && !agent.Route.Steps[agent.StepIndex].IsValidIn(roads))
        {
            StayOnPiece(roads, agent);
        }

        if (agent.State == AgentState.Travelling && !agent.IsPullingOut && agent.Route is { } current && current.Steps[agent.StepIndex].IsValidIn(roads))
        {
            // Finish the current segment, then carry on. One not on the road yet starts again (decision 0044).
            RouteStep now = current.Steps[agent.StepIndex];
            bool offRoad = HasNotSetOff(agent);
            Route? onward = FindRoute(roads, agent, offRoad ? now.From : now.To, destination);
            if (onward is null)
            {
                return false;
            }

            if (offRoad)
            {
                Restart(roads, agent, onward);
            }
            else
            {
                FollowFrom(roads, agent, now, onward);
            }

            agent.Goal = null;
            agent.RouteCutShort = false;
            agent.WaitingSeconds = 0;
            return true;
        }

        // One beside a road sets off from there.
        if (PointOf(roads, agent) is { } point)
        {
            if (PointRouting.ToNode(roads, point, destination, CostAroundQueues(agent), out double start) is not { } away)
            {
                return false;
            }

            // One already waiting to pull out keeps how long it has waited.
            if (agent is { State: AgentState.Travelling, IsPullingOut: true })
            {
                agent.Goal = null;
                Restart(roads, agent, away, start);
                agent.WaitingSeconds = 0;
            }
            else
            {
                Begin(roads, agent, away, goal: null, start);
            }

            return true;
        }

        // A parked agent's node may have been removed since it got there.
        NodeId? origin = agent.Node is { } at && roads.ContainsNode(at) ? at : null;
        if (agent.State == AgentState.Travelling)
        {
            // The route can't be followed any more: restart from the nearest end of the broken segment.
            origin = NearestExistingEnd(roads, agent);
        }

        origin ??= Router.FindNearestRoadNode(roads, agent.Position, CostFor(agent).Mode);
        if (origin is not { } from)
        {
            return false;
        }

        Route? route = Router.FindRoute(roads, from, destination, CostAroundQueues(agent));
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
        var walkers = new List<Agent>();
        foreach (Agent agent in _agents)
        {
            agent.CurrentSpeed = 0;
            agent.IsBlocked = false;
            agent.HeldFromAhead = false;
            agent.IsWaitingToSetOff = false;
            agent.IsAtKerb = false;
            FollowPoints(roads, agent);
            if (agent.State != AgentState.Travelling)
            {
                if (agent.Node is { } at && !roads.ContainsNode(at))
                {
                    agent.Node = null;
                }

                continue;
            }

            if (agent.Kind == AgentKind.Person)
            {
                // One waiting for a bus or riding in one is moved by the running of the lines.
                if (agent.Walk is not null)
                {
                    walkers.Add(agent);
                }

                continue;
            }

            if (!Revalidate(roads, agent) || agent.State != AgentState.Travelling)
            {
                continue;
            }

            ReplanForSpeedLimits(roads, agent, deltaSeconds);
            vehicles.Add(agent);
        }

        // People first, so that vehicles know who is on the road before they move.
        StepWalkers(roads, walkers, vehicles, deltaSeconds);
        MoveVehicles(roads, vehicles, deltaSeconds);
        CountQueues(vehicles);
        ReplanForQueues(roads, vehicles, deltaSeconds);
        DealWithJams(roads, vehicles, deltaSeconds);
        _seconds += deltaSeconds;
    }

    /// <summary>
    /// A vehicle whose route was planned under other speed limits finishes its current segment and
    /// takes the route that is now quickest from there (decision 0028). One that would turn back at that end,
    /// too close and fast to do so safely, keeps its route and chooses again later (decision 0047).
    /// </summary>
    private void ReplanForSpeedLimits(RoadNetwork roads, Agent agent, double deltaSeconds)
    {
        if (agent.PlannedSpeedLimits == roads.SpeedLimitVersion || agent.Holds.Count > 0) // Not while in a junction.
        {
            return;
        }

        RouteStep now = agent.Route!.Steps[agent.StepIndex];
        if (agent.RouteCutShort)
        {
            agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
            return;
        }

        // Not on the road yet, it has nothing to finish (decision 0044).
        if (HasNotSetOff(agent))
        {
            agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
            ChooseAgain(roads, agent);
            return;
        }

        if (!Queues.IsEmpty)
        {
            // Among queues the new way may differ a lot from the old, so it starts further on (decision 0069).
            TakeAnotherWayAhead(roads, agent, deltaSeconds);
        }
        else if (!agent.EndsShort(agent.StepIndex) && Onward(roads, agent, now) is { } onward)
        {
            // Turning back, it could find one standing just round the turn and too near to stop behind.
            double room = Math.Max(0, now.Length - agent.DistanceOnStep - LongestSpacing());
            double braking = Driving.BrakingDistance(agent.Velocity, BrakingOf(agent), deltaSeconds);
            if ((TurnsBack(roads, now, onward) && braking > room + Epsilon)
                || (braking > 0 && !CanStopOnNewWay(agent, onward, braking)))
            {
                return;
            }

            FollowFrom(roads, agent, now, onward);
        }

        agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
    }

    // Whether one that takes another way from the end of its step could still stop behind every vehicle on the part
    // of that way it wasn't already going (decision 0063).
    private bool CanStopOnNewWay(Agent agent, Route onward, double braking)
    {
        IReadOnlyList<RouteStep> old = agent.Route!.Steps;
        double start = old[agent.StepIndex].Length - agent.DistanceOnStep; // How far ahead the step starts.
        bool left = false;
        for (int i = 0; i < onward.Steps.Count && start < braking + LongestSpacing(); i++)
        {
            RouteStep step = onward.Steps[i];
            int was = agent.StepIndex + 1 + i;
            left |= was >= old.Count || old[was].Segment != step.Segment || old[was].Forward != step.Forward;
            if (left)
            {
                foreach (Agent other in _agents)
                {
                    if (other == agent || other is not { State: AgentState.Travelling, IsVehicle: true, IsOffRoad: false, Route: { } route })
                    {
                        continue;
                    }

                    // On it, or holding the junction to come on to it.
                    bool on = route.Steps[other.StepIndex].Segment == step.Segment
                        && route.Steps[other.StepIndex].Forward == step.Forward;
                    double front = on ? other.DistanceOnStep : 0;
                    if (!on)
                    {
                        foreach (JunctionHold hold in other.Holds)
                        {
                            on |= hold.Node == step.From && hold.Movement.Out == OutBy(step) && hold.ToNode > 0;
                        }
                    }

                    if (on && start + front - other.Length - Options.MinimumGap < braking - Epsilon)
                    {
                        return false;
                    }
                }
            }

            start += step.Length;
        }

        return true;
    }

    // Whether going that way means turning back at the end of the current step, where there is no junction.
    private static bool TurnsBack(RoadNetwork roads, RouteStep now, Route onward) =>
        onward.Steps.Count > 0 && onward.Steps[0].Segment == now.Segment && Junction.At(roads, now.To) is null;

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

            // One that can't pull out is slower to think of the other way, and the queue beside it to clear.
            double every = Options.RerouteAfterSeconds * (agent.IsPullingOut ? PullOutPatience : 1);
            // A line's vehicle keeps to its way, and is given much longer before it is taken off it.
            if (agent.Line is null && (agent.HeldFromAhead || agent.IsPullingOut)
                && Math.Floor(agent.WaitingSeconds / every) > Math.Floor((agent.WaitingSeconds - deltaSeconds) / every))
            {
                if (agent.IsPullingOut)
                {
                    SetOffTheOtherWay(roads, agent);
                }
                else
                {
                    GoRound(roads, agent, vehicles);
                }
            }

            // One that isn't on the road yet is waiting its turn, not jammed: leaving would free nothing.
            if (agent.WaitingSeconds >= Options.GiveUpAfterSeconds * (agent.IsOffRoad || agent.Line is not null ? SettingOffPatience : 1)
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
    private void GoRound(RoadNetwork roads, Agent agent, List<Agent> vehicles)
    {
        Route route = agent.Route!;
        if (agent.RouteCutShort || agent.Holds.Count > 0 || agent.StepIndex + 1 >= route.Steps.Count)
        {
            return;
        }

        RouteStep now = route.Steps[agent.StepIndex];
        SegmentId next = route.Steps[agent.StepIndex + 1].Segment;

        // Not on the road yet, it has nothing to finish: it chooses again from where it is (decision 0044).
        if (HasNotSetOff(agent))
        {
            ChooseAgain(roads, agent, next);
            return;
        }

        // It can't count on changing lanes where it stands. So the first time it only goes a way it can turn into
        // from its lane, and after that any way (decision 0043).
        if (Onward(roads, agent, now, next) is { } onward
            && (agent.WaitingSeconds >= 2 * Options.RerouteAfterSeconds || TurnsFromLane(roads, agent, now, onward))
            && !TurnsBackInFront(roads, agent, now, onward, vehicles))
        {
            FollowFrom(roads, agent, now, onward);
        }
    }

    // Whether going that way means turning back where there is no junction, so close in front of one coming the
    // other way into the node that it could not stop (decision 0046).
    private bool TurnsBackInFront(RoadNetwork roads, Agent agent, RouteStep now, Route onward, List<Agent> vehicles)
    {
        if (!TurnsBack(roads, now, onward))
        {
            return false;
        }

        RouteStep back = onward.Steps[0];
        foreach (Agent other in vehicles)
        {
            if (other == agent || other.State != AgentState.Travelling)
            {
                continue;
            }

            IReadOnlyList<RouteStep> steps = other.Route!.Steps;
            double start = -other.DistanceOnStep;
            double stop = agent.Length + Options.MinimumGap + Driving.StoppingDistance(other.Velocity, BrakingOf(other), 1);
            for (int i = other.StepIndex; i < steps.Count && start < stop; i++)
            {
                if (i > other.StepIndex && steps[i].Segment == back.Segment && steps[i].Forward == back.Forward)
                {
                    return true;
                }

                start += steps[i].Length;
            }
        }

        return false;
    }

    /// <summary>Whether the agent is not on the road yet at the start of its route, so has no road to finish.</summary>
    private static bool HasNotSetOff(Agent agent) =>
        agent.IsPullingOut || agent is { IsOffRoad: true, StepIndex: 0, DistanceOnStep: 0, Holds.Count: 0 };

    /// <summary>
    /// Finds an agent that hasn't set off the way it would now go, from the node it starts at or from beside the
    /// road, leaving out a segment if asked. Nothing changes if there is none.
    /// </summary>
    private static bool ChooseAgain(RoadNetwork roads, Agent agent, SegmentId? avoid = null)
    {
        RouteCost cost = CostFor(agent);
        Route? fresh;
        double start = 0;
        if (agent.IsPullingOut)
        {
            fresh = PointOf(roads, agent) is not { } point ? null
                : agent.Goal is { } goal ? (agent.GoalForward is { } way
                    ? PointRouting.Directed(roads, point, agent.Route!.Steps[agent.StepIndex].Forward, goal, way, cost, out start, avoid)
                    : PointRouting.Between(roads, point, goal, cost, out start, avoid))
                : PointRouting.ToNode(roads, point, agent.Route!.End, cost, out start, avoid);
        }
        else
        {
            NodeId from = agent.Route!.Steps[0].From;
            fresh = agent.Goal is { } goal
                ? PointRouting.FromNode(roads, from, goal, cost, avoid, agent.GoalForward)
                : Router.FindRoute(roads, from, agent.Route.End, cost, avoid);
        }

        if (fresh is null)
        {
            return false;
        }

        Restart(roads, agent, fresh, agent.IsPullingOut ? start : null);
        return true;
    }

    /// <summary>Gives an agent that hasn't set off another route from where it is, keeping how long it has waited.</summary>
    private static void Restart(RoadNetwork roads, Agent agent, Route route, double? start = null)
    {
        if (route.Steps.Count == 0)
        {
            Stop(roads, agent, AgentState.Arrived, route.Start);
            return;
        }

        agent.Route = route;
        agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
        agent.StepIndex = 0;
        agent.DistanceOnStep = start ?? 0;
        agent.Lane = 0;
        agent.ChoosesLane = true;
        if (start is not null && route.Steps.Count == 1 && agent.EndsShort(0) && agent.EndOf(0) - agent.DistanceOnStep <= Epsilon)
        {
            StopAtGoal(roads, agent, agent.Goal!.Value);
            return;
        }

        Place(roads, agent);
    }

    private static bool TurnsFromLane(RoadNetwork roads, Agent agent, RouteStep now, Route onward) =>
        onward.Steps.Count == 0 || Junction.At(roads, now.To) is not { } junction
        || junction.InLanes(MovementAt([now, onward.Steps[0]], 0)).Contains(agent.Lane);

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

        // A trip that ended on the old segment now ends on one of the pieces.
        if (agent.StepIndex == route.Steps.Count - 1 && agent.Goal is { } goal
            && Array.FindIndex(steps, step => step.Segment == goal.Segment) is var last && last >= on)
        {
            steps = steps[..(last + 1)];
        }

        agent.Route = new Route(steps[on].From, [.. steps.Skip(on), .. route.Steps.Skip(agent.StepIndex + 1)]);
        agent.StepIndex = 0;
        agent.DistanceOnStep = best.Along;
        Place(roads, agent);
    }

    /// <summary>
    /// The speed an agent would like to travel at along a step, in metres per second. The one place
    /// that decides it. A vehicle goes at the segment's speed limit, or its own speed with none, and never above
    /// its top speed (decision 0044); people on foot ignore limits (decision 0022).
    /// </summary>
    private static double DesiredSpeed(RoadNetwork roads, Agent agent, RouteStep step) =>
        agent.IsVehicle && agent.Speed > 0 && roads.ContainsSegment(step.Segment)
            ? roads.SpeedLimitOf(step.Segment) is { } limit ? Math.Min(agent.TopSpeed, limit) : Math.Min(agent.TopSpeed, agent.Speed)
            : agent.Speed;

    /// <summary>
    /// The shortest route for a person, and the quickest for a vehicle at its own speed, allowing for
    /// the speed limits on the way (decision 0022).
    /// </summary>
    private static Route? FindRoute(RoadNetwork roads, Agent agent, NodeId from, NodeId to) =>
        Router.FindRoute(roads, from, to, CostFor(agent));

    private static RouteCost CostFor(Agent agent)
    {
        RouteCost cost = agent.IsVehicle && agent.Speed > 0 && agent.TopSpeed > 0
            ? RouteCost.TravelTime(agent.TopSpeed, agent.Speed)
            : RouteCost.Length;
        return agent.Kind == AgentKind.Tram ? cost.For(TravelModes.Tram) : cost;
    }

    private void MoveVehicles(RoadNetwork roads, List<Agent> vehicles, double deltaSeconds)
    {
        if (_rings?.IsOf(roads) != true)
        {
            _rings = new Rings(roads, Options.MinimumSpacing);
        }

        if (_corners?.IsOf(roads) != true)
        {
            _corners = new Corners(roads, Options.LateralAcceleration);
        }

        var traffic = new Traffic(roads, Options, _rings, _corners, PlansFor(roads), deltaSeconds, _seconds)
        {
            Crossings = _closed,
            CrossingsOf = CrossingPlacesFor(roads),
            Shut = IsShut,
        };
        traffic.Run(vehicles);
        CountCrossingWaits(traffic.HeldAtCrossings, deltaSeconds);
        WrongLaneTurns += traffic.WrongLaneTurns;
        LaneChanges += traffic.LaneChanges;
    }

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
            double remaining = Math.Max(0, agent.EndOf(i) - along);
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
    private static double Walk(RoadNetwork roads, Agent agent, double distance, double deltaSeconds)
    {
        Route route = agent.Route!;
        double moved = 0;

        while (agent.State == AgentState.Travelling)
        {
            RouteStep step = route.Steps[agent.StepIndex];
            bool atGoal = agent.EndsShort(agent.StepIndex);
            double remaining = Math.Max(0, agent.EndOf(agent.StepIndex) - agent.DistanceOnStep);
            if (distance < remaining)
            {
                agent.DistanceOnStep += distance;
                moved += distance;
                break;
            }

            distance -= remaining;
            moved += remaining;
            if (atGoal && agent.HaltsInLane)
            {
                agent.DistanceOnStep = agent.EndOf(agent.StepIndex);
                agent.IsHalted = true;
                break;
            }

            if (atGoal)
            {
                StopAtGoal(roads, agent, agent.Goal!.Value);
                break;
            }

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

        return moved;
    }

    /// <summary>
    /// Makes sure the rest of the agent's route still exists, and repairs it if not. The rule
    /// (decision 0017):
    /// <list type="bullet">
    /// <item>If a later segment is gone, the agent finishes its current segment and reroutes to the
    /// same destination from the node at its end; if there's no way, it ends the route there and idles.</item>
    /// <item>If its current segment was split, it carries on along the piece it is on (decision 0028).</item>
    /// <item>A segment made one-way against it counts as gone (decision 0067).</item>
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

        if (broken > agent.StepIndex)
        {
            RouteStep now = route.Steps[agent.StepIndex];
            if (HasNotSetOff(agent) && ChooseAgain(roads, agent))
            {
                return agent.State == AgentState.Travelling;
            }

            Route? onward = Onward(roads, agent, now);
            FollowFrom(roads, agent, now, onward);
            agent.RouteCutShort |= onward is null; // Already set if where it was going has gone.
            return true;
        }

        // Its road is still there, so has been made one-way against it (decision 0067). One not on it yet can go the
        // other way from where it stands.
        if (roads.ContainsSegment(route.Steps[agent.StepIndex].Segment) && HasNotSetOff(agent) && ChooseAgain(roads, agent))
        {
            return agent.State == AgentState.Travelling;
        }

        NodeId? snapped = NearestExistingEnd(roads, agent);
        if (snapped is not { } node)
        {
            Stop(roads, agent, AgentState.Idle, null, agent.Position);
            return false;
        }

        RoadPoint? goal = agent.Goal;
        Route? rerouted = goal is { } to
            ? PointRouting.FromNode(roads, node, to, CostFor(agent), toForward: agent.GoalForward)
            : FindRoute(roads, agent, node, route.End);
        // One cut short with no point to make for has lost its destination: its route ends somewhere else.
        if (rerouted is null || (agent.RouteCutShort && goal is null))
        {
            Stop(roads, agent, AgentState.Idle, node);
            return false;
        }

        Begin(roads, agent, rerouted, goal);
        return agent.State == AgentState.Travelling;
    }

    /// <summary>The nearer end of the agent's current segment that still exists; <see langword="null"/> if neither does.</summary>
    private static NodeId? NearestExistingEnd(RoadNetwork roads, Agent agent)
    {
        RouteStep step = agent.Route!.Steps[agent.StepIndex];
        (NodeId near, NodeId far) = agent.DistanceOnStep * 2 <= step.Length ? (step.From, step.To) : (step.To, step.From);
        return roads.ContainsNode(near) ? near : roads.ContainsNode(far) ? far : null;
    }

    // With a start, the agent sets off from beside the road, that far along the first step.
    private static void Begin(RoadNetwork roads, Agent agent, Route route, RoadPoint? goal = null, double? start = null)
    {
        agent.Route = route;
        agent.At = null;
        agent.Goal = goal;
        agent.IsPullingOut = false;
        agent.IsHalted = false;
        agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
        agent.Holds.Clear();
        agent.Trail.Clear();
        agent.JunctionWaitSeconds = 0;
        agent.Velocity = 0;
        agent.IsOffRoad = agent.IsVehicle; // Until a step puts it on the road.
        agent.GaveUp = false;
        agent.WaitingSeconds = 0;
        agent.RouteCutShort = false;
        agent.StepIndex = 0;
        agent.DistanceOnStep = start ?? 0;
        agent.Lane = 0;
        agent.ChoosesLane = agent.IsVehicle;
        if (route.Steps.Count == 0)
        {
            Stop(roads, agent, AgentState.Arrived, route.Start);
            return;
        }

        agent.State = AgentState.Travelling;
        agent.Node = null;
        if (agent.EndsShort(0) && route.Steps.Count == 1 && agent.EndOf(0) - agent.DistanceOnStep <= Epsilon)
        {
            StopAtGoal(roads, agent, goal!.Value);
            return;
        }

        agent.IsPullingOut = start is not null && agent.IsVehicle;
        Place(roads, agent);
    }

    private static void Stop(RoadNetwork roads, Agent agent, AgentState state, NodeId at) =>
        Stop(roads, agent, state, at, roads.GetNode(at).Position);

    private static void Stop(RoadNetwork roads, Agent agent, AgentState state, NodeId? at, Point3 position)
    {
        agent.At = null;
        agent.PlaceOnLeft = null;
        agent.Goal = null;
        agent.GoalForward = null;
        agent.IsPullingOut = false;
        agent.IsHalted = false;
        agent.State = state;
        agent.CameBy = null;
        agent.Route = null;
        agent.Walk = null;
        agent.WalkStep = 0;
        agent.DistanceOnWalk = 0;
        agent.IsAtKerb = false;
        agent.IsOnCrossing = false;
        agent.KerbSeconds = 0;
        agent.RouteCutShort = false;
        agent.Holds.Clear();
        agent.Trail.Clear();
        agent.JunctionWaitSeconds = 0;
        agent.WaitingSeconds = 0;
        agent.Velocity = 0;
        agent.IsOffRoad = false;
        agent.StepIndex = 0;
        agent.DistanceOnStep = 0;
        agent.Lane = 0;
        agent.Node = at;
        agent.Position = position;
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
