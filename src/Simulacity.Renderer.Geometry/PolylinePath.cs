using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A point a distance along a path, and the direction there as a simulation heading.</summary>
public readonly record struct PathSample(Position Position, double Heading);

/// <summary>
/// A road polyline measured by distance in 3D, the way the simulation measures it, so an agent's
/// <see cref="RoadLocationSnapshot.Distance"/> can be looked up on it.
/// </summary>
public sealed class PolylinePath
{
    private readonly IReadOnlyList<Position> _points;
    private readonly double[] _distances;

    public PolylinePath(IReadOnlyList<Position> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
        {
            throw new ArgumentException("A path needs at least one point.", nameof(points));
        }

        _points = points;
        _distances = new double[points.Count];
        for (int i = 1; i < points.Count; i++)
        {
            _distances[i] = _distances[i - 1] + Distance(points[i - 1], points[i]);
        }
    }

    public IReadOnlyList<Position> Points => _points;

    public double Length => _distances[^1];

    /// <summary>The point a distance from the start, or from the end going backwards. The distance is clamped.</summary>
    public PathSample At(double distance, bool reverse = false)
    {
        double from = Math.Clamp(reverse ? Length - distance : distance, 0, Length);
        int i = Array.BinarySearch(_distances, from);
        i = i < 0 ? ~i - 1 : i;
        i = Math.Clamp(i, 0, Math.Max(_points.Count - 2, 0));
        if (_points.Count == 1)
        {
            return new PathSample(_points[0], 0);
        }

        Position a = _points[i], b = _points[i + 1];
        double length = _distances[i + 1] - _distances[i];
        double t = length > 0 ? Math.Clamp((from - _distances[i]) / length, 0, 1) : 0;
        double heading = Math.Atan2(b.Y - a.Y, b.X - a.X);
        if (reverse)
        {
            heading = Math.Atan2(a.Y - b.Y, a.X - b.X);
        }

        return new PathSample(Lerp(a, b, t), heading);
    }

    /// <summary>The points from one distance to another, with those distances as its ends.</summary>
    public IReadOnlyList<Position> Slice(double from, double to)
    {
        from = Math.Clamp(from, 0, Length);
        to = Math.Clamp(to, from, Length);
        var result = new List<Position> { At(from).Position };
        for (int i = 0; i < _points.Count; i++)
        {
            if (_distances[i] > from && _distances[i] < to)
            {
                result.Add(_points[i]);
            }
        }

        result.Add(At(to).Position);
        return result;
    }

    /// <summary>The same path with extra points, so no piece is longer than <paramref name="spacing"/> metres.</summary>
    public IReadOnlyList<Position> Resample(double spacing)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spacing);
        var result = new List<Position> { _points[0] };
        for (int i = 1; i < _points.Count; i++)
        {
            int pieces = Math.Max(1, (int)Math.Ceiling((_distances[i] - _distances[i - 1]) / spacing));
            for (int k = 1; k <= pieces; k++)
            {
                result.Add(Lerp(_points[i - 1], _points[i], (double)k / pieces));
            }
        }

        return result;
    }

    public static Position Lerp(Position a, Position b, double t) =>
        new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), a.Z + ((b.Z - a.Z) * t));

    private static double Distance(Position a, Position b) =>
        Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)) + ((b.Z - a.Z) * (b.Z - a.Z)));
}
