using System.Text.Json;
using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Land;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Probes from a code review: each skipped test demonstrates a real bug.</summary>
public class ReviewProbeTests
{
    private static CommandInterpreter NewInterpreter(int width = 10, int height = 10, double cell = 10) =>
        new(new Simulation(new World(new LandGrid(width, height, cell))), new RecordingPublisher());

    // BUG: SetHeight and RaiseHill only catch InvalidOperationException, but World.SetCornerElevations
    // throws ArgumentException when a value isn't finite. 'hill' computes height * (1 + cos), which
    // overflows to infinity for a finite height. An unhandled exception ends the simulator.
    [Fact(Skip = "BUG: 'hill 0 0 100 1e308' throws ArgumentException out of ExecuteAsync (ends the simulator) instead of failing the command. SetHeight/RaiseHill only catch InvalidOperationException.")]
    public async Task A_hill_whose_height_overflows_fails_the_command_instead_of_throwing()
    {
        CommandInterpreter interpreter = NewInterpreter();

        CommandResult result = await interpreter.ExecuteAsync("hill 0 0 100 1e308");

        Assert.False(result.Succeeded);
    }

    // BUG: with heights near +-1e308 the bilinear interpolation (b - a) overflows, so 'node x y' with no z
    // reads an infinite or NaN ground height, and World.Roads.AddNode throws ArgumentException (uncaught).
    [Fact(Skip = "BUG: 'node 5 0' (no z) over extreme corner heights throws ArgumentException out of ExecuteAsync; the bilinear lerp overflows to infinity/NaN.")]
    public async Task A_node_over_extreme_heights_fails_the_command_instead_of_throwing()
    {
        CommandInterpreter interpreter = NewInterpreter();
        await interpreter.ExecuteAsync("height 0 0 1e308");
        await interpreter.ExecuteAsync("height 1 0 -1e308");

        CommandResult result = await interpreter.ExecuteAsync("node 5 0");

        Assert.False(result.Succeeded);
    }

    // BUG: the writer has no size limit but the reader rejects frames over 64 MiB, and 'new' allows up to
    // 4000 x 4000 cells. A big map with some relief serializes to more than that, so a connected renderer
    // rejects every frame (InvalidDataException), reconnects, is sent the same frame again, and so on forever.
    [Fact(Skip = "BUG: a legal big map (new 3000 3000 + hill) serializes to more than SnapshotFraming's 64 MiB read limit, so a renderer rejects every frame and reconnects forever.")]
    public async Task A_legal_big_map_fits_in_one_frame()
    {
        CommandInterpreter interpreter = NewInterpreter();
        await interpreter.ExecuteAsync("new 3000 3000");
        CommandResult hill = await interpreter.ExecuteAsync("hill 15000 15000 15000 50");
        Assert.True(hill.Succeeded, hill.Output);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(SnapshotBuilder.From(interpreter.Simulation));

        Assert.True(payload.Length <= 64 * 1024 * 1024, $"Payload is {payload.Length / (1024 * 1024)} MiB.");
    }
}
