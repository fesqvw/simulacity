using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The way a vehicle on the road lies along its lanes and round the turns between them, from one snapshot
/// (decision 0070): from where it came by, through where it is, to where it goes next.
/// </summary>
public sealed class VehiclePath
{
    // The least of its length a vehicle is drawn, where the way drawn is shorter than the road it stands for.
    internal const double Shortest = 0.93;

    // How finely the way behind the front is measured out, in metres.
    private const double Step = 0.5;

    private readonly LaneTrack _track;
    private readonly double _front;

    // Points measured back from the front, and how far each is behind it along the way drawn.
    private readonly List<(double Behind, Position Point)> _points;

    private VehiclePath(LaneTrack track, double front)
    {
        _track = track;
        _front = front;
        _points = [(0, track.At(front))];
    }

    /// <summary>
    /// The way of a vehicle where a snapshot has it, or null if the network doesn't know its road. The roads it came
    /// by and goes on to are used where they join on to the one it is on.
    /// </summary>
    public static VehiclePath? Of(LaneNetwork network, RoadLocationSnapshot road)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(road);

        var on = new Leg(road.Segment, road.Forward);
        if (!network.Contains(on))
        {
            return null;
        }

        var legs = new List<Leg>();
        var offsets = new List<double>();
        double front = road.Distance;
        if (road.Previous is { } previous && new Leg(previous.Segment, previous.Forward) is var before
            && network.Contains(before) && network.To(before) == network.From(on))
        {
            Add(before, previous.Lane);
            front += network.Length(before);
        }

        Add(on, road.Lane);
        if (road.Next is { } next && new Leg(next.Segment, next.Forward) is var after
            && network.Contains(after) && network.From(after) == network.To(on))
        {
            Add(after, next.Lane);
        }

        return new VehiclePath(new LaneTrack(network, legs, offsets), front);

        void Add(Leg leg, int lane)
        {
            legs.Add(leg);
            offsets.Add(RoadDimensions.LaneCentre(Math.Clamp(lane, 0, network.Lanes(leg) - 1)));
        }
    }

    /// <summary>
    /// The point of a vehicle so many of the simulation's metres behind its front, and the way it faces there. Where
    /// the way drawn is shorter than the road, as round a right turn, the vehicle is drawn shorter with it, though
    /// only a little (decision 0071).
    /// </summary>
    public PathSample Behind(double metres)
    {
        metres = Math.Max(0, metres);

        // The point the simulation's distance behind the front, as the lane track has it, so that the front of one
        // following and the back of the one ahead are as far apart as the simulation has them, shortened as the way
        // drawn is. Where the way drawn is longer than the road, it is measured along the way drawn instead.
        int whole = (int)(metres / Step);
        Extend(() => _points.Count <= whole + 1);
        whole = Math.Min(whole, _points.Count - 2);
        double part = (metres / Step) - whole;
        double along = _points[whole].Behind + ((_points[whole + 1].Behind - _points[whole].Behind) * part);
        double drawn = Math.Clamp(along, metres * Shortest, metres);
        Extend(() => _points[^1].Behind < drawn + Step);

        int i = 1;
        while (i < _points.Count - 1 && _points[i].Behind < drawn)
        {
            i++;
        }

        (double from, Position a) = _points[i - 1];
        (double to, Position b) = _points[i];
        double t = to > from ? Math.Clamp((drawn - from) / (to - from), 0, 1) : 0;
        return new PathSample(PolylinePath.Lerp(a, b, t), Math.Atan2(a.Y - b.Y, a.X - b.X));
    }

    // Measures points back from the front while more are wanted.
    private void Extend(Func<bool> wanted)
    {
        while (wanted() && _points.Count <= 4000) // Or a way that doesn't get any longer.
        {
            Position point = _track.At(_front - (_points.Count * Step));
            double gap = Math.Sqrt(Square(point.X - _points[^1].Point.X) + Square(point.Y - _points[^1].Point.Y));
            _points.Add((_points[^1].Behind + gap, point));
        }

        static double Square(double x) => x * x;
    }
}
