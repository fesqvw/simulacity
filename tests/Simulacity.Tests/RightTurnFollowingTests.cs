using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Xunit.Abstractions;

namespace Simulacity.Tests;

/// <summary>
/// The way round a right turn in the lanes is shorter than along the middle of the road, so a vehicle follows one
/// that has gone round farther back than usual (decision 0048).
/// </summary>
public class RightTurnFollowingTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, 6.5)]
    [InlineData(3, 14)]
    public void One_behind_keeps_more_room_round_a_right_turn_from_a_wide_road(int lanes, double atLeast)
    {
        var world = new World(new LandGrid(60, 60, 10));
        NodeId Node(double x, double y) => world.Roads.AddNode(new Point3(x, y, 0)).Id;
        NodeId west = Node(100, 300), middle = Node(300, 300), east = Node(400, 300), south = Node(300, 150);
        foreach ((NodeId from, NodeId to) in new[] { (west, middle), (middle, east), (middle, south) })
        {
            foreach (RoadSegment segment in world.AddRoad(from, to).Segments)
            {
                world.Roads.SetLanes(segment.Id, lanes, lanes);
            }
        }

        world.Roads.SetSignal(middle, new TrafficSignal(10));

        var technique = new AgentTechnique();
        var vehicles = new List<Agent>();
        double closest = double.PositiveInfinity;
        for (int tick = 0; tick < 200; tick++)
        {
            if (tick < 12)
            {
                Agent agent = technique.AddAgent(world, AgentKind.Vehicle, west, 14);
                technique.Send(world, agent, south);
                vehicles.Add(agent);
            }

            technique.Step(world, 1);

            // One about to turn, behind one that has: the distance between them along the road.
            foreach (Agent behind in vehicles.Where(v => v.State == AgentState.Travelling && v.StepIndex == 0))
            {
                double toNode = behind.Route!.Steps[0].Length - behind.DistanceOnStep;
                foreach (Agent ahead in vehicles.Where(v => v.State == AgentState.Travelling && v.StepIndex == 1))
                {
                    if (toNode < 5 && behind.DistanceOnStep > 0)
                    {
                        closest = Math.Min(closest, toNode + ahead.DistanceOnStep);
                    }
                }
            }
        }

        output.WriteLine($"{closest:F1} m");
        Assert.All(vehicles, v => Assert.NotEqual(AgentState.Travelling, v.State));
        Assert.True(closest >= atLeast - 1e-6 && closest < double.PositiveInfinity, $"{closest:F1} m");
    }
}
