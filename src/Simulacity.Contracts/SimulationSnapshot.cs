namespace Simulacity.Contracts;

/// <summary>
/// Everything a renderer needs to draw the world, sent in full after every change (decision 0010).
/// </summary>
/// <remarks>
/// A renderer keeps no state of its own, so any single snapshot is enough to draw the whole world.
/// These types mirror the simulation's state without referencing <c>Simulacity.Core</c>.
/// </remarks>
/// <param name="Tick">The number of steps simulated so far.</param>
/// <param name="Land">The land under the city.</param>
/// <param name="Roads">The road graph.</param>
/// <remarks>
/// <see cref="Buildings"/> (decision 0018), <see cref="Agents"/> and <see cref="TickSeconds"/> (decision 0019)
/// were added after the first snapshots. They aren't constructor parameters, so code and data from before
/// them still work: a snapshot without buildings or agents has none, and one without a tick length has ticks of 1 s.
/// The same goes for <see cref="Clock"/>, <see cref="RoadSegmentSnapshot.SpeedLimit"/>,
/// <see cref="AgentSnapshot.CurrentSpeed"/> and <see cref="AgentSnapshot.IsBlocked"/> (decision 0029), and for
/// <see cref="RoadNodeSnapshot.Signals"/> (decision 0031).
/// </remarks>
public sealed record SimulationSnapshot(long Tick, LandSnapshot Land, RoadsSnapshot Roads)
{
    private readonly IReadOnlyList<BuildingSnapshot> _buildings = [];
    private readonly IReadOnlyList<AgentSnapshot> _agents = [];

    /// <summary>The buildings, sorted by ID. Empty if there are none, or if the sender predates buildings.</summary>
    public IReadOnlyList<BuildingSnapshot> Buildings
    {
        get => _buildings;
        init => _buildings = value ?? [];
    }

    /// <summary>The agents (people and vehicles), sorted by ID. Empty if there are none, or if the sender predates agents.</summary>
    public IReadOnlyList<AgentSnapshot> Agents
    {
        get => _agents;
        init => _agents = value ?? [];
    }

    /// <summary>
    /// How much simulated time one tick covers, in seconds, so a renderer can show the time that has passed
    /// as <see cref="Tick"/> × <see cref="TickSeconds"/>. A sender that predates it always used 1 s.
    /// </summary>
    public double TickSeconds { get; init; } = 1;

    /// <summary>
    /// The city's day and time of day, or null if the city has no clock: the simulation only keeps one while
    /// commuters are on (decision 0020). It isn't the same as the time that has passed since tick 0.
    /// </summary>
    public ClockSnapshot? Clock { get; init; }
}

/// <summary>The city's calendar (decision 0029).</summary>
/// <param name="Day">The number of the day, counted from 0.</param>
/// <param name="Hour">The time of day on a 24-hour clock, as hours with a fraction: 7.5 is half past seven.</param>
public sealed record ClockSnapshot(long Day, double Hour);

/// <summary>A position in world coordinates, in metres: x east, y north and z up (decision 0009).</summary>
public readonly record struct Position(double X, double Y, double Z);

/// <summary>What a land cell is made of.</summary>
public enum LandKind
{
    /// <summary>Dry land.</summary>
    Ground,

    /// <summary>Open water.</summary>
    Water,
}

/// <summary>The land grid and its terrain heights.</summary>
/// <param name="Width">The number of cells from west to east.</param>
/// <param name="Height">The number of cells from south to north.</param>
/// <param name="CellSize">The side of a cell, in metres. Cell (0, 0) starts at the world origin.</param>
/// <param name="Cells">
/// One land type per cell, row by row from the south: cell (x, y) is at index y × <paramref name="Width"/> + x.
/// </param>
/// <param name="CornerElevations">
/// The ground elevation at each cell corner, in metres, row by row from the south:
/// corner (i, j) is at index j × (<paramref name="Width"/> + 1) + i.
/// </param>
public sealed record LandSnapshot(
    int Width,
    int Height,
    double CellSize,
    IReadOnlyList<LandKind> Cells,
    IReadOnlyList<double> CornerElevations);

/// <summary>The road graph, with nodes and segments sorted by ID.</summary>
public sealed record RoadsSnapshot(IReadOnlyList<RoadNodeSnapshot> Nodes, IReadOnlyList<RoadSegmentSnapshot> Segments);

/// <summary>A road node: an intersection or a dead end.</summary>
public sealed record RoadNodeSnapshot(int Id, Position Position)
{
    /// <summary>
    /// The lights of the traffic signals here, one for each road end that meets the node, or null if there are
    /// no signals (decision 0031).
    /// </summary>
    public IReadOnlyList<SignalArmSnapshot>? Signals { get; init; }
}

/// <summary>The light for traffic coming into a signalled junction from one road.</summary>
/// <param name="Segment">The ID of the road segment.</param>
/// <param name="AtStart">Whether the junction is at the segment's start node rather than its end node.</param>
/// <param name="IsGreen">Whether the light is green; otherwise it is red.</param>
public sealed record SignalArmSnapshot(int Segment, bool AtStart, bool IsGreen);

/// <summary>A road segment between two nodes.</summary>
/// <param name="Id">The segment's ID.</param>
/// <param name="Start">The ID of the node the segment starts at.</param>
/// <param name="End">The ID of the node the segment ends at.</param>
/// <param name="Points">
/// The segment as a polyline to draw, from the start node's position to the end node's.
/// Curved shapes are already sampled into points (decision 0010).
/// </param>
/// <param name="Stretches">
/// The same polyline split where the road goes onto a bridge, into a tunnel or back onto the ground,
/// in order from the start node (decision 0012).
/// </param>
public sealed record RoadSegmentSnapshot(
    int Id, int Start, int End, IReadOnlyList<Position> Points, IReadOnlyList<RoadStretchSnapshot> Stretches)
{
    /// <summary>The most a vehicle may travel at on the segment, in metres per second, or null if there is no limit.</summary>
    public double? SpeedLimit { get; init; }
}

/// <summary>Whether a stretch of road is on the ground, a bridge or a tunnel.</summary>
public enum RoadLevelKind
{
    /// <summary>On the ground.</summary>
    Ground,

    /// <summary>Above the ground or water.</summary>
    Bridge,

    /// <summary>Below the ground or water.</summary>
    Tunnel,
}

/// <summary>A stretch of a road segment at one level, as a polyline to draw.</summary>
public sealed record RoadStretchSnapshot(RoadLevelKind Level, IReadOnlyList<Position> Points);

/// <summary>What a building is for.</summary>
public enum BuildingKind
{
    /// <summary>Homes.</summary>
    Residential,

    /// <summary>Shops and offices.</summary>
    Commercial,

    /// <summary>Factories and warehouses.</summary>
    Industrial,
}

/// <summary>A building, which stands on one cell of the land grid (decision 0018).</summary>
/// <param name="Id">The building's ID.</param>
/// <param name="Kind">What the building is for.</param>
/// <param name="X">The column of its cell, counted from the west.</param>
/// <param name="Y">The row of its cell, counted from the south.</param>
public sealed record BuildingSnapshot(int Id, BuildingKind Kind, int X, int Y);

/// <summary>What an agent is. Named apart from the simulation's own kind of agent, which this mirrors.</summary>
public enum AgentSnapshotKind
{
    /// <summary>A person on foot.</summary>
    Person,

    /// <summary>A road vehicle.</summary>
    Vehicle,
}

/// <summary>What an agent is doing.</summary>
public enum AgentSnapshotState
{
    /// <summary>At a node, or stopped, with nowhere to go.</summary>
    Idle,

    /// <summary>Moving along its route.</summary>
    Travelling,

    /// <summary>Reached its destination, and stays there until sent somewhere else.</summary>
    Arrived,
}

/// <summary>A person or vehicle moving through the road network (decision 0019).</summary>
/// <param name="Id">The agent's ID.</param>
/// <param name="Kind">What the agent is.</param>
/// <param name="Position">Where it is: x and y in plan, and its height z, in metres.</param>
/// <param name="Heading">The direction it faces in plan, in radians counter-clockwise from east, in (-π, π].</param>
/// <param name="State">What it is doing.</param>
public sealed record AgentSnapshot(int Id, AgentSnapshotKind Kind, Position Position, double Heading, AgentSnapshotState State)
{
    /// <summary>How fast it actually travelled in the last tick, in metres per second. Zero when it isn't travelling.</summary>
    public double CurrentSpeed { get; init; }

    /// <summary>Whether a vehicle ahead held it back in the last tick (decision 0021).</summary>
    public bool IsBlocked { get; init; }
}
