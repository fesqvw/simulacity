using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// What is built at a tunnel's mouth: the walls of the cutting, the arched portal in its headwall and the dark
/// of the tunnel behind it.
/// </summary>
public static class TunnelStructures
{
    private const int ArchPieces = 12;
    private const double HeadwallThickness = 0.8;
    private const double Parapet = 0.55;
    private const double Coping = 0.4;

    /// <summary>How high above the floor at the portal the ground over the drawn tunnel is kept.</summary>
    public static double RoofOf(TunnelCut cut)
    {
        ArgumentNullException.ThrowIfNull(cut);
        return cut.Samples[cut.PortalIndex].Z + cut.Crown + 0.5;
    }

    public static void Add(MeshData mesh, MapFrame frame, TerrainSurface surface, TunnelCut cut)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(cut);

        (Position[] left, Position[] right, (double X, double Y)[] out_) = Edges(cut);
        Floor(mesh, frame, left, right);
        Side(mesh, frame, surface, cut, left, out_, 1);
        Side(mesh, frame, surface, cut, right, out_, -1);
        Mouth(mesh, frame, surface, cut, out_[cut.PortalIndex]);
    }

    /// <summary>
    /// The floor's edges, left and right as seen on the way in, mitred so that the pieces of a bend meet, with
    /// the direction to the left at each sample.
    /// </summary>
    public static (Position[] Left, Position[] Right, (double X, double Y)[] Across) Edges(TunnelCut cut)
    {
        ArgumentNullException.ThrowIfNull(cut);
        int count = cut.Samples.Count;
        var left = new Position[count];
        var right = new Position[count];
        var across = new (double X, double Y)[count];
        for (int i = 0; i < count; i++)
        {
            Position a = cut.Samples[Math.Max(i - 1, 0)], b = cut.Samples[Math.Min(i + 1, count - 1)];
            double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Max(Math.Sqrt((dx * dx) + (dy * dy)), 1e-9);
            across[i] = (-dy / length, dx / length);
            left[i] = Aside(cut.Samples[i], across[i], cut.Left);
            right[i] = Aside(cut.Samples[i], across[i], -cut.Right);
        }

        return (left, right, across);
    }

    private static Position Aside(Position p, (double X, double Y) left, double by) =>
        p with { X = p.X + (left.X * by), Y = p.Y + (left.Y * by) };

    private static void Floor(MeshData mesh, MapFrame frame, Position[] left, Position[] right)
    {
        var up = new Vector3(0, 0, 1);
        for (int i = 1; i < left.Length; i++)
        {
            Quad(mesh, frame, right[i - 1], right[i], left[i], left[i - 1], up, RoadColours.Gutter);
        }
    }

    // One wall: up to a low parapet in the open, and past the portal only as high as the raised ground.
    private static void Side(
        MeshData mesh, MapFrame frame, TerrainSurface surface, TunnelCut cut, Position[] edge,
        (double X, double Y)[] left, int side)
    {
        double roof = RoofOf(cut);
        for (int i = 1; i < edge.Length; i++)
        {
            bool covered = i > cut.PortalIndex;
            Position p = edge[i - 1], q = edge[i];
            var inward = new Vector3((float)(-side * left[i].X), (float)(-side * left[i].Y), 0);
            double groundP = surface.GroundAt(p.X, p.Y), groundQ = surface.GroundAt(q.X, q.Y);
            if (covered)
            {
                // What shows of the raised ground's side, where the hill doesn't hide it.
                if (groundP < roof || groundQ < roof)
                {
                    Quad(
                        mesh, frame, p with { Z = Math.Min(groundP, roof) }, q with { Z = Math.Min(groundQ, roof) },
                        q with { Z = roof }, p with { Z = roof }, -inward, RoadColours.Concrete);
                }

                continue;
            }

            double topP = groundP + Math.Clamp(groundP - p.Z, 0, Parapet);
            double topQ = groundQ + Math.Clamp(groundQ - q.Z, 0, Parapet);
            if (topP - p.Z < 0.02 && topQ - q.Z < 0.02)
            {
                continue;
            }

            Position backP = Aside(p, left[i - 1], side * Coping), backQ = Aside(q, left[i], side * Coping);
            Quad(mesh, frame, p, q, q with { Z = topQ }, p with { Z = topP }, inward, RoadColours.Concrete);
            Quad(
                mesh, frame, p with { Z = topP }, q with { Z = topQ }, backQ with { Z = topQ }, backP with { Z = topP },
                new Vector3(0, 0, 1), RoadColours.Kerb);
            Quad(
                mesh, frame, backP with { Z = groundP - 0.2 }, backQ with { Z = groundQ - 0.2 }, backQ with { Z = topQ },
                backP with { Z = topP }, -inward, RoadColours.Concrete);
        }
    }

    // The headwall with its arch, and the tube behind it.
    private static void Mouth(
        MeshData mesh, MapFrame frame, TerrainSurface surface, TunnelCut cut, (double X, double Y) left)
    {
        Position at = cut.Samples[cut.PortalIndex];

        // Along the way in, from the direction to the left of it.
        (double X, double Y) on = (left.Y, -left.X);
        Position Place(double along, double across, double up) =>
            new(at.X + (on.X * along) + (left.X * across), at.Y + (on.Y * along) + (left.Y * across), at.Z + up);

        // The arch keeps off the edges of the asphalt's shoulders, over the kerbs.
        double wallLeft = cut.Left - TunnelCut.Margin - 0.1, wallRight = cut.Right - TunnelCut.Margin - 0.1;
        double middle = (wallLeft - wallRight) / 2, half = (wallLeft + wallRight) / 2;
        double spring = cut.Crown * 0.5;

        // The arch from the foot of the right side, over the top, to the foot of the left one.
        (double Across, double Up)[] arch =
        [
            (middle - half, 0),
            .. Enumerable.Range(0, ArchPieces + 1).Select(k =>
            {
                double angle = Math.PI * k / ArchPieces;
                return (middle - (half * Math.Cos(angle)), spring + ((cut.Crown - spring) * Math.Sin(angle)));
            }),
            (middle + half, 0),
        ];

        double outerLeft = cut.Left + Coping, outerRight = -cut.Right - Coping;
        double highest = Enumerable.Range(0, 5)
            .Select(k => Place(0, outerRight + ((outerLeft - outerRight) * k / 4), 0))
            .Max(p => surface.GroundAt(p.X, p.Y));
        double top = Math.Max(highest + 0.4, RoofOf(cut) + 0.5) - at.Z;

        var back = new Vector3((float)-on.X, (float)-on.Y, 0);
        var up = new Vector3(0, 0, 1);
        var side = new Vector3((float)left.X, (float)left.Y, 0);

        // The front and back of the headwall, around the opening.
        foreach ((double along, Vector3 normal) in ((double, Vector3)[])[(0, back), (HeadwallThickness, -back)])
        {
            Face(along, outerRight, 0, arch[0].Across, 0, arch[0].Across, top, outerRight, top, normal);
            Face(along, arch[^1].Across, 0, outerLeft, 0, outerLeft, top, arch[^1].Across, top, normal);
            for (int k = 2; k < arch.Length - 1; k++)
            {
                (double a0, double h0) = arch[k - 1];
                (double a1, double h1) = arch[k];
                Face(along, a0, h0, a1, h1, a1, top, a0, top, normal);
            }
        }

        Quad(mesh, frame, Place(0, outerRight, top), Place(0, outerLeft, top), Place(HeadwallThickness, outerLeft, top),
            Place(HeadwallThickness, outerRight, top), up, RoadColours.Kerb);
        Quad(mesh, frame, Place(0, outerLeft, 0), Place(HeadwallThickness, outerLeft, 0),
            Place(HeadwallThickness, outerLeft, top), Place(0, outerLeft, top), side, RoadColours.Concrete);
        Quad(mesh, frame, Place(0, outerRight, 0), Place(HeadwallThickness, outerRight, 0),
            Place(HeadwallThickness, outerRight, top), Place(0, outerRight, top), -side, RoadColours.Concrete);

        // A coping along the top, and a ring of stones round the arch, both standing a little proud.
        Solids.AddBeam(
            mesh, frame, Place(HeadwallThickness / 2, outerRight - 0.15, top), Place(HeadwallThickness / 2, outerLeft + 0.15, top),
            HeadwallThickness + 0.35, 0.25, RoadColours.Kerb);
        const double Ring = 0.45, Proud = -0.12;
        (double Across, double Up) Outer(int k) =>
            (middle + ((arch[k].Across - middle) * (half + Ring) / half),
                k == 0 || k == arch.Length - 1 ? 0 : spring + ((arch[k].Up - spring) * (cut.Crown - spring + Ring) / (cut.Crown - spring)));

        for (int k = 1; k < arch.Length; k++)
        {
            (double a0, double h0) = arch[k - 1];
            (double a1, double h1) = arch[k];
            (double b0, double i0) = Outer(k - 1);
            (double b1, double i1) = Outer(k);
            Vector4 stone = k % 2 == 0 ? RoadColours.Stone : RoadColours.Kerb;
            Face(Proud, a0, h0, a1, h1, b1, i1, b0, i0, back, stone);
            Quad(mesh, frame, Place(Proud, b0, i0), Place(Proud, b1, i1), Place(0, b1, i1), Place(0, b0, i0),
                new Vector3((float)(left.X * (b0 - middle)), (float)(left.Y * (b0 - middle)), (float)(i0 - spring)), stone);
        }

        // The inside, darker the farther in, following the floor down.
        var rings = new List<(Position Floor, double Along, Vector4 Colour)>();
        double depth = 0;
        for (int i = cut.PortalIndex; i < cut.Samples.Count; i++)
        {
            Position p = cut.Samples[i];
            if (i > cut.PortalIndex)
            {
                Position before = cut.Samples[i - 1];
                depth += Math.Sqrt(Math.Pow(p.X - before.X, 2) + Math.Pow(p.Y - before.Y, 2));
            }

            float share = (float)Math.Clamp(depth / 6, 0, 1);
            rings.Add((p, depth, Vector4.Lerp(RoadColours.TunnelInside, RoadColours.TunnelMouth, share)));
        }

        Position On(int ring, (double Across, double Up) point) =>
            new(
                rings[ring].Floor.X + (left.X * point.Across), rings[ring].Floor.Y + (left.Y * point.Across),
                rings[ring].Floor.Z + point.Up);

        for (int r = 1; r < rings.Count; r++)
        {
            for (int k = 1; k < arch.Length; k++)
            {
                // Faces the middle of the tube.
                double inAcross = middle - ((arch[k - 1].Across + arch[k].Across) / 2);
                double inUp = spring - ((arch[k - 1].Up + arch[k].Up) / 2);
                Quad(
                    mesh, frame, On(r - 1, arch[k - 1]), On(r - 1, arch[k]), On(r, arch[k]), On(r, arch[k - 1]),
                    new Vector3((float)(left.X * inAcross), (float)(left.Y * inAcross), (float)inUp), rings[r].Colour);
            }
        }

        if (rings.Count > 1)
        {
            int end = rings.Count - 1;
            for (int k = 2; k < arch.Length; k++)
            {
                Triangle(mesh, frame, On(end, arch[0]), On(end, arch[k - 1]), On(end, arch[k]), back, RoadColours.TunnelMouth);
            }

            // The end of the raised ground over the tube, where it shows.
            double roof = RoofOf(cut);
            Position last = cut.Samples[^1];
            Position a = Aside(last, left, cut.Left), b = Aside(last, left, -cut.Right);
            double groundA = surface.GroundAt(a.X, a.Y), groundB = surface.GroundAt(b.X, b.Y);
            if (groundA < roof || groundB < roof)
            {
                Quad(
                    mesh, frame, a with { Z = Math.Min(groundA, roof) }, b with { Z = Math.Min(groundB, roof) },
                    b with { Z = roof }, a with { Z = roof }, -back, RoadColours.Concrete);
            }
        }

        void Face(
            double along, double a0, double h0, double a1, double h1, double a2, double h2, double a3, double h3,
            Vector3 normal, Vector4? colour = null) =>
            Quad(mesh, frame, Place(along, a0, h0), Place(along, a1, h1), Place(along, a2, h2), Place(along, a3, h3),
                normal, colour ?? RoadColours.Concrete);
    }

    // A quad or triangle seen from the side the normal (in simulation coordinates) points to.
    private static void Quad(
        MeshData mesh, MapFrame frame, Position a, Position b, Position c, Position d, Vector3 normal, Vector4 colour)
    {
        Triangle(mesh, frame, a, b, c, normal, colour);
        Triangle(mesh, frame, a, c, d, normal, colour);
    }

    private static void Triangle(
        MeshData mesh, MapFrame frame, Position a, Position b, Position c, Vector3 normal, Vector4 colour)
    {
        var u = new Vector3((float)(b.X - a.X), (float)(b.Y - a.Y), (float)(b.Z - a.Z));
        var v = new Vector3((float)(c.X - a.X), (float)(c.Y - a.Y), (float)(c.Z - a.Z));
        Vector3 cross = Vector3.Cross(u, v);
        if (cross.LengthSquared() < 1e-8f)
        {
            return;
        }

        if (Vector3.Dot(cross, normal) < 0)
        {
            (b, c) = (c, b);
        }

        mesh.AddFlatTriangle(frame.ToView(a), frame.ToView(b), frame.ToView(c), colour);
    }
}
