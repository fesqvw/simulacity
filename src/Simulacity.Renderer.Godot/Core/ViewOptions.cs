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

    private bool _busRoutes;

    /// <summary>Show the routes of the bus lines (T, decision 0050).</summary>
    public bool BusRoutes
    {
        get => _busRoutes;
        set => Set(ref _busRoutes, value);
    }

    private bool _text = true;

    /// <summary>Show the panels of text over the picture (I).</summary>
    public bool Text
    {
        get => _text;
        set => Set(ref _text, value);
    }

    private bool _underground;

    /// <summary>See through the ground to what runs below it (U, decision 0051).</summary>
    public bool Underground
    {
        get => _underground;
        set => Set(ref _underground, value);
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
