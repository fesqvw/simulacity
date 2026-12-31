using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Transit;

// Passengers (decision 0050): people walk to a stop, wait, board, ride, change and walk on.
public sealed partial class TransitSystem
{
    /// <summary>The longest a vehicle waits for people getting on and off, in seconds.</summary>
    public const double MaxDwellSeconds = 40;

    private const double BoardingSeconds = 1;
    private const double AlightingSeconds = 0.5;

    // Beyond this many intervals and this long, someone waiting gives up on a line.
    private const double PatienceIntervals = 3;
    private const double PatienceSeconds = 300;

    // Where those waiting at a stop stand: this far apart along the pavement, and this far from the middle of the road
    // beyond its lanes.
    private const double QueueSpacing = 0.9;
    private const double QueueAside = 1.95;

    private readonly List<Passenger> _passengers = [];
    private readonly Dictionary<LineId, int> _carried = [];
    private readonly Dictionary<LineId, int> _leftBehind = [];
    private JourneyPlanner? _planner;
    private (long Roads, long Land, long Transit) _seen;
    private double _time;

    /// <summary>Finds journeys over the stops and lines as they are.</summary>
    public JourneyPlanner Planner => _planner ??= new JourneyPlanner(_world, _technique);

    /// <summary>How many people are waiting at a stop.</summary>
    public int WaitingAt(StopId stop) =>
        _passengers.Where(p => IsCurrent(p) && p.Agent.WaitingAt == stop).Sum(p => p.Agent.Size);

    /// <summary>How many people are waiting for a line.</summary>
    public int WaitingFor(LineId line) =>
        _passengers.Where(p => IsCurrent(p) && p.Agent.WaitingAt is not null && p.Rides[0].Line == line).Sum(p => p.Agent.Size);

    /// <summary>How many people have boarded a line's vehicles.</summary>
    public int CarriedOn(LineId line) => _carried.GetValueOrDefault(line);

    /// <summary>How many times someone was left at a stop by a vehicle of theirs with no room.</summary>
    public int LeftBehindOn(LineId line) => _leftBehind.GetValueOrDefault(line);

    /// <summary>The people on journeys by bus, waiting, riding or walking to or from a stop.</summary>
    public IReadOnlyList<Agent> Passengers => [.. _passengers.Where(IsCurrent).Select(p => p.Agent)];

    /// <summary>
    /// Sends a person to a road node, or to beside a point along a road, by bus if that is quicker than walking all
    /// the way. One already aboard gets off at the next stop and goes on from there.
    /// </summary>
    /// <returns><see langword="false"/> if there is no way, on foot or by bus.</returns>
    public bool Send(Agent person, NodeId? node, RoadPoint? point)
    {
        ArgumentNullException.ThrowIfNull(person);
        if (person.Kind != AgentKind.Person)
        {
            throw new ArgumentException("Only people take the bus.", nameof(person));
        }

        // One aboard or down in a station gets there first, then goes.
        if (person.Trip is { } riding && (person.RidingIn is not null || riding.Station is not null))
        {
            (riding.Node, riding.Point, riding.Stale) = (node, point, true);
            if (person.RidingIn is null)
            {
                Surface(riding);
            }

            return true;
        }

        RoadNetwork roads = _world.Roads;
        if (Planner.Plan(person, node, point, new HashSet<LineId>()) is not { } journey)
        {
            return _technique.SendOnFoot(roads, person, node, point);
        }

        var passenger = new Passenger(person, node, point);
        passenger.Rides.AddRange(journey.Rides);
        if (!WalkTo(passenger, journey.Rides[0]))
        {
            return false;
        }

        _passengers.RemoveAll(p => p.Agent == person && p != passenger);
        _passengers.Add(passenger);
        _seen = (roads.Version, _world.LandVersion, _world.TransitVersion);
        return true;
    }

    private static bool IsCurrent(Passenger passenger) => !passenger.Agent.IsRemoved && passenger.Agent.Trip == passenger;

    // Forgets those who have been removed or sent another way, and counts who is aboard.
    private void Prune()
    {
        _passengers.RemoveAll(p => !IsCurrent(p));
        foreach (Run run in _runs)
        {
            run.Agent.Load = _passengers.Where(p => p.Agent.RidingIn == run.Agent).Sum(p => p.Agent.Size);
        }
    }

    private void StepPassengers(double time, double deltaSeconds)
    {
        _time = time;
        (long, long, long) now = (_world.Roads.Version, _world.LandVersion, _world.TransitVersion);
        bool changed = now != _seen;
        _seen = now;
        foreach (Passenger passenger in _passengers.OrderBy(p => p.Agent.Id.Value).ToList())
        {
            Agent agent = passenger.Agent;
            if (!IsCurrent(passenger))
            {
                continue;
            }

            if (passenger.Stairs is { } stairs)
            {
                passenger.Stale |= changed;
                Climb(passenger, stairs, deltaSeconds);
            }
            else if (agent.RidingIn is not null)
            {
                passenger.Stale |= changed; // It gets off at the next stop and thinks again.
            }
            else if (agent.WaitingAt is { } at)
            {
                passenger.Waited += deltaSeconds;
                Line? line = _world.Transit.Find(passenger.Rides[0].Line);
                if (line is not null && passenger.Waited > (PatienceIntervals * line.IntervalSeconds) + PatienceSeconds)
                {
                    passenger.Excluded.Add(line.Id);
                    Replan(passenger);
                }
                else if (line is null || _world.Transit.Find(at) is null
                    || (changed && (passenger.Station is null || !StillServed(passenger, at))))
                {
                    Replan(passenger);
                }
                else
                {
                    Queue(passenger, _world.Transit.Find(at)!);
                }
            }
            else if (changed || agent.State == AgentState.Idle)
            {
                Replan(passenger);
            }
            else if (agent.State == AgentState.Arrived)
            {
                Reached(passenger);
            }
        }

        Prune();
    }

    // A walk has ended: at the stop to wait at, or at the end of the journey.
    private void Reached(Passenger passenger)
    {
        Agent agent = passenger.Agent;
        if (passenger.Rides.Count == 0)
        {
            agent.Trip = null;
            return;
        }

        if (_world.Transit.Find(StopOf(passenger.Rides[0], from: true)) is not { } stop
            || WayInTo(stop) is not { } there
            || agent.At is not { } at || at.Segment != there.Segment || Math.Abs(at.Offset - there.Offset) >= AtStop)
        {
            Replan(passenger);
            return;
        }

        if (World.IsStation(stop.Mode))
        {
            (Point3 platform, _) = BesideStop(stop, 0);
            TakeStairs(passenger, stop, platform, down: true);
            return;
        }

        Wait(passenger, stop);
    }

    // Where on the pavement someone goes to for a stop: the stop itself, or the way in to its station.
    private RoadPoint? WayInTo(Stop stop) => World.IsStation(stop.Mode) ? _world.EntranceOf(stop) : stop.At;

    private bool StillServed(Passenger passenger, StopId at) =>
        StopOf(passenger.Rides[0], from: true) == at
        && _world.Transit.Find(passenger.Rides[0].Line) is { } line && _world.Transit.Check(line).Suspended is null;

    // Sets someone on the stairs and passages between a platform and the pavement: its length and three times its
    // height, at a walk.
    private void TakeStairs(Passenger passenger, Stop station, Point3 to, bool down)
    {
        Agent agent = passenger.Agent;
        Point3 from = agent.Position;
        double seconds = Math.Max(1, JourneyPlanner.StairsMetres(from, to) / Math.Max(agent.Speed, 0.1));
        double heading = Math.Atan2(to.Y - from.Y, to.X - from.X);
        AgentTechnique.Halt(agent, AgentState.Travelling, from, heading);
        passenger.Station = station.Id;
        passenger.Stairs = new Stairs(station.Id, from, to, seconds, down) { Left = seconds };
    }

    private void Climb(Passenger passenger, Stairs stairs, double deltaSeconds)
    {
        Agent agent = passenger.Agent;
        stairs.Left -= deltaSeconds;
        double share = Math.Clamp(1 - (stairs.Left / stairs.Seconds), 0, 1);
        agent.Position = new Point3(
            stairs.From.X + ((stairs.To.X - stairs.From.X) * share), stairs.From.Y + ((stairs.To.Y - stairs.From.Y) * share),
            stairs.From.Z + ((stairs.To.Z - stairs.From.Z) * share));
        if (stairs.Left > 1e-9)
        {
            return;
        }

        passenger.Stairs = null;
        Stop? station = _world.Transit.Find(stairs.Station);
        if (stairs.Down)
        {
            agent.At = null;
            if (station is not null && passenger.Rides.Count > 0 && StillServed(passenger, station.Id))
            {
                Wait(passenger, station);
            }
            else
            {
                Replan(passenger);
            }

            return;
        }

        passenger.Station = null;
        if (station is not null && WayInTo(station) is { } way)
        {
            agent.At = way;
        }
        else
        {
            ToStreet(agent);
        }

        if (passenger.Stale)
        {
            Replan(passenger);
        }
        else
        {
            GoOn(passenger);
        }
    }

    // Goes up from a station's platform. True if the passenger is on its way up, or already was.
    private bool Surface(Passenger passenger)
    {
        if (passenger.Stairs is not null)
        {
            return true;
        }

        if (passenger.Station is not { } id)
        {
            return false;
        }

        passenger.Agent.WaitingAt = null;
        if (_world.Transit.Find(id) is not { } station || _world.EntranceOf(station) is not { } way)
        {
            passenger.Station = null;
            ToStreet(passenger.Agent);
            return false;
        }

        TakeStairs(passenger, station, way.PositionIn(_world.Roads), down: false);
        return true;
    }

    // Puts someone whose station has gone out on the nearest pavement or path, from where it can walk on.
    private void ToStreet(Agent agent)
    {
        if (BuildingRules.NearestPoint(
                _world.Land, _world.Roads, agent.Position.X, agent.Position.Y, double.MaxValue, TravelModes.Foot) is { } at)
        {
            AgentTechnique.Halt(agent, AgentState.Travelling, at.PositionIn(_world.Roads), agent.Heading);
            agent.At = at;
        }
    }

    private void Wait(Passenger passenger, Stop stop)
    {
        passenger.Agent.WaitingAt = stop.Id;
        passenger.Since = _time;
        passenger.Waited = 0;
        Queue(passenger, stop);
    }

    // Stands someone waiting at a stop in its place in the queue.
    private void Queue(Passenger passenger, Stop stop)
    {
        int place = _passengers.Count(p => p != passenger && IsCurrent(p) && p.Agent.WaitingAt == stop.Id
            && (p.Since, p.Agent.Id.Value).CompareTo((passenger.Since, passenger.Agent.Id.Value)) < 0);
        (Point3 position, double heading) = BesideStop(stop, place % 12);
        AgentTechnique.Halt(passenger.Agent, AgentState.Travelling, position, heading);
        passenger.Agent.WaitingAt = stop.Id;
    }

    private (Point3 Position, double Heading) BesideStop(Stop stop, int place)
    {
        RoadNetwork roads = _world.Roads;
        RoadSegment road = roads.GetSegment(stop.At.Segment);
        PolylineSample there = Polyline.SampleAt(roads.PolylineOf(stop.At.Segment), stop.At.Offset);
        double heading = stop.Forward ? there.Heading : there.Heading + Math.PI;
        double aside = ((stop.Forward ? road.LanesForward : road.LanesBackward) * RoadSegment.LaneWidth) + QueueAside;
        double along = -place * QueueSpacing;
        double dx = Math.Cos(heading), dy = Math.Sin(heading);
        var position = new Point3(
            there.Position.X + (dx * along) + (dy * aside), there.Position.Y + (dy * along) - (dx * aside), there.Position.Z);

        // Facing the road.
        double facing = heading + (Math.PI / 2);
        return (position, Math.Atan2(Math.Sin(facing), Math.Cos(facing)));
    }

    // The stop a ride starts or ends at, or none if its line or its place in it has gone.
    private StopId StopOf(Ride ride, bool from)
    {
        int index = from ? ride.From : ride.To;
        return _world.Transit.Find(ride.Line) is { } line && ride.Pattern < line.Patterns.Count
            && index < line.Patterns[ride.Pattern].Count ? line.Patterns[ride.Pattern][index] : default;
    }

    private bool WalkTo(Passenger passenger, Ride ride)
    {
        Agent agent = passenger.Agent;
        return _world.Transit.Find(StopOf(ride, from: true)) is { } stop && WayInTo(stop) is { } way
            && Walk(passenger, null, way);
    }

    private bool Walk(Passenger passenger, NodeId? node, RoadPoint? point)
    {
        Agent agent = passenger.Agent;
        Passenger? before = agent.Trip;
        if (!_technique.SendOnFoot(_world.Roads, agent, node, point))
        {
            agent.Trip = before;
            return false;
        }

        agent.Trip = passenger;

        // Already there: it must not seem to have arrived while the journey goes on.
        if (agent.State == AgentState.Arrived && passenger.Rides.Count > 0)
        {
            Reached(passenger);
        }

        return true;
    }

    // Walks on to the next stop, or to where the journey was going.
    private void GoOn(Passenger passenger)
    {
        Agent agent = passenger.Agent;
        if (passenger.Station is { } down)
        {
            // The next ride may go from the platform it is on; otherwise it goes up first.
            if (passenger.Rides.Count > 0 && StopOf(passenger.Rides[0], from: true) == down
                && _world.Transit.Find(down) is { } here)
            {
                Wait(passenger, here);
                return;
            }

            if (Surface(passenger))
            {
                return;
            }
        }

        bool going = passenger.Rides.Count > 0
            ? WalkTo(passenger, passenger.Rides[0])
            : Walk(passenger, passenger.Node, passenger.Point);
        if (!going)
        {
            // There is no way on. It stands where it is, and whoever sent it may try something else.
            AgentTechnique.Halt(agent, AgentState.Idle, agent.Position, agent.Heading);
            agent.Trip = null;
        }
    }

    // Chooses again from where someone is, not aboard. A queue place is kept if it would wait for the same thing.
    private void Replan(Passenger passenger)
    {
        Agent agent = passenger.Agent;
        if (passenger.Station is not null)
        {
            // It thinks again from the street.
            passenger.Stale = true;
            if (Surface(passenger))
            {
                return;
            }
        }

        StopId? waiting = agent.WaitingAt;
        Ride? wanted = passenger.Rides.Count > 0 ? passenger.Rides[0] : null;
        passenger.Stale = false;
        passenger.Rides.Clear();
        passenger.Rides.AddRange(Planner.Plan(agent, passenger.Node, passenger.Point, passenger.Excluded)?.Rides ?? []);
        agent.Trip = passenger;
        if (waiting is { } at && passenger.Rides.Count > 0 && StopOf(passenger.Rides[0], from: true) == at
            && passenger.Rides[0].Line == wanted?.Line && _world.Transit.Find(at) is { } stop)
        {
            Queue(passenger, stop);
            return;
        }

        agent.WaitingAt = null;
        GoOn(passenger);
    }

    // Takes on those waiting for this vehicle, first come first served, while they fit.
    private void Board(Run run, Line line, double time)
    {
        Agent bus = run.Agent;
        if (line.Patterns[run.Pattern].Count <= run.Stop + 1)
        {
            return;
        }

        StopId here = line.Patterns[run.Pattern][run.Stop];
        foreach (Passenger passenger in Waiting(line.Id, run.Pattern, here))
        {
            Agent agent = passenger.Agent;
            int size = agent.Size;

            // A group bigger than the vehicle still gets an empty one to itself, or it would never go.
            if (bus.Load + size > bus.Capacity && bus.Load > 0)
            {
                break;
            }

            agent.WaitingAt = null;
            passenger.Station = null;
            agent.RidingIn = bus;
            agent.Position = bus.Position;
            bus.Load += size;
            _carried[line.Id] = _carried.GetValueOrDefault(line.Id) + size;
            double more = Math.Min(size * BoardingSeconds, MaxDwellSeconds - DwellSeconds - run.Boarding);
            run.Boarding += more;
            run.Dwell += more;
        }
    }

    private List<Passenger> Waiting(LineId line, int pattern, StopId stop) =>
    [
        .. _passengers
            .Where(p => IsCurrent(p) && p.Agent.WaitingAt == stop && p.Rides.Count > 0
                && p.Rides[0].Line == line && p.Rides[0].Pattern == pattern)
            .OrderBy(p => p.Since).ThenBy(p => p.Agent.Id.Value),
    ];

    private void LeaveBehind(Run run, Line line, StopId stop)
    {
        int left = Waiting(line.Id, run.Pattern, stop).Sum(p => p.Agent.Size);
        if (left > 0)
        {
            _leftBehind[line.Id] = _leftBehind.GetValueOrDefault(line.Id) + left;
        }
    }

    // Lets off those whose ride ends here, or who have to think again.
    private void Alight(Run run, Stop stop, double time)
    {
        _time = time;
        bool last = _world.Transit.Find(run.Line) is not { } line || run.Stop + 1 >= line.Patterns[run.Pattern].Count;
        foreach (Passenger passenger in _passengers.Where(p => IsCurrent(p) && p.Agent.RidingIn == run.Agent)
            .OrderBy(p => p.Agent.Id.Value).ToList())
        {
            Ride ride = passenger.Rides[0];
            if (!last && !passenger.Stale && ride.To > run.Stop && StopOf(ride, from: false) != default)
            {
                continue;
            }

            int size = passenger.Agent.Size;
            double more = Math.Min(size * AlightingSeconds, MaxDwellSeconds - DwellSeconds - run.Boarding);
            run.Boarding += more;
            run.Dwell += more;
            run.Agent.Load -= size;
            bool done = !passenger.Stale && ride.To == run.Stop;
            PutDown(passenger, stop);
            if (done)
            {
                passenger.Rides.RemoveAt(0);
                GoOn(passenger);
            }
            else
            {
                Replan(passenger);
            }
        }
    }

    private void PutDown(Passenger passenger, Stop? stop)
    {
        Agent agent = passenger.Agent;
        (Point3 position, double heading) = stop is null ? (agent.Position, agent.Heading) : BesideStop(stop, 0);
        AgentTechnique.Halt(agent, AgentState.Travelling, position, heading);
        passenger.Station = stop is not null && World.IsStation(stop.Mode) ? stop.Id : null;
    }

    private void PutDownAll(Run run)
    {
        foreach (Passenger passenger in _passengers.Where(p => IsCurrent(p) && p.Agent.RidingIn == run.Agent)
            .OrderBy(p => p.Agent.Id.Value).ToList())
        {
            // A vehicle lost with its line still running gave up in a jam: don't count on that line again.
            if (_world.Transit.Find(run.Line) is { } line && _world.Transit.Check(line).Suspended is null)
            {
                passenger.Excluded.Add(run.Line);
            }

            Stop? last = _world.Transit.Find(run.LastStop);
            PutDown(passenger, last);
            if (last is null && run.Train is not null)
            {
                ToStreet(passenger.Agent);
            }

            Replan(passenger);
        }
    }

    private void PlaceRiders()
    {
        foreach (Passenger passenger in _passengers)
        {
            if (IsCurrent(passenger) && passenger.Agent.RidingIn is { } bus)
            {
                passenger.Agent.Position = bus.Position;
                passenger.Agent.Heading = bus.Heading;
            }
        }
    }
}

/// <summary>Someone on a journey by bus.</summary>
internal sealed class Passenger(Agent agent, NodeId? node, RoadPoint? point)
{
    public Agent Agent { get; } = agent;

    /// <summary>Where the journey is going: a node, or beside a point.</summary>
    public NodeId? Node { get; set; } = node;

    public RoadPoint? Point { get; set; } = point;

    /// <summary>The rides still to take, the next or present one first.</summary>
    public List<Ride> Rides { get; } = [];

    /// <summary>The lines it gave up waiting for.</summary>
    public HashSet<LineId> Excluded { get; } = [];

    /// <summary>When it reached the stop it is at, which orders the queue.</summary>
    public double Since { get; set; }

    public double Waited { get; set; }

    /// <summary>The station whose platform it is at, or on the way to or from.</summary>
    public StopId? Station { get; set; }

    /// <summary>The stairs it is on.</summary>
    public Stairs? Stairs { get; set; }

    /// <summary>Whether what it planned may no longer hold, so that it gets off at the next stop.</summary>
    public bool Stale { get; set; }
}

/// <summary>A way between a station's platform and the pavement, partly walked.</summary>
internal sealed class Stairs(StopId station, Point3 from, Point3 to, double seconds, bool down)
{
    public StopId Station { get; } = station;

    public Point3 From { get; } = from;

    public Point3 To { get; } = to;

    /// <summary>How long it takes, in seconds.</summary>
    public double Seconds { get; } = seconds;

    public double Left { get; set; }

    /// <summary>Whether it leads to the platform.</summary>
    public bool Down { get; } = down;
}
