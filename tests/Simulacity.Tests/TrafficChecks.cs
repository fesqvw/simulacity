using Simulacity.Core.Agents;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Tests;

internal static class TrafficChecks
{
    /// <summary>
    /// Whether a travelling vehicle is on the road. One still waiting to pull out of a junction it starts at
    /// isn't, so it keeps no spacing and is in nobody's way (decision 0031).
    /// </summary>
    public static bool IsOnTheRoad(RoadNetwork roads, Agent agent)
    {
        if (agent.IsWaitingToSetOff)
        {
            return false;
        }

        if (agent is not { StepIndex: 0, DistanceOnStep: 0, Holds.Count: 0 })
        {
            return true;
        }

        if (Junction.At(roads, agent.Route!.Steps[0].From) is not null)
        {
            return false;
        }

        double distance = 0;
        foreach (RouteStep step in agent.Route.Steps)
        {
            distance += step.Length;
            if (distance >= AgentOptions.DefaultJunctionRadius)
            {
                break;
            }

            if (Junction.At(roads, step.To) is not null)
            {
                return false;
            }
        }

        return true;
    }
}
