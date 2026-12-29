using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Tests;

/// <summary>Bus stops and lines, and the buses that run them (decision 0050).</summary>
public class TransitTests : InterpreterTest
{
    // A street from (20, 100) to (380, 100), with nodes at 140 and 260.
    public TransitTests()
        : base(40, 30, technique: new AgentTechnique())
    {
    }

    private Task<Simulator.CommandResult> StreetAsync() =>
        RunAllAsync("road 20,100 140,100", "road 140,100 260,100", "road 260,100 380,100");

    private Task<Simulator.CommandResult> LineAsync(string options = "") =>
        RunAllAsync("stop West 80,97 both", "stop Mid 200,97 both", "stop East 320,97 both", $"line bus 1 West Mid East {options}");

    private Stop[] StopsNamed(string name) => [.. World.Transit.Named(name)];

    [Fact]
    public async Task A_stop_serves_the_direction_that_has_it_on_the_right()
    {
        await StreetAsync();

        await RunAllAsync("stop South 80,97", "stop North 200,103", "stop Pair 320,103 both");

        Stop south = Assert.Single(StopsNamed("south"));
        Assert.True(south.Forward);
        Assert.Equal(60, south.At.Offset, 6);
        Assert.False(Assert.Single(StopsNamed("North")).Forward);
        Assert.Equal([false, true], StopsNamed("Pair").Select(stop => stop.Forward));
        SimulationSnapshot snapshot = _publisher.Published[^1];
        StopSnapshot drawn = snapshot.Transit.Stops[0];
        Assert.Equal("South", drawn.Name);
        Assert.True(drawn.Position.Y < 100 - 3, $"{drawn.Position}"); // Beside the road, on its side.
        Assert.Equal(0, drawn.Heading, 6);
    }

    [Theory]
    [InlineData("stop A 80,97", "There is already a stop called A.")]
    [InlineData("stop B 80,200", "There is no road within")]
    [InlineData("stop B 80,100", "middle of the road")]
    [InlineData("stop B 25,97", "has to be")]
    [InlineData("stop return 200,97", "one word")]
    [InlineData("line bus 1 A Nowhere", "There is no stop called Nowhere.")]
    [InlineData("line bus 1 A A", "twice in a row")]
    [InlineData("line tram 1 A C", "not a tram stop")]
    [InlineData("line bus 1 A C every=1", "at least 10 seconds")]
    [InlineData("line bus 1 A", "Usage")]
    [InlineData("remove-line 9", "There is no line called 9.")]
    public async Task A_command_that_cannot_be_done_says_why_and_changes_nothing(string command, string why)
    {
        await StreetAsync();
        await RunAllAsync("stop A 80,97", "stop C 320,97");
        long version = World.TransitVersion;

        Simulator.CommandResult result = await _interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded);
        Assert.Contains(why, result.Output);
        Assert.Equal(version, World.TransitVersion);
    }

    [Fact]
    public async Task A_stop_is_not_put_on_a_bridge()
    {
        await RunAllAsync("road 20,100 380,100 60,100,8 340,100,8");

        Simulator.CommandResult result = await _interpreter.ExecuteAsync("stop A 200,97");

        Assert.False(result.Succeeded);
        Assert.Contains("bridge", result.Output);
    }

    [Fact]
    public async Task A_return_line_comes_back_through_the_stops_facing_the_ones_it_went_by()
    {
        await StreetAsync();

        await LineAsync("return");

        Line line = Assert.Single(World.Transit.Lines);
        Assert.Equal(2, line.Patterns.Count);
        Assert.All(line.Patterns[0], id => Assert.True(World.Transit.Find(id)!.Forward));
        Assert.All(line.Patterns[1], id => Assert.False(World.Transit.Find(id)!.Forward));
        Assert.Equal(["East", "Mid", "West"], line.Patterns[1].Select(id => World.Transit.Find(id)!.Name));
        LineCheck check = World.Transit.Check(line);
        Assert.Null(check.Suspended);
        Assert.Equal(480, check.Metres, 6);
        LineSnapshot drawn = Assert.Single(_publisher.Published[^1].Transit.Lines);
        Assert.Equal(2, drawn.Routes.Count);
        Assert.Equal(3, drawn.Routes[0].Count);
    }

    [Fact]
    public async Task A_loop_ends_at_the_stop_it_starts_at()
    {
        await StreetAsync();

        await LineAsync("loop");

        IReadOnlyList<StopId> pattern = Assert.Single(Assert.Single(World.Transit.Lines).Patterns);
        Assert.Equal(4, pattern.Count);
        Assert.Equal(pattern[0], pattern[^1]);
    }

    [Fact]
    public async Task A_bus_is_sent_off_each_interval_calls_at_every_stop_and_is_taken_away_at_the_end()
    {
        await StreetAsync();
        await LineAsync("every=60 capacity=40");
        TransitSystem transit = Simulation.Transit!;
        var sent = new Dictionary<Agent, long>();
        var calls = new Dictionary<Agent, List<(string Stop, double X, double Heading)>>();
        var waited = new Dictionary<(Agent, string), int>();

        for (int tick = 0; tick < 200; tick++)
        {
            Simulation.Step();
            foreach (Agent bus in transit.Vehicles)
            {
                sent.TryAdd(bus, Simulation.Tick);
                if (bus.IsAtStop)
                {
                    string name = transit.StopOf(bus)!.Name;
                    if (!waited.TryAdd((bus, name), 1))
                    {
                        waited[(bus, name)]++;
                        continue;
                    }

                    if (!calls.TryGetValue(bus, out var list))
                    {
                        calls[bus] = list = [];
                    }

                    list.Add((name, bus.Position.X, bus.Heading));
                }
            }
        }

        Assert.Equal([1L, 61, 121, 181], sent.Values);
        Agent first = sent.Keys.First();
        Assert.Equal((AgentKind.Bus, 40), (first.Kind, first.Capacity));
        Assert.Equal(["West", "Mid", "East"], calls[first].Select(call => call.Stop));
        Assert.Equal([80.0, 200, 320], calls[first].Select(call => Math.Round(call.X, 3)));
        Assert.All(calls[first], call => Assert.Equal(0, call.Heading, 6));
        Assert.All(waited.Where(w => w.Key.Item1 == first), w => Assert.Equal((int)TransitSystem.DwellSeconds, w.Value));
        Assert.DoesNotContain(first, Simulation.Agents);
        Assert.Equal(4, transit.DeparturesOf(World.Transit.Lines.First().Id));
    }

    [Fact]
    public async Task A_bus_does_not_leave_a_stop_soon_after_the_one_before_it()
    {
        await StreetAsync();
        await LineAsync("every=100");
        TransitSystem transit = Simulation.Transit!;
        Simulation.Step();
        Agent first = Assert.Single(transit.Vehicles);
        var departures = new List<(Agent, long)>();
        var at = new HashSet<Agent> { first };
        var held = false;

        // The first is held up between the first two stops, so that the second is close behind it at the second.
        for (int tick = 0; tick < 400; tick++)
        {
            Simulation.Step();
            if (!held && first is { IsAtStop: false, StepIndex: 0 } && first.Position.X > 100)
            {
                first.Speed = 0.3;
                held = true;
            }

            foreach (Agent bus in transit.Vehicles)
            {
                if (bus.IsAtStop && transit.StopOf(bus)!.Name == "Mid")
                {
                    at.Add(bus);
                }
                else if (!bus.IsAtStop && transit.StopOf(bus)!.Name == "East" && departures.All(d => d.Item1 != bus))
                {
                    departures.Add((bus, Simulation.Tick));
                }
            }
        }

        Assert.True(departures.Count >= 2);
        Assert.All(departures.Zip(departures.Skip(1)), pair => Assert.True(pair.Second.Item2 - pair.First.Item2 >= 50));
    }

    [Fact]
    public async Task A_stop_stays_with_its_piece_of_a_road_that_is_split_and_buses_carry_on()
    {
        await StreetAsync();
        await LineAsync("every=300");
        for (int i = 0; i < 8; i++)
        {
            Simulation.Step();
        }

        Agent bus = Assert.Single(Simulation.Transit!.Vehicles);
        SegmentId before = StopsNamed("Mid")[0].At.Segment;

        await RunAllAsync("road 170,40 170,160", "road 230,40 230,160");

        Assert.NotEqual(before, StopsNamed("Mid")[0].At.Segment);
        Assert.Equal(200, StopsNamed("Mid")[0].At.PositionIn(World.Roads).X, 6);
        var called = new HashSet<string>();
        for (int i = 0; i < 120; i++)
        {
            Simulation.Step();
            if (bus.IsAtStop && Simulation.Transit.StopOf(bus) is { } stop)
            {
                called.Add(stop.Name);
            }
        }

        Assert.Contains("East", called);
    }

    [Fact]
    public async Task Removing_a_road_with_a_stop_removes_the_stop_and_suspends_the_line()
    {
        await StreetAsync();
        await LineAsync();
        Simulation.Step();
        Assert.Single(Simulation.Transit!.Vehicles);
        SegmentId road = StopsNamed("East")[0].At.Segment;

        await RunAllAsync($"remove {road}");
        Simulation.Step();

        Assert.Empty(StopsNamed("East"));
        Assert.Empty(Simulation.Transit.Vehicles);
        Assert.Empty(Simulation.Agents);
        Line line = Assert.Single(World.Transit.Lines);
        Assert.Equal("a stop has been removed", World.Transit.Check(line).Suspended);
        Assert.Contains("suspended", (await RunAllAsync("lines")).Output);
    }

    [Fact]
    public async Task A_line_owns_its_buses_and_takes_them_with_it_when_removed()
    {
        await StreetAsync();
        await LineAsync();
        await RunAllAsync("step 3");
        Agent bus = Assert.Single(Simulation.Agents);
        Assert.Contains("of line 1", (await RunAllAsync("agents")).Output);

        Assert.False((await _interpreter.ExecuteAsync($"remove-agent {bus.Id}")).Succeeded);
        Assert.False((await _interpreter.ExecuteAsync($"send {bus.Id} 380,100")).Succeeded);

        await RunAllAsync("remove-line 1");

        Assert.Empty(Simulation.Agents);
        Assert.Empty(_publisher.Published[^1].Agents);
        Assert.Empty(_publisher.Published[^1].Transit.Lines);
    }

    [Fact]
    public async Task A_snapshot_says_which_line_a_bus_is_on_and_whether_it_waits_at_a_stop()
    {
        await StreetAsync();
        await LineAsync("capacity=40");

        await RunAllAsync("step 2");

        AgentSnapshot bus = Assert.Single(_publisher.Published[^1].Agents);
        Assert.Equal(
            (AgentSnapshotKind.Bus, 1, 40, true),
            (bus.Kind, bus.Line, bus.Capacity, bus.IsAtStop));
        Assert.Equal(80, bus.Position.X, 6);
    }

    // Buses turning round blocks shorter than they are, with cars about: none is lost in a jam.
    [Fact]
    public async Task Buses_on_short_blocks_among_cars_keep_running()
    {
        for (int i = 0; i < 4; i++)
        {
            await RunAllAsync($"road 40,{40 + (i * 50)} 340,{40 + (i * 50)}", $"road {40 + (i * 100)},40 {40 + (i * 100)},190");
        }

        await RunAllAsync(
            "road 90,40 90,190", "road 190,40 190,190",
            "stop A 65,37", "stop B 340,115 both", "stop C 215,193", "stop D 37,115 both", "line bus 1 A B C D loop every=60");
        var random = new Random(1);
        NodeId[] nodes = [.. World.Roads.Nodes.Select(node => node.Id).OrderBy(id => id.Value)];
        var technique = (AgentTechnique)Simulation.Technique;
        Agent[] cars = [.. Enumerable.Range(0, 40).Select(_ => technique.AddAgent(World, AgentKind.Vehicle, nodes[random.Next(nodes.Length)]))];
        var lost = 0;
        var buses = new HashSet<Agent>();

        for (int tick = 0; tick < 900; tick++)
        {
            foreach (Agent car in cars.Where(car => car.State != AgentState.Travelling && random.Next(5) == 0))
            {
                technique.Send(World, car, nodes[random.Next(nodes.Length)]);
            }

            Simulation.Step();
            buses.UnionWith(Simulation.Transit!.Vehicles);
        }

        lost = buses.Count(bus => bus.GaveUp);
        Assert.True(buses.Count >= 12, $"{buses.Count} buses sent");
        Assert.Equal(0, lost);
    }

    [Fact]
    public async Task The_same_commands_give_the_same_run()
    {
        static async Task<string> RunAsync()
        {
            var test = new TransitTests();
            await test.StreetAsync();
            await test.LineAsync("return every=40");
            await test.RunAllAsync("agent vehicle 20,100", "send a1 380,100", "step 150");
            return string.Join(
                ';', test.Simulation.Agents.Select(agent => FormattableString.Invariant($"{agent.Id} {agent.Position}")));
        }

        Assert.Equal(await RunAsync(), await RunAsync());
    }
}
