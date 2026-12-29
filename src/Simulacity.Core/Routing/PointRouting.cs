using Simulacity.Core.Roads;

namespace Simulacity.Core.Routing;

// Routes that start or end part way along a segment (decision 0045). Their first and last steps are whole steps:
// whoever follows them knows where on them it starts and stops.
internal static class PointRouting
{
    /// <summary>The cheapest way from a node to a point, which its last step runs through.</summary>
    public static Route? FromNode(
        RoadNetwork roads, NodeId from, RoadPoint to, RouteCost cost, SegmentId? avoid = null, bool? toForward = null) =>
        Best(roads, from, to, cost, avoid, toForward)?.Route;

    /// <summary>
    /// The cheapest way from one point to another that sets off one way along the first segment and arrives one way
    /// along the second, as a bus does between stops (decision 0050).
    /// </summary>
    public static Route? Directed(
        RoadNetwork roads, RoadPoint from, bool fromForward, RoadPoint to, bool toForward, RouteCost cost,
        out double start, SegmentId? avoid = null)
    {
        start = 0;
        if (!Usable(roads, from.Segment, cost) || !Usable(roads, to.Segment, cost))
        {
            return null;
        }

        if (!cost.MayGo(roads.GetSegment(from.Segment), fromForward) || !cost.MayGo(roads.GetSegment(to.Segment), toForward))
        {
            return null;
        }

        (RouteStep first, double done) = StepAlong(roads, from, fromForward, cost);
        (RouteStep last, double there) = StepAlong(roads, to, toForward, cost);
        start = done;
        if (from.Segment == to.Segment && fromForward == toForward && there >= done)
        {
            return new Route(first.From, [first]);
        }

        return Router.FindRoute(roads, first.To, last.From, cost, avoid) is { } path
            ? new Route(first.From, [first, .. path.Steps, last])
            : null;
    }

    /// <summary>The cheapest way from a point to a node.</summary>
    public static Route? ToNode(
        RoadNetwork roads, RoadPoint from, NodeId to, RouteCost cost, out double start, SegmentId? avoid = null)
    {
        start = 0;
        if (!Usable(roads, from.Segment, cost))
        {
            return null;
        }

        (Route Route, double Cost, double Start)? best = null;
        foreach (bool forward in (ReadOnlySpan<bool>)[true, false])
        {
            (RouteStep step, double done) = StepAlong(roads, from, forward, cost);
            if (cost.MayGo(roads.GetSegment(from.Segment), forward)
                && Router.FindRoute(roads, step.To, to, cost, avoid) is { } onward)
            {
                double total = Part(roads, from.Segment, step.Length - done, cost) + CostOf(onward, cost);
                if (best is not { } known || total < known.Cost)
                {
                    best = (new Route(step.From, [step, .. onward.Steps]), total, done);
                }
            }
        }

        start = best?.Start ?? 0;
        return best?.Route;
    }

    /// <summary>
    /// The cheapest way from one point to another. <paramref name="start"/> is how far along the first step it
    /// begins.
    /// </summary>
    public static Route? Between(
        RoadNetwork roads, RoadPoint from, RoadPoint to, RouteCost cost, out double start, SegmentId? avoid = null)
    {
        start = 0;
        if (!Usable(roads, from.Segment, cost) || !Usable(roads, to.Segment, cost))
        {
            return null;
        }

        // Straight along the one road, unless it is one-way the other way: then round, if at all.
        if (from.Segment == to.Segment && cost.MayGo(roads.GetSegment(from.Segment), to.Offset >= from.Offset))
        {
            (RouteStep step, double done) = StepAlong(roads, from, to.Offset >= from.Offset, cost);
            start = done;
            return new Route(step.From, [step]);
        }

        (Route Route, double Cost, double Start)? best = null;
        foreach (bool forward in (ReadOnlySpan<bool>)[true, false])
        {
            (RouteStep step, double done) = StepAlong(roads, from, forward, cost);
            if (cost.MayGo(roads.GetSegment(from.Segment), forward)
                && Best(roads, step.To, to, cost, avoid, toForward: null) is { } onward)
            {
                double total = Part(roads, from.Segment, step.Length - done, cost) + onward.Cost;
                if (best is not { } known || total < known.Cost)
                {
                    best = (new Route(step.From, [step, .. onward.Route.Steps]), total, done);
                }
            }
        }

        start = best?.Start ?? 0;
        return best?.Route;
    }

    private static (Route Route, double Cost)? Best(
        RoadNetwork roads, NodeId from, RoadPoint to, RouteCost cost, SegmentId? avoid, bool? toForward = null)
    {
        if (!Usable(roads, to.Segment, cost) || avoid == to.Segment)
        {
            return null;
        }

        (Route Route, double Cost)? best = null;
        foreach (bool forward in (ReadOnlySpan<bool>)[true, false])
        {
            if ((toForward is { } only && forward != only) || !cost.MayGo(roads.GetSegment(to.Segment), forward))
            {
                continue;
            }

            (RouteStep step, double done) = StepAlong(roads, to, forward, cost);
            if (Router.FindRoute(roads, from, step.From, cost, avoid) is { } path)
            {
                double total = CostOf(path, cost) + Part(roads, to.Segment, done, cost);
                if (best is not { } known || total < known.Cost)
                {
                    best = (new Route(from, [.. path.Steps, step]), total);
                }
            }
        }

        return best;
    }

    // Whether there is such a segment and whoever the route is for may go on it.
    private static bool Usable(RoadNetwork roads, SegmentId segment, RouteCost cost) =>
        roads.ContainsSegment(segment) && (roads.GetSegment(segment).Access & cost.Mode) != 0;

    // The whole step along a point's segment one way, and how far along it the point is.
    private static (RouteStep Step, double Distance) StepAlong(RoadNetwork roads, RoadPoint at, bool forward, RouteCost cost)
    {
        RoadSegment segment = roads.GetSegment(at.Segment);
        double length = roads.LengthOf(at.Segment);
        double offset = Math.Clamp(at.Offset, 0, length);
        var step = new RouteStep(
            at.Segment,
            forward ? segment.Start : segment.End,
            forward ? segment.End : segment.Start,
            length,
            forward,
            cost.IsTravelTime ? cost.Of(length, segment.SpeedLimit) : null);
        return (step, forward ? offset : length - offset);
    }

    private static double Part(RoadNetwork roads, SegmentId segment, double length, RouteCost cost) =>
        cost.Of(length, roads.GetSegment(segment).SpeedLimit);

    private static double CostOf(Route route, RouteCost cost) =>
        cost.IsTravelTime ? route.TravelSeconds!.Value : route.TotalLength;
}
