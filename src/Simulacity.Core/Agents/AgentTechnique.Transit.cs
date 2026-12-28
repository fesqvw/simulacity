using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Transit;

namespace Simulacity.Core.Agents;

// The vehicles of lines (decision 0050), which go from stop to stop and arrive the way each stop faces.
public sealed partial class AgentTechnique
{
    /// <summary>Puts a new bus of a line at a stop, off the road and facing the way the stop serves.</summary>
    internal Agent AddBus(World world, RoadPoint at, bool forward, Line line)
    {
        Agent agent = AddAgent(world, AgentKind.Bus, at);
        agent.Line = line.Id;
        agent.Capacity = line.Capacity;
        agent.IsAtStop = true;
        Face(world.Roads, at, forward, agent);
        return agent;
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
