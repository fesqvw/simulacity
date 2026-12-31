using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Demand;
using Simulacity.Core.Land;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;
using Simulacity.Import.Osm;

namespace Simulacity.Tests;

[Collection(TimingCollection.Name)]
public class OsmAreaTests
{
    private const string Street = "highway=residential";

    private static World Load(ImportResult result) => World.Load(result.Map, out _);

    private static LandType At(World world, double x, double y) => world.Land[(int)(x / 10), (int)(y / 10)];

    private static List<Building> Buildings(World world) => [.. world.Buildings.All.OrderBy(b => b.Id.Value)];

    // A street from west to east along y = 250, with nodes 1 and 2.
    private static OsmFixture Town() => new OsmFixture().Node(1, 50, 250).Node(2, 450, 250).Way(Street, 1, 2);

    // Four nodes from first, anticlockwise from the south-west, and a closed way round them.
    private static OsmFixture Box(OsmFixture fixture, long first, double west, double south, double east, double north, string tags) =>
        fixture.Node(first, west, south).Node(first + 1, east, south).Node(first + 2, east, north).Node(first + 3, west, north)
            .Way(tags, first, first + 1, first + 2, first + 3, first);

    [Fact]
    public void Water_is_the_cells_whose_middles_it_covers()
    {
        World world = Load(Box(Town(), 10, 100, 100, 142, 130, "natural=water").Import());

        Assert.Equal(LandType.Water, At(world, 105, 105));
        Assert.Equal(LandType.Water, At(world, 135, 125));
        Assert.Equal(LandType.Ground, At(world, 145, 105));
        Assert.Equal(LandType.Ground, At(world, 105, 135));
    }

    [Fact]
    public void A_multipolygon_is_joined_up_from_its_ways_and_keeps_its_island()
    {
        // The outline is in two ways, one drawn backwards, and the island in one.
        OsmFixture fixture = Town()
            .Node(10, 100, 50).Node(11, 200, 50).Node(12, 200, 150).Node(13, 100, 150)
            .Way("", 10, 11, 12).Way("", 10, 13, 12);
        Box(fixture, 20, 130, 80, 170, 120, "");
        World world = Load(fixture.Relation("type=multipolygon;natural=water", (2, "outer"), (3, "outer"), (4, "inner")).Import());

        Assert.Equal(LandType.Water, At(world, 105, 55));
        Assert.Equal(LandType.Water, At(world, 195, 145));
        Assert.Equal(LandType.Ground, At(world, 155, 105));
    }

    [Fact]
    public void A_river_whose_outline_is_cut_at_the_edge_is_closed_across()
    {
        // Two banks and nothing to join them.
        World world = Load(Town()
            .Node(10, 100, -20).Node(11, 100, 200).Node(12, 160, -20).Node(13, 160, 200)
            .Way("", 10, 11).Way("", 12, 13)
            .Relation("type=multipolygon;waterway=riverbank", (2, "outer"), (3, "outer"))
            .Import());

        Assert.Equal(LandType.Water, At(world, 105, 5));
        Assert.Equal(LandType.Water, At(world, 155, 195));
        Assert.Equal(LandType.Ground, At(world, 95, 105));
        Assert.Equal(LandType.Ground, At(world, 165, 105));
    }

    [Fact]
    public void A_canal_drawn_as_a_line_is_water_as_wide_as_it_says()
    {
        ImportResult result = Town()
            .Node(10, 105, 0).Node(11, 105, 200).Node(12, 300, 0).Node(13, 300, 200)
            .Way("waterway=canal;width=30", 10, 11).Way("waterway=ditch", 12, 13)
            .Import();
        World world = Load(result);

        Assert.Equal(LandType.Water, At(world, 95, 105));
        Assert.Equal(LandType.Water, At(world, 115, 105));
        Assert.Equal(LandType.Ground, At(world, 125, 105));
        Assert.Equal(LandType.Ground, At(world, 300, 105));
    }

    [Fact]
    public void Waterways_reaching_far_outside_the_area_cost_only_what_is_inside()
    {
        // Nodes are wherever the file puts them: here 10,000 km off each side.
        OsmFixture fixture = Town().Node(10, -10_000_000, 105).Node(11, 10_000_000, 105);
        for (int i = 0; i < 100; i++)
        {
            fixture.Way("waterway=river", 10, 11);
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        World world = Load(fixture.Import());

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"It took {clock.Elapsed}.");
        Assert.All(Enumerable.Range(0, 50), x => Assert.Equal(LandType.Water, world.Land[x, 10]));
    }

    [Fact]
    public void A_bridge_keeps_the_water_under_it_and_a_road_on_the_ground_drains_it()
    {
        OsmFixture fixture = new OsmFixture()
            .Node(1, 50, 250).Node(2, 180, 250).Node(3, 320, 250).Node(4, 450, 250)
            .Node(5, 50, 105).Node(6, 450, 105)
            .Way(Street, 1, 2).Way("highway=residential;bridge=yes", 2, 3).Way(Street, 3, 4).Way(Street, 5, 6);
        ImportResult result = Box(fixture, 10, 200, 0, 300, 400, "natural=water").Import();
        World world = Load(result);

        Assert.Equal(LandType.Water, At(world, 255, 245));
        Assert.Equal(LandType.Ground, At(world, 255, 105)); // No bridge was mapped there.
        Assert.Equal(LandType.Water, At(world, 255, 125));
        Assert.True(result.Report.Count(ReportKind.Changed, "cells of water left dry, as a road or path runs on the ground there") > 0);
        Assert.Contains(world.Roads.Segments, s => world.StretchesOf(s.Id).Any(stretch => stretch.Level == RoadLevel.Bridge));
    }

    [Fact]
    public void A_narrow_canal_between_quays_stays_unbroken()
    {
        // Quays 20 m apart along x = 101 and 121, and the canal halfway, 6 m wide.
        World world = Load(Town()
            .Node(10, 101, 0).Node(11, 101, 200).Node(12, 121, 0).Node(13, 121, 200).Node(14, 111, 0).Node(15, 111, 200)
            .Way(Street, 10, 11).Way(Street, 12, 13).Way("waterway=canal;width=6", 14, 15)
            .Import());

        for (int y = 0; y < 20; y++)
        {
            Assert.Equal(LandType.Water, At(world, 115, (y * 10) + 5));
        }
    }

    [Fact]
    public void Paths_below_the_street_in_the_open_are_left_out()
    {
        ImportResult result = Town().Node(3, 50, 300).Node(4, 450, 300).Way("highway=footway;layer=-1", 3, 4).Import();

        Assert.Equal(1, result.Report.Count(
            ReportKind.Dropped, "paths below the street that are not in a tunnel, such as wharves along canals"));
        Assert.Single(result.Map.Segments);
    }

    [Theory]
    [InlineData("building=house", BuildingType.Residential)]
    [InlineData("building=retail", BuildingType.Commercial)]
    [InlineData("building=yes;shop=bakery", BuildingType.Commercial)]
    [InlineData("building=warehouse", BuildingType.Industrial)]
    [InlineData("building=yes", BuildingType.Residential)]
    public void A_buildings_tags_say_what_it_is_for(string tags, BuildingType type)
    {
        ImportResult result = Box(Town(), 10, 102, 102, 108, 108, tags).Import();
        World world = Load(result);

        string named = type == BuildingType.Industrial ? "an industrial" : $"a {type.ToString().ToLowerInvariant()}";
        Assert.Equal(1, result.Report.Count(ReportKind.Note, $"cells with {named} building"));
        Building building = Assert.Single(Buildings(world));
        Assert.Equal((type, 10, 10), (building.Type, building.X, building.Y));
    }

    [Fact]
    public void A_building_that_does_not_say_takes_the_land_use_round_it()
    {
        OsmFixture fixture = Box(Town(), 10, 102, 102, 108, 108, "building=yes");
        World world = Load(Box(fixture, 20, 50, 50, 200, 200, "landuse=industrial").Import());

        Assert.Equal(BuildingType.Industrial, Assert.Single(Buildings(world)).Type);
    }

    [Fact]
    public void A_large_building_takes_the_cells_it_covers_and_shares_out_its_floors()
    {
        // 40 by 20 m and 5 floors is 4000 m² of floor: at 50 m² a resident, 80 over 8 cells.
        World world = Load(Box(Town(), 10, 100, 100, 140, 120, "building=apartments;building:levels=5").Import());

        Assert.Equal(8, world.Buildings.Count);
        Assert.All(Buildings(world), b => Assert.Equal(10, b.Residents));
    }

    [Fact]
    public void Small_neighbours_in_one_cell_make_one_building_with_room_for_both()
    {
        OsmFixture fixture = Box(Town(), 10, 101, 101, 105, 109, "building=house;building:levels=5");
        World world = Load(Box(fixture, 20, 105, 101, 109, 109, "building=house;building:levels=5").Import());

        Assert.Equal(6, Assert.Single(Buildings(world)).Residents); // 2 × 32 m² × 5 / 50.
    }

    [Fact]
    public void A_building_on_a_road_moves_beside_it_and_sheds_are_left_out()
    {
        // A second street runs through the middle of the house's cell.
        OsmFixture fixture = Town().Node(3, 50, 305).Node(4, 450, 305).Way(Street, 3, 4);
        Box(fixture, 10, 101, 301, 109, 309, "building=house");
        ImportResult result = Box(fixture, 20, 200, 100, 210, 110, "building=shed").Import();
        World world = Load(result);

        Building building = Assert.Single(Buildings(world));
        Assert.NotEqual(30, building.Y);
        Assert.InRange(building.Y, 29, 31);
        Assert.Equal(1, result.Report.Count(ReportKind.Dropped, "sheds, garages, roofs and other small or empty buildings"));
    }

    [Fact]
    public void A_building_of_a_multipolygon_leaves_its_courtyard_open()
    {
        OsmFixture fixture = Box(Box(Town(), 10, 100, 100, 150, 150, ""), 20, 110, 110, 140, 140, "");
        World world = Load(fixture.Relation("type=multipolygon;building=yes", (2, "outer"), (3, "inner")).Import());

        Assert.Equal(16, world.Buildings.Count);
        Assert.False(world.Buildings.TryGetAt(12, 12, out _));
    }

    [Fact]
    public void A_way_listed_twice_in_a_multipolygon_does_not_cancel_itself()
    {
        OsmFixture fixture = Box(Town(), 10, 100, 100, 140, 140, "");
        World world = Load(fixture.Relation("type=multipolygon;building=yes", (2, "outer"), (2, "outer")).Import());

        Assert.Equal(16, world.Buildings.Count);
    }

    [Fact]
    public void A_land_use_with_part_of_its_outline_missing_does_not_outrank_a_smaller_one_inside_it()
    {
        // The large residential area is open along the west: the way there isn't in the file.
        OsmFixture fixture = Box(Town(), 10, 102, 102, 108, 108, "building=yes")
            .Node(20, 20, 20).Node(21, 220, 20).Node(22, 220, 220).Node(23, 20, 220)
            .Way("", 20, 21, 22).Way("", 22, 23);
        Box(fixture, 30, 90, 90, 130, 130, "landuse=retail");
        World world = Load(fixture.Relation("type=multipolygon;landuse=residential", (3, "outer"), (4, "outer"), (99, "outer")).Import());

        Assert.Equal(BuildingType.Commercial, Assert.Single(Buildings(world)).Type);
    }

    [Fact]
    public void A_building_with_part_of_its_outline_missing_still_has_its_size()
    {
        OsmFixture fixture = Town()
            .Node(10, 100, 100).Node(11, 140, 100).Node(12, 140, 120).Node(13, 100, 120)
            .Way("", 10, 11, 12).Way("", 12, 13);
        World world = Load(fixture.Relation("type=multipolygon;building=apartments;building:levels=5", (2, "outer"), (3, "outer")).Import());

        Assert.Equal(8, world.Buildings.Count);
        Assert.All(Buildings(world), b => Assert.Equal(10, b.Residents));
    }

    [Fact]
    public void The_same_areas_are_read_from_pbf()
    {
        OsmFixture fixture = Box(Box(Town(), 10, 100, 100, 150, 150, ""), 20, 200, 100, 220, 120, "building=retail");
        fixture.Relation("type=multipolygon;natural=water", (2, "outer"));

        OsmData data = OsmReader.Read(new MemoryStream(fixture.Pbf()));
        MapData map = OsmImporter.Import(data, new ImportOptions { Box = OsmFixture.Box }).Map;
        MapData xml = fixture.Import().Map;

        Assert.Single(data.Areas);
        Assert.Equal(xml.Land.Cells, map.Land.Cells);
        Assert.Equal(xml.Buildings, map.Buildings);
        Assert.Equal(4, map.Buildings.Count);
    }

    [Fact]
    public void Capacities_are_kept_in_a_saved_map_and_used_by_commuters()
    {
        MapData map = Box(Town(), 10, 100, 260, 120, 280, "building=apartments;building:levels=5").Import().Map;
        var stream = new MemoryStream();
        MapFile.Write(stream, map);
        stream.Position = 0;
        MapData read = MapFile.Read(stream);
        World world = World.Load(read, out _);

        Assert.Equal(map.Buildings, read.Buildings);
        Assert.Equal(map.Buildings, world.Export().Buildings);
        Assert.Equal(40, CommuterAssignment.Compute(world, new CommuterOptions()).Residents);
    }
}
