using Godot;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// Saves a picture shortly after the first snapshot and quits, with exit code 1 if none came in time.
/// Needs a real rendering driver: under <c>--headless</c> there is nothing to take a picture of. Nothing is
/// drawn while waiting, which saves a lot of time in software rendering; the layers still get every update.
/// </summary>
public partial class ScreenshotRunner(RenderContext context, string path, double delay, double timeout) : Node
{
    private readonly double _started = RenderContext.Now;
    private double? _first;
    private bool _taking;

    public override void _Ready() => RenderingServer.RenderLoopEnabled = false;

    public override void _Process(double delta)
    {
        if (context.Latest is not null)
        {
            _first ??= RenderContext.Now;
        }

        if (!_taking && _first is { } first && RenderContext.Now - first >= delay)
        {
            _taking = true;
            Take();
        }
        else if (!_taking && RenderContext.Now - _started > timeout)
        {
            GD.PrintErr("No snapshot arrived in time.");
            GetTree().Quit(1);
        }
    }

    private async void Take()
    {
        RenderingServer.RenderLoopEnabled = true;

        // Enough frames for the rendering pipelines to finish compiling: quitting while some still are can hang
        // Godot, which with 5 frames it often did once there were stops and buses to draw.
        for (int frame = 0; frame < 15; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }

        Error error = GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print(error == Error.Ok ? $"Saved {path}" : $"Couldn't save {path}: {error}");
        GetTree().Quit(error == Error.Ok ? 0 : 1);
    }
}
