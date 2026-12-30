using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// How the vehicles move in one step (decisions 0021, 0024, 0031, 0032 and 0036).
public sealed partial class AgentTechnique
{
    /// <summary>Distances closer than this, in metres, count as the same at junctions.</summary>
    private const double Epsilon = 1e-6;

    /// <summary>A way along a road: a segment, travelled in one direction. It has one or more lanes.</summary>
    private readonly record struct WayKey(int Segment, bool Forward)
    {
        public static WayKey Of(RouteStep step) => new(step.Segment.Value, step.Forward);
    }

    /// <summary>One lane of a way, 0 being the leftmost (decision 0037).</summary>
    private readonly record struct LaneKey(WayKey Way, int Lane);


    /// <summary>
    /// The speed at which a vehicle closes up on the one ahead whatever the headway, in metres per second, so
    /// that a queue stands the minimum spacing apart rather than creeping towards it for ever.
    /// </summary>
    private const double CrawlSpeed = 1;

    /// <summary>
    /// The shortest road out of a wide junction on which a vehicle may follow a moving one into it before there
    /// is room to stand clear of it, in metres (decision 0040). On shorter ones that fills up loops of road.
    /// </summary>
    private const double FlowingExitLength = 80;

    private enum Turn
    {
        Waiting,
        OnStack,
        Moved,
    }

    /// <summary>A junction on a vehicle's way that it has yet to take.</summary>
    /// <param name="Node">The junction's node.</param>
    /// <param name="Distance">How far along the route the node is from where the vehicle started the step, in metres.</param>
    /// <param name="Movement">Which way the vehicle goes through it, and in which lanes.</param>
    /// <param name="Junction">Its layout.</param>
    /// <param name="Red">Whether the vehicle's arm has a red light.</param>
    /// <param name="Walkers">Whether people are crossing its way through, so that it may not go in yet.</param>
    /// <param name="Entry">How far before the node the junction begins on the way in (decision 0040).</param>
    /// <param name="Exit">How far past the node it ends on the way out.</param>
    private readonly record struct Gate(
        NodeId Node, double Distance, Movement Movement, Junction Junction, bool Red, bool Walkers, double Entry, double Exit);

    private static JunctionArm InBy(RouteStep step) => new(step.Segment, AtStart: !step.Forward);

    private static JunctionArm OutBy(RouteStep step) => new(step.Segment, AtStart: step.Forward);

    /// <summary>The movement through the node at the end of a step.</summary>
    private static Movement MovementAt(IReadOnlyList<RouteStep> steps, int i) =>
        new(InBy(steps[i]), i + 1 < steps.Count ? OutBy(steps[i + 1]) : null);

    /// <summary>A travelling vehicle during one step.</summary>
    private sealed class Vehicle(Agent agent, Lane lane, double furthest, bool arrives)
    {
        public Agent Agent { get; } = agent;

        /// <summary>The lane it was in at the start of the step, and its slot there.</summary>
        public Lane Lane { get; } = lane;

        /// <summary>Its slot, or -1 for a vehicle that has yet to set off from a junction and isn't on the road.</summary>
        public int Slot { get; set; }

        /// <summary>This step takes it no further than this, in metres.</summary>
        public double Furthest { get; } = furthest;

        /// <summary>Whether going that far takes it to the end of its route.</summary>
        public bool Arrives { get; } = arrives;

        /// <summary>How far ahead it has to look for vehicles: further than it can go if it must see across junctions.</summary>
        public double Horizon { get; set; } = furthest;

        /// <summary>The junctions it might have to take this step, nearest first; <see langword="null"/> if none.</summary>
        public List<Gate>? Gates { get; set; }

        /// <summary>For one setting off, the vehicle setting off into the same lane just before it.</summary>
        public Vehicle? Previous { get; set; }

        /// <summary>Whether it, or the vehicle it is queueing behind, is stopped by a red light.</summary>
        public bool HeldByRed { get; set; }

        public Turn Turn { get; set; }

        /// <summary>
        /// Set to break a circle of vehicles each waiting for the next: it moves without waiting for
        /// vehicles in other lanes, seeing them where they are.
        /// </summary>
        public bool GoesFirst { get; set; }
    }

    /// <summary>
    /// The vehicles in a lane, front to back. <see cref="Members"/> starts as the vehicles that were in the
    /// lane at the start of the step, in order. A vehicle that leaves its slot is nulled, and one that
    /// enters is added at the back: it must keep its spacing from the one that was last, so it is
    /// behind them all.
    /// </summary>
    private sealed class Lane
    {
        public List<Vehicle?> Members { get; } = [];

        /// <summary>The first slot that might still hold a vehicle.</summary>
        public int Head { get; set; }

        /// <summary>The last vehicle so far to be setting off into the lane, and how many there are.</summary>
        public (Vehicle? Last, int Count) SettingOff { get; set; }

        /// <summary>The vehicle furthest back (using its current position), or <see langword="null"/> if the lane is empty.</summary>
        public Vehicle? Tail => Ahead(Members.Count);

        /// <summary>The nearest vehicle ahead of a slot, or <see langword="null"/> if it is the front one.</summary>
        public Vehicle? Ahead(int slot)
        {
            for (int i = slot - 1; i >= Head; i--)
            {
                if (Members[i] is { } vehicle)
                {
                    return vehicle;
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

    /// <summary>Who goes first where several want a junction: the lower goes first.</summary>
    private readonly record struct Rank(
        double Patience, (int SettingOff, double Speed, int SideRoad, int Turn) Priority, double Distance, int Id)
        : IComparable<Rank>
    {
        public int CompareTo(Rank other)
        {
            // Patience is minus the time waited once that has run out, and zero before.
            int order = Patience.CompareTo(other.Patience);
            order = order != 0 ? order : Priority.CompareTo(other.Priority);
            order = order != 0 ? order : Distance.CompareTo(other.Distance);
            return order != 0 ? order : Id.CompareTo(other.Id);
        }
    }

    /// <summary>The lanes, the junctions, and who is about to enter each, while the vehicles move for one step.</summary>
    private sealed partial class Traffic(
        RoadNetwork roads, AgentOptions options, Rings rings, Corners corners, LanePlans plans, double deltaSeconds, double seconds)
    {
        /// <summary>Turns made from a lane without the arrow for them, this step.</summary>
        public int WrongLaneTurns { get; private set; }

        private readonly double radius = options.JunctionRadius;

        // The most room any vehicle moving this step needs behind it: a car's, unless there is a longer one.
        private double _longest = options.MinimumSpacing;

        // For each junction that a long vehicle is coming to or holds, the room the longest such needs behind it:
        // what one must leave that may have to stop behind a vehicle turning the same way out of it.
        private readonly Dictionary<NodeId, double> _longAt = [];

        // For each lane, the backs of long vehicles that are still across its end, their fronts having gone on.
        private readonly Dictionary<LaneKey, List<(Agent Agent, Overhang Tail)>> _overhangs = [];

        // The trams on the move this step: what is behind one's back waits for it to move.
        private Dictionary<Agent, Vehicle>? _trams;

        /// <summary>How far behind a vehicle's position the one following it stays: its length and the gap.</summary>
        private double SpacingBehind(Agent leader) => leader.Length + options.MinimumGap;

        /// <summary>How much longer a vehicle is than a car, which is what the rules allow for by themselves.</summary>
        private double Extra(Agent agent) => Math.Max(0, agent.Length - options.VehicleLength);

        // How many cars' worth of a ring a vehicle takes up.
        private int RingUnits(Agent agent) =>
            (int)Math.Max(1, Math.Ceiling((SpacingBehind(agent) / options.MinimumSpacing) - Epsilon));

        private readonly Dictionary<LaneKey, Lane> _lanes = [];
        private readonly Dictionary<NodeId, Junction?> _junctions = [];

        // For each junction, the movements that are in it: held at the start of the step, taken during it, or
        // claimed by one that has waited too long. Nothing is taken out until the next step, so two that cross
        // never pass in the same step.
        private readonly Dictionary<NodeId, List<(Movement Movement, Agent Agent)>> _taken = [];

        // For each junction, those that could reach it this step, in the order they get it.
        private readonly Dictionary<NodeId, List<(Rank Rank, Movement Movement, Vehicle Vehicle)>> _wanting = [];

        // For each lane that starts where there is no junction, the vehicles that could be within the spacing of
        // entering it during this step, with how far each had to go to its start, nearest first (ties by ID).
        // That order says who goes first where lanes merge.
        private readonly Dictionary<LaneKey, List<(double Distance, Vehicle Vehicle)>> _approaching = [];

        // For each lane that starts at a junction, the vehicles that may have to stop behind one turning into it.
        private readonly Dictionary<LaneKey, List<Vehicle>> _merging = [];

        // Lanes with a vehicle that has just come to their very start, too fast to stop there.
        private readonly HashSet<LaneKey> _justEntered = [];

        // Lanes a vehicle has waited too long to set off into: those that can still stop leave room for it.
        // With the room the longest of those waiting there needs behind it.
        private readonly Dictionary<LaneKey, double> _claimed = [];

        // How many vehicles are going round each ring, counting those let in during the step.
        private readonly Dictionary<Ring, int> _round = [];

        // Trams speed up and brake more gently than the rest. Each sum is done with the rates of the vehicle whose
        // speed it is about.
        private double BrakingRate(Agent agent) => agent.Kind == AgentKind.Tram ? options.TramDeceleration : options.Deceleration;

        private double AccelerationRate(Agent agent) => agent.Kind == AgentKind.Tram ? options.TramAcceleration : options.Acceleration;

        private double StoppingDistance(Agent agent, double speed) => Driving.StoppingDistance(speed, BrakingRate(agent), deltaSeconds);

        private double BrakingDistance(Agent agent, double speed) => Driving.BrakingDistance(speed, BrakingRate(agent), deltaSeconds);

        // Its braking distance at the speed it is going.
        private double BrakingDistance(Agent agent) => BrakingDistance(agent, agent.Velocity);

        private double MaxSpeed(Agent agent, double distance, double target = 0, double headway = 0) =>
            Driving.MaxSpeed(distance, target, headway, BrakingRate(agent), deltaSeconds);

        /// <summary>
        /// The speed a vehicle goes this step with nothing in the way, and whether that takes it to the end of
        /// its route. It speeds up only so fast, keeps to the limit, and slows in time for a lower one ahead,
        /// for turns and bends, and to turn off the road at the end of its route.
        /// </summary>
        private (double Speed, bool Arrives) FreeSpeed(Agent agent)
        {
            if (deltaSeconds <= 0 || agent.IsHalted)
            {
                return (0, false);
            }

            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double speed = Math.Min(
                agent.Velocity + (AccelerationRate(agent) * deltaSeconds),
                Reach(roads, agent, deltaSeconds).Distance / deltaSeconds);

            // Come to the very start of a step, it is still in the turn on to it.
            // The road it came by may have been removed or split since: only the way ahead is kept up to date.
            if (agent.StepIndex > 0 && agent.DistanceOnStep < Epsilon && roads.ContainsSegment(steps[agent.StepIndex - 1].Segment))
            {
                speed = Math.Min(speed, corners.TurnSpeed(steps[agent.StepIndex - 1], steps[agent.StepIndex]));
            }

            double far = StoppingDistance(agent, speed);
            double start = -agent.DistanceOnStep; // How far ahead the step starts.
            for (int i = agent.StepIndex; i < steps.Count && start < far; i++)
            {
                RouteStep step = steps[i];
                if (i > agent.StepIndex)
                {
                    SlowFor(start, DesiredSpeed(roads, agent, step));
                }

                double end = agent.EndOf(i);
                foreach ((double along, double corner) in corners.BendsOn(step.Segment))
                {
                    double bend = step.Forward ? along : step.Length - along;
                    if (bend <= end)
                    {
                        SlowFor(start + bend, corner);
                    }
                }

                start += end;
                if (i + 1 < steps.Count)
                {
                    SlowFor(start, corners.TurnSpeed(step, steps[i + 1]));
                }
                else if (start < far)
                {
                    // Brakes as if to stand there, but no slower than it turns off at: so the step that gets
                    // there is slow enough to stand from, which MaxSpeed with that as its target would not be.
                    // One that stops in its lane does stand there.
                    speed = Math.Min(speed, agent.HaltsInLane
                        ? MaxSpeed(agent, start)
                        : Math.Max(ArrivalSpeed, MaxSpeed(agent, start)));
                }
            }

            // A limit that has just been lowered is braked for like any other.
            speed = Math.Max(speed, agent.Velocity - (BrakingRate(agent) * deltaSeconds));

            double left = agent.EndOf(agent.StepIndex) - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && left <= (speed * deltaSeconds) + Epsilon; i++)
            {
                left += agent.EndOf(i);
            }

            return (speed, (speed * deltaSeconds) + Epsilon >= left);

            void SlowFor(double distance, double target)
            {
                if (distance > -Epsilon && target < speed)
                {
                    speed = Math.Min(speed, MaxSpeed(agent, distance, target));
                }
            }
        }

        /// <summary>The movement through the node at the end of a step, with the lanes used.</summary>
        private Movement MovementAt(Agent agent, int i)
        {
            Movement movement = AgentTechnique.MovementAt(agent.Route!.Steps, i);
            return movement with { InLane = LaneOn(agent, i), OutLane = movement.Out is null ? 0 : LaneOn(agent, i + 1) };
        }

        private Lane LaneAt(LaneKey key)
        {
            if (!_lanes.TryGetValue(key, out Lane? lane))
            {
                _lanes[key] = lane = new Lane();
            }

            return lane;
        }

        private Junction? JunctionAt(NodeId node)
        {
            if (!_junctions.TryGetValue(node, out Junction? junction))
            {
                _junctions[node] = junction = Junction.At(roads, node);
            }

            return junction;
        }

        private static List<T> ListAt<TKey, T>(Dictionary<TKey, List<T>> lists, TKey key)
            where TKey : notnull
        {
            if (!lists.TryGetValue(key, out List<T>? list))
            {
                lists[key] = list = [];
            }

            return list;
        }

        public void Run(List<Agent> agents)
        {
            // Nearest the end of its segment first, then lowest ID. Within a lane that is the order along it.
            static double Remaining(Agent agent) => agent.Route!.Steps[agent.StepIndex].Length - agent.DistanceOnStep;
            agents.Sort((a, b) =>
            {
                int byDistance = Remaining(a).CompareTo(Remaining(b));
                return byDistance != 0 ? byDistance : a.Id.Value.CompareTo(b.Id.Value);
            });

            foreach (Agent agent in agents)
            {
                agent.Planned.Clear();
                _longest = Math.Max(_longest, SpacingBehind(agent));
                foreach (Overhang tail in agent.Trail)
                {
                    ListAt(_overhangs, new LaneKey(WayKey.Of(tail.Step), tail.Lane)).Add((agent, tail));
                }
            }

            // Those still beside the road take no part until there is room for them.
            List<Agent> waiting = [];
            if (agents.Exists(agent => agent.IsPullingOut))
            {
                waiting = agents.FindAll(agent => agent.IsPullingOut);
                agents = agents.FindAll(agent => !agent.IsPullingOut);
            }

            CallLeftStages(agents);
            ChooseStartingLanes(agents);
            ChangeLanes(agents);
            foreach (Agent agent in agents)
            {
                agent.Planned.Clear();
            }

            foreach (Agent agent in agents)
            {
                agent.Lane = LaneOn(agent, agent.StepIndex);
            }

            Occupy(agents);
            CountRings(agents);
            if (waiting.Count > 0)
            {
                Admit(waiting, agents);
                agents.Sort((a, b) =>
                {
                    int byDistance = Remaining(a).CompareTo(Remaining(b));
                    return byDistance != 0 ? byDistance : a.Id.Value.CompareTo(b.Id.Value);
                });
                foreach (Agent agent in agents)
                {
                    agent.Planned.Clear();
                    agent.Lane = Math.Min(agent.Lane, LanesOn(agent.Route!.Steps[agent.StepIndex]) - 1);
                }
            }
            var vehicles = new List<Vehicle>(agents.Count);
            var order = new Dictionary<Vehicle, int>(agents.Count);
            double farthest = 0;
            foreach (Agent agent in agents)
            {
                farthest = Math.Max(farthest, Reaches(agent));
            }

            foreach (Agent agent in agents)
            {
                (double speed, bool arrives) = FreeSpeed(agent);
                var vehicle = new Vehicle(agent, LaneAt(KeyOn(agent, agent.StepIndex)), speed * deltaSeconds, arrives);
                FindGates(vehicle, speed);
                if (Extra(agent) > 0)
                {
                    foreach (NodeId node in (vehicle.Gates ?? []).Select(gate => gate.Node).Concat(agent.Holds.Select(hold => hold.Node)))
                    {
                        _longAt[node] = Math.Max(_longAt.GetValueOrDefault(node), SpacingBehind(agent));
                    }
                }

                if (agent.Kind == AgentKind.Tram)
                {
                    (_trams ??= [])[agent] = vehicle;
                }

                order[vehicle] = vehicles.Count;
                vehicles.Add(vehicle);
                Approach(vehicle, StoppingDistance(agent, speed));
                ApproachNarrowing(vehicle, farthest);
                if (agent.DistanceOnStep < Epsilon && BrakingDistance(agent) > 0)
                {
                    _justEntered.Add(KeyOn(agent, agent.StepIndex));
                }
            }

            if (_turnedInto.Count > 0)
            {
                foreach (Vehicle vehicle in vehicles)
                {
                    ApproachTurnedInto(vehicle, farthest);
                }
            }

            foreach (List<(double Distance, Vehicle Vehicle)> list in _approaching.Values)
            {
                list.Sort(static (a, b) =>
                {
                    int byDistance = a.Distance.CompareTo(b.Distance);
                    return byDistance != 0 ? byDistance : a.Vehicle.Agent.Id.Value.CompareTo(b.Vehicle.Agent.Id.Value);
                });
            }

            foreach (Vehicle vehicle in vehicles)
            {
                Agent agent = vehicle.Agent;
                Lane lane = vehicle.Lane;
                bool waitsForGap = MustWaitForGap(vehicle);
                if (waitsForGap || IsSettingOff(vehicle))
                {
                    // It isn't on the road until it has its junction, or a gap. They are sorted by ID where
                    // they start together.
                    vehicle.Slot = -1;
                    vehicle.Previous = lane.SettingOff.Last;
                    lane.SettingOff = (vehicle, lane.SettingOff.Count + 1);
                }
                else
                {
                    vehicle.Slot = lane.Members.Count;
                    lane.Members.Add(vehicle);
                }

                if (waitsForGap)
                {
                    agent.IsWaitingToSetOff = true;
                    agent.JunctionWaitSeconds += deltaSeconds;
                    if (agent.JunctionWaitSeconds >= options.JunctionPatienceSeconds)
                    {
                        LaneKey first = KeyOn(agent, 0);
                        _claimed[first] = Math.Max(_claimed.GetValueOrDefault(first), SpacingBehind(agent));
                    }
                }
                else if (vehicle.Slot >= 0 || lane.SettingOff.Count <= (vehicle.Furthest / options.MinimumSpacing) + 1)
                {
                    // Of those setting off into one lane, only as many as could all get away in a step are considered.
                    Want(vehicle);
                }
            }

            foreach (List<(Rank Rank, Movement Movement, Vehicle Vehicle)> list in _wanting.Values)
            {
                list.Sort(static (a, b) => a.Rank.CompareTo(b.Rank));
            }

            // Each vehicle moves after the ones it has to see in their new places. A stack rather than
            // recursion, because a queue can be thousands long.
            var stack = new List<Vehicle>();
            foreach (Vehicle first in vehicles)
            {
                if (first.Turn == Turn.Moved)
                {
                    continue;
                }

                Push(stack, first);
                while (stack.Count > 0)
                {
                    Vehicle vehicle = stack[^1];
                    Vehicle? before = WaitsFor(vehicle);
                    if (before is null)
                    {
                        Move(vehicle);
                        vehicle.Turn = Turn.Moved;
                        stack.RemoveAt(stack.Count - 1);
                    }
                    else if (before.Turn == Turn.Waiting)
                    {
                        Push(stack, before);
                    }
                    else
                    {
                        BreakCircle(stack, before, order);
                    }
                }
            }
        }

        /// <summary>
        /// Brings what a vehicle holds up to date with its route and the roads, and gives it any junction it
        /// finds itself in without having taken it, such as one a new road has just made round it.
        /// </summary>
        private void FindWhatItHolds(Agent agent)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            RouteStep now = steps[agent.StepIndex];
            List<JunctionHold> holds = agent.Holds;
            for (int i = holds.Count - 1; i >= 0; i--)
            {
                JunctionHold hold = holds[i];
                if (JunctionAt(hold.Node) is not { } held
                    || hold.Movement.In is { } from && (!roads.ContainsSegment(from.Segment) || held.LanesInto(from) == 0)
                    || hold.Movement.Out is { } to && (!roads.ContainsSegment(to.Segment) || held.LanesOutOf(to) == 0))
                {
                    holds.RemoveAt(i);
                }
                else if (hold.Node == now.To && agent.StepIndex + 1 < steps.Count && hold.Movement.Out is not null)
                {
                    // Sent somewhere else on its way in: it may now leave by another arm.
                    JunctionArm onward = OutBy(steps[agent.StepIndex + 1]);
                    double exit = JunctionAt(hold.Node)!.StopDistance(onward, radius);
                    holds[i] = hold with
                    {
                        Movement = hold.Movement with { Out = onward, OutLane = LaneOn(agent, agent.StepIndex + 1) },
                        MetresLeft = hold.MetresLeft + (exit - hold.Exit),
                        Exit = exit,
                    };
                }
            }

            LetGoAtLights(agent);

            if (agent.StepIndex == 0 && agent.DistanceOnStep == 0 && holds.Count == 0)
            {
                return; // Yet to set off.
            }

            // Behind it.
            if (JunctionAt(now.From) is { } behind && !Holds(agent, now.From))
            {
                double exit = behind.StopDistance(OutBy(now), radius);
                if (agent.DistanceOnStep < radius + Extra(agent) - Epsilon)
                {
                    JunctionArm? from = agent.StepIndex > 0 && roads.ContainsSegment(steps[agent.StepIndex - 1].Segment)
                        ? InBy(steps[agent.StepIndex - 1])
                        : null;
                    var movement = new Movement(from, OutBy(now), agent.Lane, agent.Lane);
                    double entry = from is { } arm ? behind.StopDistance(arm, radius) : radius;
                    holds.Add(new JunctionHold(now.From, movement, exit - agent.DistanceOnStep, entry, exit));
                }
            }

            // Ahead of it.
            double distance = -agent.DistanceOnStep;
            for (int i = agent.StepIndex; i < steps.Count; i++)
            {
                if (agent.EndsShort(i))
                {
                    break;
                }

                distance += steps[i].Length;
                Junction? junction = JunctionAt(steps[i].To);
                double entry = junction?.StopDistance(InBy(steps[i]), radius) ?? radius;
                if (distance >= entry - Epsilon)
                {
                    break;
                }

                if (junction is not null && !Holds(agent, steps[i].To))
                {
                    Movement movement = MovementAt(agent, i);
                    double exit = movement.Out is { } arm ? junction.StopDistance(arm, radius) : radius;
                    holds.Add(new JunctionHold(steps[i].To, movement, distance + exit, entry, exit));
                }
            }
        }

        /// <summary>
        /// A vehicle that holds a junction but hasn't reached its stop line, and can still stop there, lets go of
        /// it when its light is no longer green, with any junctions it took beyond. One too close to stop goes on.
        /// </summary>
        private void LetGoAtLights(Agent agent)
        {
            double from = double.PositiveInfinity;
            foreach (JunctionHold hold in agent.Holds)
            {
                double stop = hold.ToNode - hold.Entry;
                if (hold.Movement.In is { } arm
                    && stop >= -Epsilon
                    && !TakenWithOneBefore(agent, hold)
                    && BrakingDistance(agent) <= stop + Epsilon
                    && (IsClosed(hold.Node, hold.Movement)
                        || (roads.SignalAt(hold.Node) is { } signal
                            && !JunctionAt(hold.Node)!.IsGreen(arm, hold.Movement.InLane, signal, seconds))))
                {
                    from = Math.Min(from, hold.ToNode);
                }
            }

            if (from < double.PositiveInfinity)
            {
                agent.Holds.RemoveAll(hold => hold.ToNode >= from);
            }
        }

        /// <summary>
        /// Whether a junction was taken with one before it, too close to stop between: that one's light is the one
        /// that counts.
        /// </summary>
        private bool TakenWithOneBefore(Agent agent, JunctionHold hold)
        {
            foreach (JunctionHold other in agent.Holds)
            {
                if (other.ToNode < hold.ToNode && hold.ToNode - hold.Entry < other.MetresLeft + Extra(agent) - Epsilon)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Holds(Agent agent, NodeId node)
        {
            foreach (JunctionHold hold in agent.Holds)
            {
                if (hold.Node == node)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Lists the junctions a vehicle doesn't hold that it could come to in this step, and those so close
        /// after them that it would have to take them at the same time to get clear.
        /// </summary>
        private void FindGates(Vehicle vehicle, double speed)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            if (agent.IsHalted)
            {
                return; // It is going nowhere.
            }

            double reach = StoppingDistance(agent, speed); // It has to decide while it can still stop.

            // Returns false once the junctions are too far ahead to matter.
            bool Add(NodeId node, double distance, Movement movement)
            {
                Junction? junction = JunctionAt(node);
                double entry = movement.In is { } from && junction is not null ? junction.StopDistance(from, radius) : radius;
                if (distance - Math.Max(entry, _longest) >= reach)
                {
                    return false;
                }

                if (junction is null)
                {
                    return true;
                }

                foreach (JunctionHold hold in agent.Holds)
                {
                    // A hold that reaches past where this gate starts is for this visit to the node.
                    if (hold.Node == node && hold.MetresLeft > distance - entry + Epsilon)
                    {
                        return true;
                    }
                }

                // On amber, one that can't stop any more goes on.
                bool red = movement.In is { } arm && roads.SignalAt(node) is { } signal && !junction.IsGreen(arm, movement.InLane, signal, seconds)
                    && !(junction.IsAmber(arm, movement.InLane, signal, seconds) && BrakingDistance(agent) > distance - entry + Epsilon);
                double exit = movement.Out is { } onward ? junction.StopDistance(onward, radius) : radius;
                bool walkers = IsClosed(node, movement) && BrakingDistance(agent) <= Math.Max(0, distance - entry) + Epsilon;
                (vehicle.Gates ??= []).Add(new Gate(node, distance, movement, junction, red, walkers, entry, exit));
                reach = Math.Max(reach, distance + exit);
                return true;
            }

            if (agent.StepIndex == 0 && agent.DistanceOnStep == 0 && agent.Holds.Count == 0)
            {
                Add(steps[0].From, 0, new Movement(null, OutBy(steps[0]), 0, LaneOn(agent, 0)));
            }

            double distance = -agent.DistanceOnStep;
            for (int i = agent.StepIndex; i < steps.Count; i++)
            {
                distance += steps[i].Length;
                if (agent.EndsShort(i) || !Add(steps[i].To, distance, MovementAt(agent, i)))
                {
                    break;
                }
            }

            // Far enough to stop, or to fall back to its headway, behind whatever is there.
            vehicle.Horizon = Math.Max(reach, StoppingDistance(agent, speed) + (speed * options.TimeHeadway));
        }

        /// <summary>Whether a vehicle has yet to set off, and is in a junction where it stands.</summary>
        private bool IsSettingOff(Vehicle vehicle) =>
            vehicle.Agent is { StepIndex: 0, DistanceOnStep: 0, Holds.Count: 0 }
            && vehicle.Gates is [var first, ..] && first.Distance < first.Entry - Epsilon;

        /// <summary>
        /// Whether a vehicle about to set off where there is no junction would be pulling out in front of one
        /// that can no longer stop behind it.
        /// </summary>
        private bool MustWaitForGap(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            if (agent is not { StepIndex: 0, DistanceOnStep: 0, Holds.Count: 0, Velocity: <= 0 } // Replanning puts a moving one at step 0.
                || JunctionAt(agent.Route!.Steps[0].From) is not null)
            {
                return false;
            }

            if (_justEntered.Contains(KeyOn(agent, 0)))
            {
                return true;
            }

            if (!_approaching.TryGetValue(KeyOn(agent, 0), out List<(double Distance, Vehicle Vehicle)>? list))
            {
                return false;
            }

            foreach ((double distance, Vehicle other) in list)
            {
                if (other != vehicle && BrakingDistance(other.Agent) > Math.Max(0, distance - SpacingBehind(agent)) + Epsilon)
                {
                    return true;
                }
            }

            return false;
        }

        private void Want(Vehicle vehicle)
        {
            if (vehicle.Gates is not [{ Red: false, Walkers: false }, ..] gates)
            {
                return; // Those waiting at a red light are in nobody's way.
            }

            Agent agent = vehicle.Agent;
            double patience = agent.JunctionWaitSeconds > 0 && agent.JunctionWaitSeconds >= options.JunctionPatienceSeconds
                ? -agent.JunctionWaitSeconds
                : 0;
            foreach (Gate gate in gates)
            {
                var rank = new Rank(patience, gate.Junction.PriorityOf(gate.Movement), gate.Distance, agent.Id.Value);
                ListAt(_wanting, gate.Node).Add((rank, gate.Movement, vehicle));
            }
        }

        private static void Push(List<Vehicle> stack, Vehicle vehicle)
        {
            vehicle.Turn = Turn.OnStack;
            stack.Add(vehicle);
        }

        /// <summary>
        /// The stack from <paramref name="again"/> up is a circle of vehicles each waiting for the next. The
        /// order of a queue can't be circular, so some of them wait for a vehicle for another reason: one in
        /// another lane or at a junction, or, on a route that comes round again, the last of their own lane. The
        /// first of those in the usual order stops waiting.
        /// </summary>
        private void BreakCircle(List<Vehicle> stack, Vehicle again, Dictionary<Vehicle, int> order)
        {
            int chosen = -1, behindTram = -1;
            for (int i = stack.IndexOf(again); i < stack.Count; i++)
            {
                Vehicle waitedFor = i + 1 < stack.Count ? stack[i + 1] : again;
                bool queued = waitedFor == stack[i].Previous || waitedFor == Leader(stack[i]);
                if (queued)
                {
                    continue;
                }

                // One waiting for a tram has the most to lose by going by where the tram was.
                ref int best = ref waitedFor.Agent.Kind == AgentKind.Tram ? ref behindTram : ref chosen;
                if (best < 0 || order[stack[i]] < order[stack[best]])
                {
                    best = i;
                }
            }

            chosen = chosen < 0 ? behindTram : chosen;
            stack[chosen].GoesFirst = true;
            while (stack.Count > chosen + 1)
            {
                stack[^1].Turn = Turn.Waiting;
                stack.RemoveAt(stack.Count - 1);
            }
        }

        private void Approach(Vehicle vehicle, double stopping)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < _longest + stopping; i++)
            {
                if (JunctionAt(steps[i].From) is null)
                {
                    ListAt(_approaching, KeyOn(agent, i)).Add((offset, vehicle));
                }
                else if (agent.Velocity > 0)
                {
                    ListAt(_merging, KeyOn(agent, i)).Add(vehicle);
                }

                offset += steps[i].Length;
            }
        }

        /// <summary>A vehicle that has to move before this one can, or <see langword="null"/> if there is none.</summary>
        private Vehicle? WaitsFor(Vehicle vehicle)
        {
            if (vehicle.Previous is { Turn: not Turn.Moved } previous)
            {
                return previous;
            }

            if (Leader(vehicle) is { } leader)
            {
                if (leader.Turn != Turn.Moved)
                {
                    return leader;
                }
            }
            else if (!vehicle.GoesFirst && LastAhead(vehicle) is { Vehicle.Turn: not Turn.Moved } next)
            {
                return next.Vehicle;
            }

            if (vehicle.GoesFirst)
            {
                return null;
            }

            if (_trams is not null && TramAcross(vehicle) is { } tram)
            {
                return tram;
            }

            // Those that get a junction before it does.
            if (vehicle.Gates is { } gates)
            {
                foreach (Gate gate in gates)
                {
                    if (!_wanting.TryGetValue(gate.Node, out List<(Rank Rank, Movement Movement, Vehicle Vehicle)>? list))
                    {
                        continue;
                    }

                    foreach ((_, Movement theirs, Vehicle other) in list)
                    {
                        if (other == vehicle)
                        {
                            break;
                        }

                        if (other.Turn != Turn.Moved && gate.Junction.Conflicts(theirs, gate.Movement))
                        {
                            return other;
                        }
                    }
                }
            }

            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset <= vehicle.Furthest; i++)
            {
                foreach (Vehicle other in GoingBefore(vehicle, KeyOn(agent, i), offset))
                {
                    if (other.Turn != Turn.Moved)
                    {
                        return other;
                    }
                }

                offset += steps[i].Length;
            }

            return null;
        }

        /// <summary>
        /// A tram yet to move whose back is still across a lane on the way. Its back moves with it, and it is so
        /// long that one going by where it was would have to stop far harder than it may.
        /// </summary>
        private Vehicle? TramAcross(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex; i < steps.Count && offset - _longest < vehicle.Horizon; i++)
            {
                if (_overhangs.TryGetValue(KeyOn(agent, i), out List<(Agent Agent, Overhang Tail)>? over))
                {
                    foreach ((Agent other, _) in over)
                    {
                        if (other != agent && _trams!.TryGetValue(other, out Vehicle? tram) && tram.Turn != Turn.Moved)
                        {
                            return tram;
                        }
                    }
                }

                if (i + 1 < steps.Count)
                {
                    offset += steps[i + 1].Length;
                }
            }

            return null;
        }

        /// <summary>The vehicle next ahead in its own lane.</summary>
        private static Vehicle? Leader(Vehicle vehicle) =>
            vehicle.Slot < 0 ? vehicle.Lane.Tail : vehicle.Lane.Ahead(vehicle.Slot);

        /// <summary>
        /// The vehicles from other lanes that go into a lane before this one does, because they started
        /// nearer to it.
        /// </summary>
        private IEnumerable<Vehicle> GoingBefore(Vehicle vehicle, LaneKey key, double distance)
        {
            if (!_approaching.TryGetValue(key, out List<(double Distance, Vehicle Vehicle)>? list))
            {
                yield break;
            }

            foreach ((double theirs, Vehicle other) in list)
            {
                if (theirs > distance || (theirs == distance && other.Agent.Id.Value >= vehicle.Agent.Id.Value))
                {
                    yield break;
                }

                if (other.Lane != vehicle.Lane)
                {
                    yield return other;
                }
            }
        }

        /// <summary>
        /// For the front vehicle of its lane, the last vehicle of the first lane further along its route
        /// that has any, and how far away that lane starts.
        /// </summary>
        private (Vehicle Vehicle, double Offset)? LastAhead(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset - _longest < vehicle.Horizon; i++)
            {
                if (_lanes.TryGetValue(KeyOn(agent, i), out Lane? next) && next.Tail is { } tail && tail != vehicle)
                {
                    return (tail, offset);
                }

                offset += steps[i].Length;
            }

            return null;
        }

        /// <summary>
        /// How far a vehicle may travel before it would be closer than the spacing to the vehicle ahead, and
        /// which that is. Negative if it is already too close. Infinity if nothing it could reach is in the way.
        /// </summary>
        private (double Room, Vehicle? Blocker) RoomAhead(Vehicle vehicle)
        {
            // None set off while one that was to go before it is still waiting.
            if (vehicle.Previous is { Agent: { State: AgentState.Travelling, StepIndex: 0, DistanceOnStep: 0, Holds.Count: 0 } } previous)
            {
                return (0, previous);
            }

            Agent agent = vehicle.Agent;
            if (Leader(vehicle) is { } leader)
            {
                return (leader.Agent.DistanceOnStep - SpacingBehind(leader.Agent) - agent.DistanceOnStep, leader);
            }

            return LastAhead(vehicle) is { } last
                ? (last.Offset + last.Vehicle.Agent.DistanceOnStep - SpacingBehind(last.Vehicle.Agent), last.Vehicle)
                : (double.PositiveInfinity, null);
        }

        /// <summary>
        /// Cuts a move short where lanes merge without a junction. A vehicle may only pass one that goes before
        /// it if it ends up the spacing clear in front of it; otherwise it stays the spacing farther from the node.
        /// </summary>
        private double GiveWay(Vehicle vehicle, double travel)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            bool cut = true;
            while (cut)
            {
                cut = false;
                double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
                for (int i = agent.StepIndex + 1; i < steps.Count && offset <= travel && !cut; i++)
                {
                    LaneKey key = KeyOn(agent, i);
                    foreach (Vehicle other in GoingBefore(vehicle, key, offset))
                    {
                        if (DistanceTo(other.Agent, key, SpacingBehind(agent)) is { } theirs
                            && travel - offset < SpacingBehind(agent) - theirs)
                        {
                            double shorter = Math.Max(0, offset - theirs - SpacingBehind(other.Agent));
                            if (shorter < travel)
                            {
                                travel = shorter;
                                cut = true;
                                break;
                            }
                        }
                    }

                    offset += steps[i].Length;
                }
            }

            return travel;
        }

        /// <summary>
        /// How far an agent now is from entering a lane, if that is less than the spacing; otherwise
        /// (or if it is already in it, or past it) <see langword="null"/>.
        /// </summary>
        private double? DistanceTo(Agent agent, LaneKey key, double within)
        {
            if (agent.State != AgentState.Travelling)
            {
                return null;
            }

            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < within; i++)
            {
                if (KeyOn(agent, i) == key)
                {
                    return offset;
                }

                offset += steps[i].Length;
            }

            return null;
        }

        /// <summary>
        /// The speed at which a vehicle follows one <paramref name="room"/> metres beyond the spacing. It leaves
        /// its headway if it can do so without braking harder than usual, and in any case can stop behind the other
        /// even if that one brakes all it may. It is never closer than the spacing.
        /// </summary>
        private double FollowingSpeed(Agent agent, double room, Agent leader)
        {
            if (room <= 0 || deltaSeconds <= 0)
            {
                return 0;
            }

            // Where it could stand if the other braked now. A tram brakes so much more gently than what follows it
            // that the two would meet on the way, long before both had stopped, so it is taken to stop no further on
            // than the follower would from the tram's speed.
            double ahead = leader.Kind == AgentKind.Tram && agent.Kind != AgentKind.Tram
                ? BrakingDistance(agent, leader.Velocity)
                : BrakingDistance(leader);
            double free = room + ahead;
            double wished = Math.Max(MaxSpeed(agent, free, headway: options.TimeHeadway), Math.Min(CrawlSpeed, room / deltaSeconds));
            wished = Math.Max(wished, agent.Velocity - (BrakingRate(agent) * deltaSeconds));
            return Math.Min(wished, Math.Min(MaxSpeed(agent, free), room / deltaSeconds));
        }

        /// <summary>
        /// The one ahead may turn off or arrive, and uncover one further along that could not be stopped for
        /// in time. So a vehicle also follows the last one in every lane on its own route that it must see.
        /// </summary>
        private double FollowFurtherOn(Vehicle vehicle, Vehicle? blocker)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double travel = double.PositiveInfinity;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            double extra = ExtraRoom(agent, agent.StepIndex);
            for (int i = agent.StepIndex + 1; i < steps.Count && offset - _longest < vehicle.Horizon; i++)
            {
                if (_lanes.TryGetValue(KeyOn(agent, i), out Lane? next) && next.Tail is { } tail && tail != vehicle && tail != blocker)
                {
                    double room = offset + tail.Agent.DistanceOnStep - SpacingBehind(tail.Agent);
                    travel = Math.Min(travel, FollowingSpeed(agent, room, tail.Agent) * deltaSeconds);
                    if (extra > 0)
                    {
                        travel = Math.Min(travel, DropBack(agent, room - extra, tail.Agent));
                    }
                }

                extra += ExtraRoom(agent, i);
                offset += steps[i].Length;
            }

            return travel;
        }

        /// <summary>Cuts a move short to leave room for a vehicle that has waited long to set off ahead.</summary>
        private double LeaveRoom(Vehicle vehicle, double travel)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep;
            double far = _longest + StoppingDistance(agent, travel / deltaSeconds);
            for (int i = agent.StepIndex + 1; i < steps.Count && offset < far; i++)
            {
                if (_claimed.TryGetValue(KeyOn(agent, i), out double claimant))
                {
                    double stop = offset - claimant;
                    if (stop >= -Epsilon && BrakingDistance(agent) <= stop + Epsilon)
                    {
                        return Math.Min(travel, MaxSpeed(agent, stop) * deltaSeconds);
                    }
                }

                offset += steps[i].Length;
            }

            return travel;
        }

        /// <summary>
        /// Takes the junctions a vehicle comes to, in order, and returns how far it may go: up to the stop line
        /// of the first it can't have. Junctions too close together to stop between are taken together or not at all.
        /// </summary>
        private double TakeJunctions(Vehicle vehicle, double travel, double room, Vehicle? blocker)
        {
            Agent agent = vehicle.Agent;
            List<Gate> gates = vehicle.Gates!;
            for (int i = 0; i < gates.Count;)
            {
                double stop = Math.Max(0, gates[i].Distance - gates[i].Entry);
                // Where it must be able to stop if one turning the same way gets in first: the spacing short of the
                // node, which may be farther back than the stop line.
                double joiner = Math.Max(options.MinimumSpacing, _longAt.GetValueOrDefault(gates[i].Node));
                double behind = Math.Max(0, gates[i].Distance - Math.Max(gates[i].Entry, joiner));
                double speed = deltaSeconds > 0 ? travel / deltaSeconds : 0;
                if (StoppingDistance(agent, speed) <= stop + Epsilon
                    && (BrakingDistance(agent, speed) <= 0 || StoppingDistance(agent, speed) <= behind + Epsilon))
                {
                    break; // It need not decide yet.
                }

                // Where it would be clear again, and the junctions it has to take to get there.
                double extra = Extra(agent); // A long vehicle must go that much farther to be clear.
                double clear = gates[i].Distance + gates[i].Exit + extra;
                int end = i + 1;
                while (end < gates.Count && gates[end].Distance - gates[end].Entry < clear)
                {
                    clear = Math.Max(clear, gates[end].Distance + gates[end].Exit + extra);
                    end++;
                }

                if (gates[end - 1].Movement.Out is null)
                {
                    clear = gates[end - 1].Distance; // It leaves the road there.
                }

                bool crossed = false;
                for (int k = i; k < end && !crossed; k++)
                {
                    crossed = IsTaken(gates[k], agent) || CutsIn(agent, gates[k]);
                }

                // It couldn't get out again. Behind one that is moving, a wide junction asks no more room of it than a
                // narrow one would, or the longer way through would space vehicles far apart (decision 0040).
                // A tram, much longer than the rest, goes in only with room for all of it beyond.
                double spare = agent.Kind != AgentKind.Tram && blocker?.Agent.Velocity > 0 && gates[end - 1].Movement.Out is { } beyond
                    && roads.LengthOf(beyond.Segment) >= FlowingExitLength
                        ? gates[i].Entry - radius + (gates[end - 1].Exit - radius)
                        : 0;
                bool full = room + spare < clear - Epsilon;
                bool ringFull = false; // No patience gets it into a ring that is too full.
                for (int k = i; k < end && !ringFull; k++)
                {
                    ringFull = RingIsFull(agent, gates[k].Node);
                }

                full |= ringFull;
                bool walkers = false;
                for (int k = i; k < end; k++)
                {
                    if (gates[k].Walkers)
                    {
                        walkers = true;
                        HoldAt(gates[k].Node, gates[k].Movement);
                    }
                }

                if (!gates[i].Red && !walkers && !full && !crossed)
                {
                    for (; i < end; i++)
                    {
                        Gate gate = gates[i];
                        agent.Holds.Add(
                            new JunctionHold(gate.Node, gate.Movement, gate.Distance + gate.Exit, gate.Entry, gate.Exit));
                        ListAt(_taken, gate.Node).Add((gate.Movement, agent));
                        foreach (Ring ring in RingsEntered(agent, gate.Node))
                        {
                            _round[ring] = _round.GetValueOrDefault(ring) + RingUnits(agent);
                        }
                    }

                    agent.JunctionWaitSeconds = 0;
                    continue;
                }

                if (gates[i].Red || walkers)
                {
                    vehicle.HeldByRed = true;
                }
                else
                {
                    agent.JunctionWaitSeconds += deltaSeconds;

                    // One that has waited too long keeps the others out until it can go: while others are in
                    // the way, or while the road beyond is only full for the moment.
                    if (agent.JunctionWaitSeconds >= options.JunctionPatienceSeconds && !ringFull
                        && (!full || blocker?.Agent.CurrentSpeed > 0))
                    {
                        for (int k = i; k < end; k++)
                        {
                            ListAt(_taken, gates[k].Node).Add((gates[k].Movement, agent));
                        }
                    }
                }

                if (!double.IsPositiveInfinity(BrakingRate(agent)))
                {
                    stop = BehindJoiners(gates[i], agent, stop);
                }

                return Math.Min(travel, MaxSpeed(agent, stop) * deltaSeconds);
            }

            return travel;
        }

        /// <summary>
        /// Whether going through a junction now would put a vehicle in front of one from another arm that hasn't
        /// taken it and can no longer stop behind. The stop line is nearer the node than the spacing, so stopping
        /// there is not always enough (decision 0032).
        /// </summary>
        private bool CutsIn(Agent agent, Gate gate)
        {
            if (gate.Movement.Out is not { } arm || !_merging.TryGetValue(new LaneKey(new WayKey(arm.Segment.Value, arm.AtStart), gate.Movement.OutLane), out List<Vehicle>? list))
            {
                return false;
            }

            foreach (Vehicle vehicle in list)
            {
                Agent other = vehicle.Agent;
                if (other == agent || other.State != AgentState.Travelling || BrakingDistance(other) <= Epsilon
                    || Holds(other, gate.Node))
                {
                    continue;
                }

                IReadOnlyList<RouteStep> steps = other.Route!.Steps;
                double distance = -other.DistanceOnStep;
                for (int i = other.StepIndex; i + 1 < steps.Count && distance < StoppingDistance(other, other.Velocity) + SpacingBehind(agent); i++)
                {
                    distance += steps[i].Length;
                    if (steps[i].To == gate.Node)
                    {
                        if ((InBy(steps[i]) != gate.Movement.In || LaneOn(other, i) != gate.Movement.InLane)
                            && OutBy(steps[i + 1]) == arm
                            && BrakingDistance(other) > Math.Max(0, distance - SpacingBehind(agent)) + Epsilon)
                        {
                            return true;
                        }

                        break;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Where a vehicle kept out of a junction stops, given that others from other arms have it to leave by the
        /// same arm: short enough of the node to be behind each of them that it can still stop behind.
        /// </summary>
        private double BehindJoiners(Gate gate, Agent agent, double stop)
        {
            double farthest = stop;
            if (_taken.TryGetValue(gate.Node, out List<(Movement Movement, Agent Agent)>? list))
            {
                foreach ((Movement movement, Agent other) in list)
                {
                    if (other != agent && movement.Out == gate.Movement.Out && movement.OutLane == gate.Movement.OutLane
                        && (movement.In != gate.Movement.In || movement.InLane != gate.Movement.InLane))
                    {
                        double behind = Math.Max(0, gate.Distance - Math.Max(gate.Entry, SpacingBehind(other)));
                        if (BrakingDistance(agent) <= behind + Epsilon)
                        {
                            farthest = Math.Min(farthest, behind);
                        }
                        else if (other.Kind == AgentKind.Tram)
                        {
                            // A tram needs so much room that it can't be left just by stopping at the line: it
                            // brakes all it may, so as not to come on to the tram's back at speed.
                            farthest = Math.Min(farthest, BrakingDistance(agent));
                        }
                    }
                }
            }

            return farthest;
        }

        private bool IsTaken(Gate gate, Agent agent)
        {
            if (_taken.TryGetValue(gate.Node, out List<(Movement Movement, Agent Agent)>? list))
            {
                foreach ((Movement movement, Agent other) in list)
                {
                    if (other != agent && gate.Junction.Conflicts(movement, gate.Movement))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Records what every vehicle holds as taken, before any of them moves.</summary>
        private void Occupy(List<Agent> agents)
        {
            foreach (Agent agent in agents)
            {
                FindWhatItHolds(agent);
                foreach (JunctionHold hold in agent.Holds)
                {
                    ListAt(_taken, hold.Node).Add((hold.Movement, agent));
                }
            }
        }

        /// <summary>Counts the vehicles going round each ring: those on it, and those that hold their way in.</summary>
        private void CountRings(List<Agent> agents)
        {
            var seen = new List<Ring>();
            foreach (Agent agent in agents)
            {
                IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
                bool onRoad = agent.StepIndex > 0 || agent.DistanceOnStep > 0 || agent.Holds.Count > 0;
                seen.Clear();
                for (int i = agent.StepIndex; i < steps.Count; i++)
                {
                    if (i > agent.StepIndex && !Holds(agent, steps[i].From))
                    {
                        break;
                    }

                    foreach (Ring ring in rings.Of(steps[i]))
                    {
                        if (onRoad && !seen.Contains(ring) && GoesRound(steps, i, ring))
                        {
                            seen.Add(ring);
                            _round[ring] = _round.GetValueOrDefault(ring) + RingUnits(agent);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Whether a route stays on a ring from one step to the next. One that only goes along one road of it
        /// waits for nothing further round, so it can't be part of a ring locked solid and isn't counted.
        /// </summary>
        private static bool GoesRound(IReadOnlyList<RouteStep> steps, int i, Ring ring) =>
            i + 1 < steps.Count && ring.Ways.Contains(WayKey.Of(steps[i])) && ring.Ways.Contains(WayKey.Of(steps[i + 1]));

        /// <summary>The rings a vehicle starts going round by going through a junction.</summary>
        private IEnumerable<Ring> RingsEntered(Agent agent, NodeId node)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            int i = agent.StepIndex;
            if (i != 0 || agent.DistanceOnStep > 0 || steps[0].From != node)
            {
                while (i < steps.Count && steps[i].To != node)
                {
                    i++;
                }

                i++;
            }

            if (i >= steps.Count)
            {
                yield break;
            }

            bool setsOff = i == 0;
            foreach (Ring ring in rings.Of(steps[i]))
            {
                if (GoesRound(steps, i, ring) && (setsOff || !ring.Ways.Contains(WayKey.Of(steps[i - 1]))))
                {
                    yield return ring;
                }
            }
        }

        // One too long for a small ring is let in when the ring is empty.
        private bool IsFull(Ring ring, Agent agent) =>
            _round.GetValueOrDefault(ring) is > 0 and var round && round + RingUnits(agent) > ring.Capacity;

        private bool RingIsFull(Agent agent, NodeId node)
        {
            foreach (Ring ring in RingsEntered(agent, node))
            {
                if (IsFull(ring, agent))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Cuts a move short to stay behind the back of a long vehicle that is still across the end of a lane on the
        /// way, and brings down the room ahead to match.
        /// </summary>
        private double KeepClearOfOverhangs(Vehicle vehicle, ref double room)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double travel = double.PositiveInfinity;
            double offset = steps[agent.StepIndex].Length - agent.DistanceOnStep; // To the end of the step.
            for (int i = agent.StepIndex; i < steps.Count && offset - _longest < vehicle.Horizon; i++)
            {
                if (_overhangs.TryGetValue(KeyOn(agent, i), out List<(Agent Agent, Overhang Tail)>? over))
                {
                    foreach ((Agent other, Overhang tail) in over)
                    {
                        if (other == agent || other.State != AgentState.Travelling || tail.Past >= SpacingBehind(other))
                        {
                            continue;
                        }

                        double to = offset + tail.Past - SpacingBehind(other);
                        room = Math.Min(room, to);
                        travel = Math.Min(travel, FollowingSpeed(agent, to, other) * deltaSeconds);
                    }
                }

                if (i + 1 < steps.Count)
                {
                    offset += steps[i + 1].Length;
                }
            }

            return travel;
        }

        // Keeps what the back of a long vehicle is still across up to date after it has moved.
        private void Trail(Agent agent, int startStep, double moved)
        {
            foreach (Overhang tail in agent.Trail)
            {
                tail.Past += moved;
            }

            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double past = agent.DistanceOnStep;
            for (int i = agent.StepIndex - 1; i >= startStep && past < SpacingBehind(agent); i--)
            {
                var tail = new Overhang(steps[i], LaneOn(agent, i), past);
                agent.Trail.Add(tail);
                ListAt(_overhangs, new LaneKey(WayKey.Of(steps[i]), tail.Lane)).Add((agent, tail));
                past += steps[i].Length;
            }

            agent.Trail.RemoveAll(tail => tail.Past >= SpacingBehind(agent));
        }

        private void Move(Vehicle vehicle)
        {
            Agent agent = vehicle.Agent;
            double wanted = vehicle.Furthest;
            (double room, Vehicle? blocker) = RoomAhead(vehicle);
            double travel = blocker is null
                ? wanted
                : Math.Min(wanted, FollowingSpeed(agent, room, blocker.Agent) * deltaSeconds);
            vehicle.HeldByRed = blocker is { HeldByRed: true } && travel < wanted;
            double extra = blocker is null ? 0 : ExtraRoomBehind(agent, blocker.Agent);
            if (extra > 0)
            {
                travel = Math.Min(travel, DropBack(agent, room - extra, blocker!.Agent));
            }

            travel = Math.Min(travel, FollowFurtherOn(vehicle, blocker));
            if (_overhangs.Count > 0)
            {
                travel = Math.Min(travel, KeepClearOfOverhangs(vehicle, ref room));
            }

            if (deltaSeconds > 0 && _claimed.Count > 0)
            {
                travel = LeaveRoom(vehicle, travel);
            }

            if (deltaSeconds > 0 && _claimedAt.Count > 0)
            {
                travel = LeaveRoomToPullOut(vehicle, travel);
            }

            travel = FallIn(vehicle, travel);
            travel = GiveWay(vehicle, travel);
            if (deltaSeconds > 0 && Crossings.Count > 0)
            {
                travel = StopAtCrossings(vehicle, travel);
            }

            if (deltaSeconds > 0 && roads.HasLevelCrossings)
            {
                travel = StopAtTracks(vehicle, travel, room, blocker);
            }

            // Everything that limits how far it goes is applied by here.
            if (vehicle.Gates is not null)
            {
                travel = TakeJunctions(vehicle, travel, room, blocker);
            }

            // One yet to set off isn't moved by a rounding error: at any distance along it is on the road, and would be
            // taken to be in the junction it starts at.
            if (agent.IsWaitingToSetOff || (agent is { StepIndex: 0, DistanceOnStep: 0 } && travel < Epsilon))
            {
                travel = 0;
            }

            if (agent.IsHalted)
            {
                // Standing where it stops, which is no more a jam than waiting at a light, for it or those behind.
                travel = 0;
                vehicle.HeldByRed = true;
            }

            agent.IsBlocked = travel < wanted - BlockedTolerance;
            bool standing = agent.IsBlocked && travel < StandstillDistance;

            // Waiting for a light isn't being jammed, but it doesn't end a jam either (decision 0031).
            if (!standing && deltaSeconds > 0)
            {
                agent.WaitingSeconds = 0;
            }
            else if (standing && !vehicle.HeldByRed)
            {
                agent.WaitingSeconds += deltaSeconds;
            }

            agent.HeldFromAhead = standing && !vehicle.HeldByRed && !agent.IsWaitingToSetOff && Leader(vehicle) is null;
            if (deltaSeconds > 0)
            {
                agent.Velocity = travel / deltaSeconds;
            }

            agent.IsOffRoad = vehicle.Slot < 0 && travel <= 0;
            if (agent.IsOffRoad)
            {
                return; // Still not on the road.
            }

            if (agent.StepIndex == 0 && agent.DistanceOnStep == 0)
            {
                agent.JunctionWaitSeconds = 0;
            }

            int startStep = agent.StepIndex;
            double asked = vehicle.Arrives && !agent.IsBlocked ? double.PositiveInfinity : travel;
            WrongLaneTurns += WrongLanesPassed(agent, asked);
            double moved = Walk(roads, agent, asked, deltaSeconds);
            agent.Lane = agent.State == AgentState.Travelling ? LaneOn(agent, agent.StepIndex) : 0;
            if (agent.State == AgentState.Travelling && agent.StepIndex > startStep)
            {
                agent.CameBy = (agent.Route!.Steps[agent.StepIndex - 1], LaneOn(agent, agent.StepIndex - 1));
            }

            for (int i = agent.Holds.Count - 1; i >= 0; i--)
            {
                JunctionHold hold = agent.Holds[i];
                double left = hold.MetresLeft - moved;
                // It is out of the way of others that far past the node, however wide the junction (decision 0043).
                if (left <= hold.Exit - radius - Extra(agent) + Epsilon)
                {
                    agent.Holds.RemoveAt(i);
                }
                else
                {
                    agent.Holds[i] = hold with { MetresLeft = left };
                }
            }

            if (Extra(agent) > 0 && agent.State == AgentState.Travelling)
            {
                Trail(agent, startStep, moved);
            }

            if (vehicle.Slot < 0 || agent.State != AgentState.Travelling || agent.StepIndex != startStep)
            {
                if (vehicle.Slot >= 0)
                {
                    vehicle.Lane.Remove(vehicle.Slot);
                }

                if (agent.State == AgentState.Travelling)
                {
                    LaneAt(KeyOn(agent, agent.StepIndex)).Members.Add(vehicle);
                }
            }
        }
    }
}
