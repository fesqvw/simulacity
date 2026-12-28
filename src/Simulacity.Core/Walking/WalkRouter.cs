using Simulacity.Core.Roads;

namespace Simulacity.Core.Walking;

/// <summary>
/// The best way on foot over a <see cref="WalkNetwork"/>, by length with a little added for each road crossed
/// (decision 0049). Ties go to the lower walk node and then the lower edge, so the result is always the same.
/// </summary>
public static class WalkRouter
{
    /// <summary>What a crossing counts as on top of its length, in metres, where there are no signals.</summary>
    private const double CrossingPenalty = 7;

    /// <summary>From one of some walk nodes, or a place on an edge, to a place on an edge.</summary>
    public static WalkRoute? Find(RoadNetwork roads, WalkNetwork network, WalkPosition from, WalkPosition to) =>
        Find(roads, network, Ends(from), Ends(to), from, to, destination: null);

    /// <summary>From a place on an edge to a road node.</summary>
    public static WalkRoute? Find(RoadNetwork roads, WalkNetwork network, WalkPosition from, NodeId to)
    {
        ArgumentNullException.ThrowIfNull(network);
        return Find(roads, network, Ends(from), At(network, to), from, null, to);
    }

    /// <summary>From any corner of a road node to a road node or a place.</summary>
    public static WalkRoute? Find(RoadNetwork roads, WalkNetwork network, NodeId from, NodeId to)
    {
        ArgumentNullException.ThrowIfNull(network);
        return Find(roads, network, At(network, from), At(network, to), null, null, to);
    }

    /// <summary>From any corner of a road node to a place on an edge.</summary>
    public static WalkRoute? Find(RoadNetwork roads, WalkNetwork network, NodeId from, WalkPosition to)
    {
        ArgumentNullException.ThrowIfNull(network);
        return Find(roads, network, At(network, from), Ends(to), null, to, destination: null);
    }

    /// <summary>What an edge counts as on top of its length, in metres: something for a crossing.</summary>
    internal static double Penalty(RoadNetwork roads, WalkEdge edge) =>
        edge.Crossing is not { } node ? 0
        : roads.SignalAt(node) is { } signal && Junction.At(roads, node) is { } junction
            ? junction.CycleSeconds(signal) / 4 * Agents.Agent.DefaultPersonSpeed
            : CrossingPenalty;

    // The walk nodes by which a search starts or ends, what getting between each and the place costs, and the step that does it.
    private static List<(int Node, double Cost, WalkStep? Step)> Ends(WalkPosition at) =>
    [
        (at.Edge.From, at.Distance, new WalkStep(at.Edge, at.Distance, 0)),
        (at.Edge.To, at.Edge.Length - at.Distance, new WalkStep(at.Edge, at.Distance, at.Edge.Length)),
    ];

    private static List<(int Node, double Cost, WalkStep? Step)> At(WalkNetwork network, NodeId road) =>
        [.. network.NodesAt(road).Select(node => (node.Id, 0.0, (WalkStep?)null))];

    private static WalkRoute? Find(
        RoadNetwork roads, WalkNetwork network, List<(int Node, double Cost, WalkStep? Step)> from,
        List<(int Node, double Cost, WalkStep? Step)> to, WalkPosition? start, WalkPosition? end, NodeId? destination)
    {
        ArgumentNullException.ThrowIfNull(roads);
        ArgumentNullException.ThrowIfNull(network);

        var penalties = new Dictionary<NodeId, double>();
        var distance = new Dictionary<int, double>();
        var arrival = new Dictionary<int, (int Previous, WalkEdge Edge)>();
        var first = new Dictionary<int, WalkStep?>();
        var settled = new HashSet<int>();
        var queue = new PriorityQueue<int, (double, int)>();
        foreach ((int node, double cost, WalkStep? step) in from)
        {
            if (!distance.TryGetValue(node, out double known) || cost < known)
            {
                distance[node] = cost;
                first[node] = step;
                queue.Enqueue(node, (cost, node));
            }
        }

        var targets = new Dictionary<int, (double Cost, WalkStep? Step)>();
        foreach ((int node, double cost, WalkStep? step) in to)
        {
            if (!targets.TryGetValue(node, out var known) || cost < known.Cost)
            {
                targets[node] = (cost, step);
            }
        }

        // Both on one edge, the way may not leave it.
        double best = double.PositiveInfinity;
        int last = -1;
        if (start is { } a && end is { } b && a.Edge.Id == b.Edge.Id)
        {
            best = Math.Abs(b.Distance - a.Distance);
        }

        while (queue.TryDequeue(out int current, out (double Distance, int) key))
        {
            if (key.Distance >= best)
            {
                break;
            }

            if (!settled.Add(current))
            {
                continue;
            }

            if (targets.TryGetValue(current, out var target) && distance[current] + target.Cost < best)
            {
                best = distance[current] + target.Cost;
                last = current;
            }

            foreach (WalkEdge edge in network.EdgesAt(current))
            {
                int next = edge.From == current ? edge.To : edge.From;
                if (settled.Contains(next))
                {
                    continue;
                }

                double candidate = distance[current] + edge.Length + Known(edge);
                if (!distance.TryGetValue(next, out double known) || candidate < known - 1e-9
                    || (candidate < known + 1e-9 && arrival.TryGetValue(next, out var held)
                        && (current < held.Previous || (current == held.Previous && edge.Id < held.Edge.Id))))
                {
                    distance[next] = candidate;
                    arrival[next] = (current, edge);
                    queue.Enqueue(next, (candidate, next));
                }
            }
        }

        if (double.IsPositiveInfinity(best))
        {
            return null;
        }

        var steps = new List<WalkStep>();
        if (last < 0)
        {
            steps.Add(new WalkStep(start!.Value.Edge, start.Value.Distance, end!.Value.Distance));
        }
        else
        {
            // From the end back to the start.
            if (targets[last].Step is { } tail)
            {
                steps.Add(new WalkStep(tail.Edge, tail.To, tail.From));
            }

            int at = last;
            while (arrival.TryGetValue(at, out var came))
            {
                bool forward = came.Edge.From == came.Previous;
                steps.Add(new WalkStep(came.Edge, forward ? 0 : came.Edge.Length, forward ? came.Edge.Length : 0));
                at = came.Previous;
            }

            if (first[at] is { } head)
            {
                steps.Add(head);
            }

            steps.Reverse();

            // A route with no steps still has to say where it starts.
            if (steps.Count == 0)
            {
                WalkEdge any = network.EdgesAt(at)[0];
                double distanceAt = any.From == at ? 0 : any.Length;
                steps.Add(new WalkStep(any, distanceAt, distanceAt));
            }
        }

        // Steps of no length are only kept where there is nothing else.
        List<WalkStep> moving = [.. steps.Where(step => step.Length > 1e-6)];
        return new WalkRoute(moving.Count > 0 ? moving : [steps[^1]], destination);

        double Known(WalkEdge edge)
        {
            if (edge.Crossing is not { } node)
            {
                return 0;
            }

            if (!penalties.TryGetValue(node, out double penalty))
            {
                penalties[node] = penalty = Penalty(roads, edge);
            }

            return penalty;
        }
    }
}
