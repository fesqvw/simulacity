using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Demand;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Commuters walk short trips (decision 0049).</summary>
public class WalkingCommuterTests
{
    private readonly World _world = new(new LandGrid(200, 20, 10));

    private static readonly CommuterOptions Defaults = new() { DepartureSpreadHours = 0 };

    // A road with a home at one end and a shop the given number of cells along it.
    private (Simulation Simulation, CommuterSystem Commuters) Street(
        int cells, CommuterOptions options, Pavements pavements = Pavements.Both)
    {
        NodeId west = _world.Roads.AddNode(new Point3(0, 100, 0)).Id;
        NodeId east = _world.Roads.AddNode(new Point3(1900, 100, 0)).Id;
        _world.AddRoad(west, east, pavements: pavements);
        _world.AddBuilding(BuildingType.Residential, 2, 11);
        _world.AddBuilding(BuildingType.Commercial, 2 + cells, 11);
        var simulation = new Simulation(_world);
        return (simulation, simulation.EnableCommuters(options));
    }

    [Fact]
    public void The_day_is_two_hours_long_and_starts_at_a_quarter_to_seven()
    {
        var options = new CommuterOptions();

        Assert.Equal((7200, 6.75, TravelModes.Foot | TravelModes.Car | TravelModes.Bus), (options.DayLengthSeconds, options.StartHour, options.Modes));
        Assert.Equal(0.7, options.CarOwnership);
    }

    [Theory]
    [InlineData(10, TravelModes.Foot)]
    [InlineData(100, TravelModes.Car)]
    public void A_short_commute_is_walked_and_a_long_one_driven(int cells, TravelModes expected)
    {
        (Simulation simulation, CommuterSystem commuters) = Street(cells, Defaults);

        Assert.All(commuters.Commuters, commuter => Assert.Equal(expected, commuter.Mode));
        Assert.Equal(expected == TravelModes.Foot ? (1, 0) : (0, 1), (commuters.Statistics.Walk, commuters.Statistics.Drive));
        bool seen = false;
        for (int tick = 0; tick < 7200; tick++)
        {
            simulation.Step();
            seen |= simulation.Agents.Count > 0;
            Assert.All(simulation.Agents, agent =>
                Assert.Equal(expected == TravelModes.Foot ? AgentKind.Person : AgentKind.Vehicle, agent.Kind));
        }

        Assert.True(seen);
        Assert.All(commuters.Commuters, commuter => Assert.Equal(CommuterLeg.AtHome, commuter.Leg));
    }

    [Fact]
    public void Without_pavements_even_a_short_commute_is_driven()
    {
        (_, CommuterSystem commuters) = Street(10, Defaults, Pavements.None);

        Assert.All(commuters.Commuters, commuter => Assert.Equal(TravelModes.Car, commuter.Mode));
    }

    [Fact]
    public void Those_without_a_car_walk_however_far_it_is()
    {
        (_, CommuterSystem commuters) = Street(150, Defaults with { CarOwnership = 0 });

        Assert.All(commuters.Commuters, commuter => Assert.Equal(TravelModes.Foot, commuter.Mode));
    }

    [Fact]
    public void A_footpath_alone_gets_people_to_work()
    {
        NodeId west = _world.Roads.AddNode(new Point3(0, 100, 0)).Id;
        NodeId east = _world.Roads.AddNode(new Point3(300, 100, 0)).Id;
        _world.AddRoad(west, east, kind: RoadKind.Footpath);
        _world.AddBuilding(BuildingType.Residential, 2, 11);
        _world.AddBuilding(BuildingType.Commercial, 25, 11);
        var simulation = new Simulation(_world);
        CommuterSystem commuters = simulation.EnableCommuters(Defaults);

        for (int tick = 0; tick < 900; tick++)
        {
            simulation.Step();
        }

        Assert.NotEmpty(commuters.Commuters);
        Assert.All(commuters.Commuters, commuter => Assert.Equal((TravelModes.Foot, CommuterLeg.AtWork), (commuter.Mode, commuter.Leg)));
    }

    [Theory]
    [InlineData(100, 400, true, TravelModes.Foot)]
    [InlineData(100, 1000, true, TravelModes.Car)]
    [InlineData(1000, 1300, true, TravelModes.Car)] // Quicker on foot would need more than 1,200 m.
    [InlineData(1000, 1300, false, TravelModes.Foot)]
    [InlineData(80, 392, true, TravelModes.Car)] // A tie.
    [InlineData(double.PositiveInfinity, double.PositiveInfinity, true, TravelModes.None)]
    public void The_quicker_way_is_chosen(double driveSeconds, double walkDistance, bool hasCar, TravelModes expected) =>
        Assert.Equal(expected, ModeChoice.Choose(driveSeconds, walkDistance, hasCar, new CommuterOptions()));
}
