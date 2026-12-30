using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// People and vehicles, drawn with a few MultiMeshes and moved every frame by an <see cref="AgentAnimator"/>.
/// So that they can be made out from far away, they grow a little across and up (never along, so queues keep
/// their gaps), and farther still each gets a dot of its colour that keeps its size on screen.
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

    // A dot facing the camera, a set number of pixels across however far away it is. It grows in as the scale
    // falls below fade.y pixels a metre and is at its full size at fade.x.
    private const string MarkerShader = """
        shader_type spatial;
        render_mode unshaded, skip_vertex_transform, shadows_disabled, cull_disabled;

        uniform float pixels;
        uniform vec3 rim : source_color;
        uniform vec2 fade;

        void vertex() {
            vec3 centre = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
            float away = max(-centre.z, 0.1);
            float scale = VIEWPORT_SIZE.y * 0.5 * abs(PROJECTION_MATRIX[1][1]) / away;
            float shown = 1.0 - smoothstep(fade.x, fade.y, scale);

            // No wider than a few metres, or dots would run together on a huge map.
            float radius = min(pixels * 0.5 * VIEWPORT_SIZE.y / 720.0 / scale, 6.0) * step(0.01, shown) * mix(0.6, 1.0, shown);

            // Drawn nearer the camera, at the same place on screen, so the ground doesn't cut it in half.
            float nearer = 1.0 - min((radius * 2.0 + 3.0) / away, 0.3);
            VERTEX = centre * nearer + vec3(VERTEX.xy * radius * 2.0 * nearer, 0.0);
            NORMAL = vec3(0.0, 0.0, 1.0);
        }

        void fragment() {
            float d = length(UV - 0.5) * 2.0;
            if (d > 1.0) {
                discard;
            }

            ALBEDO = d > 0.7 ? rim : pow(COLOR.rgb, vec3(2.2));
        }
        """;

    private static readonly Color BusColour = new(0.93f, 0.42f, 0.08f);
    private static readonly Color LampOff = new(0.32f, 0.03f, 0.03f);
    private static readonly Color LampOn = new(1.0f, 0.12f, 0.08f);

    private readonly AgentAnimator _animator = new();
    private MultiMesh _paint = null!, _trim = null!, _lamps = null!, _bodies = null!, _heads = null!;
    private MultiMesh _busPaint = null!, _busTrim = null!, _busLamps = null!;
    private MultiMesh _carDots = null!, _personDots = null!, _busDots = null!;
    private MultiMesh _tramPaint = null!, _tramTrim = null!, _tramLamps = null!, _tramDots = null!;

    private MultiMesh _trainPaint = null!, _trainTrim = null!, _trainDots = null!;

    // Where the back of each tram's rear section was last drawn.
    private readonly Dictionary<int, System.Numerics.Vector3> _rearEnds = [];
    private float _vehicleScale = 1;

    // Each line bus's colour and line name, and the labels that show the names over them.
    private readonly Dictionary<int, (Color Colour, string Name)> _lines = [];
    private readonly List<Label3D> _numbers = [];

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
        _busPaint = Add("Buses", AgentModels.BusPaint(), paint, colours: true);
        _busTrim = Add("BusTrim", AgentModels.BusTrim(), trim, colours: false);
        _busLamps = Add("BusLamps", AgentModels.BusLamps(), lamps, colours: true);

        _tramPaint = Add("Trams", AgentModels.TramPaint(), paint, colours: true);
        _tramTrim = Add("TramTrim", AgentModels.TramTrim(), trim, colours: false);
        _tramLamps = Add("TramLamps", AgentModels.TramLamps(), lamps, colours: true);

        _trainPaint = Add("Trains", AgentModels.TrainPaint(), paint, colours: true);
        _trainTrim = Add("TrainTrim", AgentModels.TrainTrim(), trim, colours: false);

        var shader = new Shader { Code = MarkerShader };
        _carDots = AddDots("CarDots", shader, 8, new Color(0.04f, 0.04f, 0.06f));
        _personDots = AddDots("PeopleDots", shader, 6, new Color(1, 1, 1));
        _busDots = AddDots("BusDots", shader, 12, new Color(1, 1, 1));
        _tramDots = AddDots("TramDots", shader, 14, new Color(0.04f, 0.04f, 0.06f));
        _trainDots = AddDots("TrainDots", shader, 16, new Color(1, 1, 1));
    }

    public override void Apply(SnapshotUpdate update)
    {
        _vehicleScale = (float)(AgentModels.CarLength(update.Current.VehicleLength) / AgentModels.VehicleLength);
        _animator.Apply(update, RenderContext.Now);
        Dictionary<int, LineSnapshot> lines = update.Current.Transit.Lines.ToDictionary(line => line.Id);
        foreach (AgentSnapshot agent in update.Current.Agents)
        {
            if (agent.Line is { } id && lines.TryGetValue(id, out LineSnapshot? line))
            {
                _lines[agent.Id] = (Meshes.ToGodot(TransitGeometry.Colour(line.Colour)), line.Name);
            }
        }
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
        int buses = Drawn.Count(pose => pose.Kind == AgentSnapshotKind.Bus);
        Grow(vehicles, _paint, _trim, _lamps, _carDots);
        Grow(buses, _busPaint, _busTrim, _busLamps, _busDots);
        int trams = Drawn.Count(pose => pose.Kind == AgentSnapshotKind.Tram);
        Grow(2 * trams, _tramPaint, _tramTrim);
        Grow(trams, _tramLamps, _tramDots);
        int trains = Drawn.Count(pose => pose.Kind == AgentSnapshotKind.Train);
        int carriages = Drawn.Where(pose => pose.Kind == AgentSnapshotKind.Train).Sum(Carriages);
        Grow(carriages, _trainPaint, _trainTrim);
        Grow(trains, _trainDots);
        Grow(Drawn.Count - vehicles - buses - trams - trains, _bodies, _heads, _personDots);

        // Pixels a metre at one metre from the camera.
        Camera3D camera = Context.Camera;
        Vector3 eye = camera.GlobalPosition;
        float focal = GetViewport().GetVisibleRect().Size.Y * 0.5f / MathF.Tan(Mathf.DegToRad(camera.Fov) / 2);
        int car = 0, person = 0, bus = 0, tram = 0, train = 0, carriage = 0, number = 0;
        foreach (AgentPose pose in Drawn)
        {
            if (pose is { Kind: AgentSnapshotKind.Train, Body: { } body })
            {
                bool onLine = _lines.TryGetValue(pose.Id, out (Color Colour, string Name) its);
                Color colour = onLine ? its.Colour : BusColour;
                Vector3 middle = DrawTrain(update.Frame, body, Carriages(pose), colour, ref carriage);
                _trainDots.SetInstanceTransform(train, new Transform3D(Basis.Identity, middle + Vector3.Up));
                _trainDots.SetInstanceColor(train, colour);
                if (onLine)
                {
                    Number(number++, its.Name, middle + new Vector3(0, 7, 0));
                }

                train++;
                continue;
            }

            Transform3D transform = Place(update.Frame, pose);
            float scale = focal / Math.Max(eye.DistanceTo(transform.Origin), 1);
            float far = 1 - Mathf.SmoothStep(2, 7, scale);
            if (pose.Kind == AgentSnapshotKind.Vehicle)
            {
                Vector3 middle = transform.Origin - (transform.Basis.X * AgentModels.VehicleLength * _vehicleScale / 2);
                _carDots.SetInstanceTransform(car, new Transform3D(Basis.Identity, middle + Vector3.Up));
                _carDots.SetInstanceColor(car, CarColours[pose.Id % CarColours.Length]);

                // Across and up only: the widest still keeps within its lane.
                float along = pose.Length > 0 ? (float)pose.Length / AgentModels.VehicleLength : _vehicleScale;
                transform = transform.ScaledLocal(new Vector3(along, 1 + (0.5f * far), 1 + (0.45f * far)));
                _paint.SetInstanceTransform(car, transform);
                _trim.SetInstanceTransform(car, transform);
                _lamps.SetInstanceTransform(car, transform);
                _paint.SetInstanceColor(car, CarColours[pose.Id % CarColours.Length]);
                _lamps.SetInstanceColor(car, pose.Braking ? LampOn : LampOff);
                car++;
            }
            else if (pose.Kind == AgentSnapshotKind.Bus)
            {
                float length = (float)pose.Length;
                Vector3 middle = transform.Origin - (transform.Basis.X * length / 2);
                _busDots.SetInstanceTransform(bus, new Transform3D(Basis.Identity, middle + Vector3.Up));
                bool onLine = _lines.TryGetValue(pose.Id, out (Color Colour, string Name) its);
                Color colour = onLine ? its.Colour : BusColour;
                _busDots.SetInstanceColor(bus, colour);
                if (onLine)
                {
                    Number(number++, its.Name, middle + new Vector3(0, 4.5f, 0));
                }

                transform = transform.ScaledLocal(new Vector3(length / AgentModels.BusLength, 1 + (0.4f * far), 1 + (0.25f * far)));
                _busPaint.SetInstanceTransform(bus, transform);
                _busTrim.SetInstanceTransform(bus, transform);
                _busLamps.SetInstanceTransform(bus, transform);
                _busPaint.SetInstanceColor(bus, colour);
                _busLamps.SetInstanceColor(bus, pose.Braking ? LampOn : LampOff);
                bus++;
            }
            else if (pose.Kind == AgentSnapshotKind.Tram)
            {
                float section = (float)pose.Length / 2;
                bool onLine = _lines.TryGetValue(pose.Id, out (Color Colour, string Name) its);
                Color colour = onLine ? its.Colour : BusColour;
                Vector3 joint = transform.Origin - (transform.Basis.X * section);
                System.Numerics.Vector3 rear = TramShape.RearEnd(
                    new(joint.X, joint.Y, joint.Z), new(transform.Basis.X.X, transform.Basis.X.Y, transform.Basis.X.Z),
                    _rearEnds.TryGetValue(pose.Id, out System.Numerics.Vector3 was) ? was : null, section);
                _rearEnds[pose.Id] = rear;

                Vector3 along = (joint - new Vector3(rear.X, rear.Y, rear.Z)).Normalized();
                Vector3 side = along.Cross(Vector3.Up).Normalized();
                var behind = new Transform3D(new Basis(along, side.Cross(along), side), joint);
                var grown = new Vector3(section / AgentModels.TramSectionLength, 1 + (0.4f * far), 1 + (0.25f * far));
                Transform3D front = transform.ScaledLocal(grown);
                behind = behind.ScaledLocal(grown);
                for (int part = 0; part < 2; part++)
                {
                    int index = (2 * tram) + part;
                    _tramPaint.SetInstanceTransform(index, part == 0 ? front : behind);
                    _tramTrim.SetInstanceTransform(index, part == 0 ? front : behind);
                    _tramPaint.SetInstanceColor(index, colour);
                }

                _tramLamps.SetInstanceTransform(tram, behind);
                _tramLamps.SetInstanceColor(tram, pose.Braking ? LampOn : LampOff);
                _tramDots.SetInstanceTransform(tram, new Transform3D(Basis.Identity, joint + Vector3.Up));
                _tramDots.SetInstanceColor(tram, colour);
                if (onLine)
                {
                    Number(number++, its.Name, joint + new Vector3(0, 6, 0));
                }

                tram++;
            }
            else
            {
                _personDots.SetInstanceTransform(person, new Transform3D(Basis.Identity, transform.Origin + Vector3.Up));
                _personDots.SetInstanceColor(person, ShirtColours[pose.Id % ShirtColours.Length]);
                transform = transform.ScaledLocal(new Vector3(1 + (0.8f * far), 1 + (0.5f * far), 1 + (0.8f * far)));
                _bodies.SetInstanceTransform(person, transform);
                _heads.SetInstanceTransform(person, transform);
                _bodies.SetInstanceColor(person, ShirtColours[pose.Id % ShirtColours.Length]);
                person++;
            }
        }

        for (int i = number; i < _numbers.Count; i++)
        {
            _numbers[i].Visible = false;
        }
    }

    private static int Carriages(AgentPose pose) => Math.Max(1, (int)Math.Round(pose.Length / AgentModels.TrainCarLength));

    // A train's carriages, end to end along its track. Returns its middle.
    private Vector3 DrawTrain(MapFrame frame, IReadOnlyList<Position> body, int carriages, Color colour, ref int next)
    {
        var path = new PolylinePath(body);
        double each = path.Length / carriages;
        for (int i = 0; i < carriages; i++, next++)
        {
            Vector3 front = Meshes.ToGodot(frame.ToView(path.At((i + 1) * each - 0.3).Position));
            Vector3 back = Meshes.ToGodot(frame.ToView(path.At((i * each) + 0.3).Position));
            Vector3 along = front - back;
            float length = Math.Max(along.Length(), 0.1f);
            along /= length;
            Vector3 side = along.Cross(Vector3.Up).Normalized();
            var transform = new Transform3D(new Basis(along * length, side.Cross(along), side), front);
            _trainPaint.SetInstanceTransform(next, transform);
            _trainTrim.SetInstanceTransform(next, transform);
            _trainPaint.SetInstanceColor(next, colour);
        }

        return Meshes.ToGodot(frame.ToView(path.At(path.Length / 2).Position));
    }

    // The name of a bus's line over it, the same size on screen from anywhere.
    private void Number(int index, string name, Vector3 at)
    {
        if (index == _numbers.Count)
        {
            var label = new Label3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FixedSize = true,
                PixelSize = 0.0007f,
                FontSize = 30,
                OutlineSize = 12,
                NoDepthTest = true,
                RenderPriority = 4,
                OutlineRenderPriority = 3,
            };
            AddChild(label);
            _numbers.Add(label);
        }

        _numbers[index].Text = name;
        _numbers[index].Position = at;
        _numbers[index].Visible = true;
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
        Show(name, multi);
        return multi;
    }

    private MultiMesh AddDots(string name, Shader shader, float pixels, Color rim)
    {
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("pixels", pixels);
        material.SetShaderParameter("rim", rim);
        material.SetShaderParameter("fade", new Vector2(1.8f, 3.2f));
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new QuadMesh { Material = material },
        };
        // A dot turned to the light would throw a shadow of its own.
        Show(name, multi).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        return multi;
    }

    // Agents move about the whole map, so it is never culled as a whole.
    private MultiMeshInstance3D Show(string name, MultiMesh multi)
    {
        var instance = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = multi,
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
        };
        AddChild(instance);
        return instance;
    }
}
