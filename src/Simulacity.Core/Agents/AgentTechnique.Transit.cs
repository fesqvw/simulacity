using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Transit;

namespace Simulacity.Core.Agents;

// The vehicles of lines (decision 0050), which go from stop to stop and arrive the way each stop faces.
public sealed partial class AgentTechnique
{
    /// <summary>Puts a new vehicle of a line at a stop, off the road and facing the way the stop serves.</summary>
    internal Agent AddLineVehicle(World world, RoadPoint at, bool forward, Line line)
    {
        Agent agent = AddAgent(world, line.Mode == TransitMode.Tram ? AgentKind.Tram : AgentKind.Bus, at);
        agent.Line = line.Id;
        agent.Capacity = line.Capacity;
        agent.HaltsInLane = agent.Kind == AgentKind.Tram;
        agent.IsAtStop = !agent.HaltsInLane; // A tram is at its stop once it is on its track there.
        Face(world.Roads, at, forward, agent);
        return agent;
    }

    /// <summary>
    /// Sends a vehicle standing in its lane on to another stop, the way <see cref="Drive"/> does from beside one.
    /// </summary>
    internal bool DriveOn(World world, Agent agent, RoadPoint to, bool toForward)
    {
        RoadNetwork roads = world.Roads;
        if (agent is not { State: AgentState.Travelling, IsPullingOut: false, Route: { } now }
            || !now.Steps[agent.StepIndex].IsValidIn(roads))
        {
            return false;
        }

        RouteStep step = now.Steps[agent.StepIndex];
        var from = new RoadPoint(step.Segment, step.Forward ? agent.DistanceOnStep : step.Length - agent.DistanceOnStep);
        if (PointRouting.Directed(roads, from, step.Forward, to, toForward, CostFor(agent), out double start) is not { } route)
        {
            return false;
        }

        agent.Route = route;
        agent.Goal = to;
        agent.GoalForward = toForward;
        agent.StepIndex = 0;
        agent.DistanceOnStep = start;
        agent.PlannedSpeedLimits = roads.SpeedLimitVersion;
        agent.RouteCutShort = false;
        agent.IsHalted = false;
        Place(roads, agent);
        return true;
    }

    /// <summary>
    /// Sends a vehicle standing beside a road to another point, setting off one way along its road and arriving
    /// one way along the other.
    /// </summary>
    internal bool Drive(World world, Agent agent, bool fromForward, RoadPoint to, bool toForward)
    {
        RoadNetwork roads = world.Roads;
        if (PointOf(roads, agent) is not { } from
            || PointRouting.Directed(roads, from, fromForward, to, toForward, CostFor(agent), out double start) is not { } route)
        {
            return false;
        }

        agent.GoalForward = toForward;
        Begin(roads, agent, route, to, start);
        return true;
    }

    private static void Face(RoadNetwork roads, RoadPoint at, bool forward, Agent agent)
    {
        PolylineSample ahead = Polyline.SampleAt(roads.PolylineOf(at.Segment), at.Offset);
        agent.Heading = forward ? ahead.Heading : ahead.Heading + Math.PI;
    }
}
