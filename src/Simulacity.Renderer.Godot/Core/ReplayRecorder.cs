using System.Globalization;
using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.GodotView.Layers;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// Plays a captured file on a clock of its own, one frame at a time however long each takes to draw, and
/// records what was drawn: <c>poses.csv</c> with every agent in every frame, and a picture of each frame
/// between <c>--from</c> and <c>--to</c> (<c>--replay file --record folder</c>).
/// </summary>
public partial class ReplayRecorder : Node
{
    // Frames to have drawn before quitting; see Finish.
    private const int FramesBeforeQuit = 30;

    private readonly SnapshotFeed _feed;
    private readonly AgentLayer _agents;
    private readonly Arguments _arguments;
    private readonly List<(double At, SimulationSnapshot Snapshot)> _snapshots;
    private readonly StreamWriter _log;
    private int _frame, _next, _pictures, _drawn;
    private double _time;
    private bool _drawing;

    public ReplayRecorder(SnapshotFeed feed, AgentLayer agents, Arguments arguments)
    {
        _feed = feed;
        _agents = agents;
        _arguments = arguments;
        _snapshots = SnapshotRecording.Read(arguments.Replay!);
        if (arguments.EvenArrivals)
        {
            Even(_snapshots);
        }
        Directory.CreateDirectory(arguments.Record!);
        _log = new StreamWriter(Path.Combine(arguments.Record!, "poses.csv"));
        _log.WriteLine("frame,time,simtime,id,kind,fx,fy,fz,bx,by,braking");

        // Before Main takes the snapshot and the layers move things.
        ProcessPriority = -100;
        RenderContext.Clock = () => _time;
    }

    public override void _Ready() => RenderingServer.RenderLoopEnabled = false;

    public override void _Process(double delta)
    {
        if (_frame > 0)
        {
            Save();
        }

        double end = _snapshots.Count > 0 ? _snapshots[^1].At + 2 : 0;
        _time = _frame / _arguments.Fps;
        if (_time > Math.Min(end, _arguments.To ?? end))
        {
            _log.Dispose();
            SetProcess(false);
            Finish();
            return;
        }

        _feed.Inbox.SetConnected(true);
        while (_next < _snapshots.Count && _snapshots[_next].At <= _time)
        {
            _feed.Inbox.Post(_snapshots[_next].Snapshot, _snapshots[_next].At);
            _next++;
        }

        _drawing = _time >= _arguments.From && _arguments.Pictures;
        _drawn += _drawing ? 1 : 0;
        RenderingServer.RenderLoopEnabled = _drawing;
        _frame++;
    }

    // Spaces the frames of a run by the simulated time between them over its speed.
    private static void Even(List<(double At, SimulationSnapshot Snapshot)> snapshots)
    {
        double at = 0;
        for (int i = 1; i < snapshots.Count; i++)
        {
            SimulationSnapshot now = snapshots[i].Snapshot, last = snapshots[i - 1].Snapshot;
            at += now.PlaybackSpeed is > 0
                ? (now.Tick - last.Tick) * now.TickSeconds / now.PlaybackSpeed.Value
                : snapshots[i].At - snapshots[i - 1].At;
            snapshots[i] = (at, now);
        }
    }

    // The frame before this one has been moved and drawn by now.
    private void Save()
    {
        double time = (_frame - 1) / _arguments.Fps;
        foreach (var pose in _agents.Drawn)
        {
            _log.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{_frame - 1},{time:F4},{_agents.DrawnTime:F4},{pose.Id},{pose.Kind},{pose.Front.X:F4},{pose.Front.Y:F4},{pose.Front.Z:F4},{pose.Back.X:F4},{pose.Back.Y:F4},{(pose.Braking ? 1 : 0)}"));
        }

        if (_drawing)
        {
            string path = Path.Combine(_arguments.Record!, string.Create(CultureInfo.InvariantCulture, $"frame{_pictures:D5}.png"));
            GetViewport().GetTexture().GetImage().SavePng(path);
            _pictures++;
        }
    }

    // Godot's Vulkan renderer can hang on quitting while it is still compiling in the background after
    // starting, which a replay with few or no pictures is quick enough to do. Drawing some frames first lets
    // that finish, and takes longer on a slower machine, as the compiling does.
    private async void Finish()
    {
        if (_drawn < FramesBeforeQuit)
        {
            RenderingServer.RenderLoopEnabled = true;
            for (; _drawn < FramesBeforeQuit; _drawn++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
        }

        // scripts/godot-record.sh takes this line to mean that only quitting is left.
        GD.Print($"Recorded {_frame} frames, {_pictures} pictures, in {_arguments.Record}");
        GetTree().Quit();
    }
}
