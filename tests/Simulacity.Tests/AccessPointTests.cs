using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Trips that start and end beside buildings, part way along a road (decision 0045).</summary>
public class AccessPointTests
{
    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly AgentTechnique _agents = new();
    private readonly NodeId _west, _east;
    private readonly SegmentId _street;

    public AccessPointTests()
    {
        _west = _world.Roads.AddNode(new Point3(0, 100, 0)).Id;
        _east = _world.Roads.AddNode(new Point3(400, 100, 0)).Id;
        _street = _world.AddRoad(_west, _east).Segments[0].Id;
    }

    private void Run(Agent agent)
    {
        for (int tick = 0; tick < 500 && agent.State == AgentState.Travelling; tick++)
        {
            _agents.Step(_world, 1);
        }
    }

    [Fact]
    public void One_long_unable_to_pull_out_goes_the_other_way()
    {
        // A second road from end to end, round to the north, so both ways along the street lead to the eastern part.
        NodeId northWest = _world.Roads.AddNode(new Point3(0, 200, 0)).Id;
        NodeId northEast = _world.Roads.AddNode(new Point3(400, 200, 0)).Id;
        _world.AddRoad(_west, northWest);
        _world.AddRoad(northWest, northEast);
        _world.AddRoad(northEast, _east);
        var technique = new AgentTechnique(new AgentOptions { GiveUpAfterSeconds = double.PositiveInfinity });

        // One that stands for good just past where the other waits.
        Agent standing = technique.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, 100));
        technique.Send(_world, standing, new RoadPoint(_street, 350));
        technique.Step(_world, 1);
        standing.Speed = 0;
        for (int tick = 0; tick < 10; tick++)
        {
            technique.Step(_world, 1);
        }

        var goal = new RoadPoint(_street, 350);
        Agent waiting = technique.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, standing.DistanceOnStep - 3));
        technique.Send(_world, waiting, goal);
        for (int tick = 0; tick < 300 && waiting.State == AgentState.Travelling; tick++)
        {
            technique.Step(_world, 1);
        }

        Assert.Equal((AgentState.Arrived, goal), (waiting.State, waiting.At.GetValueOrDefault()));
        Assert.Equal((AgentState.Arrived, goal), (waiting.State, waiting.At!.Value));
    }

    [Fact]
    public void A_building_is_reached_at_the_road_in_front_of_it()
    {
        BuildingId shop = _world.AddBuilding(BuildingType.Commercial, 20, 10).Id;

        RoadPoint at = _world.AccessPointOf(shop, 100)!.Value;
        Assert.Equal(_street, at.Segment);
        Assert.Equal(205, at.Offset, 6);
        Assert.Null(_world.AccessPointOf(shop, 2));
    }

    [Fact]
    public void An_access_point_keeps_clear_of_a_junction()
    {
        var north = _world.Roads.AddNode(new Point3(200, 200, 0)).Id;
        BuildingId shop = _world.AddBuilding(BuildingType.Commercial, 19, 10).Id;
        NodeId middle = _world.Roads.AddNode(new Point3(200, 100, 0)).Id;
        _world.Roads.RemoveSegment(_street);
        _world.AddRoad(_west, middle);
        _world.AddRoad(middle, _east);
        _world.AddRoad(middle, north);

        RoadPoint at = _world.AccessPointOf(shop, 100)!.Value;

        Assert.True(at.PositionIn(_world.Roads).DistanceTo(new Point3(200, 100, 0)) >= 10.5 - 1e-9);
    }

    [Fact]
    public void A_trip_runs_from_one_point_to_another_and_leaves_the_road_there()
    {
        Agent agent = _agents.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, 300));
        Assert.True(_agents.Send(_world, agent, new RoadPoint(_street, 50)));
        Assert.True(agent.IsPullingOut);

        Run(agent);

        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(new Point3(50, 100, 0), agent.Position);
        Assert.Equal(new RoadPoint(_street, 50), agent.At);
        Assert.Null(agent.Node);

        // And on from there to a node.
        Assert.True(_agents.Send(_world, agent, _east));
        Run(agent);
        Assert.Equal(_east, agent.Node);
    }

    [Fact]
    public void Nobody_pulls_out_in_front_of_one_that_could_not_stop()
    {
        Agent passing = _agents.AddAgent(_world, AgentKind.Vehicle, _west);
        _agents.Send(_world, passing, _east);
        while (passing.Position.X < 90)
        {
            _agents.Step(_world, 1);
        }

        Agent agent = _agents.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, passing.Position.X + 8));
        _agents.Send(_world, agent, new RoadPoint(_street, 380));
        _agents.Step(_world, 1);

        Assert.True(agent.IsPullingOut);
        _agents.Step(_world, 1);
        _agents.Step(_world, 1);
        Assert.False(agent.IsPullingOut);
        Assert.True(passing.Position.X > agent.Position.X);
    }

    [Fact]
    public void Those_behind_leave_room_for_one_that_has_waited_long_even_if_the_queue_stands()
    {
        // One standing just past the driveway.
        Agent standing = _agents.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, 208), speed: 0);
        _agents.Send(_world, standing, _east);
        _agents.Step(_world, 1);
        Agent waiting = _agents.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, 205));
        _agents.Send(_world, waiting, _east);
        Agent behind = _agents.AddAgent(_world, AgentKind.Vehicle, _west);
        _agents.Send(_world, behind, _east);

        for (int tick = 0; tick < 60; tick++)
        {
            _agents.Step(_world, 1);
        }

        Assert.True(waiting.IsPullingOut);
        Assert.Equal(205 - _agents.Options.MinimumSpacing, behind.Position.X, 1);
    }

    [Theory]
    [InlineData(11, true)]
    [InlineData(8, false)]
    public void Crossing_the_road_to_pull_out_gives_way_to_oncoming_traffic(int row, bool waits)
    {
        // A building north of the street is across it for one setting off eastwards.
        BuildingId home = _world.AddBuilding(BuildingType.Residential, 20, row).Id;
        Agent oncoming = _agents.AddAgent(_world, AgentKind.Vehicle, _east);
        _agents.Send(_world, oncoming, _west);
        while (oncoming.Position.X > 240)
        {
            _agents.Step(_world, 1);
        }

        Agent agent = _agents.AddAgent(_world, AgentKind.Vehicle, _world.AccessPointOf(home, 100)!.Value);
        _agents.Send(_world, agent, _east);
        _agents.Step(_world, 1);

        Assert.Equal(waits, agent.IsPullingOut);
        Run(agent);
        Assert.Equal(AgentState.Arrived, agent.State);
    }

    [Fact]
    public void A_road_split_at_the_destination_is_still_arrived_on()
    {
        Agent agent = _agents.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, 20));
        _agents.Send(_world, agent, new RoadPoint(_street, 350));
        for (int tick = 0; tick < 5; tick++)
        {
            _agents.Step(_world, 1);
        }

        _world.AddRoad(_world.Roads.AddNode(new Point3(200, 50, 0)).Id, _world.Roads.AddNode(new Point3(200, 200, 0)).Id);
        Run(agent);

        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(350, agent.Position.X, 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void One_still_waiting_to_pull_out_may_set_off_the_other_way(bool removeRoad)
    {
        // A loop: on east and up, or back west and round the top, which is much longer.
        NodeId corner = _world.Roads.AddNode(new Point3(400, 200, 0)).Id;
        NodeId top = _world.Roads.AddNode(new Point3(0, 200, 0)).Id;
        SegmentId up = _world.AddRoad(_east, corner).Segments[0].Id;
        _world.AddRoad(corner, top);
        _world.AddRoad(top, _west);
        Agent agent = _agents.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, 200));
        _agents.Send(_world, agent, corner);
        Assert.True(agent.Route!.Steps[0].Forward);

        if (removeRoad)
        {
            _world.Roads.RemoveSegment(up);
        }
        else
        {
            _world.Roads.SetSpeedLimit(up, 0.3);
        }

        _agents.Step(_world, 1);

        // It had no road to finish, so it needn't go east first, and it is still where it was.
        Assert.False(agent.Route!.Steps[0].Forward);
        Run(agent);
        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(corner, agent.Node);
    }

    [Fact]
    public void One_still_waiting_to_pull_out_can_be_sent_elsewhere()
    {
        Agent agent = _agents.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(_street, 200));
        _agents.Send(_world, agent, _east);

        Assert.True(_agents.Send(_world, agent, new RoadPoint(_street, 50)));

        Assert.True(agent.IsPullingOut);
        Assert.False(agent.Route!.Steps[0].Forward);
        Run(agent);
        Assert.Equal(new RoadPoint(_street, 50), agent.At);
    }
}
