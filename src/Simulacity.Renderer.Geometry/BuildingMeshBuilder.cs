using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>All the buildings as two meshes: what is solid, and the glass, which is shinier.</summary>
public sealed record BuildingMeshes(MeshData Solid, MeshData Glass);

/// <summary>
/// Draws each kind of building in its own shape: houses with pitched roofs, flat-roofed blocks of offices and
/// shops with bands of glass, and works with saw-tooth roofs. Size and colour vary with the cell.
/// </summary>
public static class BuildingMeshBuilder
{
    private static readonly Vector4[] HouseWalls =
        [Rgb(0xee, 0xe3, 0xc8), Rgb(0xe8, 0xc9, 0x8a), Rgb(0xc9, 0x7d, 0x62), Rgb(0xf1, 0xee, 0xe6), Rgb(0xb9, 0xc9, 0xd2)];

    private static readonly Vector4[] HouseRoofs =
        [Rgb(0xa8, 0x40, 0x32), Rgb(0x8c, 0x33, 0x2b), Rgb(0xc0, 0x5a, 0x33), Rgb(0x5a, 0x4a, 0x48)];

    private static readonly Vector4[] OfficeWalls =
        [Rgb(0xd8, 0xe0, 0xe8), Rgb(0xa9, 0xbd, 0xd6), Rgb(0xdc, 0xd6, 0xcc), Rgb(0x8f, 0xb4, 0xbc)];

    private static readonly Vector4[] Awnings =
        [Rgb(0x2e, 0x6f, 0xc4), Rgb(0x1f, 0x8a, 0x7e), Rgb(0x7a, 0x4a, 0xa8), Rgb(0xd0, 0x8a, 0x1f)];

    private static readonly Vector4[] WorksWalls =
        [Rgb(0xa7, 0xa9, 0xa6), Rgb(0xb8, 0xa9, 0x8a), Rgb(0x93, 0x9e, 0xa4)];

    private static readonly Vector4 Glass = Rgb(0x2c, 0x46, 0x60);
    private static readonly Vector4 Door = Rgb(0x55, 0x36, 0x28);
    private static readonly Vector4 Foundation = Rgb(0x77, 0x72, 0x6a);
    private static readonly Vector4 FlatRoof = Rgb(0x6d, 0x70, 0x74);
    private static readonly Vector4 Plant = Rgb(0xb9, 0xbc, 0xbf);
    private static readonly Vector4 Metal = Rgb(0x6f, 0x55, 0x4a);
    private static readonly Vector4 Brick = Rgb(0x9a, 0x52, 0x40);
    private static readonly Vector4 White = Rgb(0xee, 0xee, 0xea);

    public static BuildingMeshes Build(
        IReadOnlyList<BuildingSnapshot> buildings, TerrainSurface surface, MapFrame frame, RoadProximity roads)
    {
        ArgumentNullException.ThrowIfNull(buildings);
        var meshes = new BuildingMeshes(new MeshData(), new MeshData());
        foreach (BuildingSnapshot building in buildings)
        {
            BuildingSite site = BuildingPlacement.Place(building, surface, roads);
            var pen = new Pen(meshes, frame, site);
            double Pick(int salt) => Variation.At(building.X, building.Y, salt);
            Vector4 Choose(Vector4[] from, int salt) => from[(int)(Pick(salt) * from.Length)];

            // The foundation reaches down to the lowest ground under the building.
            pen.Box(0, pen.Width, 0, pen.Depth, site.Foot - site.Floor, 0, Foundation);
            switch (building.Kind)
            {
                case BuildingKind.Residential:
                    House(pen, site, Pick, Choose(HouseWalls, 1), Choose(HouseRoofs, 2));
                    break;
                case BuildingKind.Commercial:
                    Office(pen, site, Pick, Choose(OfficeWalls, 1), Choose(Awnings, 2));
                    break;
                default:
                    Works(pen, site, Pick, Choose(WorksWalls, 1));
                    break;
            }
        }

        return meshes;
    }

    private static void House(Pen pen, BuildingSite site, Func<int, double> pick, Vector4 walls, Vector4 roof)
    {
        // A house doesn't fill its plot: it keeps a yard behind.
        double width = Math.Min(pen.Width, 6.4 + (pick(3) * 1.4));
        double depth = Math.Min(pen.Depth, 5.4 + (pick(4) * 1.2));
        double u0 = (pen.Width - width) / 2, u1 = u0 + width;
        double v0 = Math.Min(0.6, pen.Depth - depth), v1 = v0 + depth;

        int storeys = pick(5) < 0.55 ? 2 : 1;
        double rise = Math.Min(width, depth) * 0.36;
        double eaves = Math.Max(Math.Min((storeys * 2.6) + 0.4, site.HeadRoom - rise), 1.5);

        // The ridge runs along the longer side.
        bool across = width >= depth;
        pen.Box(u0, u1, v0, v1, 0, eaves, walls, top: false);
        pen.Gable(u0, u1, v0, v1, eaves, rise, across, roof, walls);
        double chimney = across ? u0 + (width * 0.2) : u0 + (width * 0.62);
        pen.Box(chimney, chimney + 0.6, v0 + (depth * 0.55), v0 + (depth * 0.55) + 0.6, eaves, Math.Min(eaves + rise + 0.4, site.HeadRoom), Brick);

        double middle = (u0 + u1) / 2;
        pen.Panel(Face.Front, v0, middle - 0.55, middle + 0.55, 0, Math.Min(2.1, eaves - 0.2), Door);
        for (int storey = 0; storey < storeys && (storey * 2.6) + 2.2 < eaves; storey++)
        {
            double low = (storey * 2.6) + 1.0, high = low + 1.2;
            foreach (double at in (double[])[0.22, 0.78])
            {
                double u = u0 + (width * at), v = v0 + (depth * at);
                pen.Glaze(Face.Front, v0, u - 0.55, u + 0.55, low, high);
                pen.Glaze(Face.Back, v1, u - 0.55, u + 0.55, low, high);
                pen.Glaze(Face.Left, u0, v - 0.55, v + 0.55, low, high);
                pen.Glaze(Face.Right, u1, v - 0.55, v + 0.55, low, high);
            }
        }
    }

    private static void Office(Pen pen, BuildingSite site, Func<int, double> pick, Vector4 walls, Vector4 awning)
    {
        const double Storey = 3.1;
        int storeys = 3 + (int)(pick(3) * pick(4) * 6);
        storeys = Math.Max(1, Math.Min(storeys, (int)((site.HeadRoom - 1.6) / Storey)));
        double height = Math.Min(storeys * Storey, Math.Max(site.HeadRoom - 0.6, 2));
        pen.Box(0, pen.Width, 0, pen.Depth, 0, height, walls, top: false);
        pen.Quad(0, pen.Width, 0, pen.Depth, height, FlatRoof);

        // A parapet round the roof.
        const double Wall = 0.3;
        double rim = height + 0.6;
        pen.Box(0, pen.Width, 0, Wall, height, rim, walls);
        pen.Box(0, pen.Width, pen.Depth - Wall, pen.Depth, height, rim, walls);
        pen.Box(0, Wall, Wall, pen.Depth - Wall, height, rim, walls);
        pen.Box(pen.Width - Wall, pen.Width, Wall, pen.Depth - Wall, height, rim, walls);

        // Plant on the roof.
        double u = pen.Width * (0.2 + (pick(5) * 0.3)), v = pen.Depth * (0.25 + (pick(6) * 0.25));
        if (height + 1.6 <= site.HeadRoom)
        {
            pen.Box(u, u + (pen.Width * 0.35), v, v + (pen.Depth * 0.3), height, height + 1.4, Plant);
        }

        // The shop front, with an awning over it, then a band of glass for each floor above.
        pen.Band(0.3, Math.Min(2.4, height - 0.2), 0.5);
        if (height > 3)
        {
            pen.Box(0.3, pen.Width - 0.3, -0.5, 0, 2.55, 2.95, awning);
        }

        for (int storey = 1; storey < storeys; storey++)
        {
            pen.Band((storey * Storey) + 0.9, (storey * Storey) + 2.4, 0.35);
        }
    }

    private static void Works(Pen pen, BuildingSite site, Func<int, double> pick, Vector4 walls)
    {
        double eaves = Math.Max(Math.Min(4.2 + (pick(3) * 1.6), site.HeadRoom - 1.8), 2);
        double rise = Math.Max(Math.Min(1.8, site.HeadRoom - eaves), 0);
        pen.Box(0, pen.Width, 0, pen.Depth, 0, eaves, walls, top: false);

        // Saw teeth along the width: each slopes up to an upright face of glass.
        int teeth = Math.Max(1, (int)Math.Round(pen.Width / 2.8));
        double step = pen.Width / teeth;
        for (int i = 0; i < teeth; i++)
        {
            double u0 = i * step, u1 = (i + 1) * step;
            pen.Tooth(u0, u1, eaves, rise, Metal, walls);
            pen.Glaze(Face.Right, u1, 0.5, pen.Depth - 0.5, eaves + 0.25, eaves + rise - 0.25);
        }

        // A wide goods door, and a row of high windows along the back.
        double middle = pen.Width * 0.5, half = Math.Min(1.8, pen.Width * 0.3);
        pen.Panel(Face.Front, 0, middle - half, middle + half, 0, Math.Min(3.4, eaves - 0.3), FlatRoof);
        pen.Glaze(Face.Back, pen.Depth, 0.8, pen.Width - 0.8, eaves - 1.4, eaves - 0.5);

        // Some have a chimney stack.
        double tall = Math.Min(eaves + 5 + (pick(5) * 4), site.HeadRoom);
        if (pick(4) < 0.45 && tall > eaves + rise + 1)
        {
            double u = pen.Width - 1, v = pen.Depth - 1;
            pen.Stack(u, v, 0.65, eaves, tall - 1.4, Brick);
            pen.Stack(u, v, 0.6, tall - 1.4, tall - 0.7, White);
            pen.Stack(u, v, 0.55, tall - 0.7, tall, Brick);
        }
    }

    private static Vector4 Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f, 1);

    private enum Face
    {
        Front,
        Right,
        Back,
        Left,
    }

    // Draws in the building's own coordinates: u along the front from left to right as seen from the road,
    // v from the front to the back, and w up from the ground floor.
    private sealed class Pen
    {
        private readonly BuildingMeshes _meshes;
        private readonly MapFrame _frame;
        private readonly BuildingSite _site;

        public Pen(BuildingMeshes meshes, MapFrame frame, BuildingSite site)
        {
            (_meshes, _frame, _site) = (meshes, frame, site);
            bool sideways = site.Front is Side.East or Side.West;
            Width = sideways ? site.Footprint.Depth : site.Footprint.Width;
            Depth = sideways ? site.Footprint.Width : site.Footprint.Depth;
        }

        public double Width { get; }

        public double Depth { get; }

        private Vector3 At(double u, double v, double w)
        {
            PlanRect r = _site.Footprint;
            (double x, double y) = _site.Front switch
            {
                Side.South => (r.West + u, r.South + v),
                Side.East => (r.East - v, r.South + u),
                Side.North => (r.East - u, r.North - v),
                _ => (r.West + v, r.North - u),
            };
            return _frame.ToView(x, y, _site.Floor + w);
        }

        /// <summary>A level face looking up.</summary>
        public void Quad(double u0, double u1, double v0, double v1, double w, Vector4 colour) =>
            _meshes.Solid.AddFlatQuad(At(u0, v0, w), At(u1, v0, w), At(u1, v1, w), At(u0, v1, w), colour);

        /// <summary>A box without its underside.</summary>
        public void Box(double u0, double u1, double v0, double v1, double w0, double w1, Vector4 colour, bool top = true)
        {
            if (w1 <= w0)
            {
                return;
            }

            MeshData mesh = _meshes.Solid;
            mesh.AddFlatQuad(At(u0, v0, w0), At(u1, v0, w0), At(u1, v0, w1), At(u0, v0, w1), colour);
            mesh.AddFlatQuad(At(u1, v0, w0), At(u1, v1, w0), At(u1, v1, w1), At(u1, v0, w1), colour);
            mesh.AddFlatQuad(At(u1, v1, w0), At(u0, v1, w0), At(u0, v1, w1), At(u1, v1, w1), colour);
            mesh.AddFlatQuad(At(u0, v1, w0), At(u0, v0, w0), At(u0, v0, w1), At(u0, v1, w1), colour);
            if (top)
            {
                Quad(u0, u1, v0, v1, w1, colour);
            }
        }

        /// <summary>A pitched roof with overhanging eaves, and the walls' triangles under it.</summary>
        public void Gable(
            double u0, double u1, double v0, double v1, double eaves, double rise, bool across, Vector4 roof, Vector4 walls)
        {
            const double Over = 0.35;
            MeshData mesh = _meshes.Solid;

            // Worked out for a ridge along u; for one along v, the same turned a quarter.
            double length = across ? u1 - u0 : v1 - v0, span = across ? v1 - v0 : u1 - u0;
            Vector3 P(double a, double b, double w) => across ? At(u0 + a, v0 + b, w) : At(u1 - b, v0 + a, w);
            double low = eaves - (Over * rise / (span / 2)), ridge = eaves + rise;
            mesh.AddFlatQuad(P(-Over, -Over, low), P(length + Over, -Over, low), P(length + Over, span / 2, ridge), P(-Over, span / 2, ridge), roof);
            mesh.AddFlatQuad(P(length + Over, span + Over, low), P(-Over, span + Over, low), P(-Over, span / 2, ridge), P(length + Over, span / 2, ridge), roof);
            mesh.AddFlatTriangle(P(0, span, eaves), P(0, 0, eaves), P(0, span / 2, ridge), walls);
            mesh.AddFlatTriangle(P(length, 0, eaves), P(length, span, eaves), P(length, span / 2, ridge), walls);
        }

        /// <summary>One tooth of a saw-tooth roof, rising from <paramref name="u0"/> to <paramref name="u1"/>.</summary>
        public void Tooth(double u0, double u1, double eaves, double rise, Vector4 roof, Vector4 walls)
        {
            MeshData mesh = _meshes.Solid;
            double top = eaves + rise;
            mesh.AddFlatQuad(At(u0, 0, eaves), At(u1, 0, top), At(u1, Depth, top), At(u0, Depth, eaves), roof);
            mesh.AddFlatQuad(At(u1, 0, eaves), At(u1, Depth, eaves), At(u1, Depth, top), At(u1, 0, top), walls);
            mesh.AddFlatTriangle(At(u0, 0, eaves), At(u1, 0, eaves), At(u1, 0, top), walls);
            mesh.AddFlatTriangle(At(u1, Depth, eaves), At(u0, Depth, eaves), At(u1, Depth, top), walls);
        }

        /// <summary>A rectangle just proud of a wall, such as a door.</summary>
        public void Panel(Face face, double wall, double from, double to, double w0, double w1, Vector4 colour) =>
            Flat(_meshes.Solid, face, wall, from, to, w0, w1, colour);

        /// <summary>A window on a wall.</summary>
        public void Glaze(Face face, double wall, double from, double to, double w0, double w1) =>
            Flat(_meshes.Glass, face, wall, from, to, w0, w1, BuildingMeshBuilder.Glass);

        /// <summary>A band of glass right round the building.</summary>
        public void Band(double w0, double w1, double margin)
        {
            Glaze(Face.Front, 0, margin, Width - margin, w0, w1);
            Glaze(Face.Back, Depth, margin, Width - margin, w0, w1);
            Glaze(Face.Left, 0, margin, Depth - margin, w0, w1);
            Glaze(Face.Right, Width, margin, Depth - margin, w0, w1);
        }

        /// <summary>An upright eight-sided column, closed at the top.</summary>
        public void Stack(double u, double v, double radius, double w0, double w1, Vector4 colour)
        {
            const int Sides = 8;
            Vector3 P(int i, double w) => At(
                u + (radius * Math.Cos(i * Math.Tau / Sides)), v + (radius * Math.Sin(i * Math.Tau / Sides)), w);
            for (int i = 0; i < Sides; i++)
            {
                _meshes.Solid.AddFlatQuad(P(i, w0), P(i + 1, w0), P(i + 1, w1), P(i, w1), colour);
                _meshes.Solid.AddFlatTriangle(At(u, v, w1), P(i, w1), P(i + 1, w1), colour);
            }
        }

        // A rectangle on a wall, running from one place to another along it. "wall" is the v of a front or back
        // wall, or the u of a left or right one.
        private void Flat(MeshData mesh, Face face, double wall, double from, double to, double w0, double w1, Vector4 colour)
        {
            if (to <= from || w1 <= w0)
            {
                return;
            }

            const double Proud = 0.06;
            (Vector3 a, Vector3 b, Vector3 c, Vector3 d) = face switch
            {
                Face.Front => (At(from, wall - Proud, w0), At(to, wall - Proud, w0), At(to, wall - Proud, w1), At(from, wall - Proud, w1)),
                Face.Back => (At(to, wall + Proud, w0), At(from, wall + Proud, w0), At(from, wall + Proud, w1), At(to, wall + Proud, w1)),
                Face.Left => (At(wall - Proud, to, w0), At(wall - Proud, from, w0), At(wall - Proud, from, w1), At(wall - Proud, to, w1)),
                _ => (At(wall + Proud, from, w0), At(wall + Proud, to, w0), At(wall + Proud, to, w1), At(wall + Proud, from, w1)),
            };
            mesh.AddFlatQuad(a, b, c, d, colour);
        }
    }
}
