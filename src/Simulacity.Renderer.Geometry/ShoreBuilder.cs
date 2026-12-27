using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A strip of sand on dry land wherever it meets water, except where a road is in the way.</summary>
public static class ShoreBuilder
{
    /// <summary>How far the sand reaches inland, in metres.</summary>
    public const double Reach = 2.2;

    private const int Pieces = 4;
    private const double Lift = 0.05;
    private static readonly Vector4 Sand = new(0.80f, 0.72f, 0.50f, 1);

    public static MeshData Build(TerrainSurface surface, MapFrame frame, RoadProximity roads)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(roads);

        var mesh = new MeshData();
        double size = surface.CellSize;
        for (int y = 0; y < surface.Height; y++)
        {
            for (int x = 0; x < surface.Width; x++)
            {
                if (surface.IsWater(x, y))
                {
                    continue;
                }

                bool Wet(int i, int j) => i >= 0 && j >= 0 && i < surface.Width && j < surface.Height && surface.IsWater(i, j);

                // Each edge runs with the dry cell on its left.
                void Edge(double fromX, double fromY, double toX, double toY)
                {
                    double alongX = (toX - fromX) / Pieces, alongY = (toY - fromY) / Pieces;
                    double inX = -(toY - fromY) / size * Reach, inY = (toX - fromX) / size * Reach;
                    Vector3 P(double px, double py) => frame.ToView(px, py, surface.HeightAt(px, py) + Lift);
                    for (int k = 0; k < Pieces; k++)
                    {
                        double ax = fromX + (alongX * k), ay = fromY + (alongY * k), bx = ax + alongX, by = ay + alongY;
                        if (!roads.IsNear((ax + bx + inX) / 2, (ay + by + inY) / 2, 4.5))
                        {
                            mesh.AddFlatQuad(P(ax, ay), P(bx, by), P(bx + inX, by + inY), P(ax + inX, ay + inY), Sand);
                        }
                    }
                }

                double w = x * size, s = y * size, e = w + size, n = s + size;
                if (Wet(x, y - 1))
                {
                    Edge(w, s, e, s);
                }

                if (Wet(x + 1, y))
                {
                    Edge(e, s, e, n);
                }

                if (Wet(x, y + 1))
                {
                    Edge(e, n, w, n);
                }

                if (Wet(x - 1, y))
                {
                    Edge(w, n, w, s);
                }
            }
        }

        return mesh;
    }
}
