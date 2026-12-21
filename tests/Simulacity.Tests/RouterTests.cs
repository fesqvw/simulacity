using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Tests;

public class RouterTests
{
    private readonly RoadNetwork _roads = new();

    private NodeId Node(double x, double y, double z = 0) => _roads.AddNode(new Point3(x, y, z)).Id;

    private SegmentId Segment(NodeId a, NodeId b, params Point3[] via) =>
        _roads.AddSegment(a, b, via.Length == 0 ? null : new PolylineShape(via)).Id;

    [Fact]
    public void A_route_to_the_same_node_has_no_steps()
    {
        NodeId a = Node(0, 0);

        Route? route = Router.FindRoute(_roads, a, a);

        Assert.NotNull(route);
        Assert.Empty(route.Steps);
        Assert.Equal(0, route.TotalLength);
        Assert.Equal(a, route.Start);
        Assert.Equal(a, route.End);
    }

    [Fact]
    public void A_route_along_one_segment_remembers_the_direction()
    {
        NodeId a = Node(0, 0), b = Node(30, 40);
        SegmentId s = Segment(a, b);

        Route forward = Router.FindRoute(_roads, a, b)!;
        Route backward = Router.FindRoute(_roads, b, a)!;

        Assert.Equal([new RouteStep(s, a, b, 50, true)], forward.Steps);
        Assert.Equal([new RouteStep(s, b, a, 50, false)], backward.Steps);
        Assert.Equal(50, forward.TotalLength);
    }

    [Fact]
    public void A_route_follows_a_chain_of_segments()
    {
        NodeId a = Node(0, 0), b = Node(10, 0), c = Node(10, 10), d = Node(20, 10);
        SegmentId ab = Segment(a, b), bc = Segment(b, c), cd = Segment(c, d);

        Route route = Router.FindRoute(_roads, a, d)!;

        Assert.Equal([ab, bc, cd], route.Steps.Select(step => step.Segment));
        Assert.Equal(30, route.TotalLength);
    }

    [Fact]
    public void A_segment_can_be_travelled_in_either_direction_in_one_route()
    {
        // b->a is stored backwards: the second segment starts at c and ends at b.
        NodeId a = Node(0, 0), b = Node(10, 0), c = Node(20, 0);
        SegmentId ab = Segment(a, b), cb = Segment(c, b);

        Route route = Router.FindRoute(_roads, a, c)!;

        Assert.Equal([new RouteStep(ab, a, b, 10, true), new RouteStep(cb, b, c, 10, false)], route.Steps);
    }

    [Fact]
    public void The_shortest_route_wins_over_the_fewest_segments()
    {
        NodeId a = Node(0, 0), b = Node(100, 0), c = Node(50, 10);
        SegmentId direct = Segment(a, b);
        SegmentId ac = Segment(a, c), cb = Segment(c, b);

        // Direct is 100 m; via c is about 102 m, so one segment wins.
        Assert.Equal([direct], Router.FindRoute(_roads, a, b)!.Steps.Select(step => step.Segment));

        // Once the direct road is removed and replaced by a winding one, two segments win.
        _roads.RemoveSegment(direct);
        Segment(a, b, new Point3(50, 80, 0));
        Route better = Router.FindRoute(_roads, a, b)!;

        Assert.Equal([ac, cb], better.Steps.Select(step => step.Segment));
    }

    [Fact]
    public void The_cost_is_the_length_along_the_shape_not_the_straight_line()
    {
        NodeId a = Node(0, 0), b = Node(10, 0), c = Node(5, 5);
        SegmentId curvy = Segment(a, b, new Point3(5, 40, 0));
        SegmentId viaC1 = Segment(a, c), viaC2 = Segment(c, b);

        Route route = Router.FindRoute(_roads, a, b)!;

        Assert.Equal([viaC1, viaC2], route.Steps.Select(step => step.Segment));
        Assert.DoesNotContain(curvy, route.Steps.Select(step => step.Segment));
    }

    [Fact]
    public void Height_counts_towards_length()
    {
        NodeId a = Node(0, 0), b = Node(30, 0, 40), d = Node(30, 0, 0);
        SegmentId steep = Segment(a, b);   // 3-4-5 triangle: 50 m long
        Segment(a, d);                     // 30 m
        Segment(d, b);                     // 40 m, so 70 m round the corner

        Route route = Router.FindRoute(_roads, a, b)!;

        Assert.Equal([steep], route.Steps.Select(step => step.Segment));
        Assert.Equal(50, route.TotalLength, 9);
    }

    [Fact]
    public void No_route_between_disconnected_nodes_is_null_not_an_exception()
    {
        NodeId a = Node(0, 0), b = Node(10, 0), c = Node(100, 0), d = Node(110, 0);
        Segment(a, b);
        Segment(c, d);

        Assert.Null(Router.FindRoute(_roads, a, d));
        Assert.Null(Router.FindRoute(_roads, c, b));
    }

    [Fact]
    public void An_isolated_node_has_no_route_to_anywhere_else()
    {
        NodeId a = Node(0, 0), b = Node(10, 0), lonely = Node(50, 50);
        Segment(a, b);

        Assert.Null(Router.FindRoute(_roads, a, lonely));
        Assert.Null(Router.FindRoute(_roads, lonely, a));
        Assert.NotNull(Router.FindRoute(_roads, lonely, lonely));
    }

    [Fact]
    public void An_unknown_node_gives_no_route()
    {
        NodeId a = Node(0, 0);

        Assert.Null(Router.FindRoute(_roads, a, new NodeId(999)));
        Assert.Null(Router.FindRoute(_roads, new NodeId(999), a));
    }

    [Fact]
    public void Equal_length_routes_resolve_to_the_lowest_node_id_the_same_way_every_time()
    {
        // A square: a (1) top-left, b (2) top-right, c (3) bottom-left, d (4) bottom-right.
        NodeId a = Node(0, 10), b = Node(10, 10), c = Node(0, 0), d = Node(10, 0);
        SegmentId ab = Segment(a, b);
        SegmentId ac = Segment(a, c);
        Segment(b, d);
        Segment(c, d);

        // a to d is 20 m via b or via c. Arriving from b (id 2) beats arriving from c (id 3).
        for (int i = 0; i < 5; i++)
        {
            Route route = Router.FindRoute(_roads, a, d)!;

            Assert.Equal([a, b], new[] { route.Steps[0].From, route.Steps[0].To });
            Assert.Equal(ab, route.Steps[0].Segment);
            Assert.Equal(b, route.Steps[1].From);
            Assert.NotEqual(ac, route.Steps[0].Segment);
        }
    }

    [Fact]
    public void Tie_break_does_not_depend_on_the_order_segments_were_added()
    {
        RoadNetwork first = Square(reverseOrder: false, out NodeId a1, out NodeId d1);
        RoadNetwork second = Square(reverseOrder: true, out NodeId a2, out NodeId d2);

        List<NodeId> viaFirst = Router.FindRoute(first, a1, d1)!.Steps.Select(step => step.To).ToList();
        List<NodeId> viaSecond = Router.FindRoute(second, a2, d2)!.Steps.Select(step => step.To).ToList();

        Assert.Equal(viaFirst, viaSecond);
        Assert.Equal(new NodeId(2), viaFirst[0]);
    }

    private static RoadNetwork Square(bool reverseOrder, out NodeId a, out NodeId d)
    {
        var roads = new RoadNetwork();
        a = roads.AddNode(new Point3(0, 10, 0)).Id;
        NodeId b = roads.AddNode(new Point3(10, 10, 0)).Id;
        NodeId c = roads.AddNode(new Point3(0, 0, 0)).Id;
        d = roads.AddNode(new Point3(10, 0, 0)).Id;
        (NodeId, NodeId)[] edges = [(a, b), (a, c), (b, d), (c, d)];
        foreach ((NodeId from, NodeId to) in reverseOrder ? edges.Reverse() : edges)
        {
            roads.AddSegment(from, to);
        }

        return roads;
    }

    [Fact]
    public void Of_parallel_segments_the_shorter_wins_and_a_tie_goes_to_the_lowest_id()
    {
        NodeId a = Node(0, 0), b = Node(10, 0);
        Segment(a, b, new Point3(5, 5, 0));
        SegmentId straight1 = Segment(a, b);
        Segment(a, b);

        Route route = Router.FindRoute(_roads, a, b)!;

        Assert.Equal([straight1], route.Steps.Select(step => step.Segment));
    }

    [Fact]
    public void Routing_does_not_change_the_network()
    {
        NodeId a = Node(0, 0), b = Node(10, 0);
        Segment(a, b);

        Router.FindRoute(_roads, a, b);

        Assert.Equal(2, _roads.Nodes.Count);
        Assert.Single(_roads.Segments);
    }

    [Fact]
    public void Routes_work_across_a_crossing_made_by_AddRoad()
    {
        NodeId west = Node(0, 0), east = Node(100, 0), south = Node(50, -50), north = Node(50, 50);
        _roads.AddRoad(west, east);
        _roads.AddRoad(south, north);

        Route route = Router.FindRoute(_roads, west, north)!;

        Assert.Equal(2, route.Steps.Count);
        Assert.Equal(100, route.TotalLength, 6);
    }

    [Fact]
    public void A_route_is_valid_until_one_of_its_segments_is_removed()
    {
        NodeId a = Node(0, 0), b = Node(10, 0), c = Node(20, 0);
        Segment(a, b);
        SegmentId bc = Segment(b, c);
        Route route = Router.FindRoute(_roads, a, c)!;
        Assert.True(route.IsValidIn(_roads));

        _roads.RemoveSegment(bc);

        Assert.False(route.IsValidIn(_roads));
        Assert.Equal(1, route.FirstInvalidStep(_roads));
        Assert.Null(Router.FindRoute(_roads, a, c));
    }

    [Fact]
    public void A_route_through_a_segment_that_AddRoad_split_is_invalid_and_a_new_one_works()
    {
        NodeId west = Node(0, 0), east = Node(100, 0), south = Node(50, -50), north = Node(50, 50);
        _roads.AddRoad(west, east);
        Route before = Router.FindRoute(_roads, west, east)!;

        _roads.AddRoad(south, north); // splits the segment, which gets new IDs

        Assert.False(before.IsValidIn(_roads));
        Route after = Router.FindRoute(_roads, west, east)!;
        Assert.True(after.IsValidIn(_roads));
        Assert.Equal(2, after.Steps.Count);
        Assert.Equal(100, after.TotalLength, 6);
    }

    [Fact]
    public void Validity_can_be_checked_from_a_later_step()
    {
        NodeId a = Node(0, 0), b = Node(10, 0), c = Node(20, 0);
        SegmentId ab = Segment(a, b);
        Segment(b, c);
        Route route = Router.FindRoute(_roads, a, c)!;

        _roads.RemoveSegment(ab);

        Assert.False(route.IsValidIn(_roads));
        Assert.True(route.IsValidIn(_roads, fromStep: 1));
    }

    [Fact]
    public void Steps_that_do_not_join_up_are_refused()
    {
        var steps = new[] { new RouteStep(new SegmentId(1), new NodeId(1), new NodeId(2), 5, true), new RouteStep(new SegmentId(2), new NodeId(3), new NodeId(4), 5, true) };

        Assert.Throws<ArgumentException>(() => new Route(new NodeId(1), steps));
    }

    [Fact]
    public void FindNearestNode_picks_the_closest_in_plan()
    {
        Node(0, 0);
        NodeId b = Node(10, 0);

        Assert.Equal(b, Router.FindNearestNode(_roads, new Point3(8, 1, 0), 5));
    }

    [Fact]
    public void FindNearestNode_ignores_height()
    {
        NodeId high = Node(0, 0, 500);
        Node(3, 0, 0);

        Assert.Equal(high, Router.FindNearestNode(_roads, new Point3(0, 1, 0), 5));
    }

    [Fact]
    public void FindNearestNode_respects_the_maximum_distance_inclusively()
    {
        NodeId a = Node(0, 0);

        Assert.Equal(a, Router.FindNearestNode(_roads, new Point3(3, 4, 0), 5));
        Assert.Null(Router.FindNearestNode(_roads, new Point3(3, 4, 0), 4.99));
    }

    [Fact]
    public void FindNearestNode_without_a_limit_finds_the_nearest_however_far()
    {
        NodeId a = Node(0, 0);

        Assert.Equal(a, Router.FindNearestNode(_roads, new Point3(1e6, 1e6, 0)));
    }

    [Fact]
    public void FindNearestNode_breaks_ties_with_the_lowest_id()
    {
        NodeId a = Node(-5, 0);
        Node(5, 0);

        Assert.Equal(a, Router.FindNearestNode(_roads, new Point3(0, 0, 0), 10));
    }

    [Fact]
    public void FindNearestNode_in_an_empty_network_is_null()
    {
        Assert.Null(Router.FindNearestNode(_roads, new Point3(0, 0, 0)));
    }

    [Fact]
    public void FindNearestNode_refuses_a_negative_distance()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Router.FindNearestNode(_roads, new Point3(0, 0, 0), -1));
    }
}
