using Simulacity.Core;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The <c>limit</c> command, the <c>limit=</c> option of <c>road</c> and the limits shown by <c>roads</c> (decision 0022).</summary>
public class SpeedLimitCommandTests
{
    private readonly RecordingPublisher _publisher = new();
    private readonly CommandInterpreter _interpreter;

    public SpeedLimitCommandTests() =>
        _interpreter = new CommandInterpreter(new Simulation(new World(new LandGrid(20, 20, 10))), _publisher);

    private RoadNetwork Roads => _interpreter.Simulation.World.Roads;

    private async Task<CommandResult> RunAsync(string line)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);
        Assert.True(result.Succeeded, $"{line}: {result.Output}");
        return result;
    }

    [Fact]
    public async Task Limit_sets_a_segments_limit_in_km_per_h_and_publishes()
    {
        await RunAsync("road 10,10 110,10");
        _publisher.Published.Clear();

        CommandResult result = await RunAsync("limit s1 36");

        Assert.Equal("Set the speed limit of road s1 to 36 km/h.", result.Output);
        Assert.Equal(10, Roads.SpeedLimitOf(new SegmentId(1))!.Value, 9);
        Assert.Single(_publisher.Published);
    }

    [Theory]
    [InlineData("limit 1 36")]
    [InlineData("LIMIT S1 36")]
    [InlineData("limit s1 36.0")]
    public async Task Segment_ids_can_be_written_with_or_without_the_letter_and_in_any_case(string line)
    {
        await RunAsync("road 10,10 110,10");

        await RunAsync(line);

        Assert.Equal(10, Roads.SpeedLimitOf(new SegmentId(1))!.Value, 9);
    }

    [Fact]
    public async Task Limit_none_clears_the_limit_and_publishes_only_if_there_was_one()
    {
        await RunAsync("road 10,10 110,10");
        await RunAsync("limit s1 50");
        _publisher.Published.Clear();

        CommandResult cleared = await RunAsync("limit s1 none");
        CommandResult again = await RunAsync("limit s1 NONE");

        Assert.Equal("Cleared the speed limit of road s1.", cleared.Output);
        Assert.Equal("Road s1 has no speed limit.", again.Output);
        Assert.Null(Roads.SpeedLimitOf(new SegmentId(1)));
        Assert.Single(_publisher.Published);
    }

    [Fact]
    public async Task Setting_the_limit_it_already_has_changes_nothing_and_publishes_nothing()
    {
        await RunAsync("road 10,10 110,10");
        await RunAsync("limit s1 50");
        _publisher.Published.Clear();

        CommandResult result = await RunAsync("limit s1 50");

        Assert.Equal("Road s1 already has a speed limit of 50 km/h.", result.Output);
        Assert.Empty(_publisher.Published);
    }

    [Theory]
    [InlineData("limit")]
    [InlineData("limit s1")]
    [InlineData("limit s1 30 40")]
    [InlineData("limit s1 fast")]
    [InlineData("limit s1 0")]
    [InlineData("limit s1 -5")]
    [InlineData("limit s1 NaN")]
    [InlineData("limit s1 501")]
    [InlineData("limit s1 Infinity")]
    [InlineData("limit n1 30")]
    [InlineData("limit x 30")]
    [InlineData("limit s0 30")]
    public async Task A_mistyped_limit_command_is_refused_and_changes_nothing(string line)
    {
        await RunAsync("road 10,10 110,10");
        _publisher.Published.Clear();

        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Usage: limit", result.Output);
        Assert.Null(Roads.SpeedLimitOf(new SegmentId(1)));
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task A_limit_on_an_unknown_segment_says_so()
    {
        CommandResult result = await _interpreter.ExecuteAsync("limit s7 30");

        Assert.False(result.Succeeded);
        Assert.Equal("There is no road s7. Type 'roads' to list them.", result.Output);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Roads_shows_a_limit_only_for_segments_that_have_one()
    {
        await RunAsync("road 10,10 110,10");
        await RunAsync("road 10,50 110,50");
        await RunAsync("limit s2 30");

        string[] lines = (await RunAsync("roads")).Output.Split(Environment.NewLine);

        Assert.Equal("  s1 from n1 to n2, 100 m", lines.Single(line => line.StartsWith("  s1", StringComparison.Ordinal)));
        Assert.Equal("  s2 from n3 to n4, 100 m, limit 30 km/h", lines.Single(line => line.StartsWith("  s2", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Road_with_limit_sets_it_on_every_piece_of_the_new_road_and_not_on_what_it_splits()
    {
        await RunAsync("road 10,50 110,50");

        CommandResult result = await RunAsync("road 60,10 60,90 limit=36");

        Assert.Contains("Speed limit 36 km/h for vehicles on the new road.", result.Output);
        RoadSegment[] segments = [.. Roads.Segments];
        Assert.Equal(4, segments.Length);
        RoadSegment[] limited = [.. segments.Where(segment => segment.SpeedLimit is not null)];
        Assert.Equal(2, limited.Length); // The two halves of the new road. The split road's pieces have none.
        Assert.All(limited, segment => Assert.Equal(10, segment.SpeedLimit!.Value, 9));
        Assert.All(limited, segment => Assert.Equal(60, Roads.PolylineOf(segment.Id)[0].X));
    }

    [Fact]
    public async Task Road_with_limit_keeps_the_limit_of_a_road_it_splits_on_both_pieces()
    {
        await RunAsync("road 10,50 110,50 limit=72");
        await RunAsync("road 60,10 60,90");

        RoadSegment[] segments = [.. Roads.Segments.OrderBy(segment => segment.Id.Value)];
        Assert.Equal(4, segments.Length);
        Assert.Equal(2, segments.Count(segment => segment.SpeedLimit is { } limit && Math.Abs(limit - 20) < 1e-9));
        Assert.Equal(2, segments.Count(segment => segment.SpeedLimit is null));
    }

    [Fact]
    public async Task The_limit_option_works_after_through_points_and_in_any_case()
    {
        await RunAsync("road 10,10 110,10 60,40 LIMIT=18");

        RoadSegment segment = Assert.Single(Roads.Segments);
        Assert.Equal(5, segment.SpeedLimit!.Value, 9);
        Assert.Equal(3, Roads.PolylineOf(segment.Id).Count);
    }

    [Theory]
    [InlineData("road 10,10 110,10 limit=")]
    [InlineData("road 10,10 110,10 limit=0")]
    [InlineData("road 10,10 110,10 limit=-3")]
    [InlineData("road 10,10 110,10 limit=fast")]
    [InlineData("road 10,10 110,10 limit=none")]
    [InlineData("road 10,10 110,10 limit=30 limit=40")]
    [InlineData("road 10,10 110,10 limit=1000")]
    public async Task A_bad_limit_option_refuses_the_road_and_adds_no_nodes(string line)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.Contains("limit=<km/h>", result.Output);
        Assert.Empty(Roads.Segments);
        Assert.Empty(Roads.Nodes);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task A_road_without_the_limit_option_has_no_limit()
    {
        await RunAsync("road 10,10 110,10");

        Assert.Null(Assert.Single(Roads.Segments).SpeedLimit);
    }

    [Fact]
    public async Task Help_describes_the_limit_command_and_option()
    {
        string help = (await RunAsync("help")).Output;

        Assert.Contains("limit <segment> <km/h|none>", help);
        Assert.Contains("limit=<km/h>", help);
        Assert.Contains("people on foot", help);
    }

    [Fact]
    public async Task A_vehicle_route_by_time_prefers_a_longer_faster_road_made_with_the_commands()
    {
        await RunAsync("road 10,10 190,10 limit=18");        // Direct street, 180 m at 5 m/s.
        await RunAsync("road 10,10 190,10 100,100 limit=72"); // Bypass, about 260 m at 20 m/s.
        NodeId from = Roads.Nodes.Single(node => node.Position.X == 10).Id, to = Roads.Nodes.Single(node => node.Position.X == 190).Id;

        Route byLength = Router.FindRoute(Roads, from, to)!;
        Route byTime = Router.FindRoute(Roads, from, to, RouteCost.TravelTime(50 / 3.6))!;

        Assert.NotEqual(byLength.Steps[0].Segment, byTime.Steps[0].Segment);
        Assert.True(byTime.TravelSeconds < byLength.Steps.Sum(step => step.Length) / 5);
    }
}
