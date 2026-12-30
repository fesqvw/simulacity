using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Simulacity.Import.Osm;

namespace Simulacity.Tests;

/// <summary>
/// A small made-up OpenStreetMap file, laid out in metres in a 500 m square, written as XML or as PBF. No data of
/// OpenStreetMap's is in it.
/// </summary>
internal sealed class OsmFixture
{
    public static readonly GeoBox Box = new(52, 5, 52 + (499.9 / 111265.0), 5 + (499.9 / 68677.0));

    private readonly Projection _projection = new(Box);
    private readonly Dictionary<long, (double Latitude, double Longitude, Dictionary<string, string> Tags)> _nodes = [];
    private readonly List<(long Id, long[] Nodes, Dictionary<string, string> Tags)> _ways = [];

    private readonly List<((long Way, string Role)[] Members, Dictionary<string, string> Tags)> _relations = [];

    /// <summary>A relation of ways, numbered from 1 in the order they were added, with their roles.</summary>
    public OsmFixture Relation(string tags, params (long Way, string Role)[] members)
    {
        _relations.Add((members, Tags(tags)));
        return this;
    }

    /// <summary>A node at a place in metres from the box's south-west corner.</summary>
    public OsmFixture Node(long id, double x, double y, string tags = "")
    {
        _nodes[id] = (Box.South + (y / _projection.MetresPerDegreeNorth), Box.West + (x / _projection.MetresPerDegreeEast), Tags(tags));
        return this;
    }

    /// <summary>A way through nodes, with tags written as <c>highway=residential;oneway=yes</c>.</summary>
    public OsmFixture Way(string tags, params long[] nodes)
    {
        _ways.Add((_ways.Count + 1, nodes, Tags(tags)));
        return this;
    }

    public ImportResult Import(ImportOptions? options = null) =>
        OsmImporter.Import(OsmReader.Read(new MemoryStream(Xml())), options ?? new ImportOptions { Box = Box });

    public byte[] Xml()
    {
        var root = new XElement("osm", new XAttribute("version", "0.6"),
            new XElement("bounds", new XAttribute("minlat", Text(Box.South)), new XAttribute("minlon", Text(Box.West)),
                new XAttribute("maxlat", Text(Box.North)), new XAttribute("maxlon", Text(Box.East))));
        foreach ((long id, var node) in _nodes)
        {
            root.Add(new XElement("node", new XAttribute("id", id), new XAttribute("lat", Text(node.Latitude)),
                new XAttribute("lon", Text(node.Longitude)), TagElements(node.Tags)));
        }

        foreach ((long id, long[] nodes, var tags) in _ways)
        {
            root.Add(new XElement("way", new XAttribute("id", id),
                nodes.Select(n => new XElement("nd", new XAttribute("ref", n))), TagElements(tags)));
        }

        root.Add(new XElement("relation", new XAttribute("id", 1)));
        for (int i = 0; i < _relations.Count; i++)
        {
            root.Add(new XElement("relation", new XAttribute("id", i + 2),
                _relations[i].Members.Select(m => new XElement("member", new XAttribute("type", "way"),
                    new XAttribute("ref", m.Way), new XAttribute("role", m.Role))),
                TagElements(_relations[i].Tags)));
        }

        return Encoding.UTF8.GetBytes(root.ToString());

        static IEnumerable<XElement> TagElements(Dictionary<string, string> tags) =>
            tags.Select(tag => new XElement("tag", new XAttribute("k", tag.Key), new XAttribute("v", tag.Value)));
    }

    /// <summary>The same as a PBF file: a header and one zlib block with dense nodes, ways and a relation.</summary>
    public byte[] Pbf()
    {
        List<string> strings = [""];
        ulong Index(string text)
        {
            int at = strings.IndexOf(text);
            if (at < 0)
            {
                strings.Add(text);
                at = strings.Count - 1;
            }

            return (ulong)at;
        }

        var ids = new List<byte>();
        var lats = new List<byte>();
        var lons = new List<byte>();
        var tagList = new List<byte>();
        long lastId = 0, lastLat = 0, lastLon = 0;
        foreach ((long id, var node) in _nodes.OrderBy(n => n.Key))
        {
            long lat = (long)Math.Round(node.Latitude * 1e7), lon = (long)Math.Round(node.Longitude * 1e7);
            Signed(ids, id - lastId);
            Signed(lats, lat - lastLat);
            Signed(lons, lon - lastLon);
            (lastId, lastLat, lastLon) = (id, lat, lon);
            foreach ((string key, string value) in node.Tags)
            {
                Varint(tagList, Index(key));
                Varint(tagList, Index(value));
            }

            Varint(tagList, 0);
        }

        var group = new List<byte>();
        Field(group, 2, [.. Bytes(1, ids), .. Bytes(8, lats), .. Bytes(9, lons), .. Bytes(10, tagList)]);
        foreach ((long id, long[] nodes, var tags) in _ways)
        {
            var way = new List<byte>();
            Varint(way, 1 << 3);
            Varint(way, (ulong)id);
            var keys = new List<byte>();
            var values = new List<byte>();
            var refs = new List<byte>();
            foreach ((string key, string value) in tags)
            {
                Varint(keys, Index(key));
                Varint(values, Index(value));
            }

            long last = 0;
            foreach (long node in nodes)
            {
                Signed(refs, node - last);
                last = node;
            }

            Field(group, 3, [.. way, .. Bytes(2, keys), .. Bytes(3, values), .. Bytes(8, refs)]);
        }

        Field(group, 4, [8, 1]);
        for (int i = 0; i < _relations.Count; i++)
        {
            var relation = new List<byte>();
            Varint(relation, 1 << 3);
            Varint(relation, (ulong)(i + 2));
            var keys = new List<byte>();
            var values = new List<byte>();
            var roles = new List<byte>();
            var refs = new List<byte>();
            var types = new List<byte>();
            foreach ((string key, string value) in _relations[i].Tags)
            {
                Varint(keys, Index(key));
                Varint(values, Index(value));
            }

            long last = 0;
            foreach ((long way, string role) in _relations[i].Members)
            {
                Varint(roles, Index(role));
                Signed(refs, way - last);
                Varint(types, 1);
                last = way;
            }

            Field(group, 4, [.. relation, .. Bytes(2, keys), .. Bytes(3, values), .. Bytes(8, roles), .. Bytes(9, refs), .. Bytes(10, types)]);
        }

        var table = new List<byte>();
        foreach (string text in strings)
        {
            Field(table, 1, Encoding.UTF8.GetBytes(text));
        }

        var header = new List<byte>();
        Field(header, 4, Encoding.UTF8.GetBytes("OsmSchema-V0.6"));
        Field(header, 4, Encoding.UTF8.GetBytes("DenseNodes"));
        return [.. Block("OSMHeader", [.. header]), .. Block("OSMData", [.. Bytes(1, table), .. Bytes(2, group)])];

        static byte[] Block(string type, byte[] content)
        {
            var zipped = new MemoryStream();
            using (var zlib = new ZLibStream(zipped, CompressionMode.Compress, leaveOpen: true))
            {
                zlib.Write(content);
            }

            var blob = new List<byte>();
            Varint(blob, 2 << 3);
            Varint(blob, (ulong)content.Length);
            Field(blob, 3, zipped.ToArray());
            var head = new List<byte>();
            Field(head, 1, Encoding.UTF8.GetBytes(type));
            Varint(head, 3 << 3);
            Varint(head, (ulong)blob.Count);
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, head.Count);
            return [.. length, .. head, .. blob];
        }
    }

    private static Dictionary<string, string> Tags(string tags) =>
        tags.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(tag => tag.Split('=')).ToDictionary(t => t[0], t => t[1]);

    private static string Text(double value) => value.ToString("0.0000000", CultureInfo.InvariantCulture);

    private static void Varint(List<byte> into, ulong value)
    {
        for (; value >= 0x80; value >>= 7)
        {
            into.Add((byte)(value | 0x80));
        }

        into.Add((byte)value);
    }

    private static void Signed(List<byte> into, long value) => Varint(into, (ulong)((value << 1) ^ (value >> 63)));

    private static void Field(List<byte> into, int field, IReadOnlyCollection<byte> content)
    {
        Varint(into, (ulong)((field << 3) | 2));
        Varint(into, (ulong)content.Count);
        into.AddRange(content);
    }

    private static List<byte> Bytes(int field, IReadOnlyCollection<byte> content)
    {
        var into = new List<byte>();
        Field(into, field, content);
        return into;
    }
}
