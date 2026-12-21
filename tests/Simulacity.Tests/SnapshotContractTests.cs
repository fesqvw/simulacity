using System.Text.Json;
using Simulacity.Contracts;

namespace Simulacity.Tests;

/// <summary>What snapshots look like as JSON on the pipe (decisions 0010 and 0018).</summary>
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
        string json = JsonSerializer.Serialize(Snapshot(new BuildingSnapshot(1, BuildingKind.Residential, 0, 0)));
        string old = json[..json.LastIndexOf(",\"Buildings\"", StringComparison.Ordinal)] + "}";
        Assert.DoesNotContain("Buildings", old, StringComparison.Ordinal);

        SimulationSnapshot? snapshot = JsonSerializer.Deserialize<SimulationSnapshot>(old);

        Assert.NotNull(snapshot);
        Assert.Equal(4, snapshot.Tick);
        Assert.Empty(snapshot.Buildings);
    }

    [Fact]
    public void A_null_list_of_buildings_counts_as_none()
    {
        string json = JsonSerializer.Serialize(Snapshot()).Replace("\"Buildings\":[]", "\"Buildings\":null", StringComparison.Ordinal);
        Assert.Contains("\"Buildings\":null", json, StringComparison.Ordinal);

        Assert.Empty(JsonSerializer.Deserialize<SimulationSnapshot>(json)!.Buildings);
    }
}
