using Simulacity.Core;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Roads reach only a little way off the map (decision 0075).</summary>
public class OffMapRoadTests : InterpreterTest
{
    // The map is 400 m by 300 m, so roads can be from -1000 to 1400 east and to 1300 north.
    public OffMapRoadTests()
        : base(40, 30)
    {
    }

    [Theory]
    [InlineData("road 0,0,0 1000000,0,0")]
    [InlineData("road 20,100 380,100 200,9000000,0")]
    [InlineData("road 20,100 1401,100,0")]
    [InlineData("footpath -1001,100,0 100,100")]
    [InlineData("rail 20,100 100,1301,0")]
    [InlineData("tramway 20,100 100,100,10001")]
    [InlineData("node 5000 5 0")]
    public async Task A_point_far_off_the_map_is_refused_saying_how_far_it_can_be(string command)
    {
        CommandResult result = await _interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded);
        Assert.Contains("too far off the map", result.Output);
        Assert.Contains("1000 m beyond", result.Output);
        Assert.Empty(World.Roads.Nodes);
        Assert.Empty(World.Roads.Segments);
    }

    [Fact]
    public async Task A_road_can_leave_the_map_as_far_as_the_margin()
    {
        await RunAllAsync("road -1000,100,0 1400,100,0", "node 0 1300 0");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_position_that_is_not_a_number_is_refused(double value)
    {
        var world = new World(new LandGrid(40, 30, 10));

        Assert.Throws<ArgumentException>(() => world.AddNode(new Point3(value, 0, 0)));
        Assert.Throws<ArgumentException>(() => world.AddNode(new Point3(0, 0, value)));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(-1)]
    [InlineData(1000)]
    public void A_stop_is_not_added_off_its_road(double offset)
    {
        var world = new World(new LandGrid(40, 30, 10));
        RoadAddition road = world.AddRoad(world.AddNode(new Point3(20, 100, 0)).Id, world.AddNode(new Point3(380, 100, 0)).Id);

        Assert.Throws<ArgumentException>(
            () => world.AddStop("A", new RoadPoint(road.Segments[0].Id, offset), forward: true, TransitMode.Bus));
    }

    [Fact]
    public void A_map_with_a_road_far_off_it_is_not_loaded()
    {
        var map = new MapData(
            LandData.Flat(40, 30, 10), [new NodeData(new Point3(0, 0, 0)), new NodeData(new Point3(1_000_000, 0, 0))],
            [new SegmentData(0, 1, [])]);

        ArgumentException refused = Assert.Throws<ArgumentException>(() => World.Load(map, out _));

        Assert.Contains("too far off the map", refused.Message);
    }
}
