using System.Text;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;
using Simulacity.Import.Osm;
using Simulacity.Simulator;

namespace Simulacity.Tests;

public class OsmImportTests
{
    private const string Street = "highway=residential";
    private const string Footway = "highway=footway";

    private static World Load(ImportResult result) => World.Load(result.Map, out _);

    private static int Dropped(ImportResult result, string what) => result.Report.Count(ReportKind.Dropped, what);

    private static List<RoadSegment> Segments(World world) => [.. world.Roads.Segments.OrderBy(s => s.Id.Value)];

    private static double Length(World world) => world.Roads.Segments.Sum(s => world.Roads.LengthOf(s.Id));

    // Two streets that cross at a shared node.
    private static OsmFixture Crossroads() => new OsmFixture()
        .Node(1, 100, 250).Node(2, 250, 250).Node(3, 400, 250).Node(4, 250, 100).Node(5, 250, 400)
        .Way(Street, 1, 2, 3)
        .Way(Street, 4, 2, 5);

    [Fact]
    public void Ways_are_joined_at_shared_nodes_in_metres_from_the_south_west()
    {
        ImportResult result = Crossroads().Import();
        World world = Load(result);

        Assert.Equal(4, world.Roads.Segments.Count);
        Assert.Equal(5, world.Roads.Nodes.Count);
        Assert.Equal(600, Length(world), 0.5);
        Assert.Equal((50, 50, 10.0), (world.Land.Width, world.Land.Height, world.Land.CellSize));
        Assert.Contains(world.Roads.Nodes, n => Math.Abs(n.Position.X - 100) < 0.1 && Math.Abs(n.Position.Y - 250) < 0.1);
        Assert.Equal(OsmImporter.Attribution, world.Info!.Attribution);
        Assert.Equal(1, Dropped(result, "relations in the file (turn restrictions, routes and the like are not imported yet)"));
    }

    [Fact]
    public void Ways_that_cross_without_a_node_are_not_joined_and_are_reported()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 100, 250).Node(2, 400, 250).Node(3, 250, 100).Node(4, 250, 400).Node(5, 300, 100).Node(6, 300, 400)
            .Node(7, 100, 100)
            .Way(Street, 1, 2).Way(Street, 3, 4).Way(Footway, 5, 6).Way(Street, 1, 7, 3).Way(Footway, 2, 6)
            .Import();
        World world = Load(result);

        Assert.Equal(1, result.Report.Count(ReportKind.Note, "places where a road crosses or touches a way with no shared node (left unjoined)"));
        Assert.Equal(1, result.Report.Count(ReportKind.Note, "places where a path crosses a way with no shared node (left unjoined, with no crossing)"));
        Assert.All(world.Roads.Nodes, node => Assert.InRange(world.Roads.SegmentsAt(node.Id).Count, 1, 2));
    }

    [Fact]
    public void Very_short_pieces_are_taken_out_and_their_ends_made_one_node()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 100, 250).Node(2, 250, 250).Node(3, 250.4, 250).Node(4, 400, 250).Node(5, 250, 100).Node(6, 250.4, 400)
            .Way(Street, 1, 2, 3, 4).Way(Street, 5, 2).Way(Street, 3, 6)
            .Import();
        World world = Load(result);

        Assert.Equal(4, world.Roads.Segments.Count);
        Assert.Equal(5, world.Roads.Nodes.Count);
        Assert.Contains(world.Roads.Nodes, node => world.Roads.SegmentsAt(node.Id).Count == 4);
        Assert.Equal(1, result.Report.Count(ReportKind.Changed, "very short pieces taken out, their two ends made one node"));
        Assert.All(world.Roads.Segments, s => Assert.True(world.Roads.LengthOf(s.Id) > 100));
    }

    [Fact]
    public void Two_nodes_in_one_place_do_not_unjoin_the_ways_at_either()
    {
        // Nodes 2 and 3 are on top of each other, and another street ends at the second.
        World world = Load(new OsmFixture()
            .Node(1, 100, 250).Node(2, 250, 250).Node(3, 250, 250).Node(4, 400, 250).Node(5, 250, 400)
            .Way(Street, 1, 2, 3, 4).Way(Street, 3, 5)
            .Import());

        Assert.Equal(3, world.Roads.Segments.Count);
        Assert.Contains(world.Roads.Nodes, node => world.Roads.SegmentsAt(node.Id).Count == 3);
    }

    [Fact]
    public void Dual_carriageways_come_in_as_one_way_roads_each_going_its_way()
    {
        // Two one-way carriageways 9 m apart crossed by one street: four nodes, as OpenStreetMap draws them.
        ImportResult result = new OsmFixture()
            .Node(1, 100, 250).Node(2, 250, 250).Node(3, 400, 250).Node(4, 100, 259).Node(5, 250, 259).Node(6, 400, 259)
            .Node(7, 250, 100).Node(8, 250, 400)
            .Way("highway=primary;oneway=yes;lanes=2", 1, 2, 3)
            .Way("highway=primary;oneway=yes;lanes=2", 6, 5, 4)
            .Way(Street, 7, 2, 5, 8)
            .Way(Street, 1, 4).Way(Street, 3, 6) // Where the carriageways turn back.
            .Import();
        World world = Load(result);

        Assert.Equal(2, result.Report.Count(ReportKind.Note, "one-way roads"));
        Assert.Equal(9, world.Roads.Segments.Count);
        Assert.Equal(4, world.Roads.Segments.Count(s => (s.LanesForward, s.LanesBackward) == (2, 0)));
        Assert.Contains(world.Roads.Segments, s => Math.Abs(world.Roads.LengthOf(s.Id) - 9) < 0.1);

        // Vehicles get across it.
        var simulation = new Simulation(world);
        NodeId south = NodeAt(world, 250, 100), north = NodeAt(world, 250, 400);
        Agent car = simulation.AddAgent(AgentKind.Vehicle, south);
        Assert.True(simulation.SendAgent(car, north));
        for (int i = 0; i < 100; i++)
        {
            simulation.Step();
        }

        Assert.Equal(AgentState.Arrived, car.State);
    }

    [Theory]
    [InlineData("oneway=yes", 1, 0)]
    [InlineData("oneway=-1", 0, 1)]
    [InlineData("oneway=1;lanes=3", 3, 0)]
    [InlineData("oneway=yes;lanes=2;lanes:backward=1", 1, 0)]
    [InlineData("junction=roundabout", 1, 0)]
    [InlineData("junction=roundabout;oneway=no", 1, 1)]
    [InlineData("oneway=yes;oneway:motor_vehicle=no", 1, 1)]
    [InlineData("oneway=alternating", 1, 1)]
    public void The_one_way_tags_say_which_way_a_road_goes(string tags, int forward, int backward)
    {
        // A ring, so that there is a way back.
        World world = Load(new OsmFixture()
            .Node(1, 100, 100).Node(2, 400, 100).Node(3, 400, 400)
            .Way("highway=residential;" + tags, 1, 2).Way(Street, 2, 3).Way(Street, 3, 1)
            .Import());

        RoadSegment road = world.Roads.Segments.Single(s => world.Roads.PolylineOf(s.Id) is var line && line[0].Y < 101 && line[^1].Y < 101);
        bool eastward = world.Roads.PolylineOf(road.Id)[0].X < 200;
        Assert.Equal(
            (forward, backward),
            eastward ? (road.LanesForward, road.LanesBackward) : (road.LanesBackward, road.LanesForward));
    }

    [Fact]
    public void A_road_whose_one_way_direction_changes_with_the_time_of_day_is_left_out()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 100, 100).Node(2, 400, 100).Node(3, 400, 400)
            .Way("highway=residential;oneway=reversible", 1, 2).Way(Street, 2, 3).Way(Street, 3, 1)
            .Import();

        Assert.Equal(2, Load(result).Roads.Segments.Count);
        Assert.Equal(1, Dropped(result, "roads whose one-way direction changes with the time of day"));
    }

    [Fact]
    public void A_motorway_is_one_way_with_two_lanes_and_buses_against_the_traffic_are_reported()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 100, 100).Node(2, 400, 100).Node(3, 400, 400)
            .Way("highway=motorway", 1, 2).Way("highway=residential;oneway=yes;oneway:bus=no", 2, 3).Way(Street, 3, 1)
            .Import();
        World world = Load(result);

        Assert.Contains(world.Roads.Segments, s => (s.LanesForward, s.LanesBackward) == (2, 0));
        Assert.Equal(1, result.Report.Count(
            ReportKind.Changed, "one-way roads that buses may also take against the traffic (not supported: buses go with it)"));
    }

    [Fact]
    public void A_one_way_road_with_no_way_back_is_made_two_way()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 100, 250).Node(2, 250, 250).Node(3, 400, 250)
            .Way(Street, 1, 2).Way("highway=residential;oneway=yes", 2, 3)
            .Import();
        World world = Load(result);

        Assert.All(world.Roads.Segments, s => Assert.False(s.IsOneWay));
        Assert.Equal(1, result.Report.Count(
            ReportKind.Changed, "one-way road pieces made two-way, as vehicles could not otherwise get both to and from them"));
    }

    private static NodeId NodeAt(World world, double x, double y) =>
        world.Roads.Nodes.Single(n => Math.Abs(n.Position.X - x) < 0.1 && Math.Abs(n.Position.Y - y) < 0.1).Id;

    [Fact]
    public void Lanes_of_two_way_roads_are_shared_between_the_directions()
    {
        World world = Load(new OsmFixture()
            .Node(1, 100, 250).Node(2, 400, 250).Node(3, 100, 100).Node(4, 400, 100)
            .Way("highway=primary;lanes=4", 1, 2).Way("highway=primary;lanes=3;lanes:forward=2;lanes:backward=1", 3, 4)
            .Way(Footway, 1, 3)
            .Import());

        Assert.Equal([(2, 2), (2, 1)], Segments(world).Where(s => s.Kind == RoadKind.Road).Select(s => (s.LanesForward, s.LanesBackward)));
    }

    [Theory]
    [InlineData("lanes=4;lanes:forward=3", 3, 1)]
    [InlineData("lanes=4;lanes:backward=3", 1, 3)]
    [InlineData("lanes=2;lanes:forward=2", 2, 1)]
    public void Lanes_stated_for_one_direction_leave_the_rest_to_the_other(string lanes, int forward, int backward)
    {
        ImportResult result = new OsmFixture().Node(1, 50, 250).Node(2, 450, 250).Way($"highway=primary;{lanes}", 1, 2).Import();

        SegmentData road = Assert.Single(result.Map.Segments);
        Assert.Equal((forward, backward), (road.LanesForward, road.LanesBackward));
    }

    [Fact]
    public void Marked_crossings_split_their_road_and_footways_make_their_own()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 50, 250).Node(2, 150, 250, "highway=crossing").Node(3, 250, 250, "highway=crossing;crossing=traffic_signals")
            .Node(4, 350, 250, "highway=crossing;crossing=unmarked").Node(5, 450, 250)
            .Node(6, 400, 200).Node(7, 400, 250).Node(8, 400, 300)
            .Way(Street, 1, 2, 3, 4, 7, 5)
            .Way("highway=footway;footway=crossing", 6, 7, 8)
            .Import();
        World world = Load(result);

        Assert.Equal(2, result.Report.Count(ReportKind.Note, "marked crossings between junctions"));
        Assert.Equal(CrossingKind.Zebra, world.Roads.CrossingAt(NodeAt(world, 150, 250))!.Kind);
        Assert.Equal(CrossingKind.Signalled, world.Roads.CrossingAt(NodeAt(world, 250, 250))!.Kind);
        Assert.Equal(4, world.Roads.Segments.Count(s => s.Kind == RoadKind.Road));
        Assert.True(Crossings.BetweenJunctions(world.Roads, NodeAt(world, 400, 250)));
    }

    [Fact]
    public void Bridges_and_tunnels_pass_over_and_under()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 50, 250).Node(2, 150, 250).Node(3, 350, 250).Node(4, 450, 250)
            .Node(5, 250, 100).Node(6, 250, 400)
            .Node(7, 50, 100).Node(8, 200, 150).Node(9, 200, 200).Node(10, 450, 100)
            .Way(Street, 1, 2).Way("highway=residential;bridge=yes;layer=1", 2, 3).Way(Street, 3, 4)
            .Way(Street, 7, 5, 6)
            .Way("highway=residential;tunnel=yes", 5, 10)
            .Way("highway=footway;layer=1", 8, 9)
            .Import();
        World world = Load(result);

        Assert.Empty(World.Check(result.Map));
        Assert.Equal(2, result.Report.Count(ReportKind.Note, "bridge and tunnel pieces, given heights on the flat ground"));
        Assert.Equal(1, result.Report.Count(ReportKind.Note, "ways with a layer but no bridge or tunnel tag, left on the ground"));

        List<RoadSegment> segments = Segments(world);
        RoadSegment bridge = segments.Single(s => world.StretchesOf(s.Id).Any(x => x.Level == RoadLevel.Bridge));
        Assert.Equal(6, world.Roads.PolylineOf(bridge.Id).Max(p => p.Z), 0.001);
        Assert.Equal(0, world.Roads.PolylineOf(bridge.Id)[0].Z);
        Assert.Equal(0, world.Roads.PolylineOf(bridge.Id)[^1].Z);
        Assert.Contains(segments, s => world.StretchesOf(s.Id).Any(x => x.Level == RoadLevel.Tunnel));
    }

    [Fact]
    public void A_bridge_of_several_ways_stays_up_across_them_and_a_short_one_stays_low()
    {
        World world = Load(new OsmFixture()
            .Node(1, 50, 250).Node(2, 150, 250).Node(3, 250, 250).Node(4, 350, 250).Node(5, 450, 250)
            .Node(11, 50, 100).Node(12, 100, 100).Node(13, 112, 100).Node(14, 200, 100)
            .Way(Street, 1, 2).Way("highway=residential;bridge=yes", 2, 3).Way("highway=residential;bridge=yes", 3, 4).Way(Street, 4, 5)
            .Way(Street, 11, 12).Way("highway=residential;bridge=yes", 12, 13).Way(Street, 13, 14)
            .Way("highway=residential;tunnel=building_passage", 11, 1)
            .Import());

        Assert.Equal(6, world.Roads.GetNode(NodeAt(world, 250, 250)).Position.Z, 0.001);
        Assert.Equal(0, world.Roads.GetNode(NodeAt(world, 150, 250)).Position.Z);
        RoadSegment culvert = Segments(world).Single(s => Math.Abs(world.Roads.LengthOf(s.Id) - 12) < 4);
        Assert.Equal(3, world.Roads.PolylineOf(culvert.Id).Max(p => p.Z), 0.3);
        Assert.DoesNotContain(world.Roads.PolylineOf(Segments(world)[^1].Id), p => p.Z != 0);
    }

    [Fact]
    public void Access_tags_decide_what_is_imported_and_the_report_says_why_not()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 50, 50).Node(2, 450, 50)
            .Node(3, 50, 100).Node(4, 450, 100).Node(5, 50, 150).Node(6, 450, 150).Node(7, 50, 200).Node(8, 450, 200)
            .Way(Street, 1, 2)
            .Way("highway=service;access=private", 3, 4)
            .Way("highway=service;service=parking_aisle", 3, 4)
            .Way("highway=pedestrian;area=yes", 3, 4)
            .Way("highway=cycleway", 3, 4)
            .Way("highway=footway;access=private", 3, 4)
            .Way("highway=construction", 3, 4)
            .Way("railway=rail", 3, 4)
            .Way("highway=unclassified;motor_vehicle=no", 1, 5, 6)
            .Way("highway=cycleway;foot=designated", 2, 7, 8)
            .Import();
        World world = Load(result);

        Assert.Equal(3, world.Roads.Segments.Count);
        Assert.Equal(2, world.Roads.Segments.Count(s => s.Kind == RoadKind.Footpath));
        Assert.Equal(1, result.Report.Count(ReportKind.Changed, "roads closed to cars imported as footpaths (bus lanes among them)"));
        Assert.Equal(1, Dropped(result, "private service roads"));
        Assert.Equal(1, Dropped(result, "service=parking_aisle"));
        Assert.Equal(1, Dropped(result, "highway=cycleway not tagged as open on foot"));
        Assert.Equal(1, Dropped(result, "highway=footway closed to people on foot"));
        Assert.Equal(1, Dropped(result, "railway=rail (rail and trams are not imported yet)"));
        Assert.Contains("highway=construction", result.Report.ToString());
    }

    [Theory]
    [InlineData("highway=residential", Pavements.Both, null)]
    [InlineData("highway=residential;sidewalk=left;maxspeed=30", Pavements.Left, 30.0)]
    [InlineData("highway=residential;sidewalk=separate;maxspeed=20 mph", Pavements.None, 32.18688)]
    [InlineData("highway=residential;sidewalk:right=no;maxspeed=signals", Pavements.Left, null)]
    [InlineData("highway=living_street;foot=no", Pavements.None, 15.0)]
    [InlineData("highway=motorway", Pavements.None, 100.0)]
    public void Pavements_and_speed_limits_come_from_the_tags(string tags, Pavements pavements, double? kmh)
    {
        RoadSegment road = Load(new OsmFixture().Node(1, 50, 50).Node(2, 450, 50).Way(tags, 1, 2).Import())
            .Roads.Segments.Single();

        Assert.Equal(pavements, road.Pavements);
        Assert.Equal(kmh, road.SpeedLimit is { } limit ? Math.Round(limit * 3.6, 5) : null);
    }

    [Fact]
    public void Ways_are_cut_at_the_edge_and_where_a_node_is_missing()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 100, 380).Node(2, 100, 600).Node(3, 300, 600).Node(4, 300, 380)
            .Node(5, 50, 100).Node(6, 200, 100).Node(8, 300, 100).Node(9, 450, 100)
            .Node(10, 700, 700).Node(11, 800, 800)
            .Way(Street, 1, 2, 3, 4)
            .Way(Street, 5, 6, 7, 8, 9)
            .Way(Street, 10, 11)
            .Import();
        World world = Load(result);

        Assert.Equal(4, world.Roads.Segments.Count);
        Assert.Equal(8, world.Roads.Nodes.Count);
        Assert.Equal(120 + 120 + 150 + 150, Length(world), 0.5);
        Assert.All(world.Roads.Nodes, n => Assert.InRange(n.Position.Y, -0.01, 500.01));
        Assert.Equal(1, result.Report.Count(ReportKind.Changed, "ways cut off at the edge of the area"));
        Assert.Equal(1, result.Report.Count(ReportKind.Changed, "ways broken where the file lacks one of their nodes"));
        Assert.Equal(1, Dropped(result, "ways wholly outside the area"));
    }

    [Fact]
    public void A_roundabout_is_split_and_small_islands_are_dropped()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 250, 230).Node(2, 270, 250).Node(3, 250, 270).Node(4, 230, 250).Node(5, 250, 50)
            .Node(6, 400, 400).Node(7, 430, 400)
            .Way("highway=residential;junction=roundabout", 1, 2, 3, 4, 1)
            .Way(Street, 5, 1)
            .Way(Footway, 6, 7)
            .Import();
        World world = Load(result);

        Assert.Equal(3, world.Roads.Segments.Count);
        Assert.Equal(1, result.Report.Count(ReportKind.Changed, "loops split in two"));
        Assert.Equal(1, Dropped(result, "pieces in parts joined to nothing else and under 100 m in all"));
        Assert.Equal(1, result.Report.Count(ReportKind.Note, "roundabout ways, imported with no priority of their own (not supported yet)"));
    }

    [Fact]
    public void A_loop_on_its_own_is_split_in_two()
    {
        ImportResult result = new OsmFixture()
            .Node(1, 200, 200).Node(2, 300, 200).Node(3, 300, 300).Node(4, 200, 300)
            .Way(Street, 1, 2, 3, 4, 1)
            .Import();

        Assert.Equal(2, Load(result).Roads.Segments.Count);
        Assert.Equal(1, result.Report.Count(ReportKind.Changed, "loops split in two"));
    }

    [Fact]
    public void A_PBF_file_gives_the_same_map_as_the_same_in_XML()
    {
        OsmFixture fixture = Crossroads().Node(9, 350, 300, "highway=crossing").Way(Street, 5, 9, 3);
        OsmData xml = OsmReader.Read(new MemoryStream(fixture.Xml()));
        OsmData pbf = OsmReader.Read(new MemoryStream(fixture.Pbf()));

        MapData first = OsmImporter.Import(xml, new ImportOptions { Box = OsmFixture.Box }).Map;
        MapData second = OsmImporter.Import(pbf, new ImportOptions { Box = OsmFixture.Box }).Map;

        Assert.Equal(1, pbf.Relations);
        Assert.Single(second.Crossings);
        Assert.Equal(first.Segments.Select(s => (s.Start, s.End)), second.Segments.Select(s => (s.Start, s.End)));
        Assert.All(first.Nodes.Zip(second.Nodes), pair => Assert.True(pair.First.Position.DistanceTo(pair.Second.Position) < 0.1));
    }

    [Fact]
    public void Damaged_and_unfit_files_are_refused()
    {
        byte[] pbf = Crossroads().Pbf();

        Assert.Throws<InvalidDataException>(() => Read("<gpx/>"));
        Assert.Throws<InvalidDataException>(() => Read("<osm><way id='1'>"));
        Assert.Throws<InvalidDataException>(() => Read("<!DOCTYPE osm [<!ENTITY a 'b'>]><osm/>"));
        Assert.Throws<InvalidDataException>(() => Read("<osm><way id='x'/></osm>"));
        Assert.Throws<InvalidDataException>(() => OsmReader.Read(new MemoryStream(pbf[..^5])));
        Assert.Throws<InvalidDataException>(() => OsmReader.Read(new MemoryStream([0, 0, 0, 5, 9, 9, 9, 9, 9])));
        Assert.Throws<ArgumentException>(() => OsmImporter.Import(Read("<osm/>"), new ImportOptions()));
        Assert.Throws<ArgumentException>(() => OsmImporter.Import(Read("<osm/>"), new ImportOptions { Box = OsmFixture.Box }));
        Assert.Throws<ArgumentException>(() => OsmImporter.Import(Read("<osm/>"), new ImportOptions { Box = new GeoBox(50, 4, 53, 7) }));

        static OsmData Read(string xml) => OsmReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
    }

    [Fact]
    public void A_PBF_block_that_does_not_decompress_is_refused_as_damaged()
    {
        byte[] pbf = Crossroads().Pbf();

        // Make the first zlib stream ask for a preset dictionary, which zlib answers with an error of its own.
        int at = pbf.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x78, 0x9C]);
        Assert.True(at > 0);
        pbf[at + 1] = 0xBB; // The dictionary flag, with the check bits still right.

        Assert.Throws<InvalidDataException>(() => OsmReader.Read(new MemoryStream(pbf)));
    }

    [Theory]
    [InlineData("action='delete'")]
    [InlineData("visible='false'")]
    public void Deleted_elements_of_an_edited_file_are_not_imported(string deleted)
    {
        // As an editor saves a file, or a history holds it.
        string xml = $"""
            <osm>
              <node id='-1' lat='52.001' lon='5.001'/><node id='-2' lat='52.001' lon='5.003'/>
              <node id='-3' lat='52.002' lon='5.001'/><node id='-4' lat='52.002' lon='5.003'/>
              <node id='-5' lat='52.003' lon='5.001' {deleted}/>
              <way id='1'><nd ref='-1'/><nd ref='-2'/><tag k='highway' v='residential'/></way>
              <way id='2' {deleted}><nd ref='-3'/><nd ref='-4'/><tag k='highway' v='residential'/></way>
              <way id='3'><nd ref='-2'/><nd ref='-5'/><tag k='highway' v='residential'/></way>
              <relation id='1' {deleted}><tag k='type' v='route'/></relation>
            </osm>
            """;
        OsmData data = OsmReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

        Assert.Equal([1L, 3L], data.Ways.Select(way => way.Id));
        Assert.DoesNotContain(-5, data.Nodes.Keys);
        Assert.Equal(0, data.Relations);
    }

    [Fact]
    public void Nodes_numbered_below_zero_are_not_taken_for_points_made_at_the_edge()
    {
        // As an editor numbers what it has not yet uploaded. Node -1 is in the middle of one street, and the other
        // is cut at the edge of the area.
        ImportResult result = new OsmFixture()
            .Node(1, 100, 250).Node(-1, 250, 250).Node(2, 400, 250).Node(3, 100, 400).Node(4, 100, 600)
            .Way(Street, 1, -1, 2).Way(Street, 1, 3, 4)
            .Import();

        Assert.Equal(2, result.Map.Segments.Count);
    }

    [Fact]
    public async Task The_simulator_imports_a_file_and_sends_its_credit()
    {
        string file = Path.Combine(Path.GetTempPath(), $"simulacity-{Guid.NewGuid():N}.osm");
        string saved = file + MapFile.Extension;
        try
        {
            await File.WriteAllBytesAsync(file, Crossroads().Xml());
            var publisher = new RecordingPublisher();
            var interpreter = new CommandInterpreter(new Simulation(new World(new(64, 32, 10))), publisher);

            CommandResult imported = await interpreter.ExecuteAsync($"import {file} bbox={OsmFixture.Box}");

            Assert.True(imported.Succeeded, imported.Output);
            Assert.Contains(OsmImporter.Attribution, imported.Output);
            Assert.Contains("Dropped:", imported.Output);
            Assert.Equal(OsmImporter.Attribution, publisher.Published[^1].Attribution);
            Assert.Equal(4, publisher.Published[^1].Roads.Segments.Count);

            await interpreter.ExecuteAsync($"save {saved}");
            await interpreter.ExecuteAsync("new 10 10");
            Assert.Null(publisher.Published[^1].Attribution);
            await interpreter.ExecuteAsync($"load {saved}");
            Assert.Equal(OsmImporter.Attribution, publisher.Published[^1].Attribution);

            Assert.False((await interpreter.ExecuteAsync("import nothing.osm")).Succeeded);
            Assert.False((await interpreter.ExecuteAsync($"import {file} bbox=1,2,3")).Succeeded);
        }
        finally
        {
            File.Delete(file);
            File.Delete(saved);
        }
    }
}
