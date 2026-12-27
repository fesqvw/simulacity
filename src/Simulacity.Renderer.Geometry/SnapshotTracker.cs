using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A new snapshot to draw, with what a renderer needs to know about how it differs from the last.</summary>
/// <param name="Current">The snapshot to show.</param>
/// <param name="Previous">
/// The one before it, to move things from, or null if there is nothing to move from: the first snapshot, after
/// a reconnect, and for another world (a restarted simulator or <c>new</c>).
/// </param>
/// <param name="TerrainChanged">The land changed: rebuild anything that stands on it.</param>
/// <param name="RoadsChanged">Roads or land changed: rebuild road meshes. Signal lights aren't counted.</param>
/// <param name="BuildingsChanged">Buildings or land changed.</param>
/// <param name="Frame">The view coordinates of the map.</param>
/// <param name="Terrain">The ground of the current snapshot.</param>
/// <param name="BlendSeconds">
/// How long to take moving from <paramref name="Previous"/> to <paramref name="Current"/>; zero to jump.
/// </param>
/// <param name="ArrivedAt">When the current snapshot arrived.</param>
public sealed record SnapshotUpdate(
    SimulationSnapshot Current,
    SimulationSnapshot? Previous,
    bool TerrainChanged,
    bool RoadsChanged,
    bool BuildingsChanged,
    MapFrame Frame,
    TerrainSurface Terrain,
    double BlendSeconds,
    double ArrivedAt)
{
    /// <summary>
    /// How far from <see cref="Previous"/> to <see cref="Current"/> things should be drawn at a time, from 0 to 1.
    /// Drawing this way is one snapshot behind.
    /// </summary>
    public double BlendAt(double now) => BlendSeconds > 0 ? Math.Clamp((now - ArrivedAt) / BlendSeconds, 0, 1) : 1;
}

/// <summary>Turns the snapshots a renderer receives into <see cref="SnapshotUpdate"/>s.</summary>
public sealed class SnapshotTracker
{
    /// <summary>A blend longer than this, in real seconds, would look frozen, so things jump instead.</summary>
    public const double MaxBlendSeconds = 5;

    private SnapshotUpdate? _last;
    private int _connection;

    public SnapshotUpdate Next(ReceivedSnapshot received)
    {
        SimulationSnapshot current = received.Snapshot;
        RevisionsSnapshot? now = current.Revisions;
        RevisionsSnapshot? then = _last?.Current.Revisions;

        bool sameWorld = now is not null && then is not null && now.World == then.World;
        bool terrain = !sameWorld || now!.Land != then!.Land;
        bool roads = terrain || now!.Roads != then!.Roads;
        bool buildings = terrain || now!.Buildings != then!.Buildings;

        // A sender without revisions can't say which world it is, so snapshots are taken to follow on.
        bool follows = _last is not null && received.Connection == _connection
            && (sameWorld || (now is null && then is null && SameSize(_last.Current.Land, current.Land)))
            && current.Tick >= _last.Current.Tick;
        SimulationSnapshot? previous = follows ? _last!.Current : null;

        // The cuttings in front of tunnels change the ground, and follow the roads and buildings.
        TerrainSurface surface = terrain ? new TerrainSurface(current.Land) : _last!.Terrain;
        if (roads || buildings)
        {
            IReadOnlyList<TunnelCut> cuts = TunnelCuts.Find(current.Roads, current.Buildings, surface);
            if (!cuts.SequenceEqual(surface.Cuts))
            {
                surface = surface.WithCuts(cuts);
                terrain = true;
                buildings = true;
                roads = true;
            }
        }

        double blend = 0;
        if (previous is not null && current.PlaybackSpeed is > 0)
        {
            blend = (current.Tick - previous.Tick) * current.TickSeconds / current.PlaybackSpeed.Value;
            blend = blend <= MaxBlendSeconds ? blend : 0;
        }

        var update = new SnapshotUpdate(
            current,
            previous,
            terrain,
            roads,
            buildings,
            _last is null || !sameWorld || now!.Land != _last.Current.Revisions!.Land
                ? new MapFrame(current.Land) : _last.Frame,
            surface,
            blend,
            received.ArrivedAt);
        _last = update;
        _connection = received.Connection;
        return update;
    }

    private static bool SameSize(LandSnapshot a, LandSnapshot b) =>
        a.Width == b.Width && a.Height == b.Height && a.CellSize == b.CellSize;
}
