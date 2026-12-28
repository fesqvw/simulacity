using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Simulator;

namespace Simulacity.Tests;

public class SnapshotBuilderTests
{
    private readonly Simulation _simulation = Instant.Simulation(new World(new LandGrid(3, 2, 10)));

    [Fact]
    public void An_empty_world_gives_its_tick_land_and_no_roads()
    {
        _simulation.Step();

        SimulationSnapshot snapshot = SnapshotBuilder.From(_simulation);

        Assert.Equal(1, snapshot.Tick);
        Assert.Equal((3, 2, 10.0), (snapshot.Land.Width, snapshot.Land.Height, snapshot.Land.CellSize));
        Assert.Equal(6, snapshot.Land.Cells.Count);
        Assert.Equal(12, snapshot.Land.CornerElevations.Count);
        Assert.Empty(snapshot.Roads.Nodes);
        Assert.Empty(snapshot.Roads.Segments);
        Assert.Empty(snapshot.Buildings);
    }

    [Fact]
    public void An_empty_world_has_no_agents_and_ticks_of_the_simulations_length()
    {
        SimulationSnapshot snapshot = SnapshotBuilder.From(_simulation);

        Assert.Empty(snapshot.Agents);
        Assert.Equal(Simulation.TickSeconds, snapshot.TickSeconds);
    }

    [Fact]
    public void Agents_are_sent_with_their_kind_position_heading_and_state_sorted_by_id()
    {
        RoadNetwork roads = _simulation.World.Roads;
        NodeId west = roads.AddNode(new Point3(0, 0, 0)).Id;
        NodeId east = roads.AddNode(new Point3(20, 0, 0)).Id;
        NodeId north = roads.AddNode(new Point3(20, 20, 0)).Id;
        roads.AddSegment(west, east);
        roads.AddSegment(east, north);
        Agent person = _simulation.AddAgent(AgentKind.Person, west, speed: 5);
        Agent vehicle = _simulation.AddAgent(AgentKind.Vehicle, west, speed: 10);
        Agent waiting = _simulation.AddAgent(AgentKind.Person, east);
        Assert.True(_simulation.SendAgent(person, north));
        Assert.True(_simulation.SendAgent(vehicle, east));
        _simulation.Step();
        _simulation.Step(); // The vehicle has arrived at 20 m; the person has walked 10 m.

        SimulationSnapshot snapshot = SnapshotBuilder.From(_simulation);

        Assert.Equal(
            [
                new AgentSnapshot(person.Id.Value, AgentSnapshotKind.Person, new Position(10, 5.2, 0), 0, AgentSnapshotState.Travelling)
                {
                    CurrentSpeed = 5,
                    OnWalk = new WalkLocationSnapshot { Ahead = [new Position(10, 5.2, 0), new Position(14.8, 5.2, 0), new Position(14.8, 15.4, 0)] },
                },
                new AgentSnapshot(vehicle.Id.Value, AgentSnapshotKind.Vehicle, new Position(20, 0, 0), 0, AgentSnapshotState.Arrived),
                new AgentSnapshot(waiting.Id.Value, AgentSnapshotKind.Person, new Position(14.8, 5.2, 0), 0, AgentSnapshotState.Idle),
            ],
            snapshot.Agents.Select(Rounded));
        Assert.Equal(2, snapshot.Tick);
    }

    // Pavement positions are sums such as 3.25 + 1.95, which don't come out to the last digit.
    private static AgentSnapshot Rounded(AgentSnapshot agent)
    {
        static Position Round(Position p) => new(Math.Round(p.X, 6), Math.Round(p.Y, 6), Math.Round(p.Z, 6));
        return agent with
        {
            Position = Round(agent.Position),
            OnWalk = agent.OnWalk is { } walk ? walk with { Ahead = [.. walk.Ahead.Select(Round)] } : null,
        };
    }

    [Fact]
    public void An_agent_heading_north_is_sent_with_a_heading_of_a_quarter_turn()
    {
        RoadNetwork roads = _simulation.World.Roads;
        NodeId south = roads.AddNode(new Point3(5, 0, 0)).Id;
        NodeId north = roads.AddNode(new Point3(5, 20, 0)).Id;
        roads.AddSegment(south, north);
        Agent agent = _simulation.AddAgent(AgentKind.Person, south, speed: 5);
        Assert.True(_simulation.SendAgent(agent, north));
        _simulation.Step();

        AgentSnapshot sent = Assert.Single(SnapshotBuilder.From(_simulation).Agents);

        // On a pavement beside the road, 5.2 m from its middle.
        Assert.Equal(5.2, Math.Abs(sent.Position.X - 5), 9);
        Assert.Equal(5, sent.Position.Y, 9);
        Assert.Equal(Math.PI / 2, sent.Heading, 9);
    }

    [Fact]
    public void Buildings_are_sent_with_their_kind_and_cell_sorted_by_id()
    {
        World world = _simulation.World;
        Building removed = world.AddBuilding(BuildingType.Industrial, 0, 0);
        world.AddBuilding(BuildingType.Commercial, 2, 1);
        world.AddBuilding(BuildingType.Residential, 1, 0);
        world.RemoveBuilding(removed.Id);
        world.AddBuilding(BuildingType.Industrial, 0, 0);

        Assert.Equal(
            [
                new BuildingSnapshot(2, BuildingKind.Commercial, 2, 1),
                new BuildingSnapshot(3, BuildingKind.Residential, 1, 0),
                new BuildingSnapshot(4, BuildingKind.Industrial, 0, 0),
            ],
            SnapshotBuilder.From(_simulation).Buildings);
    }

    [Fact]
    public void Cells_are_listed_row_by_row_from_the_south_west()
    {
        _simulation.World.Land[2, 0] = LandType.Water;
        _simulation.World.Land[0, 1] = LandType.Water;

        LandSnapshot land = SnapshotBuilder.From(_simulation).Land;

        Assert.Equal(
            [LandKind.Ground, LandKind.Ground, LandKind.Water, LandKind.Water, LandKind.Ground, LandKind.Ground],
            land.Cells);
    }

    [Fact]
    public void Corner_elevations_are_listed_row_by_row_from_the_south_west()
    {
        _simulation.World.Land.SetCornerElevation(3, 0, 4);
        _simulation.World.Land.SetCornerElevation(0, 1, -1);
        _simulation.World.Land.SetCornerElevation(2, 2, 9);

        LandSnapshot land = SnapshotBuilder.From(_simulation).Land;

        Assert.Equal([0, 0, 0, 4, -1, 0, 0, 0, 0, 0, 9, 0], land.CornerElevations);
    }

    [Fact]
    public void Roads_are_sent_as_drawable_polylines_sorted_by_id()
    {
        RoadNetwork roads = _simulation.World.Roads;
        RoadNode a = roads.AddNode(new Point3(0, 0, 0));
        RoadNode b = roads.AddNode(new Point3(20, 0, 0));
        RoadNode c = roads.AddNode(new Point3(20, 20, 5));
        RoadSegment removed = roads.AddSegment(a.Id, b.Id);
        RoadSegment bridge = roads.AddSegment(b.Id, c.Id, new PolylineShape([new Point3(20, 10, 8)]));
        RoadSegment straight = roads.AddSegment(a.Id, b.Id);
        roads.RemoveSegment(removed.Id);

        RoadsSnapshot snapshot = SnapshotBuilder.From(_simulation).Roads;

        Assert.Equal(
            [
                new RoadNodeSnapshot(1, new Position(0, 0, 0)),
                new RoadNodeSnapshot(2, new Position(20, 0, 0)),
                new RoadNodeSnapshot(3, new Position(20, 20, 5)),
            ],
            snapshot.Nodes);
        Assert.Collection(
            snapshot.Segments,
            segment =>
            {
                Assert.Equal((bridge.Id.Value, 2, 3), (segment.Id, segment.Start, segment.End));
                Assert.Equal([new Position(20, 0, 0), new Position(20, 10, 8), new Position(20, 20, 5)], segment.Points);
            },
            segment =>
            {
                Assert.Equal((straight.Id.Value, 1, 2), (segment.Id, segment.Start, segment.End));
                Assert.Equal([new Position(0, 0, 0), new Position(20, 0, 0)], segment.Points);
            });
    }

    [Fact]
    public void Segments_are_sent_with_their_bridge_and_tunnel_stretches()
    {
        RoadNetwork roads = _simulation.World.Roads;
        RoadNode a = roads.AddNode(new Point3(0, 5, 0));
        RoadNode b = roads.AddNode(new Point3(20, 5, 0));
        roads.AddSegment(a.Id, b.Id, new PolylineShape([new Point3(10, 5, -10)]));

        RoadSegmentSnapshot segment = Assert.Single(SnapshotBuilder.From(_simulation).Roads.Segments);

        Assert.Equal(
            [RoadLevelKind.Ground, RoadLevelKind.Tunnel, RoadLevelKind.Ground],
            segment.Stretches.Select(stretch => stretch.Level));
        Assert.Equal(new Position(0, 5, 0), segment.Stretches[0].Points[0]);
        Assert.Equal(new Position(10, 5, -10), segment.Stretches[1].Points[1]);
        Assert.Equal(new Position(20, 5, 0), segment.Stretches[2].Points[^1]);
    }

    [Fact]
    public void A_snapshot_is_a_copy_that_later_changes_do_not_affect()
    {
        SimulationSnapshot before = SnapshotBuilder.From(_simulation);

        _simulation.World.Land[0, 0] = LandType.Water;
        _simulation.World.Roads.AddNode(new Point3(1, 1, 0));

        Assert.Equal(LandKind.Ground, before.Land.Cells[0]);
        Assert.Empty(before.Roads.Nodes);

        _simulation.World.AddBuilding(BuildingType.Residential, 1, 1);
        Assert.Empty(before.Buildings);
    }
}
