using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>Bus stops with their names, and, while asked for with T, the lines' routes (decision 0050).</summary>
public partial class TransitLayer : RenderLayer
{
    private readonly Material _structures = Meshes.VertexColoured(roughness: 0.8f);

    // Unlit, so that a route reads the same by day and night.
    private readonly StandardMaterial3D _ribbons = Meshes.VertexColoured();
    private readonly Node3D _stops = new() { Name = "Stops" };
    private readonly Node3D _routes = new() { Name = "Routes" };
    private readonly Node3D _waiting = new() { Name = "Waiting" };
    private string _shownWaiting = string.Empty;
    private long _built = -1;
    private Guid _world;

    protected override void OnInitialized()
    {
        _ribbons.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        AddChild(_stops);
        AddChild(_routes);
        AddChild(_waiting);
        _routes.Visible = Context.Options.BusRoutes;
    }

    public override void Apply(SnapshotUpdate update)
    {
        ShowWaiting(update);
        RevisionsSnapshot? revisions = update.Current.Revisions;
        if (revisions is not null && !update.RoadsChanged && revisions.World == _world && revisions.Transit == _built)
        {
            return;
        }

        (_world, _built) = (revisions?.World ?? Guid.Empty, revisions?.Transit ?? -1);
        Clear(_stops);
        Clear(_routes);
        TransitSnapshot transit = update.Current.Transit;
        MapFrame frame = update.Frame;
        var shelters = new MeshData();
        var named = new HashSet<string>();
        foreach (StopSnapshot stop in transit.Stops)
        {
            int[] colours =
            [
                .. transit.Lines.Where(line => line.Stops.Any(pattern => pattern.Contains(stop.Id))).Select(line => line.Colour),
            ];
            TransitGeometry.AddStop(shelters, frame, update.Terrain, stop, colours);

            // A pair facing each other share a name, said once.
            if (named.Add(stop.Name))
            {
                _stops.AddChild(new Label3D
                {
                    Text = stop.Name,
                    Position = Meshes.ToGodot(frame.ToView(stop.Position)) + new Vector3(0, 6, 0),
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    FixedSize = true,
                    PixelSize = 0.0007f,
                    FontSize = 24,
                    OutlineSize = 8,
                    NoDepthTest = true,
                    RenderPriority = 2,
                    OutlineRenderPriority = 1,
                });
            }
        }

        var routes = new MeshData();
        TransitGeometry.AddRoutes(routes, frame, update.Terrain, update.Current);
        if (!shelters.IsEmpty)
        {
            _stops.AddChild(Meshes.Instance(shelters, _structures));
        }

        if (!routes.IsEmpty)
        {
            _routes.AddChild(Meshes.Instance(routes, _ribbons));
        }
    }

    public override void OptionsChanged() => _routes.Visible = Context.Options.BusRoutes;

    // How many wait at each stop, over it, which changes as people come and go.
    private void ShowWaiting(SnapshotUpdate update)
    {
        StopSnapshot[] crowded = [.. update.Current.Transit.Stops.Where(stop => stop.Waiting > 0)];
        string shown = string.Join(';', crowded.Select(stop => $"{stop.Position}:{stop.Waiting}"));
        if (shown == _shownWaiting)
        {
            return;
        }

        _shownWaiting = shown;
        Clear(_waiting);
        foreach (StopSnapshot stop in crowded)
        {
            _waiting.AddChild(new Label3D
            {
                Text = $"{stop.Waiting} waiting",
                Position = Meshes.ToGodot(update.Frame.ToView(stop.Position)) + new Vector3(0, 4.8f, 0),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FixedSize = true,
                PixelSize = 0.0007f,
                FontSize = 20,
                Modulate = new Color(1f, 0.9f, 0.2f),
                OutlineSize = 8,
                NoDepthTest = true,
                RenderPriority = 2,
                OutlineRenderPriority = 1,
            });
        }
    }

    private static void Clear(Node3D parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
}
