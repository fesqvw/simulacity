using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

public class LaneTests : RoadNetworkTest
{
    private const TurnArrows L = TurnArrows.Left;
    private const TurnArrows T = TurnArrows.Through;
    private const TurnArrows R = TurnArrows.Right;

    private readonly World _world = new(new LandGrid(30, 30, 10));

    private NodeId At(double x, double y, double z = 0) => _world.Roads.AddNode(new Point3(x, y, z)).Id;

    [Fact]
    public void Roads_have_one_lane_each_way_unless_told_otherwise_and_any_number_can_be_given()
    {
        SegmentId road = Segment(Node(0, 0), Node(100, 0));
        Assert.Equal((1, 1), (_roads.GetSegment(road).LanesForward, _roads.GetSegment(road).LanesBackward));

        _roads.SetLanes(road, 57, 3);

        Assert.Equal(57, _roads.LanesInto(new JunctionArm(road, false)));
        Assert.Equal(3, _roads.LanesInto(new JunctionArm(road, true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => _roads.SetLanes(road, 0, 0)); // 0 one way is one-way.
        Assert.Throws<ArgumentOutOfRangeException>(() => _roads.SetLanes(road, 1, -1));
    }

    [Fact]
    public void Splitting_a_road_keeps_its_lanes_and_leaves_its_arrows_at_its_ends()
    {
        NodeId west = Node(0, 0), east = Node(200, 0), south = Node(100, -100), north = Node(100, 100);
        SegmentId road = Assert.Single(_roads.AddRoad(west, east, null, 3, 2).Segments).Id;
        _roads.SetTurnArrows(new JunctionArm(road, false), [L, T, R]);
        _roads.SetTurnArrows(new JunctionArm(road, true), [L, R]);

        RoadAddition addition = _roads.AddRoad(south, north, null, 4);

        IReadOnlyList<RoadSegment> pieces = Assert.Single(addition.Splits).Pieces;
        Assert.All(pieces, piece => Assert.Equal((3, 2), (piece.LanesForward, piece.LanesBackward)));
        Assert.All(addition.Segments, piece => Assert.Equal((4, 1), (piece.LanesForward, piece.LanesBackward)));
        Assert.Equal([L, R], _roads.TurnArrowsSetAt(new JunctionArm(pieces[0].Id, true)));
        Assert.Equal([L, T, R], _roads.TurnArrowsSetAt(new JunctionArm(pieces[1].Id, false)));
        Assert.Null(_roads.TurnArrowsSetAt(new JunctionArm(pieces[0].Id, false)));
        Assert.Null(_roads.TurnArrowsSetAt(new JunctionArm(pieces[1].Id, true)));
        Assert.Null(_roads.TurnArrowsSetAt(new JunctionArm(road, false)));
    }

    [Fact]
    public void Arrows_need_one_per_lane_and_are_forgotten_when_that_directions_lanes_change()
    {
        SegmentId road = Segment(Node(0, 0), Node(100, 0));
        _roads.SetLanes(road, 2, 2);
        JunctionArm end = new(road, false), start = new(road, true);

        Assert.Throws<ArgumentException>(() => _roads.SetTurnArrows(end, [T]));
        Assert.Throws<ArgumentException>(() => _roads.SetTurnArrows(end, [T, TurnArrows.None]));

        _roads.SetTurnArrows(end, [L, R]);
        _roads.SetTurnArrows(start, [T, T]);
        _roads.SetLanes(road, 3, 2);

        Assert.Null(_roads.TurnArrowsSetAt(end));
        Assert.Equal([T, T], _roads.TurnArrowsSetAt(start));
        _roads.SetTurnArrows(start, null);
        Assert.Null(_roads.TurnArrowsSetAt(start));
    }

    // A junction at the origin, come to from the west, with exits where asked for.
    private (Junction Junction, JunctionArm In, Dictionary<char, JunctionArm> Exits) Approach(int lanes, string exits, int exitLanes = 3)
    {
        NodeId centre = Node(0, 0);
        SegmentId incoming = Segment(Node(-100, 0), centre);
        _roads.SetLanes(incoming, lanes, 1);
        var arms = new Dictionary<char, JunctionArm>();
        foreach (char exit in exits)
        {
            (double x, double y) = exit switch { 'l' => (0, 100), 't' => (100, 0), _ => (0, -100) };
            SegmentId id = Segment(centre, Node(x, y));
            _roads.SetLanes(id, exitLanes, 1);
            arms[exit] = new JunctionArm(id, true);
        }

        // A junction needs three arms, so a lone exit gets a second one of its own kind.
        if (exits.Length == 1)
        {
            (double x, double y) = exits[0] switch { 'l' => (-10, 100), 't' => (100, 10), _ => (-10, -100) };
            Segment(centre, Node(x, y));
        }

        return (Junction.At(_roads, centre)!, new JunctionArm(incoming, false), arms);
    }

    [Theory]
    [InlineData(1, "ltr", "ltr")]
    [InlineData(1, "lr", "ltr")]
    [InlineData(2, "ltr", "l,tr")]
    [InlineData(3, "ltr", "l,t,tr")]
    [InlineData(4, "ltr", "l,t,t,tr")]
    [InlineData(2, "lt", "l,t")]
    [InlineData(2, "tr", "t,tr")]
    [InlineData(2, "lr", "l,r")]
    [InlineData(3, "lr", "l,l,r")]
    [InlineData(2, "l", "l,l")]
    [InlineData(2, "r", "r,r")]
    [InlineData(2, "t", "t,t")]
    public void Arrows_are_worked_out_from_the_exits(int lanes, string exits, string expected)
    {
        (Junction junction, JunctionArm arm, _) = Approach(lanes, exits);

        string arrows = string.Join(',', junction.ArrowsAt(arm).Select(lane =>
            ((lane & L) != 0 ? "l" : "") + ((lane & T) != 0 ? "t" : "") + ((lane & R) != 0 ? "r" : "")));

        Assert.Equal(expected, arrows);
        Assert.Equal(junction.ArrowsAt(arm), _roads.TurnArrowsAt(arm));
    }

    [Fact]
    public void Away_from_a_junction_every_lane_has_every_arrow()
    {
        SegmentId road = Segment(Node(0, 0), Node(100, 0));
        _roads.SetLanes(road, 2, 1);

        Assert.Equal([TurnArrows.All, TurnArrows.All], _roads.TurnArrowsAt(new JunctionArm(road, false)));
    }

    [Fact]
    public void Movements_use_the_lanes_with_their_arrow_and_keep_their_side()
    {
        (Junction junction, JunctionArm arm, Dictionary<char, JunctionArm> exits) = Approach(3, "ltr");
        Movement left = new(arm, exits['l']), through = new(arm, exits['t']), right = new(arm, exits['r']), back = new(arm, arm);

        Assert.Equal(TurnArrows.Left, junction.TurnOf(arm, arm));
        Assert.Equal([0], junction.InLanes(left));
        Assert.Equal([1, 2], junction.InLanes(through));
        Assert.Equal([2], junction.InLanes(right));
        Assert.Equal([0], junction.InLanes(back));
        Assert.Equal([0, 1, 2], junction.InLanes(new Movement(arm, null)));
        Assert.Empty(junction.InLanes(new Movement(null, exits['t'])));
        Assert.Equal(0, junction.OutLane(left, 0));
        Assert.Equal(1, junction.OutLane(through, 1));
        Assert.Equal(2, junction.OutLane(right, 2));
        Assert.Equal(3, junction.LanesOutOf(exits['t']));
    }

    [Theory]
    [InlineData(3, 2, new[] { 0, 0, 1 })]
    [InlineData(3, 3, new[] { 0, 1, 2 })]
    [InlineData(2, 1, new[] { 0, 0 })]
    [InlineData(4, 2, new[] { 0, 0, 1, 1 })]
    public void A_left_turn_pocket_is_not_counted_going_through_to_fewer_lanes(int lanes, int exitLanes, int[] expected)
    {
        (Junction junction, JunctionArm arm, Dictionary<char, JunctionArm> exits) = Approach(lanes, "ltr");
        _roads.SetLanes(exits['t'].Segment, exitLanes, exitLanes);
        junction = Junction.At(_roads, _roads.GetSegment(arm.Segment).End)!;

        Assert.Equal(1, junction.PocketLanes(arm));
        Assert.Equal(expected, Enumerable.Range(0, lanes).Select(lane => junction.OutLane(new Movement(arm, exits['t']), lane)));
    }

    [Fact]
    public void A_turn_no_lane_has_an_arrow_for_is_made_from_the_near_side()
    {
        (Junction junction, JunctionArm arm, Dictionary<char, JunctionArm> exits) = Approach(2, "ltr");
        _roads.SetTurnArrows(arm, [T, T]);
        junction = Junction.At(_roads, _roads.GetSegment(arm.Segment).End)!;

        Assert.Equal([0], junction.InLanes(new Movement(arm, exits['l'])));
        Assert.Equal([1], junction.InLanes(new Movement(arm, exits['r'])));
    }

    [Fact]
    public void Every_lane_shows_the_light_of_its_arm()
    {
        (Junction junction, JunctionArm arm, _) = Approach(3, "ltr");
        var signal = new TrafficSignal(10);

        for (double seconds = 0; seconds < 40; seconds++)
        {
            Assert.Equal(junction.IsGreen(arm, signal, seconds), junction.IsGreen(arm, 2, signal, seconds));
            Assert.Equal(junction.IsAmber(arm, signal, seconds), junction.IsAmber(arm, 2, signal, seconds));
        }
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(3, 0, true)]
    [InlineData(20, 90, true)]
    [InlineData(2, 0, false)]
    [InlineData(21, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(0, double.NaN, false)]
    public void Signals_store_a_left_turn_time_and_an_offset(double left, double offset, bool allowed)
    {
        NodeId node = Node(0, 0);
        var signal = new TrafficSignal(20, left, offset);

        if (allowed)
        {
            _roads.SetSignal(node, signal);
            Assert.Equal(signal, _roads.SignalAt(node));
        }
        else
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _roads.SetSignal(node, signal));
        }
    }

    // A road east along y = 100, a cell edge: forward lanes are on its south side.
    [Fact]
    public void A_wide_road_keeps_buildings_clear_of_its_lanes_on_each_side()
    {
        _world.AddRoad(At(0, 100), At(200, 100), null, 2, 1);

        _world.AddBuilding(BuildingType.Residential, 5, 10);
        _world.AddBuilding(BuildingType.Residential, 5, 8);
        Assert.Throws<ArgumentException>(() => _world.AddBuilding(BuildingType.Residential, 5, 9));
    }

    [Fact]
    public void A_wide_road_cannot_be_built_past_a_building_it_would_reach()
    {
        _world.AddBuilding(BuildingType.Residential, 5, 11);
        NodeId west = At(0, 100), east = At(200, 100);

        Assert.Throws<ArgumentException>(() => _world.AddRoad(west, east, null, 1, 4));
        Assert.Empty(_world.Roads.Segments);
        _world.AddRoad(west, east, null, 4, 3);
    }

    [Fact]
    public void Widening_into_a_building_is_refused_and_widening_bumps_the_roads_version()
    {
        SegmentId road = Assert.Single(_world.AddRoad(At(0, 100), At(200, 100)).Segments).Id;
        BuildingId building = _world.AddBuilding(BuildingType.Residential, 5, 10).Id;
        long version = _world.RoadsVersion;

        Assert.Throws<InvalidOperationException>(() => _world.SetLanes(road, 1, 2));
        Assert.Equal(1, _world.Roads.GetSegment(road).LanesBackward);
        Assert.Equal(version, _world.RoadsVersion);

        _world.SetLanes(road, 2, 1);
        Assert.True(_world.RoadsVersion > version);

        _world.RemoveBuilding(building);
        _world.SetLanes(road, 2, 2);
    }

    [Fact]
    public void The_outside_of_a_bend_is_kept_clear_too()
    {
        _world.AddRoad(At(0, 100), At(100, 200), new PolylineShape([new Point3(100, 100, 0)]), 2, 2);

        Assert.Throws<ArgumentException>(() => _world.AddBuilding(BuildingType.Residential, 10, 9));
    }

    [Fact]
    public void A_wide_bridge_can_pass_beside_a_building_until_the_ground_comes_up_to_it()
    {
        SegmentId road = Assert.Single(_world.AddRoad(At(0, 100, 5), At(200, 100, 5), null, 4).Segments).Id;
        _world.AddBuilding(BuildingType.Residential, 5, 8);

        Assert.Throws<InvalidOperationException>(
            () => _world.SetCornerElevations(Enumerable.Range(0, 31).Select(i => (i, 10, 5.0))));

        Assert.Equal(0, _world.Land.GetCornerElevation(5, 10));
        Assert.Contains(_world.StretchesOf(road), stretch => stretch.Level == RoadLevel.Bridge);
    }

    [Fact]
    public void Agents_are_in_lane_0()
    {
        var simulation = new Simulation(_world);
        NodeId a = At(0, 100), b = At(200, 100);
        _world.AddRoad(a, b, null, 3);
        Agent agent = simulation.AddAgent(AgentKind.Vehicle, a);
        simulation.SendAgent(agent, b);
        simulation.Step();

        Assert.Equal(0, agent.Lane);
    }
}
