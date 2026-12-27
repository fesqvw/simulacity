using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// The surfaces where roads meet, bend and end, and traffic signals: a pole and lamps for each road into a
/// signalled junction, and its stop line in the colour of its light.
/// </summary>
public partial class JunctionLayer : RenderLayer
{
    private readonly Material _surface = Meshes.VertexColoured();
    private readonly Material _structures = Meshes.VertexColoured(roughness: 0.85f);
    private readonly Material _litRed = Lamp(RoadColours.Red, lit: true);
    private readonly Material _litGreen = Lamp(RoadColours.Green, lit: true);
    private readonly Material _darkRed = Lamp(RoadColours.Red, lit: false);
    private readonly Material _darkGreen = Lamp(RoadColours.Green, lit: false);
    private readonly SphereMesh _bulb = new() { Radius = 0.36f, Height = 0.72f, RadialSegments = 12, Rings = 6 };

    private readonly MeshInstance3D _surfaceMesh = new() { Name = "Surface" };
    private readonly MeshInstance3D _structureMesh = new() { Name = "Structures" };
    private readonly Node3D _signalNodes = new() { Name = "Signals" };
    private readonly Dictionary<(int Segment, bool AtStart), Light> _lights = [];
    private RoadLayout? _layout;

    protected override void OnInitialized()
    {
        AddChild(_surfaceMesh);
        AddChild(_structureMesh);
        AddChild(_signalNodes);
    }

    public override void Apply(SnapshotUpdate update)
    {
        if (update.RoadsChanged || _layout is null)
        {
            _layout = new RoadLayout(update.Current.Roads);
            RoadMeshes meshes = RoadMeshBuilder.BuildJunctions(_layout, update.Terrain, update.Frame);
            Meshes.Fill(_surfaceMesh, meshes.Surface, _surface);
            Meshes.Fill(_structureMesh, meshes.Structures, _structures);
            ClearSignals();
        }

        var states = update.Current.Roads.Nodes
            .SelectMany(node => node.Signals ?? [])
            .ToDictionary(light => (light.Segment, light.AtStart), light => light.IsGreen);

        // Signals can be switched on and off without the roads changing.
        if (!states.Keys.ToHashSet().SetEquals(_lights.Keys))
        {
            ClearSignals();
            foreach (SignalPlacement placement in RoadFurniture.Signals(_layout, update.Current.Roads, update.Terrain))
            {
                _lights[(placement.Segment, placement.AtStart)] = AddSignal(placement, update);
            }

            // A light on a road in a tunnel isn't drawn, but is remembered so this isn't redone every time.
            foreach ((int Segment, bool AtStart) key in states.Keys)
            {
                _lights.TryAdd(key, default);
            }
        }

        foreach (((int Segment, bool AtStart) key, Light light) in _lights)
        {
            if (light.Red is not null)
            {
                bool green = states[key];
                light.Red.MaterialOverride = green ? _darkRed : _litRed;
                light.Green!.MaterialOverride = green ? _litGreen : _darkGreen;
                light.StopLine!.MaterialOverride = green ? _litGreen : _litRed;
            }
        }
    }

    private void ClearSignals()
    {
        _lights.Clear();
        foreach (Node child in _signalNodes.GetChildren())
        {
            _signalNodes.RemoveChild(child);
            child.QueueFree();
        }
    }

    private Light AddSignal(SignalPlacement placement, SnapshotUpdate update)
    {
        MapFrame frame = update.Frame;
        var pole = new MeshData();
        Position foot = placement.Foot;
        Solids.AddBox(pole, frame, foot with { Z = foot.Z - 0.5 }, placement.Facing, 0.22, 0.22, 4.3, RoadColours.Rail);
        Solids.AddBox(
            pole, frame, foot with { Z = foot.Z + 3.6 }, placement.Facing, 0.45, 0.45, 1.7, RoadColours.TunnelMouth);
        _signalNodes.AddChild(Meshes.Instance(pole, _structures));

        var line = new MeshData();
        IReadOnlyList<Position> c = placement.StopLine;
        Draping.AddQuad(line, frame, update.Terrain, c[0], c[1], c[2], c[3], RoadDimensions.MarkingLift + 0.01, RoadColours.Marking);
        MeshInstance3D stopLine = Meshes.Instance(line, _litRed);
        _signalNodes.AddChild(stopLine);

        // The lamps stick out of both faces of the head and its top, so the light shows from any side.
        MeshInstance3D Bulb(double up)
        {
            var bulb = new MeshInstance3D
            {
                Mesh = _bulb,
                Position = Meshes.ToGodot(frame.ToView(foot with { Z = foot.Z + up })),
                Scale = Vector3.One,
            };
            _signalNodes.AddChild(bulb);
            return bulb;
        }

        return new Light(Bulb(4.85), Bulb(4.05), stopLine);
    }

    private static StandardMaterial3D Lamp(System.Numerics.Vector4 colour, bool lit)
    {
        float dim = lit ? 1 : 0.22f;
        return new StandardMaterial3D
        {
            AlbedoColor = new Color(colour.X * dim, colour.Y * dim, colour.Z * dim),
            EmissionEnabled = lit,
            Emission = new Color(colour.X, colour.Y, colour.Z),
            ShadingMode = lit ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
        };
    }

    private readonly record struct Light(MeshInstance3D? Red, MeshInstance3D? Green, MeshInstance3D? StopLine);
}
