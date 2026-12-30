using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>Level crossings: the deck over the tracks, the barriers and the flashing red lamps (decision 0065).</summary>
public partial class LevelCrossingLayer : RenderLayer
{
    private readonly Material _structures = Meshes.VertexColoured(roughness: 0.85f);
    private readonly Material _lit = Lamp(1, lit: true);
    private readonly Material _dark = Lamp(0.25f, lit: false);
    private readonly SphereMesh _bulb = new() { Radius = 0.25f, Height = 0.5f, RadialSegments = 10, Rings = 5 };

    private readonly Node3D _root = new() { Name = "LevelCrossings" };
    private readonly Node3D _barriers = new() { Name = "Barriers" };
    private readonly List<(MeshInstance3D First, MeshInstance3D Second, bool Flashing)> _lamps = [];
    private LevelCrossingSnapshot[] _built = [];
    private double _seconds;

    protected override void OnInitialized()
    {
        AddChild(_root);
        AddChild(_barriers);
    }

    public override void Apply(SnapshotUpdate update)
    {
        LevelCrossingSnapshot[] crossings = [.. update.Current.Roads.LevelCrossings];
        if (!update.RoadsChanged && crossings.SequenceEqual(_built))
        {
            return;
        }

        bool moved = update.RoadsChanged || !crossings.Select(c => c with { State = default }).SequenceEqual(
            _built.Select(c => c with { State = default }));
        _built = crossings;
        if (moved)
        {
            Clear(_root);
            var decks = new MeshData();
            foreach (LevelCrossingSnapshot crossing in crossings)
            {
                bool trams = update.Current.Roads.Segments.Any(segment => segment.Id == crossing.Road
                    && (segment.HasTram || segment.Kind == RoadKindSnapshot.Tramway));
                LevelCrossingShapes.AddDeck(decks, update.Frame, update.Terrain, crossing, trams);
            }

            _root.AddChild(Meshes.Instance(decks, _structures));
        }

        Clear(_barriers);
        _lamps.Clear();
        var arms = new MeshData();
        foreach (LevelCrossingSnapshot crossing in crossings)
        {
            double raised = crossing.State switch
            {
                LevelCrossingStateSnapshot.Open => 1,
                LevelCrossingStateSnapshot.Warning => 0.5,
                _ => 0,
            };
            foreach ((Position foot, double arm) in LevelCrossingShapes.Posts(crossing, update.Terrain))
            {
                LevelCrossingShapes.AddBarrier(arms, update.Frame, foot, arm, LevelCrossingShapes.ArmLength(crossing), raised);
                (Position first, Position second) = LevelCrossingShapes.Lamps(foot, arm);
                _lamps.Add((Bulb(update.Frame, first), Bulb(update.Frame, second), crossing.State != LevelCrossingStateSnapshot.Open));
            }
        }

        _barriers.AddChild(Meshes.Instance(arms, _structures));
        Flash();
    }

    public override void _Process(double delta)
    {
        _seconds += delta;
        Flash();
    }

    // The two lamps of a post show in turn, half a second each.
    private void Flash()
    {
        bool first = (long)(_seconds * 2) % 2 == 0;
        foreach ((MeshInstance3D a, MeshInstance3D b, bool flashing) in _lamps)
        {
            a.MaterialOverride = flashing && first ? _lit : _dark;
            b.MaterialOverride = flashing && !first ? _lit : _dark;
        }
    }

    private MeshInstance3D Bulb(MapFrame frame, Position at)
    {
        var bulb = new MeshInstance3D { Mesh = _bulb, Position = Meshes.ToGodot(frame.ToView(at)) };
        _barriers.AddChild(bulb);
        return bulb;
    }

    private static void Clear(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static StandardMaterial3D Lamp(float brightness, bool lit)
    {
        System.Numerics.Vector4 colour = RoadColours.Red;
        return new StandardMaterial3D
        {
            AlbedoColor = new Color(colour.X * brightness, colour.Y * brightness, colour.Z * brightness),
            EmissionEnabled = lit,
            Emission = new Color(colour.X, colour.Y, colour.Z),
            ShadingMode = lit ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
        };
    }
}
