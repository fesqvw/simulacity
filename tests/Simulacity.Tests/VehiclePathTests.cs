using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Renderer.Geometry;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Renderers draw a vehicle along its lanes and round turns, from any one snapshot (decision 0070).</summary>
public class VehiclePathTests
{
    private static readonly LandSnapshot Land = new(1, 1, 1000, [LandKind.Ground], new double[4]);

    // Road 1 comes east into node 2 at (100, 100); road 2 goes south from it.
    private static readonly LaneNetwork Network = new(
        new RoadsSnapshot(
            [new(1, new(0, 100, 0)), new(2, new(100, 100, 0)), new(3, new(100, 0, 0))],
            [Road(1, 1, 2, new(0, 100, 0), new(100, 100, 0)), Road(2, 2, 3, new(100, 100, 0), new(100, 0, 0))]),
        new TerrainSurface(Land));

    private static RoadSegmentSnapshot Road(int id, int start, int end, Position a, Position b) =>
        new(id, start, end, [a, b], [new(RoadLevelKind.Ground, [a, b])]);

    [Fact]
    public void One_just_past_a_right_turn_still_has_its_back_on_the_way_in()
    {
        var road = new RoadLocationSnapshot(2, true, 2) { Previous = new RoadLegSnapshot(1, true) };

        VehiclePath way = VehiclePath.Of(Network, road)!;
        Position front = way.Behind(0).Position, back = way.Behind(4.5).Position;

        // Its front is in the lane going south, which is west of the middle; its back has yet to get there.
        Assert.Equal(100 - RoadDimensions.LaneCentre(0), front.X, 1);
        Assert.True(back.X < front.X - 1.5 && back.Y < 100, $"back at {back.X:F1}, {back.Y:F1}");
        Assert.InRange(Math.Sqrt(Math.Pow(front.X - back.X, 2) + Math.Pow(front.Y - back.Y, 2)), 3.5, 4.5 + 1e-6);
    }

    [Theory]
    [InlineData(2, 4.185)] // In the turn, which is shorter than the road: 93 % of its length.
    [InlineData(60, 4.5)] // Well past it.
    public void It_is_drawn_a_little_shorter_round_a_right_turn(double along, double expected)
    {
        var road = new RoadLocationSnapshot(2, true, along) { Previous = new RoadLegSnapshot(1, true) };
        VehiclePath way = VehiclePath.Of(Network, road)!;

        // Its length along the way drawn, from short pieces of it.
        double length = 0;
        for (int i = 1; i <= 90; i++)
        {
            Position a = way.Behind((i - 1) * 0.05).Position, b = way.Behind(i * 0.05).Position;
            length += Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        }

        Assert.Equal(expected, length, 1);
    }

    [Fact]
    public void A_car_is_drawn_smaller_than_the_room_it_takes()
    {
        Assert.Equal(AgentModels.VehicleLength, AgentModels.CarLength(AgentOptions.DefaultVehicleLength), 6);
        foreach (MeshData mesh in (MeshData[])[AgentModels.CarPaint(), AgentModels.CarTrim(), AgentModels.CarLamps()])
        {
            Assert.All(mesh.Positions, p => Assert.InRange(p.X, -AgentModels.VehicleLength - 0.05, 0.05));
            Assert.All(mesh.Positions, p => Assert.InRange(Math.Abs(p.Z), 0, (AgentModels.VehicleWidth / 2) + 0.05));
        }
    }

    [Fact]
    public void Without_the_way_it_came_by_it_lies_straight_along_its_lane()
    {
        VehiclePath way = VehiclePath.Of(Network, new RoadLocationSnapshot(2, true, 2))!;

        Position back = way.Behind(4.5).Position;

        Assert.Equal(100 - RoadDimensions.LaneCentre(0), back.X, 6);
        Assert.Equal(102.5, back.Y, 6);
    }

    [Fact]
    public void A_snapshot_says_what_a_vehicle_came_by_until_it_stops_even_if_sent_elsewhere()
    {
        var world = new World(new LandGrid(60, 60, 10));
        NodeId Node(double x, double y) => world.Roads.AddNode(new Point3(x, y, 0)).Id;
        NodeId west = Node(100, 300), middle = Node(200, 300), south = Node(200, 100), east = Node(400, 300);
        world.AddRoad(west, middle);
        world.AddRoad(middle, south);
        world.AddRoad(middle, east);
        var simulation = new Simulation(world, new AgentTechnique());
        Agent agent = simulation.AddAgent(AgentKind.Vehicle, west);
        simulation.SendAgent(agent, south);
        RoadLocationSnapshot Location() => SnapshotBuilder.From(simulation).Agents.Single().OnRoad!;

        Assert.Null(Location().Previous);
        while (agent.StepIndex == 0)
        {
            simulation.Step();
        }

        RoadLegSnapshot came = Location().Previous!;
        Assert.Equal((world.Roads.SegmentsAt(west).Single().Value, true), (came.Segment, came.Forward));
        simulation.SendAgent(agent, east); // A new route, which begins with the road it is on.
        Assert.Equal(came, Location().Previous);

        while (agent.State == AgentState.Travelling)
        {
            simulation.Step();
        }

        simulation.SendAgent(agent, west);
        Assert.Null(Location().Previous);
    }
}
