using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A side of a building.</summary>
public enum Side
{
    South,
    East,
    North,
    West,
}

/// <summary>Where a building is drawn within its cell.</summary>
/// <param name="Footprint">The ground it covers.</param>
/// <param name="Front">The side that faces the closest road.</param>
/// <param name="Floor">The height of its ground floor: just above the highest ground under it.</param>
/// <param name="Foot">How far down its foundation goes: below the lowest ground under it.</param>
/// <param name="HeadRoom">How tall it may be above <paramref name="Floor"/>, if a bridge passes over it.</param>
public sealed record BuildingSite(PlanRect Footprint, Side Front, double Floor, double Foot, double HeadRoom);

/// <summary>
/// Fits buildings into their cells. Roads often run along the edges of cells, so a footprint is drawn back
/// from any road close by; it stands level on sloped ground, on a foundation.
/// </summary>
public static class BuildingPlacement
{
    /// <summary>The space left between a building and its cell's edges, in metres.</summary>
    public const double Inset = 0.8;

    /// <summary>
    /// The space left between a building and the middle of a road, where it fits: enough for a vehicle parked
    /// on the verge.
    /// </summary>
    public const double RoadClearance = 5.1;

    private const double MinimumSide = 3;

    // Enough for any ordinary corner; a tangle of curves settles for the best found by then.
    private const int MaxTries = 2000;

    public static BuildingSite Place(BuildingSnapshot building, TerrainSurface surface, RoadProximity roads)
    {
        ArgumentNullException.ThrowIfNull(building);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(roads);

        double size = surface.CellSize;
        var cell = new PlanRect(building.X * size, building.Y * size, (building.X + 1) * size, (building.Y + 1) * size);
        double inset = Math.Min(Inset, size / 10);
        var full = new PlanRect(cell.West + inset, cell.South + inset, cell.East - inset, cell.North - inset);

        var pieces = roads.Within(cell, RoadClearance).Where(p => p.Level == RoadLevelKind.Ground).ToList();
        PlanRect? found = null;
        foreach (double clearance in (double[])[RoadClearance, 4.3, 3.6, 2.5, 1, 0])
        {
            double score = 0;
            int tries = MaxTries;
            Fit(full, pieces, clearance, ref found, ref score, ref tries);
            if (found is not null)
            {
                break;
            }
        }

        // With roads all over the cell, a small building in the middle is the best there is.
        double middleX = (cell.West + cell.East) / 2, middleY = (cell.South + cell.North) / 2;
        PlanRect footprint = found ?? new PlanRect(middleX - 1.5, middleY - 1.5, middleX + 1.5, middleY + 1.5);

        (double low, double high) = GroundRange(surface, footprint);
        double floor = high + 0.15;
        double headRoom = double.PositiveInfinity;
        foreach (RoadPiece piece in roads.Within(footprint, RoadClearance).Where(p => p.Level == RoadLevelKind.Bridge))
        {
            double x = (footprint.West + footprint.East) / 2, y = (footprint.South + footprint.North) / 2;
            headRoom = Math.Min(headRoom, Math.Max(piece.HeightNear(x, y) - 1 - floor, 2));
        }

        return new BuildingSite(footprint, FrontOf(footprint, roads, size), floor, low - 0.3, headRoom);
    }

    /// <summary>The lowest and highest ground under a rectangle.</summary>
    public static (double Low, double High) GroundRange(TerrainSurface surface, PlanRect rect)
    {
        ArgumentNullException.ThrowIfNull(surface);
        const int Steps = 8;
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        for (int i = 0; i <= Steps; i++)
        {
            for (int j = 0; j <= Steps; j++)
            {
                double height = surface.HeightAt(rect.West + (rect.Width * i / Steps), rect.South + (rect.Depth * j / Steps));
                low = Math.Min(low, height);
                high = Math.Max(high, height);
            }
        }

        return (low, high);
    }

    // Finds the best part of a rectangle that is clear of every piece, trying each side that could be moved
    // for a piece in the way. A part only gets worse when cut further, which ends most tries early.
    private static void Fit(
        PlanRect rect, List<RoadPiece> pieces, double clearance, ref PlanRect? best, ref double bestScore, ref int tries)
    {
        // Area, but a sliver is worth less than a squarer shape.
        double score = (Math.Min(rect.Width, rect.Depth) * 100) + (rect.Width * rect.Depth);
        if (rect.Width < MinimumSide - 1e-9 || rect.Depth < MinimumSide - 1e-9 || score <= bestScore || tries-- <= 0)
        {
            return;
        }

        // The piece furthest into the rectangle's margin first, as clearing it usually clears others.
        double closest = clearance - 1e-9;
        RoadPiece? inTheWay = null;
        foreach (RoadPiece other in pieces)
        {
            double distance = other.DistanceTo(rect);
            if (distance < closest)
            {
                (closest, inTheWay) = (distance, other);
            }
        }

        if (inTheWay is { } piece)
        {
            // The part of the piece alongside the rectangle decides how far each side has to move.
            Position a = piece.A, b = piece.B;
            if (Clip(a.Y, a.X, b.Y, b.X, rect.South - clearance, rect.North + clearance) is (double x1, double x2))
            {
                Cut(rect, rect with { West = Math.Max(x1, x2) + clearance }, pieces, clearance, ref best, ref bestScore, ref tries);
                Cut(rect, rect with { East = Math.Min(x1, x2) - clearance }, pieces, clearance, ref best, ref bestScore, ref tries);
            }

            if (Clip(a.X, a.Y, b.X, b.Y, rect.West - clearance, rect.East + clearance) is (double y1, double y2))
            {
                Cut(rect, rect with { South = Math.Max(y1, y2) + clearance }, pieces, clearance, ref best, ref bestScore, ref tries);
                Cut(rect, rect with { North = Math.Min(y1, y2) - clearance }, pieces, clearance, ref best, ref bestScore, ref tries);
            }

            return;
        }

        (best, bestScore) = (rect, score);
    }

    private static void Cut(
        PlanRect from, PlanRect to, List<RoadPiece> pieces, double clearance, ref PlanRect? best, ref double bestScore,
        ref int tries)
    {
        // A side that didn't move would only be tried again for ever.
        if (to != from && to.Width < from.Width + 1e-9 && to.Depth < from.Depth + 1e-9
            && from.Width + from.Depth - to.Width - to.Depth > 1e-6)
        {
            Fit(to, pieces, clearance, ref best, ref bestScore, ref tries);
        }
    }

    // The other coordinate at the two ends of the part of a segment whose first coordinate is in a band.
    private static (double, double)? Clip(double u1, double v1, double u2, double v2, double low, double high)
    {
        if (Math.Abs(u2 - u1) < 1e-9)
        {
            return u1 >= low && u1 <= high ? (v1, v2) : null;
        }

        double t1 = (low - u1) / (u2 - u1), t2 = (high - u1) / (u2 - u1);
        double from = Math.Max(Math.Min(t1, t2), 0), to = Math.Min(Math.Max(t1, t2), 1);
        return from <= to ? (v1 + ((v2 - v1) * from), v1 + ((v2 - v1) * to)) : null;
    }

    private static Side FrontOf(PlanRect rect, RoadProximity roads, double cellSize)
    {
        double x = (rect.West + rect.East) / 2, y = (rect.South + rect.North) / 2;
        (Side Side, double X, double Y)[] sides =
            [(Side.South, x, rect.South), (Side.East, rect.East, y), (Side.North, x, rect.North), (Side.West, rect.West, y)];
        var pieces = roads.Within(rect, cellSize * 2).Where(p => p.Level == RoadLevelKind.Ground).ToList();
        return pieces.Count == 0
            ? Side.South
            : sides.MinBy(s => pieces.Min(p => p.DistanceTo(s.X, s.Y))).Side;
    }
}
