namespace Simulacity.Core.Roads;

/// <summary>
/// The strongly connected parts of a directed graph: the sets of places that can all be got to from one another,
/// which one-way streets break a road network into (decision 0067).
/// </summary>
public static class StrongParts
{
    /// <summary>
    /// For each node, numbered from 0, the number of the part it is in. <paramref name="onward"/> lists for each node
    /// those that can be gone on to from it. Parts are numbered from 0, one that leads on to another after it.
    /// </summary>
    public static int[] Of(IReadOnlyList<IReadOnlyList<int>> onward)
    {
        ArgumentNullException.ThrowIfNull(onward);

        // Tarjan's algorithm, without recursion.
        int n = onward.Count, visited = 0, parts = 0;
        var order = new int[n];
        var low = new int[n];
        var part = new int[n];
        Array.Fill(order, -1);
        Array.Fill(part, -1);
        var stack = new Stack<int>();
        var walk = new Stack<(int Node, int Next)>();
        for (int seed = 0; seed < n; seed++)
        {
            if (order[seed] >= 0)
            {
                continue;
            }

            walk.Push((seed, 0));
            while (walk.TryPop(out (int Node, int Next) at))
            {
                (int node, int next) = at;
                if (next == 0)
                {
                    order[node] = low[node] = visited++;
                    stack.Push(node);
                }

                if (next < onward[node].Count)
                {
                    walk.Push((node, next + 1));
                    int to = onward[node][next];
                    if (order[to] < 0)
                    {
                        walk.Push((to, 0));
                    }
                    else if (part[to] < 0)
                    {
                        low[node] = Math.Min(low[node], order[to]);
                    }

                    continue;
                }

                if (low[node] == order[node])
                {
                    int member;
                    do
                    {
                        member = stack.Pop();
                        part[member] = parts;
                    }
                    while (member != node);

                    parts++;
                }

                if (walk.TryPeek(out (int Node, int Next) parent))
                {
                    low[parent.Node] = Math.Min(low[parent.Node], low[node]);
                }
            }
        }

        return part;
    }
}
