using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Land;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The commands that add, remove and list buildings (decision 0018).</summary>
public class BuildingCommandTests
{
    private readonly RecordingPublisher _publisher = new();
    private readonly CommandInterpreter _interpreter;

    public BuildingCommandTests() => _interpreter = new CommandInterpreter(new Simulation(new World(new LandGrid(10, 10, 10))), _publisher);

    private World World => _interpreter.Simulation.World;

    [Theory]
    [InlineData("building residential 2 3", BuildingType.Residential, "Added residential building b1 on cell (2, 3).")]
    [InlineData("BUILDING Commercial 2 3", BuildingType.Commercial, "Added commercial building b1 on cell (2, 3).")]
    [InlineData("building industrial 2 3", BuildingType.Industrial, "Added industrial building b1 on cell (2, 3).")]
    public async Task Building_adds_a_building_on_a_cell_and_publishes_it(string line, BuildingType type, string expected)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.True(result.Succeeded);
        Assert.Equal(expected, result.Output);
        Building building = Assert.Single(World.Buildings.All);
        Assert.Equal((type, 2, 3), (building.Type, building.X, building.Y));
        BuildingSnapshot sent = Assert.Single(Assert.Single(_publisher.Published).Buildings);
        Assert.Equal((1, 2, 3), (sent.Id, sent.X, sent.Y));
    }

    [Theory]
    [InlineData("building")]
    [InlineData("building residential")]
    [InlineData("building residential 1")]
    [InlineData("building residential 1 2 3")]
    [InlineData("building house 1 2")]
    [InlineData("building 1 1 2")]
    [InlineData("building residential a b")]
    public async Task Building_with_the_wrong_arguments_shows_its_usage(string line)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Usage: building", result.Output);
        Assert.Empty(World.Buildings.All);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Building_outside_the_map_is_refused()
    {
        CommandResult result = await _interpreter.ExecuteAsync("building residential 10 0");

        Assert.False(result.Succeeded);
        Assert.Contains("(9, 9)", result.Output);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Building_on_water_a_building_or_a_road_is_refused_with_the_reason()
    {
        await _interpreter.ExecuteAsync("land water 0 0");
        await _interpreter.ExecuteAsync("road 0,35 100,35");
        await _interpreter.ExecuteAsync("building commercial 5 5");
        int published = _publisher.Published.Count;

        CommandResult onWater = await _interpreter.ExecuteAsync("building residential 0 0");
        CommandResult onBuilding = await _interpreter.ExecuteAsync("building residential 5 5");
        CommandResult onRoad = await _interpreter.ExecuteAsync("building residential 4 3");

        Assert.All([onWater, onBuilding, onRoad], result => Assert.False(result.Succeeded));
        Assert.Contains("water", onWater.Output);
        Assert.Contains("b1", onBuilding.Output);
        Assert.Contains("runs through", onRoad.Output);
        Assert.Single(World.Buildings.All);
        Assert.Equal(published, _publisher.Published.Count);
    }

    [Fact]
    public async Task A_road_through_a_building_is_refused_by_the_road_command()
    {
        await _interpreter.ExecuteAsync("building industrial 4 3");

        CommandResult result = await _interpreter.ExecuteAsync("road 0,35 100,35");

        Assert.False(result.Succeeded);
        Assert.Contains("b1", result.Output);
        Assert.Empty(World.Roads.Segments);
        Assert.Empty(World.Roads.Nodes); // The nodes it added for its ends are taken back.
    }

    [Fact]
    public async Task Painting_water_under_a_building_is_refused_by_the_land_command()
    {
        await _interpreter.ExecuteAsync("building residential 4 3");

        CommandResult result = await _interpreter.ExecuteAsync("land water 0 0 9 9");

        Assert.False(result.Succeeded);
        Assert.Contains("b1", result.Output);
        Assert.Equal(LandType.Ground, World.Land[0, 0]);
    }

    [Fact]
    public async Task Remove_building_deletes_a_building_and_frees_its_cell()
    {
        await _interpreter.ExecuteAsync("building residential 4 3");

        CommandResult removed = await _interpreter.ExecuteAsync("remove-building b1");
        CommandResult missing = await _interpreter.ExecuteAsync("remove-building b1");
        CommandResult again = await _interpreter.ExecuteAsync("building commercial 4 3");

        Assert.Equal("Removed building b1.", removed.Output);
        Assert.False(missing.Succeeded);
        Assert.Contains("There is no building b1", missing.Output);
        Assert.Equal("Added commercial building b2 on cell (4, 3).", again.Output);
        Assert.Equal(3, _publisher.Published.Count);
    }

    [Theory]
    [InlineData("remove-building")]
    [InlineData("remove-building b1 b2")]
    [InlineData("remove-building s1")]
    [InlineData("remove-building 0")]
    public async Task Remove_building_with_the_wrong_arguments_shows_its_usage(string line)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Usage: remove-building", result.Output);
    }

    [Fact]
    public async Task Buildings_lists_each_building_with_its_cell_and_capacity()
    {
        Assert.Contains("no buildings yet", (await _interpreter.ExecuteAsync("buildings")).Output);

        await _interpreter.ExecuteAsync("building residential 1 1");
        await _interpreter.ExecuteAsync("building commercial 2 1");
        await _interpreter.ExecuteAsync("building industrial 3 1");
        string output = (await _interpreter.ExecuteAsync("buildings")).Output;

        Assert.Contains("Buildings (3):", output);
        Assert.Contains("b1 residential on cell (1, 1), 20 residents", output);
        Assert.Contains("b2 commercial on cell (2, 1), 10 jobs", output);
        Assert.Contains("b3 industrial on cell (3, 1), 15 jobs", output);
        Assert.Equal(3, _publisher.Published.Count);
    }

    [Fact]
    public async Task A_new_map_has_no_buildings()
    {
        await _interpreter.ExecuteAsync("building residential 1 1");

        await _interpreter.ExecuteAsync("new 5 5");

        Assert.Empty(World.Buildings.All);
        Assert.Empty(_publisher.Published[^1].Buildings);
    }

    [Fact]
    public void The_help_lists_the_building_commands()
    {
        Assert.Contains("building <type> <x> <y>", CommandInterpreter.HelpText);
        Assert.Contains("remove-building", CommandInterpreter.HelpText);
        Assert.Contains("buildings ", CommandInterpreter.HelpText);
    }
}
