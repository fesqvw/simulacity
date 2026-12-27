using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// Which lane vehicles use (decision 0039).
public sealed partial class AgentTechnique
{
    private LanePlans? _plans; // Kept until the roads change.

    /// <summary>
    /// How many times a vehicle has gone through a junction from a lane without the arrow for its turn, since the
    /// technique was made.
    /// </summary>
    public long WrongLaneTurns { get; private set; }

    /// <summary>
    /// The lane a travelling vehicle means to take on the road after the one it is on; 0 if there is no such road.
    /// </summary>
    public int NextLane(RoadNetwork roads, Agent agent)
    {
        ArgumentNullException.ThrowIfNull(roads);
        ArgumentNullException.ThrowIfNull(agent);

        if (agent is not { Kind: AgentKind.Vehicle, State: AgentState.Travelling, Route: { } route }
            || agent.StepIndex + 1 >= route.Steps.Count
            || route.FirstInvalidStep(roads, agent.StepIndex) >= 0)
        {
            return 0;
        }

        return PlansFor(roads).Next(agent, agent.StepIndex + 1, agent.Lane);
    }

    private LanePlans PlansFor(RoadNetwork roads)
    {
        if (_plans?.IsOf(roads) != true)
        {
            _plans = new LanePlans(roads);
        }

        return _plans;
    }

    /// <summary>
    /// What the next junction on a route asks of the lane on one of its steps.
    /// </summary>
    /// <param name="Narrow">The fewest lanes of any road from this step to the junction.</param>
    /// <param name="Allowed">The lanes of the road into the junction the turn may be made from; null if any will do.</param>
    private readonly record struct Wanted(int Narrow, IReadOnlyList<int>? Allowed)
    {
        /// <summary>How many lanes out a lane is, once it has been carried on to the junction. 0 if it will do.</summary>
        public int Miss(int lane)
        {
            if (Allowed is null)
            {
                return 0;
            }

            int there = Math.Min(lane, Narrow - 1);
            int miss = int.MaxValue;
            for (int i = 0; i < Allowed.Count; i++)
            {
                miss = Math.Min(miss, Math.Abs(Allowed[i] - there));
            }

            return miss;
        }

        /// <summary>Of the lanes that miss by the least, the one nearest a given lane.</summary>
        public int Nearest(int natural, int count)
        {
            if (Allowed is null)
            {
                return natural;
            }

            (int Miss, int Off, int Lane) best = (int.MaxValue, int.MaxValue, natural);
            foreach (int allowed in Allowed)
            {
                // Lanes from the narrowest road's last one up are all carried on to that one.
                int lane = allowed < Narrow - 1 ? allowed : Math.Clamp(natural, Narrow - 1, count - 1);
                (int, int, int) candidate = (Miss(lane), Math.Abs(lane - natural), lane);
                if (candidate.CompareTo(best) < 0)
                {
                    best = candidate;
                }
            }

            return best.Lane;
        }
    }

    /// <summary>
    /// Works out lanes from the roads as they are: it depends on nothing else but the vehicle's route, lane and
    /// junctions held. Good until the roads change.
    /// </summary>
    private sealed class LanePlans(RoadNetwork roads)
    {
        private readonly long _version = roads.Version;
        private readonly Dictionary<NodeId, Junction?> _junctions = [];
        private readonly Dictionary<(NodeId Node, Movement Movement), IReadOnlyList<int>> _allowed = [];

        public bool IsOf(RoadNetwork network) => network == roads && network.Version == _version;

        public int LanesOn(RouteStep step) => roads.LanesInto(InBy(step));

        public Junction? JunctionAt(NodeId node)
        {
            if (!_junctions.TryGetValue(node, out Junction? junction))
            {
                _junctions[node] = junction = Junction.At(roads, node);
            }

            return junction;
        }

        /// <summary>The lanes the movement at the end of a step may be made from. There must be a junction there.</summary>
        public IReadOnlyList<int> Allowed(IReadOnlyList<RouteStep> steps, int i)
        {
            NodeId node = steps[i].To;
            Movement movement = MovementAt(steps, i);
            if (!_allowed.TryGetValue((node, movement), out IReadOnlyList<int>? lanes))
            {
                _allowed[(node, movement)] = lanes = JunctionAt(node)!.InLanes(movement);
            }

            return lanes;
        }

        /// <summary>
        /// What the next junction, looking through nodes that aren't one, asks of the lane on a step. A route that
        /// ends first asks nothing.
        /// </summary>
        public Wanted WantedOn(IReadOnlyList<RouteStep> steps, int i)
        {
            int narrow = int.MaxValue;
            for (int j = i; j < steps.Count; j++)
            {
                narrow = Math.Min(narrow, LanesOn(steps[j]));
                if (JunctionAt(steps[j].To) is not null)
                {
                    return new Wanted(narrow, j + 1 < steps.Count ? Allowed(steps, j) : null);
                }
            }

            return new Wanted(narrow, null);
        }

        /// <summary>
        /// The lane to take on a step, coming from a lane of the one before: of those the next turn can be made
        /// from, the nearest the one the junction leads into. Fixed once the junction between is held.
        /// </summary>
        public int Next(Agent agent, int i, int previous)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            RouteStep step = steps[i];
            int count = LanesOn(step);
            if (count == 1)
            {
                return 0;
            }

            var movement = new Movement(InBy(steps[i - 1]), OutBy(step));
            foreach (JunctionHold hold in agent.Holds)
            {
                if (hold.Node == step.From && hold.Movement == movement)
                {
                    return Math.Min(hold.OutLane, count - 1);
                }
            }

            int natural = JunctionAt(step.From) is { } junction
                ? junction.OutLane(movement, previous)
                : Math.Min(previous, count - 1);
            return WantedOn(steps, i).Nearest(natural, count);
        }
    }

    private sealed partial class Traffic
    {
        private int LanesOn(RouteStep step) => plans.LanesOn(step);

        /// <summary>
        /// The lane the vehicle is to use on a step of its route, from the current one on. The same every time it is
        /// asked within a step.
        /// </summary>
        private int LaneOn(Agent agent, int index)
        {
            List<int> plan = agent.Planned;
            if (plan.Count == 0)
            {
                agent.PlannedFrom = agent.StepIndex;
                plan.Add(Math.Clamp(agent.Lane, 0, LanesOn(agent.Route!.Steps[agent.StepIndex]) - 1));
            }

            while (agent.PlannedFrom + plan.Count <= index)
            {
                plan.Add(plans.Next(agent, agent.PlannedFrom + plan.Count, plan[^1]));
            }

            return plan[index - agent.PlannedFrom];
        }

        private LaneKey KeyOn(Agent agent, int index) => new(WayKey.Of(agent.Route!.Steps[index]), LaneOn(agent, index));

        /// <summary>
        /// Puts the vehicles that are setting off into a lane: of those their first turn can be made from, the one
        /// with the fewest vehicles.
        /// </summary>
        private void ChooseStartingLanes(List<Agent> agents)
        {
            Dictionary<LaneKey, int>? count = null;
            foreach (Agent agent in agents)
            {
                if (!agent.ChoosesLane)
                {
                    continue;
                }

                RouteStep step = agent.Route!.Steps[agent.StepIndex];
                int lanes = LanesOn(step);
                if (lanes == 1)
                {
                    agent.Lane = 0;
                    agent.ChoosesLane = false;
                    continue;
                }

                // Counted when first needed: the vehicles that have a lane already.
                if (count is null)
                {
                    count = [];
                    foreach (Agent other in agents)
                    {
                        if (!other.ChoosesLane)
                        {
                            var key = new LaneKey(WayKey.Of(other.Route!.Steps[other.StepIndex]), other.Lane);
                            count[key] = count.GetValueOrDefault(key) + 1;
                        }
                    }
                }

                agent.ChoosesLane = false;
                Wanted wanted = plans.WantedOn(agent.Route.Steps, agent.StepIndex);
                WayKey way = WayKey.Of(step);
                (int Miss, int Count, int Lane) best = (int.MaxValue, int.MaxValue, 0);
                for (int lane = 0; lane < lanes; lane++)
                {
                    (int, int, int) candidate = (wanted.Miss(lane), count.GetValueOrDefault(new LaneKey(way, lane)), lane);
                    if (candidate.CompareTo(best) < 0)
                    {
                        best = candidate;
                    }
                }

                agent.Lane = best.Lane;
                var chosen = new LaneKey(way, best.Lane);
                count[chosen] = count.GetValueOrDefault(chosen) + 1;
            }
        }

        /// <summary>The junctions a move of so many metres passes from a lane the turn there may not be made from.</summary>
        private int WrongLanesPassed(Agent agent, double travel)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            int wrong = 0;
            for (int i = agent.StepIndex; i + 1 < steps.Count && offset <= travel; i++)
            {
                if (plans.JunctionAt(steps[i].To) is not null && !plans.Allowed(steps, i).Contains(LaneOn(agent, i)))
                {
                    wrong++;
                }

                offset += steps[i + 1].Length;
            }

            return wrong;
        }
    }
}
