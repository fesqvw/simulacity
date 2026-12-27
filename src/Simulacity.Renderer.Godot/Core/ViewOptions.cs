namespace Simulacity.Renderer.GodotView;

/// <summary>What the viewer has chosen to see. With the camera, the renderer's only state (decision 0014).</summary>
public sealed class ViewOptions
{
    private bool _heightColours = true;
    private bool _speedLimits;

    /// <summary>Colour the ground by height (H, decision 0015).</summary>
    public bool HeightColours
    {
        get => _heightColours;
        set => Set(ref _heightColours, value);
    }

    /// <summary>Show speed limits (L, decision 0029).</summary>
    public bool SpeedLimits
    {
        get => _speedLimits;
        set => Set(ref _speedLimits, value);
    }

    public event Action? Changed;

    private void Set(ref bool field, bool value)
    {
        if (field != value)
        {
            field = value;
            Changed?.Invoke();
        }
    }
}
