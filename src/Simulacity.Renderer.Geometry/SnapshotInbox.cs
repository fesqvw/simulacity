using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A snapshot as it arrived.</summary>
/// <param name="Snapshot">The snapshot.</param>
/// <param name="ArrivedAt">When it arrived, in seconds on the clock of whoever posted it.</param>
/// <param name="Connection">Counts connections lost, so snapshots from either side of a break can be told apart.</param>
public readonly record struct ReceivedSnapshot(SimulationSnapshot Snapshot, double ArrivedAt, int Connection);

/// <summary>
/// Passes snapshots from the thread that receives them to the one that draws them. Only the newest waits:
/// each snapshot is complete, so skipped ones cost nothing.
/// </summary>
public sealed class SnapshotInbox
{
    private readonly object _gate = new();
    private ReceivedSnapshot? _waiting;
    private bool _connected;
    private int _connection;

    public bool IsConnected
    {
        get
        {
            lock (_gate)
            {
                return _connected;
            }
        }
    }

    public void SetConnected(bool connected)
    {
        lock (_gate)
        {
            if (_connected && !connected)
            {
                _connection++;
            }

            _connected = connected;
        }
    }

    public void Post(SimulationSnapshot snapshot, double arrivedAt)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate)
        {
            _waiting = new ReceivedSnapshot(snapshot, arrivedAt, _connection);
        }
    }

    public bool TryTake(out ReceivedSnapshot received)
    {
        lock (_gate)
        {
            received = _waiting.GetValueOrDefault();
            bool any = _waiting.HasValue;
            _waiting = null;
            return any;
        }
    }
}
