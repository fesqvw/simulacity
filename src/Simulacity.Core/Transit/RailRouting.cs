using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Transit;

/// <summary>
/// Ways along the railway (decision 0051). A train can't turn round, and takes no turn sharper than
/// <see cref="SharpestTurn"/> from one segment to the next.
/// </summary>
internal static class RailRouting
{
    /// <summary>The sharpest a railway bends at once, in radians: 45 degrees, and a little for rounding.</summary>
    public const double SharpestTurn = (Math.PI / 4) + 1e-6;

    /// <summary>
    /// The shortest way from a place on one segment, going one way along it, to a place on another, arriving one
    /// way; or <see langword="null"/> if there is none. The places are distances along their segments in the
    /// direction travelled. The route's steps are whole segments.
    /// </summary>
    public static Route? Find(
        RoadNetwork roads, SegmentId from, bool fromForward, double fromAlong, SegmentId to, bool toForward, double toAlong)
    {
        if (from == to && fromForward == toForward && toAlong >= fromAlong)
        {
            return RouteOf(roads, [(from, fromForward)]);
        }

        var start = (Segment: from, Forward: fromForward);
        var goal = (Segment: to, Forward: toForward);

        // Dijkstra over segments travelled one way. A cost is how far the start of the segment is.
        var cost = new Dictionary<(SegmentId Segment, bool Forward), double>();
        var came = new Dictionary<(SegmentId Segment, bool Forward), (SegmentId Segment, bool Forward)>();
        var queue = new PriorityQueue<(SegmentId Segment, bool Forward), (double, int, bool)>();
        var done = new HashSet<(SegmentId Segment, bool Forward)>();

        void Onward((SegmentId Segment, bool Forward) here, double length)
        {
            foreach ((SegmentId Segment, bool Forward) next in After(roads, here.Segment, here.Forward))
            {
                if (!done.Contains(next) && (!cost.TryGetValue(next, out double known) || length < known - 1e-9))
                {
                    cost[next] = length;
                    came[next] = here;
                    queue.Enqueue(next, (length, next.Segment.Value, next.Forward));
                }
            }
        }

        Onward(start, roads.LengthOf(from) - fromAlong);
        while (queue.TryDequeue(out (SegmentId Segment, bool Forward) current, out (double Cost, int, bool) key))
        {
            if (!done.Add(current))
            {
                continue;
            }

            if (current == goal)
            {
                var steps = new List<(SegmentId Segment, bool Forward)> { current };
                do
                {
                    steps.Add(came[steps[^1]]);
                }
                while (steps[^1] != start);

                steps.Reverse();
                return RouteOf(roads, steps);
            }

            Onward(current, key.Cost + roads.LengthOf(current.Segment));
        }

        return null;
    }

    // The segments a train can run on to from the end of one, and which way along them.
    private static IEnumerable<(SegmentId Segment, bool Forward)> After(RoadNetwork roads, SegmentId segment, bool forward)
    {
        RoadSegment here = roads.GetSegment(segment);
        NodeId node = forward ? here.End : here.Start;
        IReadOnlyList<Point3> line = roads.PolylineOf(segment);
        double arriving = Leaving(line, fromStart: !forward) + Math.PI;
        foreach (SegmentId id in roads.SegmentsAt(node).Distinct().OrderBy(id => id.Value))
        {
            RoadSegment next = roads.GetSegment(id);
            if (id == segment || next.Kind != RoadKind.Rail)
            {
                continue;
            }

            IReadOnlyList<Point3> points = roads.PolylineOf(id);
            bool away = next.Start == node;
            double leaving = Leaving(points, fromStart: away);
            if (Math.Abs(Math.IEEERemainder(leaving - arriving, 2 * Math.PI)) <= SharpestTurn)
            {
                yield return (id, away);
            }
        }
    }

    /// <summary>The direction a track leaves one end of its line in, past any point that only repeats that end.</summary>
    internal static double Leaving(IReadOnlyList<Point3> line, bool fromStart)
    {
        Point3 end = fromStart ? line[0] : line[^1], next = end;
        for (int i = 1; i < line.Count && next.X == end.X && next.Y == end.Y; i++)
        {
            next = line[fromStart ? i : line.Count - 1 - i];
        }

        return Math.Atan2(next.Y - end.Y, next.X - end.X);
    }

    private static Route RouteOf(RoadNetwork roads, List<(SegmentId Segment, bool Forward)> steps)
    {
        RouteStep[] route =
        [
            .. steps.Select(step =>
            {
                RoadSegment segment = roads.GetSegment(step.Segment);
                return new RouteStep(
                    step.Segment, step.Forward ? segment.Start : segment.End, step.Forward ? segment.End : segment.Start,
                    roads.LengthOf(step.Segment), step.Forward);
            }),
        ];
        return new Route(route[0].From, route);
    }
}
