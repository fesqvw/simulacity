using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

/// <summary>
/// The agent-based simulation technique (decision 0008): it owns the agents and moves each one along
/// its route at its own speed on every step (decision 0017).
/// </summary>
/// <remarks>
/// Agents are handled in ID order, and nothing is random, so the same agents and world always give
/// the same result. Agents don't see each other yet: they pass through one another.
/// </remarks>
public sealed class AgentTechnique : ISimulationTechnique
{
    private readonly List<Agent> _agents = [];
    private int _nextId = 1;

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
            Route? onward = Router.FindRoute(roads, now.To, destination);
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

        Route? route = Router.FindRoute(roads, from, destination);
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

        foreach (Agent agent in _agents)
        {
            if (agent.State == AgentState.Travelling)
            {
                Advance(world.Roads, agent, deltaSeconds);
            }
        }
    }

    private static void Advance(RoadNetwork roads, Agent agent, double deltaSeconds)
    {
        if (!Revalidate(roads, agent) || agent.State != AgentState.Travelling)
        {
            return;
        }

        Route route = agent.Route!;
        double budget = agent.Speed * deltaSeconds;

        // Carry what is left over each segment into the next one, within the same step.
        while (agent.State == AgentState.Travelling)
        {
            RouteStep step = route.Steps[agent.StepIndex];
            double remaining = step.Length - agent.DistanceOnStep;
            if (budget < remaining)
            {
                agent.DistanceOnStep += budget;
                break;
            }

            budget -= remaining;
            agent.StepIndex++;
            agent.DistanceOnStep = 0;
            if (agent.StepIndex >= route.Steps.Count)
            {
                Stop(roads, agent, agent.RouteCutShort ? AgentState.Idle : AgentState.Arrived, step.To);
            }
        }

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
            Route? onward = Router.FindRoute(roads, now.To, destination);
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

        Route? rerouted = Router.FindRoute(roads, node, destination);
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
