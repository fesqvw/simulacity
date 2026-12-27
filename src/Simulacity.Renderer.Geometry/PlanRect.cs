namespace Simulacity.Renderer.Geometry;

/// <summary>A rectangle in plan, in simulation coordinates, with its sides east-west and north-south.</summary>
public readonly record struct PlanRect(double West, double South, double East, double North)
{
    public double Width => East - West;

    public double Depth => North - South;

    /// <summary>The distance from a point to the rectangle; zero inside it.</summary>
    public double DistanceTo(double x, double y)
    {
        double dx = Math.Max(Math.Max(West - x, x - East), 0);
        double dy = Math.Max(Math.Max(South - y, y - North), 0);
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
