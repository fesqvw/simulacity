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
/// <see cref="RoadNodeSnapshot.Signals"/> (decision 0031). <see cref="Revisions"/>, <see cref="PlaybackSpeed"/>,
/// <see cref="VehicleLength"/> and <see cref="AgentSnapshot.OnRoad"/> came with decision 0033.
/// </remarks>
public sealed record SimulationSnapshot(long Tick, LandSnapshot Land, RoadsSnapshot Roads)
{
    private readonly IReadOnlyList<BuildingSnapshot> _buildings = [];
    private readonly IReadOnlyList<AgentSnapshot> _agents = [];
    private readonly TransitSnapshot _transit = TransitSnapshot.None;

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

    /// <summary>
    /// Change counters for the parts that rarely change, so a renderer only rebuilds what did, or null if the
    /// sender predates them (decision 0033). A renderer with null must assume everything changed.
    /// </summary>
    public RevisionsSnapshot? Revisions { get; init; }

    /// <summary>
    /// How many seconds of simulated time pass per real second while the simulator is running by itself
    /// (<c>run</c>), so a renderer can spread movement over the time until the next snapshot. Null otherwise,
    /// such as after a <c>step</c> or an edit: show such a snapshot as it is (decision 0033).
    /// </summary>
    public double? PlaybackSpeed { get; init; }

    /// <summary>The stops and lines (decision 0050). None if the sender predates them.</summary>
    public TransitSnapshot Transit
    {
        get => _transit;
        init => _transit = value ?? TransitSnapshot.None;
    }

    /// <summary>
    /// The credit that must be shown with the map, such as for OpenStreetMap data, or null if it needs none
    /// (decision 0056).
    /// </summary>
    public string? Attribution { get; init; }

    /// <summary>The length of a vehicle in metres. A sender that predates it always used 4.5 m.</summary>
    public double VehicleLength { get; init; } = 4.5;
}

/// <summary>
/// Which state of the slow-changing parts a snapshot holds (decision 0033). Two snapshots with the same
/// <paramref name="World"/> and the same counter have the same content in that part. Counters only compare
/// within one world: a restarted simulator and the <c>new</c> command give a new <paramref name="World"/>.
/// </summary>
/// <param name="World">Which world this is.</param>
/// <param name="Land">Goes up when land cells or corner elevations change. Roads and buildings stand on them.</param>
/// <param name="Roads">
/// Goes up when road nodes or segments change, speed limits included. Signals are not counted: read
/// <see cref="RoadNodeSnapshot.Signals"/> from every snapshot.
/// </param>
/// <param name="Buildings">Goes up when buildings are added or removed.</param>
public sealed record RevisionsSnapshot(Guid World, long Land, long Roads, long Buildings)
{
    /// <summary>Goes up when stops or lines are added, moved or removed.</summary>
    public long Transit { get; init; }
}

/// <summary>The stops and lines, each sorted by ID (decision 0050).</summary>
public sealed record TransitSnapshot(IReadOnlyList<StopSnapshot> Stops, IReadOnlyList<LineSnapshot> Lines)
{
    /// <summary>No stops and no lines.</summary>
    public static TransitSnapshot None { get; } = new([], []);
}

/// <summary>What runs on a line or calls at a stop. A sender that predates trams had only buses.</summary>
public enum TransitModeSnapshot
{
    /// <summary>Buses, on the roads.</summary>
    Bus,

    /// <summary>Trams, on track.</summary>
    Tram,

    /// <summary>Trains, on railway.</summary>
    Train,

    /// <summary>Metro trains: longer ones, whose stations are usually underground.</summary>
    Metro,
}

/// <summary>A bus or tram stop, which serves one direction of its road.</summary>
/// <param name="Id">Its ID.</param>
/// <param name="Name">Its name. A pair facing each other share one.</param>
/// <param name="Position">Where it stands, beside the road.</param>
/// <param name="Heading">The way the vehicles that stop there face, in radians anticlockwise from east.</param>
public sealed record StopSnapshot(int Id, string Name, Position Position, double Heading)
{
    /// <summary>How many people are waiting there. Only some of them are sent as agents.</summary>
    public int Waiting { get; init; }

    /// <summary>What calls there.</summary>
    public TransitModeSnapshot Mode { get; init; }

    /// <summary>
    /// How long the platform of a station is, in metres, its middle being <see cref="Position"/> beside the track.
    /// 0 for a stop on a road.
    /// </summary>
    public double Length { get; init; }

    /// <summary>Where on the pavement a station is reached from; null for a stop on a road.</summary>
    public Position? Entrance { get; init; }
}

/// <summary>A bus or tram line.</summary>
/// <param name="Id">Its ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Colour">Which colour of a renderer's set to draw it in, from 0.</param>
/// <param name="Stops">The IDs of the stops of each of its one or two ways, in order.</param>
/// <param name="Routes">The IDs of the road segments each way goes along, in order; empty while suspended.</param>
public sealed record LineSnapshot(
    int Id, string Name, int Colour, IReadOnlyList<IReadOnlyList<int>> Stops, IReadOnlyList<IReadOnlyList<int>> Routes)
{
    /// <summary>What runs on it.</summary>
    public TransitModeSnapshot Mode { get; init; }

    /// <summary>Why no vehicles run on it, or null if they do.</summary>
    public string? Suspended { get; init; }

    /// <summary>How many people are waiting for it.</summary>
    public int Waiting { get; init; }

    /// <summary>How many have boarded its vehicles.</summary>
    public int Carried { get; init; }

    /// <summary>How many times someone was left at a stop by a full vehicle.</summary>
    public int LeftBehind { get; init; }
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
public sealed record RoadsSnapshot(IReadOnlyList<RoadNodeSnapshot> Nodes, IReadOnlyList<RoadSegmentSnapshot> Segments)
{
    private readonly IReadOnlyList<LevelCrossingSnapshot> _levelCrossings = [];

    /// <summary>Where roads and footpaths cross a railway on the level (decision 0065).</summary>
    public IReadOnlyList<LevelCrossingSnapshot> LevelCrossings
    {
        get => _levelCrossings;
        init => _levelCrossings = value ?? [];
    }
}

/// <summary>What the barriers of a level crossing are doing.</summary>
public enum LevelCrossingStateSnapshot
{
    /// <summary>Barriers up and lights out.</summary>
    Open,

    /// <summary>Lights flashing and barriers coming down.</summary>
    Warning,

    /// <summary>Barriers down.</summary>
    Closed,
}

/// <summary>A level crossing (decision 0065).</summary>
/// <param name="Road">The road or footpath.</param>
/// <param name="Rail">The railway.</param>
/// <param name="Position">Where their middle lines meet.</param>
/// <param name="RoadHeading">The direction of the road there, in radians anticlockwise from east.</param>
/// <param name="RailHeading">The direction of the railway.</param>
/// <param name="RoadReach">How far along the road from the middle the barriers are, either way.</param>
/// <param name="RoadHalfWidth">Half the width of the road with its pavements.</param>
/// <param name="State">What the barriers are doing.</param>
public sealed record LevelCrossingSnapshot(
    int Road, int Rail, Position Position, double RoadHeading, double RailHeading, double RoadReach,
    double RoadHalfWidth, LevelCrossingStateSnapshot State);

/// <summary>A road node: an intersection or a dead end.</summary>
public sealed record RoadNodeSnapshot(int Id, Position Position)
{
    /// <summary>The places people cross the roads here, or <see langword="null"/> if there are none (decision 0049).</summary>
    public IReadOnlyList<CrossingSnapshot>? Crossings { get; init; }

    /// <summary>
    /// The lights of the traffic signals here, one for each road end that meets the node, or null if there are
    /// no signals (decision 0031).
    /// </summary>
    public IReadOnlyList<SignalArmSnapshot>? Signals { get; init; }
}

/// <summary>How a place where people cross a road is run (decision 0049).</summary>
public enum CrossingKindSnapshot
{
    /// <summary>
    /// No lights: people step on when every approaching vehicle can stop, and vehicles stop for them. So it is at
    /// marked zebras and at junctions without signals alike.
    /// </summary>
    Zebra,

    /// <summary>People have a walk light: at a signalled junction, or a push-button crossing.</summary>
    Signalled,
}

/// <summary>A place where people cross a road at a node (decision 0049).</summary>
/// <param name="Segment">The road crossed.</param>
/// <param name="AtStart">Whether the node is the road's start node.</param>
/// <param name="Kind">How it is run.</param>
/// <param name="Distance">
/// How far from the node, along the road, the middle of the crossing is, in metres. 0 where one crossing stands for
/// both roads of a node.
/// </param>
public sealed record CrossingSnapshot(int Segment, bool AtStart, CrossingKindSnapshot Kind, double Distance)
{
    /// <summary>Whether a signalled crossing's walk light shows.</summary>
    public bool Walk { get; init; }
}

/// <summary>The light for traffic coming into a signalled junction from one road.</summary>
/// <param name="Segment">The ID of the road segment.</param>
/// <param name="AtStart">Whether the junction is at the segment's start node rather than its end node.</param>
/// <param name="IsGreen">Whether the light for going straight on is green; otherwise it is red.</param>
public sealed record SignalArmSnapshot(int Segment, bool AtStart, bool IsGreen)
{
    private readonly IReadOnlyList<bool> _laneGreens = [];

    /// <summary>
    /// Whether the light of each lane into the junction from this road is green, lane 0 (the leftmost) first.
    /// Empty if the sender predates lanes: then every lane shows <see cref="IsGreen"/> (decision 0037).
    /// </summary>
    public IReadOnlyList<bool> LaneGreens
    {
        get => _laneGreens;
        init => _laneGreens = value ?? [];
    }
}

/// <summary>The ways a lane may be left at the junction it leads to (decision 0037).</summary>
[Flags]
public enum TurnArrowsSnapshot
{
    /// <summary>No arrows.</summary>
    None = 0,

    /// <summary>Turning left, U-turns included.</summary>
    Left = 1,

    /// <summary>Carrying straight on.</summary>
    Through = 2,

    /// <summary>Turning right.</summary>
    Right = 4,
}

/// <summary>What a segment is for (decision 0049).</summary>
public enum RoadKindSnapshot
{
    /// <summary>A road for vehicles.</summary>
    Road,

    /// <summary>A path for people only.</summary>
    Footpath,

    /// <summary>Track of its own for trams, one each way.</summary>
    Tramway,

    /// <summary>Railway, one track each way.</summary>
    Rail,
}

/// <summary>Which sides of a road have a pavement, seen from its start node (decision 0049).</summary>
[Flags]
public enum PavementsSnapshot
{
    /// <summary>Neither side.</summary>
    None = 0,

    /// <summary>The left side.</summary>
    Left = 1,

    /// <summary>The right side.</summary>
    Right = 2,

    /// <summary>Both sides.</summary>
    Both = Left | Right,
}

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
    /// <summary>A road or a footpath. A sender that predates footpaths had only roads.</summary>
    public RoadKindSnapshot Kind { get; init; }

    /// <summary>
    /// Whether there is tram track in the road, in the lane beside the centre line each way. False for a tramway,
    /// which its <see cref="Kind"/> says is all track.
    /// </summary>
    public bool HasTram { get; init; }

    /// <summary>
    /// Which sides have a pavement, just outside the kerb and 2 m wide. None for a footpath, or if the sender
    /// predates pavements.
    /// </summary>
    public PavementsSnapshot Pavements { get; init; }

    /// <summary>The most a vehicle may travel at on the segment, in metres per second, or null if there is no limit.</summary>
    public double? SpeedLimit { get; init; }

    /// <summary>
    /// How far from the start node, in metres, vehicles coming into its junction stop, where the simulation has
    /// moved that back for a wide junction (decision 0040): the stop line belongs there. 0 otherwise, or if the
    /// sender predates it: then the renderer decides.
    /// </summary>
    public double StopAtStart { get; init; }

    /// <summary>The same for the junction at the end node.</summary>
    public double StopAtEnd { get; init; }

    private readonly IReadOnlyList<TurnArrowsSnapshot> _arrowsForward = [];
    private readonly IReadOnlyList<TurnArrowsSnapshot> _arrowsBackward = [];

    /// <summary>
    /// The number of lanes from the start node to the end node, right of <see cref="Points"/> seen that way
    /// (decision 0037). Lane 0 is the leftmost, next to the points. A sender that predates lanes had 1. 0 on a road
    /// that is one-way the other way (decision 0067): vehicles only go the way that has lanes.
    /// </summary>
    public int LanesForward { get; init; } = 1;

    /// <summary>The number of lanes from the end node to the start node. Never 0 together with <see cref="LanesForward"/>.</summary>
    public int LanesBackward { get; init; } = 1;

    /// <summary>
    /// The turn arrows of each forward lane, for the end node, lane 0 first: those set or the automatic ones. Empty
    /// if the sender predates lanes.
    /// </summary>
    public IReadOnlyList<TurnArrowsSnapshot> ArrowsForward
    {
        get => _arrowsForward;
        init => _arrowsForward = value ?? [];
    }

    /// <summary>The turn arrows of each backward lane, for the start node, lane 0 first.</summary>
    public IReadOnlyList<TurnArrowsSnapshot> ArrowsBackward
    {
        get => _arrowsBackward;
        init => _arrowsBackward = value ?? [];
    }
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

    /// <summary>A road vehicle: a car.</summary>
    Vehicle,

    /// <summary>A bus (decision 0050).</summary>
    Bus,

    /// <summary>A tram, on track.</summary>
    Tram,

    /// <summary>A train, on railway. Its <see cref="AgentSnapshot.OnTrack"/> says what it lies along.</summary>
    Train,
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
    /// <summary>
    /// How long it is in metres, where it isn't a car: its <see cref="Position"/> is its front. 0 for a car, which is
    /// <see cref="SimulationSnapshot.VehicleLength"/> long, and for a person.
    /// </summary>
    public double Length { get; init; }

    /// <summary>The line a train lies along; null for anything else.</summary>
    public TrackLocationSnapshot? OnTrack { get; init; }

    /// <summary>The ID of the line whose vehicle this is (see <see cref="TransitSnapshot.Lines"/>), or null.</summary>
    public int? Line { get; init; }

    /// <summary>How many people are aboard a line's vehicle.</summary>
    public int Load { get; init; }

    /// <summary>How many it holds; 0 for others.</summary>
    public int Capacity { get; init; }

    /// <summary>
    /// Whether a line's vehicle is waiting at a stop. It is then off the road, and its <see cref="Position"/> is the
    /// stop's place on the road's middle line. <see cref="OnRoad"/> says where that is, with a lane one past the
    /// kerb lane: the lay-by. So does that of a line's vehicle that has yet to pull out.
    /// </summary>
    public bool IsAtStop { get; init; }

    /// <summary>How fast it actually travelled in the last tick, in metres per second. Zero when it isn't travelling.</summary>
    public double CurrentSpeed { get; init; }

    /// <summary>Whether a vehicle ahead held it back in the last tick (decision 0021).</summary>
    public bool IsBlocked { get; init; }

    /// <summary>
    /// Where on the road network it is, while it is travelling, so a renderer can move it along the road
    /// between snapshots instead of cutting corners. Null when it isn't travelling (decision 0033).
    /// </summary>
    public RoadLocationSnapshot? OnRoad { get; init; }

    /// <summary>
    /// The way ahead of a person who is walking, so a renderer can move it along pavements between snapshots. Null
    /// for vehicles, for people who aren't travelling, or if the sender predates walking (decision 0049).
    /// </summary>
    public WalkLocationSnapshot? OnWalk { get; init; }
}

/// <summary>Where a person is walking (decision 0049).</summary>
public sealed record WalkLocationSnapshot
{
    private readonly IReadOnlyList<Position> _ahead = [];

    /// <summary>The next stretch of its way, at most 15 m, as a line starting where it is.</summary>
    public IReadOnlyList<Position> Ahead
    {
        get => _ahead;
        init => _ahead = value ?? [];
    }

    /// <summary>Whether it is waiting to cross a road.</summary>
    public bool IsWaiting { get; init; }

    /// <inheritdoc/>
    public bool Equals(WalkLocationSnapshot? other) =>
        other is not null && IsWaiting == other.IsWaiting && Ahead.SequenceEqual(other.Ahead);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(IsWaiting, Ahead.Count, Ahead.Count > 0 ? Ahead[0] : default);
}

/// <summary>A place on a road segment, and which way along it (decision 0033).</summary>
/// <param name="Segment">The ID of the road segment.</param>
/// <param name="Forward">Whether it is going from the segment's start node to its end node.</param>
/// <param name="Distance">
/// How far along the segment it is, in metres, measured in 3D along <see cref="RoadSegmentSnapshot.Points"/>
/// from the end it entered at: the start node if <paramref name="Forward"/>, else the end node.
/// </param>
public sealed record RoadLocationSnapshot(int Segment, bool Forward, double Distance)
{
    /// <summary>
    /// The segment its route takes after this one, so a renderer can draw a turn from where it starts. Null
    /// on the last segment of the route, or if the sender predates it.
    /// </summary>
    public RoadLegSnapshot? Next { get; init; }

    /// <summary>
    /// The segment it came by and the lane it was in there, so a renderer can draw what is still in the turn on to
    /// this one (decision 0070). Null if it set off on this one, or if the sender predates it.
    /// </summary>
    public RoadLegSnapshot? Previous { get; init; }

    /// <summary>
    /// Whether the route ends at the far end of this segment, so a renderer can show it slowing to stop there.
    /// False if the sender predates it.
    /// </summary>
    public bool IsLast { get; init; }

    /// <summary>
    /// Where on this segment the route ends, as <see cref="Distance"/> is measured, if it is the last and the trip
    /// ends short of the node, such as outside a building (decision 0045). Otherwise null.
    /// </summary>
    public double? EndDistance { get; init; }

    /// <summary>
    /// Whether it is a vehicle still off the road beside this place, waiting to pull out (decision 0045).
    /// </summary>
    public bool IsPullingOut { get; init; }

    /// <summary>The lane it is in, 0 being the leftmost of its direction (decision 0037).</summary>
    public int Lane { get; init; }
}

/// <summary>A road segment and which way along it.</summary>
/// <param name="Segment">The ID of the road segment.</param>
/// <param name="Forward">Whether it is travelled from the segment's start node to its end node.</param>
public sealed record RoadLegSnapshot(int Segment, bool Forward)
{
    /// <summary>The lane it will take there, 0 being the leftmost of its direction (decision 0037).</summary>
    public int Lane { get; init; }

    /// <summary>Where on it the route ends, if it is the last and the trip ends short of its far end (decision 0045).</summary>
    public double? EndDistance { get; init; }
}

/// <summary>A train's place on the railway (decision 0051).</summary>
/// <param name="Path">
/// The middle line of the segments it runs along, in the direction of travel, from some way behind its back to its
/// front. The track it is on is beside it, to the right.
/// </param>
/// <param name="Front">How far along <paramref name="Path"/> its front is.</param>
public sealed record TrackLocationSnapshot(IReadOnlyList<Position> Path, double Front);
