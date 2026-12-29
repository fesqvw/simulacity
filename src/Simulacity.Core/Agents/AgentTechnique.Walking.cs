using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Walking;

namespace Simulacity.Core.Agents;

// People, who walk on pavements and footpaths (decision 0049) rather than drive along the roads.
public sealed partial class AgentTechnique
{
    // How far from a walker its way may have moved when the roads change under it, for it to carry on from there.
    private const double FootingReach = 15;

    private WalkNetwork? _walk; // Worked out as it is needed, and kept until the roads change.
    private (RoadNetwork Roads, long Version) _walkOf;

    /// <summary>Where people can walk on the roads as they are.</summary>
    internal WalkNetwork WalkFor(RoadNetwork roads)
    {
        if (_walk is null || _walkOf != (roads, roads.Version))
        {
            _walk = WalkNetwork.Build(roads);
            _walkOf = (roads, roads.Version);
        }

        return _walk;
    }

    // Puts a new person on the pavement beside where it was added.
    private void StandOnWalk(RoadNetwork roads, Agent agent)
    {
        WalkNetwork network = WalkFor(roads);
        if (agent.At is { } point && network.Beside(roads, point) is { } beside)
        {
            agent.Position = beside.Position;
            agent.IsPlacedOnWalk = true;
        }
        else if (agent.Node is { } node && network.NodesAt(node).FirstOrDefault() is { } corner)
        {
            agent.Position = corner.Position;
        }
    }

    // Sends a person to a road node, or to beside a point along a road. It sets off from where it is.
    private bool SendWalking(RoadNetwork roads, Agent agent, NodeId? node, RoadPoint? point)
    {
        if (FindWalk(roads, agent, node, point, FootingReach) is not { } route)
        {
            return false;
        }

        LeaveTrip(agent);
        agent.Goal = point;
        agent.At = null;
        agent.RouteCutShort = false;
        agent.GaveUp = false;
        agent.State = AgentState.Travelling;
        agent.Node = null;
        Follow(roads, agent, route);
        if (route.TotalLength <= Epsilon)
        {
            FinishWalk(roads, agent);
        }

        return true;
    }

    // Sent somewhere another way, a person is no longer waiting for or riding a bus.
    private static void LeaveTrip(Agent agent)
    {
        agent.Trip = null;
        agent.RidingIn = null;
        agent.WaitingAt = null;
    }

    /// <summary>
    /// The place on a pavement or footpath where a person is, or <see langword="null"/> if it has yet to walk from
    /// its node (which it then starts from any corner of) or there is nowhere to walk.
    /// </summary>
    internal WalkPosition? PlaceOfWalker(RoadNetwork roads, Agent agent)
    {
        WalkNetwork network = WalkFor(roads);
        if (agent.State != AgentState.Travelling && !agent.IsPlacedOnWalk && agent.Node is { } from
            && network.NodesAt(from).Any())
        {
            return null;
        }

        return Crossing(network, agent) ?? network.Nearest(agent.Position, FootingReach) ?? network.Nearest(agent.Position);
    }

    /// <summary>Stands a person still somewhere, waiting or off a bus, with no walk.</summary>
    internal static void Halt(Agent agent, AgentState state, Point3 position, double heading)
    {
        Transit.Passenger? trip = agent.Trip;
        Stop(null!, agent, state, null, position);
        agent.Trip = trip;
        agent.Heading = heading;
        agent.IsPlacedOnWalk = true;
    }

    /// <summary>Sends a walker to a node or a point, without a bus.</summary>
    internal bool SendOnFoot(RoadNetwork roads, Agent agent, NodeId? node, RoadPoint? point) =>
        SendWalking(roads, agent, node, point);

    private WalkRoute? FindWalk(RoadNetwork roads, Agent agent, NodeId? node, RoadPoint? point, double reach)
    {
        if (node is { } wanted && !roads.ContainsNode(wanted))
        {
            return null;
        }

        WalkNetwork network = WalkFor(roads);
        WalkPosition? target = null;
        if (point is { } goal)
        {
            target = network.Beside(roads, goal);
            if (target is null)
            {
                return null;
            }
        }

        // One that hasn't walked from its node yet starts from whichever corner of it suits.
        if (agent.State != AgentState.Travelling && !agent.IsPlacedOnWalk && agent.Node is { } from
            && network.NodesAt(from).Any())
        {
            return target is { } there
                ? WalkRouter.Find(roads, network, from, there)
                : WalkRouter.Find(roads, network, from, node!.Value);
        }

        // One part way over a crossing carries on from there, if the crossing still is.
        WalkPosition? here = Crossing(network, agent) ?? network.Nearest(agent.Position, reach)
            ?? (agent.State != AgentState.Travelling ? network.Nearest(agent.Position) : null);
        if (here is not { } start)
        {
            return null;
        }

        return target is { } end
            ? WalkRouter.Find(roads, network, start, end)
            : WalkRouter.Find(roads, network, start, node!.Value);
    }

    private static WalkPosition? Crossing(WalkNetwork network, Agent agent)
    {
        if (agent is not { State: AgentState.Travelling, Walk: { } walk }
            || walk.Steps[agent.WalkStep].Edge is not { Kind: WalkEdgeKind.Crossing } old)
        {
            return null;
        }

        foreach (WalkEdge edge in network.Edges)
        {
            if (edge.Crossing == old.Crossing && edge.Kind == WalkEdgeKind.Crossing)
            {
                (double along, double squared) = Polyline.Nearest(edge.Path, agent.Position, reverse: false);
                if (squared < 0.01)
                {
                    return new WalkPosition(edge, along);
                }
            }
        }

        return null;
    }

    private static void Follow(RoadNetwork roads, Agent agent, WalkRoute route)
    {
        agent.Walk = route;
        agent.WalkVersion = roads.Version;
        agent.WalkStep = 0;
        agent.DistanceOnWalk = 0;
        agent.IsPlacedOnWalk = true;

        // One that carries on from part way over a crossing is on it already.
        WalkStep first = route.Steps[0];
        agent.IsOnCrossing = first.Edge.Kind == WalkEdgeKind.Crossing
            && first.From > 1e-6 && first.From < first.Edge.Length - 1e-6;
        PlaceOnWalk(agent);
    }

    private static void PlaceOnWalk(Agent agent)
    {
        WalkStep step = agent.Walk!.Steps[agent.WalkStep];
        PolylineSample sample = step.SampleAt(Math.Min(agent.DistanceOnWalk, step.Length));
        agent.Position = sample.Position;
        if (step.Length > 0)
        {
            agent.Heading = sample.Heading;
        }
    }

    private void StepWalker(RoadNetwork roads, Agent agent, Unstoppable vehicles, double deltaSeconds)
    {
        // The roads have changed, so where it can walk may have: find the way again from where it is.
        if (agent.WalkVersion != roads.Version)
        {
            NodeId? node = agent.Goal is null ? agent.Walk!.Destination : null;
            if (agent.RouteCutShort || FindWalk(roads, agent, node, agent.Goal, FootingReach) is not { } route)
            {
                Stop(roads, agent, AgentState.Idle, null, agent.Position);
                return;
            }

            Follow(roads, agent, route);
        }

        double distance = agent.Speed * deltaSeconds;
        double moved = 0;
        IReadOnlyList<WalkStep> steps = agent.Walk!.Steps;
        while (true)
        {
            WalkStep on = steps[agent.WalkStep];
            if (on.Edge.Kind == WalkEdgeKind.Crossing && !agent.IsOnCrossing && distance > 0)
            {
                if (!MayCross(roads, agent, on, vehicles))
                {
                    agent.IsAtKerb = true;
                    agent.KerbSeconds += deltaSeconds;
                    PlaceOnWalk(agent);
                    break;
                }

                agent.IsOnCrossing = true;
                agent.KerbSeconds = 0;
            }

            double remaining = Math.Max(0, steps[agent.WalkStep].Length - agent.DistanceOnWalk);
            double open = RoomBeforeBarriers(roads, agent, steps[agent.WalkStep]);
            if (open < Math.Min(distance, remaining))
            {
                agent.DistanceOnWalk += open;
                moved += open;
                agent.IsAtKerb = true;
                PlaceOnWalk(agent);
                break;
            }

            if (distance < remaining)
            {
                agent.DistanceOnWalk += distance;
                moved += distance;
                PlaceOnWalk(agent);
                break;
            }

            distance -= remaining;
            moved += remaining;
            agent.DistanceOnWalk = steps[agent.WalkStep].Length;
            if (agent.WalkStep == steps.Count - 1)
            {
                PlaceOnWalk(agent);
                FinishWalk(roads, agent);
                break;
            }

            agent.WalkStep++;
            agent.DistanceOnWalk = 0;
            agent.IsOnCrossing = false;
        }

        agent.CurrentSpeed = deltaSeconds > 0 ? moved / deltaSeconds : 0;
    }

    private static void FinishWalk(RoadNetwork roads, Agent agent)
    {
        double heading = agent.Heading;
        Point3 position = agent.Position;
        if (agent.Goal is { } goal)
        {
            Stop(roads, agent, AgentState.Arrived, null, position);
            agent.At = goal;
        }
        else
        {
            Stop(roads, agent, AgentState.Arrived, agent.Walk!.Destination, position);
        }

        agent.Heading = heading;
    }
}
