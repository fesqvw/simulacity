using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>Where an agent is drawn at one moment, in simulation coordinates.</summary>
/// <param name="Id">The agent's ID.</param>
/// <param name="Kind">A person, a car, a bus or a tram.</param>
/// <param name="Front">A vehicle's front bumper on the road surface, or where a person stands.</param>
/// <param name="Back">
/// A point behind <paramref name="Front"/>; the line from it to the front is the way the agent faces.
/// </param>
/// <param name="Braking">Whether a vehicle's brake lights are on: it is slowing or standing on the road.</param>
public readonly record struct AgentPose(int Id, AgentSnapshotKind Kind, Position Front, Position Back, bool Braking)
{
    /// <summary>
    /// How long a bus, a tram or a train is, in metres. 0 for a person, and for a car drawn at its full length:
    /// one going round a tight turn is drawn shorter (decision 0071).
    /// </summary>
    public double Length { get; init; }

    /// <summary>
    /// The track a train covers, from its back to its front, which it bends along; null for anything else. A train's
    /// <see cref="Front"/> and <see cref="Back"/> are its ends.
    /// </summary>
    public IReadOnlyList<Position>? Body { get; init; }
}

/// <summary>
/// Moves agents between snapshots (decision 0033). Call <see cref="Apply"/> with each update and
/// <see cref="Step"/> once a frame.
/// </summary>
/// <remarks>
/// The simulation's position of an agent is drawn as a vehicle's front bumper, so that a vehicle held at a
/// junction (4 m before the node) is drawn where it was held. Vehicles drive in the lane the simulation has them
/// in, moving across when it changes, and their rear follows the front as a trailer would. Vehicles that aren't on the road (idle, arrived or waiting
/// to pull out) are parked on the verge, as the simulation lets others drive through them. Every vehicle is
/// drawn: one that sets off drives out of its spot and catches up with the simulation, and one that arrives
/// is drawn where the simulation has it, braking, to the end of its route, and from there pulls over into a
/// spot just past its destination, so it never has to back in (see <see cref="AgentDrive"/>). Where the road
/// ends instead, it turns round and parks beside the road, where those yet to set off from there wait too.
/// <para>
/// The simulation's vehicles are points that pass through those off the road and can be closer than a car is
/// long, so a drawn vehicle holds back rather than be drawn into another, and one crossing another's way waits
/// before it. That is bounded in distance and in time, after which it drives on, and then regains its place.
/// </para>
/// <para>
/// People are drawn where the simulation has them, on pavements and footpaths, and move between snapshots along the
/// way ahead of them (decision 0049).
/// </para>
/// </remarks>
public sealed class AgentAnimator
{
    /// <summary>Metres right of the centre line of the lane next to it, lane 0 (lanes are 3.25 m wide).</summary>
    public const double LaneOffset = RoadDimensions.LaneCentreOffset;

    /// <summary>How long a vehicle takes to move over into the next lane, in simulated seconds.</summary>
    public const double LaneChangeSeconds = 1.5;

    // How far the back of a moving vehicle is behind its front in moving over, which turns it into the move.
    private const double BackLagSeconds = 0.3;

    // From a road's dead end to the front of the first parked there: its whole length is on the road, with some over.
    private const double DeadEndAlong = 5.5;

    // From where a crossing road's asphalt ends to the front of a parked vehicle: one past the node has its whole
    // length clear of it, and clear of those waiting to pull out of the same corner; one waiting short of the node
    // stands as near it as that allows, so as to have less to catch up.
    private const double ArrivedClearance = 6.25;
    private const double WaitingClearance = 1.5;
    // Between those parked or waiting in a row: room for one to move over past the next.
    private const double ParkedSpacing = 10.5;
    private const double QueueSpacing = 6;
    private const double DeadEndSpacing = 10.5;
    private const int VehiclesInRow = 8;
    private const double MaxCorrection = 8;
    private const double SubstepMetres = 0.4;

    // Keeping out of each other's way. Vehicles may be drawn this deep in each other before one holds back.
    private const double Touching = 0.02;

    // How far behind the simulation one may be held, and for how long it may stand held, before it drives on
    // through whatever is in the way.
    private const double MaxLag = 8;
    private const double MaxHeldSeconds = 4;
    private const double MutualSeconds = 1.5;
    private const double MaxHeldOffRoadSeconds = 20; // Holding one that is off the road costs nothing.

    // Those coming by one on the verge that it waits for: this far back, and in the lane it would pull out into.
    private const double PassingSight = 40;
    private const double PassingReach = 4;

    // How much faster than the simulation one that was held drives to get back to it, in metres a second.
    private const double RegainSpeed = 4;

    // How far ahead, in simulated seconds, vehicles look for others crossing their way, to wait before they are
    // in it. Ways are crossing if they differ by more than the angle with this cosine.
    private const int Glimpses = 8;
    private const int OffRoadGlimpses = 16; // One rolling off into its spot looks further, having nowhere to be.
    private const double GlimpseSeconds = 0.25;
    private const double SameWay = 0.85;

    private readonly PlaybackClock _clock = new();
    private readonly List<(Footprint Other, double Allowed)> _near = [];
    private double _clockTime;

    // Where each moving vehicle is now and is about to be.
    private readonly Dictionary<int, Footprint[]> _ahead = [];
    private readonly List<Frame> _frames = [];
    private readonly Dictionary<int, Actor> _actors = [];

    // Which parking spot each agent off the road has, so that one arriving doesn't take another's.
    private readonly Dictionary<int, (int Node, int Way, int Slot, Place Place)> _spots = [];
    private LaneNetwork? _network;
    private TerrainSurface? _terrain;

    private sealed record Frame(double Time, SimulationSnapshot Snapshot, Dictionary<int, AgentSnapshot> Agents);

    /// <summary>Where a snapshot has an agent: on a leg, or standing beside the road.</summary>
    /// <param name="Distance">Along the leg; for one off the road, how far past its node it stands (negative: short of it).</param>
    /// <param name="Next">The leg its route takes after this one, if known.</param>
    private readonly record struct Place(
        Leg? Leg, double Distance, Position Point, (double X, double Y) Facing, int Node = -1, Leg? Next = null,
        int Lane = 0, int NextLane = 0, Leg? Before = null, int BeforeLane = 0);

    private sealed class Actor
    {
        public required int Id { get; init; }

        public required AgentSnapshotKind Kind { get; init; }

        /// <summary>How long it is, in metres.</summary>
        public required double Length { get; init; }

        /// <summary>The length it is drawn at, having shortened round a turn; 0 at full length.</summary>
        public double Shortened { get; set; }

        /// <summary>How far behind its front the point it is faced from trails.</summary>
        public double Trail => Length * 0.65;

        /// <summary>Where it is along its lane, the back following the front.</summary>
        public Position Front { get; set; }

        public Position Back { get; set; }

        /// <summary>The lane it has on each road it has been told about.</summary>
        public Dictionary<Leg, int> Lanes { get; } = [];

        /// <summary>The road it is drawn on.</summary>
        public Leg? Leg { get; set; }

        /// <summary>
        /// How far right of its lane it was at <see cref="ShiftedAt"/>, having just changed to it.
        /// </summary>
        public double Shift { get; set; }

        public double ShiftedAt { get; set; }

        /// <summary>The simulation's speed for it.</summary>
        public double Speed { get; set; }

        /// <summary>Where it is drawn: <see cref="Front"/>, part way through any change of lane.</summary>
        public Position DrawnFront { get; set; }

        public Position DrawnBack { get; set; }

        public double ShiftAt(double time) =>
            Shift == 0 ? 0 : Shift * (1 - AgentDrive.Smooth((time - ShiftedAt) / LaneChangeSeconds));

        /// <summary>The leg travelled before the current one, so a turn can still be drawn after it.</summary>
        public Leg? Previous { get; set; }

        public Motion? Motion { get; set; }

        /// <summary>How far behind the simulation it is along its lane, having held back.</summary>
        public double Lag { get; set; }

        /// <summary>How long it has stood held back, in simulated seconds.</summary>
        public double Held { get; set; }

        /// <summary>Set instead of <see cref="Motion"/> while it drives at its own speed.</summary>
        public AgentDrive? Drive { get; set; }

        public bool Braking { get; set; }
    }

    private sealed class Motion
    {
        public required LaneTrack Track { get; init; }

        public double From { get; init; }

        public double To { get; init; }

        public (double X, double Y, double Z) Correction { get; init; }

        /// <summary>How far through the motion the actor has been drawn, from 0 to 1.</summary>
        public double Done { get; set; }

        /// <summary>Where along the track it has been drawn to: behind the simulation's place if held back.</summary>
        public double Along { get; set; }

        /// <summary>The step's length in simulated seconds.</summary>
        public required double Seconds { get; init; }
    }

    /// <summary>Takes in a new snapshot.</summary>
    public void Apply(SnapshotUpdate update, double now)
    {
        ArgumentNullException.ThrowIfNull(update);
        SimulationSnapshot current = update.Current;
        _terrain = update.Terrain;
        if (_network is null || update.RoadsChanged)
        {
            _network = new LaneNetwork(current.Roads, update.Terrain);
            _spots.Clear(); // The places they were worked out for may have gone.
        }

        var frame = new Frame(current.Tick * current.TickSeconds, current, current.Agents.ToDictionary(a => a.Id));
        bool follows = update.BlendSeconds > 0 && !update.RoadsChanged && _frames.Count > 0 && frame.Time > _frames[^1].Time;
        if (!follows)
        {
            bool unchanged = !update.RoadsChanged && _frames.Count > 0 && frame.Time == _frames[^1].Time && current.PlaybackSpeed is > 0;
            if (unchanged)
            {
                return;
            }

            Jump(frame, now);
            return;
        }

        _clock.Add(frame.Time, update.ArrivedAt, update.BlendSeconds);
        _frames.Add(frame);
        if (_frames.Count == 2)
        {
            Plan(_frames[0], _frames[1]);
        }
    }

    /// <summary>Moves everything to where it is at a real time, and returns what to draw, sorted by ID.</summary>
    public IReadOnlyList<AgentPose> Step(double now)
    {
        double time = _clock.TimeAt(now);
        _clockTime = time;
        while (_frames.Count > 1 && time >= _frames[1].Time)
        {
            Finish(_frames[1]);
            _frames.RemoveAt(0);
            if (_frames.Count > 1)
            {
                Plan(_frames[0], _frames[1]);
            }
        }

        LookAhead(time);
        if (_frames.Count > 1)
        {
            double share = Math.Clamp((time - _frames[0].Time) / (_frames[1].Time - _frames[0].Time), 0, 1);
            foreach (Actor actor in _actors.Values)
            {
                Advance(actor, share);
            }
        }

        foreach (Actor actor in _actors.Values.ToList())
        {
            AdvanceDrive(actor, time);
            Draw(actor, time);
        }

        return
        [
            .. _actors.Values
                .Select(actor => new AgentPose(actor.Id, actor.Kind, actor.DrawnFront, actor.DrawnBack, actor.Braking)
                {
                    Length = actor.Shortened > 0 ? actor.Shortened : actor.Length,
                })
                .Concat(People(time))
                .Concat(Trains(time))
                .OrderBy(pose => pose.Id),
        ];
    }

    // Trains are where the simulation has them on their track, moving along it between snapshots.
    private IEnumerable<AgentPose> Trains(double time)
    {
        if (_frames.Count == 0)
        {
            yield break;
        }

        Frame from = _frames[0];
        Frame? to = _frames.Count > 1 ? _frames[1] : null;
        double share = to is null ? 0 : Math.Clamp((time - from.Time) / (to.Time - from.Time), 0, 1);
        foreach (AgentSnapshot agent in from.Snapshot.Agents.Where(a => a.Kind == AgentSnapshotKind.Train))
        {
            AgentSnapshot? next = to?.Agents.GetValueOrDefault(agent.Id);
            if (next?.OnTrack is { Path.Count: > 1 } ahead)
            {
                // Where it was, found on the way it has been told of now.
                double was = NearestAlong(ahead.Path, agent.Position);
                yield return TrainAt(agent, ahead.Path, was + ((ahead.Front - was) * share), next.CurrentSpeed < agent.CurrentSpeed - 0.2);
            }
            else if (agent.OnTrack is { Path.Count: > 1 } track)
            {
                yield return TrainAt(agent, track.Path, track.Front, false);
            }
        }

        foreach (AgentSnapshot agent in to?.Snapshot.Agents.Where(a => a.Kind == AgentSnapshotKind.Train) ?? [])
        {
            if (!from.Agents.ContainsKey(agent.Id) && agent.OnTrack is { Path.Count: > 1 } track)
            {
                yield return TrainAt(agent, track.Path, track.Front, false);
            }
        }
    }

    private static double NearestAlong(IReadOnlyList<Position> points, Position near)
    {
        double along = 0, best = 0, nearest = double.PositiveInfinity;
        for (int i = 1; i < points.Count; i++)
        {
            Position a = points[i - 1], b = points[i];
            double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            double squared = (dx * dx) + (dy * dy) + (dz * dz);
            double t = squared > 0
                ? Math.Clamp((((near.X - a.X) * dx) + ((near.Y - a.Y) * dy) + ((near.Z - a.Z) * dz)) / squared, 0, 1) : 0;
            double x = a.X + (dx * t) - near.X, y = a.Y + (dy * t) - near.Y, z = a.Z + (dz * t) - near.Z;
            double off = (x * x) + (y * y) + (z * z);
            if (off < nearest)
            {
                (nearest, best) = (off, along + (Math.Sqrt(squared) * t));
            }

            along += Math.Sqrt(squared);
        }

        return best;
    }

    // A train with its front a distance along its way, on the track to the right of the middle line.
    private AgentPose TrainAt(AgentSnapshot agent, IReadOnlyList<Position> way, double front, bool braking)
    {
        var path = new PolylinePath(way);
        front = Math.Min(front, path.Length);
        double back = Math.Max(0, front - agent.Length);
        var body = new List<Position>();
        int pieces = Math.Max(1, (int)Math.Ceiling((front - back) / 4));
        for (int i = 0; i <= pieces; i++)
        {
            PathSample sample = path.At(back + ((front - back) * i / pieces));
            var at = new Position(
                sample.Position.X + (Math.Sin(sample.Heading) * LaneOffset),
                sample.Position.Y - (Math.Cos(sample.Heading) * LaneOffset), sample.Position.Z);
            bool underground = at.Z < _terrain!.HeightAt(at.X, at.Y) - 1;
            body.Add(underground ? at : at with { Z = Draping.HeightAt(_terrain, at) });
        }

        return new AgentPose(agent.Id, AgentSnapshotKind.Train, body[^1], body[0], braking) { Length = agent.Length, Body = body };
    }

    // People, between the snapshot they are shown from and the one they are on their way to.
    private IEnumerable<AgentPose> People(double time)
    {
        if (_frames.Count == 0)
        {
            yield break;
        }

        Frame from = _frames[0];
        Frame? to = _frames.Count > 1 ? _frames[1] : null;
        double share = to is null ? 0 : Math.Clamp((time - from.Time) / (to.Time - from.Time), 0, 1);
        foreach (AgentSnapshot agent in from.Snapshot.Agents.Where(a => a.Kind == AgentSnapshotKind.Person))
        {
            if (to is null)
            {
                yield return Walker(agent.Id, agent.Position, agent.Heading);
            }
            else if (to.Agents.TryGetValue(agent.Id, out AgentSnapshot? next))
            {
                yield return Between(agent, next, share);
            }
            else
            {
                // It has arrived and gone, such as a commuter: walk the last of its way.
                double walked = agent.CurrentSpeed * (to.Time - from.Time) * share;
                yield return agent.OnWalk is { Ahead.Count: > 1 } walk
                    ? Along(agent.Id, new PolylinePath(walk.Ahead), walked)
                    : Walker(agent.Id, agent.Position, agent.Heading);
            }
        }

        foreach (AgentSnapshot agent in to?.Snapshot.Agents.Where(a => a.Kind == AgentSnapshotKind.Person) ?? [])
        {
            if (!from.Agents.ContainsKey(agent.Id))
            {
                yield return Walker(agent.Id, agent.Position, agent.Heading);
            }
        }
    }

    // One on its way from one place to another: round the corners it was told of, where the second is on that way.
    private AgentPose Between(AgentSnapshot from, AgentSnapshot to, double share)
    {
        if (from.OnWalk is { Ahead.Count: > 1 } walk)
        {
            double walked = 0, nearest = 0.5, at = -1;
            for (int i = 1; i < walk.Ahead.Count; i++)
            {
                Position a = walk.Ahead[i - 1], b = walk.Ahead[i];
                double dx = b.X - a.X, dy = b.Y - a.Y, squared = (dx * dx) + (dy * dy);
                double t = squared > 0
                    ? Math.Clamp((((to.Position.X - a.X) * dx) + ((to.Position.Y - a.Y) * dy)) / squared, 0, 1) : 0;
                double ex = a.X + (dx * t) - to.Position.X, ey = a.Y + (dy * t) - to.Position.Y;
                double off = Math.Sqrt((ex * ex) + (ey * ey));
                double piece = new PolylinePath([a, b]).Length;
                if (off < nearest)
                {
                    (nearest, at) = (off, walked + (piece * t));
                }

                walked += piece;
            }

            if (at >= 0)
            {
                return Along(from.Id, new PolylinePath(walk.Ahead), at * share);
            }
        }

        double x = to.Position.X - from.Position.X, y = to.Position.Y - from.Position.Y;
        return Walker(
            from.Id, PolylinePath.Lerp(from.Position, to.Position, share),
            (x * x) + (y * y) > 1e-6 ? Math.Atan2(y, x) : to.Heading);
    }

    private AgentPose Along(int id, PolylinePath path, double distance)
    {
        PathSample sample = path.At(Math.Min(distance, path.Length));
        return Walker(id, sample.Position, sample.Heading);
    }

    // A person standing on a pavement or path, which is drawn a little above the ground or deck.
    private AgentPose Walker(int id, Position at, double heading)
    {
        bool underground = at.Z < _terrain!.HeightAt(at.X, at.Y) - 1;
        Position front = at with { Z = (underground ? at.Z : Draping.HeightAt(_terrain, at)) + RoadDimensions.KerbLift };
        Position back = front with { X = front.X - (Math.Cos(heading) * 0.3), Y = front.Y - (Math.Sin(heading) * 0.3) };
        return new AgentPose(id, AgentSnapshotKind.Person, front, back, false);
    }

    /// <summary>The simulated time being drawn, in seconds.</summary>
    public double TimeAt(double now) => _clock.TimeAt(now);

    // How far right of the middle line one travels in a lane: in the middle of it.
    private double Offset(Leg leg, int lane) => RoadDimensions.LaneCentre(Math.Clamp(lane, 0, _network!.Lanes(leg)));

    // The lane track of some legs as an actor travels them. A road it has been told no lane for carries on in the
    // lane before it.
    private LaneTrack Track(Actor actor, IReadOnlyList<Leg> legs)
    {
        var offsets = new double[legs.Count];
        int lane = actor.Lanes.GetValueOrDefault(legs[0]);
        for (int i = 0; i < legs.Count; i++)
        {
            lane = actor.Lanes.GetValueOrDefault(legs[i], lane);
            offsets[i] = Offset(legs[i], lane);
        }

        return new LaneTrack(_network!, legs, offsets);
    }

    // Takes in the lanes a snapshot gives. A change of lane on the road it is drawn on is made over a while.
    private void Learn(Actor actor, Place place, double time)
    {
        if (place.Leg is not { } leg)
        {
            return;
        }

        if (place.Next is { } next && _network!.Contains(next))
        {
            actor.Lanes[next] = place.NextLane;
        }

        if (actor.Leg == leg && actor.Lanes.TryGetValue(leg, out int was) && actor.Kind != AgentSnapshotKind.Person)
        {
            double over = Offset(leg, was) - Offset(leg, place.Lane);
            if (over != 0)
            {
                actor.Shift = actor.ShiftAt(time) + over;
                actor.ShiftedAt = time;
                (actor.Front, actor.Back) = (Aside(actor.Front, actor, -over), Aside(actor.Back, actor, -over));
            }
        }

        actor.Lanes[leg] = place.Lane;
    }

    // A place some metres to the right of another, as an actor is facing.
    private static Position Aside(Position place, Actor actor, double metres)
    {
        double hx = actor.Front.X - actor.Back.X, hy = actor.Front.Y - actor.Back.Y;
        double size = Math.Sqrt((hx * hx) + (hy * hy));
        return size < 1e-6 ? place : place with { X = place.X + (hy / size * metres), Y = place.Y - (hx / size * metres) };
    }

    private static void Draw(Actor actor, double time)
    {
        double lag = BackLagSeconds * Math.Clamp(actor.Speed / 5, 0, 1);
        (actor.DrawnFront, actor.DrawnBack) =
            (Aside(actor.Front, actor, actor.ShiftAt(time)), Aside(actor.Back, actor, actor.ShiftAt(time - lag)));
    }

    // Makes where it is drawn where it is, for a path that starts from there.
    private static void Settle(Actor actor)
    {
        (actor.Front, actor.Back) = (actor.DrawnFront, actor.DrawnBack);
        actor.Shift = 0;
    }

    // Shows a snapshot as it is, with nothing to move from.
    private void Jump(Frame frame, double now)
    {
        _frames.Clear();
        _frames.Add(frame);
        _clock.Reset(frame.Time, now);
        _actors.Clear();
        Dictionary<int, Place> places = Places(frame);
        foreach (AgentSnapshot agent in Vehicles(frame))
        {
            Actor actor = NewActor(agent, frame);
            Stand(actor, places[agent.Id], frame);
        }
    }

    private Actor NewActor(AgentSnapshot agent, Frame frame)
    {
        var actor = new Actor { Id = agent.Id, Kind = agent.Kind, Length = LengthOf(agent, frame) };
        actor.Braking = IsBraking(agent, agent);
        _actors[agent.Id] = actor;
        return actor;
    }

    private void Stand(Actor actor, Place place, Frame frame)
    {
        double trail = actor.Trail;
        actor.Leg = null;
        actor.Shift = 0;
        Learn(actor, place, frame.Time);
        actor.Leg = place.Leg;
        if (place.Leg is { } leg)
        {
            // The road it came by, so that one just past a turn is drawn still coming round it (decision 0070).
            Leg? before = place.Before is { } b && _network!.Contains(b) && _network.To(b) == _network.From(leg) ? b : null;
            if (before is { } came)
            {
                actor.Lanes.TryAdd(came, place.BeforeLane);
            }

            LaneTrack track = Track(actor, WithNext(before is { } from ? [from, leg] : [leg], place.Next));
            double at = place.Distance + (before is { } travelled ? _network!.Length(travelled) : 0);
            actor.Front = track.At(at);
            actor.Back = track.At(at - trail);
            Shorten(actor, track, at);
            actor.Previous = before;
        }
        else
        {
            actor.Previous = null;
            actor.Shortened = 0;
            actor.Front = place.Point;
            actor.Back = place.Point with { X = place.Point.X - (place.Facing.X * trail), Y = place.Point.Y - (place.Facing.Y * trail) };
        }

        actor.Motion = null;
        actor.Drive = null;
        actor.Lag = 0;
        actor.Held = 0;
        Draw(actor, frame.Time);
    }

    // The legs with the one a route takes next, so that a turn is drawn from where it starts.
    private IReadOnlyList<Leg> WithNext(IReadOnlyList<Leg> legs, Leg? next) =>
        next is { } leg && _network!.Contains(leg) && _network.From(leg) == _network.To(legs[^1]) ? [.. legs, leg] : legs;

    private static bool IsBraking(AgentSnapshot before, AgentSnapshot after) =>
        after.Kind != AgentSnapshotKind.Person && after.State == AgentSnapshotState.Travelling
        && (after.CurrentSpeed < 0.2 || after.CurrentSpeed < before.CurrentSpeed - 0.2);

    // How long it is drawn.
    private static double LengthOf(AgentSnapshot agent, Frame frame)
    {
        double length = agent.Length > 0 ? agent.Length : frame.Snapshot.VehicleLength;
        return agent.Kind == AgentSnapshotKind.Vehicle ? AgentModels.CarLength(length) : length;
    }

    // People and trains are not actors: see People and Trains.
    private static IEnumerable<AgentSnapshot> Vehicles(Frame frame) =>
        frame.Snapshot.Agents.Where(agent => agent.Kind is not (AgentSnapshotKind.Person or AgentSnapshotKind.Train));

    // Where each vehicle of a snapshot stands.
    private Dictionary<int, Place> Places(Frame frame)
    {
        LaneNetwork network = _network!;
        var places = new Dictionary<int, Place>();
        var offRoad = new List<AgentSnapshot>();
        foreach (AgentSnapshot agent in Vehicles(frame))
        {
            if (agent.OnRoad is not { } road || !network.Contains(new Leg(road.Segment, road.Forward)))
            {
                offRoad.Add(agent with { OnRoad = null }); // A road it doesn't know of is as good as none.
                continue;
            }

            var leg = new Leg(road.Segment, road.Forward);
            if (IsWaiting(agent))
            {
                offRoad.Add(agent); // It isn't on the road yet.
                continue;
            }

            Leg? next = road.Next is { } n ? new Leg(n.Segment, n.Forward) : null;
            places[agent.Id] = new Place(
                leg, road.Distance, agent.Position, (1, 0), Next: next, Lane: road.Lane, NextLane: road.Next?.Lane ?? 0,
                Before: road.Previous is { } p ? new Leg(p.Segment, p.Forward) : null, BeforeLane: road.Previous?.Lane ?? 0);
        }

        // Those already parked, or still pulling out of or into one, keep their spots; the others take the lowest free ones.
        foreach (int id in _spots.Keys.Where(id => (!frame.Agents.ContainsKey(id) || places.ContainsKey(id))
            && !(_actors.TryGetValue(id, out Actor? a) && (a.Drive is { Stop: not null } or { OnLane: false } || Near(a, _spots[id].Place)))).ToList())
        {
            _spots.Remove(id);
        }

        foreach (AgentSnapshot agent in offRoad)
        {
            places[agent.Id] = Parked(network, agent);
        }

        return places;
    }

    // Whether one is still in, or only just out of, the spot it stood in.
    private static bool Near(Actor actor, Place spot) =>
        Size(Gap(actor.Front, spot.Point)) < ParkedSpacing - 1;

    private Place Parked(LaneNetwork network, AgentSnapshot agent)
    {
        (double X, double Y) facing = (Math.Cos(agent.Heading), Math.Sin(agent.Heading));
        Position origin = agent.Position;
        int node;
        if (agent.OnRoad is { IsPullingOut: true } beside)
        {
            return ParkedBeside(network, agent, new Leg(beside.Segment, beside.Forward), beside.Distance);
        }

        if (agent.State == AgentSnapshotState.Travelling && agent.OnRoad is { } road)
        {
            // Waiting to pull out: it stays where it was parked, or else stands short of the node it starts at.
            node = network.From(new Leg(road.Segment, road.Forward));
            origin = network.NodePosition(node);
            if (_spots.TryGetValue(agent.Id, out var parked) && parked.Node == node)
            {
                return parked.Place;
            }
        }
        else
        {
            node = network.NodeAt(agent.Position) ?? -1;
            if (agent.State == AgentSnapshotState.Idle && node >= 0 && network.Leaving(node).Count > 0)
            {
                // It may never have moved: face the node along its first road.
                Leg leg = network.Leaving(node).OrderBy(l => l.Segment).First();
                Position a = network.LanePoint(leg, 0, 0), b = network.LanePoint(leg, 1, 0);
                double length = Math.Max(1e-9, Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y))));
                facing = ((a.X - b.X) / length, (a.Y - b.Y) / length);
            }
        }

        // Where a road ends there is no room past it: vehicles stand on the verge beside the road, facing back
        // along it, which is the way they will set off.
        Leg? deadEnd = null;
        if (node >= 0 && network.Leaving(node) is [var only])
        {
            deadEnd = only;
            facing = Heading(network, only, 0);
        }

        int way = ((int)Math.Round(Math.Atan2(facing.Y, facing.X) * 2 / Math.PI) + 4) % 4;
        int slot = 0;
        if (_spots.TryGetValue(agent.Id, out var held) && held.Node == node && held.Way == way)
        {
            slot = held.Slot;
        }
        else
        {
            var others = _spots.Where(s => s.Key != agent.Id && s.Value.Node == node && s.Value.Way == way).ToList();
            var taken = others.Select(s => s.Value.Slot).ToHashSet();

            // One yet to set off stands behind the others waiting to, so that none has to drive through another.
            if (agent.State == AgentSnapshotState.Travelling && deadEnd is null)
            {
                slot = others.Where(s => s.Value.Place.Distance < 0).Select(s => s.Value.Slot + 1).DefaultIfEmpty(0).Max();
            }

            while (taken.Contains(slot))
            {
                slot++;
            }
        }

        // Arrived ones carry on past the node; ones that have yet to set off stand short of it, on their road.
        // Those waiting to pull out stand nose to tail in one row, which each can leave by driving along it.
        bool queued = agent.State == AgentSnapshotState.Travelling;
        if (deadEnd is { } road1)
        {
            // As many in a row as the road has room for, and then another row further out.
            int row = Math.Clamp(1 + (int)((network.Length(road1) - DeadEndAlong) / DeadEndSpacing), 1, VehiclesInRow);
            double at = DeadEndAlong + (slot % row * DeadEndSpacing);
            double offset = RoadDimensions.HalfWidthFor(network.Lanes(road1)) + RoadDimensions.KerbWidth + (slot / row * 2.3);
            Position spot = network.LanePoint(road1, at, offset);
            spot = spot with { Z = network.VergeHeight(origin, spot.X, spot.Y) };
            var there = new Place(null, at, spot, Heading(network, road1, at), node);
            _spots[agent.Id] = (node, way, slot, there);
            return there;
        }

        double step = queued ? slot * QueueSpacing : slot % VehiclesInRow * ParkedSpacing;
        // A junction's crossing road has to be cleared.
        bool crossing = node >= 0 && network.Leaving(node).Count > 1;
        bool arrived = agent.State == AgentSnapshotState.Arrived;
        (int lanes, int across) = Beside(network, node, facing, arrived);
        double crossHalf = RoadDimensions.HalfWidthFor(across);
        double along = arrived
            ? (crossing ? crossHalf + ArrivedClearance : DeadEndAlong) + step
            : -(crossHalf + WaitingClearance + step);
        double kerb = RoadDimensions.HalfWidthFor(lanes);
        double right = kerb + RoadDimensions.KerbWidth + (queued ? 0 : slot / VehiclesInRow * 2.3);
        double x = origin.X + (facing.X * along) + (facing.Y * right), y = origin.Y + (facing.Y * along) - (facing.X * right);
        var point = new Position(x, y, network.VergeHeight(origin, x, y));
        var place = new Place(null, along, point, facing, node);
        _spots[agent.Id] = (node, way, slot, place);
        return place;
    }

    // One yet to pull out from beside a road stands on the verge there (decision 0045), those from the same place
    // nose to tail behind it.
    private Place ParkedBeside(LaneNetwork network, AgentSnapshot agent, Leg leg, double distance)
    {
        // Its own spot numbers, clear of the nodes'.
        int node = -2 - (leg.Segment * 2) - (leg.Forward ? 1 : 0);
        if (_spots.TryGetValue(agent.Id, out var held) && held.Node == node)
        {
            return held.Place;
        }

        var taken = _spots.Where(s => s.Key != agent.Id && s.Value.Node == node).Select(s => s.Value.Slot).ToHashSet();
        int slot = 0;
        while (taken.Contains(slot))
        {
            slot++;
        }

        double along = Math.Max(0, distance - (slot % VehiclesInRow * QueueSpacing));
        (double X, double Y) facing = Heading(network, leg, Math.Min(along, Math.Max(0, network.Length(leg) - 1)));
        var place = new Place(null, along, Verge(network, leg, along), facing, node);
        _spots[agent.Id] = (node, 0, slot, place);
        return place;
    }

    // Beside the kerb a distance along a leg.
    private static Position Verge(LaneNetwork network, Leg leg, double distance) =>
        network.LanePoint(leg, distance, RoadDimensions.HalfWidthFor(network.Lanes(leg)) + RoadDimensions.KerbWidth);

    // Drives along the legs to where its route ends part way along the last, and pulls over there (decision 0045).
    private void PullOverAt(Actor actor, IReadOnlyList<Leg> legs, double along, double end, double speed, double time)
    {
        LaneNetwork network = _network!;
        Leg last = legs[^1];
        double stop = network.DistanceAlong(legs, end);
        Settle(actor);
        actor.Drive = AgentDrive.PullOver(
            legs, Track(actor, legs), actor.Front, along, stop, speed, Verge(network, last, end),
            Heading(network, last, Math.Min(end, Math.Max(0, network.Length(last) - 1))), -1,
            double.PositiveInfinity, time);
        actor.Drive.RemoveAfter = true;
        actor.Motion = null;
        actor.Previous = null;
        actor.Lag = 0;
        actor.Held = 0;
    }

    // The way a leg heads a distance along it.
    private static (double X, double Y) Heading(LaneNetwork network, Leg leg, double distance)
    {
        Position a = network.LanePoint(leg, distance, 0), b = network.LanePoint(leg, distance + 1, 0);
        double length = Math.Max(1e-9, Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y))));
        return ((b.X - a.X) / length, (b.Y - a.Y) / length);
    }

    // Of the roads at a node: the lanes on the side something there facing a way stands, and the most lanes either
    // way of a road that crosses that way.
    private static (int Lanes, int Across) Beside(LaneNetwork network, int node, (double X, double Y) facing, bool past)
    {
        int ahead = 0, behind = 0, across = 1;
        foreach (Leg leg in node < 0 ? [] : network.Leaving(node))
        {
            Position a = network.LanePoint(leg, 0, 0), b = network.LanePoint(leg, Math.Min(1, network.Length(leg)), 0);
            double dot = (((b.X - a.X) * facing.X) + ((b.Y - a.Y) * facing.Y))
                / Math.Max(1e-9, Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y))));
            var back = new Leg(leg.Segment, !leg.Forward);
            if (dot > 0.7)
            {
                ahead = network.Lanes(leg);
            }
            else if (dot < -0.7)
            {
                behind = network.Lanes(back);
            }
            else
            {
                across = Math.Max(across, Math.Max(network.Lanes(leg), network.Lanes(back)));
            }
        }

        int lanes = past ? (ahead > 0 ? ahead : behind) : (behind > 0 ? behind : ahead);
        return (Math.Max(lanes, 1), across);
    }

    // Sets every actor's motion from one snapshot to the next.
    private void Plan(Frame from, Frame to)
    {
        Dictionary<int, Place> before = Places(from), after = Places(to);
        double seconds = to.Time - from.Time;
        foreach (Actor gone in _actors.Values.Where(a => a.Drive is null && !to.Agents.ContainsKey(a.Id) && !from.Agents.ContainsKey(a.Id)).ToList())
        {
            _actors.Remove(gone.Id);
        }

        foreach (AgentSnapshot next in Vehicles(to))
        {
            if (!from.Agents.TryGetValue(next.Id, out AgentSnapshot? last) || !_actors.TryGetValue(next.Id, out Actor? actor))
            {
                Stand(NewActor(next, to), after[next.Id], to);
                continue;
            }

            actor.Braking = IsBraking(last, next);
            actor.Speed = next.CurrentSpeed;
            double reach = (seconds * Math.Max(25, Math.Max(last.CurrentSpeed, next.CurrentSpeed) + 10)) + 20;
            // One on a pull-out curve joins the lane it was to join, and moves over once it is on it.
            if (actor.Drive is not { OnLane: false })
            {
                Learn(actor, after[next.Id], from.Time);
            }

            if (actor.Drive is { } drive && Carry(actor, drive, last, next, after[next.Id], from, to, reach))
            {
                continue;
            }

            if (!Move(actor, before[next.Id], after[next.Id], last, next, from, to, reach))
            {
                Stand(actor, after[next.Id], to);
            }
        }

        // Those removed, such as commuters on arrival, stop at the end of their road and then vanish.
        foreach (AgentSnapshot last in Vehicles(from).Where(a => !to.Agents.ContainsKey(a.Id)))
        {
            if (!_actors.TryGetValue(last.Id, out Actor? actor))
            {
                continue;
            }

            if (actor.Drive is { Stop: not null } stopping)
            {
                stopping.RemoveAfter = true;
            }
            else if (before[last.Id] is { Leg: { } leg } place && _network!.Contains(leg))
            {
                IReadOnlyList<Leg> legs = actor.Previous is { } previous && _network.Contains(previous) ? [previous, leg] : [leg];
                double start = _network.DistanceAlong(legs, place.Distance);
                // One that was removed just short of its last road would have got to the end of that.
                double? nextEnd = last.OnRoad?.Next?.EndDistance;
                bool turning = place.Next is { } n && WithNext([leg], n).Count > 1
                    && _network.Length(leg) - place.Distance + (nextEnd ?? _network.Length(n)) <= (last.CurrentSpeed * seconds) + 1;
                double? endsAt = turning ? nextEnd : last.OnRoad?.EndDistance;
                if (actor.Kind != AgentSnapshotKind.Person && endsAt is { } endDistance)
                {
                    PullOverAt(actor, turning ? [.. legs, place.Next!.Value] : legs, start - actor.Lag, endDistance, last.CurrentSpeed, from.Time);
                    continue;
                }

                if (actor.Kind != AgentSnapshotKind.Person && (last.OnRoad is { IsLast: true } || turning))
                {
                    legs = turning ? [.. legs, place.Next!.Value] : legs;
                    PullOver(actor, legs, start - actor.Lag, _network.To(legs[^1]), last, last.CurrentSpeed, from.Time);
                    actor.Drive!.RemoveAfter = true;
                    continue;
                }

                // A sender that doesn't say where the route ends: drive on for this last step.
                double end = _network.DistanceAlong(legs, Math.Min(place.Distance + (last.CurrentSpeed * seconds), _network.Length(leg)));
                LaneTrack track = Track(actor, legs);
                actor.Drive = null;
                Begin(actor, track, start, end, seconds, Gap(actor.Front, track.At(start - actor.Lag)));
            }
        }
    }

    // Keeps an actor driving at its own speed through another step. False once it should follow the simulation.
    private bool Carry(Actor actor, AgentDrive drive, AgentSnapshot last, AgentSnapshot next, Place after, Frame from, Frame to, double reach)
    {
        LaneNetwork network = _network!;
        if (drive.Stop is not null)
        {
            // On its way into its spot, unless it has set off again.
            if (after.Leg is null && after.Node == drive.Node && next.State != AgentSnapshotState.Travelling)
            {
                return true;
            }

            actor.Drive = null;
            return false;
        }

        if (drive.OnLane && drive.Distance >= drive.Target.To - 0.2 && drive.Distance <= drive.Target.To + 1)
        {
            // Caught up.
            actor.Previous = drive.Legs.Count > 1 ? drive.Legs[^2] : null;
            actor.Drive = null;
            return false;
        }

        Leg leg = drive.Simulated.Leg;
        if (after.Leg is { } goal)
        {
            if (network.Route(leg, drive.Simulated.Distance, goal, after.Distance, reach) is not { } route)
            {
                actor.Drive = null;
                return false;
            }

            var legs = drive.Legs.ToList();
            int at = legs.LastIndexOf(leg);
            legs.RemoveRange(at + 1, legs.Count - at - 1);
            legs.AddRange(route.Skip(1));
            double target = network.DistanceAlong(legs, after.Distance);
            drive.Extend(legs, Track(actor, WithNext(legs, after.Next)));
            drive.Target = (drive.Target.To, drive.FromTrack(target), from.Time, to.Time);
            drive.Simulated = (goal, after.Distance);

            return true;
        }

        if (next.State != AgentSnapshotState.Travelling && drive.OnLane && after.Node == network.To(leg))
        {
            PullOver(actor, drive.Legs, drive.ToTrack(drive.Distance), after.Node, next, drive.Speed, from.Time);
            return true;
        }

        actor.Drive = null;
        return false;
    }

    // Drives along the legs to the node at their end, and on into a parking spot there.
    private void PullOver(Actor actor, IReadOnlyList<Leg> legs, double along, int node, AgentSnapshot agent, double speed, double time)
    {
        LaneNetwork network = _network!;
        Leg end = legs[^1];
        double length = network.Length(end);
        Position a = network.LanePoint(end, length - Math.Min(1, length), 0), b = network.LanePoint(end, length, 0);
        AgentSnapshot arrived = agent with
        {
            State = AgentSnapshotState.Arrived,
            OnRoad = null,
            Position = network.NodePosition(node),
            Heading = Math.Atan2(b.Y - a.Y, b.X - a.X),
        };
        Place spot = Parked(network, arrived);
        Settle(actor);
        LaneTrack track = Track(actor, legs);
        double nodeAt = network.DistanceAlong(legs, length);
        if (actor.Kind != AgentSnapshotKind.Person && network.Leaving(node) is [var back])
        {
            int outer = network.Lanes(back) - 1;
            actor.Drive = AgentDrive.TurnRound(
                legs, track, actor.Front, Direction(actor.Front, actor.Back), along, nodeAt,
                metres => network.LanePoint(back, metres, RoadDimensions.LaneCentre(outer)),
                spot.Point, spot.Facing, spot.Distance, node, speed, time);
        }
        else
        {
            // One passing others already parked stays in its lane until it is past them.
            bool passes = _spots.Any(s => s.Key != agent.Id && s.Value.Node == node && s.Value.Place.Distance > 0
                && s.Value.Place.Distance < spot.Distance);
            actor.Drive = AgentDrive.PullOver(
                legs, track, actor.Front, along, nodeAt + spot.Distance, speed, spot.Point, spot.Facing, node,
                passes ? Math.Max(0, ParkedSpacing - actor.Length + 0.5) : double.PositiveInfinity, time);
        }

        actor.Motion = null;
        actor.Previous = null;
        actor.Lag = 0;
        actor.Held = 0;
    }

    // Whether a vehicle is yet to pull out, so isn't on the road.
    private static bool IsWaiting(AgentSnapshot agent) =>
        agent.Kind != AgentSnapshotKind.Person && agent.Line is null && agent.CurrentSpeed < 0.05
        && (agent.OnRoad is { Distance: < 0.01 } || agent.OnRoad is { IsPullingOut: true });

    private bool Move(
        Actor actor, Place before, Place after, AgentSnapshot last, AgentSnapshot next, Frame from, Frame to, double reach)
    {
        LaneNetwork network = _network!;
        List<Leg> legs;
        double start;
        if (before.Leg is { } leg && after.Leg is { } goal)
        {
            if (network.Route(leg, before.Distance, goal, after.Distance, reach) is not { } route)
            {
                return false;
            }

            legs = [.. route];
            start = before.Distance;
        }
        else if (before.Leg is { } leaving)
        {
            // Stopping: drive to the end of the route, then pull over.
            if (network.RouteToNode(leaving, before.Distance, after.Node, reach) is not { } route)
            {
                return false;
            }

            legs = [.. route];
            start = before.Distance;
        }
        else if (after.Leg is { } joining)
        {
            legs = [joining];
            start = 0;
            if (actor.Kind != AgentSnapshotKind.Person)
            {
                PullOut(actor, before, after, from, to);
                return true;
            }
        }
        else
        {
            // Parked before and after: leave it where it stands, unless it was moved to another node.
            actor.Motion = null;
            return before.Node == after.Node;
        }

        if (actor.Previous is { } previous && before.Leg is not null && network.Contains(previous)
            && network.To(previous) == network.From(legs[0]))
        {
            legs.Insert(0, previous);
            start += network.Length(previous);
        }

        double end = after.Leg is not null ? network.DistanceAlong(legs, after.Distance) : 0;
        if (after.Leg is null)
        {
            if (actor.Kind != AgentSnapshotKind.Person)
            {
                PullOver(actor, legs, start - actor.Lag, after.Node, next, last.CurrentSpeed, from.Time);
                return true;
            }

            // A person just walks over to where they will stand.
            end = Math.Max(start, network.DistanceAlong(legs, network.Length(legs[^1])) + after.Distance);
        }
        // A person who has stopped walks the last part further from the road, where they will stand.
        LaneTrack track = after.Leg is null
            ? new LaneTrack(
                network, legs, [.. legs.Select(l => RoadDimensions.HalfWidthFor(network.Lanes(l)) + 0.15)])
            : Track(actor, WithNext(legs, after.Next));
        (double X, double Y, double Z) correction = Gap(actor.Front, track.At(start - actor.Lag));
        if (Size(correction) > MaxCorrection)
        {
            return false;
        }

        actor.Drive = null;
        Begin(actor, track, start, end, to.Time - from.Time, correction);
        actor.Previous = after.Leg is null ? legs[^1] : legs.Count > 1 ? legs[^2] : null;
        return true;
    }

    private static void Begin(
        Actor actor, LaneTrack track, double from, double to, double seconds, (double X, double Y, double Z) correction) =>
        actor.Motion = new Motion
        {
            Track = track, From = from, To = to, Seconds = seconds, Correction = correction, Along = from - actor.Lag,
        };

    // Drives out of the place it was waiting in, and catches up with the simulation from there.
    private void PullOut(Actor actor, Place before, Place after, Frame from, Frame to)
    {
        Leg leg = after.Leg!.Value;
        IReadOnlyList<Leg> legs = [leg];
        Settle(actor);
        actor.Lanes[leg] = after.Lane;
        actor.Leg = leg;
        LaneTrack track = Track(actor, WithNext(legs, after.Next));

        // How far along the road the spot is. One behind the start, facing the right way, only has to move
        // over; anything else turns into the road a little way along it.
        Position start = track.At(0), ahead = track.At(1);
        double dx = ahead.X - start.X, dy = ahead.Y - start.Y;
        double length = Math.Max(1e-9, Math.Sqrt((dx * dx) + (dy * dy)));
        (double X, double Y) facing = (actor.Front.X - actor.Back.X, actor.Front.Y - actor.Back.Y);
        double size = Math.Max(1e-9, Math.Sqrt((facing.X * facing.X) + (facing.Y * facing.Y)));
        facing = (facing.X / size, facing.Y / size);
        double along = (((actor.Front.X - start.X) * dx) + ((actor.Front.Y - start.Y) * dy)) / length;
        bool beside = ((facing.X * dx) + (facing.Y * dy)) / length > 0.9;
        AgentDrive drive = beside
            ? AgentDrive.PullOutBeside(legs, track, actor.Front, along, along > 0 && OthersAhead(actor.Id), from.Time)
            : AgentDrive.PullOut(legs, track, actor.Front, facing, 9, from.Time);
        drive.Id = actor.Id;

        // Path distances start at the spot, which the lane track has at "along".
        double begin = beside ? 0 : drive.FromTrack(0);
        drive.Target = (begin, drive.FromTrack(after.Distance), from.Time, to.Time);
        drive.Simulated = (leg, after.Distance);
        actor.Drive = drive;
        actor.Motion = null;
        actor.Previous = null;
        actor.Lag = 0;
        actor.Held = 0;
    }

    // Whether others stand in the same row, ahead of one.
    private bool OthersAhead(int id) =>
        _spots.TryGetValue(id, out var mine) && _spots.Any(s => s.Key != id && s.Value.Node == mine.Node
            && s.Value.Way == mine.Way && s.Value.Place.Distance > mine.Place.Distance);

    private void Finish(Frame to)
    {
        foreach (Actor actor in _actors.Values.ToList())
        {
            if (!to.Agents.ContainsKey(actor.Id) && actor.Drive is null)
            {
                _actors.Remove(actor.Id);
                continue;
            }

            Advance(actor, 1);
            actor.Motion = null;
        }
    }

    private void AdvanceDrive(Actor actor, double time)
    {
        if (actor.Drive is not { } drive || time <= drive.Time)
        {
            return;
        }

        actor.Shortened = 0;
        double trail = actor.Trail;
        double done = drive.Distance;
        double seconds = time - drive.Time;
        // One turning round crosses over, so only what is in its way counts, not what is ahead.
        double room = drive.TurnsRound ? double.PositiveInfinity : Room(actor);
        // One catching up too far behind, or held too long, goes on through.
        bool clear = true;
        if (actor.Kind != AgentSnapshotKind.Person)
        {
            double wanted = (Math.Max(drive.Speed, 1) + RegainSpeed) * seconds;
            // One catching up from far behind only still waits for those standing off the road.
            bool far = drive.Stop is null && drive.Target.To - done > MaxLag;
            Func<double, Position>? rear = drive.TurnsRound && done > trail ? d => drive.At(done + d - trail).Front : null;
            double free = Free(actor, wanted, d => drive.At(done + d).Front, time, far, rear);
            clear = free >= wanted - 1e-6;
            if (actor.Held >= HeldLimit(drive))
            {
                room = double.PositiveInfinity; // It has waited long enough: it goes on until it is clear.
            }
            else if (!clear)
            {
                room = Math.Min(room, free);
            }
        }

        // One still in its spot, ahead of where the simulation has it, lets those the simulation has in front of it
        // go by first: pulling out into their way would only hold them back.
        bool waits = drive is { BesideSince: { } since, Distance: 0 } && time - since < MaxHeldOffRoadSeconds
            && StillToPass(actor, drive);
        double metres = drive.Advance(seconds, time, waits ? 0 : room);
        drive.Time = time;
        actor.Held = waits ? 0
            : metres < 0.01 && seconds > 0 ? actor.Held + seconds
            : actor.Held >= HeldLimit(drive) && !clear ? actor.Held : 0;
        int pieces = Math.Max(1, (int)Math.Ceiling(metres / SubstepMetres));
        for (int i = 1; i <= pieces && metres > 0; i++)
        {
            double along = done + (metres * i / pieces);
            (actor.Front, double parking) = drive.At(along);
            Follow(actor, trail);
            if (drive.TurnsRound && along > trail)
            {
                // Turning round is too tight for a rear dragged behind: it is on the path too.
                actor.Back = drive.At(along - trail).Front;
                Follow(actor, trail);
            }
            if (parking > 0)
            {
                // Bring the rear into line with the road, so it doesn't stand with its tail in the lane.
                var aligned = new Position(
                    actor.Front.X - (drive.Facing.X * trail), actor.Front.Y - (drive.Facing.Y * trail), actor.Front.Z);
                actor.Back = PolylinePath.Lerp(actor.Back, aligned, parking);
                Follow(actor, trail);
            }
        }

        if (drive.OnLane)
        {
            actor.Leg = drive.Track.LegAt(drive.ToTrack(drive.Distance));
        }

        if (drive.Stop is not null)
        {
            actor.Speed = drive.Speed;
            actor.Braking = drive.Speed > 0.05;
        }

        // One the simulation has removed is only still drawn to see it off the road: it goes at once rather than
        // be driven through.
        if (drive.RemoveAfter && Touched(actor))
        {
            _actors.Remove(actor.Id);
            return;
        }

        if (drive.Finished)
        {
            actor.Drive = null;
            actor.Braking = false;
            if (drive.RemoveAfter)
            {
                _actors.Remove(actor.Id);
            }
        }
    }

    private static bool GoesFirst(Actor actor, Actor other)
    {
        double mine = actor.Drive?.Since ?? 0, theirs = other.Drive?.Since ?? 0;
        return mine < theirs || (mine == theirs && actor.Id < other.Id);
    }

    private static double HeldLimit(AgentDrive drive) =>
        drive.Stop is null ? MaxHeldSeconds : MaxHeldOffRoadSeconds;

    // Whether another vehicle is drawn all but touching one.
    private bool Touched(Actor actor)
    {
        Position middle = Middle(actor.Front, actor.Back, actor.Length);
        (double X, double Y) heading = Direction(actor.Front, actor.Back);
        foreach (Actor other in _actors.Values)
        {
            if (other == actor || other.Kind == AgentSnapshotKind.Person)
            {
                continue;
            }

            double length = (actor.Length + other.Length) / 2;
            Position theirs = Middle(other.DrawnFront, other.DrawnBack, other.Length);
            (double X, double Y) facing = Direction(other.DrawnFront, other.DrawnBack);
            double dx = theirs.X - middle.X, dy = theirs.Y - middle.Y;
            double along = Math.Abs((dx * heading.X) + (dy * heading.Y)), aside = Math.Abs((dx * heading.Y) - (dy * heading.X));
            bool parallel = Math.Abs((facing.X * heading.X) + (facing.Y * heading.Y)) > 0.7;
            if (along < (parallel ? length + 0.5 : (length / 2) + 1.5) && aside < (parallel ? 2 : (length / 2) + 1.5))
            {
                return true;
            }
        }

        return false;

        static Position Middle(Position front, Position back, double length)
        {
            (double x, double y) = Direction(front, back);
            return front with { X = front.X - (x * length / 2), Y = front.Y - (y * length / 2) };
        }

    }

    private static (double X, double Y) Direction(Position front, Position back)
    {
        double x = front.X - back.X, y = front.Y - back.Y, size = Math.Max(1e-9, Math.Sqrt((x * x) + (y * y)));
        return (x / size, y / size);
    }

    // How far a vehicle can go before it is close behind another one in its way.
    private double Room(Actor actor)
    {
        double room = double.PositiveInfinity;
        if (actor.Kind == AgentSnapshotKind.Person)
        {
            return room;
        }

        (double hx, double hy) = Direction(actor.Front, actor.Back);

        // Pulling over turns it, but the way is still along the road: one already at the verge isn't in it.
        if (actor.Drive is { Stop: not null, TurnsRound: false } pulling)
        {
            (hx, hy) = pulling.Facing;
        }

        // One catching up with the simulation only waits for those the simulation has ahead of it. A queue it
        // pulls out beside is behind it there, and would hold it for as long as the queue stands.
        AgentDrive? catchingUp = actor.Drive is { Stop: null } drive ? drive : null;
        foreach (Actor other in _actors.Values)
        {
            if (other == actor || other.Kind == AgentSnapshotKind.Person
                || (catchingUp is not null && IsBehind(other.Id, catchingUp)))
            {
                continue;
            }

            // Going much the same way, ahead, and near enough to the same line that the two would touch.
            double ox = other.DrawnFront.X - other.DrawnBack.X, oy = other.DrawnFront.Y - other.DrawnBack.Y;
            double dx = other.DrawnFront.X - actor.Front.X, dy = other.DrawnFront.Y - actor.Front.Y;
            double ahead = (dx * hx) + (dy * hy), aside = Math.Abs((dx * hy) - (dy * hx));
            // One pulling over that traffic has already got alongside doesn't wait for it, or it might for good.
            double length = other.Length; // How far behind its front the one following stays.
            if (ahead < length && actor.Drive is { Stop: not null } && other.Motion is not null)
            {
                continue;
            }

            if (ahead > 0 && ahead < length + 30 && aside < Footprint.Width + 0.05 && (ox * hx) + (oy * hy) > 0.7 * Math.Sqrt((ox * ox) + (oy * oy)))
            {
                room = Math.Min(room, Math.Max(0, ahead - length - 1));
            }
        }

        return room;
    }

    // Whether a vehicle that the simulation has in front of one on the verge is drawn still to come by it.
    private bool StillToPass(Actor actor, AgentDrive drive)
    {
        Frame frame = _frames.Count > 1 ? _frames[1] : _frames[0];
        (double hx, double hy) = Direction(actor.Front, actor.Back);
        double length = actor.Length;
        foreach (Actor other in _actors.Values)
        {
            if (other == actor || other.Kind == AgentSnapshotKind.Person
                || !frame.Agents.TryGetValue(other.Id, out AgentSnapshot? agent) || agent.OnRoad is not { } road
                || IsWaiting(agent))
            {
                continue;
            }

            var leg = new Leg(road.Segment, road.Forward);
            bool inFront = leg == drive.Simulated.Leg ? road.Distance > drive.Simulated.Distance
                : drive.Legs.SkipWhile(l => l != drive.Simulated.Leg).Contains(leg);
            double dx = other.DrawnFront.X - actor.Front.X, dy = other.DrawnFront.Y - actor.Front.Y;
            double ahead = (dx * hx) + (dy * hy), aside = Math.Abs((dx * hy) - (dy * hx));
            if (inFront && ahead > -PassingSight && ahead < length + 1 && aside < PassingReach)
            {
                return true;
            }
        }

        return false;
    }

    // Whether the simulation has a vehicle on the road, but not ahead along the way a drive is going.
    private bool IsBehind(int id, AgentDrive drive)
    {
        Frame frame = _frames.Count > 1 ? _frames[1] : _frames[0];
        if (!frame.Agents.TryGetValue(id, out AgentSnapshot? agent) || agent.OnRoad is not { } road)
        {
            return false; // Off the road, such as one rolling into its spot.
        }

        var leg = new Leg(road.Segment, road.Forward);
        IReadOnlyList<Leg> legs = drive.Legs;
        int mine = LastIndex(legs, drive.Simulated.Leg);
        int theirs = LastIndex(legs, leg);
        if (theirs < 0)
        {
            // Not on the way so far: ahead only if it is on the leg after.
            return !(frame.Agents.TryGetValue(drive.Id, out AgentSnapshot? self)
                && self.OnRoad?.Next is { } next && next.Segment == leg.Segment && next.Forward == leg.Forward);
        }

        return theirs < mine || (theirs == mine && road.Distance < drive.Simulated.Distance);

        static int LastIndex(IReadOnlyList<Leg> legs, Leg leg)
        {
            int i = legs.Count - 1;
            while (i >= 0 && legs[i] != leg)
            {
                i--;
            }

            return i;
        }
    }

    private void Advance(Actor actor, double share)
    {
        if (actor.Motion is not { } motion || share <= motion.Done)
        {
            return;
        }

        double trail = actor.Trail;
        double seconds = motion.Seconds * (share - motion.Done);
        double target = motion.From + ((motion.To - motion.From) * share);
        double done = motion.Along;
        double along = Math.Max(done, target);
        if (actor.Kind != AgentSnapshotKind.Person)
        {
            // One that was held back regains its place a little faster than the simulation moves it.
            double pace = (motion.To - motion.From) / motion.Seconds;
            along = Math.Max(done, Math.Min(target, done + ((pace + RegainSpeed) * seconds)));
            double wanted = along;
            double free = done + Free(actor, along - done, d => Point(motion, done + d), _clockTime);
            if (actor.Held < MaxHeldSeconds)
            {
                along = Math.Max(free, Math.Min(along, target - MaxLag));
            }

            // Having waited long enough, it goes on until it is clear.
            actor.Held = along < target - 0.05 && along - done < 0.01 ? actor.Held + seconds
                : actor.Held >= MaxHeldSeconds && free < wanted - 1e-6 ? actor.Held : 0;
        }

        double metres = along - done;
        int pieces = Math.Max(1, (int)Math.Ceiling(metres / SubstepMetres));
        for (int i = 1; i <= pieces && metres > 0; i++)
        {
            actor.Front = Point(motion, done + (metres * i / pieces));
            Follow(actor, trail);
        }

        actor.Leg = motion.Track.LegAt(along);
        Shorten(actor, motion.Track, along);
        actor.Lag = Math.Max(0, target - along);
        motion.Along = along;
        motion.Done = share;
        Draw(actor, _clockTime);
    }

    private void LookAhead(double time)
    {
        _ahead.Clear();
        foreach (Actor actor in _actors.Values)
        {
            if (actor.Kind == AgentSnapshotKind.Person || (actor.Motion is null && actor.Drive is null))
            {
                continue;
            }

            double length = actor.Length, trail = actor.Trail;
            double pace = actor.Drive is { } d ? d.Speed
                : (actor.Motion!.To - actor.Motion.From) / actor.Motion.Seconds;
            if (actor.Drive is { Stop: not null })
            {
                pace = Math.Max(pace, AgentDrive.TurnOffSpeed); // Where it wants to go, even while it waits.
            }

            if (pace < 0.5)
            {
                continue;
            }

            var glimpses = new Footprint[OffRoadGlimpses + 1];
            glimpses[0] = Footprint.Of(actor.DrawnFront, actor.DrawnBack, length);
            for (int i = 1; i <= OffRoadGlimpses; i++)
            {
                double metres = pace * GlimpseSeconds * i;
                Position front, behind;
                if (actor.Drive is { } drive)
                {
                    double at = drive.Stop is { } stop ? Math.Min(stop, drive.Distance + metres) : drive.Distance + metres;
                    (front, behind) = (drive.At(at).Front, drive.At(Math.Max(0, at - trail)).Front);
                }
                else
                {
                    double at = actor.Motion!.Along + metres;
                    (front, behind) = (Point(actor.Motion, at), Point(actor.Motion, at - trail));
                }

                glimpses[i] = Footprint.Of(front, behind, length);
            }

            _ahead[actor.Id] = glimpses;
        }
    }

    // The first glimpse at which one is in the way of another that is crossing it, or past the last.
    private static int Reaches(ReadOnlySpan<Footprint> mine, ReadOnlySpan<Footprint> theirs)
    {
        for (int i = 0; i < mine.Length; i++)
        {
            foreach (Footprint other in theirs)
            {
                if (Math.Abs((mine[i].AlongX * other.AlongX) + (mine[i].AlongY * other.AlongY)) < SameWay
                    && mine[i].Overlap(other) > 0)
                {
                    return i;
                }
            }
        }

        return mine.Length;
    }

    // Whether one waits for another crossing its way: the one that gets there later does, and one that is
    // already there never does. One rolling off into its spot is off the road, so waits for any it isn't ahead of.
    private bool GivesWay(Actor actor, Actor other)
    {
        if (!_ahead.TryGetValue(actor.Id, out Footprint[]? mine) || !_ahead.TryGetValue(other.Id, out Footprint[]? theirs))
        {
            return false;
        }

        bool offRoad = actor.Drive is { Stop: not null }, otherOffRoad = other.Drive is { Stop: not null };
        int horizon = offRoad ? OffRoadGlimpses : Glimpses;
        int me = Reaches(mine.AsSpan(0, horizon + 1), theirs.AsSpan(0, horizon + 1));
        if (me == 0 || me > horizon)
        {
            return false;
        }

        int them = Reaches(theirs.AsSpan(0, horizon + 1), mine.AsSpan(0, horizon + 1));
        if (offRoad != otherOffRoad)
        {
            return offRoad || them == 0;
        }

        // Of two rolling off into their spots, the one that started first goes first.
        if (offRoad)
        {
            return actor.Drive!.Since > other.Drive!.Since || (actor.Drive.Since == other.Drive.Since && actor.Id > other.Id);
        }

        return me > them || (me == them && actor.Id > other.Id);
    }

    /// <summary>
    /// How far of some metres ahead a vehicle can drive before it would be drawn into another one, or further
    /// into one it is already touching.
    /// </summary>
    private double Free(Actor actor, double metres, Func<double, Position> front, double time, bool onlyStanding = false,
        Func<double, Position>? rear = null)
    {
        if (metres <= 0 || double.IsNaN(metres))
        {
            return Math.Max(0, metres);
        }

        double length = actor.Length;
        double trail = actor.Trail;
        Footprint now = Footprint.Of(actor.DrawnFront, actor.DrawnBack, length);
        _near.Clear();
        foreach (Actor other in _actors.Values)
        {
            // Two that have stood held are likely holding each other: one of them goes.
            if (other == actor || other.Kind == AgentSnapshotKind.Person
                || (onlyStanding && (other.Drive is not null || other.Motion is not null || other.Leg is not null))
                || (actor.Held > MutualSeconds && other.Held > MutualSeconds && GoesFirst(actor, other)))
            {
                continue;
            }

            Footprint theirs = Footprint.Of(other.DrawnFront, other.DrawnBack, other.Length);
            if (Math.Abs(theirs.X - now.X) < metres + 10 && Math.Abs(theirs.Y - now.Y) < metres + 10)
            {
                _near.Add((theirs, Math.Max(Touching, now.Overlap(theirs))));
                if (GivesWay(actor, other))
                {
                    foreach (Footprint next in _ahead[other.Id].AsSpan(0, (actor.Drive is { Stop: not null } ? OffRoadGlimpses : Glimpses) + 1))
                    {
                        _near.Add((next, Math.Max(Touching, now.Overlap(next))));
                    }
                }
            }
        }

        if (_near.Count == 0)
        {
            return metres;
        }

        Position was = actor.Front, tail = actor.Back;
        double clear = 0;
        int pieces = Math.Max(1, (int)Math.Ceiling(metres / SubstepMetres));
        double shift = actor.ShiftAt(time);
        for (int i = 1; i <= pieces; i++)
        {
            double d = metres * i / pieces;
            actor.Front = front(d);
            actor.Back = rear is null ? actor.Back : rear(d);
            Follow(actor, trail);
            var there = Footprint.Of(Aside(actor.Front, actor, shift), Aside(actor.Back, actor, shift), length);
            if (_near.Any(n => there.Overlap(n.Other) > n.Allowed))
            {
                break;
            }

            clear = d;
        }

        (actor.Front, actor.Back) = (was, tail);
        return clear;
    }

    // Where the front is a distance along a motion's track.
    private static Position Point(Motion motion, double along)
    {
        Position point = motion.Track.At(along);

        // Where the last step left it off the lane, ease back on as it drives.
        double length = Math.Max(6, Size(motion.Correction) * 4);
        double left = 1 - AgentDrive.Smooth((along - motion.From) / length);
        return new Position(
            point.X + (motion.Correction.X * left),
            point.Y + (motion.Correction.Y * left),
            point.Z + (motion.Correction.Z * left));
    }

    // Where the lane track has less between a car's front and back than it is long, as round a right turn, it is
    // drawn a little shorter, as in the console, so that one queued behind is less drawn into it (decision 0071).
    private static void Shorten(Actor actor, LaneTrack track, double front)
    {
        if (actor.Kind != AgentSnapshotKind.Vehicle)
        {
            return;
        }

        double length = actor.Length;
        double drawn = Math.Max(Size(Gap(track.At(front), track.At(front - length))), length * VehiclePath.Shortest);
        actor.Shortened = drawn < length - 0.05 ? drawn : 0;
    }

    // The back is dragged along behind the front, as a trailer's axle is.
    private static void Follow(Actor actor, double trail)
    {
        double dx = actor.Back.X - actor.Front.X, dy = actor.Back.Y - actor.Front.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length > 1e-6)
        {
            double rise = Math.Clamp(actor.Back.Z - actor.Front.Z, -trail / 3, trail / 3);
            actor.Back = new Position(
                actor.Front.X + (dx / length * trail), actor.Front.Y + (dy / length * trail), actor.Front.Z + rise);
        }
    }

    private static (double X, double Y, double Z) Gap(Position a, Position b) => (a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static double Size((double X, double Y, double Z) v) => Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));
}
