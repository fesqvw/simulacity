using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Walking;

namespace Simulacity.Core.Agents;

/// <summary>What an agent is. It decides the default speed; later it will decide which roads it may use.</summary>
public enum AgentKind
{
    /// <summary>A person on foot.</summary>
    Person,

    /// <summary>A road vehicle: a car.</summary>
    Vehicle,

    /// <summary>A bus (decision 0050): a road vehicle that is longer than a car.</summary>
    Bus,

    /// <summary>
    /// A tram: longer still, on rails. It goes only where there is track, keeps to the lane beside the centre line
    /// and speeds up and brakes more gently than a car.
    /// </summary>
    Tram,

    /// <summary>A train (decision 0051), which runs on railway and is moved by the running of the lines.</summary>
    Train,
}

/// <summary>What an agent is doing.</summary>
public enum AgentState
{
    /// <summary>At a node (or stopped), with nowhere to go.</summary>
    Idle,

    /// <summary>Moving along its route.</summary>
    Travelling,

    /// <summary>Reached the destination of its last route. It stays at the node until sent somewhere else.</summary>
    Arrived,
}

/// <summary>A junction a vehicle has taken: which way it goes through, and how far it has to go to be clear of it.</summary>
/// <param name="Node">The junction's node.</param>
/// <param name="Movement">Which way it goes through.</param>
/// <param name="MetresLeft">How far it still has to go to be clear.</param>
/// <param name="Entry">How far before the node the junction begins on the way in.</param>
/// <param name="Exit">
/// How far past the node it ends on the way out, which <paramref name="MetresLeft"/> includes. The junction is let go
/// earlier, the junction radius past the node (decision 0043).
/// </param>
internal record struct JunctionHold(NodeId Node, Movement Movement, double MetresLeft, double Entry, double Exit)
{
    /// <summary>How far it still is to the node; negative once past it.</summary>
    public readonly double ToNode => MetresLeft - Exit;
}

/// <summary>A lane that a long vehicle's front has left and its back may still be over.</summary>
/// <param name="step">The step it was on, whose end it has passed.</param>
/// <param name="lane">The lane it was in there.</param>
/// <param name="past">How far past the end of that step its front is, in metres.</param>
internal sealed class Overhang(RouteStep step, int lane, double past)
{
    public RouteStep Step { get; } = step;

    public int Lane { get; } = lane;

    public double Past { get; set; } = past;
}

/// <summary>
/// A person or a vehicle moving through the road network (decision 0017). The agent's own state
/// lives here; <see cref="AgentTechnique"/> changes it.
/// </summary>
public sealed class Agent
{
    /// <summary>Walking speed, in metres per second (about 5 km/h).</summary>
    public const double DefaultPersonSpeed = 1.4;

    /// <summary>What a vehicle does on a road with no speed limit, in metres per second (50 km/h).</summary>
    public const double DefaultVehicleSpeed = 50 / 3.6;

    /// <summary>The fastest a vehicle goes unless told otherwise, whatever the limit, in metres per second (130 km/h).</summary>
    public const double DefaultVehicleTopSpeed = 130 / 3.6;

    /// <summary>The fastest a bus goes unless told otherwise, in metres per second (80 km/h).</summary>
    public const double DefaultBusTopSpeed = 80 / 3.6;

    /// <summary>The fastest a tram goes, in metres per second: 50 km/h.</summary>
    public const double DefaultTramTopSpeed = 50 / 3.6;

    /// <summary>The fastest a train goes, in metres per second.</summary>
    public const double DefaultTrainTopSpeed = 30;

    private double _speed;
    private double? _topSpeed; // Null while it is the same as the speed.

    internal Agent(AgentId id, AgentKind kind, double? speed, RoadNode at)
    {
        Id = id;
        Kind = kind;
        Speed = speed ?? DefaultSpeedOf(kind);
        _topSpeed = speed is null ? DefaultTopSpeedOf(kind) : null;
        Node = at.Id;
        Position = at.Position;
    }

    // A train, which is on rails rather than at a node.
    internal Agent(AgentId id, AgentKind kind)
    {
        Id = id;
        Kind = kind;
        Speed = DefaultSpeedOf(kind);
    }

    internal Agent(AgentId id, AgentKind kind, double? speed, RoadPoint at, RoadNetwork roads)
    {
        Id = id;
        Kind = kind;
        Speed = speed ?? DefaultSpeedOf(kind);
        _topSpeed = speed is null ? DefaultTopSpeedOf(kind) : null;
        At = at;
        PlaceOnLeft = at.OnLeft;
        Position = at.PositionIn(roads);
    }

    /// <summary>The line whose vehicle this is (decision 0050), or <see langword="null"/>.</summary>
    public Transit.LineId? Line { get; internal set; }

    /// <summary>
    /// Whether it is a line's vehicle waiting at a stop: a bus off the road beside it, a tram standing in its lane.
    /// </summary>
    public bool IsAtStop { get; internal set; }

    /// <summary>
    /// Whether it stops in its lane rather than leaving the road: where it is going, it brakes to a stand there and
    /// is <see cref="IsHalted"/> until sent on. Trams on lines do; buses could.
    /// </summary>
    internal bool HaltsInLane { get; set; }

    /// <summary>
    /// Whether it is standing where it stops, or, not on the road yet, will stand once it is. It is in the way like
    /// any vehicle, and nobody behind it counts as jammed.
    /// </summary>
    public bool IsHalted { get; internal set; }

    /// <summary>How many people are on board a line's vehicle.</summary>
    public int Load { get; internal set; }

    /// <summary>How many it holds; 0 for others.</summary>
    public int Capacity { get; internal set; }

    /// <summary>How many people a person agent stands for (a commuter group travels as one); 1 unless set.</summary>
    public int Size { get; internal set; } = 1;

    /// <summary>The vehicle a person is riding (decision 0050), or <see langword="null"/>.</summary>
    public Agent? RidingIn { get; internal set; }

    /// <summary>The stop a person is waiting at for a bus, or <see langword="null"/>.</summary>
    public Transit.StopId? WaitingAt { get; internal set; }

    // The journey by bus a person is on, which the running of the lines keeps.
    internal Transit.Passenger? Trip { get; set; }

    internal bool IsRemoved { get; set; }

    // The way it has to be going when it gets to its goal, along the goal's segment; either, if null.
    internal bool? GoalForward { get; set; }

    /// <summary>The agent's stable ID.</summary>
    public AgentId Id { get; }

    /// <summary>What the agent is.</summary>
    public AgentKind Kind { get; }

    /// <summary>Whether the agent drives on the road, rather than walking or running on rails.</summary>
    public bool IsVehicle => Kind is AgentKind.Vehicle or AgentKind.Bus or AgentKind.Tram;

    /// <summary>
    /// How long a vehicle is, in metres. <see cref="Position"/> is where its front is taken to be: the next one
    /// keeps this far behind it, plus the gap (decision 0050). Zero for a person.
    /// </summary>
    public double Length { get; internal set; }

    /// <summary>What the back of a vehicle longer than a car still covers of the lanes its front has left.</summary>
    internal List<Overhang> Trail { get; } = [];

    /// <summary>
    /// How fast the agent travels along a road with no speed limit, in metres per second. Zero or more, and at
    /// zero it goes nowhere. Setting it sets <see cref="TopSpeed"/> to the same (decision 0044).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The speed is negative or not a finite number.</exception>
    public double Speed
    {
        get => _speed;
        set
        {
            _speed = Checked(value);
            _topSpeed = null;
        }
    }

    /// <summary>
    /// The fastest a vehicle goes where a speed limit allows more than <see cref="Speed"/>, in metres per second.
    /// A vehicle added without a speed has <see cref="DefaultVehicleTopSpeed"/>; one given a speed goes no faster
    /// than that anywhere (decision 0044).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The speed is negative or not a finite number.</exception>
    public double TopSpeed
    {
        get => _topSpeed ?? _speed;
        set => _topSpeed = Checked(value);
    }

    private static double Checked(double speed) => double.IsFinite(speed) && speed >= 0
        ? speed
        : throw new ArgumentOutOfRangeException(nameof(speed), "The speed must be a finite number of metres per second, zero or more.");

    /// <summary>What the agent is doing.</summary>
    public AgentState State { get; internal set; } = AgentState.Idle;

    /// <summary>
    /// The node the agent is at while <see cref="AgentState.Idle"/> or <see cref="AgentState.Arrived"/>.
    /// <see langword="null"/> while travelling, or if the agent was left off the network because the
    /// roads under it were removed.
    /// </summary>
    public NodeId? Node { get; internal set; }

    /// <summary>
    /// Where along a road the agent is standing while it isn't travelling, if that isn't at a node: beside a
    /// building, say (decision 0045). Otherwise <see langword="null"/>.
    /// </summary>
    public RoadPoint? At { get; internal set; }

    /// <summary>
    /// Where along the last segment of the route the trip ends, if that is short of the node (decision 0045).
    /// </summary>
    public RoadPoint? Goal { get; internal set; }

    /// <summary>
    /// Whether the agent is a vehicle that has been sent off from beside a road and has yet to pull out on to it
    /// (decision 0045). It is then in nobody's way.
    /// </summary>
    public bool IsPullingOut { get; internal set; }

    /// <summary>
    /// The <see cref="RoadPoint.OnLeft"/> of the place the agent stands at, or has yet to pull out from.
    /// </summary>
    internal bool? PlaceOnLeft { get; set; }

    /// <summary>Whether a step of the route is the last and the trip ends part way along it.</summary>
    public bool EndsShort(int step) =>
        !RouteCutShort && Goal is { } goal && Route is { } route && step == route.Steps.Count - 1
        && route.Steps[step].Segment == goal.Segment;

    /// <summary>How far along a step of the route, in its direction, the agent goes: all of it, unless the trip ends first.</summary>
    public double EndOf(int step)
    {
        RouteStep on = Route!.Steps[step];
        return !EndsShort(step) ? on.Length
            : Math.Clamp(on.Forward ? Goal!.Value.Offset : on.Length - Goal!.Value.Offset, 0, on.Length);
    }

    /// <summary>The route a vehicle is following. <see langword="null"/> when not travelling, and for people.</summary>
    public Route? Route { get; internal set; }

    /// <summary>The way a person is walking (decision 0049). <see langword="null"/> when not travelling, and for vehicles.</summary>
    public WalkRoute? Walk { get; internal set; }

    /// <summary>The index in <see cref="Walk"/> of the step being walked.</summary>
    public int WalkStep { get; internal set; }

    /// <summary>How far along that step a person is, in metres, in the direction it is walking.</summary>
    public double DistanceOnWalk { get; internal set; }

    /// <summary>Whether a person is waiting at the kerb to cross a road (decision 0049).</summary>
    public bool IsAtKerb { get; internal set; }

    /// <summary>How long a person has waited at the kerb, in seconds; 0 once it steps on.</summary>
    internal double KerbSeconds { get; set; }

    /// <summary>Whether a person is out on the crossing its step goes over.</summary>
    internal bool IsOnCrossing { get; set; }

    /// <summary>The roads' version the walk was found with.</summary>
    internal long WalkVersion { get; set; }

    /// <summary>Whether a person stands where it walked to or was put beside a road, rather than at its node as a whole.</summary>
    internal bool IsPlacedOnWalk { get; set; }

    /// <summary>The node the agent is heading for. <see langword="null"/> when not travelling, or if it is heading for a <see cref="Goal"/>.</summary>
    public NodeId? Destination => State == AgentState.Travelling && Trip is { } trip ? trip.Node
        : Goal is null ? Route?.End ?? Walk?.Destination : null;

    /// <summary>
    /// Set when the road ahead was removed and there was no other way to the destination, so the
    /// route only goes as far as the end of the current segment. The agent idles there instead of arriving.
    /// </summary>
    internal bool RouteCutShort { get; set; }

    /// <summary>The <see cref="RoadNetwork.SpeedLimitVersion"/> the route was planned with.</summary>
    internal long PlannedSpeedLimits { get; set; }

    /// <summary>
    /// How long traffic has held the agent at a standstill, in seconds. Zero once it moves, and for
    /// people (decision 0028).
    /// </summary>
    public double WaitingSeconds { get; internal set; }

    /// <summary>Whether, in the last step, what held it up was not in its own lane, so another way might help.</summary>
    internal bool HeldFromAhead { get; set; }

    /// <summary>
    /// The junctions the vehicle has taken and not yet got clear of (decision 0031). While it holds one, no
    /// vehicle crossing its path may take it.
    /// </summary>
    internal List<JunctionHold> Holds { get; } = [];

    // The step it left to get on to the one it is on, and the lane it was in there, so that a turn can still be drawn
    // once past the node (decision 0070). It outlasts a change of route, which drops the steps behind.
    internal (RouteStep Step, int Lane)? CameBy { get; set; }

    /// <summary>The queues its routes go round (decision 0069).</summary>
    internal RoadQueues? Queues { get; set; }

    /// <summary>
    /// How long, in seconds, the vehicle has been kept from taking a junction it could reach, not counting red
    /// lights. Zero once it takes one (decision 0031).
    /// </summary>
    internal double JunctionWaitSeconds { get; set; }

    /// <summary>The speed a vehicle is going, which it can only change so fast (decision 0032). Zero for people.</summary>
    internal double Velocity { get; set; }

    /// <summary>Whether the vehicle is not on the road yet, waiting for a gap to set off into (decision 0032).</summary>
    internal bool IsWaitingToSetOff { get; set; }

    /// <summary>
    /// Whether the vehicle has yet to get on to the road it sets off along: it hasn't had a step, or at the end of
    /// the last one it wanted a gap or its junction (decision 0043). It is then in nobody's way.
    /// </summary>
    internal bool IsOffRoad { get; set; }

    /// <summary>
    /// Whether the agent stopped because it stood in a jam too long (decision 0028). It is then
    /// <see cref="AgentState.Idle"/> at a node near where it was, until sent somewhere again.
    /// </summary>
    public bool GaveUp { get; internal set; }

    /// <summary>The lanes planned for this step of the simulation: that of step <see cref="PlannedFrom"/> first.</summary>
    internal List<int> Planned { get; } = [];

    /// <summary>The route step the first of <see cref="Planned"/> is for.</summary>
    internal int PlannedFrom { get; set; }

    /// <summary>How long before the vehicle may change lanes again just to get on faster, in seconds.</summary>
    internal double LaneChangeWait { get; set; }

    /// <summary>Whether the vehicle has set off since the last step and has yet to be given a lane to start in.</summary>
    internal bool ChoosesLane { get; set; }

    /// <summary>
    /// The lane of the current step the vehicle is in, 0 being the leftmost (decision 0037). How it is chosen is
    /// decision 0039.
    /// </summary>
    public int Lane { get; internal set; }

    /// <summary>The index in <see cref="Route"/> of the step being travelled.</summary>
    public int StepIndex { get; internal set; }

    /// <summary>How far along the current step the agent is, in metres, in its direction of travel.</summary>
    public double DistanceOnStep { get; internal set; }

    /// <summary>How far along its whole route or walk the agent is, in metres. Zero when not travelling.</summary>
    public double Progress => State != AgentState.Travelling ? 0
        : Route is { } route ? route.Steps.Take(StepIndex).Sum(step => step.Length) + DistanceOnStep
        : Walk is { } walk ? walk.Steps.Take(WalkStep).Sum(step => step.Length) + DistanceOnWalk
        : 0;

    /// <summary>
    /// How fast the agent actually travelled in the last step, in metres per second: the distance it
    /// moved divided by the step's length. Zero when it was held up completely, and for an agent that
    /// isn't travelling (decision 0021).
    /// </summary>
    public double CurrentSpeed { get; internal set; }

    /// <summary>
    /// Whether, in the last step, a vehicle ahead kept the agent from travelling as far as it wanted
    /// to (decision 0021). Always <see langword="false"/> for people, and for an agent that isn't travelling.
    /// </summary>
    public bool IsBlocked { get; internal set; }

    /// <summary>Where the agent is, in world coordinates.</summary>
    public Point3 Position { get; internal set; }

    /// <summary>
    /// The direction the agent faces in plan: radians counter-clockwise from east, in (-π, π]
    /// (see <see cref="PolylineSample.Heading"/>). It keeps its last value when it stops.
    /// </summary>
    public double Heading { get; internal set; }

    private static double? DefaultTopSpeedOf(AgentKind kind) => kind switch
    {
        AgentKind.Vehicle => DefaultVehicleTopSpeed,
        AgentKind.Bus => DefaultBusTopSpeed,
        AgentKind.Tram => DefaultTramTopSpeed,
        AgentKind.Train => DefaultTrainTopSpeed,
        _ => null,
    };

    /// <summary>The default speed for a kind of agent, in metres per second.</summary>
    public static double DefaultSpeedOf(AgentKind kind) => kind switch
    {
        AgentKind.Person => DefaultPersonSpeed,
        AgentKind.Vehicle or AgentKind.Bus => DefaultVehicleSpeed,
        AgentKind.Tram => Math.Min(DefaultVehicleSpeed, DefaultTramTopSpeed),
        AgentKind.Train => DefaultTrainTopSpeed,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
