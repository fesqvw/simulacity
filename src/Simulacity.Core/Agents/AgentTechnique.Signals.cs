using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// Calling for left-turn stages (decision 0042).
public sealed partial class AgentTechnique
{
    private sealed partial class Traffic
    {
        /// <summary>
        /// Calls for each left-turn stage that is about to begin, for the arms with a vehicle that needs it close
        /// enough to get there while it lasts.
        /// </summary>
        private void CallLeftStages(List<Agent> agents)
        {
            Dictionary<NodeId, List<(Junction Junction, TrafficSignal Signal, LeftStage Stage, HashSet<JunctionArm> Arms)>>? due = null;
            double reach = 0;
            foreach ((NodeId node, TrafficSignal signal) in roads.Signals)
            {
                if (signal.LeftSeconds <= 0 || JunctionAt(node) is not { } junction)
                {
                    continue;
                }

                // Once, before the lights are looked at for a time in the stage: in the step that reaches its start,
                // or, for a stage that starts as the simulation does, the first.
                double after = seconds > 0 ? seconds + Epsilon : 0;
                foreach (LeftStage stage in junction.LeftStagesStarting(signal, after, seconds + deltaSeconds))
                {
                    ListAt(due ??= [], node).Add((junction, signal, stage, []));
                    foreach (JunctionArm arm in junction.Arms)
                    {
                        reach = Math.Max(reach, junction.StopDistance(arm, radius) + (signal.LeftSeconds * Junction.UnlimitedPrioritySpeed));
                    }
                }
            }

            if (due is null)
            {
                return;
            }

            foreach (Agent agent in agents)
            {
                IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
                double distance = -agent.DistanceOnStep;
                for (int i = agent.StepIndex; i < steps.Count; i++)
                {
                    distance += steps[i].Length;
                    if (distance > reach || agent.EndsShort(i))
                    {
                        break;
                    }

                    if (!due.TryGetValue(steps[i].To, out var stages) || Holds(agent, steps[i].To))
                    {
                        continue;
                    }

                    Movement movement = MovementAt(agent, i);
                    foreach ((Junction junction, TrafficSignal signal, LeftStage stage, HashSet<JunctionArm> arms) in stages)
                    {
                        if (junction.NeedsLeftStage(movement, signal, stage)
                            && distance <= junction.StopDistance(movement.In!.Value, radius) + (signal.LeftSeconds * Junction.UnlimitedPrioritySpeed))
                        {
                            arms.Add(movement.In!.Value);
                        }
                    }
                }
            }

            foreach (var stages in due.Values)
            {
                foreach ((Junction junction, _, LeftStage stage, HashSet<JunctionArm> arms) in stages)
                {
                    junction.CallLeftStage(stage, arms);
                }
            }
        }
    }
}
