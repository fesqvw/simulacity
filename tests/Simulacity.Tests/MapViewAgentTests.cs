using System.Text.RegularExpressions;
using Simulacity.Contracts;
using Simulacity.Renderer.Console;

namespace Simulacity.Tests;

/// <summary>
/// Drawing agents and the info line above the map (decision 0019). The test map is 4 × 2 cells of
/// 10 m, drawn 8 characters across and 2 down: a character is 5 m wide and 10 m tall, north at the top.
/// </summary>
public class MapViewAgentTests
{
    private static readonly LandSnapshot Land = new(4, 2, 10, [.. Enumerable.Repeat(LandKind.Ground, 8)], new double[15]);

    private static AgentSnapshot Agent(int id, AgentSnapshotKind kind, double x, double y, double z = 0) =>
        new(id, kind, new Position(x, y, z), 0, AgentSnapshotState.Travelling);

    private static SimulationSnapshot Snapshot(params AgentSnapshot[] agents) =>
        new(0, Land, new RoadsSnapshot([], [])) { Agents = agents };

    [Fact]
    public void A_person_and_a_vehicle_are_drawn_as_p_and_v_at_their_position_with_north_at_the_top()
    {
        SimulationSnapshot snapshot = Snapshot(
            Agent(1, AgentSnapshotKind.Person, 12, 5),
            Agent(2, AgentSnapshotKind.Vehicle, 37, 15));

        Assert.Equal([".......v", "..p....."], MapView.Draw(snapshot, 100, 100));
    }

    [Fact]
    public void Agents_are_drawn_over_roads_buildings_bridges_and_nodes()
    {
        Position[] ground = [new(0, 5, 0), new(40, 5, 0)], bridge = [new(0, 15, 8), new(40, 15, 8)];
        var snapshot = new SimulationSnapshot(
            0,
            Land,
            new RoadsSnapshot(
                [new(1, new Position(2, 5, 0))],
                [
                    new(1, 1, 2, ground, [new(RoadLevelKind.Ground, ground)]),
                    new(2, 3, 4, bridge, [new(RoadLevelKind.Bridge, bridge)]),
                ]))
        {
            Buildings = [new BuildingSnapshot(1, BuildingKind.Industrial, 3, 0)],
            Agents =
            [
                Agent(1, AgentSnapshotKind.Person, 2, 5), // On the node.
                Agent(2, AgentSnapshotKind.Vehicle, 22, 5), // On the road.
                Agent(3, AgentSnapshotKind.Person, 37, 5), // In the building's cell.
                Agent(4, AgentSnapshotKind.Vehicle, 12, 15), // On the bridge.
            ],
        };

        Assert.Equal(["==v=====", "p###v#Ip"], MapView.Draw(snapshot, 100, 100));
    }

    [Fact]
    public void A_vehicle_is_drawn_over_a_person_in_the_same_character_whatever_their_order()
    {
        SimulationSnapshot personFirst = Snapshot(Agent(1, AgentSnapshotKind.Person, 12, 5), Agent(2, AgentSnapshotKind.Vehicle, 13, 5));
        SimulationSnapshot vehicleFirst = Snapshot(Agent(1, AgentSnapshotKind.Vehicle, 12, 5), Agent(2, AgentSnapshotKind.Person, 13, 5));

        Assert.Equal("..v.....", MapView.Draw(personFirst, 100, 100)[1]);
        Assert.Equal("..v.....", MapView.Draw(vehicleFirst, 100, 100)[1]);
    }

    [Theory]
    [InlineData(0, 0, "........", "p.......")]
    [InlineData(40, 20, ".......p", "........")]
    [InlineData(-1, 5, "........", "........")]
    [InlineData(20, 21, "........", "........")]
    public void Agents_on_the_map_edge_are_drawn_and_agents_off_the_map_are_not(double x, double y, string north, string south)
    {
        Assert.Equal([north, south], MapView.Draw(Snapshot(Agent(1, AgentSnapshotKind.Person, x, y)), 100, 100));
    }

    [Fact]
    public void An_agent_is_drawn_whatever_its_state_and_height()
    {
        var states = new[] { AgentSnapshotState.Idle, AgentSnapshotState.Travelling, AgentSnapshotState.Arrived };
        SimulationSnapshot snapshot = Snapshot([.. states.Select((state, index) =>
            new AgentSnapshot(index + 1, AgentSnapshotKind.Person, new Position((index * 10) + 2, 5, -8), 0, state))]);

        Assert.Equal("p.p.p...", MapView.Draw(snapshot, 100, 100)[1]);
    }

    [Fact]
    public void Agents_are_cut_off_at_the_edge_of_a_zoomed_in_view()
    {
        var view = new MapViewport(20, 20, 10); // The view starts 20 m east of the west edge, 5 m a column.

        IReadOnlyList<string> map = MapView.Draw(
            Snapshot(Agent(1, AgentSnapshotKind.Person, 10, 5), Agent(2, AgentSnapshotKind.Vehicle, 21, 15)),
            view,
            4,
            2);

        Assert.Equal(["v...", "...."], map);
    }

    [Fact]
    public void Agents_have_colours_and_a_key_that_matches_the_letters()
    {
        SimulationSnapshot snapshot = Snapshot(Agent(1, AgentSnapshotKind.Person, 2, 5), Agent(2, AgentSnapshotKind.Vehicle, 12, 5));
        MapPicture picture = MapView.Render(snapshot, MapViewport.Fit(Land, 100, 100), 8, 2);

        string row = HeightShading.For(Land).Colour(picture, 1);

        Assert.Equal("p.v.....", Regex.Replace(row, "\u001b\\[[0-9;]*m", string.Empty));
        Assert.Contains("\u001b[48;5;226;38;5;16mp\u001b[", row);
        Assert.Contains("\u001b[48;5;51;38;5;16mv\u001b[", row);
        Assert.Equal((226, 16), AgentColours.Of(MapView.Person));
        Assert.Equal((51, 16), AgentColours.Of(MapView.Vehicle));
        Assert.Null(AgentColours.Of('.'));
        Assert.Null(AgentColours.Of(MapView.Residential));
        Assert.Equal("Agents:  p person  v vehicle  q held-up vehicle  b bus  t tram  r train", AgentColours.Legend().Text);
        Assert.Contains("\u001b[48;5;226;38;5;16mp\u001b[0m person", AgentColours.Legend().Coloured);
        Assert.Equal(AgentColours.Legend().Text.Length, Regex.Replace(AgentColours.Legend().Coloured, "\u001b\\[[0-9;]*m", string.Empty).Length);
    }

    [Fact]
    public void The_agent_colours_differ_from_each_other_and_from_the_building_colours()
    {
        var all = new[] { MapView.Person, MapView.Vehicle, MapView.Residential, MapView.Commercial, MapView.Industrial };
        int?[] backgrounds =
        [
            AgentColours.Of(MapView.Person)?.Background,
            AgentColours.Of(MapView.Vehicle)?.Background,
            BuildingColours.Of(MapView.Residential)?.Background,
            BuildingColours.Of(MapView.Commercial)?.Background,
            BuildingColours.Of(MapView.Industrial)?.Background,
        ];

        Assert.Equal(all.Length, backgrounds.Distinct().Count());
        Assert.DoesNotContain(null, backgrounds);
    }

    [Fact]
    public void The_info_line_gives_the_agent_count_how_many_are_travelling_and_the_simulated_time()
    {
        SimulationSnapshot snapshot = new SimulationSnapshot(3725, Land, new RoadsSnapshot([], []))
        {
            Agents =
            [
                new AgentSnapshot(1, AgentSnapshotKind.Person, new Position(0, 0, 0), 0, AgentSnapshotState.Travelling),
                new AgentSnapshot(2, AgentSnapshotKind.Person, new Position(0, 0, 0), 0, AgentSnapshotState.Idle),
                new AgentSnapshot(3, AgentSnapshotKind.Vehicle, new Position(0, 0, 0), 0, AgentSnapshotState.Travelling),
                new AgentSnapshot(4, AgentSnapshotKind.Vehicle, new Position(0, 0, 0), 0, AgentSnapshotState.Arrived),
            ],
        };

        string info = InfoLine.Describe(snapshot, 20, 10, 10);

        Assert.StartsWith("Tick 3725   Elapsed 1:02:05   Agents: 4 (2 travelling)   ", info, StringComparison.Ordinal);
        Assert.Contains("Agents: 4 (2 travelling)", info, StringComparison.Ordinal);
        Assert.EndsWith("View centre (20, 10) m, 10 m per row", info, StringComparison.Ordinal);
    }

    [Fact]
    public void The_info_line_with_no_agents_says_so_and_uses_the_tick_length_for_the_time()
    {
        SimulationSnapshot snapshot = new SimulationSnapshot(90, Land, new RoadsSnapshot([], [])) { TickSeconds = 0.5 };

        string info = InfoLine.Describe(snapshot, 0, 0, 2.5);

        Assert.Contains("Elapsed 0:00:45", info, StringComparison.Ordinal);
        Assert.Contains("Agents: 0 (0 travelling)", info, StringComparison.Ordinal);
        Assert.Contains("Buildings: 0", info, StringComparison.Ordinal);
        Assert.EndsWith("2.5 m per row", info, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "0:00:00")]
    [InlineData(59.9, "0:00:59")]
    [InlineData(60, "0:01:00")]
    [InlineData(3600, "1:00:00")]
    [InlineData(86399, "23:59:59")]
    [InlineData(90000, "25:00:00")]
    [InlineData(-5, "0:00:00")]
    public void Simulated_time_is_written_as_hours_minutes_and_seconds(double seconds, string expected)
    {
        Assert.Equal(expected, InfoLine.FormatTime(seconds));
    }
}
