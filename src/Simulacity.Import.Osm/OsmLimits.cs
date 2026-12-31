namespace Simulacity.Import.Osm;

/// <summary>
/// How much of a file an import takes on, so that a file made to do harm can't use up the memory or stall it
/// (decision 0077). The defaults are about ten times or more what a 12 MB extract of a city and its province needs.
/// </summary>
public sealed record OsmLimits
{
    /// <summary>A way of more nodes is left out. OpenStreetMap itself allows 2,000.</summary>
    public int WayNodes { get; init; } = 10_000;

    /// <summary>A multipolygon of more ways is left out.</summary>
    public int AreaWays { get; init; } = 20_000;

    /// <summary>Nodes of the ways that are used, in the whole file.</summary>
    public int Nodes { get; init; } = 10_000_000;

    /// <summary>Ways that are used, in the whole file.</summary>
    public int Ways { get; init; } = 2_000_000;

    /// <summary>Nodes listed by the ways that are used, each time one is listed.</summary>
    public long WayNodeRefs { get; init; } = 20_000_000;

    /// <summary>Multipolygons of water, buildings and land use.</summary>
    public int Areas { get; init; } = 200_000;

    /// <summary>Ways listed by those multipolygons.</summary>
    public int AreaMembers { get; init; } = 2_000_000;

    /// <summary>Tags kept.</summary>
    public int Tags { get; init; } = 10_000_000;

    /// <summary>Characters in the tags and roles kept.</summary>
    public long TagCharacters { get; init; } = 200_000_000;

    /// <summary>What the blocks of a PBF file may unpack to, in bytes.</summary>
    public long UnpackedBytes { get; init; } = 4L << 30;

    /// <summary>The roads and paths in the area, in metres.</summary>
    public double NetworkMetres { get; init; } = 10_000_000;

    /// <summary>Pairs of roads and paths near enough to be checked for meeting.</summary>
    public long NearbyPairs { get; init; } = 2_000_000;

    /// <summary>Straight pieces compared between those pairs.</summary>
    public long PieceComparisons { get; init; } = 300_000_000;

    /// <summary>Steps of working out which cells areas and waterways cover.</summary>
    public long AreaWork { get; init; } = 500_000_000;
}
