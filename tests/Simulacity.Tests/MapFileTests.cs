using System.IO.Compression;
using Simulacity.Core;
using Simulacity.Core.Maps;
using Simulacity.Simulator;

namespace Simulacity.Tests;

public class MapFileTests
{
    private static byte[] Saved(MapData map)
    {
        var stream = new MemoryStream();
        MapFile.Write(stream, map);
        return stream.ToArray();
    }

    private static MapData Read(byte[] bytes) => MapFile.Read(new MemoryStream(bytes));

    private static async Task<CommandInterpreter> Loaded(string map)
    {
        var interpreter = new CommandInterpreter(new Simulation(new World(new(64, 32, 10))), new RecordingPublisher());
        ScriptResult result = await interpreter.LoadFileAsync(Path.Combine(AppContext.BaseDirectory, "maps", map));
        Assert.True(result.Succeeded, result.Message);
        return interpreter;
    }

    [Theory]
    [InlineData("starter.txt")]
    [InlineData("city.txt")]
    public async Task A_saved_map_loads_exactly_as_it_was(string script)
    {
        CommandInterpreter original = await Loaded(script);
        World world = original.Simulation.World;
        world.Info = new MapInfo("© someone", "a test");
        byte[] first = Saved(world.Export());

        World again = World.Load(Read(first), out _);

        Assert.Equal(first, Saved(again.Export()));
        Assert.Equal(world.Roads.Segments.Count, again.Roads.Segments.Count);
        Assert.Equal(world.Buildings.Count, again.Buildings.Count);
        Assert.Equal(world.Transit.Stops.Count, again.Transit.Stops.Count);
        Assert.Equal(world.Transit.Lines.Count, again.Transit.Lines.Count);
        Assert.Equal(world.Info, again.Info);
    }

    [Fact]
    public async Task The_simulator_saves_and_loads_a_map()
    {
        string path = Path.Combine(Path.GetTempPath(), $"simulacity-{Guid.NewGuid():N}{MapFile.Extension}");
        try
        {
            CommandInterpreter interpreter = await Loaded("starter.txt");
            int segments = interpreter.Simulation.World.Roads.Segments.Count;
            CommandResult saved = await interpreter.ExecuteAsync($"save {path}");
            Assert.True(saved.Succeeded, saved.Output);
            await interpreter.ExecuteAsync("new 10 10");

            CommandResult loaded = await interpreter.ExecuteAsync($"load {path}");

            Assert.True(loaded.Succeeded, loaded.Output);
            Assert.Equal(segments, interpreter.Simulation.World.Roads.Segments.Count);
            await interpreter.ExecuteAsync("commuters on");
            Assert.True((await interpreter.ExecuteAsync("step 600")).Succeeded);
            Assert.False(File.Exists(path + ".part"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Damaged_files_are_refused()
    {
        byte[] good = Saved(new MapData(LandData.Flat(4, 4, 10), [new NodeData(new(1, 1, 0))], []));
        var plain = new MemoryStream();
        using (var gzip = new GZipStream(new MemoryStream(good), CompressionMode.Decompress))
        {
            gzip.CopyTo(plain);
        }

        byte[] body = plain.ToArray();

        Assert.Equal(4, Read(good).Land.Width);
        Assert.Throws<InvalidDataException>(() => Read([1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => Read(Zipped([.. "nonsense"u8])));
        Assert.Throws<InvalidDataException>(() => Read(Zipped(body[..^3])));
        Assert.Throws<InvalidDataException>(() => Read(Zipped([.. body, 0])));
        Assert.Throws<InvalidDataException>(() => Read(Zipped(With(4, 99))));                 // A later version.
        Assert.Throws<InvalidDataException>(() => Read(Zipped(With(9, int.MaxValue))));       // A grid too wide.

        byte[] With(int at, int value)
        {
            byte[] changed = [.. body];
            BitConverter.GetBytes(value).CopyTo(changed, at);
            return changed;
        }
    }

    private static byte[] Zipped(byte[] bytes)
    {
        var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(bytes);
        }

        return stream.ToArray();
    }
}
