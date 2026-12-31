using System.Diagnostics;
using Simulacity.Transport.NamedPipes;

namespace Simulacity.Tests;

/// <summary>Only one simulator has the render pipe, and one that can't make it says so (decision 0076).</summary>
public class NamedPipeOwnershipTests
{
    // Each test gets its own pipe, so tests can run in parallel. Short, as a socket path has a length limit.
    private readonly string _pipeName = $"sim-own-{Guid.NewGuid():N}";

    // Where .NET puts the pipe's socket on Linux and macOS.
    private string SocketPath => Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + _pipeName);

    [Fact]
    public async Task A_second_publisher_is_refused_and_the_first_keeps_the_renderers()
    {
        await using var first = new NamedPipeStatePublisher(_pipeName);

        IOException refused = Assert.Throws<IOException>(() => new NamedPipeStatePublisher(_pipeName));
        Assert.Contains("already running", refused.Message);
        Assert.Contains(_pipeName, refused.Message);

        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var receiver = new NamedPipeStateReceiver(_pipeName);
        await using var snapshots = receiver.ReceiveAsync(cancel.Token).GetAsyncEnumerator(cancel.Token);
        ValueTask<bool> next = snapshots.MoveNextAsync();
        while (first.ConnectedRenderers == 0)
        {
            await Task.Delay(20, cancel.Token);
        }

        Assert.False(next.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await next);
    }

    [Fact]
    public async Task Of_publishers_starting_at_the_same_moment_exactly_one_gets_the_pipe()
    {
        const int Starters = 4;
        for (int round = 0; round < 25; round++)
        {
            using var barrier = new Barrier(Starters);
            var started = new List<NamedPipeStatePublisher>();
            int refused = 0;
            var threads = Enumerable.Range(0, Starters).Select(_ => new Thread(() =>
            {
                barrier.SignalAndWait();
                try
                {
                    var publisher = new NamedPipeStatePublisher(_pipeName);
                    lock (started) { started.Add(publisher); }
                }
                catch (IOException)
                {
                    Interlocked.Increment(ref refused);
                }
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());

            foreach (NamedPipeStatePublisher publisher in started)
            {
                await publisher.DisposeAsync();
            }

            Assert.Equal((1, Starters - 1), (started.Count, refused));
        }
    }

    [Fact]
    public async Task Files_left_by_a_killed_simulator_do_not_stop_the_next_one()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // A pipe is not a file there.
        }

        File.WriteAllText(SocketPath, string.Empty);
        File.WriteAllText(SocketPath + ".lock", string.Empty);

        await using var publisher = new NamedPipeStatePublisher(_pipeName);
    }

    [Fact]
    public void A_reserved_pipe_name_is_reported()
    {
        IOException error = Assert.Throws<IOException>(() => new NamedPipeStatePublisher("anonymous"));

        Assert.Contains("Can't create the render pipe", error.Message);
    }

    [Theory]
    [InlineData("/nonexistent-simulacity/pipe")] // No such folder.
    [InlineData("/tmp/pipe-name-too-long-for-a-socket-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void A_pipe_that_cannot_be_created_is_reported_by_the_constructor(string pipeName)
    {
        if (OperatingSystem.IsWindows())
        {
            return; // These are paths of Unix sockets.
        }

        IOException error = Assert.Throws<IOException>(() => new NamedPipeStatePublisher(pipeName));

        Assert.Contains("Can't create the render pipe", error.Message);
        Assert.Contains(pipeName, error.Message);
    }

    [Fact]
    public async Task A_publisher_that_failed_to_create_its_pipe_does_not_keep_the_name()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(SocketPath); // The socket can't be put where a folder is.
        IOException error = Assert.Throws<IOException>(() => new NamedPipeStatePublisher(_pipeName));
        Assert.Contains("Can't create the render pipe", error.Message);
        Directory.Delete(SocketPath);

        await using var publisher = new NamedPipeStatePublisher(_pipeName);
    }

    [Fact]
    public async Task A_second_simulator_says_why_it_stops()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // TMPDIR keeps this away from a simulator the developer has running.
        }

        string folder = Directory.CreateTempSubdirectory("sim").FullName;
        try
        {
            await using var running = new NamedPipeStatePublisher(Path.Combine(folder, "CoreFxPipe_" + NamedPipeDefaults.PipeName));

            (int exitCode, string errors) = await RunSimulatorAsync(folder);

            Assert.Equal(1, exitCode);
            Assert.Contains("The simulator can't start. Another simulator is already running", errors);
            Assert.DoesNotContain("Unhandled", errors);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_simulator_that_cannot_create_its_pipe_says_why_it_stops()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        (int exitCode, string errors) = await RunSimulatorAsync("/nonexistent-simulacity");

        Assert.Equal(1, exitCode);
        Assert.Contains("The simulator can't start. Can't create the render pipe", errors);
        Assert.DoesNotContain("Unhandled", errors);
    }

    /// <summary>Runs the simulator program with an empty map and no commands.</summary>
    private static async Task<(int ExitCode, string Errors)> RunSimulatorAsync(string temporaryFolder)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { Path.Combine(AppContext.BaseDirectory, "Simulacity.Simulator.dll"), "--empty" },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["TMPDIR"] = temporaryFolder;

        using Process process = Process.Start(start)!;
        try
        {
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
            await output;
            return (process.ExitCode, await errors);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }
}
