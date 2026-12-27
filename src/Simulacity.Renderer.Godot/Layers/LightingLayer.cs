using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// The sun and the sky. With a clock in the snapshot they follow the time of day, easing from one snapshot to
/// the next. The sun's shadows reach as far as the camera needs.
/// </summary>
public partial class LightingLayer : RenderLayer
{
    private readonly DirectionalLight3D _sun = new()
    {
        Name = "Sun",
        ShadowEnabled = true,
        DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
        DirectionalShadowBlendSplits = true,
        ShadowBias = 0.05f,
        ShadowNormalBias = 1.5f,
    };

    private readonly ProceduralSkyMaterial _sky = new() { SunAngleMax = 0 };
    private Godot.Environment _environment = null!;
    private Daylight _shown = Daylight.Default;
    private Daylight _wanted = Daylight.Default;
    private bool _first = true;

    protected override void OnInitialized()
    {
        AddChild(_sun);
        _environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _sky, RadianceSize = Sky.RadianceSizeEnum.Size64 },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            SsaoEnabled = true,
            SsaoRadius = 3,
            SsaoIntensity = 1.5f,
        };
        AddChild(new WorldEnvironment { Name = "Environment", Environment = _environment });
        Show(_shown);
    }

    public override void Apply(SnapshotUpdate update)
    {
        _wanted = update.Current.Clock is { } clock ? Daylight.At(clock.Hour) : Daylight.Default;
        if (_first || update.Previous is null)
        {
            _first = false;
            _shown = _wanted;
            Show(_shown);
        }
    }

    public override void _Process(double delta)
    {
        // Shadow maps are spread over this distance, so it is kept no longer than what is in view.
        _sun.DirectionalShadowMaxDistance = (float)Math.Clamp(Context.Camera.Orbit.Distance * 2.2, 150, 6000);

        if (_shown == _wanted)
        {
            return;
        }

        float t = (float)Math.Min(delta * 4, 1);
        var towards = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Lerp(_shown.TowardsSun, _wanted.TowardsSun, t));
        _shown = new Daylight(
            towards,
            System.Numerics.Vector3.Lerp(_shown.Sun, _wanted.Sun, t),
            float.Lerp(_shown.SunEnergy, _wanted.SunEnergy, t),
            System.Numerics.Vector3.Lerp(_shown.Sky, _wanted.Sky, t),
            System.Numerics.Vector3.Lerp(_shown.Zenith, _wanted.Zenith, t),
            float.Lerp(_shown.SkyEnergy, _wanted.SkyEnergy, t));
        if (System.Numerics.Vector3.DistanceSquared(towards, _wanted.TowardsSun) < 1e-6f
            && Math.Abs(_shown.SunEnergy - _wanted.SunEnergy) < 0.005f)
        {
            _shown = _wanted;
        }

        Show(_shown);
    }

    private void Show(Daylight light)
    {
        static Color Colour(System.Numerics.Vector3 c) => new(c.X, c.Y, c.Z);

        Vector3 towards = Meshes.ToGodot(light.TowardsSun);
        _sun.Basis = Basis.LookingAt(-towards, Vector3.Up);
        _sun.LightColor = Colour(light.Sun);
        _sun.LightEnergy = light.SunEnergy;
        _sky.SkyTopColor = Colour(light.Zenith);
        _sky.SkyHorizonColor = Colour(light.Sky);
        _sky.GroundHorizonColor = Colour(light.Sky);
        _sky.GroundBottomColor = Colour(light.Sky) * 0.7f;

        // The shade is lit by a paler version of the sky, so it isn't tinted deep blue.
        _environment.AmbientLightColor = Colour(light.Sky).Lerp(Colors.White, 0.2f);
        _environment.AmbientLightEnergy = light.SkyEnergy * 0.65f;
    }
}
