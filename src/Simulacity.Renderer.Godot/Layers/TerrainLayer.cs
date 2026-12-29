using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>The ground, the water and the walls around the map's edge.</summary>
public partial class TerrainLayer : RenderLayer
{
    // Water with slow ripples that catch the light. They fade with distance, where they would only shimmer.
    private const string WaterShader = """
        shader_type spatial;

        varying vec3 place;

        void vertex() {
            place = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
        }

        // The slope of one train of waves.
        vec2 wave(vec2 direction, float length, float height) {
            float k = 6.283 / length;
            return direction * cos(dot(direction, place.xz) * k + TIME * sqrt(k) * 1.6) * k * height;
        }

        void fragment() {
            vec2 slope = wave(vec2(0.80, 0.60), 11.0, 0.09) + wave(vec2(-0.45, 0.89), 6.3, 0.05)
                + wave(vec2(0.97, -0.26), 3.7, 0.03);
            slope *= 1.0 - smoothstep(150.0, 900.0, length(VERTEX));
            vec3 up = normalize(vec3(-slope.x, 1.0, -slope.y));
            NORMAL = normalize((VIEW_MATRIX * vec4(up, 0.0)).xyz);
            ALBEDO = pow(COLOR.rgb, vec3(2.2)) * (0.85 + 0.45 * slope.x);
            ROUGHNESS = 0.12;
            SPECULAR = 0.6;
        }
        """;

    private readonly StandardMaterial3D _ground = Meshes.VertexColoured();
    private readonly Material _water = new ShaderMaterial { Shader = new Shader { Code = WaterShader } };
    private readonly MeshInstance3D _groundMesh = new() { Name = "Ground" };
    private readonly MeshInstance3D _waterMesh = new() { Name = "Water" };
    private readonly MeshInstance3D _skirtMesh = new() { Name = "Skirt" };

    protected override void OnInitialized()
    {
        AddChild(_groundMesh);
        AddChild(_waterMesh);
        AddChild(_skirtMesh);
        See();
    }

    public override void Apply(SnapshotUpdate update)
    {
        if (update.TerrainChanged)
        {
            Build(update);
        }
    }

    public override void OptionsChanged()
    {
        See();
        if (Context.Latest is { } update)
        {
            Build(update);
        }
    }

    private void See()
    {
        Meshes.Fade(_ground, Context.Options.Underground);
        _waterMesh.Visible = !Context.Options.Underground;
        _skirtMesh.Visible = !Context.Options.Underground;
    }

    private void Build(SnapshotUpdate update)
    {
        TerrainMeshes meshes = TerrainMeshBuilder.Build(update.Terrain, update.Frame, Context.Options.HeightColours);
        Meshes.Fill(_groundMesh, meshes.Ground, _ground);
        Meshes.Fill(_waterMesh, meshes.Water, _water);
        Meshes.Fill(_skirtMesh, meshes.Skirt, _ground);
    }
}
