namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The simulated time being drawn while frames of a run arrive. It plays towards the newest snapshot's
/// time over about as long as the next one is expected to take, so it never jumps, and late or early
/// arrivals only change its pace a little instead of freezing the picture.
/// </summary>
public sealed class PlaybackClock
{
    private double _from, _to, _startedAt, _duration;
    private double _interval, _nominal, _arrivedAt;

    /// <summary>Shows a time at once, such as after a step or a reconnect.</summary>
    public void Reset(double simulated, double now)
    {
        _from = _to = simulated;
        _startedAt = _arrivedAt = now;
        _duration = 0;
        _nominal = 0;
    }

    /// <summary>A newer snapshot of a run arrived.</summary>
    /// <param name="simulated">Its simulated time, in seconds.</param>
    /// <param name="arrivedAt">When it arrived, in real seconds.</param>
    /// <param name="nominal">How long the simulator means to take per snapshot, in real seconds.</param>
    public void Add(double simulated, double arrivedAt, double nominal)
    {
        double gap = arrivedAt - _arrivedAt;
        if (_nominal <= 0 || Math.Abs(nominal - _nominal) > _nominal * 0.2)
        {
            _interval = nominal;
        }
        else if (gap < nominal * 1.5)
        {
            _interval += (Math.Max(gap, nominal) - _interval) * 0.2;
        }

        _from = TimeAt(arrivedAt);
        _to = simulated;
        _startedAt = _arrivedAt = arrivedAt;
        _nominal = nominal;
        _duration = _interval + 0.005;
    }

    public double TimeAt(double now) =>
        _duration > 0 ? _from + ((_to - _from) * Math.Clamp((now - _startedAt) / _duration, 0, 1)) : _to;
}
