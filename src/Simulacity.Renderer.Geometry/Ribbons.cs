using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>Flat strips along polylines, and laying them on the ground: the basis for roads and markings.</summary>
public static class Ribbons
{
    /// <summary>The most a mitred corner may stick out, as a multiple of the offset.</summary>
    private const double MaxMitre = 3;

    /// <summary>
    /// A polyline moved sideways in plan, to the left of its direction for a positive offset. Corners are
    /// mitred, and heights are kept.
    /// </summary>
    public static IReadOnlyList<Position> Offset(IReadOnlyList<Position> points, double offset)
    {
        ArgumentNullException.ThrowIfNull(points);

        // The left-hand unit normal of each piece that has a direction in plan.
        var normals = new (double X, double Y)?[Math.Max(points.Count - 1, 0)];
        for (int i = 0; i < normals.Length; i++)
        {
            double dx = points[i + 1].X - points[i].X, dy = points[i + 1].Y - points[i].Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            normals[i] = length > 1e-9 ? (-dy / length, dx / length) : null;
        }

        var result = new Position[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            (double X, double Y)? before = null, after = null;
            for (int k = i - 1; k >= 0 && before is null; k--)
            {
                before = normals[k];
            }

            for (int k = i; k < normals.Length && after is null; k++)
            {
                after = normals[k];
            }

            (double X, double Y) a = before ?? after ?? (0, 0);
            (double X, double Y) b = after ?? a;
            double mx = a.X + b.X, my = a.Y + b.Y;
            double cos = 1 + (a.X * b.X) + (a.Y * b.Y); // 1 + the cosine of the turn.
            double scale = cos > 2 / (MaxMitre * MaxMitre) ? 1 / cos : 0;
            (mx, my) = scale > 0 ? (mx * scale, my * scale) : (b.X, b.Y);
            result[i] = new Position(points[i].X + (mx * offset), points[i].Y + (my * offset), points[i].Z);
        }

        return result;
    }

    /// <summary>
    /// The points of a road on the ground moved to <paramref name="lift"/> metres above the drawn terrain,
    /// with enough points added to follow it (decision 0012 lets such a road be a little above or below).
    /// </summary>
    public static IReadOnlyList<Position> Drape(IReadOnlyList<Position> points, TerrainSurface surface, double lift)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return [.. new PolylinePath(points).Resample(surface.CellSize / 4).Select(p => p with { Z = surface.HeightAt(p.X, p.Y) + lift })];
    }

    /// <summary>
    /// Adds a strip <paramref name="width"/> metres wide along a polyline, facing up.
    /// </summary>
    /// <param name="mesh">The mesh to add to.</param>
    /// <param name="frame">The view coordinates.</param>
    /// <param name="centre">The middle of the strip before it is moved sideways.</param>
    /// <param name="width">The strip's width.</param>
    /// <param name="colour">Its colour.</param>
    /// <param name="offset">How far left of the polyline the strip's middle is.</param>
    /// <param name="height">
    /// Gives the height of each edge point, for example the ground's plus a lift. By default the edges are
    /// level with the middle.
    /// </param>
    public static void Add(
        MeshData mesh, MapFrame frame, IReadOnlyList<Position> centre, double width, Vector4 colour,
        double offset = 0, Func<Position, double>? height = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(centre);

        IReadOnlyList<Position> left = Offset(centre, offset + (width / 2));
        IReadOnlyList<Position> right = Offset(centre, offset - (width / 2));
        Vector3 View(Position p) => frame.ToView(p with { Z = height?.Invoke(p) ?? p.Z });
        for (int i = 1; i < centre.Count; i++)
        {
            mesh.AddFlatQuad(View(right[i - 1]), View(right[i]), View(left[i]), View(left[i - 1]), colour);
        }
    }
}
