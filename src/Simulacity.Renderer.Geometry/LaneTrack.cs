using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The lane along a run of legs, with the corners between them smoothed, looked up by the simulation's
/// distance from the start of the first leg.
/// </summary>
/// <remarks>
/// A turn starts <see cref="TurnBefore"/> metres before the node, where a vehicle waits at a red light. The
/// difference in length between the drawn curve and the simulation's two straight legs is spread from
/// <see cref="Spread"/> metres before the node to as far after it. The speed along it is continuous at both
/// ends: it dips a little inside a tight turn rather than stepping.
/// </remarks>
public sealed class LaneTrack
{
    /// <summary>How far before a node a turn starts, in metres (the simulation's junction radius).</summary>
    public const double TurnBefore = 4;

    /// <summary>
    /// How far either side of a node the drawn distance may differ from the simulation's, in metres, on legs
    /// long enough.
    /// </summary>
    public const double Spread = 16;

    private const int CurvePieces = 16;

    private sealed record Corner(double Start, double Span, Position[] Points, double[] Lengths);

    private readonly LaneNetwork _network;
    private readonly IReadOnlyList<Leg> _legs;
    private readonly double[] _starts;
    private readonly double _offset;
    private readonly Corner[] _corners;

    public LaneTrack(LaneNetwork network, IReadOnlyList<Leg> legs, double offset)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
        ArgumentNullException.ThrowIfNull(legs);
        _legs = legs;
        _offset = offset;
        _starts = new double[legs.Count];
        for (int i = 1; i < legs.Count; i++)
        {
            _starts[i] = _starts[i - 1] + network.Length(legs[i - 1]);
        }

        _corners = [.. Enumerable.Range(1, Math.Max(0, legs.Count - 1)).Select(MakeCorner)];
    }

    /// <summary>The point at a distance from the start of the first leg. Distances off the ends carry straight on.</summary>
    public Position At(double distance)
    {
        foreach (Corner corner in _corners)
        {
            if (distance > corner.Start && distance < corner.Start + corner.Span)
            {
                return OnCorner(corner, distance);
            }
        }

        int leg = _legs.Count - 1;
        while (leg > 0 && distance < _starts[leg])
        {
            leg--;
        }

        return _network.LanePoint(_legs[leg], distance - _starts[leg], _offset);
    }

    private Corner MakeCorner(int i)
    {
        Leg into = _legs[i - 1], onto = _legs[i];
        double inLength = _network.Length(into), outLength = _network.Length(onto);
        double before = Math.Min(TurnBefore, inLength / 2);
        double curveAfter = Math.Min(TurnBefore, outLength / 2);
        double after = Math.Max(curveAfter, Math.Min(Spread, outLength / 2));

        // Going straight on there is nothing to make up, so the spread only matters in a turn.
        double lead = Math.Max(before, Math.Min(Spread, inLength / 2));
        Position p0 = _network.LanePoint(into, inLength - before, _offset);
        Position p3 = _network.LanePoint(onto, curveAfter, _offset);
        (double X, double Y) t0 = Tangent(into, inLength - before);
        (double X, double Y) t3 = Tangent(onto, curveAfter);
        double turn = Math.Abs(Math.Atan2((t0.X * t3.Y) - (t0.Y * t3.X), (t0.X * t3.X) + (t0.Y * t3.Y)));
        double chord = Math.Sqrt(((p3.X - p0.X) * (p3.X - p0.X)) + ((p3.Y - p0.Y) * (p3.Y - p0.Y)));
        double handle = turn < 1e-3 ? chord / 3 : chord * 2 / 3 * Math.Tan(turn / 4) / Math.Sin(turn / 2);
        var p1 = new Position(p0.X + (t0.X * handle), p0.Y + (t0.Y * handle), p0.Z);
        var p2 = new Position(p3.X - (t3.X * handle), p3.Y - (t3.Y * handle), p3.Z);

        var points = new List<Position>();
        int leading = (int)Math.Ceiling(lead - before);
        for (int k = 0; k < leading; k++)
        {
            points.Add(_network.LanePoint(into, inLength - lead + ((lead - before) * k / leading), _offset));
        }

        for (int k = 0; k <= CurvePieces; k++)
        {
            double u = (double)k / CurvePieces, v = 1 - u;
            double a = v * v * v, b = 3 * v * v * u, c = 3 * v * u * u, d = u * u * u;
            points.Add(new Position(
                (a * p0.X) + (b * p1.X) + (c * p2.X) + (d * p3.X),
                (a * p0.Y) + (b * p1.Y) + (c * p2.Y) + (d * p3.Y),
                p0.Z + ((p3.Z - p0.Z) * u)));
        }

        int straight = (int)Math.Ceiling(after - curveAfter);
        for (int k = 1; k <= straight; k++)
        {
            points.Add(_network.LanePoint(onto, curveAfter + ((after - curveAfter) * k / straight), _offset));
        }

        var lengths = new double[points.Count];
        for (int k = 1; k < points.Count; k++)
        {
            double dx = points[k].X - points[k - 1].X, dy = points[k].Y - points[k - 1].Y;
            lengths[k] = lengths[k - 1] + Math.Sqrt((dx * dx) + (dy * dy));
        }

        return new Corner(_starts[i] - lead, lead + after, [.. points], lengths);
    }

    private (double X, double Y) Tangent(Leg leg, double distance)
    {
        double step = Math.Min(0.5, _network.Length(leg) / 4);
        Position a = _network.LanePoint(leg, distance - step, 0), b = _network.LanePoint(leg, distance + step, 0);
        double length = Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
        return length > 0 ? ((b.X - a.X) / length, (b.Y - a.Y) / length) : (1, 0);
    }

    private static Position OnCorner(Corner corner, double distance)
    {
        double total = corner.Lengths[^1];
        double x = (distance - corner.Start) / corner.Span;
        double ratio = total / corner.Span;

        // The speed along the curve is 1 + 6 (ratio - 1) x (1 - x): equal to the simulation's at both ends.
        double share = ratio > 0.4 ? (x + ((ratio - 1) * x * x * (3 - (2 * x)))) / ratio : x;
        double at = Math.Clamp(share, 0, 1) * total;
        int i = Array.BinarySearch(corner.Lengths, at);
        i = Math.Clamp(i < 0 ? ~i - 1 : i, 0, corner.Points.Length - 2);
        double piece = corner.Lengths[i + 1] - corner.Lengths[i];
        return PolylinePath.Lerp(corner.Points[i], corner.Points[i + 1], piece > 0 ? (at - corner.Lengths[i]) / piece : 0);
    }
}
