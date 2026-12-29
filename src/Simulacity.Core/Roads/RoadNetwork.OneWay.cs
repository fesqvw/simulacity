namespace Simulacity.Core.Roads;

// One-way roads, and the places they keep vehicles from getting back from (decision 0067).
public sealed partial class RoadNetwork
{
    private int _oneWays;

    // The road segments that can't be both got to and left again, as of a version of the network.
    private HashSet<SegmentId> _cutOff = [];
    private long _cutOffVersion = -1;

    /// <summary>
    /// Whether vehicles on a road can get back to it after going anywhere they can from it, and reach it from there:
    /// it isn't part of a one-way trap, or of somewhere one-way roads only lead out of. That is judged against the
    /// largest part of the joined-up network whose places can all be driven between, by road length. Without one-way
    /// roads every road is in such a part.
    /// </summary>
    public bool LeadsBack(SegmentId id)
    {
        if (_oneWays == 0)
        {
            return true;
        }

        if (_cutOffVersion != Version)
        {
            _cutOff = FindCutOff();
            _cutOffVersion = Version;
        }

        return !_cutOff.Contains(id);
    }

    // The roads outside the largest strongly connected part of their (weakly) connected part.
    private HashSet<SegmentId> FindCutOff()
    {
        RoadSegment[] roads = [.. _segments.Values.Where(segment => (segment.Access & TravelModes.Car) != 0).OrderBy(s => s.Id.Value)];
        var index = new Dictionary<NodeId, int>();
        foreach (RoadSegment road in roads)
        {
            index.TryAdd(road.Start, index.Count);
            index.TryAdd(road.End, index.Count);
        }

        int n = index.Count;
        var onward = new List<int>[n];
        var joined = new int[n]; // Union-find over the roads taken both ways.
        for (int i = 0; i < n; i++)
        {
            onward[i] = [];
            joined[i] = i;
        }

        int Root(int i)
        {
            while (joined[i] != i)
            {
                i = joined[i] = joined[joined[i]];
            }

            return i;
        }

        foreach (RoadSegment road in roads)
        {
            int a = index[road.Start], b = index[road.End];
            joined[Root(a)] = Root(b);
            if (road.CanDrive(true))
            {
                onward[a].Add(b);
            }

            if (road.CanDrive(false))
            {
                onward[b].Add(a);
            }
        }

        int[] part = StrongParts.Of(onward);
        var lengths = new double[n];
        foreach (RoadSegment road in roads)
        {
            int a = index[road.Start];
            if (part[a] == part[index[road.End]])
            {
                lengths[part[a]] += LengthOf(road.Id);
            }
        }

        var largest = new Dictionary<int, int>(); // For each joined-up part, its largest strong part.
        for (int i = 0; i < n; i++)
        {
            int root = Root(i);
            if (!largest.TryGetValue(root, out int known) || lengths[part[i]] > lengths[known])
            {
                largest[root] = part[i];
            }
        }

        var cutOff = new HashSet<SegmentId>();
        foreach (RoadSegment road in roads)
        {
            int a = index[road.Start], main = largest[Root(a)];
            if (part[a] != main || part[index[road.End]] != main)
            {
                cutOff.Add(road.Id);
            }
        }

        return cutOff;
    }
}
