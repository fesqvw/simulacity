using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A tree's shape.</summary>
public enum TreeKind
{
    Broadleaf,
    Conifer,
}

/// <summary>A tree standing on the ground.</summary>
/// <param name="Position">Where its foot is, in simulation coordinates.</param>
/// <param name="Kind">Its shape.</param>
/// <param name="Height">How tall it is, in metres.</param>
/// <param name="Turn">How it is turned, in radians.</param>
/// <param name="Shade">A brightness to tell it from its neighbours, around 1.</param>
public readonly record struct PlacedTree(Position Position, TreeKind Kind, double Height, double Turn, double Shade);

/// <summary>
/// Puts sparse clumps of trees on ground that nothing uses: not on water, not by a road and not by a building.
/// The same snapshot always gives the same trees.
/// </summary>
public static class TreePlacement
{
    /// <summary>The space between a tree and the middle of a road, in metres.</summary>
    public const double RoadClearance = 7;

    /// <summary>The space between a tree and the cell of a building.</summary>
    public const double BuildingClearance = 4;

    /// <summary>About the most trees a map gets; a bigger one has them thinned out.</summary>
    public const int Limit = 20_000;

    public static IReadOnlyList<PlacedTree> Place(TerrainSurface surface, RoadProximity roads, IReadOnlyList<BuildingSnapshot> buildings)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(roads);
        ArgumentNullException.ThrowIfNull(buildings);

        var built = buildings.Select(b => (b.X, b.Y)).ToHashSet();
        double size = surface.CellSize;
        double thinning = Math.Min(1, Limit / (surface.Width * (double)surface.Height * 0.2));
        var trees = new List<PlacedTree>();
        for (int y = 0; y < surface.Height; y++)
        {
            for (int x = 0; x < surface.Width; x++)
            {
                if (surface.IsWater(x, y))
                {
                    continue;
                }

                // Woods where the noise is high, a few lone trees elsewhere.
                double wood = Variation.Noise(x * size / 90, y * size / 90, 7);
                double chance = wood > 0.62 ? 0.75 : wood > 0.52 ? 0.2 : 0.015;
                if (Variation.At(x, y, 11) >= chance * thinning)
                {
                    continue;
                }

                double px = (x + 0.15 + (0.7 * Variation.At(x, y, 12))) * size;
                double py = (y + 0.15 + (0.7 * Variation.At(x, y, 13))) * size;
                if (roads.IsNear(px, py, RoadClearance) || surface.IsCut(px, py, RoadClearance) || NearBuilding(built, size, px, py))
                {
                    continue;
                }

                // Conifers gather on high ground and in their own woods.
                double height = surface.HeightAt(px, py);
                bool conifer = height > 8 || Variation.Noise(x * size / 160, y * size / 160, 8) > 0.6;
                trees.Add(new PlacedTree(
                    new Position(px, py, height),
                    conifer ? TreeKind.Conifer : TreeKind.Broadleaf,
                    4.5 + (3.5 * Variation.At(x, y, 14)),
                    Math.Tau * Variation.At(x, y, 15),
                    0.85 + (0.3 * Variation.At(x, y, 16))));
            }
        }

        return trees;
    }

    private static bool NearBuilding(HashSet<(int, int)> built, double size, double x, double y)
    {
        int cx = (int)(x / size), cy = (int)(y / size);
        for (int i = cx - 1; i <= cx + 1; i++)
        {
            for (int j = cy - 1; j <= cy + 1; j++)
            {
                if (built.Contains((i, j))
                    && new PlanRect(i * size, j * size, (i + 1) * size, (j + 1) * size).DistanceTo(x, y) < BuildingClearance)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
