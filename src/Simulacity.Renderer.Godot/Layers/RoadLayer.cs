using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// The roads between junctions: asphalt and markings, bridges and tunnel portals, and, while the option is on,
/// speed limit signs.
/// </summary>
public partial class RoadLayer : RenderLayer
{
    private const float SignHeight = 4.5f;

    private readonly StandardMaterial3D _surface = Meshes.VertexColoured();
    private readonly StandardMaterial3D _structures = Meshes.VertexColoured(roughness: 0.85f);
    private readonly Material _underground = Meshes.VertexColoured();
    private readonly MeshInstance3D _surfaceMesh = new() { Name = "Surface" };
    private readonly MeshInstance3D _structureMesh = new() { Name = "Structures" };
    private readonly StandardMaterial3D _trace = Meshes.VertexColoured();
    private readonly MeshInstance3D _traceMesh = new() { Name = "TunnelTrace" };
    private readonly MeshInstance3D _undergroundMesh = new() { Name = "Underground" };
    private readonly Node3D _signs = new() { Name = "SpeedSigns", Visible = false };
    private Texture2D? _roundel;

    protected override void OnInitialized()
    {
        AddChild(_surfaceMesh);
        AddChild(_structureMesh);
        AddChild(_undergroundMesh);
        See();
        AddChild(_signs);
        _trace.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        _traceMesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        AddChild(_traceMesh);
        _signs.Visible = Context.Options.SpeedLimits;
    }

    public override void Apply(SnapshotUpdate update)
    {
        if (!update.RoadsChanged)
        {
            return;
        }

        var layout = new RoadLayout(update.Current.Roads);
        RoadMeshes meshes = RoadMeshBuilder.BuildRoads(layout, update.Terrain, update.Frame);
        Meshes.Fill(_surfaceMesh, meshes.Surface, _surface);
        Meshes.Fill(_structureMesh, meshes.Structures, _structures);
        Meshes.Fill(_traceMesh, meshes.Trace, _trace);
        Meshes.Fill(_undergroundMesh, meshes.Underground, _underground);

        foreach (Node child in _signs.GetChildren())
        {
            _signs.RemoveChild(child);
            child.QueueFree();
        }

        foreach (SpeedSign sign in RoadFurniture.SpeedSigns(layout, update.Terrain))
        {
            AddSign(Meshes.ToGodot(update.Frame.ToView(sign.Foot)), sign.KilometresPerHour);
        }
    }

    public override void OptionsChanged()
    {
        _signs.Visible = Context.Options.SpeedLimits;
        See();
    }

    // Looking through the ground, the roads on it are faint too, or they would hide what runs below them.
    private void See()
    {
        bool under = Context.Options.Underground;
        Meshes.Fade(_surface, under);
        Meshes.Fade(_structures, under);
        _traceMesh.Visible = !under;
    }

    // The sign keeps one size on screen, so it can be read however far away the camera is.
    private void AddSign(Vector3 foot, int limit)
    {
        _roundel ??= Roundel();
        var disc = new Sprite3D
        {
            Texture = _roundel,
            Position = foot + new Vector3(0, SignHeight, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FixedSize = true,
            PixelSize = 0.0006f,
            NoDepthTest = true,
            RenderPriority = 1,
        };
        var number = new Label3D
        {
            Text = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Position = disc.Position,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FixedSize = true,
            PixelSize = 0.0006f,
            FontSize = 28,
            OutlineSize = 0,
            Modulate = Colors.Black,
            NoDepthTest = true,
            RenderPriority = 2,
        };
        _signs.AddChild(disc);
        _signs.AddChild(number);
    }

    // A white disc with a red ring.
    private static ImageTexture Roundel()
    {
        const int size = 64;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double r = Math.Sqrt(Math.Pow(x - ((size - 1) / 2.0), 2) + Math.Pow(y - ((size - 1) / 2.0), 2));
                Color colour = r > size / 2.0 ? Colors.Transparent : r > (size / 2.0) - 8 ? new Color(0.82f, 0.08f, 0.08f) : Colors.White;
                image.SetPixel(x, y, colour);
            }
        }

        return ImageTexture.CreateFromImage(image);
    }
}
