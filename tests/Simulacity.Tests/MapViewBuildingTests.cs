using Simulacity.Contracts;
using Simulacity.Renderer.Console;

namespace Simulacity.Tests;

/// <summary>
/// Drawing buildings (decision 0018). The test map is 4 × 2 cells of 10 m, drawn 8 characters
/// across and 2 down: each cell is two characters wide and one row tall, north at the top.
/// </summary>
public class MapViewBuildingTests
{
    private static readonly LandSnapshot Land = new(4, 2, 10, [.. Enumerable.Repeat(LandKind.Ground, 8)], new double[15]);

    private static SimulationSnapshot Snapshot(params BuildingSnapshot[] buildings) =>
        new(0, Land, new RoadsSnapshot([], [])) { Buildings = buildings };

    [Theory]
    [InlineData(BuildingKind.Residential, 'R')]
    [InlineData(BuildingKind.Commercial, 'C')]
    [InlineData(BuildingKind.Industrial, 'I')]
    public void Each_type_is_drawn_with_its_own_letter_over_the_whole_cell(BuildingKind kind, char glyph)
    {
        IReadOnlyList<string> map = MapView.Draw(Snapshot(new BuildingSnapshot(1, kind, 1, 1)), 100, 100);

        Assert.Equal(["..xx....".Replace('x', glyph), "........"], map);
    }

    [Fact]
    public void Cells_are_counted_from_the_south_west_with_north_at_the_top()
    {
        SimulationSnapshot snapshot = Snapshot(
            new BuildingSnapshot(1, BuildingKind.Residential, 0, 0),
            new BuildingSnapshot(2, BuildingKind.Industrial, 3, 1));

        Assert.Equal(["......II", "RR......"], MapView.Draw(snapshot, 100, 100));
    }

    [Fact]
    public void Neighbouring_buildings_do_not_share_characters()
    {
        SimulationSnapshot snapshot = Snapshot(
            new BuildingSnapshot(1, BuildingKind.Residential, 0, 0),
            new BuildingSnapshot(2, BuildingKind.Commercial, 1, 0),
            new BuildingSnapshot(3, BuildingKind.Industrial, 2, 0));

        Assert.Equal("RRCCII..", MapView.Draw(snapshot, 100, 100)[1]);
    }

    [Fact]
    public void A_building_is_drawn_over_a_road_on_the_ground_and_a_tunnel_but_under_a_bridge_and_a_node()
    {
        Position[] ground = [new(0, 5, 0), new(10, 5, 0)], tunnel = [new(10, 5, -8), new(20, 5, -8)];
        Position[] bridge = [new(20, 5, 8), new(30, 5, 8)];
        RoadSegmentSnapshot[] segments =
        [
            new(1, 1, 2, ground, [new(RoadLevelKind.Ground, ground)]),
            new(2, 3, 4, tunnel, [new(RoadLevelKind.Tunnel, tunnel)]),
            new(3, 5, 6, bridge, [new(RoadLevelKind.Bridge, bridge)]),
        ];
        var snapshot = new SimulationSnapshot(
            0,
            Land,
            new RoadsSnapshot([new(9, new Position(2.5, 5, 0))], segments))
        {
            Buildings = [.. Enumerable.Range(0, 4).Select(x => new BuildingSnapshot(x + 1, BuildingKind.Residential, x, 0))],
        };

        Assert.Equal("oRRR===R", MapView.Draw(snapshot, 100, 100)[1]);
    }

    [Fact]
    public void Zoomed_in_a_building_fills_all_the_characters_of_its_cell()
    {
        // Four rows per cell, so a cell is 4 rows tall and 8 columns wide.
        var view = new MapViewport(0, 20, 2.5);

        IReadOnlyList<string> map = MapView.Draw(Snapshot(new BuildingSnapshot(1, BuildingKind.Commercial, 1, 0)), view, 32, 8);

        Assert.Equal(
            [
                new string('.', 32),
                new string('.', 32),
                new string('.', 32),
                new string('.', 32),
                $"{new string('.', 8)}{new string('C', 8)}{new string('.', 16)}",
                $"{new string('.', 8)}{new string('C', 8)}{new string('.', 16)}",
                $"{new string('.', 8)}{new string('C', 8)}{new string('.', 16)}",
                $"{new string('.', 8)}{new string('C', 8)}{new string('.', 16)}",
            ],
            map);
    }

    [Fact]
    public void Zoomed_out_a_building_smaller_than_a_character_still_gets_one()
    {
        // 40 m per row and 20 m per column: a character is bigger than a cell.
        var view = new MapViewport(0, 20, 40);

        string[] map = [.. MapView.Draw(Snapshot(new BuildingSnapshot(1, BuildingKind.Industrial, 3, 1)), view, 2, 1)];

        Assert.Equal(1, map[0].Count(character => character == 'I'));
        Assert.Equal("." + "I", map[0]);
    }

    [Fact]
    public void A_building_out_of_view_is_not_drawn()
    {
        // The view starts 20 m east of the map's west edge and is 4 columns (5 m each) wide.
        var view = new MapViewport(20, 20, 10);

        IReadOnlyList<string> map = MapView.Draw(Snapshot(new BuildingSnapshot(1, BuildingKind.Residential, 0, 0)), view, 4, 2);

        Assert.Equal(["....", "...."], map);
    }

    [Fact]
    public void A_building_half_in_view_is_cut_off_at_the_edge()
    {
        var view = new MapViewport(5, 20, 10); // 5 m per column: the view starts in the middle of cell 0.

        IReadOnlyList<string> map = MapView.Draw(Snapshot(new BuildingSnapshot(1, BuildingKind.Residential, 0, 1)), view, 4, 2);

        Assert.Equal(["R...", "...."], map);
    }

    [Fact]
    public void Buildings_have_colours_and_a_key_that_matches_the_letters()
    {
        SimulationSnapshot snapshot = Snapshot(
            new BuildingSnapshot(1, BuildingKind.Residential, 0, 0),
            new BuildingSnapshot(2, BuildingKind.Commercial, 1, 0),
            new BuildingSnapshot(3, BuildingKind.Industrial, 2, 0));
        MapPicture picture = MapView.Render(snapshot, MapViewport.Fit(Land, 100, 100), 8, 2);

        string row = HeightShading.For(Land).Colour(picture, 1);
        string stripped = System.Text.RegularExpressions.Regex.Replace(row, "\u001b\\[[0-9;]*m", string.Empty);

        Assert.Equal("RRCCII..", stripped);
        Assert.Contains("\u001b[48;5;33;38;5;15mRR", row);
        Assert.Contains("\u001b[48;5;127;38;5;15mCC", row);
        Assert.Contains("\u001b[48;5;160;38;5;15mII", row);
        Assert.Null(BuildingColours.Of('.'));
        Assert.Equal("Buildings:  R residential  C commercial  I industrial", BuildingColours.Legend().Text);
        Assert.Contains("\u001b[48;5;33;38;5;15mR\u001b[0m residential", BuildingColours.Legend().Coloured);
        Assert.Equal(BuildingColours.Legend().Text.Length, System.Text.RegularExpressions.Regex.Replace(BuildingColours.Legend().Coloured, "\u001b\\[[0-9;]*m", string.Empty).Length);
    }

    [Fact]
    public void A_snapshot_without_buildings_draws_as_before()
    {
        Assert.Equal(["........", "........"], MapView.Draw(new SimulationSnapshot(0, Land, new RoadsSnapshot([], [])), 100, 100));
    }
}
