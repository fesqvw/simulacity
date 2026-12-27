using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// Lays flat shapes on the drawn ground. Each triangle is cut along the edges of the terrain's triangles, and
/// along the line where the road's own height meets the ground, so the result is exactly the higher of the two
/// plus a lift: it can't clip through the ground, however the ground folds.
/// </summary>
public static class Draping
{
    private const int MaxCells = 400;

    /// <summary>The height a road on the ground is drawn at: its own or the ground's, whichever is higher.</summary>
    public static double HeightAt(TerrainSurface surface, Position position)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Math.Max(position.Z, surface.HeightAt(position.X, position.Y));
    }

    /// <summary>
    /// Adds a triangle, seen from above, lifted <paramref name="lift"/> metres above the ground or above its
    /// own corners' plane. The corners may go either way round.
    /// </summary>
    public static void AddTriangle(
        MeshData mesh, MapFrame frame, TerrainSurface surface, Position a, Position b, Position c, double lift,
        System.Numerics.Vector4 colour)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(surface);

        double area = Cross(a, b, c);
        if (Math.Abs(area) < 1e-6)
        {
            return;
        }

        if (area < 0)
        {
            (b, c) = (c, b);
            area = -area;
        }

        // The height of the triangle's own plane at a point.
        double Own(double x, double y)
        {
            var p = new Position(x, y, 0);
            return (a.Z * Cross(p, b, c) / area) + (b.Z * Cross(a, p, c) / area) + (c.Z * Cross(a, b, p) / area);
        }

        double size = surface.CellSize;
        int firstX = (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) / size);
        int lastX = (int)Math.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) / size);
        int firstY = (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)) / size);
        int lastY = (int)Math.Floor(Math.Max(a.Y, Math.Max(b.Y, c.Y)) / size);
        lastX = Math.Min(lastX, firstX + MaxCells);
        lastY = Math.Min(lastY, firstY + MaxCells);

        List<Position> triangle = [a, b, c];
        for (int y = firstY; y <= lastY; y++)
        {
            for (int x = firstX; x <= lastX; x++)
            {
                foreach (Position[] part in Parts(surface, x, y))
                {
                    List<Position> piece = triangle;
                    for (int e = 0; e < part.Length && piece.Count > 2; e++)
                    {
                        Position from = part[e], to = part[(e + 1) % part.Length];
                        piece = Clip(piece, p => Cross(from, to, p));
                    }

                    if (piece.Count < 3)
                    {
                        continue;
                    }

                    // Over one terrain triangle both heights are linear, so cutting where they cross is exact.
                    Func<Position, double> above = p => Own(p.X, p.Y) - surface.HeightAt(p.X, p.Y);
                    Emit(Clip(piece, above));
                    Emit(Clip(piece, p => -above(p)));
                }
            }
        }

        void Emit(List<Position> polygon)
        {
            for (int i = 2; i < polygon.Count; i++)
            {
                if (Cross(polygon[0], polygon[i - 1], polygon[i]) > 1e-7)
                {
                    mesh.AddFlatTriangle(View(polygon[0]), View(polygon[i - 1]), View(polygon[i]), colour);
                }
            }
        }

        System.Numerics.Vector3 View(Position p) =>
            frame.ToView(p.X, p.Y, Math.Max(Own(p.X, p.Y), surface.HeightAt(p.X, p.Y)) + lift);
    }

    /// <summary>A four-sided shape as two triangles; its corners go round it in order.</summary>
    public static void AddQuad(
        MeshData mesh, MapFrame frame, TerrainSurface surface, Position a, Position b, Position c, Position d,
        double lift, System.Numerics.Vector4 colour)
    {
        AddTriangle(mesh, frame, surface, a, b, c, lift, colour);
        AddTriangle(mesh, frame, surface, a, c, d, lift, colour);
    }

    // The terrain triangles of a cell, counter-clockwise; a cell in one plane is taken whole.
    private static IEnumerable<Position[]> Parts(TerrainSurface surface, int x, int y)
    {
        double size = surface.CellSize;
        var sw = new Position(x * size, y * size, 0);
        var se = new Position((x + 1) * size, y * size, 0);
        var ne = new Position((x + 1) * size, (y + 1) * size, 0);
        var nw = new Position(x * size, (y + 1) * size, 0);
        if (x < 0 || y < 0 || x >= surface.Width || y >= surface.Height || surface.IsPlanar(x, y))
        {
            yield return [sw, se, ne, nw];
            yield break;
        }

        var centre = new Position((x + 0.5) * size, (y + 0.5) * size, 0);
        yield return [sw, se, centre];
        yield return [se, ne, centre];
        yield return [ne, nw, centre];
        yield return [nw, sw, centre];
    }

    // Keeps the part of a convex polygon where a linear function is not negative.
    private static List<Position> Clip(List<Position> polygon, Func<Position, double> side)
    {
        var result = new List<Position>(polygon.Count + 1);
        for (int i = 0; i < polygon.Count; i++)
        {
            Position p = polygon[i], q = polygon[(i + 1) % polygon.Count];
            double dp = side(p), dq = side(q);
            if (dp >= 0)
            {
                result.Add(p);
            }

            if ((dp > 0 && dq < 0) || (dp < 0 && dq > 0))
            {
                result.Add(PolylinePath.Lerp(p, q, dp / (dp - dq)));
            }
        }

        return result;
    }

    // Twice the signed area of a triangle in plan: positive if it goes counter-clockwise.
    private static double Cross(Position a, Position b, Position c) =>
        ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
}
