using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>Where an agent is drawn at one moment, in simulation coordinates.</summary>
/// <param name="Id">The agent's ID.</param>
/// <param name="Kind">A person or a vehicle.</param>
/// <param name="Front">A vehicle's front bumper on the road surface, or where a person stands.</param>
/// <param name="Back">
/// A point behind <paramref name="Front"/>; the line from it to the front is the way the agent faces.
/// </param>
/// <param name="Braking">Whether a vehicle's brake lights are on: it is slowing or standing on the road.</param>
public readonly record struct AgentPose(int Id, AgentSnapshotKind Kind, Position Front, Position Back, bool Braking);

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
/// spot just past its destination, so it never has to back in (see <see cref="AgentDrive"/>).
/// </remarks>
public sealed class AgentAnimator
{
    /// <summary>Metres right of the centre line of the lane next to it, lane 0 (lanes are 3.25 m wide).</summary>
    public const double LaneOffset = RoadDimensions.LaneCentreOffset;

    /// <summary>Where people walk beside one lane: its outer edge, clear of vehicles.</summary>
    public const double WalkOffset = 2.95;

    /// <summary>How long a vehicle takes to move over into the next lane, in simulated seconds.</summary>
    public const double LaneChangeSeconds = 1.5;

    // How far the back of a moving vehicle is behind its front in moving over, which turns it into the move.
    private const double BackLagSeconds = 0.3;

    private const double PersonAlong = 4.5;
    private const double DeadEndAlong = 6; // Room to move over and stop where the road ends.

    // From where a crossing road's asphalt ends to the front of a parked vehicle: one past the node has its whole
    // length clear of it, and clear of those waiting to pull out of the same corner; one waiting short of the node
    // stands as near it as that allows, so as to have less to catch up.
    private const double ArrivedClearance = 6.25;
    private const double WaitingClearance = 1.5;
    private const double ParkedSpacing = 9;
    private const double QueueSpacing = 6;
    private const int VehiclesInRow = 8;
    private const double MaxCorrection = 8;
    private const double SubstepMetres = 0.4;

    private readonly PlaybackClock _clock = new();
    private readonly List<Frame> _frames = [];
    private readonly Dictionary<int, Actor> _actors = [];

    // Which parking spot each agent off the road has, so that one arriving doesn't take another's.
    private readonly Dictionary<int, (int Node, int Way, int Slot, Place Place)> _spots = [];
    private LaneNetwork? _network;

    private sealed record Frame(double Time, SimulationSnapshot Snapshot, Dictionary<int, AgentSnapshot> Agents);

    /// <summary>Where a snapshot has an agent: on a leg, or standing beside the road.</summary>
    /// <param name="Distance">Along the leg; for one off the road, how far past its node it stands (negative: short of it).</param>
    /// <param name="Next">The leg its route takes after this one, if known.</param>
    private readonly record struct Place(
        Leg? Leg, double Distance, Position Point, (double X, double Y) Facing, int Node = -1, Leg? Next = null,
        int Lane = 0, int NextLane = 0);

    private sealed class Actor
    {
        public required int Id { get; init; }

        public required AgentSnapshotKind Kind { get; init; }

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
    }

    /// <summary>Takes in a new snapshot.</summary>
    public void Apply(SnapshotUpdate update, double now)
    {
        ArgumentNullException.ThrowIfNull(update);
        SimulationSnapshot current = update.Current;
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
        while (_frames.Count > 1 && time >= _frames[1].Time)
        {
            Finish(_frames[1]);
            _frames.RemoveAt(0);
            if (_frames.Count > 1)
            {
                Plan(_frames[0], _frames[1]);
            }
        }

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
                .OrderBy(actor => actor.Id)
                .Select(actor => new AgentPose(actor.Id, actor.Kind, actor.DrawnFront, actor.DrawnBack, actor.Braking)),
        ];
    }

    /// <summary>The simulated time being drawn, in seconds.</summary>
    public double TimeAt(double now) => _clock.TimeAt(now);

    private static double Trail(Frame frame, AgentSnapshotKind kind) =>
        kind == AgentSnapshotKind.Vehicle ? frame.Snapshot.VehicleLength * 0.65 : 0.3;

    // How far right of the middle line one travels in a lane: vehicles in the middle of it, people at the outer
    // edge of the outermost.
    private double Offset(AgentSnapshotKind kind, Leg leg, int lane)
    {
        int lanes = _network!.Lanes(leg);
        return kind == AgentSnapshotKind.Vehicle
            ? RoadDimensions.LaneCentre(Math.Clamp(lane, 0, lanes - 1))
            : RoadDimensions.HalfWidthFor(lanes) - (RoadDimensions.HalfWidth - WalkOffset);
    }

    // The lane track of some legs as an actor travels them. A road it has been told no lane for carries on in the
    // lane before it.
    private LaneTrack Track(Actor actor, IReadOnlyList<Leg> legs)
    {
        var offsets = new double[legs.Count];
        int lane = actor.Lanes.GetValueOrDefault(legs[0]);
        for (int i = 0; i < legs.Count; i++)
        {
            lane = actor.Lanes.GetValueOrDefault(legs[i], lane);
            offsets[i] = Offset(actor.Kind, legs[i], lane);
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

        if (actor.Leg == leg && actor.Lanes.TryGetValue(leg, out int was) && actor.Kind == AgentSnapshotKind.Vehicle)
        {
            double over = Offset(actor.Kind, leg, was) - Offset(actor.Kind, leg, place.Lane);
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
        foreach (AgentSnapshot agent in frame.Snapshot.Agents)
        {
            Actor actor = NewActor(agent);
            Stand(actor, places[agent.Id], frame);
        }
    }

    private Actor NewActor(AgentSnapshot agent)
    {
        var actor = new Actor { Id = agent.Id, Kind = agent.Kind };
        actor.Braking = IsBraking(agent, agent);
        _actors[agent.Id] = actor;
        return actor;
    }

    private void Stand(Actor actor, Place place, Frame frame)
    {
        double trail = Trail(frame, actor.Kind);
        actor.Leg = null;
        actor.Shift = 0;
        Learn(actor, place, frame.Time);
        actor.Leg = place.Leg;
        if (place.Leg is { } leg)
        {
            LaneTrack track = Track(actor, WithNext([leg], place.Next));
            actor.Front = track.At(place.Distance);
            actor.Back = track.At(place.Distance - trail);
        }
        else
        {
            actor.Front = place.Point;
            actor.Back = place.Point with { X = place.Point.X - (place.Facing.X * trail), Y = place.Point.Y - (place.Facing.Y * trail) };
        }

        actor.Previous = null;
        actor.Motion = null;
        actor.Drive = null;
        Draw(actor, frame.Time);
    }

    // The legs with the one a route takes next, so that a turn is drawn from where it starts.
    private IReadOnlyList<Leg> WithNext(IReadOnlyList<Leg> legs, Leg? next) =>
        next is { } leg && _network!.Contains(leg) && _network.From(leg) == _network.To(legs[^1]) ? [.. legs, leg] : legs;

    private static bool IsBraking(AgentSnapshot before, AgentSnapshot after) =>
        after.Kind == AgentSnapshotKind.Vehicle && after.State == AgentSnapshotState.Travelling
        && (after.CurrentSpeed < 0.2 || after.CurrentSpeed < before.CurrentSpeed - 0.2);

    // Where each agent of a snapshot stands.
    private Dictionary<int, Place> Places(Frame frame)
    {
        LaneNetwork network = _network!;
        var places = new Dictionary<int, Place>();
        var waiting = new HashSet<int>();
        var offRoad = new List<AgentSnapshot>();
        double clear = frame.Snapshot.VehicleLength + 2;
        foreach (AgentSnapshot agent in frame.Snapshot.Agents)
        {
            if (agent.OnRoad is not { } road || !network.Contains(new Leg(road.Segment, road.Forward)))
            {
                offRoad.Add(agent);
                continue;
            }

            var leg = new Leg(road.Segment, road.Forward);
            if (IsWaiting(agent))
            {
                // It isn't on the road yet. One of those at a road's dead end stands on it, once the way is
                // clear; the others wait beside the road.
                int node = network.From(leg);
                bool behind = frame.Snapshot.Agents.Any(other =>
                    other.Id != agent.Id && other.OnRoad is { } o && o.Segment == road.Segment && o.Forward == road.Forward
                    && o.Distance >= 0.01 && o.Distance < clear);
                if (network.Leaving(node).Count > 1 || behind || !waiting.Add(node))
                {
                    offRoad.Add(agent);
                    continue;
                }
            }

            Leg? next = road.Next is { } n ? new Leg(n.Segment, n.Forward) : null;
            places[agent.Id] = new Place(
                leg, road.Distance, agent.Position, (1, 0), Next: next, Lane: road.Lane, NextLane: road.Next?.Lane ?? 0);
        }

        // Those already parked, or still pulling out of or into one, keep their spots; the others take the lowest free ones.
        foreach (int id in _spots.Keys.Where(id => (!frame.Agents.ContainsKey(id) || places.ContainsKey(id))
            && !(_actors.TryGetValue(id, out Actor? a) && (a.Drive is { Stop: not null } || Near(a, _spots[id].Place)))).ToList())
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

        int way = ((int)Math.Round(Math.Atan2(facing.Y, facing.X) * 2 / Math.PI) + 4) % 4;
        bool person = agent.Kind == AgentSnapshotKind.Person;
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
            if (agent.State == AgentSnapshotState.Travelling)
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
        bool queued = !person && agent.State == AgentSnapshotState.Travelling;
        double step = person ? slot % 6 * 0.8 : queued ? slot * QueueSpacing : slot % VehiclesInRow * ParkedSpacing;
        // A junction's crossing road has to be cleared; where a road ends, there is only room to stop.
        bool crossing = node >= 0 && network.Leaving(node).Count > 1;
        bool arrived = agent.State == AgentSnapshotState.Arrived;
        (int lanes, int across) = Beside(network, node, facing, arrived);
        double crossHalf = RoadDimensions.HalfWidthFor(across);
        double clear = person ? crossHalf + PersonAlong - RoadDimensions.HalfWidth : crossHalf + ArrivedClearance;
        double along = arrived
            ? (person ? clear : crossing ? clear : DeadEndAlong) + step
            : -((person ? clear : crossHalf + WaitingClearance) + step);
        double kerb = RoadDimensions.HalfWidthFor(lanes);
        double right = person ? kerb + 0.15 + (slot / 6 * 0.7) : kerb + RoadDimensions.KerbWidth + (queued ? 0 : slot / VehiclesInRow * 2.3);
        double x = origin.X + (facing.X * along) + (facing.Y * right), y = origin.Y + (facing.Y * along) - (facing.X * right);
        var point = new Position(x, y, network.VergeHeight(origin, x, y));
        var place = new Place(null, along, point, facing, node);
        _spots[agent.Id] = (node, way, slot, place);
        return place;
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

        foreach (AgentSnapshot next in to.Snapshot.Agents)
        {
            if (!from.Agents.TryGetValue(next.Id, out AgentSnapshot? last) || !_actors.TryGetValue(next.Id, out Actor? actor))
            {
                Stand(NewActor(next), after[next.Id], to);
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
        foreach (AgentSnapshot last in from.Snapshot.Agents.Where(a => !to.Agents.ContainsKey(a.Id)))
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
                bool turning = place.Next is { } n && WithNext([leg], n).Count > 1
                    && _network.Length(leg) - place.Distance + _network.Length(n) <= (last.CurrentSpeed * seconds) + 1;
                if (actor.Kind == AgentSnapshotKind.Vehicle && (last.OnRoad is { IsLast: true } || turning))
                {
                    legs = turning ? [.. legs, place.Next!.Value] : legs;
                    PullOver(actor, legs, start, _network.To(legs[^1]), last, last.CurrentSpeed, from.Time);
                    actor.Drive!.RemoveAfter = true;
                    continue;
                }

                // A sender that doesn't say where the route ends: drive on for this last step.
                double end = _network.DistanceAlong(legs, Math.Min(place.Distance + (last.CurrentSpeed * seconds), _network.Length(leg)));
                LaneTrack track = Track(actor, legs);
                actor.Drive = null;
                actor.Motion = new Motion { Track = track, From = start, To = end, Correction = Gap(actor.Front, track.At(start)) };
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

        if (drive.OnLane && drive.Distance >= drive.Target.To - 0.2)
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
        double stop = network.DistanceAlong(legs, length) + spot.Distance;
        actor.Drive = AgentDrive.PullOver(
            legs, track, actor.Front, along, stop, speed, spot.Point, spot.Facing, node, time);
        actor.Motion = null;
        actor.Previous = null;
    }

    // Whether a vehicle is yet to pull out, so isn't on the road.
    private static bool IsWaiting(AgentSnapshot agent) =>
        agent.Kind == AgentSnapshotKind.Vehicle && agent.CurrentSpeed < 0.05 && agent.OnRoad is { Distance: < 0.01 };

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
            if (actor.Kind == AgentSnapshotKind.Vehicle)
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
            if (actor.Kind == AgentSnapshotKind.Vehicle)
            {
                PullOver(actor, legs, start, after.Node, next, last.CurrentSpeed, from.Time);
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
        (double X, double Y, double Z) correction = Gap(actor.Front, track.At(start));
        if (Size(correction) > MaxCorrection)
        {
            return false;
        }

        actor.Drive = null;
        actor.Motion = new Motion { Track = track, From = start, To = end, Correction = correction };
        actor.Previous = after.Leg is null ? legs[^1] : legs.Count > 1 ? legs[^2] : null;
        return true;
    }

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
        bool lined = ((facing.X * dx) + (facing.Y * dy)) / length > 0.9 && along < 1;
        double joinAt = lined ? along + 9 : 9;

        bool beside = lined && along < -4;
        AgentDrive drive = beside
            ? AgentDrive.PullOutBeside(legs, track, actor.Front, along, from.Time)
            : AgentDrive.PullOut(legs, track, actor.Front, facing, joinAt, from.Time);
        drive.Id = actor.Id;

        // Path distances start at the spot, which the lane track has at "along".
        double begin = beside ? 0 : drive.FromTrack(lined ? along : 0);
        drive.Target = (begin, drive.FromTrack(after.Distance), from.Time, to.Time);
        drive.Simulated = (leg, after.Distance);
        actor.Drive = drive;
        actor.Motion = null;
        actor.Previous = null;
    }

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

        double trail = Trail(_frames[0], actor.Kind);
        double done = drive.Distance;
        double metres = drive.Advance(time - drive.Time, time, Room(actor));
        drive.Time = time;
        int pieces = Math.Max(1, (int)Math.Ceiling(metres / SubstepMetres));
        for (int i = 1; i <= pieces && metres > 0; i++)
        {
            (actor.Front, double parking) = drive.At(done + (metres * i / pieces));
            Follow(actor, trail);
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

    // Whether another vehicle is drawn all but touching one.
    private bool Touched(Actor actor)
    {
        double length = _frames[0].Snapshot.VehicleLength;
        Position middle = Middle(actor.Front, actor.Back, length);
        (double X, double Y) heading = Direction(actor.Front, actor.Back);
        foreach (Actor other in _actors.Values)
        {
            if (other == actor || other.Kind != AgentSnapshotKind.Vehicle)
            {
                continue;
            }

            Position theirs = Middle(other.DrawnFront, other.DrawnBack, length);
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

        static (double X, double Y) Direction(Position front, Position back)
        {
            double x = front.X - back.X, y = front.Y - back.Y, size = Math.Max(1e-9, Math.Sqrt((x * x) + (y * y)));
            return (x / size, y / size);
        }
    }

    // How far a vehicle can go before it is close behind another one in its way.
    private double Room(Actor actor)
    {
        double room = double.PositiveInfinity;
        if (actor.Kind != AgentSnapshotKind.Vehicle)
        {
            return room;
        }

        double hx = actor.Front.X - actor.Back.X, hy = actor.Front.Y - actor.Back.Y;
        double size = Math.Max(1e-9, Math.Sqrt((hx * hx) + (hy * hy)));
        (hx, hy) = (hx / size, hy / size);

        // Pulling over turns it, but the way is still along the road: one already at the verge isn't in it.
        if (actor.Drive is { Stop: not null } pulling)
        {
            (hx, hy, size) = (pulling.Facing.X, pulling.Facing.Y, 1);
        }

        double length = _frames[0].Snapshot.VehicleLength;

        // One catching up with the simulation only waits for those the simulation has ahead of it. A queue it
        // pulls out beside is behind it there, and would hold it for as long as the queue stands.
        AgentDrive? catchingUp = actor.Drive is { Stop: null } drive ? drive : null;
        foreach (Actor other in _actors.Values)
        {
            if (other == actor || other.Kind != AgentSnapshotKind.Vehicle
                || (catchingUp is not null && IsBehind(other.Id, catchingUp)))
            {
                continue;
            }

            // Going much the same way, ahead, and near enough to the same line that the two would touch.
            double ox = other.DrawnFront.X - other.DrawnBack.X, oy = other.DrawnFront.Y - other.DrawnBack.Y;
            double dx = other.DrawnFront.X - actor.Front.X, dy = other.DrawnFront.Y - actor.Front.Y;
            double ahead = (dx * hx) + (dy * hy), aside = Math.Abs((dx * hy) - (dy * hx));
            // One pulling over that traffic has already got alongside doesn't wait for it, or it might for good.
            if (ahead < length && actor.Drive is { Stop: not null } && other.Motion is not null)
            {
                continue;
            }

            if (ahead > 0 && ahead < length + 30 && aside < 2 && (ox * hx) + (oy * hy) > 0.7 * Math.Sqrt((ox * ox) + (oy * oy)))
            {
                room = Math.Min(room, Math.Max(0, ahead - length - 1));
            }
        }

        return room;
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

        double trail = Trail(_frames[0], actor.Kind);
        double metres = (motion.To - motion.From) * (share - motion.Done);
        int pieces = Math.Max(1, (int)Math.Ceiling(metres / SubstepMetres));
        double done = motion.Done;
        for (int i = 1; i <= pieces; i++)
        {
            actor.Front = Point(motion, done + ((share - done) * i / pieces));
            Follow(actor, trail);
        }

        actor.Leg = motion.Track.LegAt(motion.From + ((motion.To - motion.From) * share));

        motion.Done = share;
    }

    // Where the front is a share of the way through a motion.
    private static Position Point(Motion motion, double share)
    {
        double along = motion.From + ((motion.To - motion.From) * share);
        Position point = motion.Track.At(along);

        // Where the last step left it off the lane, ease back on as it drives.
        double length = Math.Max(6, Size(motion.Correction) * 4);
        double left = 1 - AgentDrive.Smooth((along - motion.From) / length);
        return new Position(
            point.X + (motion.Correction.X * left),
            point.Y + (motion.Correction.Y * left),
            point.Z + (motion.Correction.Z * left));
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
