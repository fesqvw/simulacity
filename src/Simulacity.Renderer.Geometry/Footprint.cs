using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>The ground a drawn vehicle covers: a rectangle behind its front bumper, facing from its back point.</summary>
internal readonly record struct Footprint(double X, double Y, double Z, double AlongX, double AlongY, double HalfLength)
{
    /// <summary>As the car model is drawn, in metres.</summary>
    public const double Width = AgentModels.VehicleWidth;

    // Road surfaces this far apart in height are one over the other, as at a bridge.
    private const double Apart = 2;

    public static Footprint Of(Position front, Position back, double length)
    {
        double x = front.X - back.X, y = front.Y - back.Y, size = Math.Sqrt((x * x) + (y * y));
        (x, y) = size > 1e-9 ? (x / size, y / size) : (1, 0);
        return new Footprint(front.X - (x * length / 2), front.Y - (y * length / 2), front.Z, x, y, length / 2);
    }

    /// <summary>How deep two overlap, in metres, or zero if they are apart.</summary>
    public double Overlap(in Footprint other)
    {
        double dx = other.X - X, dy = other.Y - Y, reach = HalfLength + other.HalfLength + Width;
        if ((dx * dx) + (dy * dy) > reach * reach || Math.Abs(other.Z - Z) > Apart)
        {
            return 0;
        }

        // The separating axis test, over both rectangles' sides.
        double depth = Depth(AlongX, AlongY, this, other, dx, dy);
        depth = Math.Min(depth, Depth(-AlongY, AlongX, this, other, dx, dy));
        depth = Math.Min(depth, Depth(other.AlongX, other.AlongY, this, other, dx, dy));
        depth = Math.Min(depth, Depth(-other.AlongY, other.AlongX, this, other, dx, dy));
        return Math.Max(0, depth);
    }

    private static double Depth(double x, double y, in Footprint a, in Footprint b, double dx, double dy) =>
        a.Extent(x, y) + b.Extent(x, y) - Math.Abs((dx * x) + (dy * y));

    // Half of how far it reaches along a direction.
    private double Extent(double x, double y) =>
        (HalfLength * Math.Abs((AlongX * x) + (AlongY * y))) + (Width / 2 * Math.Abs((AlongX * y) - (AlongY * x)));
}
