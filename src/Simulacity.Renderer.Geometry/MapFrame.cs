using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// Turns simulation coordinates (x east, y north, z up, in metres) into view coordinates (decision 0033):
/// y up, -z north, with the origin in the middle of the map at sea level, so single-precision numbers stay
/// accurate on big maps.
/// </summary>
/// <remarks>
/// A simulation heading (radians counter-clockwise from east) is the rotation about view +y of a model that
/// faces +x. A model that faces -z, as Godot's convention has it, needs the heading less a quarter turn.
/// </remarks>
public sealed class MapFrame
{
    public MapFrame(LandSnapshot land)
    {
        ArgumentNullException.ThrowIfNull(land);
        Width = land.Width * land.CellSize;
        Depth = land.Height * land.CellSize;
    }

    /// <summary>The map's size from west to east, in metres.</summary>
    public double Width { get; }

    /// <summary>The map's size from south to north, in metres.</summary>
    public double Depth { get; }

    public Vector3 ToView(Position position) => ToView(position.X, position.Y, position.Z);

    public Vector3 ToView(double x, double y, double z) =>
        new((float)(x - (Width / 2)), (float)z, (float)((Depth / 2) - y));

    public Position ToSimulation(Vector3 view) =>
        new(view.X + (Width / 2), (Depth / 2) - view.Z, view.Y);
}
