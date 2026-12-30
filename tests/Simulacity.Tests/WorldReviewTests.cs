using Simulacity.Core.Agents;

namespace Simulacity.Tests;

/// <summary>Faults found in a review of the world: its roads, stops, level crossings and saved maps.</summary>
public class WorldReviewTests : InterpreterTest
{
    public WorldReviewTests()
        : base(200, 80, technique: new AgentTechnique())
    {
    }

    [Fact]
    public async Task A_stop_that_loses_its_pavement_does_not_stop_people_being_sent()
    {
        await RunAllAsync(
            "road 20,400 500,400", "road 500,400 1500,400", "road 1500,400 1980,400",
            "stop A 100,397", "stop B 1000,397", "stop C 1800,397", "line bus 1 A B C every=60",
            "pavements s2 none", "agent person n1");

        await RunAllAsync("send a1 n4", "step 100");
    }
}
