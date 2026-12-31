using Simulacity.Contracts;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;
using Simulacity.Renderer.Console;

namespace Simulacity.Tests;

/// <summary>People who walk to a stop, wait, ride, change and walk on (decision 0050).</summary>
public class PassengerTests : InterpreterTest
{
    // A street from (20, 100) to (380, 100), with nodes at 140 and 260.
    public PassengerTests()
        : base(80, 30, technique: new AgentTechnique())
    {
    }

    private AgentTechnique Technique => (AgentTechnique)Simulation.Technique;

    private TransitSystem Running => Simulation.Transit!;

    private Task<Simulator.CommandResult> StopsAsync() => RunAllAsync(
        "road 20,100 140,100", "road 140,100 260,100", "road 260,100 380,100",
        "stop West 80,97 both", "stop Mid 200,97 both", "stop East 320,97 both");

    private Agent Person(double x = 20, double y = 100, double to = 380)
    {
        Agent person = Technique.AddAgent(World, AgentKind.Person, NodeAt(x, y));
        Assert.True(Running.Send(person, NodeAt(to, y), null));
        return person;
    }

    private NodeId NodeAt(double x, double y) =>
        World.Roads.Nodes.Single(node => node.Position.X == x && node.Position.Y == y).Id;

    // Steps until everyone has arrived, noting what each did, and failing if that takes too long.
    private Dictionary<Agent, List<string>> RunToArrival(IReadOnlyList<Agent> people, int limit = 2000, Action<int>? each = null)
    {
        var did = people.ToDictionary(person => person, _ => new List<string>());
        for (int tick = 0; tick < limit && people.Any(p => p.State == AgentState.Travelling); tick++)
        {
            each?.Invoke(tick);
            Simulation.Step();
            foreach (Agent person in people)
            {
                string now = person.RidingIn is { } bus ? $"ride {World.Transit.Find(bus.Line!.Value)?.Name}"
                    : person.WaitingAt is { } stop ? $"wait {World.Transit.Find(stop)?.Name}"
                    : person.State == AgentState.Travelling ? "walk" : "there";
                if (did[person].Count == 0 || did[person][^1] != now)
                {
                    did[person].Add(now);
                }

                // Nobody is lost: each is somewhere, and a rider is where its bus is.
                Assert.Contains(person, Simulation.Agents);
                if (person.RidingIn is { } riding)
                {
                    Assert.Contains(riding, Running.Vehicles);
                    Assert.Equal(riding.Position, person.Position);
                }
            }

            foreach (Agent bus in Running.Vehicles)
            {
                Assert.Equal(Simulation.Agents.Where(a => a.RidingIn == bus).Sum(a => a.Size), bus.Load);
            }
        }

        Assert.All(people, person => Assert.Equal(AgentState.Arrived, person.State));
        return did;
    }

    [Fact]
    public async Task A_person_walks_to_the_stop_waits_rides_and_walks_on()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=60", "agent person 20,100");

        Simulator.CommandResult sent = await RunAllAsync("send a1 380,100");
        Agent person = Simulation.Agents[0];

        Assert.Contains("by bus", sent.Output);
        var did = RunToArrival([person]);
        Assert.Equal(["walk", "wait West", "ride 1", "walk", "there"], did[person]);
        Assert.Equal(NodeAt(380, 100), person.Node);
        Assert.Equal(1, Running.CarriedOn(World.Transit.Lines.First().Id));
    }

    [Fact]
    public async Task A_person_changes_from_one_line_to_another()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid every=30", "line bus 2 Mid East every=30");

        Agent person = Person();

        var did = RunToArrival([person]);
        Assert.Equal(["walk", "wait West", "ride 1", "wait Mid", "ride 2", "walk", "there"], did[person]);
    }

    [Fact]
    public async Task Nobody_takes_the_bus_where_walking_is_quicker()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=600");

        Agent person = Person();

        Assert.Empty(Running.Passengers);
        Assert.Equal(["walk", "there"], RunToArrival([person])[person]);
    }

    [Fact]
    public async Task Those_waiting_board_first_come_first_served_while_there_is_room()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=60 capacity=2");
        Simulation.Step(); // The first bus has left before anyone gets to the stop.
        Agent[] people = [Person(), Person(), Person()];
        var boarded = new List<Agent>();

        RunToArrival(people, each: _ => boarded.AddRange(people.Where(p => p.RidingIn is not null && !boarded.Contains(p))));

        Assert.Equal(people, boarded);
        Assert.Equal(1, Running.LeftBehindOn(World.Transit.Lines.First().Id));
        Assert.Equal(3, Running.CarriedOn(World.Transit.Lines.First().Id));
    }

    // A bus waits 5 s, a second more for each who gets on and half a second for each who gets off, and never over
    // 40 s (decision 0050).
    [Theory]
    [InlineData(12, 17, 11)]
    [InlineData(50, 40, 30)]
    public async Task Getting_on_and_off_makes_the_bus_wait_longer(int riders, int boarding, int alighting)
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=200 capacity=60");
        Simulation.Step();
        Agent[] people = [.. Enumerable.Range(0, riders).Select(_ => Person())];
        var waits = new Dictionary<string, int>();

        RunToArrival(people, each: _ =>
        {
            foreach (Agent bus in Running.Vehicles.Where(bus => bus.IsAtStop))
            {
                string key = $"{bus.Id} {Running.StopOf(bus)!.Name}";
                waits[key] = waits.GetValueOrDefault(key) + 1;
            }
        });

        int Longest(string stop) => waits.Where(wait => wait.Key.EndsWith(stop, StringComparison.Ordinal)).Max(wait => wait.Value);
        Assert.InRange(Longest("West"), boarding - 1, boarding + 1);
        Assert.InRange(Longest("East"), alighting - 1, alighting + 1);
        Assert.All(waits.Values, wait => Assert.True(wait <= 41, $"{wait} s"));
    }

    [Fact]
    public async Task A_snapshot_counts_those_waiting_and_aboard_and_draws_only_the_first_of_a_long_queue()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=200", "step 1");
        Agent[] people = [.. Enumerable.Range(0, 11).Select(_ => Person())];

        await RunAllAsync("step 60");

        SimulationSnapshot snapshot = _publisher.Published[^1];
        Assert.Equal(11, snapshot.Transit.Stops.Sum(stop => stop.Waiting));
        Assert.Equal(11, snapshot.Transit.Lines[0].Waiting);
        AgentSnapshot[] drawn = [.. snapshot.Agents.Where(a => a.Kind == AgentSnapshotKind.Person)];
        Assert.Equal(8, drawn.Length);
        Assert.Equal(8, drawn.Select(a => a.Position).Distinct().Count());
        Assert.Contains("11 waiting", (await RunAllAsync("stops")).Output);
        Assert.Contains(MapView.Draw(snapshot, 80, 30), row => row.Contains("H+", StringComparison.Ordinal));
        Assert.Contains("Waiting: 11", InfoLine.Describe(snapshot, 0, 0, 10));

        await RunAllAsync("step 160");

        snapshot = _publisher.Published[^1];
        Assert.DoesNotContain(snapshot.Agents, a => a.Kind == AgentSnapshotKind.Person);
        Assert.Equal(11, snapshot.Agents.Sum(a => a.Load));
        Assert.Contains("11 carried", (await RunAllAsync("lines")).Output);
        Assert.Contains("riding bus", (await RunAllAsync("agents")).Output);
    }

    [Theory]
    [InlineData("remove-line 1", "walk")]
    [InlineData("remove-line 1", "wait")]
    [InlineData("remove-line 1", "ride")]
    [InlineData("remove-stop East", "wait")]
    [InlineData("remove-stop East", "ride")]
    public async Task A_change_to_a_line_leaves_nobody_behind(string command, string during)
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=60", "step 1");
        Agent person = Person();
        for (int tick = 0; tick < 300; tick++)
        {
            string now = person.RidingIn is not null ? "ride" : person.WaitingAt is not null ? "wait" : "walk";
            if (now == during)
            {
                break;
            }

            Simulation.Step();
        }

        await RunAllAsync(command);

        RunToArrival([person]);
        Assert.Equal(NodeAt(380, 100), person.Node);
    }

    [Fact]
    public async Task One_who_waits_too_long_gives_up_on_the_line_and_walks()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=60 capacity=1", "step 1");

        // A queue far longer than the line can carry before the patience of those at the back runs out.
        Agent[] people = [.. Enumerable.Range(0, 40).Select(_ => Person())];

        var did = RunToArrival(people, limit: 3000);

        Assert.Contains(did.Values, what => what.Contains("ride 1"));
        Assert.Contains(did.Values, what => what is ["walk", "wait West", "walk", "there"]);
    }

    [Fact]
    public async Task Sending_a_rider_elsewhere_lets_it_off_at_the_next_stop()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=60", "step 1");
        Agent person = Person();
        while (person.RidingIn is null)
        {
            Simulation.Step();
        }

        Assert.True(Running.Send(person, NodeAt(20, 100), null));

        RunToArrival([person]);
        Assert.Equal(NodeAt(20, 100), person.Node);
    }

    [Fact]
    public async Task Removing_a_passenger_takes_it_out_of_the_queue_and_the_bus()
    {
        await StopsAsync();
        await RunAllAsync("line bus 1 West Mid East every=60", "step 1");
        Agent waiting = Person(), riding = Person();
        while (waiting.WaitingAt is null)
        {
            Simulation.Step();
        }

        await RunAllAsync($"remove-agent {waiting.Id}");
        Assert.Equal(1, World.Transit.Stops.Sum(stop => Running.WaitingAt(stop.Id)));
        while (riding.RidingIn is null)
        {
            Simulation.Step();
        }

        Agent bus = riding.RidingIn;
        await RunAllAsync($"remove-agent {riding.Id}");

        Assert.Equal(0, bus.Load);
        Assert.Empty(Running.Passengers);
    }

    // Lines and stops come and go under a crowd: every journey still ends, and no one is lost.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task No_passenger_is_stranded_whatever_happens_to_the_lines(int seed)
    {
        for (int i = 0; i < 3; i++)
        {
            await RunAllAsync($"road 20,{40 + (i * 100)} 740,{40 + (i * 100)}", $"road {20 + (i * 360)},40 {20 + (i * 360)},240");
        }

        await RunAllAsync(
            "stop A 80,37 both", "stop B 663,37 both", "stop C 80,137 both", "stop D 663,137 both",
            "stop E 80,237 both", "stop F 663,237 both");
        string[] lines =
        [
            "line bus 1 A B D C loop every=40 capacity=3", "line bus 2 C D F E loop every=60 capacity=4",
            "line bus 3 A D F return every=50 capacity=2",
        ];
        await RunAllAsync(lines);
        var random = new Random(seed);
        NodeId[] nodes = [.. World.Roads.Nodes.Select(node => node.Id).OrderBy(id => id.Value)];
        var people = new List<Agent>();
        var removed = new HashSet<int>();

        for (int tick = 0; tick < 600; tick++)
        {
            if (tick % 5 == 0)
            {
                Agent person = Technique.AddAgent(World, AgentKind.Person, nodes[random.Next(nodes.Length)]);
                Assert.True(Running.Send(person, nodes[random.Next(nodes.Length)], null));
                people.Add(person);
            }

            if (tick % 67 == 66)
            {
                int line = random.Next(lines.Length);
                await RunAllAsync(removed.Remove(line) ? lines[line] : $"remove-line {line + 1}");
                if (World.Transit.LineNamed($"{line + 1}") is null)
                {
                    removed.Add(line);
                }
            }

            Simulation.Step();
        }

        RunToArrival(people, limit: 3000);
        Assert.Empty(Running.Passengers);
        int carried = World.Transit.Lines.Sum(line => Running.CarriedOn(line.Id));
        Assert.True(carried > 10, $"{carried} carried");
    }
}
