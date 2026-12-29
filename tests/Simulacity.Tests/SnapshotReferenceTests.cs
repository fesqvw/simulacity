using Simulacity.Contracts;
using Simulacity.Core.Agents;
using Simulacity.Renderer.Console;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>A snapshot taken between a change to the world and the next step names nothing that isn't in it.</summary>
public class SnapshotReferenceTests() : InterpreterTest(50, 40, (_, _) => Task.CompletedTask, new AgentTechnique(new AgentOptions()))
{
    private async Task<SimulationSnapshot> SnapshotAsync()
    {
        _publisher.Published.Clear();
        await _interpreter.PublishAsync();
        SimulationSnapshot snapshot = _publisher.Published[^1];

        var segments = snapshot.Roads.Segments.Select(segment => segment.Id).ToHashSet();
        var stops = snapshot.Transit.Stops.Select(stop => stop.Id).ToHashSet();
        var lines = snapshot.Transit.Lines.Select(line => line.Id).ToHashSet();
        foreach (AgentSnapshot agent in snapshot.Agents)
        {
            if (agent.OnRoad is { } road)
            {
                Assert.Contains(road.Segment, segments);
                if (road.Next is { } next)
                {
                    Assert.Contains(next.Segment, segments);
                }
            }

            if (agent.Line is { } line)
            {
                Assert.Contains(line, lines);
            }
        }

        foreach (LineSnapshot line in snapshot.Transit.Lines)
        {
            Assert.All(line.Stops.SelectMany(pattern => pattern), id => Assert.Contains(id, stops));
            Assert.All(line.Routes.SelectMany(route => route), id => Assert.Contains(id, segments));
        }

        foreach (RoadNodeSnapshot node in snapshot.Roads.Nodes)
        {
            Assert.All(node.Signals ?? [], light => Assert.Contains(light.Segment, segments));
            Assert.All(node.Crossings ?? [], crossing => Assert.Contains(crossing.Segment, segments));
        }

        Assert.All(snapshot.Roads.LevelCrossings, crossing =>
        {
            Assert.Contains(crossing.Road, segments);
            Assert.Contains(crossing.Rail, segments);
        });
        return snapshot;
    }

    // Both renderers take the snapshot in, the 3D one as the change arrives after what it showed before.
    private static void Draw(params SimulationSnapshot[] snapshots)
    {
        var tracker = new SnapshotTracker();
        var animator = new AgentAnimator();
        for (int i = 0; i < snapshots.Length; i++)
        {
            animator.Apply(tracker.Next(new ReceivedSnapshot(snapshots[i], i, 0)), i);
            animator.Step(i + 0.5);
            MapView.Draw(snapshots[i], 100, 40);
        }
    }

    private static RoadLocationSnapshot Location(SimulationSnapshot snapshot) =>
        Assert.Single(snapshot.Agents, agent => agent.Kind == AgentSnapshotKind.Vehicle).OnRoad!;

    [Theory]
    [InlineData("road 350,150 350,250")]
    [InlineData("footpath 350,150 350,250")]
    public async Task Splitting_the_road_ahead_gives_the_first_piece_as_the_next_one(string across)
    {
        await RunAllAsync("road 20,200 250,200", "road 250,200 480,200", "agent vehicle 20,200", "send a1 480,200", "step 3");
        SimulationSnapshot before = await SnapshotAsync();

        await RunAllAsync(across);
        SimulationSnapshot after = await SnapshotAsync();

        RoadLocationSnapshot location = Location(after);
        Assert.Equal(Location(before).Segment, location.Segment);
        RoadSegmentSnapshot next = after.Roads.Segments.Single(segment => segment.Id == location.Next!.Segment);
        Assert.Equal((250, 350), (next.Points[0].X, next.Points[^1].X));
        Draw(before, after);
        Draw(after);
    }

    [Theory]
    [InlineData("road 150,150 150,250")]
    [InlineData("footpath 150,150 150,250")]
    public async Task Splitting_the_road_it_is_on_puts_it_on_a_piece(string across)
    {
        await RunAllAsync("road 20,200 480,200", "agent vehicle 20,200", "send a1 480,200", "step 3");
        SimulationSnapshot before = await SnapshotAsync();

        await RunAllAsync(across);
        SimulationSnapshot after = await SnapshotAsync();

        RoadLocationSnapshot location = Location(after);
        RoadSegmentSnapshot on = after.Roads.Segments.Single(segment => segment.Id == location.Segment);
        Assert.Equal(Location(before).Distance, on.Points[0].X - 20 + location.Distance, 6);
        Assert.NotNull(location.Next);
        Assert.False(location.IsLast);
        Draw(before, after);
        Draw(after);
    }

    [Theory]
    [InlineData("remove s1")]
    [InlineData("remove s2")]
    public async Task Removing_a_road_on_the_route_leaves_no_reference_to_it(string remove)
    {
        await RunAllAsync("road 20,200 250,200", "road 250,200 480,200", "agent vehicle 20,200", "send a1 480,200", "step 3");
        SimulationSnapshot before = await SnapshotAsync();

        await RunAllAsync(remove);

        Draw(before, await SnapshotAsync());
    }

    [Fact]
    public async Task Removing_a_stop_or_a_line_leaves_no_reference_to_it()
    {
        await RunAllAsync(
            "road 20,200 480,200", "stop West 60,197", "stop East 440,197", "line bus one West East", "step 20");
        SimulationSnapshot before = await SnapshotAsync();

        await RunAllAsync("remove-stop East");
        SimulationSnapshot without = await SnapshotAsync();
        await RunAllAsync("remove-line one");

        Draw(before, without, await SnapshotAsync());
    }

    [Fact]
    public async Task The_3d_renderer_takes_a_road_it_does_not_know_as_no_road()
    {
        await RunAllAsync("road 20,200 480,200", "agent vehicle 20,200", "send a1 480,200", "step 3");
        SimulationSnapshot snapshot = await SnapshotAsync();
        foreach (bool pullingOut in new[] { false, true })
        {
            Draw(snapshot with
            {
                Agents = [.. snapshot.Agents.Select(agent => agent with
                {
                    CurrentSpeed = 0,
                    OnRoad = new RoadLocationSnapshot(99, true, 0) { IsPullingOut = pullingOut },
                })],
            });
        }
    }
}
