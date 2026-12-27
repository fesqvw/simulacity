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
    // The simulation's speed for turning off the road, which a vehicle rolls to its spot at.
    private const double TurnOffSpeed = 3;
    private const double ParkingBraking = 2.5;
    private const double PullOverMetres = 10;
    private const int CurvePieces = 24;

    // Where one lined up behind the node it starts at moves over into the lane: from here, over this far.
    private const double MergeFrom = -5;
    private const double MergeOver = 9;

    private Position[] _curve = [];
    private double[] _curveLengths = [0];
    private double _joinAt;
    private Position _shift;
    private double _shiftOver, _startedAt;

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

    /// <summary>Where it stops, or null while it is catching up with the simulation.</summary>
    public double? Stop { get; private set; }

    /// <summary>The place beside the road it stops at.</summary>
    public Position Park { get; private set; }

    /// <summary>The way it faces once stopped.</summary>
    public (double X, double Y) Facing { get; private set; }

    /// <summary>The node it stops at, if it is stopping.</summary>
    public int Node { get; private set; }

    public bool RemoveAfter { get; set; }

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
        IReadOnlyList<Leg> legs, LaneTrack track, Position from, double along, double time)
    {
        // Along the verge past where others queue for the node, then over into the lane.
        double joinAt = MergeFrom + MergeOver;
        var drive = new AgentDrive(legs, track) { _joinAt = joinAt, Time = time };
        Position start = track.At(along);
        int pieces = (int)Math.Ceiling(joinAt - along);
        drive._curve = new Position[pieces + 1];
        for (int k = 0; k <= pieces; k++)
        {
            double d = along + ((joinAt - along) * k / pieces);
            double left = 1 - Smooth((d - MergeFrom) / MergeOver);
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
            double u = (double)k / CurvePieces, v = 1 - u;
            double a = v * v * v, b = 3 * v * v * u, c = 3 * v * u * u, d = u * u * u;
            drive._curve[k] = new Position(
                (a * from.X) + (b * p1.X) + (c * p2.X) + (d * end.X),
                (a * from.Y) + (b * p1.Y) + (c * p2.Y) + (d * end.Y),
                from.Z + ((end.Z - from.Z) * u));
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
        Position park, (double X, double Y) facing, int node, double time)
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
            _shift = new Position(from.X - lane.X, from.Y - lane.Y, from.Z - lane.Z),
            _shiftOver = Math.Max(6, Math.Sqrt(((from.X - lane.X) * (from.X - lane.X)) + ((from.Y - lane.Y) * (from.Y - lane.Y))) * 4),
        };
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
        if (distance < curve)
        {
            int i = Array.BinarySearch(_curveLengths, distance);
            i = Math.Clamp(i < 0 ? ~i - 1 : i, 0, _curve.Length - 2);
            double piece = _curveLengths[i + 1] - _curveLengths[i];
            return (PolylinePath.Lerp(_curve[i], _curve[i + 1], piece > 0 ? (distance - _curveLengths[i]) / piece : 0), 0);
        }

        Position point = Track.At(ToTrack(distance));
        if (Stop is not { } stop)
        {
            return (point, 0);
        }

        double left = 1 - Smooth((distance - _startedAt) / _shiftOver);
        point = new Position(point.X + (_shift.X * left), point.Y + (_shift.Y * left), point.Z + (_shift.Z * left));

        // Only at the very end, once past anything already parked short of its spot.
        double over = Math.Max(1, Math.Min(PullOverMetres, stop - _startedAt));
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
