using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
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
}
