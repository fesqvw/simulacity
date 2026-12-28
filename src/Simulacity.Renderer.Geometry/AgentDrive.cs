using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// A vehicle drawn at a speed of its own rather than at the simulation's place for it: pulling out from the
/// verge and catching up, or rolling off the end of its route into its parking spot. The simulation does
/// neither: it lets a waiting vehicle start from a node, and an arriving one brakes to the speed it turns off
/// the road at and leaves the road there (decision 0036).
/// </summary>
/// <remarks>Distances are along the path: the pull-out curve if there is one, then the lane.</remarks>
internal sealed class AgentDrive
{
    private const double Braking = 3.5;
    private const double HardestBraking = 8;
    private const double PickUp = 5;
    private const double CreepSpeed = 0.7;
    private const double CloseUpSpeed = 3;
    private const double CatchUpSpeed = 4;
    private const double EaseOff = 5;
    private const double LeadMetres = 30;
    // The simulation's speed for turning off the road, which a vehicle rolls to its spot at.
    public const double TurnOffSpeed = 3;
    private const double ParkingBraking = 2.5;
    private const double PullOverMetres = 10;
    private const int CurvePieces = 24;

    // Where one lined up behind the node it starts at moves over into the lane: from here, over this far.
    private const double MergeFrom = -5;
    private const double MergeOver = 9;

    // How far one moves over to or from the verge in, past others at a dead end.
    private const double SharpMergeOver = 6;

    // Turning round at a dead end: how short of the end its front stays, and how far the curve's handles reach.
    private const double ShortOfEnd = 0.3;
    private const double TurnReach = 6;

    private Position[] _curve = [];
    private double[] _curveLengths = [0];
    private double _joinAt;
    private Position _shift;
    private double _shiftOver, _startedAt, _moveOver;

    private AgentDrive(IReadOnlyList<Leg> legs, LaneTrack track)
    {
        Legs = legs;
        Track = track;
    }

    /// <summary>The ID of the vehicle pulling out.</summary>
    public int Id { get; set; }

    public IReadOnlyList<Leg> Legs { get; private set; }

    public LaneTrack Track { get; private set; }

    public double Distance { get; private set; }

    public double Speed { get; private set; }

    /// <summary>The simulated time the drive has been drawn up to.</summary>
    public double Time { get; set; }

    /// <summary>The simulated time it started.</summary>
    public double Since { get; private init; }

    /// <summary>Where it stops, or null while it is catching up with the simulation.</summary>
    public double? Stop { get; private set; }

    /// <summary>The place beside the road it stops at.</summary>
    public Position Park { get; private set; }

    /// <summary>The way it faces once stopped.</summary>
    public (double X, double Y) Facing { get; private set; }

    /// <summary>The node it stops at, if it is stopping.</summary>
    public int Node { get; private set; }

    public bool RemoveAfter { get; set; }

    /// <summary>When it was to set off from beside the road, facing along it; null for any other drive.</summary>
    public double? BesideSince { get; private init; }

    /// <summary>Whether it stops by turning round at a dead end, so faces the other way on the way there.</summary>
    public bool TurnsRound { get; private init; }

    /// <summary>The simulation's place, along the path, at the start and end of the step being drawn.</summary>
    public (double From, double To, double FromTime, double ToTime) Target { get; set; }

    /// <summary>The simulation's place at the end of that step.</summary>
    public (Leg Leg, double Distance) Simulated { get; set; }

    public bool Finished => Stop is { } stop && Distance >= stop - 0.02;

    /// <summary>Whether it has left the pull-out curve.</summary>
    public bool OnLane => Distance >= _curveLengths[^1];

    /// <summary>The path distance of a distance along the lane track.</summary>
    public double FromTrack(double along) => _curveLengths[^1] + along - _joinAt;

    public double ToTrack(double distance) => _joinAt + distance - _curveLengths[^1];

    public void Extend(IReadOnlyList<Leg> legs, LaneTrack track)
    {
        Legs = legs;
        Track = track;
    }

    /// <summary>
    /// Pulls out from a place beside the road, joining the lane <paramref name="joinAt"/> metres along the track.
    /// </summary>
    public static AgentDrive PullOutBeside(
        IReadOnlyList<Leg> legs, LaneTrack track, Position from, double along, bool sharp, double time)
    {
        // Along the verge past where others queue for the node, then over into the lane. At a dead end, one with
        // others standing ahead of it moves over at once, to be clear of the next.
        double mergeFrom = Math.Max(along, MergeFrom);
        double mergeOver = sharp ? SharpMergeOver : MergeOver;
        double joinAt = mergeFrom + mergeOver;
        var drive = new AgentDrive(legs, track) { _joinAt = joinAt, Time = time, BesideSince = time };
        Position start = track.At(along);
        int pieces = (int)Math.Ceiling(joinAt - along);
        drive._curve = new Position[pieces + 1];
        for (int k = 0; k <= pieces; k++)
        {
            double d = along + ((joinAt - along) * k / pieces);
            double left = 1 - Smooth((d - mergeFrom) / mergeOver);
            Position lane = track.At(d);
            drive._curve[k] = new Position(
                lane.X + ((from.X - start.X) * left), lane.Y + ((from.Y - start.Y) * left), lane.Z + ((from.Z - start.Z) * left));
        }

        drive.Measure();
        return drive;
    }

    public static AgentDrive PullOut(
        IReadOnlyList<Leg> legs, LaneTrack track, Position from, (double X, double Y) facing, double joinAt, double time)
    {
        var drive = new AgentDrive(legs, track) { _joinAt = joinAt, Time = time };
        Position end = track.At(joinAt), before = track.At(joinAt - 0.5);
        double tx = end.X - before.X, ty = end.Y - before.Y;
        double size = Math.Max(1e-9, Math.Sqrt((tx * tx) + (ty * ty)));
        (tx, ty) = (tx / size, ty / size);
        double chord = Math.Sqrt(((end.X - from.X) * (end.X - from.X)) + ((end.Y - from.Y) * (end.Y - from.Y)));

        // A curve that has to turn round needs room to do it in.
        double handle = (facing.X * tx) + (facing.Y * ty) > 0.7 ? chord / 3 : Math.Max(chord / 2, 6);
        var p1 = new Position(from.X + (facing.X * handle), from.Y + (facing.Y * handle), from.Z);
        var p2 = new Position(end.X - (tx * handle), end.Y - (ty * handle), end.Z);
        drive._curve = new Position[CurvePieces + 1];
        for (int k = 0; k <= CurvePieces; k++)
        {
            drive._curve[k] = Bezier(from, p1, p2, end, (double)k / CurvePieces);
        }

        drive.Measure();
        return drive;
    }

    private void Measure()
    {
        _curveLengths = new double[_curve.Length];
        for (int k = 1; k < _curve.Length; k++)
        {
            double dx = _curve[k].X - _curve[k - 1].X, dy = _curve[k].Y - _curve[k - 1].Y;
            _curveLengths[k] = _curveLengths[k - 1] + Math.Sqrt((dx * dx) + (dy * dy));
        }
    }

    /// <summary>
    /// Drives on from where it is, <paramref name="along"/> the track at the speed it has, to stop at
    /// <paramref name="park"/>, which is beside the track at <paramref name="stopAlong"/>.
    /// </summary>
    public static AgentDrive PullOver(
        IReadOnlyList<Leg> legs, LaneTrack track, Position from, double along, double stopAlong, double speed,
        Position park, (double X, double Y) facing, int node, double moveOver, double time)
    {
        Position lane = track.At(along), end = track.At(stopAlong);
        double stop = Math.Max(stopAlong, along);
        return new AgentDrive(legs, track)
        {
            Distance = along,
            _startedAt = along,
            Speed = speed,
            Stop = stop,
            Park = park,
            Facing = facing,
            Node = node,
            Time = time,
            Since = time,
            _moveOver = Math.Min(PullOverMetres, moveOver),
            _shift = new Position(from.X - lane.X, from.Y - lane.Y, from.Z - lane.Z),
            _shiftOver = Math.Max(6, Math.Sqrt(((from.X - lane.X) * (from.X - lane.X)) + ((from.Y - lane.Y) * (from.Y - lane.Y))) * 4),
        };
    }

    /// <summary>
    /// Drives to a dead end, <paramref name="nodeAt"/> along the track, turns round there and drives back to a
    /// stand at <paramref name="park"/>, on the verge <paramref name="parkAt"/> metres from the end.
    /// <paramref name="back"/> is the lane it comes back along, by distance from the end.
    /// </summary>
    public static AgentDrive TurnRound(
        IReadOnlyList<Leg> legs, LaneTrack track, Position from, (double X, double Y) heading, double along,
        double nodeAt, Func<double, Position> back, Position park, (double X, double Y) facing, double parkAt,
        int node, double speed, double time)
    {
        var points = new List<Position> { from };

        // Up the lane to where the turn starts, taking out any way it was off the lane.
        double reach = ShortOfEnd + (0.75 * TurnReach);
        double turnAt = Math.Max(along, nodeAt - reach);
        Position lane = track.At(along);
        int pieces = (int)Math.Ceiling(turnAt - along);
        for (int k = 1; k <= pieces; k++)
        {
            double d = along + ((turnAt - along) * k / pieces);
            double left = 1 - Smooth((d - along) / 6);
            Position p = track.At(d);
            points.Add(new Position(p.X + ((from.X - lane.X) * left), p.Y + ((from.Y - lane.Y) * left), p.Z));
        }

        // Round to the way back: straight into the first spot, or into the lane and along it to a further one.
        bool first = parkAt < reach + PullOverMetres / 2;
        Position start = points[^1], end = first ? park : back(reach);
        (double X, double Y) into = pieces > 0 ? (-facing.X, -facing.Y) : heading;
        var p1 = new Position(start.X + (into.X * TurnReach), start.Y + (into.Y * TurnReach), start.Z);
        var p2 = new Position(end.X - (facing.X * TurnReach), end.Y - (facing.Y * TurnReach), end.Z);
        for (int k = 1; k <= CurvePieces; k++)
        {
            points.Add(Bezier(start, p1, p2, end, (double)k / CurvePieces));
        }

        if (!first)
        {
            Position beside = back(parkAt);
            double mergeFrom = Math.Max(reach, parkAt - SharpMergeOver);
            int steps = (int)Math.Ceiling(parkAt - reach);
            for (int k = 1; k <= steps; k++)
            {
                double d = reach + ((parkAt - reach) * k / steps);
                double weight = Smooth((d - mergeFrom) / Math.Max(1, parkAt - mergeFrom));
                Position p = back(d);
                points.Add(new Position(
                    p.X + ((park.X - beside.X) * weight), p.Y + ((park.Y - beside.Y) * weight),
                    p.Z + ((park.Z - beside.Z) * weight)));
            }
        }

        var drive = new AgentDrive(legs, track)
        {
            _joinAt = nodeAt,
            _curve = [.. points],
            Speed = speed,
            Park = park,
            Facing = facing,
            Node = node,
            Time = time,
            Since = time,
            TurnsRound = true,
        };
        drive.Measure();
        drive.Stop = drive._curveLengths[^1];
        return drive;
    }

    private static Position Bezier(Position p0, Position p1, Position p2, Position p3, double u)
    {
        double v = 1 - u, a = v * v * v, b = 3 * v * v * u, c = 3 * v * u * u, d = u * u * u;
        return new Position(
            (a * p0.X) + (b * p1.X) + (c * p2.X) + (d * p3.X),
            (a * p0.Y) + (b * p1.Y) + (c * p2.Y) + (d * p3.Y),
            p0.Z + ((p3.Z - p0.Z) * u));
    }

    /// <summary>
    /// Drives on for some simulated seconds, and returns how far that was: no more than
    /// <paramref name="room"/>, which is what there is up to a vehicle in the way.
    /// </summary>
    public double Advance(double seconds, double time, double room)
    {
        double before = Distance;
        if (Stop is { } stop)
        {
            double left = Math.Max(0, stop - Distance);
            // On at the speed it turns off the road at, braking to that if need be, and to a stand in its spot.
            double rolling = Speed > TurnOffSpeed
                ? Math.Max(TurnOffSpeed, Speed - (Braking * seconds))
                : Math.Min(TurnOffSpeed, Speed + (PickUp * seconds));
            double stopping = Math.Max(CreepSpeed, Math.Sqrt(2 * ParkingBraking * left));
            double wanted = Math.Min(Math.Min(rolling, stopping), Following(room));
            Speed = Math.Max(wanted, Speed - (HardestBraking * seconds));
            double reached = Math.Min(stop, Distance + Math.Min(Speed * seconds, room));
            Speed = seconds > 0 ? Math.Min(Speed, (reached - Distance) / seconds) : Speed;
            Distance = reached;
        }
        else
        {
            var (from, to, fromTime, toTime) = Target;
            double share = toTime > fromTime ? Math.Clamp((time - fromTime) / (toTime - fromTime), 0, 1) : 1;
            double target = from + ((to - from) * share);
            double pace = toTime > fromTime ? Math.Max(0, to - from) / (toTime - fromTime) : 0;
            double wanted = Math.Min(pace + Math.Min(CatchUpSpeed, Math.Sqrt(2 * Math.Max(0, target - Distance))), Following(room));
            Speed = Math.Clamp(wanted, Math.Max(0, Speed - (EaseOff * seconds)), Speed + (PickUp * seconds));
            double reached = Math.Max(Distance, Math.Min(target, Distance + Math.Min(Speed * seconds, room)));
            // One that set off from a spot ahead of where the simulation has it doesn't stand waiting to be passed:
            // it moves off slower than that, and is caught up with.
            double ahead = Distance - target;
            if (ahead > 0 && pace > 0)
            {
                reached = Distance + Math.Min(pace * Math.Max(0, 1 - (ahead / LeadMetres)) * seconds, room);
            }

            Speed = seconds > 0 ? (reached - Distance) / seconds : Speed;
            Distance = reached;
        }

        return Distance - before;
    }

    // The speed to close up on a vehicle in the way at, so as not to stop behind it all at once.
    private static double Following(double room) => CloseUpSpeed + Math.Sqrt(2 * Braking * room);

    /// <summary>Where the front is at a path distance, and how far it has pulled over to park.</summary>
    public (Position Front, double Parking) At(double distance)
    {
        double curve = _curveLengths[^1];
        if (distance < curve || TurnsRound)
        {
            int i = Array.BinarySearch(_curveLengths, distance);
            i = Math.Clamp(i < 0 ? ~i - 1 : i, 0, _curve.Length - 2);
            double piece = _curveLengths[i + 1] - _curveLengths[i];
            double t = piece > 0 ? Math.Clamp((distance - _curveLengths[i]) / piece, 0, 1) : 0;

            // Turning round, its rear is brought into line over the last few metres.
            return (PolylinePath.Lerp(_curve[i], _curve[i + 1], t), TurnsRound ? Smooth(distance - curve + 2) : 0);
        }

        Position point = Track.At(ToTrack(distance));
        if (Stop is not { } stop)
        {
            return (point, 0);
        }

        double left = 1 - Smooth((distance - _startedAt) / _shiftOver);
        point = new Position(point.X + (_shift.X * left), point.Y + (_shift.Y * left), point.Z + (_shift.Z * left));

        // Only at the very end, once past anything already parked short of its spot.
        double over = Math.Max(1, Math.Min(_moveOver, stop - _startedAt));
        double weight = Smooth((distance - (stop - over)) / over);
        Position end = Track.At(ToTrack(stop));
        return (
            new Position(
                point.X + ((Park.X - end.X) * weight),
                point.Y + ((Park.Y - end.Y) * weight),
                point.Z + ((Park.Z - end.Z) * weight)),
            weight);
    }

    internal static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }
}
