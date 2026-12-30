using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Faults found in a review of the world: its roads, stops, level crossings and saved maps.</summary>
public class WorldReviewTests : InterpreterTest
{
    public WorldReviewTests()
        : base(200, 80, technique: new AgentTechnique())
    {
    }

    [Fact]
    public async Task A_stop_that_loses_its_pavement_does_not_stop_people_being_sent()
    {
        await RunAllAsync(
            "road 20,400 500,400", "road 500,400 1500,400", "road 1500,400 1980,400",
            "stop A 100,397", "stop B 1000,397", "stop C 1800,397", "line bus 1 A B C every=60",
            "pavements s2 none", "agent person n1");

        await RunAllAsync("send a1 n4", "step 100");
    }

    [Theory]
    [InlineData("road 20,400 1980,400 lanes=101")]
    [InlineData("road 20,400 1980,400 lanes=1/300")]
    [InlineData("road 20,400 1980,400|lanes s1 300")]
    public async Task No_road_has_more_lanes_than_a_saved_map_holds(string commands)
    {
        string[] all = commands.Split('|');
        await RunAllAsync(all[..^1]);

        CommandResult result = await _interpreter.ExecuteAsync(all[^1]);

        Assert.False(result.Succeeded, result.Output);
        Assert.Contains("up to 100", result.Output);
        Assert.All(World.Roads.Segments, segment => Assert.Equal(1, segment.LanesForward));
    }

    [Fact]
    public void The_world_refuses_more_lanes_than_that_too()
    {
        NodeId a = World.Roads.AddNode(new Point3(20, 400, 0)).Id, b = World.Roads.AddNode(new Point3(900, 400, 0)).Id;

        Assert.Throws<ArgumentOutOfRangeException>(() => World.AddRoad(a, b, lanesForward: 300));
        Assert.Empty(World.Roads.Segments);
        SegmentId road = World.AddRoad(a, b, lanesForward: RoadSegment.MaxLanes).Segments[0].Id;
        Assert.Throws<ArgumentOutOfRangeException>(() => World.SetLanes(road, 1, RoadSegment.MaxLanes + 1));
        Assert.Equal(1, World.Roads.GetSegment(road).LanesBackward);
    }

    [Fact]
    public async Task A_saved_level_crossing_loads_without_a_warning()
    {
        await RunAllAsync(
            "road 20,400 1980,400 tram", "rail 1000,30 1000,770", "footpath 900,500 1100,500");

        World.Load(World.Export(), out IReadOnlyList<MapIssue> warnings);

        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData(1000, 400)] // Too near the end of the road.
    [InlineData(1980, 660)] // Too shallow an angle.
    public void A_loaded_crossing_that_could_not_be_built_is_still_reported(double east, double north)
    {
        SegmentData road = new(0, 1, []), rail = new(2, 3, []) { Kind = RoadKind.Rail };
        NodeData[] nodes =
        [
            new(new Point3(20, 400, 0)), new(new Point3(east, north, 0)),
            new(new Point3(north > 400 ? 20 : 990, 100, 0)),
            new(new Point3(north > 400 ? 1980 : 990, north > 400 ? 960 : 700, 0)),
        ];

        World.Load(new MapData(LandData.Flat(200, 100, 10), nodes, [road, rail]), out IReadOnlyList<MapIssue> warnings);

        Assert.Equal(MapIssueKind.CrossingWithoutJunction, Assert.Single(warnings).Kind);
    }

    [Fact]
    public async Task A_crossing_does_not_split_tram_track_too_near_a_level_crossing()
    {
        await RunAllAsync("road 20,400 1980,400 tram", "rail 1000,30 1000,770");

        CommandResult result = await _interpreter.ExecuteAsync("crossing 1050,400");

        Assert.False(result.Succeeded, result.Output);
        Assert.Contains("70 m of a level crossing", result.Output);
        Assert.Equal(2, World.Roads.Segments.Count);
    }

    [Fact]
    public void A_railway_with_a_point_given_twice_is_as_straight_as_without_it()
    {
        NodeId[] nodes = [.. new double[] { 100, 400, 700 }.Select(y => World.Roads.AddNode(new Point3(100, y, 0)).Id)];
        PolylineShape twice = new([new Point3(100, 400, 0)]);

        SegmentId south = World.AddRoad(nodes[0], nodes[1], twice, kind: RoadKind.Rail).Segments[0].Id;
        SegmentId north = World.AddRoad(nodes[1], nodes[2], twice, kind: RoadKind.Rail).Segments[0].Id;

        Assert.NotNull(RailRouting.Find(World.Roads, south, true, 10, north, true, 10));
        Assert.NotNull(RailRouting.Find(World.Roads, north, false, 10, south, false, 10));
    }

    [Theory]
    [InlineData(TransitMode.Tram, "1", "2")] // Trams on bus stops.
    [InlineData(TransitMode.Bus, "1", "1")] // Two lines of one name, only one of which could be removed.
    public void A_map_with_lines_no_command_could_make_is_refused(TransitMode mode, string first, string second)
    {
        StopData Stop(string name, double offset) => new(name, 0, offset, false, true, TransitMode.Bus);
        MapData map = new(
            LandData.Flat(100, 100, 10), [new(new Point3(10, 500, 0)), new(new Point3(900, 500, 0))], [new(0, 1, [])])
        {
            Stops = [Stop("A", 100), Stop("B", 600)],
            Lines = [new(first, mode, [[0, 1]], 60, 10), new(second, mode, [[0, 1]], 60, 10)],
        };

        Assert.Throws<ArgumentException>(() => World.Load(map, out _));
    }

    [Fact]
    public void A_saved_map_cannot_grow_without_limit_inside_one_item()
    {
        // A gzipped file of a few kilobytes can hold millions of zeros, so each inner list is bounded too.
        LandData land = LandData.Flat(2, 2, 10);
        MapData[] maps =
        [
            new(land, [], []) { Lines = [new("1", TransitMode.Bus, [[0], [0], [0]], 60, 10)] },
            new(land, [], []) { TurnArrows = [new(0, true, new TurnArrows[RoadSegment.MaxLanes + 1])] },
            new(land, [], []) { Lines = [new("1", TransitMode.Bus, [new int[1_500_000], new int[600_000]], 60, 10)] },
        ];

        foreach (MapData map in maps)
        {
            MemoryStream stream = new();
            MapFile.Write(stream, map);
            stream.Position = 0;
            Assert.Throws<InvalidDataException>(() => MapFile.Read(stream));
        }
    }
}
