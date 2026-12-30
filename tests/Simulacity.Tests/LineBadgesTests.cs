using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>Which line the 3D renderer draws an agent as part of.</summary>
public class LineBadgesTests : InterpreterTest
{
    public LineBadgesTests() : base(20, 10) { }

    private SimulationSnapshot Latest => _publisher.Published[^1];

    [Fact]
    public async Task An_agent_of_a_new_world_is_not_drawn_with_the_line_of_an_old_one()
    {
        var badges = new LineBadges();
        foreach (string command in (string[])["road 20,50 180,50", "stop A 40,45", "stop B 160,45", "line bus 7 A B", "step 5"])
        {
            Assert.True((await _interpreter.ExecuteAsync(command)).Succeeded, command);
        }

        AgentSnapshot bus = Latest.Agents.First(agent => agent.Line is not null);
        badges.Take(Latest);
        Assert.True(badges.TryGet(bus.Id, out (int Colour, string Name) line));
        Assert.Equal("7", line.Name);

        // Agents are numbered from 1 again.
        await _interpreter.ExecuteAsync("new 20 10");
        await _interpreter.ExecuteAsync("road 20,50 180,50");
        await _interpreter.ExecuteAsync("agent bus n1");
        Assert.Equal(bus.Id, Assert.Single(Latest.Agents).Id);
        badges.Take(Latest);

        Assert.False(badges.TryGet(bus.Id, out _));
    }

    [Fact]
    public async Task A_line_is_remembered_for_an_agent_that_has_left_the_snapshots()
    {
        var badges = new LineBadges();
        foreach (string command in (string[])["road 20,50 180,50", "stop A 40,45", "stop B 160,45", "line bus 7 A B", "step 5"])
        {
            await _interpreter.ExecuteAsync(command);
        }

        AgentSnapshot bus = Latest.Agents.First(agent => agent.Line is not null);
        badges.Take(Latest);
        badges.Take(Latest with { Agents = [] });

        Assert.True(badges.TryGet(bus.Id, out _));
    }
}
