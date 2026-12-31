using System.Text;
using Simulacity.Import.Osm;

namespace Simulacity.Tests;

// What an import won't take on, and that it says what it leaves out (decision 0077).
public class OsmLimitTests
{
    private const string Street = "highway=residential";

    private static OsmFixture Town() => new OsmFixture().Node(1, 50, 250).Node(2, 450, 250).Way(Street, 1, 2);

    private static OsmFixture Square(OsmFixture fixture, long first, double west, double south, double side, string tags) =>
        fixture.Node(first, west, south).Node(first + 1, west + side, south).Node(first + 2, west + side, south + side)
            .Node(first + 3, west, south + side).Way(tags, first, first + 1, first + 2, first + 3, first);

    private static int Dropped(ImportResult result, string what) => result.Report.Count(ReportKind.Dropped, what);

    private static int Changed(ImportResult result, string what) => result.Report.Count(ReportKind.Changed, what);

    [Fact]
    public void A_way_of_more_than_10000_nodes_is_left_out_and_reported()
    {
        OsmFixture fixture = Town();
        var nodes = new long[10_001];
        for (int i = 0; i < nodes.Length; i++)
        {
            nodes[i] = 100 + i;
            fixture.Node(nodes[i], 10 + (i * 0.04), 100);
        }

        fixture.Way(Street, nodes);

        foreach (byte[] file in (byte[][])[fixture.Xml(), fixture.Pbf()])
        {
            ImportResult result = OsmImporter.Import(
                OsmReader.Read(new MemoryStream(file)), new ImportOptions { Box = OsmFixture.Box });

            Assert.Single(result.Map.Segments);
            Assert.Equal(1, Dropped(result, "ways of more than 10,000 nodes"));
        }
    }

    [Fact]
    public void Buildings_centred_outside_the_area_are_reported()
    {
        OsmFixture fixture = Square(Town(), 10, 600, 600, 20, "building=house");
        ImportResult result = Square(fixture, 20, -100, 100, 20, "building=house").Import();

        Assert.Equal(2, Dropped(result, "buildings centred outside the area"));
    }

    [Theory]
    [InlineData("natural=water", "water")]
    [InlineData("building=yes", "buildings")]
    public void An_outline_with_too_many_loose_ends_is_reported(string tags, string what)
    {
        // 1,001 bits of outline, none joined to another.
        OsmFixture fixture = Town();
        var members = new (long Way, string Role)[1001];
        for (int i = 0; i < members.Length; i++)
        {
            long node = 100 + (2 * i);
            fixture.Node(node, i % 40 * 10, i / 40 * 5).Node(node + 1, (i % 40 * 10) + 3, i / 40 * 5).Way("", node, node + 1);
            members[i] = (i + 2, "outer");
        }

        ImportResult result = fixture.Relation($"type=multipolygon;{tags}", members).Import();

        Assert.Equal(1, Dropped(result, $"outlines of {what} with more than 2,000 loose ends"));
    }

    [Fact]
    public void What_else_is_left_out_is_reported_too()
    {
        OsmFixture fixture = Town()
            .Node(3, 100, 100).Node(4, 150, 100).Node(5, 150, 150)
            .Way("building=yes", 3, 4, 5)                        // Not closed.
            .Way("waterway=canal", 900, 901);                    // None of its nodes are there.
        Square(fixture, 10, 200, 100, 2, "natural=water");       // Covers no cell's middle.
        Square(fixture, 20, 900, 900, 50, "natural=water");      // Outside.
        fixture.Node(30, 700, 0).Node(31, 700, 400).Way("waterway=canal", 30, 31)
            .Node(40, 100, 300).Node(41, 300, 300).Way("highway=primary;oneway=yes;lanes=6", 40, 41)
            .Node(50, 450, 400, "highway=crossing").Way("highway=footway", 2, 50);

        ImportResult result = fixture.Import();

        Assert.Equal(1, Dropped(result, "ways of buildings that are not closed outlines"));
        Assert.Equal(1, Dropped(result, "waterways too little of which is in the file to draw"));
        Assert.Equal(1, Dropped(result, "areas of water too small or thin to cover the middle of a cell"));
        Assert.Equal(1, Dropped(result, "areas of water wholly outside the area"));
        Assert.Equal(1, Dropped(result, "waterways wholly outside the area"));
        Assert.Equal(1, Changed(result, "roads with more than 4 lanes one way, given 4"));
        Assert.Equal(1, Dropped(
            result, "marked crossings at junctions, road ends or on paths, where only a crossing between two roads means anything"));
    }

    [Fact]
    public void What_the_reader_leaves_out_is_reported()
    {
        string longTag = new('x', 1001);
        string xml = $"""
            <osm>
              <node id='1' lat='52.001' lon='5.001'/><node id='2' lat='52.001' lon='5.003'/>
              <node id='3' lat='95' lon='5.001'/><node id='4' lat='52' lon='5' action='delete'/>
              <way id='1'><nd ref='1'/><nd ref='2'/><tag k='highway' v='residential'/><tag k='name' v='{longTag}'/></way>
              <way id='2'><nd ref='2'/><nd ref='3'/><tag k='highway' v='residential'/></way>
              <relation id='1'><member type='way' ref='1'/><member type='way' ref='2'/>
                <tag k='type' v='multipolygon'/><tag k='natural' v='water'/></relation>
            </osm>
            """;
        var limits = new OsmLimits { AreaWays = 1 };
        OsmData data = OsmReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), limits);

        ImportResult result = OsmImporter.Import(data, new ImportOptions { Box = new GeoBox(52, 5, 52.004, 5.006) });

        Assert.Equal(1, Dropped(result, "tags longer than 1,000 characters"));
        Assert.Equal(1, Dropped(result, "nodes of ways at a latitude or longitude that doesn't exist"));
        Assert.Equal(1, Dropped(result, "elements marked as deleted in the file"));
        Assert.Equal(1, Dropped(result, "multipolygons of more than 1 ways"));
        Assert.Equal(0, Dropped(result, "relations in the file (turn restrictions, routes and the like are not imported yet)"));
    }

    public static TheoryData<string, OsmLimits> ReadingLimits => new()
    {
        { "nodes to import", new OsmLimits { Nodes = 5 } },
        { "ways to import", new OsmLimits { Ways = 1 } },
        { "nodes listed by ways", new OsmLimits { WayNodeRefs = 6 } },
        { "multipolygons to import", new OsmLimits { Areas = 0 } },
        { "ways listed by multipolygons", new OsmLimits { AreaMembers = 0 } },
        { "more than 3 tags", new OsmLimits { Tags = 3 } },
        { "characters of tags", new OsmLimits { TagCharacters = 30 } },
    };

    [Theory]
    [MemberData(nameof(ReadingLimits))]
    public void A_file_with_more_than_is_taken_on_is_refused(string what, OsmLimits limits)
    {
        OsmFixture fixture = Square(Town(), 10, 100, 100, 50, "natural=water").Relation("type=multipolygon;natural=water", (2, "outer"));

        foreach (byte[] file in (byte[][])[fixture.Xml(), fixture.Pbf()])
        {
            var error = Assert.Throws<InvalidDataException>(() => OsmReader.Read(new MemoryStream(file), limits));
            Assert.Contains(what, error.Message);
        }
    }

    [Fact]
    public void A_PBF_file_that_unpacks_to_too_much_is_refused()
    {
        var error = Assert.Throws<InvalidDataException>(
            () => OsmReader.Read(new MemoryStream(Town().Pbf()), new OsmLimits { UnpackedBytes = 50 }));

        Assert.Contains("unpacks to more than 50 bytes", error.Message);
    }

    [Fact]
    public void XML_nested_without_end_is_refused()
    {
        foreach (string start in (string[])["<osm>", "<osm><way id='1'>", "<osm><relation action='delete'>"])
        {
            string xml = start + string.Concat(Enumerable.Repeat("<a>", 1000));

            var error = Assert.Throws<InvalidDataException>(() => OsmReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml))));
            Assert.Contains("nested too deeply", error.Message);
        }
    }

    [Theory]
    [InlineData("km of roads and paths", 1)]
    [InlineData("too densely", 2)]
    [InlineData("too many or too large to work out", 3)]
    public void An_area_that_would_take_too_long_is_refused(string what, int which)
    {
        OsmFixture fixture = Square(Town(), 10, 100, 100, 100, "natural=water")
            .Node(20, 250, 50).Node(21, 250, 450).Way(Street, 20, 21);
        OsmLimits limits = which switch
        {
            1 => new OsmLimits { NetworkMetres = 500 },
            2 => new OsmLimits { NearbyPairs = 0 },
            _ => new OsmLimits { AreaWork = 100 },
        };

        var error = Assert.Throws<ArgumentException>(
            () => fixture.Import(new ImportOptions { Box = OsmFixture.Box, Limits = limits }));

        Assert.Contains(what, error.Message);
    }

    [Fact]
    public void An_outline_in_many_pieces_drawn_in_any_order_is_still_joined_up()
    {
        // The pieces that go before the first are gathered and put on once.
        OsmFixture fixture = Town()
            .Node(10, 100, 50).Node(11, 200, 50).Node(12, 200, 150).Node(13, 100, 150)
            .Way("", 10, 11).Way("", 13, 10).Way("", 12, 13).Way("", 12, 11);
        ImportResult result = fixture
            .Relation("type=multipolygon;natural=water", (2, "outer"), (3, "outer"), (4, "outer"), (5, "outer"))
            .Import();

        Assert.Equal(1, result.Report.Count(ReportKind.Note, "areas of water"));
        Assert.Equal(100, result.Report.Count(ReportKind.Note, "cells of water"));
    }
}
