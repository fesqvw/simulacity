using System.Text.Json;
using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Land;
using Simulacity.Renderer.Console;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Removing agents, and showing queues, speed limits and the time of day (decision 0029).</summary>
public class RendererTrafficTests
{
    private static readonly LandSnapshot Land = new(4, 2, 10, [.. Enumerable.Repeat(LandKind.Ground, 8)], new double[15]);

    private readonly RecordingPublisher _publisher = new();
    private readonly CommandInterpreter _interpreter;

    public RendererTrafficTests() =>
        _interpreter = new CommandInterpreter(new Simulation(new World(new LandGrid(100, 100, 10))), _publisher);

    private SimulationSnapshot Latest => _publisher.Published[^1];

    [Fact]
    public async Task Remove_agent_takes_an_agent_off_the_map_and_publishes()
    {
        await RunAsync("road 0,0 100,0", "agent vehicle 0,0", "agent person 0,0");

        CommandResult result = await _interpreter.ExecuteAsync("remove-agent a1");

        Assert.Equal("Removed vehicle agent a1.", result.Output);
        Assert.Equal(2, Assert.Single(Latest.Agents).Id);
    }

    [Theory]
    [InlineData("remove-agent", "Usage")]
    [InlineData("remove-agent n1", "Usage")]
    [InlineData("remove-agent a7", "There is no agent a7")]
    public async Task Remove_agent_refuses_what_it_cannot_find(string line, string expected)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.Contains(expected, result.Output, StringComparison.Ordinal);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Remove_agent_leaves_a_commuters_agent_alone()
    {
        await RunAsync(
            "road 0,0 500,0", "building residential 0 0", "building commercial 49 0", "commuters on");
        for (int step = 0; step < 200 && _interpreter.Simulation.Agents.Count == 0; step++)
        {
            await _interpreter.ExecuteAsync("step");
        }

        int id = _interpreter.Simulation.Agents[0].Id.Value;

        CommandResult result = await _interpreter.ExecuteAsync($"remove-agent a{id}");

        Assert.False(result.Succeeded);
        Assert.Contains("commuter", result.Output, StringComparison.Ordinal);
        Assert.Contains(_interpreter.Simulation.Agents, agent => agent.Id.Value == id);
    }

    [Fact]
    public async Task The_snapshot_has_speed_limits_held_up_vehicles_and_the_clock_and_they_survive_json()
    {
        await RunAsync(
            "road 0,0 500,0 limit=36", "road 0,100 500,100",
            "agent vehicle 0,0", "send a1 500,0", "agent vehicle 0,0", "send a2 500,0", "step");

        SimulationSnapshot copy = JsonSerializer.Deserialize<SimulationSnapshot>(JsonSerializer.SerializeToUtf8Bytes(Latest))!;

        Assert.Equal([10.0, null], copy.Roads.Segments.Select(segment => segment.SpeedLimit));
        Assert.Equal([false, true], copy.Agents.Select(agent => agent.IsBlocked));
        Assert.Equal(10, copy.Agents[0].CurrentSpeed, 6);
        Assert.True(copy.Agents[1].CurrentSpeed < 10);
        Assert.Null(copy.Clock);

        await RunAsync("commuters on", "step 90");

        Assert.Equal(0, Latest.Clock!.Day);
        Assert.Equal(7.5, Latest.Clock.Hour, 6);
    }

    [Fact]
    public void A_held_up_vehicle_is_drawn_as_q_over_other_agents_and_counted()
    {
        SimulationSnapshot snapshot = Snapshot() with
        {
            Agents =
            [
                Vehicle(1, 2) with { IsBlocked = true },
                Vehicle(2, 2),
                Vehicle(3, 22) with { IsBlocked = true, CurrentSpeed = 3 },
                Vehicle(4, 37),
            ],
        };

        Assert.Equal("q...q..v", MapView.Draw(snapshot, 100, 100)[1]);
        Assert.Contains("Held up: 2 (1 stopped)", InfoLine.Describe(snapshot, 0, 0, 10), StringComparison.Ordinal);
    }

    [Fact]
    public void The_info_line_starts_with_the_time_of_day_when_there_is_a_clock()
    {
        SimulationSnapshot snapshot = Snapshot() with { Clock = new ClockSnapshot(2, 7.5) };

        Assert.StartsWith("Day 2 07:30   Tick 0", InfoLine.Describe(snapshot, 0, 0, 10), StringComparison.Ordinal);
        Assert.StartsWith("Tick 0", InfoLine.Describe(Snapshot(), 0, 0, 10), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, '1')]
    [InlineData(30, '3')]
    [InlineData(45, '5')]
    [InlineData(94, '9')]
    [InlineData(95, '+')]
    [InlineData(500, '+')]
    public void A_speed_limit_is_shown_in_tens_of_km_per_h(double kmh, char expected)
    {
        Assert.Equal(expected, MapView.SpeedLimitSymbol(kmh / 3.6));
    }

    [Fact]
    public void Roads_show_their_limits_only_when_asked_to()
    {
        Position[] south = [new(0, 5, 0), new(40, 5, 0)], north = [new(0, 15, 8), new(40, 15, 8)];
        SimulationSnapshot snapshot = Snapshot() with
        {
            Roads = new RoadsSnapshot(
                [],
                [
                    new RoadSegmentSnapshot(1, 1, 2, south, [new(RoadLevelKind.Ground, south)]) { SpeedLimit = 30 / 3.6 },
                    new RoadSegmentSnapshot(2, 3, 4, north, [new(RoadLevelKind.Bridge, north)]),
                ]),
        };
        MapViewport view = MapViewport.Fit(Land, 100, 100);

        Assert.Equal(["========", "########"], MapView.Draw(snapshot, view, 8, 2));
        Assert.Equal(["========", "33333333"], MapView.Draw(snapshot, view, 8, 2, showSpeedLimits: true));
    }

    private static SimulationSnapshot Snapshot() => new(0, Land, new RoadsSnapshot([], []));

    private static AgentSnapshot Vehicle(int id, double x) =>
        new(id, AgentSnapshotKind.Vehicle, new Position(x, 5, 0), 0, AgentSnapshotState.Travelling);

    private async Task RunAsync(params string[] lines)
    {
        foreach (string line in lines)
        {
            CommandResult result = await _interpreter.ExecuteAsync(line);
            Assert.True(result.Succeeded, $"{line}: {result.Output}");
        }
    }
}
