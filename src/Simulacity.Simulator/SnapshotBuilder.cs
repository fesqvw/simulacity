using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Walking;

namespace Simulacity.Simulator;

/// <summary>
/// Copies the simulation's state into a <see cref="SimulationSnapshot"/> for renderers (decision 0010).
/// </summary>
public static partial class SnapshotBuilder
{
    /// <summary>Builds a snapshot of the whole world as it is now.</summary>
    /// <param name="simulation">The simulation.</param>
    /// <param name="playbackSpeed">
    /// Simulated seconds per real second if the snapshot is a frame of a run, else null (decision 0033).
    /// </param>
    public static SimulationSnapshot From(Simulation simulation, double? playbackSpeed = null)
    {
        ArgumentNullException.ThrowIfNull(simulation);

        World world = simulation.World;
        return new SimulationSnapshot(simulation.Tick, From(simulation.World.Land), From(simulation.World, simulation.ElapsedSeconds, JunctionRadiusOf(simulation), simulation.Technique as AgentTechnique))
        {
            Buildings = [.. simulation.World.Buildings.All.OrderBy(building => building.Id.Value).Select(ToBuilding)],
            Agents = [.. Drawn(simulation).Select(agent => ToAgent(simulation, agent))],
            TickSeconds = Simulation.TickSeconds,
            Clock = simulation.Commuters is { } commuters ? new ClockSnapshot(commuters.Day, commuters.TimeOfDayHours) : null,
            Revisions = new RevisionsSnapshot(world.Id, world.LandVersion, world.RoadsVersion, world.BuildingsVersion)
            {
                Transit = world.TransitVersion,
            },
            Transit = TransitOf(simulation),
            PlaybackSpeed = playbackSpeed,
            Attribution = world.Info?.Attribution,
            VehicleLength = simulation.Technique is AgentTechnique technique ? technique.Options.VehicleLength : AgentOptions.DefaultVehicleLength,
        };
    }

    private static double JunctionRadiusOf(Simulation simulation) =>
        simulation.Technique is AgentTechnique technique ? technique.Options.JunctionRadius : AgentOptions.DefaultJunctionRadius;

    // Only where the junction is wide enough to have moved it: otherwise 0.
    private static double StopAt(Junction? junction, SegmentId segment, bool atStart, double radius) =>
        junction?.StopDistance(new JunctionArm(segment, atStart), radius) is { } distance && distance > radius ? distance : 0;

    private static AgentSnapshot ToAgent(Simulation simulation, Agent agent) =>
        new(
            agent.Id.Value,
            agent.Kind switch
            {
                AgentKind.Person => AgentSnapshotKind.Person,
                AgentKind.Vehicle => AgentSnapshotKind.Vehicle,
                AgentKind.Bus => AgentSnapshotKind.Bus,
                AgentKind.Tram => AgentSnapshotKind.Tram,
                AgentKind.Train => AgentSnapshotKind.Train,
                AgentKind other => throw new InvalidOperationException($"Agent kind {other} has no snapshot equivalent."),
            },
            ToPosition(agent.Position),
            agent.Heading,
            agent.State switch
            {
                AgentState.Idle => AgentSnapshotState.Idle,
                AgentState.Travelling => AgentSnapshotState.Travelling,
                AgentState.Arrived => AgentSnapshotState.Arrived,
                AgentState other => throw new InvalidOperationException($"Agent state {other} has no snapshot equivalent."),
            })
        {
            // The core keeps the speed of the tick an agent arrived in. The snapshot only speaks of agents on the move.
            Length = agent.Kind is AgentKind.Bus or AgentKind.Tram or AgentKind.Train ? agent.Length : 0,
            OnTrack = agent.Kind == AgentKind.Train && simulation.Transit?.TrackOf(agent, TrackBehind) is { } track
                ? new TrackLocationSnapshot([.. track.Path.Select(ToPosition)], track.Front)
                : null,
            Line = agent.Line is { } line && simulation.World.Transit.Find(line) is not null ? line.Value : null,
            Load = agent.Load,
            Capacity = agent.Capacity,
            IsAtStop = agent.IsAtStop,
            CurrentSpeed = agent.State == AgentState.Travelling ? agent.CurrentSpeed : 0,
            IsBlocked = agent.State == AgentState.Travelling && agent.IsBlocked,
            OnRoad = agent.IsAtStop && agent.Kind == AgentKind.Bus && simulation.Transit?.StopOf(agent) is { } stop
                ? InLayBy(simulation.World.Roads, stop)
                : ToLocation(simulation, agent),
            OnWalk = agent.State == AgentState.Travelling && agent.Walk is { } walk ? ToWalk(agent, walk) : null,
        };

    // How much of the line behind a train is sent, so that it can be drawn on the way to where it is, in metres.
    private const double TrackBehind = 100;

    // How much of a walker's way is sent, in metres.
    private const double WalkAhead = 15;

    private static WalkLocationSnapshot ToWalk(Agent agent, WalkRoute walk)
    {
        var ahead = new List<Position> { ToPosition(agent.Position) };
        double left = WalkAhead;
        double from = agent.DistanceOnWalk;
        for (int i = agent.WalkStep; i < walk.Steps.Count && left > 1e-6; i++, from = 0)
        {
            // The corners of the step's line beyond where the walker is, then as far as there is left to send.
            WalkStep step = walk.Steps[i];
            double to = Math.Min(step.Length, from + left);
            double along = 0;
            IReadOnlyList<Point3> path = step.Edge.Path;
            bool forward = step.To >= step.From;
            for (int k = 1; k < path.Count; k++)
            {
                int corner = forward ? k - 1 : path.Count - k;
                int next = forward ? k : path.Count - k - 1;
                double offset = along + path[corner].DistanceTo(path[next]);
                along = offset;
                double walked = offset - (forward ? step.From : step.Edge.Length - step.From);
                if (walked > from + 1e-6 && walked < to - 1e-6)
                {
                    Add(path[next]);
                }
            }

            Add(step.SampleAt(to).Position);
            left -= Math.Max(0, to - from);
        }

        return new WalkLocationSnapshot { Ahead = ahead, IsWaiting = agent.IsAtKerb };

        void Add(Point3 point)
        {
            Position position = ToPosition(point);
            if (position != ahead[^1])
            {
                ahead.Add(position);
            }
        }
    }

    private static RoadLocationSnapshot? ToLocation(Simulation simulation, Agent agent)
    {
        RoadNetwork roads = simulation.World.Roads;
        if (AgentTechnique.PlaceOnRoads(roads, agent) is not { } place)
        {
            return null;
        }

        return new RoadLocationSnapshot(place.On.Segment.Value, place.On.Forward, place.Distance)
        {
            Next = place.Next is { } next
                ? new RoadLegSnapshot(next.Segment.Value, next.Forward)
                {
                    Lane = NextLane(simulation, agent, next),
                    EndDistance = next.EndDistance,
                }
                : null,
            Previous = place.Previous is { } previous
                ? new RoadLegSnapshot(previous.Segment.Value, previous.Forward) { Lane = place.PreviousLane }
                : null,
            IsLast = place.IsLast,
            EndDistance = place.On.EndDistance,
            IsPullingOut = agent.IsPullingOut,
            // A line's bus that has yet to pull out is still in its lay-by, one lane past the kerb lane. A tram
            // waits on its track.
            Lane = agent.IsPullingOut && agent is { Line: not null, Kind: AgentKind.Bus }
                ? LanesAlong(roads, place.On.Segment, place.On.Forward) : agent.Lane,
        };
    }

    // Until the next step repairs a route that names a road since split or removed, the technique has no lane to
    // give: the agent is shown carrying on in its own.
    private static int NextLane(Simulation simulation, Agent agent, RoadLeg next)
    {
        RoadNetwork roads = simulation.World.Roads;
        return agent.Route!.IsValidIn(roads, agent.StepIndex)
            ? simulation.Technique is AgentTechnique technique ? technique.NextLane(roads, agent) : 0
            : Math.Clamp(agent.Lane, 0, Math.Max(0, LanesAlong(roads, next.Segment, next.Forward) - 1));
    }

    private static BuildingSnapshot ToBuilding(Building building) =>
        new(
            building.Id.Value,
            building.Type switch
            {
                BuildingType.Residential => BuildingKind.Residential,
                BuildingType.Commercial => BuildingKind.Commercial,
                BuildingType.Industrial => BuildingKind.Industrial,
                BuildingType other => throw new InvalidOperationException($"Building type {other} has no snapshot equivalent."),
            },
            building.X,
            building.Y);

    private static LandSnapshot From(LandGrid land)
    {
        var cells = new LandKind[land.Width * land.Height];
        for (int y = 0; y < land.Height; y++)
        {
            for (int x = 0; x < land.Width; x++)
            {
                cells[(y * land.Width) + x] = land[x, y] switch
                {
                    LandType.Ground => LandKind.Ground,
                    LandType.Water => LandKind.Water,
                    LandType other => throw new InvalidOperationException($"Land type {other} has no snapshot equivalent."),
                };
            }
        }

        int cornersAcross = land.Width + 1;
        var elevations = new double[cornersAcross * (land.Height + 1)];
        for (int j = 0; j <= land.Height; j++)
        {
            for (int i = 0; i <= land.Width; i++)
            {
                elevations[(j * cornersAcross) + i] = land.GetCornerElevation(i, j);
            }
        }

        return new LandSnapshot(land.Width, land.Height, land.CellSize, cells, elevations);
    }

    private static RoadsSnapshot From(World world, double seconds, double radius, AgentTechnique? technique)
    {
        RoadNetwork roads = world.Roads;
        var junctions = roads.Nodes.ToDictionary(node => node.Id, node => Junction.At(roads, node.Id));
        RoadNodeSnapshot[] nodes =
        [
            .. roads.Nodes
                .OrderBy(node => node.Id.Value)
                .Select(node => new RoadNodeSnapshot(node.Id.Value, ToPosition(node.Position))
                {
                    Signals = SignalsAt(roads, node.Id, junctions[node.Id], seconds) ?? ButtonSignalsAt(roads, node.Id, technique),
                    Crossings = CrossingsAt(roads, node.Id, seconds, technique),
                }),
        ];

        RoadSegmentSnapshot[] segments =
        [
            .. roads.Segments
                .OrderBy(segment => segment.Id.Value)
                .Select(segment => new RoadSegmentSnapshot(
                    segment.Id.Value,
                    segment.Start.Value,
                    segment.End.Value,
                    [.. roads.PolylineOf(segment.Id).Select(ToPosition)],
                    [.. world.StretchesOf(segment.Id).Select(ToStretch)])
                {
                    Kind = segment.Kind switch
                    {
                        RoadKind.Footpath => RoadKindSnapshot.Footpath,
                        RoadKind.Tramway => RoadKindSnapshot.Tramway,
                        RoadKind.Rail => RoadKindSnapshot.Rail,
                        _ => RoadKindSnapshot.Road,
                    },
                    HasTram = segment.HasTram,
                    Pavements = ToPavements(segment.Pavements),
                    SpeedLimit = segment.SpeedLimit,
                    StopAtStart = IsButton(roads, segment, segment.Start)
                        ? Crossings.StopBefore : StopAt(junctions[segment.Start], segment.Id, atStart: true, radius),
                    StopAtEnd = IsButton(roads, segment, segment.End)
                        ? Crossings.StopBefore : StopAt(junctions[segment.End], segment.Id, atStart: false, radius),
                    LanesForward = segment.LanesForward,
                    LanesBackward = segment.LanesBackward,
                    ArrowsForward = ArrowsAt(roads, junctions, segment, atStart: false),
                    ArrowsBackward = ArrowsAt(roads, junctions, segment, atStart: true),
                }),
        ];

        return new RoadsSnapshot(nodes, segments)
        {
            LevelCrossings =
            [
                .. roads.LevelCrossings.Select(crossing => new LevelCrossingSnapshot(
                    crossing.Road.Value, crossing.Rail.Value, ToPosition(crossing.Position), crossing.RoadHeading,
                    crossing.RailHeading, crossing.RoadReach, crossing.RoadHalfWidth,
                    technique?.LevelCrossingStateOf(roads, crossing) switch
                    {
                        LevelCrossingState.Warning => LevelCrossingStateSnapshot.Warning,
                        LevelCrossingState.Closed => LevelCrossingStateSnapshot.Closed,
                        _ => LevelCrossingStateSnapshot.Open,
                    })),
            ],
        };
    }

    // The lights as they will be for the next step, which is the one that starts now.
    private static SignalArmSnapshot[]? SignalsAt(RoadNetwork roads, NodeId node, Junction? junction, double seconds) =>
        roads.SignalAt(node) is { } signal && junction is not null
            // An arm that brings no traffic in, being one-way out, has no light.
            ? [.. junction.Arms.Where(arm => junction.LanesInto(arm) > 0).Select(arm => new SignalArmSnapshot(arm.Segment.Value, arm.AtStart, junction.IsGreen(arm, signal, seconds))
            {
                LaneGreens = [.. Enumerable.Range(0, junction.LanesInto(arm)).Select(lane => junction.IsGreen(arm, lane, signal, seconds))],
            })]
            : null;

    private static CrossingSnapshot[]? CrossingsAt(RoadNetwork roads, NodeId node, double seconds, AgentTechnique? technique)
    {
        if (technique?.CrossingsAt(roads, node, seconds) is not { Count: > 0 } crossings)
        {
            return null;
        }

        return
        [
            .. crossings.Select(crossing => new CrossingSnapshot(
                crossing.Arm.Segment.Value,
                crossing.Arm.AtStart,
                crossing.HasLight ? CrossingKindSnapshot.Signalled : CrossingKindSnapshot.Zebra,
                crossing.Distance)
            {
                Walk = crossing.Walk,
            }),
        ];
    }

    private static bool IsButton(RoadNetwork roads, RoadSegment segment, NodeId node) =>
        segment.Kind != RoadKind.Footpath && roads.CrossingAt(node) is { Kind: CrossingKind.Signalled }
        && Crossings.BetweenJunctions(roads, node);

    // The lights vehicles see at a push-button crossing.
    private static SignalArmSnapshot[]? ButtonSignalsAt(RoadNetwork roads, NodeId node, AgentTechnique? technique)
    {
        if (technique is null || roads.CrossingAt(node) is not { Kind: CrossingKind.Signalled }
            || !Crossings.BetweenJunctions(roads, node))
        {
            return null;
        }

        bool green = technique.PushStageAt(node) == PushStage.Vehicles;
        return
        [
            .. roads.SegmentsAt(node).Where(id => roads.GetSegment(id) is { Kind: not RoadKind.Footpath } road
                && road.CanDrive(road.End == node)).Distinct().OrderBy(id => id.Value).Select(id =>
            {
                RoadSegment segment = roads.GetSegment(id);
                bool atStart = segment.Start == node;
                return new SignalArmSnapshot(id.Value, atStart, green)
                {
                    LaneGreens = [.. Enumerable.Repeat(green, atStart ? segment.LanesBackward : segment.LanesForward)],
                };
            }),
        ];
    }

    private static TurnArrowsSnapshot[] ArrowsAt(
        RoadNetwork roads, Dictionary<NodeId, Junction?> junctions, RoadSegment segment, bool atStart)
    {
        if (segment.Kind is RoadKind.Footpath or RoadKind.Rail)
        {
            return [];
        }

        var arm = new JunctionArm(segment.Id, atStart);
        IReadOnlyList<TurnArrows> arrows = junctions[atStart ? segment.Start : segment.End] is { } junction
            ? junction.ArrowsAt(arm)
            : roads.TurnArrowsAt(arm);
        return [.. arrows.Select(ToArrows)];
    }

    private static PavementsSnapshot ToPavements(Pavements pavements) =>
        ((pavements & Pavements.Left) != 0 ? PavementsSnapshot.Left : 0)
        | ((pavements & Pavements.Right) != 0 ? PavementsSnapshot.Right : 0);

    private static TurnArrowsSnapshot ToArrows(TurnArrows arrows) =>
        ((arrows & TurnArrows.Left) != 0 ? TurnArrowsSnapshot.Left : 0)
        | ((arrows & TurnArrows.Through) != 0 ? TurnArrowsSnapshot.Through : 0)
        | ((arrows & TurnArrows.Right) != 0 ? TurnArrowsSnapshot.Right : 0);

    private static RoadStretchSnapshot ToStretch(RoadStretch stretch) =>
        new(
            stretch.Level switch
            {
                RoadLevel.Ground => RoadLevelKind.Ground,
                RoadLevel.Bridge => RoadLevelKind.Bridge,
                RoadLevel.Tunnel => RoadLevelKind.Tunnel,
                RoadLevel other => throw new InvalidOperationException($"Road level {other} has no snapshot equivalent."),
            },
            [.. stretch.Points.Select(ToPosition)]);

    private static Position ToPosition(Point3 point) => new(point.X, point.Y, point.Z);
}
