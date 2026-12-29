using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// Which lane vehicles use (decision 0039).
public sealed partial class AgentTechnique
{
    /// <summary>How long a vehicle stays in a lane before it changes again just to get on faster, in seconds.</summary>
    private const double LaneChangeCooldownSeconds = 5;

    /// <summary>How far ahead the vehicles in a lane are counted when lanes are compared, in metres.</summary>
    private const double LaneLookDistance = 100;

    private LanePlans? _plans; // Kept until the roads change.

    /// <summary>How many times a vehicle has moved over a lane, since the technique was made.</summary>
    public long LaneChanges { get; private set; }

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

        if (agent is not { IsVehicle: true, State: AgentState.Travelling, Route: { } route }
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
    /// What the next junction on a route asks of the lane on one of its steps. A lane is carried on to the junction as
    /// <c>Math.Clamp(lane + Shift, Low, High)</c> (see <see cref="LanePlans.Shift"/>).
    /// </summary>
    /// <param name="Shift">How far the lane numbers move over on the way.</param>
    /// <param name="Low">The leftmost lane of the road into the junction that can be reached without a change.</param>
    /// <param name="High">The rightmost one.</param>
    /// <param name="Allowed">
    /// The lanes of the road into the junction the turn may be made from, in order; null if any will do.
    /// </param>
    private readonly record struct Wanted(int Shift, int Low, int High, IReadOnlyList<int>? Allowed)
    {
        /// <summary>How many lanes out a lane is, once it has been carried on to the junction. 0 if it will do.</summary>
        public int Miss(int lane)
        {
            if (Allowed is null)
            {
                return 0;
            }

            int there = Math.Clamp(lane + Shift, Low, High);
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
                // The lanes carried on to the one allowed, or else to the nearest to it that can be reached: one
                // lane, or at either end of the range all those beyond.
                int there = Math.Clamp(allowed, Low, High);
                int first = there == Low ? 0 : there - Shift;
                int last = there == High ? count - 1 : there - Shift;
                int lane = Math.Clamp(natural, Math.Clamp(first, 0, count - 1), Math.Clamp(last, 0, count - 1));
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
        private readonly Dictionary<JunctionArm, int> _pockets = [];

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
        /// How far lane numbers move over going straight on from one road to the next through a node that isn't a
        /// junction: by the lanes gained that are for a left-turn pocket at the junction ahead, so that the others
        /// carry straight on. Other lanes are gained, and all lanes lost, on the kerb side (decision 0041).
        /// </summary>
        public int Shift(RouteStep from, RouteStep to)
        {
            int gained = LanesOn(to) - LanesOn(from);
            return gained > 0 && from.Segment != to.Segment ? Math.Min(gained, PocketAhead(InBy(to))) : 0;
        }

        // How many of the leftmost lanes of a road, travelled towards an arm's node, lead into a left-turn pocket at
        // the next junction.
        private int PocketAhead(JunctionArm arm)
        {
            if (_pockets.TryGetValue(arm, out int known))
            {
                return known;
            }

            // On to the junction, then back again.
            var way = new List<JunctionArm> { arm };
            var seen = new HashSet<SegmentId> { arm.Segment };
            int pocket = 0;
            while (true)
            {
                JunctionArm last = way[^1];
                RoadSegment segment = roads.GetSegment(last.Segment);
                NodeId node = last.AtStart ? segment.Start : segment.End;
                if (JunctionAt(node) is { } junction)
                {
                    pocket = junction.PocketLanes(last);
                    break;
                }

                SegmentId onward = roads.RoadsAt(node).FirstOrDefault(id => id != last.Segment, last.Segment);
                if (!seen.Add(onward))
                {
                    break; // A dead end, or round in a ring.
                }

                way.Add(new JunctionArm(onward, roads.GetSegment(onward).Start != node));
            }

            for (int i = way.Count - 2; i >= 0; i--)
            {
                pocket -= Math.Clamp(roads.LanesInto(way[i + 1]) - roads.LanesInto(way[i]), 0, pocket);
            }

            return _pockets[arm] = pocket;
        }

        /// <summary>
        /// What the next junction, looking through nodes that aren't one, asks of the lane on a step. A route that
        /// ends first asks nothing.
        /// </summary>
        public Wanted WantedOn(IReadOnlyList<RouteStep> steps, int i)
        {
            int shift = 0, low = 0, high = LanesOn(steps[i]) - 1;
            for (int j = i; j < steps.Count; j++)
            {
                if (j > i)
                {
                    int by = Shift(steps[j - 1], steps[j]), last = LanesOn(steps[j]) - 1;
                    shift += by;
                    low = Math.Clamp(low + by, 0, last);
                    high = Math.Clamp(high + by, 0, last);
                }

                if (JunctionAt(steps[j].To) is not null)
                {
                    return new Wanted(shift, low, high, j + 1 < steps.Count ? Allowed(steps, j) : null);
                }
            }

            return new Wanted(shift, low, high, null);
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
            if (count == 1 || agent.Kind == AgentKind.Tram) // A tram's track is in the lane beside the centre line.
            {
                return 0;
            }

            var movement = new Movement(InBy(steps[i - 1]), OutBy(step));
            foreach (JunctionHold hold in agent.Holds)
            {
                if (hold.Node == step.From && hold.Movement.In == movement.In && hold.Movement.Out == movement.Out)
                {
                    return Math.Min(hold.Movement.OutLane, count - 1);
                }
            }

            int natural = JunctionAt(step.From) is { } junction
                ? junction.OutLane(movement, previous)
                : Math.Min(previous + Shift(steps[i - 1], step), count - 1);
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
                if (lanes == 1 || agent.Kind == AgentKind.Tram)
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
            if (agent.Kind == AgentKind.Tram)
            {
                return wrong; // A tram turns where its track goes, whatever the arrows.
            }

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

        // For each lane reached from a road with more than one, through a node that isn't a junction, those on their
        // way into it, with how far each is from its start.
        private readonly Dictionary<LaneKey, List<(double Distance, Agent Agent)>> _narrowing = [];

        // The lanes among those that some vehicle turns back into, which is where one going straight on meets it.
        private readonly HashSet<LaneKey> _turnedInto = [];

        /// <summary>
        /// Lists a vehicle where lanes may run together ahead of it: where it comes, with no junction, from a road
        /// with more than one lane, or turns back the way it came (decision 0046).
        /// <paramref name="farthest"/> is how far ahead the vehicle that sees farthest does: a fast one must see a slow one that is still farther off than the slow one itself looks.
        /// </summary>
        private void ApproachNarrowing(Vehicle vehicle, double farthest)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < farthest; i++)
            {
                if ((LanesOn(steps[i - 1]) > 1 || steps[i - 1].Segment == steps[i].Segment)
                    && plans.JunctionAt(steps[i].From) is null)
                {
                    ListAt(_narrowing, KeyOn(agent, i)).Add((offset, agent));
                    if (steps[i - 1].Segment == steps[i].Segment)
                    {
                        _turnedInto.Add(KeyOn(agent, i));
                    }
                }

                offset += steps[i].Length;
            }
        }

        /// <summary>
        /// Lists a vehicle going straight on into a lane that another turns back into, so that the two see each other
        /// whichever of them is nearer (decision 0047). Called once all have been through <see cref="ApproachNarrowing"/>.
        /// </summary>
        private void ApproachTurnedInto(Vehicle vehicle, double farthest)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < farthest; i++)
            {
                // Those from more lanes than one, and those turning back, are listed already.
                if (LanesOn(steps[i - 1]) <= 1 && steps[i - 1].Segment != steps[i].Segment
                    && _turnedInto.Contains(KeyOn(agent, i)) && plans.JunctionAt(steps[i].From) is null)
                {
                    ListAt(_narrowing, KeyOn(agent, i)).Add((offset, agent));
                }

                offset += steps[i].Length;
            }
        }

        /// <summary>
        /// Cuts a move short to fall in behind those from the other lanes of its road that are nearer to where the
        /// lanes run together (ties by ID), so that it doesn't have to stop at once when it gets there.
        /// </summary>
        private double FallIn(Vehicle vehicle, double travel)
        {
            Agent agent = vehicle.Agent;
            if (_narrowing.Count == 0 || deltaSeconds <= 0)
            {
                return travel;
            }

            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double far = Reaches(agent);
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            double slowest = Math.Max(0, agent.Velocity - (BrakingRate(agent) * deltaSeconds)) * deltaSeconds;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < far; i++)
            {
                if (_narrowing.TryGetValue(KeyOn(agent, i), out List<(double Distance, Agent Agent)>? list))
                {
                    foreach ((double theirs, Agent other) in list)
                    {
                        bool before = theirs < offset || (theirs == offset && other.Id.Value < agent.Id.Value);

                        // One in its own lane is followed anyway.
                        if (before && other != agent && other.State == AgentState.Travelling
                            && !SharesLane(agent, other))
                        {
                            double room = Math.Max(0, offset - theirs - SpacingBehind(other));
                            double follow = FollowingSpeed(agent, room, other) * deltaSeconds;
                            travel = Math.Min(travel, Math.Max(follow, slowest));
                        }
                    }
                }

                offset += steps[i].Length;
            }

            return travel;
        }

        private static bool SharesLane(Agent a, Agent b) =>
            a.Lane == b.Lane && WayKey.Of(a.Route!.Steps[a.StepIndex]) == WayKey.Of(b.Route!.Steps[b.StepIndex]);

        /// <summary>Changes of lane made this step.</summary>
        public int LaneChanges { get; private set; }

        // While lanes are changed: the vehicles on each lane's road, front to back, and those that have it ahead
        // of them on their route, with how far they are from its start.
        private readonly Dictionary<LaneKey, List<Agent>> _present = [];
        private readonly Dictionary<LaneKey, List<(double Distance, Agent Agent)>> _coming = [];

        /// <summary>
        /// Moves vehicles over by one lane where that is safe: first those that have to for their next turn, then
        /// those that get on faster. Each sees the changes made before it.
        /// </summary>
        /// <param name="agents">The vehicles, nearest the end of its segment first, then lowest ID.</param>
        private void ChangeLanes(List<Agent> agents)
        {
            List<Agent>? candidates = null;
            foreach (Agent agent in agents)
            {
                agent.LaneChangeWait = Math.Max(0, agent.LaneChangeWait - deltaSeconds);
                if (deltaSeconds > 0 && LanesOn(agent.Route!.Steps[agent.StepIndex]) > 1 && MayChange(agent))
                {
                    (candidates ??= []).Add(agent);
                }
            }

            if (candidates is null)
            {
                return;
            }

            // The order of the agents is the order along each road.
            foreach (Agent agent in agents)
            {
                ListAt(_present, KeyOn(agent, agent.StepIndex)).Add(agent);
                Announce(agent);
            }

            var changed = new HashSet<Agent>();
            foreach (Agent agent in candidates)
            {
                Wanted wanted = plans.WantedOn(agent.Route!.Steps, agent.StepIndex);
                int target = wanted.Nearest(agent.Lane, LanesOn(agent.Route.Steps[agent.StepIndex]));
                int next = agent.Lane + Math.Sign(target - agent.Lane);
                if (wanted.Miss(agent.Lane) > wanted.Miss(target) && IsSafe(agent, next))
                {
                    MoveOver(agent, next);
                    changed.Add(agent);
                }
            }

            foreach (Agent agent in candidates)
            {
                if (agent.LaneChangeWait <= 0 && !changed.Contains(agent) && BetterLane(agent) is { } lane)
                {
                    MoveOver(agent, lane);
                }
            }
        }

        /// <summary>
        /// Whether a vehicle is on the road, holds no junction and has room left to change lanes in before the next one.
        /// </summary>
        private bool MayChange(Agent agent)
        {
            if (agent.Kind == AgentKind.Tram || agent.Holds.Count > 0 || agent is { StepIndex: 0, DistanceOnStep: 0 })
            {
                return false;
            }

            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double braking = BrakingDistance(agent);
            double needed = radius + Math.Max(SpacingBehind(agent), braking);
            double distance = -agent.DistanceOnStep;
            // A junction past there can't begin too near: it takes less than half of the road into it.
            for (int i = agent.StepIndex; i < steps.Count && distance < needed; i++)
            {
                distance += steps[i].Length;
                if (plans.JunctionAt(steps[i].To) is { } junction)
                {
                    // And still able to stop at the line, where that is farther from the node (decision 0040).
                    return distance >= Math.Max(needed, junction.StopDistance(InBy(steps[i]), radius) + braking) - Epsilon;
                }
            }

            return true;
        }

        /// <summary>Lists a vehicle against the lanes it will come to that it could be close behind someone in.</summary>
        private void Announce(Agent agent)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double far = Reaches(agent);
            double distance = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && distance < far; i++)
            {
                ListAt(_coming, KeyOn(agent, i)).Add((distance, agent));
                distance += steps[i].Length;
            }
        }

        /// <summary>How far ahead of a vehicle another can be and still make it slow down.</summary>
        private double Reaches(Agent agent)
        {
            double quickest = agent.Velocity + (AccelerationRate(agent) * deltaSeconds);

            // The fastest of the roads it could be on by the end of the step, and no less than its own speed.
            double limit = agent.Speed;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double start = -agent.DistanceOnStep;
            for (int i = agent.StepIndex; i < steps.Count && start < quickest * deltaSeconds; i++)
            {
                limit = Math.Max(limit, DesiredSpeed(roads, agent, steps[i]));
                start += steps[i].Length;
            }

            double speed = Math.Max(agent.Velocity, Math.Min(limit, quickest));
            return _longest + StoppingDistance(agent, speed) + (speed * options.TimeHeadway);
        }

        /// <summary>
        /// The speed a vehicle is down to this step if it brakes no harder than is comfortable, which is half as
        /// hard as it can.
        /// </summary>
        private double ComfortableSpeed(Agent agent) =>
            Math.Max(0, agent.Velocity - (BrakingRate(agent) / 2 * deltaSeconds));

        private bool CanFollow(Agent follower, double distance, Agent leader)
        {
            double room = distance - SpacingBehind(leader);
            return room >= -Epsilon
                && FollowingSpeed(follower, Math.Max(0, room), leader) >= ComfortableSpeed(follower) - Epsilon;
        }

        /// <summary>
        /// Whether a vehicle can move to a lane with neither it nor whoever is then behind it having to brake hard.
        /// </summary>
        private bool IsSafe(Agent agent, int lane)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            var key = new LaneKey(WayKey.Of(steps[agent.StepIndex]), lane);
            double along = agent.DistanceOnStep;

            // Those on this road: the nearest ahead, and the nearest behind.
            Agent? leader = null;
            if (_present.TryGetValue(key, out List<Agent>? queue))
            {
                foreach (Agent other in queue)
                {
                    if (other.DistanceOnStep >= along)
                    {
                        leader = other;
                        continue;
                    }

                    if (!CanFollow(other, along - other.DistanceOnStep, agent))
                    {
                        return false;
                    }

                    break;
                }
            }

            if (leader is not null && !CanFollow(agent, leader.DistanceOnStep - along, leader))
            {
                return false;
            }

            // The back of a long one that has gone on may still be across the end of the lane.
            if (leader is null && _overhangs.TryGetValue(key, out List<(Agent Agent, Overhang Tail)>? over))
            {
                foreach ((Agent other, Overhang tail) in over)
                {
                    double distance = steps[agent.StepIndex].Length - along + tail.Past;
                    if (other != agent && tail.Past < SpacingBehind(other) && !CanFollow(agent, distance, other))
                    {
                        return false;
                    }
                }
            }

            // Those about to come on to it from the road before.
            if (_coming.TryGetValue(key, out List<(double Distance, Agent Agent)>? coming))
            {
                foreach ((double distance, Agent other) in coming)
                {
                    if (other != agent && !CanFollow(other, distance + along, agent))
                    {
                        return false;
                    }
                }
            }

            // And those further along the way it would then go.
            foreach ((double distance, Agent other) in TailsAhead(agent, lane))
            {
                if (!CanFollow(agent, distance, other))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The last vehicle in each lane further along the route that a vehicle in a lane would have to see, with how
        /// far ahead of it each is.
        /// </summary>
        private IEnumerable<(double Distance, Agent Agent)> TailsAhead(Agent agent, int lane)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double far = Reaches(agent);
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            int previous = lane;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < far; i++)
            {
                previous = plans.Next(agent, i, previous);
                if (_present.TryGetValue(new LaneKey(WayKey.Of(steps[i]), previous), out List<Agent>? queue)
                    && queue.Count > 0 && queue[^1] != agent)
                {
                    yield return (offset + queue[^1].DistanceOnStep, queue[^1]);
                }

                offset += steps[i].Length;
            }
        }

        /// <summary>
        /// How far ahead the next vehicle is in a lane, up to <paramref name="far"/>, and how many are near ahead
        /// on the same road.
        /// </summary>
        private (double Distance, int Count) Ahead(Agent agent, int lane, double far)
        {
            var key = new LaneKey(WayKey.Of(agent.Route!.Steps[agent.StepIndex]), lane);
            double distance = double.PositiveInfinity;
            int count = 0;
            if (_present.TryGetValue(key, out List<Agent>? queue))
            {
                // One level with it counts as ahead if it has the lower ID.
                foreach (Agent other in queue)
                {
                    double gap = other.DistanceOnStep - agent.DistanceOnStep;
                    if (other != agent && (gap > 0 || (gap == 0 && other.Id.Value < agent.Id.Value)))
                    {
                        distance = Math.Min(distance, gap);
                        count += gap <= LaneLookDistance ? 1 : 0;
                    }
                }
            }

            if (double.IsPositiveInfinity(distance))
            {
                foreach ((double gap, _) in TailsAhead(agent, lane))
                {
                    distance = gap;
                    break;
                }
            }

            return (Math.Min(distance, far), count);
        }

        /// <summary>
        /// A neighbouring lane that the next turn can also be made from, where a vehicle held up in its own would
        /// clearly get on better, or <see langword="null"/>.
        /// </summary>
        private int? BetterLane(Agent agent)
        {
            RouteStep step = agent.Route!.Steps[agent.StepIndex];
            Wanted wanted = plans.WantedOn(agent.Route.Steps, agent.StepIndex);
            if (wanted.Miss(agent.Lane) > 0)
            {
                return null;
            }

            double far = Reaches(agent) + (2 * options.MinimumSpacing);
            (double distance, int count) = Ahead(agent, agent.Lane, far);
            if (distance >= far)
            {
                return null; // Nothing holds it up.
            }

            int? best = null;
            double room = 0;
            int lanes = LanesOn(step);
            foreach (int lane in (ReadOnlySpan<int>)[agent.Lane - 1, agent.Lane + 1])
            {
                if (lane < 0 || lane >= lanes || wanted.Miss(lane) > 0)
                {
                    continue;
                }

                (double there, int ahead) = Ahead(agent, lane, far);
                bool better = (there >= distance + (2 * options.MinimumSpacing) && ahead <= count) || (ahead + 1 < count && there >= distance);
                if (better && there > room && IsSafe(agent, lane))
                {
                    (best, room) = (lane, there);
                }
            }

            return best;
        }

        private void MoveOver(Agent agent, int lane)
        {
            _present[KeyOn(agent, agent.StepIndex)].Remove(agent);
            agent.Lane = lane;
            agent.LaneChangeWait = LaneChangeCooldownSeconds;
            agent.Planned.Clear();
            LaneChanges++;

            List<Agent> queue = ListAt(_present, KeyOn(agent, agent.StepIndex));
            int at = 0;
            while (at < queue.Count && IsBefore(queue[at], agent))
            {
                at++;
            }

            queue.Insert(at, agent);

            // What was listed for the lanes it would have taken is left: it only makes others more careful.
            Announce(agent);
        }

        private static bool IsBefore(Agent a, Agent b)
        {
            int order = (a.Route!.Steps[a.StepIndex].Length - a.DistanceOnStep)
                .CompareTo(b.Route!.Steps[b.StepIndex].Length - b.DistanceOnStep);
            return order < 0 || (order == 0 && a.Id.Value < b.Id.Value);
        }
    }
}
