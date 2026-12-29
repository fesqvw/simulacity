using Simulacity.Core.Buildings;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Demand;

/// <summary>Some residents of one home who work in one workplace.</summary>
/// <param name="Home">The residential building.</param>
/// <param name="Work">The commercial or industrial building.</param>
/// <param name="Residents">How many residents. At least 1.</param>
/// <param name="Distance">The road distance between the two access points, in metres.</param>
public readonly record struct CommuteFlow(BuildingId Home, BuildingId Work, int Residents, double Distance);

/// <summary>
/// Which residents work where (decision 0020): the answer to "who commutes to which job?", computed
/// from the world and nothing else, so the same world always gives the same answer.
/// </summary>
/// <remarks>
/// <para>
/// Only buildings with an access point (<see cref="World.AccessPointOf(BuildingId, double, TravelModes)"/>) take
/// part, and a home and a workplace are matched only if the distance between their access points, by road or on foot
/// whichever is shorter, is at most <see cref="CommuterOptions.MaxCommuteDistance"/>. Of all such pairs the nearest is matched first, and
/// as many residents as the home still has and the workplace still has room for are put together; then
/// the next nearest, and so on. Ties go to the lower home ID, then the lower workplace ID, and
/// distances that differ by less than a micrometre count as equal.
/// </para>
/// <para>
/// Everyone who is housed counts as a resident; nobody is homeless, because the population is the
/// capacity of the homes.
/// </para>
/// </remarks>
public sealed class CommuterAssignment
{
    // For each home and workplace matched, how far it is by car and on foot.
    private readonly Dictionary<(int Home, int Work), (double Drive, double Walk)> _ways;

    private CommuterAssignment(
        IReadOnlyList<CommuteFlow> flows, Dictionary<(int Home, int Work), (double Drive, double Walk)> ways, int residents,
        int jobs, int unconnectedResidents, int unconnectedJobs)
    {
        _ways = ways;
        Flows = flows;
        Residents = residents;
        Jobs = jobs;
        UnconnectedResidents = unconnectedResidents;
        UnconnectedJobs = unconnectedJobs;
        Employed = flows.Sum(flow => flow.Residents);
    }

    /// <summary>The matches, ordered by home ID and then workplace ID. Each home-and-workplace pair appears at most once.</summary>
    public IReadOnlyList<CommuteFlow> Flows { get; }

    /// <summary>
    /// How far a flow is by car and on foot, in metres: infinity for a way that can't be taken or isn't one of
    /// <see cref="CommuterOptions.Modes"/>.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The flow isn't one of these.</exception>
    public (double Drive, double Walk) WaysOf(CommuteFlow flow) => _ways[(flow.Home.Value, flow.Work.Value)];

    /// <summary>All residents of all residential buildings.</summary>
    public int Residents { get; }

    /// <summary>All jobs in all commercial and industrial buildings.</summary>
    public int Jobs { get; }

    /// <summary>The residents who have a job.</summary>
    public int Employed { get; }

    /// <summary>The residents with no job: <see cref="Residents"/> minus <see cref="Employed"/>.</summary>
    public int Unemployed => Residents - Employed;

    /// <summary>The jobs nobody has: <see cref="Jobs"/> minus <see cref="Employed"/>.</summary>
    public int Vacancies => Jobs - Employed;

    /// <summary>The residents of homes with no access point. They are counted in <see cref="Unemployed"/> too.</summary>
    public int UnconnectedResidents { get; }

    /// <summary>The jobs in workplaces with no access point. They are counted in <see cref="Vacancies"/> too.</summary>
    public int UnconnectedJobs { get; }

    /// <summary>Works out who commutes where in a world.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The options are out of range.</exception>
    public static CommuterAssignment Compute(World world, CommuterOptions options)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        TravelModes[] modes = [.. new[] { TravelModes.Car, TravelModes.Foot }.Where(mode => (options.Modes & mode) != 0)];
        var homes = new List<(Building Building, RoadPoint?[] At)>();
        var workplaces = new List<(Building Building, RoadPoint?[] At)>();
        int residents = 0, jobs = 0, unconnectedResidents = 0, unconnectedJobs = 0;
        foreach (Building building in world.Buildings.All.OrderBy(building => building.Id.Value))
        {
            if (building.Residents == 0 && building.Jobs == 0)
            {
                continue;
            }

            RoadPoint?[] points = [.. modes.Select(mode => world.AccessPointOf(building.Id, options.AccessDistance, mode))];
            residents += building.Residents;
            jobs += building.Jobs;
            if (points.All(point => point is null))
            {
                unconnectedResidents += building.Residents;
                unconnectedJobs += building.Jobs;
            }
            else if (building.Residents > 0)
            {
                homes.Add((building, points));
            }
            else
            {
                workplaces.Add((building, points));
            }
        }

        // For each way of travelling, one bounded shortest-path search per distinct home point.
        var pairs = new Dictionary<(int Home, int Work), (double Drive, double Walk)>();
        for (int m = 0; m < modes.Length; m++)
        {
            foreach (var group in homes.Where(home => home.At[m] is not null).GroupBy(home => home.At[m]!.Value))
            {
                Dictionary<NodeId, double> reach = RoadDistances.From(world.Roads, group.Key, options.MaxCommuteDistance, modes[m]);
                foreach (var work in workplaces)
                {
                    if (work.At[m] is not { } at)
                    {
                        continue;
                    }

                    double distance = RoadDistances.Between(world.Roads, reach, group.Key, at, modes[m]);
                    if (distance > options.MaxCommuteDistance)
                    {
                        continue;
                    }

                    foreach (var home in group)
                    {
                        (int, int) key = (home.Building.Id.Value, work.Building.Id.Value);
                        var known = pairs.GetValueOrDefault(key, (double.PositiveInfinity, double.PositiveInfinity));
                        pairs[key] = modes[m] == TravelModes.Car ? (distance, known.Item2) : (known.Item1, distance);
                    }
                }
            }
        }

        var candidates = pairs
            .Select(pair => (Distance: Math.Round(Math.Min(pair.Value.Drive, pair.Value.Walk), 6), pair.Key.Home, pair.Key.Work))
            .ToList();

        candidates.Sort((a, b) =>
        {
            int byDistance = a.Distance.CompareTo(b.Distance);
            if (byDistance != 0)
            {
                return byDistance;
            }

            int byHome = a.Home.CompareTo(b.Home);
            return byHome != 0 ? byHome : a.Work.CompareTo(b.Work);
        });

        var residentsLeft = homes.ToDictionary(home => home.Building.Id.Value, home => home.Building.Residents);
        var jobsLeft = workplaces.ToDictionary(work => work.Building.Id.Value, work => work.Building.Jobs);
        var flows = new List<CommuteFlow>();
        foreach ((double distance, int home, int work) in candidates)
        {
            int count = Math.Min(residentsLeft[home], jobsLeft[work]);
            if (count <= 0)
            {
                continue;
            }

            residentsLeft[home] -= count;
            jobsLeft[work] -= count;
            flows.Add(new CommuteFlow(new BuildingId(home), new BuildingId(work), count, distance));
        }

        flows.Sort((a, b) =>
        {
            int byHome = a.Home.Value.CompareTo(b.Home.Value);
            return byHome != 0 ? byHome : a.Work.Value.CompareTo(b.Work.Value);
        });
        return new CommuterAssignment(flows, pairs, residents, jobs, unconnectedResidents, unconnectedJobs);
    }
}

/// <summary>Shortest distances from a point on a road or footpath, by length along them (for cars, the same cost as <see cref="Routing.Router"/>).</summary>
internal static class RoadDistances
{
    /// <summary>The distance from <paramref name="source"/> to every node within <paramref name="maxDistance"/> metres of it.</summary>
    public static Dictionary<NodeId, double> From(
        RoadNetwork roads, RoadPoint source, double maxDistance, TravelModes modes = TravelModes.Car)
    {
        var distance = new Dictionary<NodeId, double>();
        RoadSegment on = roads.GetSegment(source.Segment);
        var best = new Dictionary<NodeId, double>();
        var queue = new PriorityQueue<NodeId, (double Distance, int Node)>();

        // A car only sets off the ways the road goes (decision 0067).
        if (modes == TravelModes.Foot || on.CanDrive(false))
        {
            Offer(on.Start, source.Offset);
        }

        if (modes == TravelModes.Foot || on.CanDrive(true))
        {
            Offer(on.End, roads.LengthOf(source.Segment) - source.Offset);
        }

        while (queue.TryDequeue(out NodeId current, out (double Distance, int Node) key))
        {
            if (distance.ContainsKey(current) || key.Distance > best[current])
            {
                continue;
            }

            distance[current] = key.Distance;
            foreach (SegmentId segmentId in roads.SegmentsAt(current, modes))
            {
                RoadSegment segment = roads.GetSegment(segmentId);
                if (modes == TravelModes.Foot ? !IsWalkable(segment) : !segment.CanDrive(segment.Start == current))
                {
                    continue;
                }

                NodeId next = segment.Start == current ? segment.End : segment.Start;
                if (!distance.ContainsKey(next))
                {
                    Offer(next, key.Distance + roads.LengthOf(segmentId));
                }
            }
        }

        return distance;

        void Offer(NodeId node, double candidate)
        {
            if (candidate <= maxDistance && (!best.TryGetValue(node, out double known) || candidate < known))
            {
                best[node] = candidate;
                queue.Enqueue(node, (candidate, node.Value));
            }
        }
    }

    /// <summary>Whether people can walk along a segment: a footpath, or a road with a pavement.</summary>
    public static bool IsWalkable(RoadSegment segment) =>
        segment.Kind == RoadKind.Footpath || segment.Pavements != Pavements.None;

    /// <summary>
    /// The distance from one point to another, given the distances from the first to the nodes; infinity if it is
    /// out of their reach.
    /// </summary>
    public static double Between(
        RoadNetwork roads, Dictionary<NodeId, double> reach, RoadPoint from, RoadPoint to, TravelModes modes = TravelModes.Car)
    {
        RoadSegment segment = roads.GetSegment(to.Segment);
        bool onFoot = modes == TravelModes.Foot;
        double best = from.Segment == to.Segment && (onFoot || segment.CanDrive(to.Offset >= from.Offset))
            ? Math.Abs(to.Offset - from.Offset) : double.PositiveInfinity;
        if ((onFoot || segment.CanDrive(true)) && reach.TryGetValue(segment.Start, out double start))
        {
            best = Math.Min(best, start + to.Offset);
        }

        if ((onFoot || segment.CanDrive(false)) && reach.TryGetValue(segment.End, out double end))
        {
            best = Math.Min(best, end + roads.LengthOf(to.Segment) - to.Offset);
        }

        return best;
    }
}
