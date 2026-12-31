using Simulacity.Core;
using Simulacity.Core.Geometry;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;

namespace Simulacity.Import.Osm;

/// <summary>Choices for an import.</summary>
public sealed record ImportOptions
{
    /// <summary>The area to take. By default the file's own bounds, or else everything in it.</summary>
    public GeoBox? Box { get; init; }

    /// <summary>The side of a land cell, in metres.</summary>
    public double CellSize { get; init; } = 10;

    /// <summary>What to call the source in the saved map, such as the file's name.</summary>
    public string Source { get; init; } = "OpenStreetMap data";

    /// <summary>How far a bridge rises or a tunnel sinks for each layer, in metres.</summary>
    public double LayerHeight { get; init; } = 6;

    /// <summary>A piece of road shorter than this is taken out, its ends becoming one node, in metres.</summary>
    public double ShortestSegment { get; init; } = 1;

    /// <summary>A part of the network with less road and path than this, joined to nothing else, is dropped, in metres.</summary>
    public double SmallestPart { get; init; } = 100;

    /// <summary>How much is taken on before the import is refused.</summary>
    public OsmLimits Limits { get; init; } = new();
}

/// <summary>An imported map and what was done to make it.</summary>
public sealed record ImportResult(MapData Map, ImportReport Report);

/// <summary>
/// Makes a map of the roads, footpaths, pavements, marked crossings, water and buildings of an OpenStreetMap file, on
/// flat ground (decisions 0055 and 0072). The same file gives the same map.
/// </summary>
public static partial class OsmImporter
{
    /// <summary>The credit that goes with every imported map.</summary>
    public const string Attribution = "Map data © OpenStreetMap contributors, ODbL (openstreetmap.org/copyright)";

    // As for the 'new' command (decision 0027).
    private const int MaxCellsAcross = 4000;
    private const int MaxCells = 1_000_000;

    /// <summary>Imports data read from a file.</summary>
    /// <exception cref="ArgumentException">There is no area to take, or it is too big, or there are no roads in it.</exception>
    public static ImportResult Import(OsmData data, ImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        if (!(options.CellSize is >= 1 and <= 1000))
        {
            throw new ArgumentException("A cell is 1 to 1000 m.");
        }

        var report = new ImportReport();
        GeoBox box = options.Box ?? data.Bounds ?? Everything(data, report);
        if (!box.IsValid)
        {
            throw new ArgumentException($"{box} isn't an area: give south,west,north,east in degrees.");
        }

        var projection = new Projection(box);
        double across = Math.Ceiling(projection.Width / options.CellSize), down = Math.Ceiling(projection.Height / options.CellSize);
        if (across > MaxCellsAcross || down > MaxCellsAcross || across * down > MaxCells)
        {
            throw new ArgumentException(FormattableString.Invariant(
                $"{projection.Width / 1000:0.#} by {projection.Height / 1000:0.#} km is too big for cells of {options.CellSize} m: take a smaller area."));
        }

        foreach ((string what, int count) in data.Skipped)
        {
            report.Drop(what, count);
        }

        report.Drop(
            "relations in the file (turn restrictions, routes and the like are not imported yet)",
            data.Relations - data.Areas.Count - data.LargeAreas);

        var builder = new Builder(data, options, projection, report);
        builder.ReadWays();
        builder.Split();
        builder.Raise();
        builder.MergeShort();
        builder.DropDuplicates();
        builder.DropSmallParts();
        builder.OpenOneWayTraps();
        MapData map = builder.ToMap(LandData.Flat(Math.Max(1, (int)across), Math.Max(1, (int)down), options.CellSize));
        if (map.Segments.Count == 0)
        {
            throw new ArgumentException($"There are no roads or paths to import in {box}.");
        }

        // Before anything makes a world of it, which compares whatever lies near together.
        Crowding.Check(map, options.Limits);
        map = new AreaImport(data, projection, report, options.Limits).AddTo(map) with
        {
            Info = new MapInfo(Attribution, $"{options.Source}, area {box}"),
        };

        Describe(map, report);
        return new ImportResult(map, report);
    }

    private static GeoBox Everything(OsmData data, ImportReport report)
    {
        if (data.Nodes.Count == 0)
        {
            throw new ArgumentException("There are no roads or paths in the file.");
        }

        report.Note("no area was given and the file states none, so everything its ways reach was taken");
        return new GeoBox(
            data.Nodes.Values.Min(n => n.Latitude), data.Nodes.Values.Min(n => n.Longitude),
            data.Nodes.Values.Max(n => n.Latitude), data.Nodes.Values.Max(n => n.Longitude));
    }

    // What there is in the map, and what is still odd about it.
    private static void Describe(MapData map, ImportReport report)
    {
        foreach (MapIssue issue in World.Check(map))
        {
            report.Note(issue.Kind switch
            {
                MapIssueKind.CrossingWithoutJunction => map.Segments[issue.Segment!.Value].Kind == RoadKind.Footpath
                    || map.Segments[issue.OtherSegment!.Value].Kind == RoadKind.Footpath
                    ? "places where a path crosses a way with no shared node (left unjoined, with no crossing)"
                    : "places where a road crosses or touches a way with no shared node (left unjoined)",
                MapIssueKind.Overlap => "pairs of ways lying along each other (both kept)",
                MapIssueKind.NodesTogether => "pairs of nodes in one place",
                _ => issue.Message,
            });
        }
    }
}
