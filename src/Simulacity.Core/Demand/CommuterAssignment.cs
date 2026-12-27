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
/// Only buildings with an access node (<see cref="World.AccessPointOf"/>) take part, and a home and a
/// workplace are matched only if the road distance between their access points is at most
/// <see cref="CommuterOptions.MaxCommuteDistance"/>. Of all such pairs the nearest is matched first, and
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
    private CommuterAssignment(IReadOnlyList<CommuteFlow> flows, int residents, int jobs, int unconnectedResidents, int unconnectedJobs)
    {
        Flows = flows;
        Residents = residents;
        Jobs = jobs;
        UnconnectedResidents = unconnectedResidents;
        UnconnectedJobs = unconnectedJobs;
        Employed = flows.Sum(flow => flow.Residents);
    }

    /// <summary>The matches, ordered by home ID and then workplace ID. Each home-and-workplace pair appears at most once.</summary>
    public IReadOnlyList<CommuteFlow> Flows { get; }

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

        var homes = new List<(Building Building, RoadPoint At)>();
        var workplaces = new List<(Building Building, RoadPoint At)>();
        int residents = 0, jobs = 0, unconnectedResidents = 0, unconnectedJobs = 0;
        foreach (Building building in world.Buildings.All.OrderBy(building => building.Id.Value))
        {
            if (building.Residents == 0 && building.Jobs == 0)
            {
                continue;
            }

            RoadPoint? point = world.AccessPointOf(building.Id, options.AccessDistance);
            residents += building.Residents;
            jobs += building.Jobs;
            if (point is not { } access)
            {
                unconnectedResidents += building.Residents;
                unconnectedJobs += building.Jobs;
            }
            else if (building.Residents > 0)
            {
                homes.Add((building, access));
            }
            else
            {
                workplaces.Add((building, access));
            }
        }

        // One bounded shortest-path search per distinct home point, then every pair within reach.
        var candidates = new List<(double Distance, int Home, int Work)>();
        foreach (IGrouping<RoadPoint, (Building Building, RoadPoint At)> group in homes.GroupBy(home => home.At))
        {
            Dictionary<NodeId, double> reach = RoadDistances.From(world.Roads, group.Key, options.MaxCommuteDistance);
            foreach (var work in workplaces)
            {
                double distance = RoadDistances.Between(world.Roads, reach, group.Key, work.At);
                if (distance <= options.MaxCommuteDistance)
                {
                    foreach (var home in group)
                    {
                        candidates.Add((Math.Round(distance, 6), home.Building.Id.Value, work.Building.Id.Value));
                    }
                }
            }
        }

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
        return new CommuterAssignment(flows, residents, jobs, unconnectedResidents, unconnectedJobs);
    }
}

/// <summary>Shortest road distances from a point on a road, by length along the roads (the same cost as <see cref="Routing.Router"/>).</summary>
internal static class RoadDistances
{
    /// <summary>The distance from <paramref name="source"/> to every node within <paramref name="maxDistance"/> metres of it.</summary>
    public static Dictionary<NodeId, double> From(RoadNetwork roads, RoadPoint source, double maxDistance)
    {
        var distance = new Dictionary<NodeId, double>();
        RoadSegment on = roads.GetSegment(source.Segment);
        var best = new Dictionary<NodeId, double>();
        var queue = new PriorityQueue<NodeId, (double Distance, int Node)>();
        Offer(on.Start, source.Offset);
        Offer(on.End, roads.LengthOf(source.Segment) - source.Offset);
        while (queue.TryDequeue(out NodeId current, out (double Distance, int Node) key))
        {
            if (distance.ContainsKey(current) || key.Distance > best[current])
            {
                continue;
            }

            distance[current] = key.Distance;
            foreach (SegmentId segmentId in roads.SegmentsAt(current))
            {
                RoadSegment segment = roads.GetSegment(segmentId);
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

    /// <summary>
    /// The distance from one point to another, given the distances from the first to the nodes; infinity if it is
    /// out of their reach.
    /// </summary>
    public static double Between(RoadNetwork roads, Dictionary<NodeId, double> reach, RoadPoint from, RoadPoint to)
    {
        RoadSegment segment = roads.GetSegment(to.Segment);
        double best = from.Segment == to.Segment ? Math.Abs(to.Offset - from.Offset) : double.PositiveInfinity;
        if (reach.TryGetValue(segment.Start, out double start))
        {
            best = Math.Min(best, start + to.Offset);
        }

        if (reach.TryGetValue(segment.End, out double end))
        {
            best = Math.Min(best, end + roads.LengthOf(to.Segment) - to.Offset);
        }

        return best;
    }
}
