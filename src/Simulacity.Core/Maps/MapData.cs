using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Core.Maps;

/// <summary>
/// A whole map as plain data, to load in one go with <see cref="World.Load"/> or take out with
/// <see cref="World.Export"/> (decision 0053). Things refer to one another by their place in these lists, from 0:
/// IDs are given on loading, in list order, from 1.
/// </summary>
/// <param name="Land">The land grid and its heights.</param>
/// <param name="Nodes">The road nodes.</param>
/// <param name="Segments">The road segments.</param>
public sealed record MapData(LandData Land, IReadOnlyList<NodeData> Nodes, IReadOnlyList<SegmentData> Segments)
{
    /// <summary>The buildings.</summary>
    public IReadOnlyList<BuildingData> Buildings { get; init; } = [];

    /// <summary>The traffic signals.</summary>
    public IReadOnlyList<SignalData> Signals { get; init; } = [];

    /// <summary>The marked crossings.</summary>
    public IReadOnlyList<CrossingData> Crossings { get; init; } = [];

    /// <summary>The turn arrows that were set by hand.</summary>
    public IReadOnlyList<ArrowData> TurnArrows { get; init; } = [];

    /// <summary>The stops.</summary>
    public IReadOnlyList<StopData> Stops { get; init; } = [];

    /// <summary>The lines.</summary>
    public IReadOnlyList<LineData> Lines { get; init; } = [];

    /// <summary>Where the map's data came from, or <see langword="null"/> for a map made here.</summary>
    public MapInfo? Info { get; init; }
}

/// <summary>Where a map's data came from, which goes with it wherever it is saved or shown (decision 0053).</summary>
/// <param name="Attribution">The credit to show wherever the map is shown.</param>
/// <param name="Source">What it was made from, such as a file name and the area taken.</param>
public sealed record MapInfo(string Attribution, string Source);

/// <summary>The land grid.</summary>
/// <param name="Width">Cells from west to east.</param>
/// <param name="Height">Cells from south to north.</param>
/// <param name="CellSize">The side of a cell in metres.</param>
/// <param name="Cells">One land type per cell, row by row from the south.</param>
/// <param name="CornerElevations">The height at each cell corner, row by row from the south.</param>
public sealed record LandData(
    int Width, int Height, double CellSize, IReadOnlyList<LandType> Cells, IReadOnlyList<double> CornerElevations)
{
    /// <summary>Flat dry ground at height 0.</summary>
    public static LandData Flat(int width, int height, double cellSize) =>
        new(width, height, cellSize, new LandType[checked(width * height)], new double[checked((width + 1) * (height + 1))]);
}

/// <summary>A road node.</summary>
public readonly record struct NodeData(Point3 Position);

/// <summary>A road segment.</summary>
/// <param name="Start">The index of its start node.</param>
/// <param name="End">The index of its end node.</param>
/// <param name="Inner">The points of its polyline between the two nodes.</param>
public sealed record SegmentData(int Start, int End, IReadOnlyList<Point3> Inner)
{
    /// <summary>A road, footpath, tramway or railway.</summary>
    public RoadKind Kind { get; init; }

    /// <summary>Which sides of a road have a pavement. Ignored for other kinds that have none.</summary>
    public Pavements Pavements { get; init; } = Pavements.Both;

    /// <summary>The speed limit in metres per second, or <see langword="null"/>.</summary>
    public double? SpeedLimit { get; init; }

    /// <summary>Lanes from start to end.</summary>
    public int LanesForward { get; init; } = 1;

    /// <summary>Lanes from end to start.</summary>
    public int LanesBackward { get; init; } = 1;

    /// <summary>Whether a road has tram track in it.</summary>
    public bool HasTram { get; init; }
}

/// <summary>A building on a cell.</summary>
public readonly record struct BuildingData(BuildingType Type, int X, int Y)
{
    /// <summary>Its own number of residents or jobs, or <see langword="null"/> for the usual one of its type.</summary>
    public int? Capacity { get; init; }
}

/// <summary>Traffic signals on a node.</summary>
public sealed record SignalData(int Node, TrafficSignal Signal);

/// <summary>A marked crossing on a node.</summary>
public sealed record CrossingData(int Node, CrossingKind Kind);

/// <summary>The turn arrows set for the lanes into one end of a segment.</summary>
public sealed record ArrowData(int Segment, bool AtStart, IReadOnlyList<TurnArrows> Lanes);

/// <summary>A stop, as <see cref="Stop"/>.</summary>
public sealed record StopData(string Name, int Segment, double Offset, bool? OnLeft, bool Forward, TransitMode Mode);

/// <summary>A line, as <see cref="Line"/>, its patterns listing stops by index.</summary>
public sealed record LineData(
    string Name, TransitMode Mode, IReadOnlyList<IReadOnlyList<int>> Patterns, double IntervalSeconds, int Capacity);

/// <summary>Something wrong with a map (decision 0053). Those before <see cref="CrossingWithoutJunction"/> stop it loading.</summary>
public enum MapIssueKind
{
    /// <summary>A road at ground level over water.</summary>
    RoadInWater,

    /// <summary>A building on water.</summary>
    BuildingInWater,

    /// <summary>A road through a building at ground level.</summary>
    RoadThroughBuilding,

    /// <summary>A railway sharing a node with a road or path: a level crossing has no node.</summary>
    RailMeetsRoad,

    /// <summary>A railway that bends more sharply than a train can take.</summary>
    SharpRail,

    /// <summary>Two segments that cross or touch at the same height with no node there. They aren't joined.</summary>
    CrossingWithoutJunction,

    /// <summary>Two segments lying along each other at the same height.</summary>
    Overlap,

    /// <summary>Two nodes in the same place.</summary>
    NodesTogether,
}

/// <summary>One thing wrong with a map.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Where">Where it is.</param>
/// <param name="Message">A description for a person.</param>
public sealed record MapIssue(MapIssueKind Kind, Point3 Where, string Message)
{
    /// <summary>The index of the segment concerned, if there is one.</summary>
    public int? Segment { get; init; }

    /// <summary>The index of the second segment, for a meeting of two.</summary>
    public int? OtherSegment { get; init; }

    /// <summary>The index of the building concerned, if there is one.</summary>
    public int? Building { get; init; }

    /// <summary>Whether the map can't be loaded with it.</summary>
    public bool IsError => Kind < MapIssueKind.CrossingWithoutJunction;
}

/// <summary>A map was refused for breaking the world's rules.</summary>
public sealed class MapRuleException(IReadOnlyList<MapIssue> issues)
    : Exception(Describe(issues))
{
    /// <summary>Everything that was wrong, errors and warnings.</summary>
    public IReadOnlyList<MapIssue> Issues { get; } = issues;

    private static string Describe(IReadOnlyList<MapIssue> issues)
    {
        MapIssue[] errors = [.. issues.Where(issue => issue.IsError)];
        return $"The map breaks the rules in {errors.Length} place(s). The first: {errors.FirstOrDefault()?.Message}";
    }
}
