using Godot;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// The sun and the sky. A plain start: shadows (which need their range set from the camera's distance) and
/// lighting by time of day (<c>Current.Clock</c>) belong here.
/// </summary>
public partial class LightingLayer : RenderLayer
{
    protected override void OnInitialized()
    {
        AddChild(new DirectionalLight3D
        {
            Name = "Sun",
            RotationDegrees = new Vector3(-50, -35, 0),
            LightEnergy = 1.0f,
        });
        AddChild(new WorldEnvironment
        {
            Name = "Environment",
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.62f, 0.74f, 0.86f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.75f, 0.8f, 0.9f),
                AmbientLightEnergy = 0.45f,
            },
        });
    }
}
