using System.IO.Compression;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Core.Maps;

/// <summary>
/// Reads and writes saved maps (decision 0054): a gzipped little-endian binary file. A file may come from anywhere,
/// so reading checks every count against what is left to read and the map limits before using it.
/// </summary>
public static class MapFile
{
    /// <summary>The usual extension of a saved map.</summary>
    public const string Extension = ".smap";

    /// <summary>
    /// The version written. Version 2 may have roads with no lanes one way (decision 0067). Version 3 has each
    /// building's capacity, 0 for the usual one (decision 0072). Older versions are still read.
    /// </summary>
    public const int Version = 3;

    private const int OldestVersion = 1;

    private const int Magic = 0x50414D53; // "SMAP".
    private const int MaxCellsAcross = 4000;
    private const int MaxCells = 1_000_000;
    private const int MaxItems = 2_000_000; // Of each sort, and of polyline points in all.

    /// <summary>Whether a file starts as a saved map does, that is as a gzip stream.</summary>
    public static bool LooksLikeOne(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        long at = stream.Position;
        bool gzip = stream.ReadByte() == 0x1F && stream.ReadByte() == 0x8B;
        stream.Position = at;
        return gzip;
    }

    /// <summary>Writes a map.</summary>
    public static void Write(Stream stream, MapData map)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(map);
        using var gzip = new GZipStream(stream, CompressionLevel.Optimal, leaveOpen: true);
        using var writer = new BinaryWriter(gzip);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write(map.Info is not null);
        if (map.Info is { } info)
        {
            writer.Write(info.Attribution);
            writer.Write(info.Source);
        }

        writer.Write(map.Land.Width);
        writer.Write(map.Land.Height);
        writer.Write(map.Land.CellSize);
        foreach (LandType cell in map.Land.Cells)
        {
            writer.Write((byte)cell);
        }

        foreach (double height in map.Land.CornerElevations)
        {
            writer.Write(height);
        }

        List(map.Nodes, node => Point(node.Position));
        List(map.Segments, segment =>
        {
            writer.Write(segment.Start);
            writer.Write(segment.End);
            writer.Write((byte)segment.Kind);
            writer.Write((byte)segment.Pavements);
            writer.Write(segment.SpeedLimit ?? 0);
            writer.Write((byte)segment.LanesForward);
            writer.Write((byte)segment.LanesBackward);
            writer.Write(segment.HasTram);
            List(segment.Inner, Point);
        });
        List(map.Buildings, building =>
        {
            writer.Write((byte)building.Type);
            writer.Write(building.X);
            writer.Write(building.Y);
            writer.Write(building.Capacity ?? 0);
        });
        List(map.Signals, signal =>
        {
            writer.Write(signal.Node);
            writer.Write(signal.Signal.GreenSeconds);
            writer.Write(signal.Signal.LeftSeconds);
            writer.Write(signal.Signal.OffsetSeconds);
        });
        List(map.Crossings, crossing =>
        {
            writer.Write(crossing.Node);
            writer.Write((byte)crossing.Kind);
        });
        List(map.TurnArrows, arrows =>
        {
            writer.Write(arrows.Segment);
            writer.Write(arrows.AtStart);
            List(arrows.Lanes, lane => writer.Write((byte)lane));
        });
        List(map.Stops, stop =>
        {
            writer.Write(stop.Name);
            writer.Write(stop.Segment);
            writer.Write(stop.Offset);
            writer.Write((byte)(stop.OnLeft switch { null => 0, false => 1, true => 2 }));
            writer.Write(stop.Forward);
            writer.Write((byte)stop.Mode);
        });
        List(map.Lines, line =>
        {
            writer.Write(line.Name);
            writer.Write((byte)line.Mode);
            writer.Write(line.IntervalSeconds);
            writer.Write(line.Capacity);
            List(line.Patterns, pattern => List(pattern, writer.Write));
        });

        void List<T>(IReadOnlyList<T> items, Action<T> write)
        {
            writer.Write(items.Count);
            foreach (T item in items)
            {
                write(item);
            }
        }

        void Point(Point3 point)
        {
            writer.Write(point.X);
            writer.Write(point.Y);
            writer.Write(point.Z);
        }
    }

    /// <summary>Reads a map. It isn't checked against the world's rules: <see cref="World.Load"/> does that.</summary>
    /// <exception cref="InvalidDataException">It isn't a saved map this version can read.</exception>
    public static MapData Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var buffered = new BufferedStream(gzip);
            using var reader = new BinaryReader(buffered);
            MapData map = ReadMap(reader);
            if (buffered.ReadByte() != -1)
            {
                throw new InvalidDataException("The map file has more in it than a map.");
            }

            return map;
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("The map file ends early.", exception);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("The map file is damaged.", exception);
        }
    }

    private static MapData ReadMap(BinaryReader reader)
    {
        if (reader.ReadInt32() != Magic)
        {
            throw new InvalidDataException("It isn't a saved map.");
        }

        if (reader.ReadInt32() is var version && version is < OldestVersion or > Version)
        {
            throw new InvalidDataException($"It is a saved map of version {version}; this reads versions {OldestVersion} to {Version}.");
        }

        MapInfo? info = reader.ReadBoolean() ? new MapInfo(reader.ReadString(), reader.ReadString()) : null;
        int width = reader.ReadInt32(), height = reader.ReadInt32();
        double cellSize = reader.ReadDouble();
        if (width is < 1 or > MaxCellsAcross || height is < 1 or > MaxCellsAcross || (long)width * height > MaxCells
            || !(cellSize is >= 1 and <= 1000))
        {
            throw new InvalidDataException("The map's grid is out of range.");
        }

        var cells = new LandType[width * height];
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = (LandType)reader.ReadByte();
        }

        var heights = new double[(width + 1) * (height + 1)];
        for (int i = 0; i < heights.Length; i++)
        {
            heights[i] = reader.ReadDouble();
        }

        long points = 0, calls = 0;
        List<NodeData> nodes = List(() => new NodeData(Point()));
        List<SegmentData> segments = List(() =>
        {
            int start = reader.ReadInt32(), end = reader.ReadInt32();
            var kind = (RoadKind)reader.ReadByte();
            var pavements = (Pavements)reader.ReadByte();
            double limit = reader.ReadDouble();
            int forward = reader.ReadByte(), backward = reader.ReadByte();
            bool tram = reader.ReadBoolean();
            List<Point3> inner = List(Point);
            if ((points += inner.Count) > MaxItems)
            {
                throw new InvalidDataException("The map has too many points.");
            }

            return new SegmentData(start, end, inner)
            {
                Kind = kind,
                Pavements = pavements,
                SpeedLimit = limit == 0 ? null : limit,
                LanesForward = forward,
                LanesBackward = backward,
                HasTram = tram,
            };
        });
        List<BuildingData> buildings = List(() =>
        {
            var building = new BuildingData((BuildingType)reader.ReadByte(), reader.ReadInt32(), reader.ReadInt32());
            int capacity = version >= 3 ? reader.ReadInt32() : 0;
            return capacity == 0 ? building : building with { Capacity = capacity };
        });
        List<SignalData> signals = List(() => new SignalData(
            reader.ReadInt32(), new TrafficSignal(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble())));
        List<CrossingData> crossings = List(() => new CrossingData(reader.ReadInt32(), (CrossingKind)reader.ReadByte()));
        List<ArrowData> arrows = List(() => new ArrowData(
            reader.ReadInt32(), reader.ReadBoolean(), List(() => (TurnArrows)reader.ReadByte(), RoadSegment.MaxLanes)));
        List<StopData> stops = List(() => new StopData(
            reader.ReadString(), reader.ReadInt32(), reader.ReadDouble(),
            reader.ReadByte() switch { 0 => null, 1 => false, _ => true }, reader.ReadBoolean(), (TransitMode)reader.ReadByte()));
        List<LineData> lines = List(() =>
        {
            string name = reader.ReadString();
            var mode = (TransitMode)reader.ReadByte();
            double interval = reader.ReadDouble();
            int capacity = reader.ReadInt32();
            return new LineData(name, mode, [.. List(Pattern, 2)], interval, capacity);
        });

        IReadOnlyList<int> Pattern()
        {
            List<int> pattern = List(reader.ReadInt32);
            if ((calls += pattern.Count) > MaxItems)
            {
                throw new InvalidDataException("The map's lines have too many stops.");
            }

            return pattern;
        }

        return new MapData(new LandData(width, height, cellSize, cells, heights), nodes, segments)
        {
            Buildings = buildings,
            Signals = signals,
            Crossings = crossings,
            TurnArrows = arrows,
            Stops = stops,
            Lines = lines,
            Info = info,
        };

        // Items are added as they are read, so a false count can't make room for more than the file holds.
        List<T> List<T>(Func<T> read, int most = MaxItems)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > most)
            {
                throw new InvalidDataException("The map file has a count out of range.");
            }

            var items = new List<T>();
            for (int i = 0; i < count; i++)
            {
                items.Add(read());
            }

            return items;
        }

        Point3 Point() => new(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
    }
}
