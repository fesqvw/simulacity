using Simulacity.Core.Roads;

namespace Simulacity.Core.Transit;

/// <summary>The stable ID of a <see cref="Stop"/>.</summary>
public readonly record struct StopId(int Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"p{Value}";
}

/// <summary>The stable ID of a <see cref="Line"/>.</summary>
public readonly record struct LineId(int Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"l{Value}";
}

/// <summary>What runs on a line (decision 0050). Only buses run so far.</summary>
public enum TransitMode
{
    Bus,
    Tram,
    Train,
    Metro,
}

/// <summary>
/// A place a line's vehicles stop: a lay-by beside a road, for one direction of travel. A name has one stop, or a
/// pair of them facing each other.
/// </summary>
/// <param name="Id">Its ID.</param>
/// <param name="Name">What commands call it.</param>
/// <param name="At">Where it is along its road. It moves with the pieces of a road that is split.</param>
/// <param name="Forward">The direction served: from the segment's start node to its end node, or the other way.</param>
/// <param name="Mode">What stops there.</param>
public sealed record Stop(StopId Id, string Name, RoadPoint At, bool Forward, TransitMode Mode);

/// <summary>A service that runs at intervals along stops (decision 0050).</summary>
/// <param name="Id">Its ID.</param>
/// <param name="Name">What commands call it.</param>
/// <param name="Mode">What runs on it.</param>
/// <param name="Patterns">The one or two ways its vehicles go, each the stops in order.</param>
/// <param name="IntervalSeconds">How often a vehicle is sent off along each pattern.</param>
/// <param name="Capacity">How many people a vehicle holds.</param>
public sealed record Line(
    LineId Id, string Name, TransitMode Mode, IReadOnlyList<IReadOnlyList<StopId>> Patterns, double IntervalSeconds,
    int Capacity);

/// <summary>How a line's vehicles go along the stops it is given.</summary>
public enum LineShape
{
    /// <summary>From the first stop to the last.</summary>
    OneWay,

    /// <summary>There, and on a second pattern back through the stops facing them.</summary>
    Return,

    /// <summary>From the last stop on to the first again.</summary>
    Loop,
}
