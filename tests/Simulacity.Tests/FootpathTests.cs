using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Renderer.Console;
using Simulacity.Renderer.Geometry;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Footpaths and pavements (decision 0049): what they are, and that vehicles take no notice of footpaths.</summary>
public class FootpathTests : InterpreterTest
{
    public FootpathTests()
        : base(40, 40)
    {
    }

    private Task<CommandResult> RunAsync(string line) => _interpreter.ExecuteAsync(line);

    [Fact]
    public async Task A_footpath_across_a_road_makes_no_junction_and_no_way_for_vehicles()
    {
        await RunAllAsync("road 0,100 200,100", "footpath 100,0 100,200");

        RoadNetwork roads = World.Roads;
        RoadNode middle = roads.Nodes.Single(node => node.Position is { X: 100, Y: 100 });
        Assert.Equal(4, roads.SegmentsAt(middle.Id).Count);
        Assert.Equal(2, roads.SegmentsAt(middle.Id, TravelModes.Car).Count);
        Assert.Equal(4, roads.SegmentsAt(middle.Id, TravelModes.Foot).Count);
        Assert.Null(Junction.At(roads, middle.Id));

        RoadNode south = roads.Nodes.Single(node => node.Position is { X: 100, Y: 0 });
        RoadNode west = roads.Nodes.Single(node => node.Position is { X: 0, Y: 100 });
        Assert.Null(Router.FindRoute(roads, west.Id, south.Id));
        Assert.NotNull(Router.FindRoute(roads, west.Id, roads.Nodes.Single(node => node.Position is { X: 200, Y: 100 }).Id));
    }

    [Fact]
    public async Task A_vehicle_keeps_to_the_road_where_a_footpath_is_a_short_cut()
    {
        await RunAllAsync("road 0,0 0,200", "road 0,200 100,200", "road 100,200 100,0", "footpath 0,0 100,0", "agent vehicle 0,0", "send a1 100,0");

        Assert.Equal(500, Simulation.Agents[0].Route!.TotalLength, 6);
    }

    [Fact]
    public async Task A_vehicle_cannot_be_sent_down_a_footpath()
    {
        await RunAllAsync("road 0,0 100,0", "footpath 100,0 100,100", "agent vehicle 0,0");

        CommandResult result = await RunAsync("send a1 100,100");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Splitting_keeps_the_kind_and_the_pavements()
    {
        await RunAllAsync("road 0,100 200,100 pavements=left", "footpath 50,0 50,200", "road 150,0 150,200 pavements=right");

        RoadSegment[] segments = [.. World.Roads.Segments];
        Assert.Equal(7, segments.Length);
        Assert.Equal(2, segments.Count(segment => segment.Kind == RoadKind.Footpath && segment.Pavements == Pavements.None));
        Assert.Equal(3, segments.Count(segment => segment.Kind == RoadKind.Road && segment.Pavements == Pavements.Left));
        Assert.Equal(2, segments.Count(segment => segment.Pavements == Pavements.Right));
    }

    [Fact]
    public async Task A_footpath_cannot_run_through_a_building_and_is_no_way_in_for_vehicles()
    {
        await RunAllAsync("building residential 5 5");

        Assert.False((await RunAsync("footpath 0,55 100,55")).Succeeded);

        await RunAllAsync("footpath 0,50 100,50");
        Assert.Null(World.AccessPointOf(new BuildingId(1), 100));
        Assert.Null(World.AccessNodeOf(new BuildingId(1), 100));
    }

    [Theory]
    [InlineData("limit s1 30")]
    [InlineData("lanes s1 2")]
    [InlineData("turnlanes s1 n2 l")]
    [InlineData("pavements s1 none")]
    public async Task A_footpath_has_no_limit_lanes_or_pavements(string command)
    {
        await RunAllAsync("footpath 0,0 100,0");

        CommandResult result = await RunAsync(command);

        Assert.False(result.Succeeded);
        Assert.Contains("footpath", result.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footpath 0,0 100,0 limit=30")]
    [InlineData("footpath 0,0 100,0 pavements=none")]
    [InlineData("road 0,0 100,0 pavements=middle")]
    [InlineData("road 0,0 100,0 pavements=none pavements=left")]
    [InlineData("pavements s9 none")]
    public async Task Bad_commands_change_nothing(string command)
    {
        Assert.False((await RunAsync(command)).Succeeded);
        Assert.Empty(World.Roads.Segments);
        Assert.Empty(World.Roads.Nodes);
    }

    [Fact]
    public async Task The_commands_say_what_they_did_and_roads_lists_it()
    {
        await RunAllAsync("road 0,0 100,0 pavements=none", "footpath 0,0 0,50");

        Assert.Equal("Set the pavements of road s1 to left.", (await RunAsync("pavements s1 left")).Output);
        string list = (await RunAsync("roads")).Output;

        Assert.Contains("s1 from n1 to n2, 100 m, pavements left", list, StringComparison.Ordinal);
        Assert.Contains("s2 from n1 to n3, 50 m, footpath", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_snapshot_and_both_renderers_tell_them_apart()
    {
        await RunAllAsync("road 0,50 100,50 pavements=left", "footpath 50,0 50,100");

        SimulationSnapshot snapshot = SnapshotBuilder.From(Simulation);
        RoadSegmentSnapshot path = snapshot.Roads.Segments.First(segment => segment.Kind == RoadKindSnapshot.Footpath);
        Assert.Equal(PavementsSnapshot.None, path.Pavements);
        Assert.Empty(path.ArrowsForward);
        Assert.All(
            snapshot.Roads.Segments.Where(segment => segment.Kind == RoadKindSnapshot.Road),
            segment => Assert.Equal(PavementsSnapshot.Left, segment.Pavements));

        IReadOnlyList<string> map = MapView.Draw(snapshot, 40, 20);
        Assert.Contains(map, row => row.Contains(MapView.Footpath));

        var layout = new RoadLayout(snapshot.Roads);
        RoadJunction middle = layout.Junctions.Single(junction => junction.Position is { X: 50, Y: 50 });
        Assert.Equal(2, middle.Arms.Count);
        Assert.Empty(layout.Portals);

        // The path stops at the road's edge.
        Assert.True(layout.Setback(path.Id, atStart: false) > RoadDimensions.HalfWidth
            || layout.Setback(path.Id, atStart: true) > RoadDimensions.HalfWidth);
    }
}
