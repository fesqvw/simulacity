using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Crossings: the markings on the road, and at those with a walk light a post past each kerb showing a red or a
/// green lamp for people.
/// </summary>
public partial class CrossingLayer : RenderLayer
{
    private const double PostHeight = 2.5;

    private readonly Material _structures = Meshes.VertexColoured(roughness: 0.85f);
    private readonly Material _litRed = Lamp(RoadColours.Red, lit: true);
    private readonly Material _litGreen = Lamp(RoadColours.Green, lit: true);
    private readonly Material _darkRed = Lamp(RoadColours.Red, lit: false);
    private readonly Material _darkGreen = Lamp(RoadColours.Green, lit: false);
    private readonly SphereMesh _bulb = new() { Radius = 0.22f, Height = 0.44f, RadialSegments = 10, Rings = 5 };

    private readonly Node3D _crossings = new() { Name = "Crossings" };
    private readonly Dictionary<(int Segment, bool AtStart), List<(MeshInstance3D Red, MeshInstance3D Green)>> _lights = [];
    private HashSet<(int, bool, CrossingKindSnapshot, double)> _built = [];

    protected override void OnInitialized() => AddChild(_crossings);

    public override void Apply(SnapshotUpdate update)
    {
        CrossingSnapshot[] crossings = [.. update.Current.Roads.Nodes.SelectMany(node => node.Crossings ?? [])];
        var wanted = crossings.Select(c => (c.Segment, c.AtStart, c.Kind, c.Distance)).ToHashSet();

        // Signals change how a crossing is marked without the roads changing.
        if (update.RoadsChanged || !wanted.SetEquals(_built))
        {
            _built = wanted;
            Build(update);
        }

        foreach (CrossingSnapshot crossing in crossings)
        {
            foreach ((MeshInstance3D red, MeshInstance3D green) in _lights.GetValueOrDefault((crossing.Segment, crossing.AtStart)) ?? [])
            {
                red.MaterialOverride = crossing.Walk ? _darkRed : _litRed;
                green.MaterialOverride = crossing.Walk ? _litGreen : _darkGreen;
            }
        }
    }

    private void Build(SnapshotUpdate update)
    {
        _lights.Clear();
        foreach (Node child in _crossings.GetChildren())
        {
            _crossings.RemoveChild(child);
            child.QueueFree();
        }

        var layout = new RoadLayout(update.Current.Roads);
        MapFrame frame = update.Frame;
        var marks = new MeshData();
        var posts = new MeshData();
        foreach (CrossingPlacement crossing in CrossingMarks.Place(layout, update.Current.Roads))
        {
            CrossingMarks.Add(marks, frame, update.Terrain, crossing);
            if (crossing.Kind != CrossingKindSnapshot.Signalled)
            {
                continue;
            }

            var lamps = new List<(MeshInstance3D, MeshInstance3D)>();
            foreach (Position foot in CrossingMarks.Posts(crossing, update.Terrain))
            {
                Solids.AddBox(posts, frame, foot with { Z = foot.Z - 0.3 }, crossing.Heading, 0.14, 0.14, PostHeight + 0.3, RoadColours.Rail);
                Solids.AddBox(posts, frame, foot with { Z = foot.Z + PostHeight - 0.95 }, crossing.Heading, 0.3, 0.3, 0.95, RoadColours.TunnelMouth);
                lamps.Add((Bulb(foot with { Z = foot.Z + PostHeight - 0.22 }), Bulb(foot with { Z = foot.Z + PostHeight - 0.72 })));
            }

            _lights[(crossing.Segment, crossing.AtStart)] = lamps;
        }

        _crossings.AddChild(Meshes.Instance(marks, _structures));
        _crossings.AddChild(Meshes.Instance(posts, _structures));

        MeshInstance3D Bulb(Position at)
        {
            var bulb = new MeshInstance3D { Mesh = _bulb, Position = Meshes.ToGodot(frame.ToView(at)) };
            _crossings.AddChild(bulb);
            return bulb;
        }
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
}
