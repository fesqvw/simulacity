using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Demand;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

public class CommuterAssignmentTests
{
    // A street along y = 100 with nodes every 100 m: n[0] at x = 0 up to n[5] at x = 500.
    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly NodeId[] _n;

    public CommuterAssignmentTests()
    {
        _n = [.. Enumerable.Range(0, 6).Select(i => _world.Roads.AddNode(new Point3(i * 100, 100, 0)).Id)];
        for (int i = 0; i < 5; i++)
        {
            _world.AddRoad(_n[i], _n[i + 1]);
        }
    }

    /// <summary>A building on the north side of the street, standing beside node k (offset 0 to 3 for several beside one node).</summary>
    private BuildingId At(BuildingType type, int node, int offset = 0) => _world.AddBuilding(type, (node * 10) + offset, 10).Id;

    private CommuterAssignment Compute(CommuterOptions? options = null) => CommuterAssignment.Compute(_world, options ?? new CommuterOptions());

    [Fact]
    public void An_empty_world_has_nobody_to_assign()
    {
        CommuterAssignment assignment = Compute();

        Assert.Empty(assignment.Flows);
        Assert.Equal(0, assignment.Residents);
        Assert.Equal(0, assignment.Jobs);
        Assert.Equal(0, assignment.Unemployed);
        Assert.Equal(0, assignment.Vacancies);
    }

    [Fact]
    public void Residents_take_the_nearest_jobs_first()
    {
        BuildingId home = At(BuildingType.Residential, 0);
        BuildingId far = At(BuildingType.Industrial, 4);
        BuildingId near = At(BuildingType.Commercial, 1);

        CommuterAssignment assignment = Compute();

        // 20 residents: the 10 jobs 100 m away are taken before the 15 jobs 400 m away.
        Assert.Equal(
            [new CommuteFlow(home, near, 10, 100), new CommuteFlow(home, far, 10, 400)],
            assignment.Flows.OrderBy(flow => flow.Distance));
        Assert.Equal(20, assignment.Employed);
        Assert.Equal(0, assignment.Unemployed);
        Assert.Equal(5, assignment.Vacancies);
    }

    [Fact]
    public void The_nearest_pair_in_the_whole_city_is_matched_first()
    {
        // h1 has the lower ID, but h2 is nearer to both workplaces, so h2 takes both lots of jobs and h1 gets none.
        BuildingId h1 = At(BuildingType.Residential, 0);
        BuildingId h2 = At(BuildingType.Residential, 2);
        BuildingId work = At(BuildingType.Commercial, 3);
        BuildingId other = At(BuildingType.Commercial, 5);

        CommuterAssignment assignment = Compute();

        // The second shop stands past the end of the street, so its access point is 6.5 m short of the end.
        Assert.Equal([new CommuteFlow(h2, work, 10, 100), new CommuteFlow(h2, other, 10, 287)], assignment.Flows);
        Assert.Equal(20, assignment.Unemployed);
        Assert.True(h1.Value < h2.Value);
    }

    [Fact]
    public void Nobody_works_more_than_their_building_holds_and_nobody_has_two_jobs()
    {
        for (int k = 0; k < 6; k++)
        {
            At(BuildingType.Residential, k);
            At(BuildingType.Residential, k, 1);
            At(BuildingType.Commercial, k, 2);
            if (k % 2 == 0)
            {
                At(BuildingType.Industrial, k, 3);
            }
        }

        CommuterAssignment assignment = Compute();

        foreach (Building building in _world.Buildings.All)
        {
            Assert.True(assignment.Flows.Where(flow => flow.Home == building.Id).Sum(flow => flow.Residents) <= building.Residents);
            Assert.True(assignment.Flows.Where(flow => flow.Work == building.Id).Sum(flow => flow.Residents) <= building.Jobs);
        }

        Assert.All(assignment.Flows, flow => Assert.True(flow.Residents > 0));
        Assert.Equal(assignment.Flows.Count, assignment.Flows.Select(flow => (flow.Home, flow.Work)).Distinct().Count());
        Assert.Equal(12 * 20, assignment.Residents);
        Assert.Equal((6 * 10) + (3 * 15), assignment.Jobs);
        Assert.Equal(assignment.Jobs, assignment.Employed);
        Assert.Equal(assignment.Residents - assignment.Employed, assignment.Unemployed);
        Assert.Equal(0, assignment.Vacancies);
    }

    [Fact]
    public void More_jobs_than_residents_leaves_vacancies_and_more_residents_than_jobs_leaves_unemployed()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Industrial, 1);
        At(BuildingType.Industrial, 1, 1);

        CommuterAssignment vacancies = Compute();

        Assert.Equal(20, vacancies.Employed);
        Assert.Equal(0, vacancies.Unemployed);
        Assert.Equal(10, vacancies.Vacancies);

        At(BuildingType.Residential, 0, 1);
        At(BuildingType.Residential, 0, 2);

        CommuterAssignment unemployed = Compute();

        Assert.Equal(30, unemployed.Employed);
        Assert.Equal(30, unemployed.Unemployed);
        Assert.Equal(0, unemployed.Vacancies);
    }

    [Fact]
    public void Equally_near_homes_are_served_in_order_of_building_ID()
    {
        BuildingId first = At(BuildingType.Residential, 1);
        BuildingId second = At(BuildingType.Residential, 3);
        BuildingId work = At(BuildingType.Commercial, 2);

        CommuterAssignment assignment = Compute();

        Assert.Equal([new CommuteFlow(first, work, 10, 100)], assignment.Flows);
        Assert.Equal(30, assignment.Unemployed);
        Assert.True(first.Value < second.Value);
    }

    [Fact]
    public void Equally_near_workplaces_are_chosen_in_order_of_building_ID()
    {
        BuildingId home = At(BuildingType.Residential, 2);
        BuildingId west = At(BuildingType.Commercial, 1);
        BuildingId east = At(BuildingType.Commercial, 3);

        CommuterAssignment assignment = Compute();

        Assert.Equal(
            [new CommuteFlow(home, west, 10, 100), new CommuteFlow(home, east, 10, 100)],
            assignment.Flows);
    }

    [Fact]
    public void The_same_world_always_gives_the_same_assignment()
    {
        for (int k = 0; k < 6; k++)
        {
            At(k % 2 == 0 ? BuildingType.Residential : BuildingType.Commercial, k);
            At(BuildingType.Residential, k, 1);
            At(BuildingType.Industrial, k, 2);
        }

        CommuterAssignment first = Compute();
        CommuterAssignment second = Compute();

        Assert.Equal(first.Flows, second.Flows);
        Assert.Equal(first.Employed, second.Employed);
        Assert.NotEmpty(first.Flows);
    }

    [Fact]
    public void Flows_are_listed_by_home_and_then_workplace()
    {
        for (int k = 0; k < 6; k++)
        {
            At(BuildingType.Residential, k);
            At(BuildingType.Commercial, k, 1);
        }

        IReadOnlyList<CommuteFlow> flows = Compute().Flows;

        Assert.Equal(flows.OrderBy(flow => flow.Home.Value).ThenBy(flow => flow.Work.Value), flows);
    }

    [Fact]
    public void A_workplace_on_a_separate_road_cannot_be_reached()
    {
        NodeId island1 = _world.Roads.AddNode(new Point3(0, 400, 0)).Id;
        NodeId island2 = _world.Roads.AddNode(new Point3(100, 400, 0)).Id;
        _world.AddRoad(island1, island2);
        At(BuildingType.Residential, 0);
        _world.AddBuilding(BuildingType.Commercial, 0, 41);

        CommuterAssignment assignment = Compute();

        Assert.Empty(assignment.Flows);
        Assert.Equal(20, assignment.Unemployed);
        Assert.Equal(10, assignment.Vacancies);
        Assert.Equal(0, assignment.UnconnectedResidents);
        Assert.Equal(0, assignment.UnconnectedJobs);
    }

    [Fact]
    public void A_building_with_no_road_node_near_it_takes_no_part()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Commercial, 1);
        _world.AddBuilding(BuildingType.Residential, 30, 50);
        _world.AddBuilding(BuildingType.Industrial, 40, 50);

        CommuterAssignment assignment = Compute();

        Assert.Single(assignment.Flows);
        Assert.Equal(40, assignment.Residents);
        Assert.Equal(10, assignment.Employed);
        Assert.Equal(30, assignment.Unemployed);
        Assert.Equal(20, assignment.UnconnectedResidents);
        Assert.Equal(15, assignment.UnconnectedJobs);
        Assert.Equal(15, assignment.Vacancies);
    }

    [Fact]
    public void The_access_distance_decides_which_buildings_are_connected()
    {
        // The building's middle is (5, 205): 105 m from the node at (0, 100).
        _world.AddBuilding(BuildingType.Residential, 0, 20);
        At(BuildingType.Commercial, 1);

        Assert.Empty(Compute().Flows);
        Assert.Single(Compute(new CommuterOptions { AccessDistance = 110 }).Flows);
    }

    [Fact]
    public void A_job_further_away_than_the_longest_commute_is_not_taken()
    {
        BuildingId home = At(BuildingType.Residential, 0);
        At(BuildingType.Commercial, 5);
        BuildingId near = At(BuildingType.Industrial, 2);

        CommuterAssignment assignment = Compute(new CommuterOptions { MaxCommuteDistance = 250 });

        Assert.Equal([new CommuteFlow(home, near, 15, 200)], assignment.Flows);
        Assert.Equal(5, assignment.Unemployed);
        Assert.Equal(10, assignment.Vacancies);
    }

    [Fact]
    public void A_removed_road_cuts_the_connection()
    {
        At(BuildingType.Residential, 0);
        At(BuildingType.Commercial, 5);
        Assert.Single(Compute().Flows);

        _world.Roads.RemoveSegment(_world.Roads.SegmentsAt(_n[2])[0]);

        Assert.Empty(Compute().Flows);
    }

    [Fact]
    public void Buildings_that_need_no_one_are_fine_on_their_own()
    {
        At(BuildingType.Commercial, 1);
        At(BuildingType.Industrial, 2);

        CommuterAssignment assignment = Compute();

        Assert.Equal(0, assignment.Residents);
        Assert.Equal(25, assignment.Jobs);
        Assert.Equal(25, assignment.Vacancies);
        Assert.Empty(assignment.Flows);
    }

    [Fact]
    public void The_options_are_checked()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { ResidentsPerAgent = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { AccessDistance = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { MaxCommuteDistance = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { DayLengthSeconds = 10 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { StartHour = 24 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { AgentSpeed = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { MorningDepartureHour = 17.5, DepartureSpreadHours = 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Compute(new CommuterOptions { EveningDepartureHour = 23.5 }));
        Assert.Throws<ArgumentNullException>(() => CommuterAssignment.Compute(null!, new CommuterOptions()));
        Assert.Throws<ArgumentNullException>(() => CommuterAssignment.Compute(_world, null!));
    }
}
