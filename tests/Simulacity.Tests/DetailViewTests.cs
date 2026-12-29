using Simulacity.Contracts;
using Simulacity.Renderer.Console;

namespace Simulacity.Tests;

/// <summary>
/// The close-up view (decision 0068). The map is 6 × 6 cells of 10 m, and the view of all of it is 1.25 m to a row and
/// 0.625 m to a column: 96 columns by 48 rows. Row r has its middle at y = 60 − 1.25 (r + 0.5).
/// </summary>
public class DetailViewTests
{
    private static readonly LandSnapshot Land = new(6, 6, 10, [.. Enumerable.Repeat(LandKind.Ground, 36)], new double[49]);
    private static readonly MapViewport Close = new(0, 60, 1.25);

    [Fact]
    public void It_takes_over_from_the_overview_when_close()
    {
        Assert.False(DetailView.Applies(new MapViewport(0, 60, 5)));
        Assert.True(DetailView.Applies(new MapViewport(0, 60, 2.5)));
    }

    [Fact]
    public void A_road_is_as_wide_as_its_lanes_with_pavements_beside_it()
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (0, 30), (60, 30)));

        string column = Column(Draw(snapshot), 40);

        // 3.75 m of asphalt each side of the middle line, then 2.45 m of pavement.
        Assert.Equal("░░   ─  ░░", column.Trim('.'));
    }

    [Fact]
    public void Lanes_of_one_direction_are_divided_by_a_dashed_line()
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (0, 30), (60, 30)) with { LanesForward = 2 });

        Assert.Contains(Draw(snapshot), row => row.Contains("╌╌╌╌    ╌╌╌╌", StringComparison.Ordinal));
    }

    [Fact]
    public void A_vehicle_is_in_its_lane_and_drawn_at_its_length()
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (0, 30), (60, 30))) with
        {
            Agents =
            [
                new AgentSnapshot(1, AgentSnapshotKind.Vehicle, new Position(30, 30, 0), 0, AgentSnapshotState.Travelling)
                {
                    OnRoad = new RoadLocationSnapshot(1, true, 30),
                },
            ],
        };

        IReadOnlyList<string> map = Draw(snapshot);

        // Going east it keeps to the south of the middle: rows 24 and 25. It is 4.5 m long: 7 columns of 0.625 m.
        Assert.Equal("vvvvvv►", map[25].Substring(41, 7));
        Assert.DoesNotContain(map.Take(24), row => row.Contains('v'));
    }

    [Fact]
    public void A_vehicle_just_past_a_turn_still_lies_back_along_the_way_it_came()
    {
        RoadSegmentSnapshot[] roads = [Road(1, (0, 30), (30, 30)), Road(2, (30, 30), (30, 0)) with { Start = 2, End = 3 }];
        SimulationSnapshot snapshot = Snapshot(
            [new RoadNodeSnapshot(1, roads[0].Points[0]), new RoadNodeSnapshot(2, roads[0].Points[^1]), new RoadNodeSnapshot(3, roads[1].Points[^1])],
            roads) with
        {
            Agents =
            [
                new AgentSnapshot(1, AgentSnapshotKind.Vehicle, new Position(30, 29, 0), -Math.PI / 2, AgentSnapshotState.Travelling)
                {
                    OnRoad = new RoadLocationSnapshot(2, true, 1) { Previous = new RoadLegSnapshot(1, true) },
                },
            ],
        };

        IReadOnlyList<string> map = Draw(snapshot);

        // The road south is at column 48; its back is still west of that lane, on the way in.
        Assert.Contains(map, row => row[..44].Contains('v'));
    }

    [Fact]
    public void A_bus_going_north_is_long_up_the_screen_and_shows_its_line()
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (30, 0), (30, 60))) with
        {
            Agents =
            [
                new AgentSnapshot(1, AgentSnapshotKind.Bus, new Position(30, 40, 0), Math.PI / 2, AgentSnapshotState.Travelling)
                {
                    Length = 12,
                    Line = 1,
                    OnRoad = new RoadLocationSnapshot(1, true, 40),
                },
            ],
            Transit = new TransitSnapshot([], [new LineSnapshot(1, "7", 0, [], [])]),
        };

        // Lane 0 is 1.6 m east of the middle line: column 50. The front is at 40 m: row 16.
        string column = Column(Draw(snapshot), 50);

        Assert.Equal("▲", column.Substring(16, 1));
        Assert.Contains('7', column);
        Assert.InRange(column.Count(c => c is 'b' or '7' or '▲'), 9, 10);
    }

    [Fact]
    public void A_junction_has_a_stop_line_with_each_approach_s_light_and_turn_arrows()
    {
        RoadSegmentSnapshot west = Road(1, (0, 30), (30, 30)) with
        {
            ArrowsForward = [TurnArrowsSnapshot.Left | TurnArrowsSnapshot.Through | TurnArrowsSnapshot.Right],
        };
        SimulationSnapshot snapshot = Snapshot(
            [
                new RoadNodeSnapshot(1, new Position(0, 30, 0)),
                new RoadNodeSnapshot(2, new Position(30, 30, 0))
                {
                    Signals = [new SignalArmSnapshot(1, false, true), new SignalArmSnapshot(2, true, false)],
                },
                new RoadNodeSnapshot(3, new Position(60, 30, 0)),
                new RoadNodeSnapshot(4, new Position(30, 0, 0)),
            ],
            west,
            Road(2, (30, 30), (60, 30)) with { Start = 2, End = 3 },
            Road(3, (30, 0), (30, 30)) with { Start = 4, End = 2 });

        IReadOnlyList<string> map = Draw(snapshot);
        string all = string.Concat(map);

        Assert.Equal(1, all.Count(c => c == MapView.GreenLight));
        Assert.Equal(1, all.Count(c => c == MapView.RedLight));

        // Coming from the west: left is north, so up; straight on is east; right is down.
        Assert.Contains(map, row => row.Contains('↑') && row.Contains('→') && row.Contains('↓'));
    }

    [Theory]
    [InlineData(CrossingKindSnapshot.Zebra, false, '▀')]
    [InlineData(CrossingKindSnapshot.Signalled, false, 'd')]
    [InlineData(CrossingKindSnapshot.Signalled, true, 'w')]
    public void Crossings_are_marked_across_the_road(CrossingKindSnapshot kind, bool walk, char mark)
    {
        SimulationSnapshot snapshot = Snapshot(
            [
                new RoadNodeSnapshot(1, new Position(0, 30, 0)),
                new RoadNodeSnapshot(2, new Position(30, 30, 0))
                {
                    Crossings = [new CrossingSnapshot(1, false, kind, 0) { Walk = walk }],
                },
            ],
            Road(1, (0, 30), (30, 30)));

        Assert.Contains(mark, string.Concat(Draw(snapshot)));
    }

    [Fact]
    public void A_building_fills_the_ground_of_its_cell_that_the_road_leaves()
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (0, 30), (60, 30))) with
        {
            Buildings = [new BuildingSnapshot(1, BuildingKind.Residential, 0, 0), new BuildingSnapshot(2, BuildingKind.Commercial, 2, 3)],
        };

        IReadOnlyList<string> map = Draw(snapshot);

        // The first is clear of the road, so its outline is its whole cell less the inset.
        Assert.Equal("┌────────────┐", map[40].Substring(1, 14));
        Assert.Equal("└────────────┘", map[47].Substring(1, 14));
        Assert.Contains(map.Skip(40), row => row.Contains('R'));

        // The second is beside the road: it keeps off the pavement, which ends 6.2 m north of the road's middle.
        Assert.Contains(map.Take(19), row => row.Contains('C'));
        Assert.Equal('░', map[19][40]);
    }

    [Fact]
    public void A_stop_shows_its_name_and_how_many_wait()
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (0, 30), (60, 30))) with
        {
            Transit = new TransitSnapshot(
                [new StopSnapshot(1, "Market", new Position(10, 23, 0), 0) { Waiting = 3 }], []),
        };

        Assert.Contains(Draw(snapshot), row => row.Contains("H.Market: 3 waiting", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(RoadKindSnapshot.Footpath, ',')]
    [InlineData(RoadKindSnapshot.Rail, '┿')]
    [InlineData(RoadKindSnapshot.Tramway, '┿')]
    public void Paths_and_track_have_characters_of_their_own(RoadKindSnapshot kind, char expected)
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (0, 30), (60, 30)) with { Kind = kind, Pavements = PavementsSnapshot.None });

        Assert.Contains(expected, string.Concat(Draw(snapshot)));
    }

    [Fact]
    public void The_scene_is_kept_while_roads_and_land_stay_the_same()
    {
        var world = Guid.NewGuid();
        SimulationSnapshot first = Snapshot(Road(1, (0, 30), (60, 30))) with { Revisions = new RevisionsSnapshot(world, 1, 1, 1) };
        DetailScene scene = DetailScene.For(first, null);

        Assert.Same(scene, DetailScene.For(first with { Tick = 1 }, scene));
        Assert.NotSame(scene, DetailScene.For(first with { Revisions = new RevisionsSnapshot(world, 1, 2, 1) }, scene));
    }

    [Fact]
    public void Characters_with_colours_of_their_own_keep_them()
    {
        SimulationSnapshot snapshot = Snapshot(Road(1, (0, 30), (60, 30)));
        MapPicture picture = DetailView.Render(snapshot, DetailScene.For(snapshot, null), Close, 96, 48);

        Assert.Contains("\u001b[48;5;239;", HeightShading.For(Land).Colour(picture, 23), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_lines_that_changed_are_written_again()
    {
        var diff = new ScreenDiff();

        Assert.Equal([(0, "a"), (1, "b")], diff.Changes(["a", "b"]));
        Assert.Equal([(1, "c")], diff.Changes(["a", "c"]));
        Assert.Empty(diff.Changes(["a", "c"]));
        diff.Reset();
        Assert.Equal(2, diff.Changes(["a", "c"]).Count);
    }

    private static IReadOnlyList<string> Draw(SimulationSnapshot snapshot) =>
        DetailView.Render(snapshot, DetailScene.For(snapshot, null), Close, 96, 48).Rows;

    private static string Column(IReadOnlyList<string> map, int column) => string.Concat(map.Select(row => row[column]));

    private static RoadSegmentSnapshot Road(int id, (double X, double Y) from, (double X, double Y) to)
    {
        Position[] points = [new(from.X, from.Y, 0), new(to.X, to.Y, 0)];
        return new RoadSegmentSnapshot(id, 1, 2, points, [new(RoadLevelKind.Ground, points)])
        {
            Pavements = PavementsSnapshot.Both,
        };
    }

    private static SimulationSnapshot Snapshot(RoadSegmentSnapshot road) =>
        Snapshot([new RoadNodeSnapshot(1, road.Points[0]), new RoadNodeSnapshot(2, road.Points[^1])], road);

    private static SimulationSnapshot Snapshot(RoadNodeSnapshot[] nodes, params RoadSegmentSnapshot[] roads) =>
        new(0, Land, new RoadsSnapshot(nodes, roads));
}
