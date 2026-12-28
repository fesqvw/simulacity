using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Agents obey the speed limits and vehicles route by travel time (decisions 0021 and 0022).</summary>
public class AgentSpeedLimitTests
{
    private static (Simulation Simulation, NodeId A, NodeId B) StraightRoad(double? limitKmh)
    {
        var world = new World(new LandGrid(20, 20, 10));
        RoadNode a = world.Roads.AddNode(new Point3(10, 10, 0));
        RoadNode b = world.Roads.AddNode(new Point3(150, 10, 0));
        RoadSegment segment = world.AddRoad(a.Id, b.Id).Segments.Single();
        if (limitKmh is { } kmh)
        {
            world.Roads.SetSpeedLimit(segment.Id, SpeedLimits.FromKilometresPerHour(kmh));
        }

        return (Instant.Simulation(world), a.Id, b.Id);
    }

    [Fact]
    public void A_vehicle_is_held_to_the_limit_on_the_segment()
    {
        (Simulation simulation, NodeId a, NodeId b) = StraightRoad(limitKmh: 18); // 5 m/s.
        Agent vehicle = simulation.AddAgent(AgentKind.Vehicle, a);
        Assert.True(simulation.SendAgent(vehicle, b));

        for (int i = 0; i < 10; i++)
        {
            simulation.Step();
        }

        Assert.Equal(60, vehicle.Position.X, 3); // 10 m start + 10 s at 5 m/s.
        Assert.Equal(5, vehicle.CurrentSpeed, 6);
    }

    [Fact]
    public void A_vehicle_without_a_limit_goes_at_its_own_speed()
    {
        (Simulation simulation, NodeId a, NodeId b) = StraightRoad(limitKmh: null);
        Agent vehicle = simulation.AddAgent(AgentKind.Vehicle, a);
        simulation.SendAgent(vehicle, b);

        simulation.Step();

        Assert.Equal(Agent.DefaultVehicleSpeed, vehicle.CurrentSpeed, 6);
    }

    [Theory]
    [InlineData(120, 120)]
    [InlineData(200, 130)] // No faster than its top speed.
    public void A_limit_above_50_speeds_a_vehicle_up_to_its_top_speed(double limitKmh, double expectedKmh)
    {
        (Simulation simulation, NodeId a, NodeId b) = StraightRoad(limitKmh);
        Agent vehicle = simulation.AddAgent(AgentKind.Vehicle, a);
        simulation.SendAgent(vehicle, b);

        simulation.Step();

        Assert.Equal(SpeedLimits.FromKilometresPerHour(expectedKmh), vehicle.CurrentSpeed, 6);
    }

    [Fact]
    public void A_vehicle_given_a_speed_goes_no_faster_whatever_the_limit()
    {
        (Simulation simulation, NodeId a, NodeId b) = StraightRoad(limitKmh: 120);
        Agent vehicle = simulation.AddAgent(AgentKind.Vehicle, a);
        vehicle.Speed = 10;
        simulation.SendAgent(vehicle, b);

        simulation.Step();

        Assert.Equal(10, vehicle.CurrentSpeed, 6);
    }

    [Fact]
    public void A_person_ignores_the_limit()
    {
        (Simulation simulation, NodeId a, NodeId b) = StraightRoad(limitKmh: 1);
        Agent person = simulation.AddAgent(AgentKind.Person, a);
        simulation.SendAgent(person, b);

        simulation.Step();

        Assert.Equal(Agent.DefaultPersonSpeed, person.CurrentSpeed, 6);
    }

    [Fact]
    public void A_vehicle_takes_the_quicker_longer_road_and_a_person_the_shorter_one()
    {
        // Direct: 140 m at 10 km/h. Around: 2 x 100 m = about 200 m at no limit.
        var world = new World(new LandGrid(30, 30, 10));
        RoadNode a = world.Roads.AddNode(new Point3(10, 10, 0));
        RoadNode b = world.Roads.AddNode(new Point3(150, 10, 0));
        RoadNode top = world.Roads.AddNode(new Point3(80, 80, 0));
        RoadSegment direct = world.AddRoad(a.Id, b.Id).Segments.Single();
        world.Roads.SetSpeedLimit(direct.Id, SpeedLimits.FromKilometresPerHour(10));
        world.AddRoad(a.Id, top.Id);
        world.AddRoad(top.Id, b.Id);
        var simulation = Instant.Simulation(world);
        Agent vehicle = simulation.AddAgent(AgentKind.Vehicle, a.Id);
        Agent person = simulation.AddAgent(AgentKind.Person, a.Id);

        simulation.SendAgent(vehicle, b.Id);
        simulation.SendAgent(person, b.Id);

        Assert.Equal(2, vehicle.Route!.Steps.Count);
        // Some way under the 200 m round by the other road.
        Assert.True(person.Walk!.TotalLength < 145, $"{person.Walk.TotalLength} m");
    }
}
