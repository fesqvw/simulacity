using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Walking;

namespace Simulacity.Core.Agents;

/// <summary>What a level crossing is showing (decision 0065).</summary>
public enum LevelCrossingState
{
    /// <summary>Barriers up and lights out.</summary>
    Open,

    /// <summary>Lights flashing: nobody may drive or walk on, and the barriers are coming down.</summary>
    Warning,

    /// <summary>Barriers down.</summary>
    Closed,
}

// The barriers of the level crossings (decision 0065). A train asks for a crossing well before it could no longer
// stop short of it, and may only pass the near side once the barriers have been down for a while and nothing is on the
// tracks or too close to stop. Vehicles go on to the tracks only with room to get off them again, so nothing stands
// there and the wait is always short.
public sealed partial class AgentTechnique
{
    /// <summary>How long the lights flash before the barriers are down, in seconds.</summary>
    public const double BarrierSeconds = 4;

    // The least between closing and a train going over, for those already on the tracks to leave them.
    private const double CrossingWarningSeconds = 6;

    // How long a crossing stays open before it closes again, and how long it may be shut before trains that have
    // yet to ask wait for the road to have a turn.
    private const double LeastOpenSeconds = 15;
    private const double LongestClosedSeconds = 90;

    private sealed class Barriers
    {
        public double? ClosedSince { get; set; }

        public double OpenedAt { get; set; } = double.NegativeInfinity;

        /// <summary>The trains it is closed for, and those of them that asked in this step.</summary>
        public HashSet<int> For { get; } = [];

        public HashSet<int> Asking { get; } = [];
    }

    private readonly Dictionary<(SegmentId Road, int From), Barriers> _barriers = [];

    /// <summary>What the barriers of a level crossing are doing.</summary>
    public LevelCrossingState LevelCrossingStateOf(RoadNetwork roads, LevelCrossing crossing)
    {
        ArgumentNullException.ThrowIfNull(roads);
        ArgumentNullException.ThrowIfNull(crossing);

        TrackZone? zone = ZoneOf(roads, crossing);
        return zone is null || !_barriers.TryGetValue(zone.Key, out Barriers? barriers) || barriers.ClosedSince is not { } since
            ? LevelCrossingState.Open
            : _seconds - since < BarrierSeconds ? LevelCrossingState.Warning : LevelCrossingState.Closed;
    }

    private static TrackZone? ZoneOf(RoadNetwork roads, LevelCrossing crossing) =>
        roads.TrackZonesOn(crossing.Road).FirstOrDefault(zone => zone.Crossings.Contains(crossing));

    private bool IsShut(TrackZone zone) => _barriers.TryGetValue(zone.Key, out Barriers? barriers) && barriers.ClosedSince is not null;

    /// <summary>
    /// A train asks for a crossing, in each step for as long as it needs it, or is under way over it already.
    /// </summary>
    /// <returns>Whether it may go over: the barriers are down and the tracks are clear.</returns>
    internal bool AskForCrossing(RoadNetwork roads, LevelCrossing crossing, AgentId train, bool isOver)
    {
        if (ZoneOf(roads, crossing) is not { } zone)
        {
            return true;
        }

        if (!_barriers.TryGetValue(zone.Key, out Barriers? barriers))
        {
            _barriers[zone.Key] = barriers = new Barriers();
        }

        if (barriers.ClosedSince is not { } since)
        {
            if (!isOver && _seconds - barriers.OpenedAt < LeastOpenSeconds)
            {
                return false;
            }

            barriers.ClosedSince = since = _seconds;
        }
        else if (!isOver && !barriers.For.Contains(train.Value) && _seconds - since >= LongestClosedSeconds)
        {
            return false;
        }

        barriers.For.Add(train.Value);
        barriers.Asking.Add(train.Value);
        return _seconds - since >= CrossingWarningSeconds && IsClear(roads, zone);
    }

    /// <summary>Opens the crossings that no train asked for in this step.</summary>
    internal void OpenCrossings()
    {
        foreach (((SegmentId, int) key, Barriers barriers) in _barriers.ToList())
        {
            if (barriers.Asking.Count > 0)
            {
                barriers.For.IntersectWith(barriers.Asking);
                barriers.Asking.Clear();
                continue;
            }

            if (barriers.ClosedSince is not null)
            {
                barriers.ClosedSince = null;
                barriers.OpenedAt = _seconds;
                barriers.For.Clear();
            }
            else if (_seconds - barriers.OpenedAt >= LeastOpenSeconds)
            {
                _barriers.Remove(key);
            }
        }
    }

    // Whether nothing is on a stretch of tracks, or coming too fast to stop short of it.
    private bool IsClear(RoadNetwork roads, TrackZone zone)
    {
        foreach (Agent agent in _agents)
        {
            if (agent.State != AgentState.Travelling)
            {
                continue;
            }

            if (agent.Kind == AgentKind.Person)
            {
                if (agent.Walk is { } walk && walk.Steps[agent.WalkStep] is var step && step.Edge.Segment == zone.Road)
                {
                    foreach ((double from, double to) in TracksOn(roads, step, zone))
                    {
                        if (agent.DistanceOnWalk > from + Epsilon && agent.DistanceOnWalk < to - Epsilon)
                        {
                            return false;
                        }
                    }
                }

                continue;
            }

            if (agent.IsPullingOut || agent.IsWaitingToSetOff)
            {
                continue;
            }

            double braking = Driving.BrakingDistance(agent.Velocity, BrakingOf(agent), 1);
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double start = -agent.DistanceOnStep;
            for (int i = agent.StepIndex; i < steps.Count && start < braking + LevelCrossing.StopShort; i++)
            {
                if (steps[i].Segment == zone.Road)
                {
                    double a = start + (steps[i].Forward ? zone.From : steps[i].Length - zone.To);
                    double b = a + zone.To - zone.From;
                    if (a < -Epsilon ? i == agent.StepIndex && b > -agent.Length + Epsilon
                        : braking > Math.Max(0, a - LevelCrossing.StopShort) + Epsilon)
                    {
                        return false;
                    }
                }

                start += steps[i].Length;
            }
        }

        return true;
    }

    // Where a step of a walk is on the tracks of a zone, as distances into the step.
    private static IEnumerable<(double From, double To)> TracksOn(RoadNetwork roads, WalkStep step, TrackZone zone)
    {
        IReadOnlyList<Point3> path = step.Edge.Path;
        foreach (LevelCrossing crossing in zone.Crossings)
        {
            if (!roads.ContainsSegment(crossing.Rail))
            {
                continue;
            }

            IReadOnlyList<Point3> rail = roads.PolylineOf(crossing.Rail);
            double before = 0;
            for (int i = 1; i < path.Count; before += path[i - 1].DistanceTo(path[i]), i++)
            {
                for (int j = 1; j < rail.Count; j++)
                {
                    PlanContact contact = PlanContact.Between(path[i - 1], path[i], rail[j - 1], rail[j], RoadNetwork.SnapDistance);
                    if (contact.Kind == PlanContactKind.None)
                    {
                        continue;
                    }

                    double at = before + (contact.T * path[i - 1].DistanceTo(path[i]));
                    double into = step.To >= step.From ? at - step.From : step.From - at;
                    yield return (into - crossing.RoadReach, into + crossing.RoadReach);
                }
            }
        }
    }

    // How far a walker may go on along its step before it comes to a shut barrier.
    private double RoomBeforeBarriers(RoadNetwork roads, Agent agent, WalkStep step)
    {
        double room = double.PositiveInfinity;
        if (!roads.HasLevelCrossings)
        {
            return room;
        }

        foreach (TrackZone zone in roads.TrackZonesOn(step.Edge.Segment))
        {
            if (!IsShut(zone))
            {
                continue;
            }

            foreach ((double from, _) in TracksOn(roads, step, zone))
            {
                if (agent.DistanceOnWalk <= from + Epsilon)
                {
                    room = Math.Min(room, Math.Max(0, from - LevelCrossing.StopShort - agent.DistanceOnWalk));
                }
            }
        }

        return room;
    }

    private sealed partial class Traffic
    {
        /// <summary>Whether the barriers of a stretch of tracks are shut.</summary>
        public required Func<TrackZone, bool> Shut { get; init; }

        // Whether one beside the road would be pulling out on to shut tracks.
        private bool IsOnShutTracks(Agent agent, RouteStep step)
        {
            foreach (TrackZone zone in roads.TrackZonesOn(step.Segment))
            {
                double a = step.Forward ? zone.From : step.Length - zone.To;
                if (Shut(zone) && agent.DistanceOnStep > a - LevelCrossing.StopShort
                    && agent.DistanceOnStep - agent.Length < a + zone.To - zone.From)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Cuts a move short of the tracks ahead that are shut, or that the vehicle has no room to get clear of,
        /// if it can still stop there.
        /// </summary>
        private double StopAtTracks(Vehicle vehicle, double travel, double room, Vehicle? blocker)
        {
            Agent agent = vehicle.Agent;
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            double braking = BrakingDistance(agent);
            double reach = StoppingDistance(agent, travel / deltaSeconds) + LevelCrossing.StopShort;

            // How far the front can come: the one ahead can't stop at once, so goes on a little yet.
            double open = blocker is null ? double.PositiveInfinity : room + BrakingDistance(blocker.Agent);
            double start = -agent.DistanceOnStep;
            for (int i = agent.StepIndex; i < steps.Count && start < reach; i++)
            {
                foreach (TrackZone zone in roads.TrackZonesOn(steps[i].Segment))
                {
                    double a = start + (steps[i].Forward ? zone.From : steps[i].Length - zone.To);
                    double stop = Math.Max(0, a - LevelCrossing.StopShort);
                    if (a <= Epsilon || braking > stop + Epsilon)
                    {
                        continue; // On the tracks or past them, or too close to stop.
                    }

                    double clear = a + zone.To - zone.From + agent.Length;
                    if (agent.EndsShort(i))
                    {
                        clear = Math.Min(clear, start + agent.EndOf(i));
                    }

                    bool shut = Shut(zone);
                    double limited = MaxSpeed(agent, stop) * deltaSeconds;
                    if ((shut || open < clear - Epsilon) && limited < travel)
                    {
                        travel = limited;
                        vehicle.HeldByRed = shut || blocker is { HeldByRed: true }; // A barrier is no jam.
                    }
                }

                start += steps[i].Length;
            }

            return travel;
        }
    }
}
