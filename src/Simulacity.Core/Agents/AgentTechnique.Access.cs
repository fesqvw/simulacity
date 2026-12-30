using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// Trips that start or end part way along a road, such as outside a building (decision 0045).
public sealed partial class AgentTechnique
{
    /// <summary>Puts a new, idle agent beside a point along a road, off the road.</summary>
    /// <inheritdoc cref="AddAgent(World, AgentKind, NodeId, double?)"/>
    /// <exception cref="ArgumentException">There is no such segment.</exception>
    public Agent AddAgent(World world, AgentKind kind, RoadPoint at, double? speed = null)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (!world.Roads.ContainsSegment(at.Segment))
        {
            throw new ArgumentException($"There is no road {at.Segment}.", nameof(at));
        }

        if (kind == AgentKind.Train)
        {
            throw new ArgumentException("Trains are run by lines.", nameof(kind));
        }

        at = world.Roads.ClearOfTracks(at); // Nothing stands on a railway (decision 0065).
        var agent = new Agent(new AgentId(_nextId), kind, speed, at, world.Roads) { Length = LengthOf(kind) };
        _nextId++;
        agent.Queues = Queues;
        _agents.Add(agent);
        if (kind == AgentKind.Person)
        {
            StandOnWalk(world.Roads, agent);
        }

        return agent;
    }

    /// <summary>
    /// Sends an agent to a point along a road. It starts as for a node (<see cref="Send(World, Agent, NodeId)"/>).
    /// One that starts from a point is off the road until it finds room to pull out, and one that arrives at a
    /// point leaves the road there.
    /// </summary>
    /// <returns><see langword="true"/> if the agent is on its way (or there); <see langword="false"/> if there is no route.</returns>
    public bool Send(World world, Agent agent, RoadPoint destination)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(agent);

        RoadNetwork roads = world.Roads;
        if (!roads.ContainsSegment(destination.Segment))
        {
            return false;
        }

        destination = roads.ClearOfTracks(destination);
        if (agent.Kind == AgentKind.Person)
        {
            return SendWalking(roads, agent, node: null, destination);
        }

        if (agent.State == AgentState.Travelling && !HasNotSetOff(agent))
        {
            if (!agent.Route!.Steps[agent.StepIndex].IsValidIn(roads))
            {
                StayOnPiece(roads, agent);
            }

            if (agent.Route!.Steps[agent.StepIndex].IsValidIn(roads))
            {
                RouteStep now = agent.Route.Steps[agent.StepIndex];
                if (OnwardTo(roads, agent, now, destination) is not { } onward)
                {
                    return false;
                }

                FollowFrom(roads, agent, now, onward);
                agent.Goal = destination;
                agent.RouteCutShort = false;
                agent.WaitingSeconds = 0;
                return true;
            }
        }

        RouteCost cost = CostAroundQueues(agent);
        double start = 0;
        Route? route;
        if (PointOf(roads, agent) is { } from)
        {
            route = PointRouting.Between(roads, from, destination, cost, out start);
        }
        else
        {
            NodeId? origin = agent.Node is { } at && roads.ContainsNode(at) ? at : null;
            if (agent.State == AgentState.Travelling)
            {
                origin = HasNotSetOff(agent) ? agent.Route!.Steps[0].From : NearestExistingEnd(roads, agent);
            }

            origin ??= Router.FindNearestRoadNode(roads, agent.Position, cost.Mode);
            route = origin is { } node ? PointRouting.FromNode(roads, node, destination, cost) : null;
            from = default;
        }

        if (route is null)
        {
            return false;
        }

        // One waiting to set off keeps how long it has waited (decision 0044).
        if (agent.State == AgentState.Travelling && HasNotSetOff(agent))
        {
            agent.Goal = destination;
            Restart(roads, agent, route, agent.IsPullingOut ? start : null);
            agent.WaitingSeconds = 0;
            return true;
        }

        Begin(roads, agent, route, destination, from == default ? null : start);
        return true;
    }

    // One that has long been unable to pull out, beside traffic that stands, sets off the other way along the road
    // instead, if that way leads where it is going without coming back along this road (decision 0062). It keeps how
    // long it has waited.
    private static void SetOffTheOtherWay(RoadNetwork roads, Agent agent)
    {
        if (agent.Goal is not { } goal || PointOf(roads, agent) is not { } from)
        {
            return;
        }

        RouteStep step = agent.Route!.Steps[agent.StepIndex];
        (Route Route, double Start)? best = null;
        foreach (bool arriving in (ReadOnlySpan<bool>)[true, false])
        {
            // A line's stop is come to from one side; anywhere else, from either.
            // Neither is one that would come to it from behind, past where it now stands.
            if ((agent.GoalForward is { } way && way != arriving)
                || (goal.Segment == step.Segment && arriving == step.Forward))
            {
                continue;
            }

            if (PointRouting.Directed(
                    roads, from, !step.Forward, goal, arriving, CostFor(agent), out double start, avoid: step.Segment) is { } route
                && (best is not { } known || route.TravelSeconds < known.Route.TravelSeconds))
            {
                best = (route, start);
            }
        }

        if (best is { } chosen)
        {
            Restart(roads, agent, chosen.Route, chosen.Start);
        }
    }

    // Where an agent that isn't on the road stands, if that is beside a road rather than at a node.
    private static RoadPoint? PointOf(RoadNetwork roads, Agent agent)
    {
        if (agent is { State: AgentState.Travelling, IsPullingOut: true })
        {
            RouteStep step = agent.Route!.Steps[agent.StepIndex];
            var point = new RoadPoint(
                step.Segment, step.Forward ? agent.DistanceOnStep : step.Length - agent.DistanceOnStep);
            return point.FollowedIn(roads);
        }

        return agent.State != AgentState.Travelling ? agent.At?.FollowedIn(roads) : null;
    }

    /// <summary>
    /// The way on from the end of the current step to where the agent is going, leaving out a segment if asked;
    /// <see langword="null"/> if there is none.
    /// </summary>
    private static Route? Onward(
        RoadNetwork roads, Agent agent, RouteStep now, SegmentId? avoid = null, RouteCost? by = null)
    {
        RouteCost cost = by ?? CostFor(agent);
        if (agent.Goal is { } goal)
        {
            return agent.EndsShort(agent.StepIndex)
                ? new Route(now.To, [])
                : PointRouting.FromNode(roads, now.To, goal, cost, avoid, agent.GoalForward);
        }

        return Router.FindRoute(roads, now.To, agent.Route!.End, cost, avoid);
    }

    // The same for a new goal, which may be further along the current step.
    private Route? OnwardTo(RoadNetwork roads, Agent agent, RouteStep now, RoadPoint goal)
    {
        double there = now.Forward ? goal.Offset : now.Length - goal.Offset;
        double stop = Driving.StoppingDistance(agent.Velocity, BrakingOf(agent), 1);
        return goal.Segment == now.Segment && there >= agent.DistanceOnStep + stop
            ? new Route(now.To, [])
            : PointRouting.FromNode(roads, now.To, goal, CostFor(agent));
    }

    // Where an agent is going, and waits to set off from, move with the pieces of a road that is split.
    private static void FollowPoints(RoadNetwork roads, Agent agent)
    {
        if (agent.At is { } at && !roads.ContainsSegment(at.Segment))
        {
            agent.At = at.FollowedIn(roads);
        }

        if (agent.Goal is { } goal && !roads.ContainsSegment(goal.Segment))
        {
            agent.Goal = goal.FollowedIn(roads);
            if (agent.Goal is null)
            {
                agent.RouteCutShort = true;
            }
        }
    }

    private static void StopAtGoal(RoadNetwork roads, Agent agent, RoadPoint goal)
    {
        double heading = agent.Heading;
        Stop(roads, agent, AgentState.Arrived, null, goal.PositionIn(roads));
        agent.At = goal;
        agent.PlaceOnLeft = goal.OnLeft;
        agent.Heading = heading;
    }

    private sealed partial class Traffic
    {
        // One crossing the road to pull out waits for oncoming vehicles that would be there within this many
        // seconds. Those going no faster than the speed here, in metres per second, let it through.
        private const double OncomingSeconds = 4;
        private const double OncomingCrawl = 1;

        // Points that vehicles have waited too long to pull out at, by lane: those that can still stop leave room,
        // whether or not the lane is moving just now (decision 0046).
        private readonly Dictionary<LaneKey, List<(double At, double Spacing)>> _claimedAt = [];

        /// <summary>
        /// Lets those waiting beside a road pull out on to it, where there is room and nobody would have to brake
        /// hard for them. From the next step they are vehicles like any other.
        /// </summary>
        /// <param name="waiting">Those off the road, which longest-waiting come first.</param>
        /// <param name="driving">Those on the road; the admitted ones are added.</param>
        private void Admit(List<Agent> waiting, List<Agent> driving)
        {
            waiting.Sort((a, b) =>
            {
                int byWait = b.JunctionWaitSeconds.CompareTo(a.JunctionWaitSeconds);
                return byWait != 0 ? byWait : a.Id.Value.CompareTo(b.Id.Value);
            });

            foreach (Agent agent in waiting)
            {
                RouteStep step = agent.Route!.Steps[agent.StepIndex];
                Wanted wanted = plans.WantedOn(agent.Route.Steps, agent.StepIndex);
                // A tram's track is in the lane beside the centre line.
                int lanes = agent.Kind == AgentKind.Tram ? 1 : LanesOn(step), best = int.MaxValue;
                for (int lane = 0; lane < lanes; lane++)
                {
                    best = Math.Min(best, wanted.Miss(lane));
                }

                bool full = false;
                foreach (Ring ring in rings.Of(step))
                {
                    full |= GoesRound(agent.Route.Steps, agent.StepIndex, ring) && IsFull(ring, agent);
                }

                full |= roads.HasLevelCrossings && IsOnShutTracks(agent, step);

                // Turning across the road, it gives way to what is coming the other way (decision 0046).
                bool oncoming = agent.PlaceOnLeft == step.Forward && IsOncoming(agent, step, driving);
                bool admitted = false;
                LaneKey? claim = null;
                // From the kerb inwards.
                for (int lane = lanes - 1; lane >= 0 && !admitted && !full && deltaSeconds > 0; lane--)
                {
                    if (wanted.Miss(lane) > best)
                    {
                        continue;
                    }

                    agent.Lane = lane;
                    agent.Planned.Clear();
                    var key = new LaneKey(WayKey.Of(step), lane);
                    (bool ahead, bool behind) = Clear(agent, key, driving);
                    admitted = ahead && behind && !oncoming;

                    // Those behind aren't held up while it is only the other side of the road that keeps it.
                    if (!(oncoming && ahead && behind))
                    {
                        claim ??= key;
                    }
                }

                if (admitted)
                {
                    agent.IsPullingOut = false;
                    agent.ChoosesLane = false;
                    agent.JunctionWaitSeconds = 0;
                    agent.WaitingSeconds = 0; // Its standing on the road starts now.
                    driving.Add(agent);

                    // Those behind it at the same place start their patience again, so the road gets a turn between them.
                    foreach (Agent next in waiting)
                    {
                        if (next.IsPullingOut && next.Route!.Steps[next.StepIndex].Segment == step.Segment
                            && next.Route.Steps[next.StepIndex].Forward == step.Forward
                            && Math.Abs(next.DistanceOnStep - agent.DistanceOnStep) < SpacingBehind(agent))
                        {
                            next.JunctionWaitSeconds = 0;
                        }
                    }

                    foreach (Ring ring in rings.Of(step))
                    {
                        if (GoesRound(agent.Route.Steps, agent.StepIndex, ring))
                        {
                            _round[ring] = _round.GetValueOrDefault(ring) + RingUnits(agent);
                        }
                    }

                    continue;
                }

                agent.Lane = 0;
                agent.Planned.Clear();
                agent.IsWaitingToSetOff = true;
                agent.IsOffRoad = true;
                agent.IsBlocked = true;
                agent.JunctionWaitSeconds += deltaSeconds;

                // Beside traffic that moves it is only waiting its turn; what may make it give up in the end is what
                // stands in its way for good (decision 0046).
                agent.WaitingSeconds = oncoming || IsMovingBy(agent, step, driving) ? 0 : agent.WaitingSeconds + deltaSeconds;
                if (claim is { } wantedKey && agent.JunctionWaitSeconds >= options.JunctionPatienceSeconds)
                {
                    ListAt(_claimedAt, wantedKey).Add((agent.DistanceOnStep, SpacingBehind(agent)));
                }
            }
        }

        // Whether a vehicle coming the other way is about to pass where one stands.
        private static bool IsOncoming(Agent agent, RouteStep step, List<Agent> driving)
        {
            double at = step.Length - agent.DistanceOnStep; // Where it stands, the other way.
            foreach (Agent other in driving)
            {
                double reach = other.Velocity * OncomingSeconds;
                IReadOnlyList<RouteStep> steps = other.Route!.Steps;
                double start = -other.DistanceOnStep;
                for (int i = other.StepIndex; i < steps.Count && start < reach && other.Velocity > OncomingCrawl; i++)
                {
                    if (steps[i].Segment == step.Segment && steps[i].Forward != step.Forward)
                    {
                        double distance = start + at;
                        if (distance >= 0 && distance < reach)
                        {
                            return true;
                        }

                        break;
                    }

                    start += steps[i].Length;
                }
            }

            return false;
        }

        // Whether any vehicle on the road about where one stands was moving.
        private bool IsMovingBy(Agent agent, RouteStep step, List<Agent> driving) => driving.Exists(other =>
            other.Velocity > 0 && WayKey.Of(other.Route!.Steps[other.StepIndex]) == WayKey.Of(step)
            && other.DistanceOnStep > agent.DistanceOnStep - (2 * SpacingBehind(agent))
            && other.DistanceOnStep < agent.DistanceOnStep + SpacingBehind(other));

        // Whether there is room in a lane ahead of where a vehicle stands, and whether those behind can stop for it.
        private (bool Ahead, bool Behind) Clear(Agent agent, LaneKey key, List<Agent> driving)
        {
            double at = agent.DistanceOnStep;
            bool ahead = true, behind = true;
            foreach (Agent other in driving)
            {
                IReadOnlyList<RouteStep> steps = other.Route!.Steps;
                double start = -other.DistanceOnStep, far = Reaches(other);
                for (int i = other.StepIndex; i < steps.Count && start < far; i++)
                {
                    if (WayKey.Of(steps[i]) == key.Way && LaneOn(other, i) == key.Lane)
                    {
                        double gap = start + at;
                        if (gap <= 0 && -gap < SpacingBehind(other))
                        {
                            ahead = false;
                        }

                        if (gap > 0)
                        {
                            behind &= CanFollow(other, gap, agent);
                        }

                        break;
                    }

                    start += steps[i].Length;
                }
            }

            // And the back of a long one whose front has gone on from here.
            foreach (Agent other in driving)
            {
                foreach (Overhang tail in other.Trail)
                {
                    if (WayKey.Of(tail.Step) == key.Way && tail.Lane == key.Lane
                        && tail.Step.Length + tail.Past - at is >= 0 and var clear && clear < SpacingBehind(other))
                    {
                        ahead = false;
                    }
                }
            }

            return (ahead, behind);
        }

        /// <summary>Cuts a move short to leave room for a vehicle that has waited long to pull out ahead.</summary>
        private double LeaveRoomToPullOut(Vehicle vehicle, double travel)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double start = -agent.DistanceOnStep;
            double far = _longest + StoppingDistance(agent, travel / deltaSeconds);
            for (int i = agent.StepIndex; i < steps.Count && start < far; i++)
            {
                if (_claimedAt.TryGetValue(KeyOn(agent, i), out List<(double At, double Spacing)>? points))
                {
                    double nearest = double.PositiveInfinity;
                    foreach ((double at, double room) in points)
                    {
                        double stop = start + at - room;
                        if (stop >= -Epsilon && BrakingDistance(agent) <= stop + Epsilon)
                        {
                            nearest = Math.Min(nearest, stop);
                        }
                    }

                    if (nearest < double.PositiveInfinity)
                    {
                        return Math.Min(travel, MaxSpeed(agent, nearest) * deltaSeconds);
                    }
                }

                start += steps[i].Length;
            }

            return travel;
        }
    }
}
