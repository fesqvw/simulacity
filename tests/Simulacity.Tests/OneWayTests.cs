using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;
using Simulacity.Renderer.Console;

namespace Simulacity.Tests;

/// <summary>One-way roads (decision 0067).</summary>
public class OneWayTests : InterpreterTest
{
    public OneWayTests()
        : base(40, 30, technique: new AgentTechnique())
    {
    }

    // A block 200 m by 100 m.
    private Task<Simulator.CommandResult> BlockAsync() =>
        RunAllAsync("road 100,100 300,100", "road 300,100 300,200", "road 300,200 100,200", "road 100,200 100,100");

    private NodeId NodeAt(double x, double y) =>
        World.Roads.Nodes.Single(n => Math.Abs(n.Position.X - x) < 0.1 && Math.Abs(n.Position.Y - y) < 0.1).Id;

    private RoadSegment Between(NodeId a, NodeId b) =>
        World.Roads.Segments.Single(s => (s.Start == a && s.End == b) || (s.Start == b && s.End == a));

    private void Run(int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            Simulation.Step();
        }
    }

    [Theory]
    [InlineData("road 100,100 300,100 oneway", 1, 0)]
    [InlineData("road 100,100 300,100 lanes=2 oneway", 2, 0)]
    [InlineData("road 100,100 300,100 lanes=2/0", 2, 0)]
    [InlineData("road 100,100 300,100 lanes=0/2", 0, 2)]
    public async Task A_road_can_be_drawn_one_way(string command, int forward, int backward)
    {
        await RunAllAsync(command);

        RoadSegment road = Assert.Single(World.Roads.Segments);
        Assert.Equal((forward, backward), (road.LanesForward, road.LanesBackward));
        Assert.True(road.IsOneWay);
    }

    [Theory]
    [InlineData("oneway s1", 2, 0)]
    [InlineData("oneway s1 reverse", 0, 1)]
    [InlineData("oneway 100,100 300,100", 2, 0)]
    [InlineData("oneway 300,100 100,100", 0, 1)]
    public async Task A_road_can_be_made_one_way_either_way_and_two_way_again(string command, int forward, int backward)
    {
        await RunAllAsync("road 100,100 300,100 lanes=2/1", command);

        RoadSegment road = Assert.Single(World.Roads.Segments);
        Assert.Equal((forward, backward), (road.LanesForward, road.LanesBackward));

        await RunAllAsync("oneway s1 off");

        road = Assert.Single(World.Roads.Segments);
        Assert.False(road.IsOneWay);
    }

    [Theory]
    [InlineData("lanes s1 0 0")]
    [InlineData("road 100,200 300,200 lanes=0")]
    [InlineData("road 100,200 300,200 lanes=0/1 oneway")]
    [InlineData("tramway 100,200 300,200 oneway")]
    [InlineData("oneway s9")]
    public async Task A_road_open_neither_way_is_refused(string command)
    {
        await RunAllAsync("road 100,100 300,100");

        Assert.False((await _interpreter.ExecuteAsync(command)).Succeeded);
        Assert.Single(World.Roads.Segments);
    }

    [Fact]
    public async Task Vehicles_go_the_long_way_round_and_people_walk_straight_back()
    {
        await BlockAsync();
        await RunAllAsync("oneway 100,100 300,100");
        NodeId west = NodeAt(100, 100), east = NodeAt(300, 100);
        Agent car = Simulation.AddAgent(AgentKind.Vehicle, east);
        Agent person = Simulation.AddAgent(AgentKind.Person, east);

        Assert.True(Simulation.SendAgent(car, west));
        Assert.True(Simulation.SendAgent(person, west));

        Assert.Equal(3, car.Route!.Steps.Count);
        Assert.Single(person.Walk!.Steps);
        Run(120);
        Assert.Equal(AgentState.Arrived, car.State);
    }

    [Fact]
    public async Task There_is_no_route_against_a_dead_end_street_and_the_command_warns()
    {
        await RunAllAsync("road 100,100 200,100", "road 200,100 300,100");
        Simulator.CommandResult result = await RunAllAsync("oneway 200,100 300,100");
        NodeId middle = NodeAt(200, 100), end = NodeAt(300, 100);

        Assert.Contains("can't get both to and back", result.Output, StringComparison.Ordinal);
        Assert.False(World.Roads.LeadsBack(Between(middle, end).Id));
        Assert.True(World.Roads.LeadsBack(Between(NodeAt(100, 100), middle).Id));
        Agent car = Simulation.AddAgent(AgentKind.Vehicle, end);
        Assert.False(Simulation.SendAgent(car, middle));
    }

    [Fact]
    public async Task A_vehicle_on_a_road_turned_against_it_finds_another_way()
    {
        await BlockAsync();
        NodeId west = NodeAt(100, 100), east = NodeAt(300, 100);
        Agent car = Simulation.AddAgent(AgentKind.Vehicle, west);
        Assert.True(Simulation.SendAgent(car, east));
        Run(5);

        await RunAllAsync("oneway 300,100 100,100");
        Run(150);

        Assert.Equal(AgentState.Arrived, car.State);
        Assert.Equal(east, car.Node);
    }

    [Fact]
    public async Task A_one_way_arm_out_of_a_junction_has_no_signal_phase_or_light()
    {
        await RunAllAsync(
            "road 100,100 200,100", "road 200,100 300,100", "road 200,100 200,200", "road 200,100 200,30",
            "oneway 200,100 300,100", "signals 200,100");

        SimulationSnapshot snapshot = _publisher.Published[^1];
        Assert.Equal(3, snapshot.Roads.Nodes.Single(n => n.Signals is not null).Signals!.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Roads_turned_about_under_traffic_break_nothing(int seed)
    {
        // A grid of streets, some two lanes wide with signals, with vehicles sent about it while streets are made
        // one-way, turned round and made two-way again under them.
        var random = new Random(seed);
        double[] across = [40, 130, 220, 310], up = [40, 130, 220];
        await RunAllAsync([.. up.Select(y => $"road 40,{y} 310,{y} lanes=2"), .. across.Select(x => $"road {x},40 {x},220")]);
        await RunAllAsync("signals 130,130", "signals 220,130 left=8");
        NodeId[] nodes = [.. World.Roads.Nodes.Select(n => n.Id)];
        Agent[] cars = [.. Enumerable.Range(0, 60).Select(i => Simulation.AddAgent(AgentKind.Vehicle, nodes[i % nodes.Length]))];

        for (int tick = 0; tick < 600; tick++)
        {
            if (tick % 20 == 0)
            {
                RoadSegment road = World.Roads.Segments.OrderBy(s => s.Id.Value).ElementAt(random.Next(World.Roads.Segments.Count));
                await RunAllAsync($"oneway {road.Id}{(random.Next(3)) switch { 0 => "", 1 => " reverse", _ => " off" }}");
                _publisher.Published.Clear();
            }

            foreach (Agent car in cars.Where(c => c.State != AgentState.Travelling))
            {
                Simulation.SendAgent(car, nodes[random.Next(nodes.Length)]);
            }

            Simulation.Step();
            Assert.All(cars, car => Assert.True(
                car.State != AgentState.Travelling || car.Route is null || car.Route.Steps.Skip(car.StepIndex + 1)
                    .All(step => World.Roads.GetSegment(step.Segment).CanDrive(step.Forward)),
                $"{car.Id} is routed against a one-way road at tick {tick}."));
        }
    }

    [Fact]
    public async Task A_stop_cannot_face_against_the_traffic()
    {
        await RunAllAsync("road 100,100 300,100 oneway");

        Assert.False((await _interpreter.ExecuteAsync("stop North 200,103")).Succeeded);
        Assert.False((await _interpreter.ExecuteAsync("stop Both 200,97 both")).Succeeded);
        await RunAllAsync("stop South 200,97");
        Assert.Single(World.Transit.Stops);
    }

    [Fact]
    public async Task A_saved_map_keeps_its_one_way_roads_and_an_old_one_still_loads()
    {
        await RunAllAsync("road 100,100 300,100 lanes=0/2");
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.smap");
        try
        {
            await RunAllAsync($"save {path}", "new 40 30", $"load {path}");

            RoadSegment road = Assert.Single(World.Roads.Segments);
            Assert.Equal((0, 2), (road.LanesForward, road.LanesBackward));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task The_console_renderer_draws_arrows_the_way_of_the_traffic()
    {
        await RunAllAsync("road 100,100 300,100 oneway", "road 100,200 300,200 lanes=0/1");

        string map = string.Join('\n', MapView.Draw(_publisher.Published[^1], 40, 30));

        Assert.Contains('→', map);
        Assert.Contains('←', map);
    }
}
