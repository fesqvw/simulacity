using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The commands that add, list and send agents, and the ones that advance time (decision 0019).</summary>
public class AgentCommandTests
{
    private readonly RecordingPublisher _publisher = new();
    private readonly List<TimeSpan> _waits = [];
    private readonly CommandInterpreter _interpreter;

    public AgentCommandTests() =>
        _interpreter = new CommandInterpreter(
            new Simulation(new World(new LandGrid(10, 10, 10))),
            _publisher,
            (time, cancellationToken) =>
            {
                _waits.Add(time);
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

    private Simulation Simulation => _interpreter.Simulation;

    /// <summary>n1 (10, 10) to n2 (50, 10) to n3 (50, 50), 40 m a road, and n4 (80, 80) on its own.</summary>
    private async Task BuildRoadsAsync()
    {
        foreach (string line in new[] { "road 10,10 50,10", "road 50,10 50,50", "node 80 80" })
        {
            Assert.True((await _interpreter.ExecuteAsync(line)).Succeeded, line);
        }

        _publisher.Published.Clear();
    }

    [Theory]
    [InlineData("agent person n1", AgentKind.Person, "Added person agent a1 at node n1.")]
    [InlineData("AGENT Vehicle 1", AgentKind.Vehicle, "Added vehicle agent a1 at node n1.")]
    [InlineData("agent person 10,10", AgentKind.Person, "Added person agent a1 at node n1.")]
    [InlineData("agent vehicle 50,50,0", AgentKind.Vehicle, "Added vehicle agent a1 at node n3.")]
    public async Task Agent_puts_an_agent_on_a_node_named_by_id_or_position_and_publishes_it(string line, AgentKind kind, string expected)
    {
        await BuildRoadsAsync();

        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.True(result.Succeeded, result.Output);
        Assert.Equal(expected, result.Output);
        Agent agent = Assert.Single(Simulation.Agents);
        Assert.Equal((kind, AgentState.Idle), (agent.Kind, agent.State));
        AgentSnapshot sent = Assert.Single(Assert.Single(_publisher.Published).Agents);
        Assert.Equal(agent.Id.Value, sent.Id);
    }

    [Theory]
    [InlineData("agent")]
    [InlineData("agent person")]
    [InlineData("agent person n1 n2")]
    [InlineData("agent horse n1")]
    [InlineData("agent 1 n1")]
    [InlineData("agent person n1,")]
    [InlineData("agent person banana")]
    public async Task Agent_with_the_wrong_arguments_changes_nothing(string line)
    {
        await BuildRoadsAsync();

        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.Empty(Simulation.Agents);
        Assert.Empty(_publisher.Published);
    }

    [Theory]
    [InlineData("agent person n9", "There is no node n9.")]
    [InlineData("agent person 20,20", "There is no road node at (20, 20, 0).")]
    [InlineData("agent person 10,10,5", "There is no road node at (10, 10, 5).")]
    public async Task Agent_on_a_node_that_does_not_exist_is_refused_and_adds_no_node(string line, string expected)
    {
        await BuildRoadsAsync();

        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.StartsWith(expected, result.Output, StringComparison.Ordinal);
        Assert.Empty(Simulation.Agents);
        Assert.Equal(4, Simulation.World.Roads.Nodes.Count);
    }

    [Fact]
    public async Task Agents_says_when_there_are_none_and_otherwise_lists_what_each_one_is_doing()
    {
        await BuildRoadsAsync();
        Assert.Equal("There are no agents yet. Add one with 'agent'.", (await _interpreter.ExecuteAsync("agents")).Output);
        await _interpreter.ExecuteAsync("agent person n1");
        await _interpreter.ExecuteAsync("agent vehicle n1");
        await _interpreter.ExecuteAsync("agent vehicle n3");
        await _interpreter.ExecuteAsync("send a2 n3");
        await _interpreter.ExecuteAsync("send a3 n3");
        await _interpreter.ExecuteAsync("step 2"); // The vehicle goes 27.8 m.
        _publisher.Published.Clear();

        CommandResult result = await _interpreter.ExecuteAsync("agents");

        Assert.Equal(
            """
            Agents (3):
              a1 person idle at node n1
              a2 vehicle travelling to node n3, 27.78 of 80 m, now at (37.78, 10, 0)
              a3 vehicle arrived at node n3
            """.ReplaceLineEndings(),
            result.Output.ReplaceLineEndings());
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Send_starts_an_agent_along_the_shortest_route_and_says_how_far_it_is()
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent person n1");
        _publisher.Published.Clear();

        CommandResult result = await _interpreter.ExecuteAsync("send a1 n3");

        Assert.True(result.Succeeded, result.Output);
        Assert.Equal("Sent person a1 to node n3, 80 m by road.", result.Output);
        Agent agent = Assert.Single(Simulation.Agents);
        Assert.Equal((AgentState.Travelling, new NodeId(3)), (agent.State, agent.Destination));
        AgentSnapshot sent = Assert.Single(Assert.Single(_publisher.Published).Agents);
        Assert.Equal(AgentSnapshotState.Travelling, sent.State);
    }

    [Theory]
    [InlineData("send 1 50,50")]
    [InlineData("SEND A1 N3")]
    public async Task Send_takes_the_agent_with_or_without_its_letter_and_the_node_by_id_or_position(string line)
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent person n1");

        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.True(result.Succeeded, result.Output);
        Assert.Equal(new NodeId(3), Simulation.Agents[0].Destination);
    }

    [Fact]
    public async Task Sending_an_agent_where_it_already_is_arrives_without_travelling()
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent person n1");

        CommandResult result = await _interpreter.ExecuteAsync("send a1 n1");

        Assert.True(result.Succeeded, result.Output);
        Assert.Equal("Agent a1 is already at node n1.", result.Output);
        Assert.Equal(AgentState.Arrived, Simulation.Agents[0].State);
    }

    [Fact]
    public async Task Sending_an_agent_to_a_node_with_no_route_fails_and_leaves_it_alone()
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent person n1");
        _publisher.Published.Clear();

        CommandResult result = await _interpreter.ExecuteAsync("send a1 n4");

        Assert.False(result.Succeeded);
        Assert.Equal("There is no road route for a1 to n4.", result.Output);
        Assert.Equal(AgentState.Idle, Simulation.Agents[0].State);
        Assert.Empty(_publisher.Published);
    }

    [Theory]
    [InlineData("send", "Usage: send")]
    [InlineData("send a1", "Usage: send")]
    [InlineData("send a1 n3 n2", "Usage: send")]
    [InlineData("send banana n3", "Usage: send")]
    [InlineData("send a0 n3", "Usage: send")]
    [InlineData("send a2 n3", "There is no agent a2.")]
    [InlineData("send a1 n9", "There is no node n9.")]
    [InlineData("send a1 7,7", "There is no road node at (7, 7, 0).")]
    [InlineData("send a1 banana", "'banana' isn't a node or a point.")]
    public async Task Send_with_bad_arguments_fails_and_changes_nothing(string line, string expected)
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent person n1");
        _publisher.Published.Clear();

        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.StartsWith(expected, result.Output, StringComparison.Ordinal);
        Assert.Equal(AgentState.Idle, Simulation.Agents[0].State);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Step_moves_the_agents_and_publishes_one_snapshot_that_has_them_where_they_are()
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent vehicle n1");
        await _interpreter.ExecuteAsync("send a1 n3");
        _publisher.Published.Clear();

        CommandResult result = await _interpreter.ExecuteAsync("step 2");

        Assert.Equal("Tick 2 (2 s), 1 agent", result.Output);
        SimulationSnapshot snapshot = Assert.Single(_publisher.Published);
        Assert.Equal(2, snapshot.Tick);
        AgentSnapshot agent = Assert.Single(snapshot.Agents);
        Assert.Equal(10 + (2 * Agent.DefaultVehicleSpeed), agent.Position.X, 6);
        Assert.Equal(10, agent.Position.Y);
    }

    [Fact]
    public async Task An_agent_that_arrives_during_a_step_is_arrived_in_the_next_snapshot()
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent vehicle n1");
        await _interpreter.ExecuteAsync("send a1 n2");

        await _interpreter.ExecuteAsync("step 10");

        AgentSnapshot agent = Assert.Single(_publisher.Published[^1].Agents);
        Assert.Equal(AgentSnapshotState.Arrived, agent.State);
        Assert.Equal(new Position(50, 10, 0), agent.Position);
    }

    [Fact]
    public async Task A_new_map_has_no_agents()
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent person n1");

        await _interpreter.ExecuteAsync("new 5 5");

        Assert.Empty(Simulation.Agents);
        Assert.Empty(_publisher.Published[^1].Agents);
    }

    [Fact]
    public async Task Run_steps_for_the_seconds_asked_publishing_each_tick_and_waiting_a_tick_between()
    {
        await BuildRoadsAsync();
        await _interpreter.ExecuteAsync("agent vehicle n1");
        await _interpreter.ExecuteAsync("send a1 n3");
        _publisher.Published.Clear();

        CommandResult result = await _interpreter.ExecuteAsync("run 5");

        Assert.True(result.Succeeded, result.Output);
        Assert.Equal("Ran 5 s of simulated time. Tick 5 (5 s), 1 agent", result.Output);
        Assert.Equal(5, Simulation.Tick);
        Assert.Equal([1L, 2, 3, 4, 5], _publisher.Published.Select(snapshot => snapshot.Tick));
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromSeconds(1), 4), _waits);
        Assert.True(_publisher.Published[4].Agents[0].Position.X > _publisher.Published[0].Agents[0].Position.X);
    }

    [Fact]
    public async Task Run_at_a_higher_speed_waits_less_between_ticks()
    {
        await _interpreter.ExecuteAsync("run 4 8");

        Assert.Equal(4, Simulation.Tick);
        Assert.Equal(4, _publisher.Published.Count);
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromSeconds(0.125), 3), _waits);
    }

    [Fact]
    public async Task Run_at_a_very_high_speed_sends_several_ticks_in_each_frame_so_publishing_stays_cheap()
    {
        await _interpreter.ExecuteAsync("run 100 1000");

        // 100 ticks a frame would be 0.1 s of real time each, so one frame covers 100 ticks: one publish.
        Assert.Equal(100, Simulation.Tick);
        Assert.Equal([100L], _publisher.Published.Select(snapshot => snapshot.Tick));
        Assert.Empty(_waits);

        _publisher.Published.Clear();
        await _interpreter.ExecuteAsync("run 250 500");

        // 50 ticks a frame at 500 times real time: five frames, 0.1 s apart.
        Assert.Equal([150L, 200, 250, 300, 350], _publisher.Published.Select(snapshot => snapshot.Tick));
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromSeconds(0.1), 4), _waits);
    }

    [Fact]
    public async Task Run_for_a_part_of_a_tick_still_runs_a_whole_tick()
    {
        await _interpreter.ExecuteAsync("run 0.5");

        Assert.Equal(1, Simulation.Tick);
        Assert.Single(_publisher.Published);
    }

    [Fact]
    public async Task Run_can_be_stopped_and_keeps_what_it_did()
    {
        using var stop = new CancellationTokenSource();
        var interpreter = new CommandInterpreter(
            new Simulation(new World(new LandGrid(2, 2, 10))),
            _publisher,
            (_, cancellationToken) =>
            {
                if (_publisher.Published.Count == 3)
                {
                    stop.Cancel();
                }

                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        CommandResult result = await interpreter.ExecuteAsync("run 10", stop.Token);

        Assert.True(result.Succeeded, result.Output);
        Assert.Equal("Stopped after 3 s of simulated time. Tick 3 (3 s), 0 agents", result.Output);
        Assert.Equal(3, interpreter.Simulation.Tick);
        Assert.Equal(3, _publisher.Published[^1].Tick);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("run 1 2 3")]
    [InlineData("run 0")]
    [InlineData("run -3")]
    [InlineData("run abc")]
    [InlineData("run 5 0")]
    [InlineData("run 5 -1")]
    [InlineData("run 5 fast")]
    [InlineData("run 5 1001")]
    [InlineData("run 86401")]
    [InlineData("run NaN")]
    public async Task Run_with_the_wrong_arguments_changes_nothing(string line)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Usage: run", result.Output, StringComparison.Ordinal);
        Assert.Equal(0, Simulation.Tick);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Run_cannot_be_used_in_a_map_script()
    {
        ScriptResult result = await _interpreter.RunScriptAsync(["node 10 10", "run 5"], "test.txt");

        Assert.False(result.Succeeded);
        Assert.Contains("test.txt, line 2", result.Message, StringComparison.Ordinal);
        Assert.Equal(0, Simulation.Tick);
    }

    [Fact]
    public async Task A_map_script_can_add_and_send_agents_naming_nodes_by_position()
    {
        ScriptResult result = await _interpreter.RunScriptAsync(
            ["road 10,10 50,10  # a road", "agent person 10,10", "send a1 50,10"],
            "test.txt");

        Assert.True(result.Succeeded, result.Message);
        Assert.Single(_publisher.Published);
        Agent agent = Assert.Single(Simulation.Agents);
        Assert.Equal(AgentState.Travelling, agent.State);
        Assert.Equal(0, Simulation.Tick);
        Assert.Equal(AgentSnapshotState.Travelling, Assert.Single(_publisher.Published[0].Agents).State);
    }

    [Fact]
    public void The_help_lists_the_agent_and_run_commands()
    {
        foreach (string command in new[] { "step [n]", "run <seconds> [speed]", "agent <person|vehicle> <node>", "agents ", "send <agent> <node>" })
        {
            Assert.Contains(command, CommandInterpreter.HelpText, StringComparison.Ordinal);
        }
    }
}
