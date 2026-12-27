using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The colours that tell kinds apart, the same as the console renderer's (decisions 0018 and 0019). Draw
/// buildings and agents with these, so that they match the key on screen.
/// </summary>
public static class KeyColours
{
    public static Vector4 Residential { get; } = Rgb(0x00, 0x87, 0xff);

    public static Vector4 Commercial { get; } = Rgb(0xaf, 0x00, 0xaf);

    public static Vector4 Industrial { get; } = Rgb(0xd7, 0x00, 0x00);

    public static Vector4 Person { get; } = Rgb(0xff, 0xff, 0x00);

    public static Vector4 Vehicle { get; } = Rgb(0x00, 0xff, 0xff);

    public static Vector4 HeldUpVehicle { get; } = Rgb(0xff, 0x87, 0x00);

    public static Vector4 Of(BuildingKind kind) => kind switch
    {
        BuildingKind.Commercial => Commercial,
        BuildingKind.Industrial => Industrial,
        _ => Residential,
    };

    public static Vector4 Of(AgentSnapshot agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return agent.Kind == AgentSnapshotKind.Person ? Person : agent.IsBlocked ? HeldUpVehicle : Vehicle;
    }

    private static Vector4 Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f, 1);
}
