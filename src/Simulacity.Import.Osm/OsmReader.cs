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
    private const int MaxTagLength = 1000; // OpenStreetMap allows 255.
    private const int MaxMembers = 100_000;
    private const int MaxDepth = 100;
    private const long MaxXmlCharacters = 4L << 30;

    /// <summary>Reads a file.</summary>
    /// <exception cref="InvalidDataException">It isn't an OpenStreetMap file, or is damaged.</exception>
    /// <exception cref="IOException">It can't be read.</exception>
    public static OsmData Read(string path, OsmLimits? limits = null)
    {
        using FileStream stream = File.OpenRead(path);
        return Read(stream, limits);
    }

    /// <summary>Reads a stream that can be sought.</summary>
    /// <exception cref="InvalidDataException">It isn't an OpenStreetMap file, or is damaged.</exception>
    public static OsmData Read(Stream stream, OsmLimits? limits = null)
    {
        limits ??= new OsmLimits();
        ArgumentNullException.ThrowIfNull(stream);
        long start = stream.Position;
        int first = stream.ReadByte();
        stream.Position = start;

        // A PBF file starts with the length of a short header, and XML with "<" or a byte order mark.
        bool pbf = first == 0;
        var data = new OsmData();
        var wantedNodes = new HashSet<long>();
        var wantedWays = new HashSet<long>();
        var totals = new Totals();
        Pass(Stage.Relations);
        stream.Position = start;
        Pass(Stage.Ways);
        stream.Position = start;
        Pass(Stage.Nodes);
        return data;

        void Pass(Stage stage)
        {
            var sink = new Sink(data, wantedNodes, wantedWays, stage, limits, totals);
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
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true, MaxCharactersInDocument = MaxXmlCharacters };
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
                    sink.Deleted();
                    Skip();
                    continue;
                }

                switch (xml.Name)
                {
                    case "bounds" when sink.Stage == Stage.Ways:
                        sink.Bounds(Number("minlat"), Number("minlon"), Number("maxlat"), Number("maxlon"));
                        Skip();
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
                        Skip();
                        break;
                }
            }

            // As XmlReader.Skip, but no deeper than any such file goes: the reader keeps something for each level.
            void Skip()
            {
                if (xml.IsEmptyElement)
                {
                    xml.Read();
                    return;
                }

                int depth = xml.Depth;
                while (Next() && xml.Depth > depth)
                {
                }

                xml.Read();
            }

            bool Next()
            {
                bool more = xml.Read();
                return xml.Depth <= MaxDepth ? more : throw new InvalidDataException("The XML is nested too deeply.");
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
                Next();
                while (!xml.EOF && xml.Depth > depth)
                {
                    if (xml.NodeType == XmlNodeType.Element && xml.Name == "tag"
                        && xml.GetAttribute("k") is { } key && xml.GetAttribute("v") is { } value)
                    {
                        tags ??= [];
                        if (tags.Count <= MaxTags) // One over, so that the sink can tell there were more.
                        {
                            tags[key] = value;
                        }
                    }
                    else if (xml.NodeType == XmlNodeType.Element && xml.Name == "nd" && refs is not null)
                    {
                        if (refs.Count <= sink.Limits.WayNodes) // One over, so that the sink leaves it out.
                        {
                            refs.Add(Id("ref"));
                        }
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

                    Next();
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

    /// <summary>What has been kept so far, for the limits.</summary>
    internal sealed class Totals
    {
        public long WayNodeRefs;
        public long AreaMembers;
        public long Tags;
        public long TagCharacters;
    }

    /// <summary>What one reading of a file keeps.</summary>
    internal sealed class Sink(
        OsmData data, HashSet<long> wantedNodes, HashSet<long> wantedWays, Stage stage, OsmLimits limits, Totals totals)
    {
        public Stage Stage => stage;

        public OsmLimits Limits => limits;

        public bool Wants(long node) => wantedNodes.Contains(node);

        // Every reading meets these, so only the first counts them.
        public void Deleted()
        {
            if (stage == Stage.Relations)
            {
                data.Skip("elements marked as deleted in the file");
            }
        }

        public void Bounds(double south, double west, double north, double east)
        {
            var box = new GeoBox(south, west, north, east);
            if (box.IsValid)
            {
                data.Bounds = box;
            }
            else
            {
                data.Skip("bounds stated by the file that are no area (not used)");
            }
        }

        public void Node(long id, double latitude, double longitude, Dictionary<string, string>? tags)
        {
            if (Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180)
            {
                data.Nodes[id] = new OsmNode(latitude, longitude, Keep(tags));
            }
            else
            {
                data.Skip("nodes of ways at a latitude or longitude that doesn't exist");
            }
        }

        public void Way(long id, List<long> refs, Dictionary<string, string>? tags)
        {
            bool used = tags is not null && (tags.ContainsKey("highway") || tags.ContainsKey("railway")
                || AreaTags.IsWater(tags) || AreaTags.IsWaterway(tags) || AreaTags.IsBuilding(tags) || AreaTags.LandUse(tags) is not null);
            if (!used && !wantedWays.Contains(id))
            {
                return;
            }

            if (refs.Count > limits.WayNodes)
            {
                data.Skip(string.Create(CultureInfo.InvariantCulture, $"ways of more than {limits.WayNodes:N0} nodes"));
                return;
            }

            data.Ways.Add(new OsmWay(id, refs, Keep(tags) ?? new Dictionary<string, string>()));
            wantedNodes.UnionWith(refs);
            Within(data.Ways.Count, limits.Ways, "ways to import");
            Within(totals.WayNodeRefs += refs.Count, limits.WayNodeRefs, "nodes listed by ways to import");
            Within(wantedNodes.Count, limits.Nodes, "nodes to import");
        }

        public void Relation(long id, List<OsmMember> members, Dictionary<string, string>? tags)
        {
            data.Relations++;
            if (tags is null || tags.GetValueOrDefault("type") != "multipolygon"
                || !(AreaTags.IsWater(tags) || AreaTags.IsBuilding(tags) || AreaTags.LandUse(tags) is not null))
            {
                return;
            }

            if (members.Count > limits.AreaWays)
            {
                data.Skip(string.Create(CultureInfo.InvariantCulture, $"multipolygons of more than {limits.AreaWays:N0} ways"));
                data.LargeAreas++;
                return;
            }

            data.Areas.Add(new OsmRelation(id, members, Keep(tags)!));
            wantedWays.UnionWith(members.Select(member => member.Way));
            Within(data.Areas.Count, limits.Areas, "multipolygons to import");
            Within(totals.AreaMembers += members.Count, limits.AreaMembers, "ways listed by multipolygons");
            Within(totals.TagCharacters += members.Sum(member => (long)member.Role.Length), limits.TagCharacters, "characters of tags");
        }

        // The tags of an element that is kept, without those there is no sense in.
        private Dictionary<string, string>? Keep(Dictionary<string, string>? tags)
        {
            if (tags is null)
            {
                return null;
            }

            if (tags.Count > MaxTags)
            {
                data.Skip(string.Create(CultureInfo.InvariantCulture, $"elements with more than {MaxTags} tags (the rest of theirs not read)"));
                foreach (string key in tags.Keys.Skip(MaxTags).ToList())
                {
                    tags.Remove(key);
                }
            }

            foreach ((string key, string value) in tags)
            {
                if (key.Length > MaxTagLength || value.Length > MaxTagLength)
                {
                    data.Skip(string.Create(CultureInfo.InvariantCulture, $"tags longer than {MaxTagLength:N0} characters"));
                    tags.Remove(key);
                    continue;
                }

                totals.TagCharacters += key.Length + value.Length;
            }

            Within(totals.Tags += tags.Count, limits.Tags, "tags");
            Within(totals.TagCharacters, limits.TagCharacters, "characters of tags");
            return tags;
        }

        private static void Within(long count, long most, string what)
        {
            if (count > most)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture, $"The file has more than {most:N0} {what}: cut a smaller extract from it first."));
            }
        }
    }
}
