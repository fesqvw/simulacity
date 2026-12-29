using Godot;
using Simulacity.Renderer.Geometry;
using Simulacity.Renderer.GodotView.Layers;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// The renderer's scene: it receives snapshots, holds the camera and hands every new snapshot to the layers.
/// Start it before or after the simulator (decision 0005).
/// </summary>
public partial class Main : Node3D
{
    private readonly List<RenderLayer> _layers = [];
    private readonly SnapshotTracker _tracker = new();
    private RenderContext _context = null!;
    private SnapshotFeed _feed = null!;
    private Arguments _arguments = null!;
    private bool _connected;

    public override void _Ready()
    {
        _arguments = Arguments.Parse(OS.GetCmdlineUserArgs());

        var camera = new CameraRig { Name = "Camera" };
        AddChild(camera);
        _context = new RenderContext(camera, new ViewOptions { HeightColours = !_arguments.FlatColours, Text = !_arguments.HideText, BusRoutes = _arguments.BusRoutes, Underground = _arguments.Underground });
        _context.Options.Changed += () =>
        {
            EachLayer(layer => layer.OptionsChanged());
            SeeThrough();
        };

        // One layer per concern, drawn independently. Add new ones here.
        AddLayer(new LightingLayer { Name = "Lighting" });
        AddLayer(new TerrainLayer { Name = "Terrain" });
        AddLayer(new SceneryLayer { Name = "Scenery" });
        AddLayer(new RoadLayer { Name = "Roads" });
        AddLayer(new JunctionLayer { Name = "Junctions" });
        AddLayer(new CrossingLayer { Name = "Crossings" });
        AddLayer(new LevelCrossingLayer { Name = "LevelCrossings" });
        AddLayer(new BuildingLayer { Name = "Buildings" });
        AddLayer(new TransitLayer { Name = "Transit" });
        AddLayer(new AgentLayer { Name = "Agents" });
        AddLayer(new HudLayer { Name = "Hud" });
        SeeThrough();

        bool replaying = _arguments is { Replay: not null, Record: not null };

        // A replay listens to a pipe nothing serves.
        _feed = new SnapshotFeed(replaying ? $"simulacity-replay-{System.Environment.ProcessId}" : _arguments.PipeName);
        if (replaying)
        {
            AddChild(new ReplayRecorder(_feed, GetNode<AgentLayer>("Agents"), _arguments));
        }
        else if (_arguments.Capture is { } file)
        {
            AddChild(new CaptureWriter(_feed, file));
        }

        if (_arguments.Screenshot is { } path)
        {
            AddChild(new ScreenshotRunner(_context, path, _arguments.Delay, _arguments.Timeout));
        }
    }

    public override void _Process(double delta)
    {
        bool connected = _feed.Inbox.IsConnected;
        if (connected != _connected)
        {
            _connected = connected;
            EachLayer(layer => layer.ConnectionChanged(connected));
        }

        if (_feed.Inbox.TryTake(out ReceivedSnapshot received))
        {
            SnapshotUpdate? before = _context.Latest;
            SnapshotUpdate update = _tracker.Next(received);
            _context.Latest = update;
            if (before is null || before.Frame.Width != update.Frame.Width || before.Frame.Depth != update.Frame.Depth)
            {
                _context.Camera.Fit(update);
                _arguments.ApplyView(_context.Camera, update);
            }

            _context.Camera.Follow(update);
            EachLayer(layer => layer.Apply(update));
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false } key)
        {
            switch (key.Keycode)
            {
                case Key.H:
                    _context.Options.HeightColours = !_context.Options.HeightColours;
                    break;
                case Key.L:
                    _context.Options.SpeedLimits = !_context.Options.SpeedLimits;
                    break;
                case Key.T:
                    _context.Options.BusRoutes = !_context.Options.BusRoutes;
                    break;
                case Key.U:
                    _context.Options.Underground = !_context.Options.Underground;
                    break;
                case Key.F when _context.Latest is { } update:
                    _context.Camera.Fit(update);
                    break;
                case Key.Escape:
                    GetTree().Quit();
                    break;
            }
        }
    }

    // What stands on the ground is put away while looking below it.
    private void SeeThrough()
    {
        foreach (string layer in (string[])["Scenery", "Buildings", "Crossings", "LevelCrossings"])
        {
            GetNode<Node3D>(layer).Visible = !_context.Options.Underground;
        }
    }

    public override void _ExitTree() => _feed.Dispose();

    private void AddLayer(RenderLayer layer)
    {
        _layers.Add(layer);
        AddChild(layer);
        layer.Initialize(_context);
    }

    // A fault in one layer must not stop the others from drawing.
    private void EachLayer(Action<RenderLayer> action)
    {
        foreach (RenderLayer layer in _layers)
        {
            try
            {
                action(layer);
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                GD.PushError($"Layer {layer.Name}: {exception}");
            }
        }
    }
}
