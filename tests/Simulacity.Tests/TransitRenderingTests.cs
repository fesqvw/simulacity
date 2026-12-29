using System.Text.Json;
using Simulacity.Contracts;
using Simulacity.Renderer.Console;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>Stops, lines and buses as the renderers get and draw them (decision 0050).</summary>
public class TransitRenderingTests : InterpreterTest
{
    public TransitRenderingTests()
        : base(8, 4)
    {
    }

    // A street along y = 20, a line with a stop each end, and its first bus waiting at the first.
    private async Task<SimulationSnapshot> SnapshotAsync()
    {
        await RunAllAsync("road 0,20 80,20", "stop A 20,17", "stop B 60,17", "line bus 7 A B", "step 1");
        return _publisher.Published[^1];
    }

    [Fact]
    public async Task The_console_draws_stops_as_H_buses_as_b_and_routes_in_the_lines_digit_on_request()
    {
        SimulationSnapshot snapshot = await SnapshotAsync();
        var view = new MapViewport(0, 40, 4);

        MapPicture plain = MapView.Render(snapshot, view, 40, 10);
        MapPicture routes = MapView.Render(snapshot, view, 40, 10, showRoutes: true);

        string map = string.Join('\n', plain.Rows);
        Assert.Equal(2, map.Count(c => c == MapView.Stop));
        Assert.Contains(MapView.Bus, map);
        Assert.DoesNotContain('1', map);
        Assert.Contains('1', string.Join('\n', routes.Rows));
        int colour = Assert.Single(snapshot.Transit.Lines).Colour;
        (int row, int column) = (from r in Enumerable.Range(0, 10)
                                 from c in Enumerable.Range(0, 40)
                                 where plain.Rows[r][c] == MapView.Bus
                                 select (r, c)).First();
        Assert.Equal(colour, plain.Lines![row, column]);
    }

    [Fact]
    public async Task The_console_names_the_lines_and_counts_them()
    {
        SimulationSnapshot snapshot = await SnapshotAsync();

        Assert.Contains("1 line 7: A-B", TransitKey.Legend(snapshot.Transit, showRoutes: false).Text);
        Assert.Contains("Bus lines: 1   Stops: 2", InfoLine.Describe(snapshot, 0, 0, 10));
    }

    [Fact]
    public async Task A_snapshot_keeps_its_stops_and_lines_when_sent()
    {
        SimulationSnapshot snapshot = await SnapshotAsync();

        SimulationSnapshot copy = JsonSerializer.Deserialize<SimulationSnapshot>(JsonSerializer.SerializeToUtf8Bytes(snapshot))!;

        Assert.Equal(snapshot.Transit.Stops, copy.Transit.Stops);
        LineSnapshot line = Assert.Single(copy.Transit.Lines);
        Assert.Equal("7", line.Name);
        Assert.Equal([1, 2], line.Stops[0]);
        Assert.Equal([1], line.Routes[0]);
        Assert.True(Assert.Single(copy.Agents).IsAtStop);
        Assert.Equal(snapshot.Revisions, copy.Revisions);
    }

    [Fact]
    public async Task The_3D_renderer_draws_a_waiting_bus_in_the_lay_by_and_shapes_for_stops_and_routes()
    {
        SimulationSnapshot snapshot = await SnapshotAsync();
        var terrain = new TerrainSurface(snapshot.Land);
        var tracker = new SnapshotTracker();
        var animator = new AgentAnimator();

        animator.Apply(tracker.Next(new ReceivedSnapshot(snapshot, 0, 1)), 0);
        AgentPose bus = Assert.Single(animator.Step(0));

        Assert.Equal(12, bus.Length);
        Assert.Equal(20, bus.Front.X, 3);
        Assert.Equal(20 - RoadDimensions.LaneCentre(1), bus.Front.Y, 3); // Beside the lane, on the stop's side.

        var stops = new MeshData();
        var routes = new MeshData();
        TransitGeometry.AddStop(stops, new MapFrame(snapshot.Land), terrain, snapshot.Transit.Stops[0], [0]);
        TransitGeometry.AddRoutes(routes, new MapFrame(snapshot.Land), terrain, snapshot);
        Assert.False(stops.IsEmpty);
        Assert.False(routes.IsEmpty);
    }

    [Fact]
    public async Task The_console_draws_track_tram_stops_and_trams_apart_from_bus_ones()
    {
        await RunAllAsync(
            "road 0,20 80,20 tram", "tramway 0,35 80,35", "road 0,10 80,10",
            "stop A 37,17 mode=tram", "stop B 65,17 mode=tram", "stop C 40,7", "line tram 7 A B", "step 1");
        SimulationSnapshot snapshot = _publisher.Published[^1];

        string map = string.Concat(MapView.Draw(snapshot, 80, 20));

        Assert.All(new[] { '"', ';', 'h', 't', 'H' }, symbol => Assert.Contains(symbol, map));
        string key = TransitKey.Legend(snapshot.Transit, showRoutes: false).Text;
        Assert.Contains("H bus stop", key);
        Assert.Contains("h tram stop", key);
        Assert.Contains("Tram lines: 1", InfoLine.Describe(snapshot, 0, 0, 1));
    }

    [Fact]
    public void A_trams_rear_section_follows_its_joint_round_a_corner()
    {
        var east = new System.Numerics.Vector3(1, 0, 0);
        var north = new System.Numerics.Vector3(0, 0, -1);

        System.Numerics.Vector3 straight = TramShape.RearEnd(default, east, null, 15);
        System.Numerics.Vector3 turning = TramShape.RearEnd(north, north, straight, 15);

        Assert.Equal(new System.Numerics.Vector3(-15, 0, 0), straight);
        Assert.Equal(15, System.Numerics.Vector3.Distance(turning, north), 3);
        Assert.InRange(turning.X, -15, -14.9f);
        Assert.Equal(new System.Numerics.Vector3(0, 0, -15), TramShape.RearEnd(default, -north, straight + (east * 100), 15));
    }
}
