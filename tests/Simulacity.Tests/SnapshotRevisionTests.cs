using System.Text.Json;
using System.Text.Json.Nodes;
using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The change counters, playback speed and road locations in snapshots (decision 0033).</summary>
public class SnapshotRevisionTests
{
    private static Simulation NewSimulation() => Instant.Simulation(new World(new LandGrid(5, 5, 10)));

    [Fact]
    public void Nothing_changing_leaves_the_revisions_alone()
    {
        Simulation simulation = NewSimulation();
        RevisionsSnapshot first = SnapshotBuilder.From(simulation).Revisions!;
        simulation.Step();

        Assert.Equal(first, SnapshotBuilder.From(simulation).Revisions);
    }

    [Fact]
    public void Each_part_has_its_own_counter()
    {
        Simulation simulation = NewSimulation();
        RevisionsSnapshot before = SnapshotBuilder.From(simulation).Revisions!;

        simulation.World.SetCornerElevation(1, 1, 3);
        RevisionsSnapshot land = SnapshotBuilder.From(simulation).Revisions!;
        Assert.True(land.Land > before.Land);
        Assert.Equal((before.World, before.Roads, before.Buildings), (land.World, land.Roads, land.Buildings));

        simulation.World.Roads.AddNode(new Point3(0, 0, 0));
        RevisionsSnapshot roads = SnapshotBuilder.From(simulation).Revisions!;
        Assert.True(roads.Roads > land.Roads);
        Assert.Equal((land.Land, land.Buildings), (roads.Land, roads.Buildings));

        simulation.World.AddBuilding(BuildingType.Residential, 3, 3);
        RevisionsSnapshot buildings = SnapshotBuilder.From(simulation).Revisions!;
        Assert.True(buildings.Buildings > roads.Buildings);
        Assert.Equal((roads.Land, roads.Roads), (buildings.Land, buildings.Roads));
    }

    [Fact]
    public void Two_worlds_with_the_same_content_are_told_apart()
    {
        Assert.NotEqual(
            SnapshotBuilder.From(NewSimulation()).Revisions!.World, SnapshotBuilder.From(NewSimulation()).Revisions!.World);
    }

    [Fact]
    public async Task Only_frames_of_a_run_have_a_playback_speed()
    {
        var publisher = new RecordingPublisher();
        var interpreter = new CommandInterpreter(NewSimulation(), publisher, (_, _) => Task.CompletedTask);

        await interpreter.ExecuteAsync("run 3 2");
        Assert.All(publisher.Published, snapshot => Assert.Equal(2, snapshot.PlaybackSpeed));

        publisher.Published.Clear();
        await interpreter.ExecuteAsync("step 3");
        Assert.Null(Assert.Single(publisher.Published).PlaybackSpeed);
    }

    [Fact]
    public void The_new_values_survive_json_and_are_optional()
    {
        SimulationSnapshot snapshot = SnapshotBuilder.From(NewSimulation(), 4) with
        {
            Agents = [new AgentSnapshot(1, AgentSnapshotKind.Vehicle, new Position(0, 0, 0), 0, AgentSnapshotState.Travelling)
            {
                OnRoad = new RoadLocationSnapshot(2, false, 7.5),
            }],
        };

        SimulationSnapshot copy = JsonSerializer.Deserialize<SimulationSnapshot>(JsonSerializer.SerializeToUtf8Bytes(snapshot))!;
        Assert.Equal(snapshot.Revisions, copy.Revisions);
        Assert.Equal(4, copy.PlaybackSpeed);
        Assert.Equal(snapshot.Agents, copy.Agents);

        JsonObject old = JsonSerializer.SerializeToNode(snapshot)!.AsObject();
        Assert.True(old.Remove("Revisions"));
        Assert.True(old.Remove("PlaybackSpeed"));
        Assert.True(old.Remove("VehicleLength"));
        SimulationSnapshot without = JsonSerializer.Deserialize<SimulationSnapshot>(old.ToJsonString())!;
        Assert.Null(without.Revisions);
        Assert.Null(without.PlaybackSpeed);
        Assert.Equal(4.5, without.VehicleLength);
    }
}
