using System.Text.Json;
using System.Text.Json.Nodes;
using Simulacity.Contracts;

namespace Simulacity.Tests;

/// <summary>What snapshots look like as JSON on the pipe (decisions 0010, 0018 and 0019).</summary>
public class SnapshotContractTests
{
    private static SimulationSnapshot Snapshot(params BuildingSnapshot[] buildings) =>
        new(4, new LandSnapshot(1, 1, 10, [LandKind.Ground], [0, 0, 0, 0]), new RoadsSnapshot([], []))
        {
            Buildings = buildings,
        };

    [Fact]
    public void A_snapshot_without_buildings_has_an_empty_list()
    {
        Assert.Empty(new SimulationSnapshot(0, new LandSnapshot(1, 1, 10, [LandKind.Ground], [0, 0, 0, 0]), new RoadsSnapshot([], [])).Buildings);
    }

    [Fact]
    public void Buildings_survive_a_round_trip_through_json()
    {
        SimulationSnapshot snapshot = Snapshot(
            new BuildingSnapshot(1, BuildingKind.Residential, 0, 0),
            new BuildingSnapshot(4, BuildingKind.Commercial, 2, 7),
            new BuildingSnapshot(9, BuildingKind.Industrial, 5, 1));

        SimulationSnapshot? copy = JsonSerializer.Deserialize<SimulationSnapshot>(JsonSerializer.SerializeToUtf8Bytes(snapshot));

        Assert.NotNull(copy);
        Assert.Equal(snapshot.Buildings, copy.Buildings);
    }

    [Fact]
    public void A_snapshot_from_before_buildings_still_deserialises_with_none()
    {
        string old = Without(Snapshot(new BuildingSnapshot(1, BuildingKind.Residential, 0, 0)), "Buildings", "Agents", "TickSeconds");
        Assert.DoesNotContain("Buildings", old, StringComparison.Ordinal);

        SimulationSnapshot? snapshot = JsonSerializer.Deserialize<SimulationSnapshot>(old);

        Assert.NotNull(snapshot);
        Assert.Equal(4, snapshot.Tick);
        Assert.Empty(snapshot.Buildings);
    }

    [Fact]
    public void A_snapshot_without_agents_has_an_empty_list_and_ticks_of_one_second()
    {
        var snapshot = new SimulationSnapshot(0, new LandSnapshot(1, 1, 10, [LandKind.Ground], [0, 0, 0, 0]), new RoadsSnapshot([], []));

        Assert.Empty(snapshot.Agents);
        Assert.Equal(1, snapshot.TickSeconds);
    }

    [Fact]
    public void Agents_and_the_tick_length_survive_a_round_trip_through_json()
    {
        SimulationSnapshot snapshot = Snapshot() with
        {
            Agents =
            [
                new AgentSnapshot(1, AgentSnapshotKind.Person, new Position(1.5, 2.5, 3), 0.25, AgentSnapshotState.Travelling),
                new AgentSnapshot(7, AgentSnapshotKind.Vehicle, new Position(-4, 0, -8), -3.1, AgentSnapshotState.Arrived),
                new AgentSnapshot(8, AgentSnapshotKind.Vehicle, new Position(0, 0, 0), 0, AgentSnapshotState.Idle),
            ],
            TickSeconds = 0.25,
        };

        SimulationSnapshot? copy = JsonSerializer.Deserialize<SimulationSnapshot>(JsonSerializer.SerializeToUtf8Bytes(snapshot));

        Assert.NotNull(copy);
        Assert.Equal(snapshot.Agents, copy.Agents);
        Assert.Equal(0.25, copy.TickSeconds);
    }

    [Fact]
    public void A_snapshot_from_before_agents_still_deserialises_with_none_and_one_second_ticks()
    {
        SimulationSnapshot withAgents = Snapshot(new BuildingSnapshot(1, BuildingKind.Residential, 0, 0)) with
        {
            Agents = [new AgentSnapshot(1, AgentSnapshotKind.Person, new Position(0, 0, 0), 0, AgentSnapshotState.Idle)],
            TickSeconds = 5,
        };
        string old = Without(withAgents, "Agents", "TickSeconds");
        Assert.DoesNotContain("Agents", old, StringComparison.Ordinal);
        Assert.Contains("Buildings", old, StringComparison.Ordinal);

        SimulationSnapshot? snapshot = JsonSerializer.Deserialize<SimulationSnapshot>(old);

        Assert.NotNull(snapshot);
        Assert.Single(snapshot.Buildings);
        Assert.Empty(snapshot.Agents);
        Assert.Equal(1, snapshot.TickSeconds);
    }

    [Fact]
    public void A_null_list_of_agents_counts_as_none()
    {
        string json = JsonSerializer.Serialize(Snapshot()).Replace("\"Agents\":[]", "\"Agents\":null", StringComparison.Ordinal);
        Assert.Contains("\"Agents\":null", json, StringComparison.Ordinal);

        Assert.Empty(JsonSerializer.Deserialize<SimulationSnapshot>(json)!.Agents);
    }

    /// <summary>The snapshot as JSON, as a sender that didn't know the given properties would have written it.</summary>
    private static string Without(SimulationSnapshot snapshot, params string[] properties)
    {
        JsonObject json = JsonSerializer.SerializeToNode(snapshot)!.AsObject();
        foreach (string property in properties)
        {
            Assert.True(json.Remove(property), $"{property} wasn't in the JSON.");
        }

        return json.ToJsonString();
    }

    [Fact]
    public void A_null_list_of_buildings_counts_as_none()
    {
        string json = JsonSerializer.Serialize(Snapshot()).Replace("\"Buildings\":[]", "\"Buildings\":null", StringComparison.Ordinal);
        Assert.Contains("\"Buildings\":null", json, StringComparison.Ordinal);

        Assert.Empty(JsonSerializer.Deserialize<SimulationSnapshot>(json)!.Buildings);
    }
}
