namespace Simulacity.Core.Geometry;

/// <summary>A point on a polyline and the direction of travel there.</summary>
/// <param name="Position">The point, in world coordinates.</param>
/// <param name="Heading">
/// The direction of the polyline in plan at that point, in radians, measured counter-clockwise from
/// east (+x), in the range (-π, π]. So 0 is east, π/2 is north and π is west.
/// </param>
public readonly record struct PolylineSample(Point3 Position, double Heading);

/// <summary>Helpers for polylines: chains of straight lines through a list of points.</summary>
public static class Polyline
{
    /// <summary>
    /// Plan lengths at or below this, in metres, count as no direction at all, for example a vertical
    /// piece of a ramp.
    /// </summary>
    private const double PlanEpsilon = 1e-9;

    /// <summary>The total length of the polyline, in metres. Zero for fewer than two points.</summary>
    public static double Length(IReadOnlyList<Point3> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        double length = 0;
        for (int i = 1; i < points.Count; i++)
        {
            length += points[i - 1].DistanceTo(points[i]);
        }

        return length;
    }

    /// <summary>
    /// The point a distance along the polyline, measured in 3D from its first point (the same way
    /// <see cref="Length"/> is). A distance below 0 gives the first point and one above the length
    /// gives the last.
    /// </summary>
    /// <exception cref="ArgumentException">The polyline has no points, or the distance isn't a number.</exception>
    public static Point3 PointAt(IReadOnlyList<Point3> points, double distance) => SampleAt(points, distance).Position;

    /// <summary>
    /// The direction of the polyline in plan a distance along it (see <see cref="PolylineSample.Heading"/>).
    /// </summary>
    /// <exception cref="ArgumentException">The polyline has no points, or the distance isn't a number.</exception>
    public static double HeadingAt(IReadOnlyList<Point3> points, double distance) => SampleAt(points, distance).Heading;

    /// <summary>
    /// The point and the heading a distance along the polyline. Where the distance is exactly at a
    /// point between two pieces, the heading is that of the piece that starts there; at the very end
    /// it is that of the last piece. Pieces with no length in plan take the heading of the nearest
    /// piece before them, or else after them. A polyline with no direction at all has heading 0.
    /// </summary>
    /// <param name="points">The polyline's points, in order.</param>
    /// <param name="distance">The distance from the first point, in metres. Clamped to the polyline.</param>
    /// <param name="reverse">Walk the polyline from its last point to its first instead.</param>
    /// <exception cref="ArgumentException">The polyline has no points, or the distance isn't a number.</exception>
    public static PolylineSample SampleAt(IReadOnlyList<Point3> points, double distance, bool reverse = false)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
        {
            throw new ArgumentException("A polyline needs at least one point.", nameof(points));
        }

        if (double.IsNaN(distance))
        {
            throw new ArgumentException("The distance must be a number.", nameof(distance));
        }

        int count = points.Count;
        Point3 At(int i) => reverse ? points[count - 1 - i] : points[i];

        distance = Math.Max(distance, 0);
        double travelled = 0;
        int lastPiece = -1;
        for (int i = 1; i < count; i++)
        {
            double length = At(i - 1).DistanceTo(At(i));
            if (length <= 0)
            {
                continue;
            }

            lastPiece = i - 1;
            if (distance < travelled + length)
            {
                double t = (distance - travelled) / length;
                return new PolylineSample(Lerp(At(i - 1), At(i), t), PieceHeading(At, count, i - 1));
            }

            travelled += length;
        }

        // At or beyond the end (or a single point, or no piece with any length).
        return new PolylineSample(At(count - 1), lastPiece < 0 ? 0 : PieceHeading(At, count, lastPiece));
    }

    private static double PieceHeading(Func<int, Point3> at, int count, int piece)
    {
        for (int i = piece; i >= 0; i--)
        {
            if (TryHeading(at(i), at(i + 1), out double heading))
            {
                return heading;
            }
        }

        for (int i = piece + 1; i < count - 1; i++)
        {
            if (TryHeading(at(i), at(i + 1), out double heading))
            {
                return heading;
            }
        }

        return 0;
    }

    private static bool TryHeading(Point3 from, Point3 to, out double heading)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        if (Math.Sqrt((dx * dx) + (dy * dy)) <= PlanEpsilon)
        {
            heading = 0;
            return false;
        }

        heading = Math.Atan2(dy, dx);
        return true;
    }

    private static Point3 Lerp(Point3 a, Point3 b, double t) =>
        new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), a.Z + ((b.Z - a.Z) * t));

    /// <summary>
    /// The point of a polyline nearest to a position (in 3D): how far along the polyline it is, and the
    /// square of the distance between the two. The earliest wins a tie.
    /// </summary>
    internal static (double Along, double DistanceSquared) Nearest(IReadOnlyList<Point3> polyline, Point3 position, bool reverse)
    {
        (double Along, double DistanceSquared) best = (0, double.PositiveInfinity);
        double along = 0;
        for (int i = 1; i < polyline.Count; i++)
        {
            Point3 a = polyline[reverse ? polyline.Count - i : i - 1];
            Point3 b = polyline[reverse ? polyline.Count - i - 1 : i];
            double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            double squared = (dx * dx) + (dy * dy) + (dz * dz);
            double t = squared > 0
                ? Math.Clamp((((position.X - a.X) * dx) + ((position.Y - a.Y) * dy) + ((position.Z - a.Z) * dz)) / squared, 0, 1)
                : 0;
            double ox = a.X + (dx * t) - position.X, oy = a.Y + (dy * t) - position.Y, oz = a.Z + (dz * t) - position.Z;
            double off = (ox * ox) + (oy * oy) + (oz * oz);
            double length = Math.Sqrt(squared);
            if (off < best.DistanceSquared)
            {
                best = (along + (length * t), off);
            }

            along += length;
        }

        return best;
    }
}
