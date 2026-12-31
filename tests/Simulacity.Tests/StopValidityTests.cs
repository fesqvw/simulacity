using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Maps;
using Simulacity.Core.Transit;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Later edits that leave a stop where it couldn't be added suspend its lines (decision 0075).</summary>
public class StopValidityTests : InterpreterTest
{
    public StopValidityTests()
        : base(60, 40, technique: new AgentTechnique())
    {
    }

    private Task<CommandResult> BusLineAsync() => RunAllAsync(
        "road 20,100 500,100", "stop West 100,97", "stop East 400,97", "line bus 1 West East every=60");

    private string? Suspension => World.Transit.Check(Assert.Single(World.Transit.Lines)).Suspended;

    [Theory]
    [InlineData("rail 100,20 100,180")] // A level crossing where the stop is.
    [InlineData("road 108,100 108,180")] // A junction beside it.
    [InlineData("oneway s1 reverse")] // Nothing passes it.
    public async Task An_edit_that_leaves_a_stop_where_it_could_not_be_added_suspends_the_line_and_says_so(string edit)
    {
        await BusLineAsync();
        await RunAllAsync("step 2");
        Assert.Single(Simulation.Transit!.Vehicles);

        CommandResult result = await RunAllAsync(edit);

        Assert.Contains("Line 1 is suspended: stop West", result.Output);
        Assert.StartsWith("stop West can't be used where it is now", Suspension);
        Assert.Empty(Simulation.Transit.Vehicles);
        Assert.Empty(Simulation.Agents);
        Assert.NotNull(_publisher.Published[^1].Transit.Lines[0].Suspended);
        await RunAllAsync("step 100");
        Assert.Empty(Simulation.Transit.Vehicles);
    }

    [Fact]
    public async Task The_line_runs_again_once_what_was_in_the_way_is_gone()
    {
        await BusLineAsync();
        await RunAllAsync("rail 100,20 100,180");
        string rails = string.Join(' ', World.Roads.Segments.Where(s => s.Kind == Core.Roads.RoadKind.Rail).Select(s => s.Id));

        CommandResult result = await RunAllAsync($"remove {rails}");

        Assert.Contains("Line 1 is running again.", result.Output);
        Assert.Null(Suspension);
        await RunAllAsync("step 1");
        Assert.NotEmpty(Simulation.Transit!.Vehicles);
    }

    [Fact]
    public async Task Raising_the_ground_away_from_under_a_stop_suspends_the_line()
    {
        await BusLineAsync();

        CommandResult result = await RunAllAsync("height 8 8 12 12 -10");

        Assert.Contains("bridge", result.Output);
        Assert.Contains("bridge", Suspension);
    }

    [Fact]
    public async Task Taking_the_track_from_under_a_tram_stop_suspends_the_line()
    {
        await RunAllAsync(
            "road 20,100 500,100 tram", "stop West 100,97 mode=tram", "stop East 400,97 mode=tram", "line tram 1 West East");

        CommandResult result = await RunAllAsync("tram s1 off");

        Assert.Contains("needs track", result.Output);
    }

    [Fact]
    public async Task A_station_whose_only_way_in_is_removed_suspends_the_line()
    {
        await RunAllAsync(
            "road 20,100 160,100", "road 400,100 560,100", "rail 20,140 580,140", "station West 90,140",
            "station East 480,140", "line train 1 West East");

        CommandResult result = await RunAllAsync("remove s1");

        Assert.Contains("Line 1 is suspended: stop West", result.Output);
        Assert.Contains("pavement or footpath", Suspension);
    }

    [Fact]
    public async Task A_line_cannot_be_added_along_a_stop_that_could_not_be_added_now()
    {
        await RunAllAsync("road 20,100 500,100", "stop West 100,97", "stop East 400,97", "rail 100,20 100,180");

        CommandResult result = await _interpreter.ExecuteAsync("line bus 1 West East");

        Assert.False(result.Succeeded);
        Assert.Contains("West", result.Output);
        Assert.Empty(World.Transit.Lines);
    }

    [Fact]
    public async Task A_map_saved_with_a_suspended_line_loads_with_it_suspended()
    {
        await BusLineAsync();
        await RunAllAsync("rail 100,20 100,180");
        using var stream = new MemoryStream();
        MapFile.Write(stream, World.Export());
        stream.Position = 0;

        World loaded = World.Load(MapFile.Read(stream), out _);

        Line line = Assert.Single(loaded.Transit.Lines);
        Assert.Equal(Suspension, loaded.Transit.Check(line).Suspended);

        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.smap");
        try
        {
            await RunAllAsync($"save {path}");
            Assert.Contains("Line 1 is suspended", (await RunAllAsync($"load {path}")).Output);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Someone_waiting_for_a_line_that_is_suspended_goes_on_foot()
    {
        await RunAllAsync(
            "road 20,100 500,100", "stop West 40,97", "stop East 450,97", "line bus 1 West East every=60",
            "step 1", "agent person 20,100", "send a2 500,100");
        for (int i = 0; i < 60 && Simulation.Transit!.WaitingFor(World.Transit.Lines.First().Id) == 0; i++)
        {
            Simulation.Step();
        }

        Assert.Equal(1, Simulation.Transit!.WaitingFor(World.Transit.Lines.First().Id));

        Assert.Contains("suspended", (await RunAllAsync("rail 445,20 445,180")).Output);
        await RunAllAsync("step 1");

        Agent person = Assert.Single(Simulation.Agents, a => a.Kind == AgentKind.Person);
        Assert.Null(person.WaitingAt);
        Assert.Equal(AgentState.Travelling, person.State);
    }
}
