using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The ground of a snapshot: heights and water, looked up by simulation x and y. Its surface is exactly the
/// one <see cref="TerrainMeshBuilder"/> draws, so things draped on it don't clip (decision 0033).
/// </summary>
/// <remarks>
/// The simulation's ground is bilinear across a cell. A cell whose corners lie in one plane is drawn as two
/// triangles; any other as four, meeting at the middle, which matches the bilinear surface there and along
/// the cell's edges.
/// </remarks>
public sealed class TerrainSurface
{
    private const double PlanarEpsilon = 1e-3;
    private readonly LandSnapshot _land;

    public TerrainSurface(LandSnapshot land, IReadOnlyList<TunnelCut>? cuts = null)
    {
        _land = land ?? throw new ArgumentNullException(nameof(land));
        Cuts = cuts ?? [];
        Lowest = land.CornerElevations.Count == 0 ? 0 : land.CornerElevations.Min();
        Highest = land.CornerElevations.Count == 0 ? 0 : land.CornerElevations.Max();
    }

    public int Width => _land.Width;

    public int Height => _land.Height;

    public double CellSize => _land.CellSize;

    /// <summary>The lowest corner on the map, in metres.</summary>
    public double Lowest { get; }

    /// <summary>The highest corner on the map, in metres.</summary>
    public double Highest { get; }

    /// <summary>Where the ground is taken away in front of tunnel portals.</summary>
    public IReadOnlyList<TunnelCut> Cuts { get; }

    /// <summary>The same land with other cuttings.</summary>
    public TerrainSurface WithCuts(IReadOnlyList<TunnelCut> cuts) => new(_land, cuts);

    public double Corner(int i, int j) => _land.CornerElevations[(j * (Width + 1)) + i];

    public bool IsWater(int x, int y) => _land.Cells[(y * Width) + x] == LandKind.Water;

    /// <summary>Whether a cell's four corners lie in one plane.</summary>
    public bool IsPlanar(int x, int y) =>
        Math.Abs(Corner(x, y) + Corner(x + 1, y + 1) - Corner(x + 1, y) - Corner(x, y + 1)) < PlanarEpsilon;

    /// <summary>The cell holding a point; points off the map give the nearest cell.</summary>
    public (int X, int Y) CellAt(double x, double y) =>
        ((int)Math.Clamp(Math.Floor(x / CellSize), 0, Width - 1), (int)Math.Clamp(Math.Floor(y / CellSize), 0, Height - 1));

    /// <summary>Whether a point is in a cutting or within a margin of one.</summary>
    public bool IsCut(double x, double y, double margin) => Cuts.Any(cut => cut.IsNear(x, y, margin));

    /// <summary>
    /// The height of what is drawn at a point: the ground, or the floor of a cutting. Points off the map are
    /// taken to its edge.
    /// </summary>
    public double HeightAt(double x, double y)
    {
        double ground = GroundAt(x, y);
        foreach (TunnelCut cut in Cuts)
        {
            if (cut.FloorAt(x, y) is { } floor)
            {
                return Math.Min(ground, floor);
            }
        }

        return ground;
    }

    /// <summary>The height of the ground at a point, as if nothing were cut from it.</summary>
    public double GroundAt(double x, double y)
    {
        (int i, int j) = CellAt(x, y);
        double fx = Math.Clamp((x / CellSize) - i, 0, 1);
        double fy = Math.Clamp((y / CellSize) - j, 0, 1);
        double h00 = Corner(i, j), h10 = Corner(i + 1, j), h01 = Corner(i, j + 1), h11 = Corner(i + 1, j + 1);
        if (IsPlanar(i, j))
        {
            return h00 + ((h10 - h00) * fx) + ((h01 - h00) * fy);
        }

        // The triangle is the one on the nearest edge. d is the distance from that edge, t the place along it.
        double d = Math.Min(Math.Min(fx, 1 - fx), Math.Min(fy, 1 - fy));
        (double a, double b, double t) =
            d == fy ? (h00, h10, fx)
            : d == 1 - fy ? (h01, h11, fx)
            : d == fx ? (h00, h01, fy)
            : (h10, h11, fy);
        double centre = (h00 + h10 + h01 + h11) / 4;
        double weightB = t - d;
        double weightCentre = 2 * d;
        return (a * (1 - weightB - weightCentre)) + (b * weightB) + (centre * weightCentre);
    }
}
