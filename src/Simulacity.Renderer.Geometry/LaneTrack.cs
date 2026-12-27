using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The lane along a run of legs, with the corners between them smoothed, looked up by the simulation's
/// distance from the start of the first leg.
/// </summary>
/// <remarks>
/// A turn starts <see cref="TurnBefore"/> metres before the node, where a vehicle waits at a red light, or as
/// much further back as a lane far from the middle of the road needs. Up to <see cref="TurnBefore"/> drawn
/// distances are the simulation's, so queues are drawn where they are. The difference in length between the drawn curve and the
/// simulation's two straight legs is made up from there to <see cref="Spread"/> metres past the node. The speed
/// along it is continuous at both ends: it dips a little inside a tight turn rather than stepping.
/// </remarks>
public sealed class LaneTrack
{
    /// <summary>How far before a node a turn starts, in metres (the simulation's junction radius).</summary>
    public const double TurnBefore = 4;

    /// <summary>
    /// How far past a node the drawn distance may differ from the simulation's, in metres, on legs long enough.
    /// </summary>
    public const double Spread = 16;

    private const int CurvePieces = 16;
    private const double LeftTurnFlatness = 0.3;

    // How far past where two lanes meet a turn between them starts and ends.
    private const double TightestTurn = 2;

    // Going straight on into a lane further over, how far past the node the move across takes.
    private const double StraightShift = 12;

    private sealed record Corner(double Start, double Span, double Exact, Position[] Points, double[] Lengths);

    private readonly LaneNetwork _network;
    private readonly IReadOnlyList<Leg> _legs;
    private readonly double[] _starts;
    private readonly double[] _offsets;
    private readonly Corner[] _corners;

    public LaneTrack(LaneNetwork network, IReadOnlyList<Leg> legs, double offset)
        : this(network, legs, [.. Enumerable.Repeat(offset, legs?.Count ?? 0)])
    {
    }

    /// <summary>A track that runs <paramref name="offsets"/> right of the centre line, one for each leg.</summary>
    public LaneTrack(LaneNetwork network, IReadOnlyList<Leg> legs, IReadOnlyList<double> offsets)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentNullException.ThrowIfNull(offsets);
        _legs = legs;
        _offsets = [.. offsets];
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

        int leg = LegIndex(distance);
        return _network.LanePoint(_legs[leg], distance - _starts[leg], _offsets[leg]);
    }

    /// <summary>The leg a distance from the start of the first one is on.</summary>
    public Leg LegAt(double distance) => _legs[LegIndex(distance)];

    private int LegIndex(double distance)
    {
        int leg = _legs.Count - 1;
        while (leg > 0 && distance < _starts[leg])
        {
            leg--;
        }

        return leg;
    }

    private Corner MakeCorner(int i)
    {
        Leg into = _legs[i - 1], onto = _legs[i];
        double inLength = _network.Length(into), outLength = _network.Length(onto);
        double inOffset = _offsets[i - 1], outOffset = _offsets[i];
        (double X, double Y) t0 = Tangent(into, inLength - Math.Min(TurnBefore, inLength / 2));
        (double X, double Y) t3 = Tangent(onto, Math.Min(TurnBefore, outLength / 2));
        double cross = (t0.X * t3.Y) - (t0.Y * t3.X);
        double turn = Math.Abs(Math.Atan2(cross, (t0.X * t3.X) + (t0.Y * t3.Y)));
        double wantedBefore = TurnBefore, wantedAfter = TurnBefore;
        if (Math.Abs(cross) > 0.5)
        {
            // Where the two lanes meet, before the node on the way in and after it on the way out. A turn into or
            // out of a lane far from the middle has to start and end that much further from the node.
            double x = (outOffset * t3.Y) - (inOffset * t0.Y), y = (inOffset * t0.X) - (outOffset * t3.X);
            double meetsIn = -((x * t3.Y) - (y * t3.X)) / cross;
            double meetsOut = -((t0.X * y) - (t0.Y * x)) / cross;
            wantedBefore = Math.Max(TurnBefore, meetsIn + TightestTurn);
            wantedAfter = Math.Max(TurnBefore, meetsOut + TightestTurn);
        }
        else if (Math.Abs(inOffset - outOffset) > 0.1)
        {
            wantedAfter = StraightShift;
        }

        double before = Math.Min(wantedBefore, inLength / 2);
        double curveAfter = Math.Min(wantedAfter, outLength / 2);
        double after = Math.Max(curveAfter, Math.Min(Spread, outLength / 2));

        Position p0 = _network.LanePoint(into, inLength - before, inOffset);
        Position p3 = _network.LanePoint(onto, curveAfter, outOffset);
        t0 = Tangent(into, inLength - before);
        t3 = Tangent(onto, curveAfter);
        double chord = Math.Sqrt(((p3.X - p0.X) * (p3.X - p0.X)) + ((p3.Y - p0.Y) * (p3.Y - p0.Y)));
        double handle = turn < 1e-3 ? chord / 3 : chord * 2 / 3 * Math.Tan(turn / 4) / Math.Sin(turn / 2);
        // Opposite left turns pass each other near side to near side, so a left turn cuts its corner close to the
        // straight line across it rather than bulging into the other's way.
        if (cross > 0.5)
        {
            handle *= LeftTurnFlatness;
        }

        var p1 = new Position(p0.X + (t0.X * handle), p0.Y + (t0.Y * handle), p0.Z);
        var p2 = new Position(p3.X - (t3.X * handle), p3.Y - (t3.Y * handle), p3.Z);

        var points = new List<Position>();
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
            points.Add(_network.LanePoint(onto, curveAfter + ((after - curveAfter) * k / straight), outOffset));
        }

        var lengths = new double[points.Count];
        for (int k = 1; k < points.Count; k++)
        {
            double dx = points[k].X - points[k - 1].X, dy = points[k].Y - points[k - 1].Y;
            lengths[k] = lengths[k - 1] + Math.Sqrt((dx * dx) + (dy * dy));
        }

        return new Corner(
            _starts[i] - before, before + after, Math.Max(0, before - TurnBefore), [.. points], lengths);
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
        double into = distance - corner.Start;
        double at = into;
        if (into > corner.Exact)
        {
            double span = corner.Span - corner.Exact, left = total - corner.Exact;
            double x = (into - corner.Exact) / span;
            double ratio = left / span;

            // The speed along the curve is 1 + 6 (ratio - 1) x (1 - x): equal to the simulation's at both ends.
            double share = ratio > 0.4 ? (x + ((ratio - 1) * x * x * (3 - (2 * x)))) / ratio : x;
            at = corner.Exact + (Math.Clamp(share, 0, 1) * left);
        }

        at = Math.Clamp(at, 0, total);
        int i = Array.BinarySearch(corner.Lengths, at);
        i = Math.Clamp(i < 0 ? ~i - 1 : i, 0, corner.Points.Length - 2);
        double piece = corner.Lengths[i + 1] - corner.Lengths[i];
        return PolylinePath.Lerp(corner.Points[i], corner.Points[i + 1], piece > 0 ? (at - corner.Lengths[i]) / piece : 0);
    }
}
