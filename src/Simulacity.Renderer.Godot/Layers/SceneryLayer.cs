using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Decoration that the simulation doesn't know about: sparse trees on unused ground, and sand along the water.
/// It comes only from the snapshot, so it is the same every time.
/// </summary>
public partial class SceneryLayer : RenderLayer
{
    private readonly Material _material = Meshes.VertexColoured();
    private readonly MeshInstance3D _shore = new() { Name = "Shore" };
    private readonly Dictionary<TreeKind, MultiMeshInstance3D> _trees = [];

    protected override void OnInitialized()
    {
        AddChild(_shore);
        StandardMaterial3D leaves = Meshes.VertexColoured();
        foreach (TreeKind kind in Enum.GetValues<TreeKind>())
        {
            var shape = new MeshInstance3D();
            Meshes.Fill(shape, TreeMeshBuilder.Build(kind), leaves);
            var instance = new MultiMeshInstance3D
            {
                Name = kind.ToString(),
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    Mesh = shape.Mesh,
                },
            };
            shape.Free();
            _trees[kind] = instance;
            AddChild(instance);
        }
    }

    public override void Apply(SnapshotUpdate update)
    {
        if (!update.RoadsChanged && !update.BuildingsChanged)
        {
            return;
        }

        var roads = new RoadProximity(update.Current.Roads);
        Meshes.Fill(_shore, ShoreBuilder.Build(update.Terrain, update.Frame, roads), _material);

        IReadOnlyList<PlacedTree> trees = TreePlacement.Place(update.Terrain, roads, update.Current.Buildings);
        foreach ((TreeKind kind, MultiMeshInstance3D instance) in _trees)
        {
            var ofKind = trees.Where(t => t.Kind == kind).ToList();
            MultiMesh multimesh = instance.Multimesh;
            multimesh.InstanceCount = ofKind.Count;
            for (int i = 0; i < ofKind.Count; i++)
            {
                PlacedTree tree = ofKind[i];
                Basis basis = new Basis(Vector3.Up, (float)tree.Turn).Scaled(Vector3.One * (float)tree.Height);
                multimesh.SetInstanceTransform(i, new Transform3D(basis, Meshes.ToGodot(update.Frame.ToView(tree.Position))));

                // The instance colour multiplies the mesh's own.
                float shade = (float)tree.Shade;
                multimesh.SetInstanceColor(i, new Color(shade, shade, shade));
            }
        }
    }
}
