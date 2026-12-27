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
/// junction (4 m before the node) stands clear of the crossing road. Vehicles drive in the right-hand lane and
/// their rear follows the front as a trailer would. Vehicles that aren't on the road (idle, arrived or waiting
/// to pull out) are parked on the verge or not drawn, as the simulation lets others drive through them.
/// Arrived ones pull over just past their destination, so they never have to back into their spot.
/// </remarks>
public sealed class AgentAnimator
{
    /// <summary>Metres right of the centre line that vehicles drive (lanes are 3.25 m wide).</summary>
    public const double LaneOffset = 1.625;

    /// <summary>Where people walk: the outer edge of the right-hand lane, clear of vehicles.</summary>
    public const double WalkOffset = 2.95;

    private const double ParkedOffset = 4.4;
    private const double ParkedPersonOffset = 3.9;
    private const double ParkedAlong = 8.5;
    private const double ParkedSpacing = 9;
    private const double PullOverMetres = 4.5;
    private const double MaxCorrection = 8;
    private const double SubstepMetres = 0.4;

    private readonly PlaybackClock _clock = new();
    private readonly List<Frame> _frames = [];
    private readonly Dictionary<int, Actor> _actors = [];

    // Which parking spot each agent off the road has, so that one arriving doesn't take another's.
    private readonly Dictionary<int, (int Node, int Way, int Slot)> _spots = [];
    private LaneNetwork? _network;

    private sealed record Frame(double Time, SimulationSnapshot Snapshot, Dictionary<int, AgentSnapshot> Agents);

    /// <summary>Where a snapshot has an agent: on a leg, or standing beside the road.</summary>
    /// <param name="Distance">Along the leg; for one off the road, how far past its node it stands (negative: short of it).</param>
    /// <param name="Queued">Hidden because the vehicle ahead hasn't cleared the start yet.</param>
    private readonly record struct Place(
        Leg? Leg, double Distance, Position Point, (double X, double Y) Facing, bool Hidden, int? Node = null, bool Queued = false);

    private sealed class Actor
    {
        public required int Id { get; init; }

        public required AgentSnapshotKind Kind { get; init; }

        public Position Front { get; set; }

        public Position Back { get; set; }

        /// <summary>The leg travelled before the current one, so a turn can still be drawn after it.</summary>
        public Leg? Previous { get; set; }

        public Motion? Motion { get; set; }

        public bool Braking { get; set; }
    }

    private sealed class Motion
    {
        public LaneTrack? Track { get; init; }

        public double From { get; init; }

        public double To { get; init; }

        public (double X, double Y, double Z) Correction { get; init; }

        /// <summary>Where the motion ends if that is off the lane, else null.</summary>
        public Position? Park { get; init; }

        /// <summary>The way it faces once parked.</summary>
        public (double X, double Y) Facing { get; init; }

        public bool Hidden { get; init; }

        /// <summary>Whether it isn't drawn once the motion is over.</summary>
        public bool HideAfter { get; init; }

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

        return
        [
            .. _actors.Values
                .Where(actor => actor.Motion is not { Hidden: true })
                .OrderBy(actor => actor.Id)
                .Select(actor => new AgentPose(actor.Id, actor.Kind, actor.Front, actor.Back, actor.Braking)),
        ];
    }

    /// <summary>The simulated time being drawn, in seconds.</summary>
    public double TimeAt(double now) => _clock.TimeAt(now);

    private static double Trail(Frame frame, AgentSnapshotKind kind) =>
        kind == AgentSnapshotKind.Vehicle ? frame.Snapshot.VehicleLength * 0.65 : 0.3;

    private static double Offset(AgentSnapshotKind kind) => kind == AgentSnapshotKind.Vehicle ? LaneOffset : WalkOffset;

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
        if (place.Leg is { } leg)
        {
            var track = new LaneTrack(_network!, [leg], Offset(actor.Kind));
            actor.Front = track.At(place.Distance);
            actor.Back = track.At(place.Distance - trail);
        }
        else
        {
            actor.Front = place.Point;
            actor.Back = place.Point with { X = place.Point.X - (place.Facing.X * trail), Y = place.Point.Y - (place.Facing.Y * trail) };
        }

        actor.Previous = null;
        actor.Motion = place.Hidden ? new Motion { Hidden = true } : null;
    }

    private static bool IsBraking(AgentSnapshot before, AgentSnapshot after) =>
        after.Kind == AgentSnapshotKind.Vehicle && after.State == AgentSnapshotState.Travelling
        && (after.CurrentSpeed < 0.2 || after.CurrentSpeed < before.CurrentSpeed - 0.2);

    // Where each agent of a snapshot stands.
    private Dictionary<int, Place> Places(Frame frame)
    {
        LaneNetwork network = _network!;
        var places = new Dictionary<int, Place>();
        var waiting = new HashSet<int>();
        double clear = frame.Snapshot.VehicleLength + 2;
        foreach (AgentSnapshot agent in frame.Snapshot.Agents)
        {
            if (agent.OnRoad is { } road && network.Contains(new Leg(road.Segment, road.Forward)))
            {
                var leg = new Leg(road.Segment, road.Forward);
                bool queued = IsWaiting(agent);
                bool hidden = false, behind = false;
                if (queued)
                {
                    // It isn't on the road yet. One of those at a road's dead end is shown, once the way is clear.
                    int node = network.From(leg);
                    behind = frame.Snapshot.Agents.Any(other =>
                        other.Id != agent.Id && other.OnRoad is { } o && o.Segment == road.Segment && o.Forward == road.Forward
                        && o.Distance >= 0.01 && o.Distance < clear);
                    hidden = network.Leaving(node).Count > 1 || !waiting.Add(node) || behind;
                }

                places[agent.Id] = new Place(leg, road.Distance, agent.Position, (1, 0), hidden, Queued: behind);
                continue;
            }

        }

        // Those already parked keep their spots; the others take the lowest free ones.
        foreach (int id in _spots.Keys.Where(id => !frame.Agents.TryGetValue(id, out AgentSnapshot? a) || places.ContainsKey(id)).ToList())
        {
            _spots.Remove(id);
        }

        foreach (AgentSnapshot agent in frame.Snapshot.Agents.Where(a => !places.ContainsKey(a.Id)))
        {
            places[agent.Id] = Parked(network, agent);
        }

        return places;
    }

    private Place Parked(LaneNetwork network, AgentSnapshot agent)
    {
        (double X, double Y) facing = (Math.Cos(agent.Heading), Math.Sin(agent.Heading));
        int node = network.NodeAt(agent.Position) ?? -1;
        if (agent.State == AgentSnapshotState.Idle && node >= 0 && network.Leaving(node).Count > 0)
        {
            // It may never have moved: face the node along its first road.
            Leg leg = network.Leaving(node).OrderBy(l => l.Segment).First();
            Position a = network.LanePoint(leg, 0, 0), b = network.LanePoint(leg, 1, 0);
            double length = Math.Max(1e-9, Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y))));
            facing = ((a.X - b.X) / length, (a.Y - b.Y) / length);
        }

        int way = ((int)Math.Round(Math.Atan2(facing.Y, facing.X) * 2 / Math.PI) + 4) % 4;
        bool person = agent.Kind == AgentSnapshotKind.Person;
        int slot = 0;
        if (_spots.TryGetValue(agent.Id, out (int Node, int Way, int Slot) held) && held.Node == node && held.Way == way)
        {
            slot = held.Slot;
        }
        else
        {
            var taken = _spots.Where(s => s.Key != agent.Id && s.Value.Node == node && s.Value.Way == way)
                .Select(s => s.Value.Slot).ToHashSet();
            while (taken.Contains(slot))
            {
                slot++;
            }

            _spots[agent.Id] = (node, way, slot);
        }
        // Arrived ones carry on past the node; ones that never set off stand short of it, on their road.
        double step = person ? slot % 6 * 0.8 : slot % 4 * ParkedSpacing;
        // A junction's crossing road has to be cleared; where a road ends, an arrived vehicle stops at the node.
        bool crossing = node >= 0 && network.Leaving(node).Count > 1;
        double along = agent.State == AgentSnapshotState.Arrived
            ? (person ? 4.5 : crossing ? ParkedAlong : 0) + step
            : -((person ? 4.5 : ParkedAlong) + step);
        double right = person ? ParkedPersonOffset + (slot / 6 * 0.7) : ParkedOffset + (slot / 4 * 2.3);
        var point = new Position(
            agent.Position.X + (facing.X * along) + (facing.Y * right),
            agent.Position.Y + (facing.Y * along) - (facing.X * right),
            agent.Position.Z + LaneNetwork.SurfaceLift);
        return new Place(null, along, point, facing, false, node < 0 ? null : node);
    }

    // Sets every actor's motion from one snapshot to the next.
    private void Plan(Frame from, Frame to)
    {
        Dictionary<int, Place> before = Places(from), after = Places(to);
        double seconds = to.Time - from.Time;
        foreach (int gone in _actors.Keys.Where(id => !to.Agents.ContainsKey(id) && !from.Agents.ContainsKey(id)).ToList())
        {
            _actors.Remove(gone);
        }

        foreach (AgentSnapshot next in to.Snapshot.Agents)
        {
            if (!from.Agents.TryGetValue(next.Id, out AgentSnapshot? last) || !_actors.TryGetValue(next.Id, out Actor? actor))
            {
                Stand(NewActor(next), after[next.Id], to);
                continue;
            }

            actor.Braking = IsBraking(last, next);
            double reach = (seconds * Math.Max(25, Math.Max(last.CurrentSpeed, next.CurrentSpeed) + 10)) + 20;
            // Several can set off from one place in the same step; all but the leader appear once it's over.
            bool crowded = next.OnRoad is { } on && IsWaiting(last) && to.Snapshot.Agents.Any(other =>
                other.Id != next.Id && other.OnRoad is { } o && o.Segment == on.Segment && o.Forward == on.Forward
                && o.Distance > on.Distance && o.Distance - on.Distance < 4 * to.Snapshot.VehicleLength
                && from.Agents.TryGetValue(other.Id, out AgentSnapshot? then) && IsWaiting(then));
            if (!Move(actor, before[next.Id], after[next.Id], reach, crowded))
            {
                Stand(actor, after[next.Id], to);
            }
        }

        // Those removed, such as commuters on arrival, drive on along their road for this last step.
        foreach (AgentSnapshot last in from.Snapshot.Agents.Where(a => !to.Agents.ContainsKey(a.Id)))
        {
            if (_actors.TryGetValue(last.Id, out Actor? actor) && before[last.Id] is { Leg: { } leg, Hidden: false } place
                && _network!.Contains(leg))
            {
                IReadOnlyList<Leg> legs = actor.Previous is { } previous && _network.Contains(previous) ? [previous, leg] : [leg];
                double start = _network.DistanceAlong(legs, place.Distance);
                double end = _network.DistanceAlong(legs, Math.Min(place.Distance + (last.CurrentSpeed * seconds), _network.Length(leg)));
                var track = new LaneTrack(_network, legs, Offset(actor.Kind));
                actor.Motion = new Motion { Track = track, From = start, To = end, Correction = Gap(actor.Front, track.At(start)) };
            }
        }
    }

    // Whether a vehicle is yet to pull out, so isn't on the road.
    private static bool IsWaiting(AgentSnapshot agent) =>
        agent.Kind == AgentSnapshotKind.Vehicle && agent.CurrentSpeed < 0.05 && agent.OnRoad is { Distance: < 0.01 };

    private bool Move(Actor actor, Place before, Place after, double reach, bool crowded)
    {
        LaneNetwork network = _network!;
        List<Leg> legs;
        double start, end;
        Position? park = null;
        if (before.Leg is { } leg && after.Leg is { } goal)
        {
            if (network.Route(leg, before.Distance, goal, after.Distance, reach) is not { } route)
            {
                return false;
            }

            legs = [.. route];
            start = before.Distance;
            end = network.DistanceAlong(route, after.Distance);
        }
        else if (before.Leg is { } leaving)
        {
            // Stopping: drive up to where it parks, then pull over.
            if (after.Node is not { } node || network.RouteToNode(leaving, before.Distance, node, reach) is not { } route)
            {
                return false;
            }

            legs = [.. route];
            start = before.Distance;
            double length = network.DistanceAlong(route, network.Length(route[^1]));
            end = Math.Max(start, length + after.Distance);
            park = after.Point;
        }
        else if (after.Leg is { } joining)
        {
            // Pulling out from beside the road: from the start of its leg.
            legs = [joining];
            start = 0;
            end = after.Distance;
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
            double added = network.Length(previous);
            start += added;
            end += added;
        }

        var track = new LaneTrack(network, legs, Offset(actor.Kind));
        (double X, double Y, double Z) correction = Gap(actor.Front, track.At(start));
        if (before.Hidden)
        {
            actor.Front = track.At(start);
            actor.Back = track.At(start - 2);
            correction = default;
        }
        else if (Size(correction) > MaxCorrection)
        {
            return false;
        }

        actor.Motion = new Motion
        {
            Track = track,
            From = start,
            To = end,
            Correction = correction,
            Park = park,
            Facing = after.Facing,
            // One queued behind another that hasn't cleared the start appears once the step is over.
            Hidden = crowded || (before.Hidden && (after.Hidden || before.Queued)),
            HideAfter = after.Hidden,
        };
        actor.Previous = park is not null ? legs[^1] : legs.Count > 1 ? legs[^2] : null;
        return true;
    }

    private void Finish(Frame to)
    {
        foreach (Actor actor in _actors.Values.ToList())
        {
            if (!to.Agents.ContainsKey(actor.Id))
            {
                _actors.Remove(actor.Id);
                continue;
            }

            Advance(actor, 1);
            if (actor.Motion is { Track: not null } motion)
            {
                actor.Motion = motion.HideAfter ? new Motion { Hidden = true } : null;
            }
        }
    }

    private void Advance(Actor actor, double share)
    {
        if (actor.Motion is not { Track: { } track } motion || share <= motion.Done)
        {
            return;
        }

        double trail = Trail(_frames[0], actor.Kind);
        double metres = (motion.To - motion.From) * (share - motion.Done);
        if (motion.Park is { } park)
        {
            metres = Math.Max(metres, (share - motion.Done) * Size(Gap(park, track.At(motion.To))));
        }

        int pieces = Math.Max(1, (int)Math.Ceiling(metres / SubstepMetres));
        double done = motion.Done;
        for (int i = 1; i <= pieces; i++)
        {
            (actor.Front, double parking) = Point(motion, track, done + ((share - done) * i / pieces));
            Follow(actor, trail);
            if (parking > 0)
            {
                // Bring the rear into line with the road, so it doesn't stand with its tail in the lane.
                var aligned = new Position(
                    actor.Front.X - (motion.Facing.X * trail), actor.Front.Y - (motion.Facing.Y * trail), actor.Front.Z);
                actor.Back = PolylinePath.Lerp(actor.Back, aligned, parking);
                Follow(actor, trail);
            }
        }

        motion.Done = share;
    }

    // Where the front is a share of the way through a motion, and how far it has pulled over to park.
    private static (Position Front, double Parking) Point(Motion motion, LaneTrack track, double share)
    {
        double along = motion.From + ((motion.To - motion.From) * share);
        Position point = track.At(along);

        // Where the last step left it off the lane, ease back on as it drives.
        double length = Math.Max(6, Size(motion.Correction) * 4);
        double left = 1 - Smooth((along - motion.From) / length);
        point = new Position(
            point.X + (motion.Correction.X * left),
            point.Y + (motion.Correction.Y * left),
            point.Z + (motion.Correction.Z * left));

        if (motion.Park is { } park)
        {
            double travel = motion.To - motion.From;
            // Only at the very end, once past anything already parked short of its spot.
            double over = Math.Min(PullOverMetres, travel);
            double weight = over > 3 ? Smooth((along - (motion.To - over)) / over) : Smooth(share);
            Position end = track.At(motion.To);
            point = new Position(
                point.X + ((park.X - end.X) * weight),
                point.Y + ((park.Y - end.Y) * weight),
                point.Z + ((park.Z - end.Z) * weight));
            return (point, weight);
        }

        return (point, 0);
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

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }

    private static (double X, double Y, double Z) Gap(Position a, Position b) => (a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static double Size((double X, double Y, double Z) v) => Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));
}
