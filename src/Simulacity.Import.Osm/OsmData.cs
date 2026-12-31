namespace Simulacity.Import.Osm;

/// <summary>A node of an OpenStreetMap file.</summary>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Tags">Its tags, or <see langword="null"/> if it has none.</param>
public sealed record OsmNode(double Latitude, double Longitude, IReadOnlyDictionary<string, string>? Tags = null);

/// <summary>A way of an OpenStreetMap file.</summary>
/// <param name="Id">Its ID.</param>
/// <param name="Nodes">The IDs of its nodes, in order.</param>
/// <param name="Tags">Its tags.</param>
public sealed record OsmWay(long Id, IReadOnlyList<long> Nodes, IReadOnlyDictionary<string, string> Tags);

/// <summary>A way that is part of a relation.</summary>
/// <param name="Way">The way's ID.</param>
/// <param name="Role">What it is in the relation, such as <c>outer</c> or <c>inner</c>.</param>
public readonly record struct OsmMember(long Way, string Role);

/// <summary>A relation that makes an area of ways: a multipolygon.</summary>
/// <param name="Id">Its ID.</param>
/// <param name="Members">Its ways.</param>
/// <param name="Tags">Its tags.</param>
public sealed record OsmRelation(long Id, IReadOnlyList<OsmMember> Members, IReadOnlyDictionary<string, string> Tags);

/// <summary>An area in degrees.</summary>
public readonly record struct GeoBox(double South, double West, double North, double East)
{
    /// <summary>Whether it is a sensible box: in range, with room in it, and not across the date line.</summary>
    public bool IsValid => South >= -85 && North <= 85 && West >= -180 && East <= 180 && South < North && West < East;

    /// <inheritdoc/>
    public override string ToString() => FormattableString.Invariant($"{South},{West},{North},{East}");
}

/// <summary>
/// What the importer reads of a file: its ways and multipolygons of roads, railways, water, buildings and land use,
/// and the nodes they use.
/// </summary>
public sealed class OsmData
{
    /// <summary>The area the file says it covers, if it says.</summary>
    public GeoBox? Bounds { get; set; }

    /// <summary>The ways, in the order read.</summary>
    public List<OsmWay> Ways { get; } = [];

    /// <summary>The nodes the ways use, by ID. A way may name a node that isn't here.</summary>
    public Dictionary<long, OsmNode> Nodes { get; } = [];

    /// <summary>The multipolygons of water, buildings and land use, in the order read.</summary>
    public List<OsmRelation> Areas { get; } = [];

    /// <summary>How many relations the file has. Only those in <see cref="Areas"/> are imported.</summary>
    public int Relations { get; set; }

    /// <summary>What the reader left out, and how many of each, for the report.</summary>
    internal Dictionary<string, int> Skipped { get; } = new(StringComparer.Ordinal);

    /// <summary>How many multipolygons were left out for their size.</summary>
    internal int LargeAreas { get; set; }

    internal void Skip(string what) => Skipped[what] = Skipped.GetValueOrDefault(what) + 1;
}
