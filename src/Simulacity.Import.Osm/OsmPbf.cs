using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Simulacity.Import.Osm;

/// <summary>
/// The PBF form of an OpenStreetMap file, as far as the importer needs it: blocks stored raw or with zlib, plain and
/// dense nodes, ways and relations. See https://wiki.openstreetmap.org/wiki/PBF_Format. It is read by
/// hand so that no library is needed; everything is bounded, as the file is untrusted.
/// </summary>
internal static class OsmPbf
{
    // The limits the format itself sets.
    private const int MaxHeader = 64 * 1024;
    private const int MaxBlob = 32 * 1024 * 1024;
    private const int MaxTags = 500;
    private const int MaxMembers = 100_000;

    // Writers put about 8,000 things in a block. These keep what is made of one small beside the machine's memory.
    private const int MaxStrings = 2_000_000;
    private const int MaxGroups = 100_000;
    private const int MaxNumbers = 4_000_000;

    public static void Read(Stream stream, OsmReader.Sink sink)
    {
        try
        {
            var prefix = new byte[4];
            long unpackedTotal = 0;
            while (true)
            {
                int got = stream.ReadAtLeast(prefix, 4, throwOnEndOfStream: false);
                if (got == 0)
                {
                    return;
                }

                if (got < 4)
                {
                    throw new InvalidDataException("The PBF file ends early.");
                }

                int headerLength = BinaryPrimitives.ReadInt32BigEndian(prefix);
                if (headerLength is <= 0 or > MaxHeader)
                {
                    throw new InvalidDataException("The PBF file has a header of an impossible size.");
                }

                string type = string.Empty;
                int size = 0;
                var header = new Message(Exactly(stream, headerLength));
                while (header.Next(out int field, out int wire))
                {
                    if (field == 1 && wire == 2)
                    {
                        type = header.String();
                    }
                    else if (field == 3 && wire == 0)
                    {
                        size = checked((int)header.Varint());
                    }
                    else
                    {
                        header.Skip(wire);
                    }
                }

                if (size is < 0 or > MaxBlob)
                {
                    throw new InvalidDataException("The PBF file has a block of an impossible size.");
                }

                byte[] blob = Exactly(stream, size);
                if (type is not ("OSMHeader" or "OSMData"))
                {
                    continue;
                }

                byte[] content = Unpack(blob);
                if ((unpackedTotal += content.Length) > sink.Limits.UnpackedBytes)
                {
                    throw new InvalidDataException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The PBF file unpacks to more than {sink.Limits.UnpackedBytes:N0} bytes: cut a smaller extract from it first."));
                }

                if (type == "OSMHeader")
                {
                    ReadHeader(new Message(content), sink);
                }
                else
                {
                    ReadBlock(new Message(content), sink);
                }
            }
        }
        catch (Exception exception) when (exception is EndOfStreamException or OverflowException or ArgumentException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("The PBF file is damaged.", exception);
        }
    }

    private static byte[] Exactly(Stream stream, int length)
    {
        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static byte[] Unpack(byte[] blob)
    {
        var message = new Message(blob);
        ReadOnlyMemory<byte> raw = default, zipped = default;
        int rawSize = -1;
        while (message.Next(out int field, out int wire))
        {
            switch (field, wire)
            {
                case (1, 2):
                    raw = message.Bytes();
                    break;
                case (2, 0):
                    rawSize = checked((int)message.Varint());
                    break;
                case (3, 2):
                    zipped = message.Bytes();
                    break;
                case (>= 4 and <= 7, 2):
                    throw new InvalidDataException("The PBF file is compressed some other way than with zlib, which isn't read.");
                default:
                    message.Skip(wire);
                    break;
            }
        }

        if (zipped.IsEmpty)
        {
            return raw.ToArray();
        }

        if (rawSize is < 0 or > MaxBlob)
        {
            throw new InvalidDataException("The PBF file has a block of an impossible size.");
        }

        var unpacked = new byte[rawSize];
        using var zlib = new ZLibStream(new MemoryStream(zipped.ToArray()), CompressionMode.Decompress);
        try
        {
            zlib.ReadExactly(unpacked);
        }
        catch (IOException exception) when (exception is not EndOfStreamException)
        {
            // zlib has an error of its own, a kind of IOException, for some damage.
            throw new InvalidDataException("The PBF file is damaged.", exception);
        }

        return unpacked;
    }

    private static void ReadHeader(Message header, OsmReader.Sink sink)
    {
        while (header.Next(out int field, out int wire))
        {
            if (field == 1 && wire == 2)
            {
                double left = 0, right = 0, top = 0, bottom = 0;
                var box = new Message(header.Bytes());
                while (box.Next(out int side, out int kind))
                {
                    if (kind != 0)
                    {
                        box.Skip(kind);
                        continue;
                    }

                    double degrees = box.Signed() * 1e-9;
                    (left, right, top, bottom) = side switch
                    {
                        1 => (degrees, right, top, bottom),
                        2 => (left, degrees, top, bottom),
                        3 => (left, right, degrees, bottom),
                        4 => (left, right, top, degrees),
                        _ => (left, right, top, bottom),
                    };
                }

                if (sink.Stage == OsmReader.Stage.Ways)
                {
                    sink.Bounds(bottom, left, top, right);
                }
            }
            else if (field == 4 && wire == 2)
            {
                string feature = header.String();
                if (feature is not ("OsmSchema-V0.6" or "DenseNodes"))
                {
                    throw new InvalidDataException($"The PBF file needs '{feature}', which isn't read.");
                }
            }
            else
            {
                header.Skip(wire);
            }
        }
    }

    private static void ReadBlock(Message block, OsmReader.Sink sink)
    {
        var strings = new List<string>();
        var groups = new List<ReadOnlyMemory<byte>>();
        long granularity = 100, latitudeOffset = 0, longitudeOffset = 0;
        while (block.Next(out int field, out int wire))
        {
            switch (field, wire)
            {
                case (1, 2):
                    var table = new Message(block.Bytes());
                    while (table.Next(out int entry, out int kind))
                    {
                        if (entry == 1 && kind == 2)
                        {
                            if (strings.Count >= MaxStrings)
                            {
                                throw new InvalidDataException("A block of the PBF file has too many strings.");
                            }

                            strings.Add(table.String());
                        }
                        else
                        {
                            table.Skip(kind);
                        }
                    }

                    break;
                case (2, 2):
                    if (groups.Count >= MaxGroups)
                    {
                        throw new InvalidDataException("A block of the PBF file has too many groups.");
                    }

                    groups.Add(block.Bytes());
                    break;
                case (17, 0):
                    granularity = (long)block.Varint();
                    break;
                case (19, 0):
                    latitudeOffset = (long)block.Varint();
                    break;
                case (20, 0):
                    longitudeOffset = (long)block.Varint();
                    break;
                default:
                    block.Skip(wire);
                    break;
            }
        }

        double Latitude(long value) => 1e-9 * (latitudeOffset + (granularity * value));
        double Longitude(long value) => 1e-9 * (longitudeOffset + (granularity * value));

        Dictionary<string, string>? Tags(List<long> keys, List<long> values)
        {
            if (keys.Count == 0)
            {
                return null;
            }

            var tags = new Dictionary<string, string>();
            if (keys.Count != values.Count)
            {
                throw new InvalidDataException("The PBF file has tags that don't add up.");
            }

            // One over the most that are read, so that the sink can tell there were more.
            for (int i = 0; i < keys.Count && tags.Count <= MaxTags; i++)
            {
                tags[strings[checked((int)keys[i])]] = strings[checked((int)values[i])];
            }

            return tags;
        }

        foreach (ReadOnlyMemory<byte> bytes in groups)
        {
            var group = new Message(bytes);
            while (group.Next(out int field, out int wire))
            {
                if (wire != 2)
                {
                    group.Skip(wire);
                    continue;
                }

                ReadOnlyMemory<byte> item = group.Bytes();
                if (field == 1 && sink.Stage == OsmReader.Stage.Nodes)
                {
                    PlainNode(new Message(item));
                }
                else if (field == 2 && sink.Stage == OsmReader.Stage.Nodes)
                {
                    DenseNodes(new Message(item));
                }
                else if (field == 3 && sink.Stage == OsmReader.Stage.Ways)
                {
                    Way(new Message(item));
                }
                else if (field == 4 && sink.Stage == OsmReader.Stage.Relations)
                {
                    Relation(new Message(item));
                }
            }
        }

        void PlainNode(Message node)
        {
            long id = 0, lat = 0, lon = 0;
            List<long> keys = [], values = [];
            while (node.Next(out int field, out int wire))
            {
                switch (field, wire)
                {
                    case (1, 0):
                        id = node.Signed();
                        break;
                    case (2, 2):
                        node.Packed(keys, signed: false);
                        break;
                    case (3, 2):
                        node.Packed(values, signed: false);
                        break;
                    case (8, 0):
                        lat = node.Signed();
                        break;
                    case (9, 0):
                        lon = node.Signed();
                        break;
                    default:
                        node.Skip(wire);
                        break;
                }
            }

            if (sink.Wants(id))
            {
                sink.Node(id, Latitude(lat), Longitude(lon), Tags(keys, values));
            }
        }

        // Dense nodes store each value as a difference from the one before, and every node's tags in one list, each
        // node's ending with a 0.
        void DenseNodes(Message dense)
        {
            List<long> ids = [], lats = [], lons = [], keysAndValues = [];
            while (dense.Next(out int field, out int wire))
            {
                switch (field, wire)
                {
                    case (1, 2):
                        dense.Packed(ids, signed: true);
                        break;
                    case (8, 2):
                        dense.Packed(lats, signed: true);
                        break;
                    case (9, 2):
                        dense.Packed(lons, signed: true);
                        break;
                    case (10, 2):
                        dense.Packed(keysAndValues, signed: false);
                        break;
                    default:
                        dense.Skip(wire);
                        break;
                }
            }

            if (lats.Count != ids.Count || lons.Count != ids.Count)
            {
                throw new InvalidDataException("The PBF file has dense nodes that don't add up.");
            }

            long id = 0, lat = 0, lon = 0;
            int tag = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                id += ids[i];
                lat += lats[i];
                lon += lons[i];
                List<long> keys = [], values = [];
                while (tag + 1 < keysAndValues.Count && keysAndValues[tag] != 0)
                {
                    keys.Add(keysAndValues[tag]);
                    values.Add(keysAndValues[tag + 1]);
                    tag += 2;
                }

                tag++;
                if (sink.Wants(id))
                {
                    sink.Node(id, Latitude(lat), Longitude(lon), Tags(keys, values));
                }
            }
        }

        void Relation(Message relation)
        {
            long id = 0;
            List<long> keys = [], values = [], roles = [], deltas = [], types = [];
            while (relation.Next(out int field, out int wire))
            {
                switch (field, wire)
                {
                    case (1, 0):
                        id = (long)relation.Varint();
                        break;
                    case (2, 2):
                        relation.Packed(keys, signed: false);
                        break;
                    case (3, 2):
                        relation.Packed(values, signed: false);
                        break;
                    case (8, 2):
                        relation.Packed(roles, signed: false);
                        break;
                    case (9, 2):
                        relation.Packed(deltas, signed: true);
                        break;
                    case (10, 2):
                        relation.Packed(types, signed: false);
                        break;
                    default:
                        relation.Skip(wire);
                        break;
                }
            }

            if (deltas.Count > MaxMembers)
            {
                throw new InvalidDataException("A relation has too many members.");
            }

            if (roles.Count != deltas.Count || types.Count != deltas.Count)
            {
                throw new InvalidDataException("The PBF file has a relation that doesn't add up.");
            }

            long at = 0;
            var members = new List<OsmMember>();
            for (int i = 0; i < deltas.Count; i++)
            {
                at += deltas[i];
                if (types[i] == 1) // A way.
                {
                    members.Add(new OsmMember(at, strings[checked((int)roles[i])]));
                }
            }

            sink.Relation(id, members, Tags(keys, values));
        }

        void Way(Message way)
        {
            long id = 0;
            List<long> keys = [], values = [], deltas = [];
            while (way.Next(out int field, out int wire))
            {
                switch (field, wire)
                {
                    case (1, 0):
                        id = (long)way.Varint();
                        break;
                    case (2, 2):
                        way.Packed(keys, signed: false);
                        break;
                    case (3, 2):
                        way.Packed(values, signed: false);
                        break;
                    case (8, 2):
                        way.Packed(deltas, signed: true);
                        break;
                    default:
                        way.Skip(wire);
                        break;
                }
            }

            long at = 0;
            sink.Way(id, [.. deltas.Select(delta => at += delta)], Tags(keys, values));
        }
    }

    /// <summary>A protocol buffers message, read field by field.</summary>
    private sealed class Message(ReadOnlyMemory<byte> bytes)
    {
        private int _at;

        public bool Next(out int field, out int wire)
        {
            if (_at >= bytes.Length)
            {
                (field, wire) = (0, 0);
                return false;
            }

            ulong key = Varint();
            (field, wire) = (checked((int)(key >> 3)), (int)(key & 7));
            return true;
        }

        public ulong Varint()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                byte next = bytes.Span[_at++];
                value |= (ulong)(next & 0x7F) << shift;
                if (next < 0x80)
                {
                    return value;
                }
            }

            throw new InvalidDataException("The PBF file has a number that doesn't end.");
        }

        public long Signed()
        {
            ulong value = Varint();
            return (long)(value >> 1) ^ -(long)(value & 1);
        }

        public ReadOnlyMemory<byte> Bytes()
        {
            int length = checked((int)Varint());
            ReadOnlyMemory<byte> part = bytes.Slice(_at, length);
            _at += length;
            return part;
        }

        public string String() => Encoding.UTF8.GetString(Bytes().Span);

        public void Packed(List<long> into, bool signed)
        {
            var packed = new Message(Bytes());
            while (packed._at < packed.Length)
            {
                if (into.Count >= MaxNumbers)
                {
                    throw new InvalidDataException("A block of the PBF file has too long a list.");
                }

                into.Add(signed ? packed.Signed() : (long)packed.Varint());
            }
        }

        private int Length => bytes.Length;

        private void Advance(int count)
        {
            if (count > bytes.Length - _at)
            {
                throw new InvalidDataException("The PBF file has a field that runs past its block.");
            }

            _at += count;
        }

        public void Skip(int wire)
        {
            switch (wire)
            {
                case 0:
                    Varint();
                    break;
                case 1:
                    Advance(8);
                    break;
                case 2:
                    Bytes();
                    break;
                case 5:
                    Advance(4);
                    break;
                default:
                    throw new InvalidDataException("The PBF file has a field of an unknown kind.");
            }
        }
    }
}
