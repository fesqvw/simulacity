using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Tests;

/// <summary>Decision 0022: routing by travel time, with speed limits.</summary>
public class TravelTimeRoutingTests
{
    private const double Vehicle = 50 / 3.6; // 13.89 m/s.

    private readonly RoadNetwork _roads = new();

    private NodeId Node(double x, double y, double z = 0) => _roads.AddNode(new Point3(x, y, z)).Id;

    private SegmentId Segment(NodeId a, NodeId b, double? limit = null, params Point3[] via)
    {
        SegmentId id = _roads.AddSegment(a, b, via.Length == 0 ? null : new PolylineShape(via)).Id;
        if (limit is { } value)
        {
            _roads.SetSpeedLimit(id, value);
        }

        return id;
    }

    /// <summary>A direct road of 100 m and a detour of about 160 m, both from a to b.</summary>
    private (NodeId A, NodeId B, SegmentId Direct, SegmentId Detour) DirectAndDetour(double? directLimit, double? detourLimit)
    {
        NodeId a = Node(0, 0), b = Node(100, 0);
        SegmentId direct = Segment(a, b, directLimit);
        SegmentId detour = Segment(a, b, detourLimit, new Point3(50, 30, 0)); // 2 * sqrt(50² + 30²) = 116.6 m.
        return (a, b, direct, detour);
    }

    [Fact]
    public void Length_cost_is_the_default_and_ignores_limits()
    {
        (NodeId a, NodeId b, SegmentId direct, _) = DirectAndDetour(directLimit: 1, detourLimit: 100);

        Route byDefault = Router.FindRoute(_roads, a, b)!;
        Route byLength = Router.FindRoute(_roads, a, b, RouteCost.Length)!;
        Route byDefaultCost = Router.FindRoute(_roads, a, b, default)!;

        Assert.Equal([direct], byDefault.Steps.Select(step => step.Segment));
        Assert.Equal(byDefault.Steps, byLength.Steps);
        Assert.Equal(byDefault.Steps, byDefaultCost.Steps);
        Assert.Null(byDefault.TravelSeconds);
        Assert.Equal(RouteCost.Length, default);
        Assert.False(RouteCost.Length.IsTravelTime);
    }

    [Fact]
    public void A_longer_road_with_a_higher_limit_wins_by_time_but_not_by_length()
    {
        (NodeId a, NodeId b, SegmentId direct, SegmentId detour) = DirectAndDetour(directLimit: 5, detourLimit: 25);

        Route byLength = Router.FindRoute(_roads, a, b)!;
        Route byTime = Router.FindRoute(_roads, a, b, RouteCost.TravelTime(Vehicle))!;

        Assert.Equal([direct], byLength.Steps.Select(step => step.Segment));
        Assert.Equal([detour], byTime.Steps.Select(step => step.Segment));
        Assert.True(byTime.TotalLength > byLength.TotalLength);
        Assert.True(byTime.TravelSeconds < 100 / 5.0);
    }

    [Fact]
    public void Travel_time_on_a_segment_is_its_length_over_the_lower_of_the_agent_speed_and_the_limit()
    {
        NodeId a = Node(0, 0), b = Node(100, 0), c = Node(200, 0), d = Node(300, 0);
        Segment(a, b);        // No limit: the agent's 10 m/s.
        Segment(b, c, 5);     // Limited below the agent: 5 m/s.
        Segment(c, d, 40);    // Limit above the agent: still 10 m/s.

        Route route = Router.FindRoute(_roads, a, d, RouteCost.TravelTime(10))!;

        Assert.Equal([10.0, 20.0, 10.0], route.Steps.Select(step => step.Seconds!.Value));
        Assert.Equal(40, route.TravelSeconds!.Value, 9);
        Assert.Equal(300, route.TotalLength, 9);
    }

    [Fact]
    public void A_slower_agent_is_less_held_back_by_the_same_limit()
    {
        // Direct 100 m limited to 10 m/s (10 s); the detour is 116.6 m at 20 m/s (5.8 s) for a fast agent but 116.6 m / 4 for a slow one.
        (NodeId a, NodeId b, SegmentId direct, SegmentId detour) = DirectAndDetour(directLimit: 10, detourLimit: 20);

        Assert.Equal([detour], Router.FindRoute(_roads, a, b, RouteCost.TravelTime(20))!.Steps.Select(step => step.Segment));
        Assert.Equal([direct], Router.FindRoute(_roads, a, b, RouteCost.TravelTime(4))!.Steps.Select(step => step.Segment));
    }

    [Fact]
    public void Without_limits_the_quickest_route_is_the_shortest()
    {
        (NodeId a, NodeId b, SegmentId direct, _) = DirectAndDetour(directLimit: null, detourLimit: null);

        Route route = Router.FindRoute(_roads, a, b, RouteCost.TravelTime(Vehicle))!;

        Assert.Equal([direct], route.Steps.Select(step => step.Segment));
        Assert.Equal(100 / Vehicle, route.TravelSeconds!.Value, 9);
    }

    [Fact]
    public void A_route_by_time_records_its_steps_and_stays_valid_until_a_segment_goes()
    {
        (NodeId a, NodeId b, SegmentId direct, SegmentId detour) = DirectAndDetour(directLimit: 5, detourLimit: 25);
        Route route = Router.FindRoute(_roads, a, b, RouteCost.TravelTime(Vehicle))!;

        Assert.True(route.IsValidIn(_roads));
        Assert.Equal(-1, route.FirstInvalidStep(_roads));

        // Changing a limit doesn't stop the route being followable, even if it is no longer the quickest.
        _roads.SetSpeedLimit(detour, 1);
        _roads.SetSpeedLimit(direct, null);
        Assert.True(route.IsValidIn(_roads));
        Assert.Equal([direct], Router.FindRoute(_roads, a, b, RouteCost.TravelTime(Vehicle))!.Steps.Select(step => step.Segment));

        _roads.RemoveSegment(detour);
        Assert.False(route.IsValidIn(_roads));
        Assert.Equal(0, route.FirstInvalidStep(_roads));
    }

    [Fact]
    public void A_route_to_the_same_node_by_time_has_no_steps_and_no_time()
    {
        NodeId a = Node(0, 0);

        Route route = Router.FindRoute(_roads, a, a, RouteCost.TravelTime(Vehicle))!;

        Assert.Empty(route.Steps);
        Assert.Equal(0, route.TravelSeconds);
    }

    [Fact]
    public void Missing_routes_and_unknown_nodes_are_still_null_by_time()
    {
        NodeId a = Node(0, 0), b = Node(10, 0), far = Node(500, 500);
        Segment(a, b);

        Assert.Null(Router.FindRoute(_roads, a, far, RouteCost.TravelTime(Vehicle)));
        Assert.Null(Router.FindRoute(_roads, a, new NodeId(99), RouteCost.TravelTime(Vehicle)));
    }

    [Fact]
    public void Parallel_segments_that_take_the_same_time_pick_the_lowest_segment_id()
    {
        NodeId a = Node(0, 0), b = Node(100, 0);
        SegmentId first = Segment(a, b, 10);
        Segment(a, b, 10);

        Route route = Router.FindRoute(_roads, a, b, RouteCost.TravelTime(Vehicle))!;

        Assert.Equal([first], route.Steps.Select(step => step.Segment));
    }

    [Fact]
    public void Routes_of_different_length_that_take_the_same_time_tie_and_the_lowest_node_id_wins()
    {
        // Via c: 100 m in 20 s. Via d: 260 m in 20 s. The longer way is added first, so it has the lower segment IDs.
        NodeId a = Node(0, 0), b = Node(100, 0), c = Node(50, 0), d = Node(50, 120);
        SegmentId ad = Segment(a, d, 13), db = Segment(d, b, 13);
        SegmentId ac = Segment(a, c, 5), cb = Segment(c, b, 5);

        Route route = Router.FindRoute(_roads, a, b, RouteCost.TravelTime(Vehicle))!;

        Assert.Equal([ac, cb], route.Steps.Select(step => step.Segment));
        Assert.Equal(20, route.TravelSeconds!.Value, 9);
        Assert.DoesNotContain(ad, route.Steps.Select(step => step.Segment));
        Assert.DoesNotContain(db, route.Steps.Select(step => step.Segment));
    }

    [Fact]
    public void A_real_tie_by_time_between_two_routes_goes_to_the_lowest_previous_node()
    {
        NodeId a = Node(0, 0), m1 = Node(0, 10), m2 = Node(10, 0), z = Node(10, 10);
        // Each way is 20 m at 2 m/s: exactly 10 s.
        SegmentId a2 = Segment(a, m2, 2), m2z = Segment(m2, z, 2); // Added first, through the higher node ID.
        SegmentId a1 = Segment(a, m1, 2), m1z = Segment(m1, z, 2);

        Route route = Router.FindRoute(_roads, a, z, RouteCost.TravelTime(Vehicle))!;

        Assert.Equal([a1, m1z], route.Steps.Select(step => step.Segment));
        Assert.DoesNotContain(a2, route.Steps.Select(step => step.Segment));
        Assert.DoesNotContain(m2z, route.Steps.Select(step => step.Segment));
        Assert.Equal(10, route.TravelSeconds!.Value, 9);
    }

    [Fact]
    public void The_same_route_is_found_whatever_order_the_segments_were_added_in()
    {
        Route Build(bool reversed)
        {
            var roads = new RoadNetwork();
            NodeId a = roads.AddNode(new Point3(0, 0, 0)).Id, m1 = roads.AddNode(new Point3(0, 10, 0)).Id;
            NodeId m2 = roads.AddNode(new Point3(10, 0, 0)).Id, z = roads.AddNode(new Point3(10, 10, 0)).Id;
            (NodeId From, NodeId To)[] pairs = [(a, m1), (m1, z), (a, m2), (m2, z)];
            foreach ((NodeId from, NodeId to) in reversed ? pairs.Reverse() : pairs)
            {
                roads.SetSpeedLimit(roads.AddSegment(from, to).Id, 2);
            }

            return Router.FindRoute(roads, a, z, RouteCost.TravelTime(Vehicle))!;
        }

        Assert.Equal(
            Build(false).Steps.Select(step => (step.From, step.To)),
            Build(true).Steps.Select(step => (step.From, step.To)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_travel_time_cost_needs_a_finite_speed_above_zero(double speed) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RouteCost.TravelTime(speed));

    [Fact]
    public void Route_costs_compare_by_what_they_minimise()
    {
        Assert.Equal(RouteCost.TravelTime(10), RouteCost.TravelTime(10));
        Assert.NotEqual(RouteCost.TravelTime(10), RouteCost.TravelTime(11));
        Assert.NotEqual(RouteCost.TravelTime(10), RouteCost.Length);
        Assert.Equal(10, RouteCost.TravelTime(10).FreeFlowSpeed);
        Assert.Equal(50, RouteCost.Length.Of(50, 3));
        Assert.Equal(25, RouteCost.TravelTime(10).Of(100, 4));
        Assert.Equal(10, RouteCost.TravelTime(10).Of(100, null));
    }

    [Fact]
    public void A_route_made_of_steps_with_times_adds_them_up_and_one_without_has_no_total()
    {
        var timed = new Route(
            new NodeId(1),
            [new RouteStep(new SegmentId(1), new NodeId(1), new NodeId(2), 10, true, 2), new RouteStep(new SegmentId(2), new NodeId(2), new NodeId(3), 10, true, 3)]);
        var mixed = new Route(
            new NodeId(1),
            [new RouteStep(new SegmentId(1), new NodeId(1), new NodeId(2), 10, true, 2), new RouteStep(new SegmentId(2), new NodeId(2), new NodeId(3), 10, true)]);

        Assert.Equal(5, timed.TravelSeconds);
        Assert.Null(mixed.TravelSeconds);
    }
}
