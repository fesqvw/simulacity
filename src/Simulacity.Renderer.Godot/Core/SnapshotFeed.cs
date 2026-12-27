using Godot;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;
using Simulacity.Transport.NamedPipes;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// Reads the pipe on a background task, so the simulator is never kept waiting while the main thread is busy,
/// and leaves the newest snapshot in <see cref="Inbox"/>.
/// </summary>
public sealed class SnapshotFeed : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _receiving;

    public SnapshotFeed(string pipeName)
    {
        CancellationToken stop = _stop.Token;
        _receiving = Task.Run(() => ReceiveAsync(pipeName, stop), stop);
    }

    public SnapshotInbox Inbox { get; } = new();

    /// <summary>Also told of every snapshot, on the receiving thread, such as to record them all.</summary>
    public Action<SimulationSnapshot, double>? Received { get; set; }

    public void Dispose()
    {
        _stop.Cancel();

        // Godot unloads the code on quitting, so none of it should still be running by then.
        try
        {
            _receiving.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Cancelled before it started.
        }

        _stop.Dispose();
    }

    private async Task ReceiveAsync(string pipeName, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                // Waits for the simulator, and reconnects when it restarts.
                var receiver = new NamedPipeStateReceiver(pipeName);
                receiver.ConnectionChanged += Inbox.SetConnected;
                await foreach (SimulationSnapshot snapshot in receiver.ReceiveAsync(stop).ConfigureAwait(false))
                {
                    double arrived = RenderContext.Now;
                    Received?.Invoke(snapshot, arrived);
                    Inbox.Post(snapshot, arrived);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                GD.PrintErr($"Receiving failed, trying again: {exception.Message}");
                Inbox.SetConnected(false);
                await Task.Delay(1000, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
