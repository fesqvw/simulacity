using Godot;
using Simulacity.Contracts;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// Writes every snapshot received to a file for replaying, and quits once the simulator has gone
/// (<c>--capture</c>). Runs under <c>--headless</c>.
/// </summary>
public partial class CaptureWriter(SnapshotFeed feed, string path) : Node
{
    private readonly StreamWriter _file = new(path);
    private readonly object _gate = new();
    private double? _first;
    private bool _closed, _announced;

    public override void _Ready() => feed.Received = Write;

    public override void _Process(double delta)
    {
        bool connected = feed.Inbox.IsConnected;
        if (connected && !_announced)
        {
            _announced = true;
            GD.Print("Capturing");
        }
        else if (!connected && _announced)
        {
            GetTree().Quit();
        }
    }

    public override void _ExitTree()
    {
        lock (_gate)
        {
            _closed = true;
            _file.Dispose();
        }
    }

    // Called on the receiving thread, so that no snapshot is skipped.
    private void Write(SimulationSnapshot snapshot, double arrivedAt)
    {
        lock (_gate)
        {
            if (!_closed)
            {
                _first ??= arrivedAt;
                _file.WriteLine(SnapshotRecording.Line(arrivedAt - _first.Value, snapshot));
            }
        }
    }
}
