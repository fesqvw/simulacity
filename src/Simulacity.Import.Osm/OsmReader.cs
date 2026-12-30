using System.Globalization;
using System.Xml;

namespace Simulacity.Import.Osm;

/// <summary>
/// Reads an OpenStreetMap file, XML (<c>.osm</c>) or PBF (<c>.osm.pbf</c>), told apart by its first byte. The file
/// is untrusted. It is read three times, relations, then ways, then nodes, so that only what is used is kept.
/// </summary>
public static class OsmReader
{
    private const int MaxTags = 500;
    private const int MaxWayNodes = 100_000;
    private const int MaxMembers = 100_000;

    /// <summary>Reads a file.</summary>
    /// <exception cref="InvalidDataException">It isn't an OpenStreetMap file, or is damaged.</exception>
    /// <exception cref="IOException">It can't be read.</exception>
    public static OsmData Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>Reads a stream that can be sought.</summary>
    /// <exception cref="InvalidDataException">It isn't an OpenStreetMap file, or is damaged.</exception>
    public static OsmData Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        long start = stream.Position;
        int first = stream.ReadByte();
        stream.Position = start;

        // A PBF file starts with the length of a short header, and XML with "<" or a byte order mark.
        bool pbf = first == 0;
        var data = new OsmData();
        var wantedNodes = new HashSet<long>();
        var wantedWays = new HashSet<long>();
        Pass(Stage.Relations);
        stream.Position = start;
        Pass(Stage.Ways);
        stream.Position = start;
        Pass(Stage.Nodes);
        return data;

        void Pass(Stage stage)
        {
            var sink = new Sink(data, wantedNodes, wantedWays, stage);
            if (pbf)
            {
                OsmPbf.Read(stream, sink);
            }
            else
            {
                ReadXml(stream, sink);
            }
        }
    }

    private static void ReadXml(Stream stream, Sink sink)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true };
        try
        {
            using XmlReader xml = XmlReader.Create(stream, settings);
            if (xml.MoveToContent() != XmlNodeType.Element || xml.Name != "osm")
            {
                throw new InvalidDataException("It isn't an OpenStreetMap XML file: its root element isn't <osm>.");
            }

            xml.Read();
            while (!xml.EOF)
            {
                if (xml.NodeType != XmlNodeType.Element)
                {
                    xml.Read();
                    continue;
                }

                // An editor keeps what has been deleted in its file, and a history does too.
                if (xml.GetAttribute("action") == "delete" || xml.GetAttribute("visible") == "false")
                {
                    xml.Skip();
                    continue;
                }

                switch (xml.Name)
                {
                    case "bounds" when sink.Stage == Stage.Ways:
                        sink.Bounds(Number("minlat"), Number("minlon"), Number("maxlat"), Number("maxlon"));
                        xml.Skip();
                        break;
                    case "node" when sink.Stage == Stage.Nodes && sink.Wants(Id("id")):
                        long node = Id("id");
                        double lat = Number("lat"), lon = Number("lon");
                        sink.Node(node, lat, lon, Children(null));
                        break;
                    case "way" when sink.Stage == Stage.Ways:
                        long way = Id("id");
                        List<long> refs = [];
                        Dictionary<string, string>? tags = Children(refs);
                        sink.Way(way, refs, tags);
                        break;
                    case "relation" when sink.Stage == Stage.Relations:
                        long relation = long.TryParse(
                            xml.GetAttribute("id"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long given) ? given : 0;
                        List<OsmMember> members = [];
                        Dictionary<string, string>? about = Children(null, members);
                        sink.Relation(relation, members, about);
                        break;
                    default:
                        xml.Skip();
                        break;
                }
            }

            double Number(string name) =>
                double.TryParse(xml.GetAttribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && double.IsFinite(value)
                    ? value : throw new InvalidDataException($"An element has no number in '{name}'.");

            long Id(string name) =>
                long.TryParse(xml.GetAttribute(name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value)
                    ? value : throw new InvalidDataException($"An element has no ID in '{name}'.");

            // Reads an element's <tag>, <nd> and <member> children, leaving the reader after it.
            Dictionary<string, string>? Children(List<long>? refs, List<OsmMember>? members = null)
            {
                if (xml.IsEmptyElement)
                {
                    xml.Read();
                    return null;
                }

                Dictionary<string, string>? tags = null;
                int depth = xml.Depth;
                xml.Read();
                while (!xml.EOF && xml.Depth > depth)
                {
                    if (xml.NodeType == XmlNodeType.Element && xml.Name == "tag"
                        && xml.GetAttribute("k") is { } key && xml.GetAttribute("v") is { } value)
                    {
                        tags ??= [];
                        if (tags.Count < MaxTags)
                        {
                            tags[key] = value;
                        }
                    }
                    else if (xml.NodeType == XmlNodeType.Element && xml.Name == "nd" && refs is not null)
                    {
                        if (refs.Count >= MaxWayNodes)
                        {
                            throw new InvalidDataException("A way has too many nodes.");
                        }

                        refs.Add(Id("ref"));
                    }
                    else if (xml.NodeType == XmlNodeType.Element && xml.Name == "member" && members is not null
                        && xml.GetAttribute("type") == "way")
                    {
                        if (members.Count >= MaxMembers)
                        {
                            throw new InvalidDataException("A relation has too many members.");
                        }

                        members.Add(new OsmMember(Id("ref"), xml.GetAttribute("role") ?? string.Empty));
                    }

                    xml.Read();
                }

                xml.Read();
                return tags;
            }
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"The XML is damaged: {exception.Message}", exception);
        }
    }

    /// <summary>What a reading of a file is for.</summary>
    internal enum Stage
    {
        Relations,
        Ways,
        Nodes,
    }

    /// <summary>What one reading of a file keeps.</summary>
    internal sealed class Sink(OsmData data, HashSet<long> wantedNodes, HashSet<long> wantedWays, Stage stage)
    {
        public Stage Stage => stage;

        public bool Wants(long node) => wantedNodes.Contains(node);

        public void Bounds(double south, double west, double north, double east)
        {
            var box = new GeoBox(south, west, north, east);
            if (box.IsValid)
            {
                data.Bounds = box;
            }
        }

        public void Node(long id, double latitude, double longitude, Dictionary<string, string>? tags)
        {
            if (Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180)
            {
                data.Nodes[id] = new OsmNode(latitude, longitude, tags);
            }
        }

        public void Way(long id, List<long> refs, Dictionary<string, string>? tags)
        {
            bool used = tags is not null && (tags.ContainsKey("highway") || tags.ContainsKey("railway")
                || AreaTags.IsWater(tags) || AreaTags.IsWaterway(tags) || AreaTags.IsBuilding(tags) || AreaTags.LandUse(tags) is not null);
            if (used || wantedWays.Contains(id))
            {
                data.Ways.Add(new OsmWay(id, refs, tags ?? new Dictionary<string, string>()));
                wantedNodes.UnionWith(refs);
            }
        }

        public void Relation(long id, List<OsmMember> members, Dictionary<string, string>? tags)
        {
            data.Relations++;
            if (tags is not null && tags.GetValueOrDefault("type") == "multipolygon"
                && (AreaTags.IsWater(tags) || AreaTags.IsBuilding(tags) || AreaTags.LandUse(tags) is not null))
            {
                data.Areas.Add(new OsmRelation(id, members, tags));
                wantedWays.UnionWith(members.Select(member => member.Way));
            }
        }
    }
}
