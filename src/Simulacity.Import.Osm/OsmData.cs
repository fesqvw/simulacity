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

/// <summary>An area in degrees.</summary>
public readonly record struct GeoBox(double South, double West, double North, double East)
{
    /// <summary>Whether it is a sensible box: in range, with room in it, and not across the date line.</summary>
    public bool IsValid => South >= -85 && North <= 85 && West >= -180 && East <= 180 && South < North && West < East;

    /// <inheritdoc/>
    public override string ToString() => FormattableString.Invariant($"{South},{West},{North},{East}");
}

/// <summary>What the importer reads of a file: its ways with a <c>highway</c> or <c>railway</c> tag and their nodes.</summary>
public sealed class OsmData
{
    /// <summary>The area the file says it covers, if it says.</summary>
    public GeoBox? Bounds { get; set; }

    /// <summary>The ways, in the order read.</summary>
    public List<OsmWay> Ways { get; } = [];

    /// <summary>The nodes the ways use, by ID. A way may name a node that isn't here.</summary>
    public Dictionary<long, OsmNode> Nodes { get; } = [];

    /// <summary>How many relations the file has. None is imported.</summary>
    public int Relations { get; set; }
}
