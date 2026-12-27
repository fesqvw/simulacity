using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// People and vehicles, drawn with a few MultiMeshes and moved every frame by an <see cref="AgentAnimator"/>.
/// </summary>
public partial class AgentLayer : RenderLayer
{
    private static readonly Color[] CarColours =
    [
        new(0.80f, 0.16f, 0.13f), new(0.14f, 0.36f, 0.72f), new(0.92f, 0.92f, 0.90f),
        new(0.95f, 0.72f, 0.12f), new(0.16f, 0.52f, 0.34f), new(0.35f, 0.37f, 0.42f),
    ];

    private static readonly Color[] ShirtColours =
        [new(0.95f, 0.45f, 0.15f), new(0.55f, 0.2f, 0.65f), new(0.1f, 0.65f, 0.7f), new(0.9f, 0.85f, 0.2f)];

    private static readonly Color LampOff = new(0.32f, 0.03f, 0.03f);
    private static readonly Color LampOn = new(1.0f, 0.12f, 0.08f);

    private readonly AgentAnimator _animator = new();
    private MultiMesh _paint = null!, _trim = null!, _lamps = null!, _bodies = null!, _heads = null!;
    private float _vehicleScale = 1;

    /// <summary>What was drawn in the last frame, for recording.</summary>
    public IReadOnlyList<AgentPose> Drawn { get; private set; } = [];

    /// <summary>The simulated time of the last frame, in seconds.</summary>
    public double DrawnTime { get; private set; }

    protected override void OnInitialized()
    {
        StandardMaterial3D paint = Meshes.VertexColoured(0.45f);
        StandardMaterial3D trim = Meshes.VertexColoured(0.6f);
        StandardMaterial3D lamps = Meshes.VertexColoured();
        lamps.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;

        _paint = Add("Cars", AgentModels.CarPaint(), paint, colours: true);
        _trim = Add("CarTrim", AgentModels.CarTrim(), trim, colours: false);
        _lamps = Add("CarLamps", AgentModels.CarLamps(), lamps, colours: true);
        _bodies = Add("People", AgentModels.PersonBody(), paint, colours: true);
        _heads = Add("Heads", AgentModels.PersonHead(), trim, colours: false);
    }

    public override void Apply(SnapshotUpdate update)
    {
        _vehicleScale = (float)(update.Current.VehicleLength / AgentModels.VehicleLength);
        _animator.Apply(update, RenderContext.Now);
    }

    public override void _Process(double delta)
    {
        if (Context.Latest is not { } update)
        {
            return;
        }

        double now = RenderContext.Now;
        Drawn = _animator.Step(now);
        DrawnTime = _animator.TimeAt(now);

        int vehicles = Drawn.Count(pose => pose.Kind == AgentSnapshotKind.Vehicle);
        Grow(vehicles, _paint, _trim, _lamps);
        Grow(Drawn.Count - vehicles, _bodies, _heads);
        int car = 0, person = 0;
        foreach (AgentPose pose in Drawn)
        {
            Transform3D transform = Place(update.Frame, pose);
            if (pose.Kind == AgentSnapshotKind.Vehicle)
            {
                transform = transform.ScaledLocal(new Vector3(_vehicleScale, 1, 1));
                _paint.SetInstanceTransform(car, transform);
                _trim.SetInstanceTransform(car, transform);
                _lamps.SetInstanceTransform(car, transform);
                _paint.SetInstanceColor(car, CarColours[pose.Id % CarColours.Length]);
                _lamps.SetInstanceColor(car, pose.Braking ? LampOn : LampOff);
                car++;
            }
            else
            {
                _bodies.SetInstanceTransform(person, transform);
                _heads.SetInstanceTransform(person, transform);
                _bodies.SetInstanceColor(person, ShirtColours[pose.Id % ShirtColours.Length]);
                person++;
            }
        }
    }

    // The model faces +x; it is turned to face from the back point to the front one.
    private static Transform3D Place(MapFrame frame, AgentPose pose)
    {
        Vector3 front = Meshes.ToGodot(frame.ToView(pose.Front));
        Vector3 forward = front - Meshes.ToGodot(frame.ToView(pose.Back));
        forward = forward.LengthSquared() > 1e-8f ? forward.Normalized() : Vector3.Right;
        Vector3 right = forward.Cross(Vector3.Up);
        right = right.LengthSquared() > 1e-8f ? right.Normalized() : Vector3.Back;
        return new Transform3D(new Basis(forward, right.Cross(forward), right), front);
    }

    private static void Grow(int count, params MultiMesh[] meshes)
    {
        foreach (MultiMesh mesh in meshes)
        {
            if (mesh.InstanceCount < count)
            {
                mesh.InstanceCount = Math.Max(count, Math.Max(16, mesh.InstanceCount * 2));
            }

            mesh.VisibleInstanceCount = count;
        }
    }

    private MultiMesh Add(string name, MeshData data, Material material, bool colours)
    {
        var instance = new MeshInstance3D();
        Meshes.Fill(instance, data, material);
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = colours,
            Mesh = instance.Mesh,
        };
        instance.Free();

        // Agents move about the whole map, so it is never culled as a whole.
        AddChild(new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = multi,
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
        });
        return multi;
    }
}
