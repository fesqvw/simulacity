using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Demand;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

public class CommuterSystemTests
{
    // A street along y = 100 with nodes every 100 m: _n[0] at x = 0 up to _n[5] at x = 500.
    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly Simulation _simulation;
    private readonly NodeId[] _n;
    private readonly SegmentId[] _s;

    // Everyone leaves exactly at 07:00 and 17:00, so the tests can say exactly when things happen.
    // Cars only, on the 1,440 s day the tick numbers here go by. Walking and the day's defaults have tests of their own.
    private static readonly CommuterOptions Cars = new() { Modes = TravelModes.Car, DayLengthSeconds = 1440, StartHour = 6 };
    private static readonly CommuterOptions Together = Cars with { DepartureSpreadHours = 0 };

    public CommuterSystemTests()
    {
        _simulation = Instant.Simulation(_world);
        _n = [.. Enumerable.Range(0, 6).Select(i => _world.Roads.AddNode(new Point3(i * 100, 100, 0)).Id)];
        _s = [.. Enumerable.Range(0, 5).Select(i => _world.AddRoad(_n[i], _n[i + 1]).Segments[0].Id)];
    }

    private BuildingId At(BuildingType type, int node, int offset = 0) => _world.AddBuilding(type, (node * 10) + offset, 10).Id;

    /// <summary>One home at node 0 (20 residents) and two shops with 20 jobs between them at node <paramref name="workNode"/>.</summary>
    private CommuterSystem HomeAndWork(int workNode = 1, CommuterOptions? options = null)
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Commercial, workNode);
        At(BuildingType.Commercial, workNode, 1);
        return _simulation.EnableCommuters(options ?? Together);
    }

    private int StepUntil(Func<bool> condition, int limit = 5000)
    {
        for (int i = 0; i < limit; i++)
        {
            if (condition())
            {
                return i;
            }

            _simulation.Step();
        }

        throw new Xunit.Sdk.XunitException("The condition didn't come true in time.");
    }

    private void Steps(int count)
    {
        for (int i = 0; i < count; i++)
        {
            _simulation.Step();
        }
    }

    private void AssertConsistent()
    {
        CommuterSystem commuters = _simulation.Commuters!;
        Assert.Equal(commuters.Commuters.Count(commuter => commuter.Agent is not null), _simulation.Agents.Count);
        foreach (Commuter commuter in commuters.Commuters)
        {
            if (commuter.Agent is { } agent)
            {
                Assert.Contains(agent, _simulation.Agents);
                Assert.True(commuter.Leg is CommuterLeg.ToWork or CommuterLeg.ToHome);
            }
            else
            {
                Assert.True(commuter.Leg is CommuterLeg.AtHome or CommuterLeg.AtWork);
            }
        }
    }

    [Fact]
    public void A_simulation_does_not_commute_until_asked()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Industrial, 1);

        Steps(2000);

        Assert.Null(_simulation.Commuters);
        Assert.Empty(_simulation.Agents);
    }

    [Fact]
    public void Commuting_needs_the_agent_technique()
    {
        var simulation = new Simulation(_world, new RecordingTechnique());

        Assert.Throws<InvalidOperationException>(() => simulation.EnableCommuters());
    }

    private sealed class RecordingTechnique : ISimulationTechnique
    {
        public void Step(World world, double deltaSeconds)
        {
        }
    }

    [Fact]
    public void Switching_it_on_makes_a_plan_straight_away()
    {
        CommuterSystem commuters = HomeAndWork();

        CommuterStatistics statistics = commuters.Statistics;
        Assert.Same(commuters, _simulation.Commuters);
        Assert.Equal(20, statistics.Residents);
        Assert.Equal(20, statistics.Employed);
        Assert.Equal(0, statistics.Unemployed);
        Assert.Equal(20, statistics.Jobs);
        Assert.Equal(0, statistics.Vacancies);
        Assert.Equal(2, statistics.Commuters);
        Assert.Equal(2, statistics.AtHome);
        Assert.Equal(0, statistics.AgentsActive);
        Assert.Equal(6, statistics.TimeOfDayHours);
        Assert.Equal(0, statistics.Day);
        Assert.Equal([10, 10], commuters.Commuters.Select(commuter => commuter.Residents));
    }

    [Fact]
    public void One_agent_stands_for_a_number_of_residents()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Commercial, 1);
        At(BuildingType.Commercial, 1, 1);

        CommuterSystem seven = _simulation.EnableCommuters(Cars with { ResidentsPerAgent = 7 });
        // Each home-and-workplace pair is split on its own: 10 residents go to each of two shops.
        Assert.Equal([7, 3, 7, 3], seven.Commuters.Select(commuter => commuter.Residents));

        CommuterSystem all = _simulation.EnableCommuters(Cars with { ResidentsPerAgent = 1000 });
        Assert.Equal([10, 10], all.Commuters.Select(commuter => commuter.Residents));
    }

    [Fact]
    public void Commuters_leave_for_work_at_seven_and_not_before()
    {
        CommuterSystem commuters = HomeAndWork();

        Steps(59);
        Assert.Empty(_simulation.Agents);
        Assert.Equal(6.0 + (59.0 / 60), commuters.TimeOfDayHours, 6);

        Steps(1);

        Assert.Equal(7.0, commuters.TimeOfDayHours, 6);
        Assert.Equal(2, _simulation.Agents.Count);
        Assert.All(commuters.Commuters, commuter => Assert.Equal(CommuterLeg.ToWork, commuter.Leg));
        Assert.Equal(2, commuters.Statistics.Travelling);
        AssertConsistent();
    }

    [Fact]
    public void The_agents_drive_to_work_and_are_then_off_the_road()
    {
        CommuterSystem commuters = HomeAndWork();
        StepUntil(() => _simulation.Agents.Count > 0);
        Agent agent = _simulation.Agents[0];
        Point3 start = agent.Position;
        Assert.Equal(AgentKind.Vehicle, agent.Kind);
        Assert.Equal(AgentState.Travelling, agent.State);

        Steps(3);
        Assert.True(agent.Position.X > start.X);

        StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtWork));
        Assert.Empty(_simulation.Agents);
        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(new Point3(106.5, 100, 0), agent.Position); // Outside the shop, clear of the node.
        Assert.Equal(2, commuters.Statistics.AtWork);
        AssertConsistent();
    }

    [Fact]
    public void They_stay_at_work_until_five_and_then_drive_home()
    {
        CommuterSystem commuters = HomeAndWork();
        StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtWork));

        StepUntil(() => commuters.TimeOfDayHours >= 16.9);
        Assert.All(commuters.Commuters, commuter => Assert.Equal(CommuterLeg.AtWork, commuter.Leg));
        Assert.Empty(_simulation.Agents);

        StepUntil(() => _simulation.Agents.Count > 0);
        Assert.Equal(17.0, commuters.TimeOfDayHours, 6);
        Assert.All(commuters.Commuters, commuter => Assert.Equal(CommuterLeg.ToHome, commuter.Leg));
        Agent agent = _simulation.Agents[0];
        Assert.Equal(new Point3(106.5, 100, 0), agent.Position);

        StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtHome));
        Assert.Empty(_simulation.Agents);
        Assert.Equal(new Point3(6.5, 100, 0), agent.Position);
        AssertConsistent();
    }

    [Fact]
    public void Every_day_is_the_same()
    {
        CommuterSystem commuters = HomeAndWork();
        var departures = new List<long>();
        int wasTravelling = 0;
        for (int tick = 0; tick < 3 * 1440; tick++)
        {
            _simulation.Step();
            int travelling = commuters.Statistics.Travelling;
            if (travelling > wasTravelling)
            {
                departures.Add(_simulation.Tick);
            }

            wasTravelling = travelling;
            AssertConsistent();
        }

        // 6:00 on day 0 is tick 0; 07:00 is tick 60 and 17:00 is tick 660, and every day has 1440 ticks.
        Assert.Equal([60, 660, 1500, 2100, 2940, 3540], departures);
        Assert.Equal(3, commuters.Day);
        Assert.Equal(2, commuters.Commuters.Count);
        Assert.Equal(6.0, commuters.TimeOfDayHours, 6);
    }

    [Fact]
    public void Departures_are_staggered_inside_the_window_and_the_same_every_run()
    {
        static List<(double Morning, double Evening)> Run()
        {
            var world = new World(new LandGrid(60, 60, 10));
            NodeId a = world.Roads.AddNode(new Point3(0, 100, 0)).Id;
            NodeId b = world.Roads.AddNode(new Point3(100, 100, 0)).Id;
            world.AddRoad(a, b);
            for (int i = 0; i < 4; i++)
            {
                world.AddBuilding(BuildingType.Residential, i, 10);
                world.AddBuilding(BuildingType.Commercial, 10 + i, 10);
                world.AddBuilding(BuildingType.Industrial, 10 + i, 11);
            }

            var simulation = Instant.Simulation(world);
            CommuterSystem commuters = simulation.EnableCommuters(Cars);
            return [.. commuters.Commuters.Select(commuter => (commuter.MorningDeparture, commuter.EveningDeparture))];
        }

        List<(double Morning, double Evening)> first = Run();
        List<(double Morning, double Evening)> second = Run();

        Assert.Equal(first, second);
        Assert.True(first.Count >= 8);
        Assert.All(first, times =>
        {
            Assert.InRange(times.Morning, 7 * 60, (8 * 60) - 1e-9);
            Assert.InRange(times.Evening, 17 * 60, (18 * 60) - 1e-9);
        });
        Assert.True(first.Select(times => times.Morning).Distinct().Count() > first.Count / 2);
    }

    [Fact]
    public void Staggered_commuters_really_leave_at_different_ticks()
    {
        CommuterSystem commuters = HomeAndWork(options: Cars with { ResidentsPerAgent = 2 });
        Assert.Equal(10, commuters.Commuters.Count);
        var departureTicks = new Dictionary<CommuterId, long>();
        for (int tick = 0; tick < 200; tick++)
        {
            _simulation.Step();
            foreach (Commuter commuter in commuters.Commuters.Where(commuter => commuter.Leg != CommuterLeg.AtHome))
            {
                departureTicks.TryAdd(commuter.Id, _simulation.Tick);
            }
        }

        Assert.Equal(10, departureTicks.Count);
        Assert.True(departureTicks.Values.Distinct().Count() >= 5);
        Assert.All(departureTicks.Values, tick => Assert.InRange(tick, 60, 120));
        Assert.Equal(
            commuters.Commuters.Select(commuter => Math.Ceiling(commuter.MorningDeparture) - 360).Order(),
            commuters.Commuters.Select(commuter => (double)departureTicks[commuter.Id] - 0).Order());
    }

    [Fact]
    public void A_commuter_whose_time_has_passed_waits_for_tomorrow_in_the_evening()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Commercial, 1);
        At(BuildingType.Commercial, 1, 1);
        CommuterSystem commuters = _simulation.EnableCommuters(Cars with { StartHour = 20, DepartureSpreadHours = 0 });

        Steps(60 * 10);

        // 06:00 the next day: nobody left home in the evening.
        Assert.Equal(1, commuters.Day);
        Assert.Equal(6.0, commuters.TimeOfDayHours, 6);
        Assert.All(commuters.Commuters, commuter => Assert.Equal(CommuterLeg.AtHome, commuter.Leg));
        Assert.Empty(_simulation.Agents);

        Steps(60);
        Assert.Equal(2, _simulation.Agents.Count);
    }

    [Fact]
    public void A_job_further_away_takes_longer_to_get_to()
    {
        CommuterSystem commuters = HomeAndWork(workNode: 5);
        int left = StepUntil(() => _simulation.Agents.Count > 0);
        int arrived = StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtWork));

        // 500 m at 50 km/h.
        Assert.InRange(left, 59, 61);
        Assert.InRange(arrived, 36, 38);
    }

    [Fact]
    public void People_can_walk_to_work()
    {
        CommuterSystem commuters = HomeAndWork(options: Together with { Modes = TravelModes.Foot });

        StepUntil(() => _simulation.Agents.Count > 0);

        Assert.All(_simulation.Agents, agent => Assert.Equal(AgentKind.Person, agent.Kind));
        Assert.All(_simulation.Agents, agent => Assert.InRange(agent.Speed, 1.2, 1.6));
        int walk = StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtWork));
        Assert.InRange(walk, 65, 95); // About 108 m from door to door for the farther shop.
    }

    [Fact]
    public void A_given_speed_overrides_the_default()
    {
        HomeAndWork(options: Cars with { AgentSpeed = 100, DepartureSpreadHours = 0 });

        StepUntil(() => _simulation.Agents.Count > 0);

        Assert.All(_simulation.Agents, agent => Assert.Equal(100, agent.Speed));
    }

    [Fact]
    public void Unemployed_residents_stay_home_all_day()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Residential, 0, 1);
        At(BuildingType.Commercial, 1);
        CommuterSystem commuters = _simulation.EnableCommuters(Together);

        Assert.Equal(40, commuters.Statistics.Residents);
        Assert.Equal(10, commuters.Statistics.Employed);
        Assert.Equal(30, commuters.Statistics.Unemployed);
        Assert.Single(commuters.Commuters);

        Steps(1440);

        Assert.Equal(1, commuters.Day);
        Assert.Equal(30, commuters.Statistics.Unemployed);
    }

    [Fact]
    public void Adding_a_workplace_puts_the_unemployed_to_work_and_sends_the_new_commuters_out()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Commercial, 1);
        CommuterSystem commuters = _simulation.EnableCommuters(Together);
        Assert.Equal(10, commuters.Statistics.Unemployed);

        Steps(10);
        At(BuildingType.Commercial, 2);
        Steps(1);

        Assert.Equal(0, commuters.Statistics.Unemployed);
        Assert.Equal(2, commuters.Commuters.Count);
        Assert.Equal(2, commuters.Commuters.Select(commuter => commuter.Work).Distinct().Count());
        Steps(50);
        Assert.Equal(2, _simulation.Agents.Count);
        AssertConsistent();
    }

    [Fact]
    public void A_nearer_job_takes_over_and_the_commuter_to_the_far_one_is_retired_once_home()
    {
        BuildingId home = At(BuildingType.Residential, 0);
        BuildingId far = At(BuildingType.Commercial, 4);
        BuildingId alsoFar = At(BuildingType.Commercial, 4, 1);
        CommuterSystem commuters = _simulation.EnableCommuters(Together);
        Assert.All(commuters.Commuters, commuter => Assert.Contains(commuter.Work, new[] { far, alsoFar }));
        Assert.Equal(2, commuters.Commuters.Count);

        StepUntil(() => _simulation.Agents.Count > 0);
        Commuter travelling = commuters.Commuters.First(commuter => commuter.Agent is not null);
        BuildingId near = At(BuildingType.Commercial, 1);
        At(BuildingType.Commercial, 1, 1);
        Steps(1);

        // 20 residents and 20 jobs nearby: everyone now works nearby, and the ones heading for the far jobs are retired.
        Assert.True(travelling.Retired);
        Assert.Contains(commuters.Commuters, commuter => commuter.Work == near && !commuter.Retired);
        Assert.Equal(20, commuters.Statistics.Employed);

        // The retired traveller finishes its trip, comes straight back, and is then gone.
        StepUntil(() => !commuters.Commuters.Contains(travelling));
        Assert.All(_simulation.Agents, agent => Assert.Contains(commuters.Commuters, commuter => commuter.Agent == agent));
        StepUntil(() => commuters.Commuters.All(commuter => !commuter.Retired));
        Assert.All(commuters.Commuters, commuter => Assert.Equal(home, commuter.Home));
        Assert.DoesNotContain(commuters.Commuters, commuter => commuter.Work == far || commuter.Work == alsoFar);
        AssertConsistent();
    }

    [Fact]
    public void Removing_the_workplace_sends_commuters_home_and_they_stop_commuting()
    {
        At(BuildingType.Residential, 0);
        BuildingId work = At(BuildingType.Industrial, 3);
        CommuterSystem commuters = _simulation.EnableCommuters(Together);
        StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtWork) && commuters.Commuters.Count > 0, 1000);
        Assert.Equal(2, commuters.Commuters.Count);

        _world.RemoveBuilding(work);
        Steps(130);

        Assert.Empty(commuters.Commuters);
        Assert.Empty(_simulation.Agents);
        Assert.Equal(20, commuters.Statistics.Unemployed);
        Steps(3000);
        Assert.Empty(_simulation.Agents);
    }

    [Fact]
    public void Removing_the_workplace_while_they_are_on_the_way_does_not_throw()
    {
        At(BuildingType.Residential, 0);
        BuildingId work = At(BuildingType.Industrial, 5);
        CommuterSystem commuters = _simulation.EnableCommuters(Together);
        StepUntil(() => _simulation.Agents.Count > 0);
        Steps(10);
        Assert.Equal(2, _simulation.Agents.Count);

        _world.RemoveBuilding(work);

        Steps(2000);
        Assert.Empty(commuters.Commuters);
        Assert.Empty(_simulation.Agents);
    }

    [Fact]
    public void Removing_the_home_while_at_work_drops_the_commuter()
    {
        BuildingId home = At(BuildingType.Residential, 0);
        At(BuildingType.Industrial, 1);
        CommuterSystem commuters = _simulation.EnableCommuters(Together);
        StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtWork) && commuters.Commuters.Count > 0, 1000);

        _world.RemoveBuilding(home);
        Steps(2);

        Assert.Empty(commuters.Commuters);
        Assert.Empty(_simulation.Agents);
        Assert.Equal(0, commuters.Statistics.Residents);
    }

    [Fact]
    public void Cutting_the_road_before_the_morning_keeps_people_home_and_mending_it_gets_them_moving()
    {
        CommuterSystem commuters = HomeAndWork(workNode: 3);
        Steps(30);
        _world.Roads.RemoveSegment(_s[1]);
        Steps(1);
        Assert.Equal(0, commuters.Statistics.Employed);
        Assert.Equal(20, commuters.Statistics.Unemployed);

        Steps(200);
        Assert.Empty(_simulation.Agents);
        Assert.All(commuters.Commuters, commuter => Assert.Equal(CommuterLeg.AtHome, commuter.Leg));

        _world.AddRoad(_n[1], _n[2]);
        Steps(1);
        Assert.Equal(20, commuters.Statistics.Employed);

        // It is already past seven, so the new commuters set off at once.
        Assert.Equal(2, _simulation.Agents.Count);
        StepUntil(() => commuters.Commuters.All(commuter => commuter.Leg == CommuterLeg.AtWork));
        AssertConsistent();
    }

    [Fact]
    public void Cutting_the_road_while_they_drive_never_leaves_stray_agents()
    {
        CommuterSystem commuters = HomeAndWork(workNode: 5);
        StepUntil(() => _simulation.Agents.Count > 0);
        Steps(10);
        Assert.Equal(2, _simulation.Agents.Count);

        _world.Roads.RemoveSegment(_s[3]);

        for (int i = 0; i < 3 * 1440; i++)
        {
            _simulation.Step();
            AssertConsistent();
        }

        // With the road cut at 300-400 m the job at node 5 can't be reached any more.
        Assert.Empty(_simulation.Agents);
        Assert.Equal(0, commuters.Statistics.Employed);
        Assert.All(commuters.Commuters, commuter => Assert.Equal(CommuterLeg.AtHome, commuter.Leg));
    }

    [Fact]
    public void A_commuter_stuck_on_the_road_is_taken_off_it_after_two_hours()
    {
        var options = Cars with { DepartureSpreadHours = 0, AgentSpeed = 1, AccessDistance = 50 };
        CommuterSystem commuters = HomeAndWork(workNode: 5, options: options);
        StepUntil(() => _simulation.Agents.Count > 0);
        Steps(150);
        Assert.All(_simulation.Agents, agent => Assert.InRange(agent.Position.X, 100, 200));

        // Cut the road ahead of and behind them, so they can neither carry on nor turn back.
        _world.Roads.RemoveSegment(_s[0]);
        _world.Roads.RemoveSegment(_s[2]);
        Steps(1);
        Assert.Equal(0, commuters.Statistics.Employed);
        Assert.Equal(2, _simulation.Agents.Count);

        Steps(70);
        Assert.Equal(2, _simulation.Agents.Count);
        Assert.All(_simulation.Agents, agent => Assert.Equal(AgentState.Idle, agent.State));

        Steps(60 * 2);
        Assert.Empty(_simulation.Agents);
        Assert.Empty(commuters.Commuters);
    }

    [Fact]
    public void Switching_off_takes_the_agents_off_the_road()
    {
        HomeAndWork();
        StepUntil(() => _simulation.Agents.Count > 0);

        _simulation.DisableCommuters();

        Assert.Null(_simulation.Commuters);
        Assert.Empty(_simulation.Agents);
        Steps(2000);
        Assert.Empty(_simulation.Agents);
    }

    [Fact]
    public void Switching_on_again_starts_over()
    {
        HomeAndWork();
        StepUntil(() => _simulation.Agents.Count > 0);
        CommuterSystem first = _simulation.Commuters!;

        CommuterSystem second = _simulation.EnableCommuters(Together);

        Assert.NotSame(first, second);
        Assert.Empty(_simulation.Agents);
        Assert.Equal(6, second.TimeOfDayHours);
        Assert.Equal(2, second.Commuters.Count);
    }

    [Fact]
    public void Commuting_runs_alongside_agents_added_by_hand()
    {
        HomeAndWork();
        Agent mine = _simulation.AddAgent(AgentKind.Person, _n[0]);
        Assert.True(_simulation.SendAgent(mine, _n[5]));

        StepUntil(() => _simulation.Agents.Count > 1);
        Steps(2000);

        Assert.Contains(mine, _simulation.Agents);
        Assert.Equal(AgentState.Arrived, mine.State);
    }

    [Fact]
    public void An_agent_can_be_removed_and_its_ID_is_not_reused()
    {
        var technique = Instant.Technique();
        Agent first = technique.AddAgent(_world, AgentKind.Person, _n[0]);

        Assert.True(technique.RemoveAgent(first));
        Assert.False(technique.RemoveAgent(first));
        Assert.Empty(technique.Agents);
        Assert.Equal(new AgentId(first.Id.Value + 1), technique.AddAgent(_world, AgentKind.Person, _n[0]).Id);
        Assert.Throws<ArgumentNullException>(() => technique.RemoveAgent(null!));
    }

    [Fact]
    public void The_options_are_checked_when_switching_on()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _simulation.EnableCommuters(new CommuterOptions { ResidentsPerAgent = 0 }));
        Assert.Null(_simulation.Commuters);
    }

    [Fact]
    public void The_clock_can_only_move_forwards_by_a_real_amount()
    {
        CommuterSystem commuters = HomeAndWork();

        Assert.Throws<ArgumentOutOfRangeException>(() => commuters.Update(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => commuters.Update(double.NaN));
        commuters.Update(0);
        Assert.Equal(6, commuters.TimeOfDayHours);
    }

    [Fact]
    public void Nothing_in_the_world_changing_leaves_the_plan_alone_and_changing_it_makes_a_new_plan()
    {
        CommuterSystem commuters = HomeAndWork();
        CommuterAssignment before = commuters.Assignment;

        Steps(5);
        Assert.Same(before, commuters.Assignment);

        At(BuildingType.Commercial, 2);
        Steps(1);
        Assert.NotSame(before, commuters.Assignment);
    }

    [Fact]
    public void The_plan_is_worked_out_again_every_morning()
    {
        CommuterSystem commuters = HomeAndWork();
        CommuterAssignment before = commuters.Assignment;

        Steps(1080 - 1);
        Assert.Same(before, commuters.Assignment);
        Steps(1);

        Assert.NotSame(before, commuters.Assignment);
        Assert.Equal(before.Flows, commuters.Assignment.Flows);
        Assert.Equal(1, commuters.Day);
        Assert.Equal(0, commuters.TimeOfDayHours);
    }

    [Theory]
    [InlineData(20261221)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Whatever_happens_to_the_city_nothing_throws_and_no_agent_is_left_behind(int seed)
    {
        var random = new Random(seed);
        for (int k = 0; k < 6; k++)
        {
            At(BuildingType.Residential, k);
            At(BuildingType.Commercial, k, 1);
        }

        CommuterSystem commuters = _simulation.EnableCommuters(Cars with { ResidentsPerAgent = 5 });
        int agentTicks = 0;
        for (int tick = 0; tick < 4 * 1440; tick++)
        {
            if (tick % 17 == 0)
            {
                Mutate(random);
            }

            _simulation.Step();
            AssertConsistent();
            agentTicks += _simulation.Agents.Count;
        }

        Assert.True(commuters.Day >= 3);
        Assert.True(agentTicks > 0, "The commuters never went anywhere.");
    }

    private void Mutate(Random random)
    {
        RoadNetwork roads = _world.Roads;
        if (roads.Nodes.Count == 0)
        {
            roads.AddNode(new Point3(random.Next(0, 60) * 10, 100, 0));
            return;
        }

        switch (random.Next(6))
        {
            case 0:
                _world.RemoveBuilding(new BuildingId(random.Next(1, _world.Buildings.Count + 8)));
                break;
            case 1:
                try
                {
                    _world.AddBuilding((BuildingType)random.Next(3), random.Next(0, 60), random.Next(5, 15));
                }
                catch (ArgumentException)
                {
                }

                break;
            case 2 when roads.Segments.Count > 0:
                roads.RemoveSegment(roads.Segments.ElementAt(random.Next(roads.Segments.Count)).Id);
                break;
            case 3:
                try
                {
                    NodeId a = roads.Nodes.ElementAt(random.Next(roads.Nodes.Count)).Id;
                    NodeId b = roads.Nodes.ElementAt(random.Next(roads.Nodes.Count)).Id;
                    _world.AddRoad(a, b);
                }
                catch (ArgumentException)
                {
                }

                break;
            case 4:
                {
                    NodeId from = roads.Nodes.ElementAt(random.Next(roads.Nodes.Count)).Id;
                    NodeId to = roads.AddNode(new Point3(random.Next(0, 60) * 10, random.Next(5, 15) * 10, 0)).Id;
                    try
                    {
                        _world.AddRoad(from, to);
                    }
                    catch (ArgumentException)
                    {
                    }
                }

                break;
            default:
                foreach (RoadNode node in roads.Nodes.Where(node => roads.SegmentsAt(node.Id).Count == 0).Take(1).ToList())
                {
                    roads.RemoveNode(node.Id);
                }

                break;
        }
    }
}
