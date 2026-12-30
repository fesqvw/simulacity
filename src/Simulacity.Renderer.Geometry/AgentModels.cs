using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// Simple procedural shapes for agents, facing +x with +y up and +z to their right. A vehicle has its front
/// bumper at the origin, on the ground, and is <see cref="VehicleLength"/> long; a person stands at the origin.
/// White parts take the colour given to each instance.
/// </summary>
public static class AgentModels
{
    /// <summary>
    /// The size a car is drawn at, a little smaller than the room the simulation gives it, so that cars passing
    /// close in junctions cover less of each other (decision 0074).
    /// </summary>
    public const float VehicleLength = 4;
    public const float VehicleWidth = 1.7f;

    // The length the simulation usually gives a car, and the size its shape below is laid out in.
    private const float SimulatedLength = 4.5f;
    private const float ShapeWidth = 1.8f;

    /// <summary>The length to draw a car that the simulation has at some length.</summary>
    public static double CarLength(double simulated) => simulated * VehicleLength / SimulatedLength;

    public const float BusLength = 12;
    public const float BusWidth = 2.4f;

    /// <summary>The length and width of one of the two sections a tram is drawn in.</summary>
    public const float TramSectionLength = 15;
    public const float TramWidth = 2.65f;

    /// <summary>How wide a train is; two tracks 3.25 m apart leave room to pass.</summary>
    public const float TrainWidth = 2.9f;

    /// <summary>About how long one carriage of a train is, in metres.</summary>
    public const float TrainCarLength = 18;

    private static readonly Vector4 White = new(1, 1, 1, 1);
    private static readonly Vector4 Glass = new(0.16f, 0.21f, 0.27f, 1);
    private static readonly Vector4 Rubber = new(0.07f, 0.07f, 0.08f, 1);
    private static readonly Vector4 Headlight = new(0.97f, 0.95f, 0.78f, 1);
    private static readonly Vector4 Skin = new(0.82f, 0.62f, 0.48f, 1);

    /// <summary>The painted panels of a car.</summary>
    public static MeshData CarPaint()
    {
        var mesh = new MeshData();
        float half = ShapeWidth / 2;
        Box(mesh, new(-SimulatedLength, 0.32f, -half), new(0, 0.82f, half), White);
        Box(mesh, new(-3.35f, 1.34f, -half + 0.12f), new(-1.85f, 1.46f, half - 0.12f), White);
        return Shrunk(mesh);
    }

    /// <summary>Its windows, wheels and headlights.</summary>
    public static MeshData CarTrim()
    {
        var mesh = new MeshData();
        float half = ShapeWidth / 2;

        // The cabin is glass, sloping in front and behind, under the painted roof.
        Frustum(mesh, new(-3.85f, -1.2f), new(-3.35f, -1.85f), 0.82f, 1.34f, half - 0.08f, half - 0.12f, Glass);
        foreach (float x in (float[])[-0.85f, -3.6f])
        {
            foreach (float z in (float[])[-half - 0.02f, half - 0.22f])
            {
                Box(mesh, new(x - 0.35f, 0, z), new(x + 0.35f, 0.58f, z + 0.24f), Rubber);
            }
        }

        Box(mesh, new(-0.04f, 0.55f, -half + 0.12f), new(0.02f, 0.72f, -half + 0.5f), Headlight);
        Box(mesh, new(-0.04f, 0.55f, half - 0.5f), new(0.02f, 0.72f, half - 0.12f), Headlight);
        return Shrunk(mesh);
    }

    /// <summary>The rear lamps, which light up when braking.</summary>
    public static MeshData CarLamps()
    {
        var mesh = new MeshData();
        float half = ShapeWidth / 2;
        float back = -SimulatedLength;
        Box(mesh, new(back - 0.03f, 0.58f, -half + 0.1f), new(back + 0.04f, 0.78f, -half + 0.55f), White);
        Box(mesh, new(back - 0.03f, 0.58f, half - 0.55f), new(back + 0.04f, 0.78f, half - 0.1f), White);

        // A high lamp too, so braking shows from above.
        Box(mesh, new(-3.42f, 1.43f, -0.3f), new(-3.3f, 1.49f, 0.3f), White);
        return Shrunk(mesh);
    }

    private static MeshData Shrunk(MeshData mesh)
    {
        var scale = new Vector3(VehicleLength / SimulatedLength, 1, VehicleWidth / ShapeWidth);
        for (int i = 0; i < mesh.Positions.Count; i++)
        {
            mesh.Positions[i] *= scale;

            // A sloping face leans differently once squashed.
            mesh.Normals[i] = Vector3.Normalize(mesh.Normals[i] / scale);
        }

        return mesh;
    }

    /// <summary>The painted panels of a bus: its skirt, the posts between its windows and its roof.</summary>
    public static MeshData BusPaint()
    {
        var mesh = new MeshData();
        float half = BusWidth / 2;
        Box(mesh, new(-BusLength, 0.4f, -half), new(0, 1.35f, half), White);
        for (float x = -BusLength; x <= 0; x += (BusLength - 0.25f) / 5)
        {
            Box(mesh, new(x, 1.35f, -half), new(x + 0.25f, 2.45f, half), White);
        }

        Box(mesh, new(-BusLength, 2.45f, -half), new(0, 2.85f, half), White);
        return mesh;
    }

    /// <summary>Its windows, wheels and headlights, and a white patch on the roof that shows it from above.</summary>
    public static MeshData BusTrim()
    {
        var mesh = new MeshData();
        float half = BusWidth / 2;
        Box(mesh, new(-BusLength + 0.1f, 1.35f, -half + 0.05f), new(0.02f, 2.45f, half - 0.05f), Glass);
        foreach (float x in (float[])[-2.2f, -9.4f])
        {
            foreach (float z in (float[])[-half - 0.02f, half - 0.3f])
            {
                Box(mesh, new(x - 0.5f, 0, z), new(x + 0.5f, 0.9f, z + 0.32f), Rubber);
            }
        }

        Box(mesh, new(-BusLength + 2, 2.85f, -0.55f), new(-2, 2.95f, 0.55f), new Vector4(0.92f, 0.92f, 0.9f, 1));
        Box(mesh, new(-0.02f, 0.65f, -half + 0.15f), new(0.05f, 0.9f, -half + 0.65f), Headlight);
        Box(mesh, new(-0.02f, 0.65f, half - 0.65f), new(0.05f, 0.9f, half - 0.15f), Headlight);
        return mesh;
    }

    /// <summary>A bus's rear lamps.</summary>
    public static MeshData BusLamps()
    {
        var mesh = new MeshData();
        float half = BusWidth / 2;
        Box(mesh, new(-BusLength - 0.03f, 0.75f, -half + 0.15f), new(-BusLength + 0.04f, 1.05f, -half + 0.6f), White);
        Box(mesh, new(-BusLength - 0.03f, 0.75f, half - 0.6f), new(-BusLength + 0.04f, 1.05f, half - 0.15f), White);
        return mesh;
    }

    /// <summary>The painted panels of one section of a tram: a deep skirt, its window posts and roof.</summary>
    public static MeshData TramPaint()
    {
        var mesh = new MeshData();
        float half = TramWidth / 2;
        const float back = -TramSectionLength + 0.35f; // A gap for the joint.
        Box(mesh, new(back, 0.3f, -half), new(0, 1.15f, half), White);
        for (float x = back; x <= 0; x += (-back - 0.2f) / 8)
        {
            Box(mesh, new(x, 1.15f, -half), new(x + 0.2f, 2.75f, half), White);
        }

        Box(mesh, new(back, 2.75f, -half), new(0, 3.2f, half), White);
        return mesh;
    }

    /// <summary>A section's windows, bogie, the joint behind it, and its roof gear with the collector on top.</summary>
    public static MeshData TramTrim()
    {
        var mesh = new MeshData();
        float half = TramWidth / 2;
        const float back = -TramSectionLength + 0.35f;
        var dark = new Vector4(0.2f, 0.21f, 0.23f, 1);
        Box(mesh, new(back + 0.1f, 1.15f, -half + 0.05f), new(0.02f, 2.75f, half - 0.05f), Glass);
        Box(mesh, new(-TramSectionLength, 0.5f, -half + 0.3f), new(back, 2.9f, half - 0.3f), Rubber);
        Box(mesh, new(-9.5f, 0, -half + 0.25f), new(-5.5f, 0.3f, half - 0.25f), Rubber);
        Box(mesh, new(-11, 3.2f, -0.8f), new(-4, 3.5f, 0.8f), dark);
        Box(mesh, new(-7.6f, 3.5f, -0.06f), new(-7.45f, 4.3f, 0.06f), dark);
        Box(mesh, new(-7.9f, 4.3f, -0.9f), new(-7.2f, 4.4f, 0.9f), dark);
        Box(mesh, new(-0.02f, 0.6f, -half + 0.2f), new(0.05f, 0.85f, -half + 0.7f), Headlight);
        Box(mesh, new(-0.02f, 0.6f, half - 0.7f), new(0.05f, 0.85f, half - 0.2f), Headlight);
        return mesh;
    }

    /// <summary>A tram's rear lamps.</summary>
    public static MeshData TramLamps()
    {
        var mesh = new MeshData();
        float half = TramWidth / 2;
        const float back = -TramSectionLength;
        Box(mesh, new(back - 0.03f, 0.75f, -half + 0.3f), new(back + 0.04f, 1.05f, -half + 0.75f), White);
        Box(mesh, new(back - 0.03f, 0.75f, half - 0.75f), new(back + 0.04f, 1.05f, half - 0.3f), White);
        return mesh;
    }

    /// <summary>The painted body of one carriage of a train, a metre long, from 0 back to -1: it is stretched to fit.</summary>
    public static MeshData TrainPaint()
    {
        var mesh = new MeshData();
        float half = TrainWidth / 2;
        Box(mesh, new(-1, 0.6f, -half), new(0, 1.7f, half), White);
        Box(mesh, new(-1, 2.9f, -half), new(0, 3.7f, half), White);
        foreach (float x in (float[])[-1, -0.76f, -0.52f, -0.28f, -0.04f])
        {
            Box(mesh, new(x, 1.7f, -half), new(x + 0.04f, 2.9f, half), White);
        }

        return mesh;
    }

    /// <summary>A carriage's windows, bogies and roof gear, to the same size.</summary>
    public static MeshData TrainTrim()
    {
        var mesh = new MeshData();
        float half = TrainWidth / 2;
        var dark = new Vector4(0.2f, 0.21f, 0.23f, 1);
        Box(mesh, new(-0.99f, 1.7f, -half + 0.05f), new(-0.01f, 2.9f, half - 0.05f), Glass);
        Box(mesh, new(-0.92f, 0.15f, -half + 0.2f), new(-0.7f, 0.6f, half - 0.2f), Rubber);
        Box(mesh, new(-0.3f, 0.15f, -half + 0.2f), new(-0.08f, 0.6f, half - 0.2f), Rubber);
        Box(mesh, new(-0.8f, 3.7f, -0.9f), new(-0.2f, 3.95f, 0.9f), dark);
        return mesh;
    }

    /// <summary>A person's body and legs, in their own colour.</summary>
    public static MeshData PersonBody()
    {
        var mesh = new MeshData();
        Box(mesh, new(-0.14f, 0, -0.2f), new(0.14f, 0.8f, -0.03f), new Vector4(0.55f, 0.55f, 0.6f, 1));
        Box(mesh, new(-0.14f, 0, 0.03f), new(0.14f, 0.8f, 0.2f), new Vector4(0.55f, 0.55f, 0.6f, 1));
        Box(mesh, new(-0.17f, 0.8f, -0.26f), new(0.17f, 1.45f, 0.26f), White);
        return mesh;
    }

    public static MeshData PersonHead()
    {
        var mesh = new MeshData();
        Box(mesh, new(-0.14f, 1.47f, -0.14f), new(0.14f, 1.77f, 0.14f), Skin);
        return mesh;
    }

    // A box between two corners, without its underside.
    private static void Box(MeshData mesh, Vector3 min, Vector3 max, Vector4 colour)
    {
        Vector3 P(int x, int y, int z) => new(x == 0 ? min.X : max.X, y == 0 ? min.Y : max.Y, z == 0 ? min.Z : max.Z);
        mesh.AddFlatQuad(P(0, 1, 1), P(1, 1, 1), P(1, 1, 0), P(0, 1, 0), colour); // Top.
        mesh.AddFlatQuad(P(1, 0, 1), P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), colour); // Front.
        mesh.AddFlatQuad(P(0, 0, 0), P(0, 0, 1), P(0, 1, 1), P(0, 1, 0), colour); // Back.
        mesh.AddFlatQuad(P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1), colour); // Right.
        mesh.AddFlatQuad(P(1, 0, 0), P(0, 0, 0), P(0, 1, 0), P(1, 1, 0), colour); // Left.
    }

    // A box whose ends lean in: x from bottom.X to bottom.Y at the bottom, and from top.X to top.Y at the top.
    private static void Frustum(
        MeshData mesh, Vector2 bottom, Vector2 top, float low, float high, float lowHalf, float highHalf, Vector4 colour)
    {
        Vector3 b00 = new(bottom.X, low, -lowHalf), b10 = new(bottom.Y, low, -lowHalf), b11 = new(bottom.Y, low, lowHalf), b01 = new(bottom.X, low, lowHalf);
        Vector3 t00 = new(top.X, high, -highHalf), t10 = new(top.Y, high, -highHalf), t11 = new(top.Y, high, highHalf), t01 = new(top.X, high, highHalf);
        mesh.AddFlatQuad(t01, t11, t10, t00, colour);
        mesh.AddFlatQuad(b11, b10, t10, t11, colour);
        mesh.AddFlatQuad(b00, b01, t01, t00, colour);
        mesh.AddFlatQuad(b01, b11, t11, t01, colour);
        mesh.AddFlatQuad(b10, b00, t00, t10, colour);
    }
}
