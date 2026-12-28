using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Renderer.Console;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Vehicles of different lengths (decision 0050): a bus is longer than a car.</summary>
public class VehicleLengthTests
{
    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly NodeId[] _n;

    public VehicleLengthTests()
    {
        _n = [.. Enumerable.Range(0, 4).Select(i => _world.Roads.AddNode(new Point3(i * 100, 100, 0)).Id)];
        for (int i = 0; i < 3; i++)
        {
            _world.AddRoad(_n[i], _n[i + 1]);
        }
    }

    private Agent Send(AgentTechnique technique, AgentKind kind, double speed, double at)
    {
        Agent agent = technique.AddAgent(_world, kind, _n[0], speed);
        Assert.True(technique.Send(_world, agent, _n[3]));
        agent.DistanceOnStep = at;
        technique.Step(_world, 0);
        return agent;
    }

    [Theory]
    [InlineData(AgentKind.Bus, AgentKind.Vehicle, 14)]
    [InlineData(AgentKind.Vehicle, AgentKind.Bus, 6.5)]
    [InlineData(AgentKind.Bus, AgentKind.Bus, 14)]
    public void The_one_behind_stops_the_leaders_length_and_the_gap_back(AgentKind first, AgentKind second, double gap)
    {
        AgentTechnique technique = Instant.Technique();
        Agent leader = Send(technique, first, speed: 0, at: 60);
        Agent follower = Send(technique, second, speed: 14, at: 0);

        for (int i = 0; i < 10; i++)
        {
            technique.Step(_world, 1);
        }

        Assert.Equal(gap, leader.DistanceOnStep - follower.DistanceOnStep, 6);
    }

    [Fact]
    public void A_bus_is_twelve_metres_long_and_slower_than_a_car()
    {
        AgentTechnique technique = new();
        Agent bus = technique.AddAgent(_world, AgentKind.Bus, _n[0]);

        Assert.Equal(12, bus.Length);
        Assert.True(bus.IsVehicle);
        Assert.Equal(Agent.DefaultBusTopSpeed, bus.TopSpeed);
    }

    [Fact]
    public void A_snapshot_says_which_are_buses_and_how_long_and_the_map_draws_them_as_b()
    {
        var simulation = new Simulation(_world);
        simulation.AddAgent(AgentKind.Bus, _n[1]);
        simulation.AddAgent(AgentKind.Vehicle, _n[2]);

        SimulationSnapshot snapshot = SnapshotBuilder.From(simulation);

        Assert.Equal((AgentSnapshotKind.Bus, 12.0), (snapshot.Agents[0].Kind, snapshot.Agents[0].Length));
        Assert.Equal((AgentSnapshotKind.Vehicle, 0.0), (snapshot.Agents[1].Kind, snapshot.Agents[1].Length));
        string map = string.Concat(MapView.Draw(snapshot, 200, 200));
        Assert.Contains(MapView.Bus, map);
    }
}
