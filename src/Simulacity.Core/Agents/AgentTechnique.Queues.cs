using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// Routes that go round queues, where AgentOptions.QueueDelaySeconds says to (decision 0069).
public sealed partial class AgentTechnique
{
    /// <summary>How often a vehicle with a queue ahead of it looks for a quicker way, in seconds.</summary>
    private const int ReplanForQueuesSeconds = 60;

    /// <summary>
    /// How much of its way, beyond what it takes to brake, a vehicle keeps when it goes round queues, in metres.
    /// </summary>
    private const double KeptAheadMetres = 50;

    private RoadQueues? _roadQueues;

    private RoadQueues Queues => _roadQueues ??= new RoadQueues(Options.QueueDelaySeconds);

    // The cost of a route to choose with the queues in mind: a new trip, or one changed far enough ahead. A line's
    // vehicles keep to their way.
    private static RouteCost CostAroundQueues(Agent agent) =>
        agent.Line is null ? CostFor(agent).Around(agent.Queues) : CostFor(agent);

    private void CountQueues(List<Agent> vehicles)
    {
        Queues.Clear();
        if (Options.QueueDelaySeconds <= 0)
        {
            return;
        }

        foreach (Agent agent in vehicles)
        {
            // Standing at a red light, or behind one that is, adds nothing to how long it has waited (decision 0031):
            // those queues clear by themselves.
            if (agent is { State: AgentState.Travelling, IsPullingOut: false, IsOffRoad: false, WaitingSeconds: > 0 })
            {
                RouteStep step = agent.Route!.Steps[agent.StepIndex];
                Queues.Add(step.Segment, step.Forward);
            }
        }
    }

    /// <summary>
    /// Every so often, each vehicle with a queue on its way takes the way that is now quickest from some way ahead of
    /// it. Vehicles take turns by their IDs, so that they don't all swing over at once.
    /// </summary>
    private void ReplanForQueues(RoadNetwork roads, List<Agent> vehicles, double deltaSeconds)
    {
        if (Queues.IsEmpty || deltaSeconds <= 0)
        {
            return;
        }

        foreach (Agent agent in vehicles)
        {
            if ((_seconds + (agent.Id.Value % ReplanForQueuesSeconds)) % ReplanForQueuesSeconds < deltaSeconds
                && agent.State == AgentState.Travelling && agent.Line is null && !agent.RouteCutShort
                && !HasNotSetOff(agent) && QueueAhead(roads, agent))
            {
                TakeAnotherWayAhead(roads, agent, deltaSeconds);
            }
        }
    }

    /// <summary>
    /// Takes the quickest way, round the queues, from the first node on the route that is far enough off: the turns
    /// before it stay, so that no one has to brake or change lanes for a new one at short notice.
    /// </summary>
    private void TakeAnotherWayAhead(RoadNetwork roads, Agent agent, double deltaSeconds)
    {
        IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
        double far = KeptAheadMetres + Driving.BrakingDistance(agent.Velocity, BrakingOf(agent), deltaSeconds);
        double ahead = -agent.DistanceOnStep;
        for (int i = agent.StepIndex; i < steps.Count && !agent.EndsShort(i); i++)
        {
            ahead += steps[i].Length;
            if (ahead < far)
            {
                continue;
            }

            if (Onward(roads, agent, steps[i], by: CostAroundQueues(agent)) is { } onward
                && !TurnsBack(roads, steps[i], onward))
            {
                agent.Route = new Route(
                    steps[agent.StepIndex].From,
                    [.. steps.Skip(agent.StepIndex).Take(i - agent.StepIndex + 1), .. onward.Steps]);
                agent.StepIndex = 0;
            }

            return;
        }
    }

    // Whether there is a queue on any road it has yet to come to.
    private bool QueueAhead(RoadNetwork roads, Agent agent)
    {
        IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
        for (int i = agent.StepIndex + 1; i < steps.Count; i++)
        {
            if (roads.ContainsSegment(steps[i].Segment)
                && Queues.DelayOn(roads.GetSegment(steps[i].Segment), steps[i].Forward) > 0)
            {
                return true;
            }
        }

        return false;
    }
}
