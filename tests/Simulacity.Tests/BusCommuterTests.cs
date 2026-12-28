using Simulacity.Core.Agents;
using Simulacity.Core.Demand;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Commuters who choose between car, walking and the bus (decision 0050).</summary>
public class BusCommuterTests : InterpreterTest
{
    // A street 1.4 km long with homes at its west end and works at its east end.
    public BusCommuterTests()
        : base(150, 20, technique: new AgentTechnique())
    {
    }

    private async Task<CommuterSystem> CityAsync(CommuterOptions options, params string[] lines)
    {
        await RunAllAsync(
            "road 20,100 1420,100", "building residential 8 11", "building commercial 132 11", "building commercial 134 11");
        await RunAllAsync(lines);
        return Simulation.EnableCommuters(options);
    }

    private static readonly string[] Line =
        ["stop West 100,97 both", "stop East 1330,97 both", "line bus 1 West East return every=200"];

    [Theory]
    [InlineData(200, 1000, true, 150, TravelModes.Bus)]
    [InlineData(200, 1000, true, 400, TravelModes.Car)] // A tie with the car.
    [InlineData(1000, 700, true, 501, TravelModes.Foot)]
    [InlineData(100, 2800, false, 600, TravelModes.Bus)]
    [InlineData(100, 2800, false, double.PositiveInfinity, TravelModes.Foot)]
    public void The_cheapest_of_the_three_is_chosen(
        double drive, double walk, bool hasCar, double bus, TravelModes expected) =>
        Assert.Equal(expected, ModeChoice.Choose(drive, walk, hasCar, new CommuterOptions(), bus));

    [Fact]
    public async Task Those_without_a_car_take_the_bus_to_work_and_home()
    {
        CommuterSystem commuters = await CityAsync(new CommuterOptions { CarOwnership = 0 }, Line);

        Assert.Equal((2, 2, 0, 0), (commuters.Statistics.Commuters, commuters.Statistics.Ride, commuters.Statistics.Walk, commuters.Statistics.Drive));
        var rode = new HashSet<(AgentId, CommuterLeg)>();
        var work = new HashSet<CommuterId>();
        for (int tick = 0; tick < 7200; tick++)
        {
            Simulation.Step();
            foreach (Commuter commuter in commuters.Commuters)
            {
                if (commuter.Agent is { RidingIn: not null } agent)
                {
                    Assert.Equal(commuter.Residents, agent.Size);
                    rode.Add((agent.Id, commuter.Leg));
                }

                if (commuter.Leg == CommuterLeg.AtWork)
                {
                    work.Add(commuter.Id);
                }
            }
        }

        Assert.Equal(2, work.Count);
        Assert.Equal(2, rode.Count(ride => ride.Item2 == CommuterLeg.ToWork));
        Assert.Equal(2, rode.Count(ride => ride.Item2 == CommuterLeg.ToHome));
        Assert.Equal(2, commuters.Statistics.AtHome);
        Assert.Equal(40, Simulation.Transit!.CarriedOn(World.Transit.Lines.First().Id));
        Assert.Contains("take the bus", (await RunAllAsync("commuters")).Output);
    }

    [Fact]
    public async Task A_line_added_later_is_taken_and_removing_it_sends_them_on_foot()
    {
        CommuterSystem commuters = await CityAsync(new CommuterOptions { CarOwnership = 0 });
        Assert.Equal(2, commuters.Statistics.Walk);

        await RunAllAsync([.. Line, "step 1"]);
        Assert.Equal(2, commuters.Statistics.Ride);

        await RunAllAsync("remove-line 1", "step 1");
        Assert.Equal(2, commuters.Statistics.Walk);
    }

    [Fact]
    public async Task A_line_with_no_way_back_is_not_chosen()
    {
        CommuterSystem commuters = await CityAsync(
            new CommuterOptions { CarOwnership = 0 }, "stop West 100,97", "stop East 1330,97",
            "line bus 1 West East every=200");

        Assert.Equal(2, commuters.Statistics.Walk);
    }

    [Fact]
    public async Task With_no_other_way_than_the_car_everyone_has_one()
    {
        CommuterSystem commuters = await CityAsync(new CommuterOptions { Modes = TravelModes.Car, CarOwnership = 0 }, Line);

        Assert.Equal(2, commuters.Statistics.Drive);
    }

    [Fact]
    public async Task Switching_commuters_off_takes_the_riders_off_the_buses()
    {
        CommuterSystem commuters = await CityAsync(new CommuterOptions { CarOwnership = 0 }, Line);
        for (int tick = 0; tick < 2000 && !commuters.Commuters.Any(c => c.Agent?.RidingIn is not null); tick++)
        {
            Simulation.Step();
        }

        await RunAllAsync("commuters off");

        Assert.Empty(Simulation.Transit!.Passengers);
        Assert.All(Simulation.Agents, agent => Assert.Equal((AgentKind.Bus, 0), (agent.Kind, agent.Load)));
    }
}
