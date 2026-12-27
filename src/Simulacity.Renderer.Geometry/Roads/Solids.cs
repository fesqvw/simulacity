using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>Boxes, beams and walls placed in simulation coordinates.</summary>
public static class Solids
{
    /// <summary>A box standing on <paramref name="baseCentre"/>, its length along <paramref name="heading"/>.</summary>
    public static void AddBox(
        MeshData mesh, MapFrame frame, Position baseCentre, double heading, double length, double width, double height,
        Vector4 colour)
    {
        double dx = Math.Cos(heading) * length / 2, dy = Math.Sin(heading) * length / 2;
        AddBeam(
            mesh, frame,
            baseCentre with { X = baseCentre.X - dx, Y = baseCentre.Y - dy },
            baseCentre with { X = baseCentre.X + dx, Y = baseCentre.Y + dy },
            width, height, colour);
    }

    /// <summary>
    /// A closed beam from one point to another, which may slope. The points are in the middle of its underside.
    /// </summary>
    public static void AddBeam(
        MeshData mesh, MapFrame frame, Position from, Position to, double width, double height, Vector4 colour)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(frame);

        double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length < 1e-6)
        {
            return;
        }

        // To the left.
        double nx = -dy / length * width / 2, ny = dx / length * width / 2;
        Vector3 V(Position p, double side, double up) => frame.ToView(p.X + (nx * side), p.Y + (ny * side), p.Z + up);

        Vector3 a = V(from, -1, 0), b = V(to, -1, 0), c = V(to, 1, 0), d = V(from, 1, 0);
        Vector3 e = V(from, -1, height), f = V(to, -1, height), g = V(to, 1, height), h = V(from, 1, height);
        mesh.AddFlatQuad(e, f, g, h, colour); // Top.
        mesh.AddFlatQuad(a, d, c, b, colour); // Underside.
        mesh.AddFlatQuad(a, b, f, e, colour); // Right.
        mesh.AddFlatQuad(c, d, h, g, colour); // Left.
        mesh.AddFlatQuad(b, c, g, f, colour); // Far end.
        mesh.AddFlatQuad(d, a, e, h, colour); // Near end.
    }

    /// <summary>
    /// An upright strip under a polyline, from each point's height plus <paramref name="top"/> down to
    /// <paramref name="bottom"/> of that point. It faces right of the polyline's direction.
    /// </summary>
    public static void AddWall(
        MeshData mesh, MapFrame frame, IReadOnlyList<Position> points, Func<Position, double> bottom,
        Func<Position, double> top, Vector4 colour)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(bottom);
        ArgumentNullException.ThrowIfNull(top);

        for (int i = 1; i < points.Count; i++)
        {
            Position p = points[i - 1], q = points[i];
            mesh.AddFlatQuad(
                frame.ToView(p with { Z = bottom(p) }), frame.ToView(q with { Z = bottom(q) }),
                frame.ToView(q with { Z = top(q) }), frame.ToView(p with { Z = top(p) }), colour);
        }
    }
}
