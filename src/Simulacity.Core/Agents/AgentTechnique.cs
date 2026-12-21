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
/// the work is proportional to the number of vehicles. Vehicles are handled front to back, the one
/// nearest the end of its segment first (ties by ID), so leaders move before followers and the result
/// doesn't depend on agent order. A vehicle looks ahead along its route into the lanes it is about to
/// enter. Intersections have no priority rules: vehicles in different lanes never wait for each other
/// except where they join the same lane. People ignore all of this and walk through everything.
/// </para>
/// </remarks>
public sealed class AgentTechnique : ISimulationTechnique
{
    private readonly List<Agent> _agents = [];
    private int _nextId = 1;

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
        if (agent.State == AgentState.Travelling && agent.Route is { } current && current.FirstInvalidStep(roads, agent.StepIndex) < 0)
        {
            // Finish the current segment, then carry on.
            RouteStep now = current.Steps[agent.StepIndex];
            Route? onward = FindRoute(roads, agent, now.To, destination);
            if (onward is null)
            {
                return false;
            }

            agent.Route = new Route(now.From, [now, .. onward.Steps]);
            agent.RouteCutShort = false;
            agent.StepIndex = 0;
            return true;
        }

        NodeId? origin = agent.Node;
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
        var vehicles = new List<(Agent Agent, double Remaining)>();
        foreach (Agent agent in _agents)
        {
            agent.CurrentSpeed = 0;
            agent.IsBlocked = false;
            if (agent.State != AgentState.Travelling || !Revalidate(roads, agent) || agent.State != AgentState.Travelling)
            {
                continue;
            }

            if (agent.Kind == AgentKind.Vehicle)
            {
                RouteStep step = agent.Route!.Steps[agent.StepIndex];
                vehicles.Add((agent, step.Length - agent.DistanceOnStep));
            }
            else
            {
                Walk(roads, agent, DesiredSpeed(roads, agent, agent.Route!.Steps[agent.StepIndex]) * deltaSeconds, double.PositiveInfinity, deltaSeconds);
            }
        }

        MoveVehicles(roads, vehicles, deltaSeconds);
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

    /// <summary>
    /// The vehicles in a lane, front to back. <see cref="Members"/> starts as the vehicles that were in the
    /// lane at the start of the step, in order. A vehicle that leaves its slot is nulled, and one that
    /// enters is added at the back: it must keep its spacing from the one that was last, so it is
    /// behind them all.
    /// </summary>
    private sealed class Lane
    {
        public List<Agent?> Members { get; } = [];

        /// <summary>The first slot that might still hold a vehicle.</summary>
        public int Head { get; set; }

        /// <summary>The slot of the next vehicle that was here at the start of the step and hasn't moved yet.</summary>
        public int Cursor { get; set; }

        /// <summary>The vehicle furthest back (using its current position), or <see langword="null"/> if the lane is empty.</summary>
        public Agent? Tail
        {
            get
            {
                for (int i = Members.Count - 1; i >= Head; i--)
                {
                    if (Members[i] is { } agent)
                    {
                        return agent;
                    }
                }

                return null;
            }
        }

        /// <summary>The nearest vehicle ahead of a slot, or <see langword="null"/> if it is the front one.</summary>
        public Agent? Ahead(int slot)
        {
            for (int i = slot - 1; i >= Head; i--)
            {
                if (Members[i] is { } agent)
                {
                    return agent;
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

    private void MoveVehicles(RoadNetwork roads, List<(Agent Agent, double Remaining)> vehicles, double deltaSeconds)
    {
        // Front to back: nearest the end of its segment first, then lowest ID. Within a lane that is the
        // order along it, and where lanes merge the vehicle nearer the node goes first.
        vehicles.Sort(static (a, b) =>
        {
            int byDistance = a.Remaining.CompareTo(b.Remaining);
            return byDistance != 0 ? byDistance : a.Agent.Id.Value.CompareTo(b.Agent.Id.Value);
        });

        var lanes = new Dictionary<LaneKey, Lane>();
        foreach ((Agent agent, _) in vehicles)
        {
            LaneKey key = LaneKey.Of(agent.Route!.Steps[agent.StepIndex]);
            if (!lanes.TryGetValue(key, out Lane? lane))
            {
                lanes[key] = lane = new Lane();
            }

            lane.Members.Add(agent);
        }

        double spacing = Options.MinimumSpacing;
        foreach ((Agent agent, _) in vehicles)
        {
            Route route = agent.Route!;
            RouteStep step = route.Steps[agent.StepIndex];
            LaneKey key = LaneKey.Of(step);
            Lane lane = lanes[key];
            int slot = lane.Cursor++;

            double budget = DesiredSpeed(roads, agent, step) * deltaSeconds;
            double room = Math.Max(0, RoomAhead(lanes, lane, slot, agent, step, agent.Speed * deltaSeconds, spacing));
            agent.IsBlocked = room < budget - BlockedTolerance;

            int startStep = agent.StepIndex;
            Walk(roads, agent, budget, room, deltaSeconds);

            if (agent.State != AgentState.Travelling || agent.StepIndex != startStep)
            {
                lane.Remove(slot);
                if (agent.State == AgentState.Travelling)
                {
                    LaneKey now = LaneKey.Of(route.Steps[agent.StepIndex]);
                    if (!lanes.TryGetValue(now, out Lane? entered))
                    {
                        lanes[now] = entered = new Lane();
                    }

                    entered.Members.Add(agent);
                }
            }
        }
    }

    /// <summary>A vehicle is only called blocked if it was held up by more than this many metres.</summary>
    private const double BlockedTolerance = 1e-9;

    /// <summary>
    /// How far a vehicle may travel along its route before it would be closer than
    /// <paramref name="spacing"/> to the vehicle ahead. Negative if it is already too close. Infinity if
    /// nothing within <paramref name="horizon"/> metres is in the way.
    /// </summary>
    private static double RoomAhead(Dictionary<LaneKey, Lane> lanes, Lane lane, int slot, Agent agent, RouteStep step, double horizon, double spacing)
    {
        if (lane.Ahead(slot) is { } leader)
        {
            return leader.DistanceOnStep - spacing - agent.DistanceOnStep;
        }

        // The front vehicle of its lane: the one ahead is the last vehicle of the first lane further
        // along its route that has any, however far away that lane's start is.
        IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
        double offset = step.Length - agent.DistanceOnStep;
        for (int i = agent.StepIndex + 1; i < steps.Count && offset - spacing < horizon; i++)
        {
            if (lanes.TryGetValue(LaneKey.Of(steps[i]), out Lane? next) && next.Tail is { } tail && !ReferenceEquals(tail, agent))
            {
                return offset + tail.DistanceOnStep - spacing;
            }

            offset += steps[i].Length;
        }

        return double.PositiveInfinity;
    }

    /// <summary>
    /// Moves a travelling agent along its route by up to <paramref name="budget"/> metres, but at most
    /// <paramref name="room"/> metres, carrying what is left over each segment into the next one. It
    /// arrives if it runs out of route; the distance beyond the end is discarded.
    /// </summary>
    private static void Walk(RoadNetwork roads, Agent agent, double budget, double room, double deltaSeconds)
    {
        Route route = agent.Route!;
        double moved = 0;
        double speed = DesiredSpeed(roads, agent, route.Steps[agent.StepIndex]);

        while (agent.State == AgentState.Travelling)
        {
            RouteStep step = route.Steps[agent.StepIndex];
            double remaining = step.Length - agent.DistanceOnStep;
            double allowed = Math.Min(budget, room);
            if (allowed < remaining)
            {
                agent.DistanceOnStep += allowed;
                moved += allowed;
                break;
            }

            budget -= remaining;
            room -= remaining;
            moved += remaining;
            agent.StepIndex++;
            agent.DistanceOnStep = 0;
            if (agent.StepIndex >= route.Steps.Count)
            {
                Stop(roads, agent, agent.RouteCutShort ? AgentState.Idle : AgentState.Arrived, step.To);
                break;
            }

            // The rest of the step's time is spent at the next segment's pace.
            double next = DesiredSpeed(roads, agent, route.Steps[agent.StepIndex]);
            if (next != speed)
            {
                budget = speed > 0 ? budget * next / speed : 0;
                speed = next;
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
    /// <item>If its current segment is gone, it is moved to the nearer end of that segment (the start
    /// if equally near) and reroutes from there; if there's no way, it idles there.</item>
    /// </list>
    /// </summary>
    /// <returns><see langword="false"/> if the agent can't move this step.</returns>
    private static bool Revalidate(RoadNetwork roads, Agent agent)
    {
        Route route = agent.Route!;
        int broken = route.FirstInvalidStep(roads, agent.StepIndex);
        if (broken < 0)
        {
            return true;
        }

        NodeId destination = route.End;
        if (broken > agent.StepIndex)
        {
            RouteStep now = route.Steps[agent.StepIndex];
            Route? onward = FindRoute(roads, agent, now.To, destination);
            agent.Route = new Route(now.From, [now, .. onward?.Steps ?? []]);
            agent.RouteCutShort = onward is null;
            agent.StepIndex = 0;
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
