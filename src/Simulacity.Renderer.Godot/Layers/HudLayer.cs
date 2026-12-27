using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Text over the picture. So far only the connection and the tick; the time of day, counts, legend and
/// controls belong here.
/// </summary>
public partial class HudLayer : RenderLayer
{
    private readonly Label _status = new() { Position = new Vector2(12, 8) };
    private bool _connected;

    protected override void OnInitialized()
    {
        _status.AddThemeColorOverride("font_outline_color", Colors.Black);
        _status.AddThemeConstantOverride("outline_size", 4);
        var canvas = new CanvasLayer();
        canvas.AddChild(_status);
        AddChild(canvas);
        Refresh();
    }

    public override void Apply(SnapshotUpdate update) => Refresh();

    public override void ConnectionChanged(bool connected)
    {
        _connected = connected;
        Refresh();
    }

    private void Refresh()
    {
        string tick = Context.Latest is { } update ? $"Tick {update.Current.Tick}" : string.Empty;
        _status.Text = _connected ? tick
            : Context.Latest is null ? "Waiting for the simulator..."
            : $"{tick} (connection lost, waiting for the simulator)";
    }
}
